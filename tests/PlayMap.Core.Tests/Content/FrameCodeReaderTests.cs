using PlayMap.Core.Content;
using PlayMap.Core.Numerics;
using Xunit.Abstractions;

namespace PlayMap.Core.Tests.Content;

/// <summary>The frame code's reader against pictures made in arithmetic: how much blur, noise, perspective, uneven light, double
/// exposure and overlap it reads through, each a floor under the reads and never one wrong number; the same strip mirrored, upside
/// down, torn at every row, woven of two fields, sloped and turned; and each refusal by its own reason.</summary>
public sealed class FrameCodeReaderTests(ITestOutputHelper output)
{
    private const int Finer = 8;

    private readonly FrameCodeReader _reader = new();

    // ---- damage, one line at a time: the least it reads of so many, and nothing wrong ------------------------

    [Theory]
    [InlineData(2.0)]
    [InlineData(2.5)]
    [InlineData(3.0)]
    [InlineData(4.3)]
    [InlineData(8.0)]
    public void SharpAndSoftStripsReadWhole(double module)
    {
        foreach (var blur in (double[])[0, 0.2, 0.35, 0.45])
            Lines($"module {module}, blur {blur}", 60, 60, (ref Pcg32 rng, FrameCodeFields f) => Line(ref rng, f, module, blur));
    }

    [Theory]
    [InlineData(0.5, 120)]
    [InlineData(0.55, 119)]
    [InlineData(0.6, 48)]
    public void BlurPastHalfAModuleRefusesBeforeItMisreads(double blur, int least) =>
        Lines($"blur {blur}", 120, least, (ref Pcg32 rng, FrameCodeFields f) => Line(ref rng, f, rng.Range(3.0, 6.0), blur));

    [Theory]
    [InlineData(5, 200)]
    [InlineData(10, 183)]
    [InlineData(15, 71)]
    [InlineData(25, 1)]
    public void NoiseRefusesBeforeItMisreads(double sigma, int least) =>
        Lines($"noise {sigma}", 200, least, (ref Pcg32 rng, FrameCodeFields f) =>
        {
            var line = Line(ref rng, f, rng.Range(3.0, 6.0), 0.3, dark: 60, light: 180);
            foreach (ref var v in line.AsSpan())
                v += sigma * rng.NextGaussian();
            return line;
        });

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.5)]
    public void PerspectiveIsFollowed(double change) =>
        Lines($"perspective {change}", 150, 150, (ref Pcg32 rng, FrameCodeFields f) =>
        {
            // A strip seen from the side: its modules shrink from one end to the other by the change, as a plane's do.
            var near = rng.Range(5.0, 8.0);
            var line = Line(ref rng, f, near, 0.25, seen: u => near * u / (1 + (1 / Math.Sqrt(1 - change) - 1) * u / FrameCode.Modules));
            return rng.NextInt(2) == 0 ? line : [.. line.Reverse()];
        });

    [Theory]
    [InlineData(0.6, 120)]
    [InlineData(0.8, 80)]
    public void ABrightnessRampIsNotSeen(double ramp, int least) =>
        Lines($"ramp {ramp}", 120, least, (ref Pcg32 rng, FrameCodeFields f) =>
        {
            var line = Line(ref rng, f, rng.Range(3.0, 6.0), 0.35, dark: 8, light: 140);
            var side = rng.NextInt(2) == 0 ? ramp : -ramp;
            for (var x = 0; x < line.Length; x++)
                line[x] *= 1 + side * (2.0 * x / line.Length - 1);
            return line;
        });

    [Theory]
    [InlineData(0.2, 150)]
    [InlineData(0.3, 146)]
    [InlineData(0.35, 35)]
    [InlineData(0.4, 0)]
    [InlineData(0.45, 0)]
    [InlineData(0.5, 0)]
    public void TwoFramesInOneExposureReadAsTheStrongerOrNotAtAll(double other, int least)
    {
        var read = Lines($"mixed {other}", 150, least, (ref Pcg32 rng, FrameCodeFields f) =>
        {
            var module = rng.Range(3.0, 6.0);
            var next = FrameCode.OfStep(f.Step + 1 + rng.NextInt(8), f.Output, f.Node);
            var seed = rng;
            var line = Line(ref rng, f, module, 0.35);
            var second = Line(ref seed, next, module, 0.35);
            for (var x = 0; x < line.Length; x++)
                line[x] = line[x] * (1 - other) + second[x] * other;
            return line;
        });
        if (other >= 0.5)
            Assert.Equal(0, read);
    }

    [Theory]
    [InlineData(0.3, 142)]
    [InlineData(0.6, 0)]
    [InlineData(0.8, 0)]
    [InlineData(1.0, 0)]
    public void TwoStripsOverlappingReadAsTheStrongerOrNotAtAll(double second, int least)
    {
        var read = Lines($"overlap {second}", 150, least, (ref Pcg32 rng, FrameCodeFields f) =>
        {
            var module = rng.Range(3.0, 6.0);
            var line = Line(ref rng, f, module, 0.3, dark: 0, light: 120);
            var over = Line(ref rng, FrameCode.OfStep(rng.NextInt(FrameCode.Steps), 9, 0x7777), module * rng.Range(0.97, 1.03), 0.3, dark: 0, light: 120);
            for (var x = 0; x < line.Length; x++)
                line[x] += second * over[Math.Min(x, over.Length - 1)];
            return line;
        });
        // From 0.8 a pair the two strips disagree on differs by a ninth of one they agree on: nothing to read.
        if (second >= 0.8)
            Assert.Equal(0, read);
    }

    [Theory]
    [InlineData(0.02)]
    [InlineData(0.1)]
    [InlineData(0.5)]
    public void PairsFlippedAreNeverRead(double share)
    {
        // The same pairs wrong on every line, as a scratch or a cable would have it: only the check can tell.
        var rng = new Pcg32(41);
        var strip = new byte[FrameCode.Modules];
        for (var n = 0; n < 200; n++)
        {
            FrameCode.Strip(Any(ref rng), strip);
            for (var flipped = 0; flipped == 0;)
                for (var i = 0; i < FrameCode.Pairs; i++)
                    if (rng.NextDouble() < share)
                    {
                        var at = FrameCode.FirstPairModule + 2 * i;
                        (strip[at], strip[at + 1]) = (strip[at + 1], strip[at]);
                        flipped++;
                    }
            var reading = _reader.Read(Rows(8, _ => Drawn(strip, 4, 0.3, 40, 12, 230)), 4 * FrameCode.Modules + 80, 8);
            Assert.Empty(reading.Sightings);
            Assert.Equal(FrameCodeRefusal.CheckBitsWrong, reading.Reason);
        }
    }

    // ---- whole pictures --------------------------------------------------------------------------------------

    [Fact]
    public void ThePatternItselfReadsInItsThreeBands()
    {
        foreach (var (w, h) in ((int, int)[])[(320, 180), (640, 360), (1920, 1080), (1080, 1920)])
        {
            var fields = new FrameCodeFields(12345, 2, 3, 0xC0DE);
            var grey = new byte[w * h];
            FrameCode.Paint(grey, w, h, fields);
            var reading = _reader.Read(grey, w, h);
            var layout = FrameCode.Layout(w, h);
            Assert.Equal(FrameCode.Bands, reading.Sightings.Length);
            Assert.Empty(reading.Refusals);
            for (var b = 0; b < FrameCode.Bands; b++)
            {
                var (s, band) = (reading.Sightings[b], layout.Band(b));
                Assert.Equal((fields, band.Y, band.Bottom - 1, band.Height, false), (s.Fields, s.FirstRow, s.LastRow, s.Lines, s.Reversed));
                Assert.InRange(s.Module, layout.Module - 0.05, layout.Module + 0.05);
                Assert.InRange(s.Left, band.X + 4 * layout.Module - 0.5, band.X + 4 * layout.Module + 0.5);
                Assert.InRange(s.Right, band.Right - 4 * layout.Module - 0.5, band.Right - 4 * layout.Module + 0.5);
            }
        }
    }

    [Fact]
    public void MirroredAndUpsideDownReadAndAreSaidAndATurnIsTheCallers()
    {
        var fields = new FrameCodeFields(777, 1, 2, 0xABCD);
        const int w = 640, h = 180;
        var grey = new byte[w * h];
        FrameCode.Paint(grey, w, h, fields);

        var mirrored = new byte[grey.Length];
        var turned = new byte[grey.Length];
        var clockwise = new byte[grey.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                mirrored[y * w + (w - 1 - x)] = grey[y * w + x];
                turned[(h - 1 - y) * w + (w - 1 - x)] = grey[y * w + x];
                clockwise[x * h + (h - 1 - y)] = grey[y * w + x];
            }
        foreach (var picture in (byte[][])[mirrored, turned])
            Assert.All(Three(_reader.Read(picture, w, h), fields), s => Assert.True(s.Reversed));
        Assert.All(Three(_reader.Read(turned, w, h, turn: 180), fields), s => Assert.False(s.Reversed));
        // A camera on its side: nothing until the caller says so.
        Assert.Empty(_reader.Read(clockwise, h, w).Sightings);
        var reading = _reader.Read(clockwise, h, w, turn: 270);
        Assert.Equal((w, h), (reading.Width, reading.Height));
        Assert.All(Three(reading, fields), s => Assert.False(s.Reversed));
        Assert.All(Three(_reader.Read(clockwise, h, w, turn: 90), fields), s => Assert.True(s.Reversed));
        Assert.Throws<ArgumentOutOfRangeException>(() => _reader.Read(grey, w, h, turn: 45));
    }

    [Theory]
    [InlineData(-12)]
    [InlineData(-7)]
    [InlineData(-3)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(12)]
    public void ASlopedStripIsReadAlongItsSlope(double degrees)
    {
        var fields = new FrameCodeFields(4000, 3, 5, 0x1234);
        const int w = 700, h = 260;
        var strip = new byte[FrameCode.Modules];
        FrameCode.Strip(fields, strip);
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        var grey = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var (dx, dy) = (x + 0.5 - w / 2.0, y + 0.5 - h / 2.0);
                var (u, v) = (dx * cos + dy * sin, -dx * sin + dy * cos);
                var m = (int)Math.Floor(u / 4 + FrameCode.Modules / 2.0);
                grey[y * w + x] = (byte)(Math.Abs(v) < 16 && m >= 0 && m < strip.Length && strip[m] != 0 ? 220 : 15);
            }
        var reading = _reader.Read(grey, w, h);
        var s = Assert.Single(reading.Sightings);
        Assert.Equal(fields, s.Fields);
        Assert.InRange(Math.Atan(s.Slope) * 180 / Math.PI, degrees - 2.1, degrees + 2.1);
        Assert.InRange((s.FirstRow + s.LastRow) / 2.0, h / 2.0 - 6, h / 2.0 + 6);
    }

    [Fact]
    public void EveryTiltUpToTwelveDegreesReadsAllThreeBands()
    {
        // A quarter of a degree at a time up to five, either way: about there a level line or two still spans a bar, too few to be a sighting.
        var fields = new FrameCodeFields(4000, 3, 5, 0x1234);
        const int w = 640, h = 400;
        for (var quarter = -48; quarter <= 48; quarter++)
        {
            if (Math.Abs(quarter) > 20 && quarter % 4 != 0)
                continue;
            var reading = _reader.Read(Grey(w, h, (fields, w / 2.0, 0.47, quarter / 4.0, false)), w, h);
            Assert.True(reading.Sightings.Length == FrameCode.Bands && reading.Sightings.All(s => s.Fields == fields),
                $"{quarter / 4.0} degrees: {string.Join(", ", reading.Sightings)}; refused {string.Join(", ", reading.Refusals)}");
        }
    }

    [Fact]
    public void APictureLikeTheLastIsReadAlongTheLastsSlopes()
    {
        var a = FrameCode.OfStep(4000, 1, 0xC0DE);
        var b = FrameCode.OfStep(4004, 2, 0xC0DE);
        FrameCodeReading Of(FrameCodeFields said, double degrees, FrameCodeReading? like) =>
            _reader.Read(Grey(1280, 720, (said, 640, 0.9, degrees, false)), 1280, 720, 0, 0, like);
        var before = Of(a, 5, null);
        Three(before, a);
        // The next picture from the same place says as much as a whole search does.
        var next = Of(b, 5, before);
        Three(next, b);
        Assert.Equal(Of(b, 5, null).Sightings.AsEnumerable(), next.Sightings);
        // Moved, it is searched whole; and so it is after a picture that said nothing, or stood level.
        Three(Of(b, -9, before), b);
        Three(Of(b, 5, Of(b, 0, null)), b);
        Three(Of(b, 5, _reader.Read(new byte[1280 * 720], 1280, 720)), b);

        // What it saves is the other slopes: a second output come in at another tilt waits for the next search.
        var one = _reader.Read(Grey(1280, 720, (a, 320, 0.45, 8, false)), 1280, 720);
        var two = Grey(1280, 720, (a, 320, 0.45, 8, false), (b, 960, 0.45, -8, false));
        Assert.All(_reader.Read(two, 1280, 720, 0, 0, one).Sightings, s => Assert.Equal(1, s.Fields.Output));
        Assert.Equal([1, 1, 1, 2, 2, 2], _reader.Read(two, 1280, 720).Sightings.Select(s => s.Fields.Output));
    }

    [Fact]
    public void ADamagedStripKeepsNoOtherOutputsStripFromBeingRead()
    {
        const int w = 1280, h = 420;
        var damaged = new FrameCodeFields(4000, 3, 1, 0x1234);
        var whole = damaged with { Output = 2 };
        foreach (var degrees in (double[])[0, 4, 8, -12])
        {
            var reading = _reader.Read(Grey(w, h, (damaged, 320, 0.47, 0, true), (whole, 960, 0.47, degrees, false)), w, h);
            Assert.Equal([whole, whole, whole], reading.Sightings.Select(s => s.Fields));
            Assert.Equal(FrameCode.Bands, reading.Refusals.Length);
            Assert.All(reading.Refusals, r => Assert.True(r.Reason == FrameCodeRefusal.CheckBitsWrong && r.Right < w / 2.0, $"{degrees} degrees: {r}"));
        }
    }

    [Fact]
    public void ATearAtEveryRowIsTwoWholeCodesAndNeverAThird()
    {
        const int w = 400, h = 144;
        var above = new FrameCodeFields(500, 0, 1, 0xBEEF);
        var below = FrameCode.OfStep(above.Step + 4, above.Output, above.Node);
        var (a, b) = (new byte[w * h], new byte[w * h]);
        FrameCode.Paint(a, w, h, above);
        FrameCode.Paint(b, w, h, below);
        var layout = FrameCode.Layout(w, h);
        for (var tear = 0; tear <= h; tear++)
        {
            var grey = new byte[w * h];
            a.AsSpan(0, tear * w).CopyTo(grey);
            b.AsSpan(tear * w).CopyTo(grey.AsSpan(tear * w));
            var expected = new List<(FrameCodeFields, int, int)>();
            for (var i = 0; i < FrameCode.Bands; i++)
            {
                var band = layout.Band(i);
                if (Math.Min(tear, band.Bottom) - band.Y >= FrameCodeReader.AgreeingLines)
                    expected.Add((above, band.Y, Math.Min(tear, band.Bottom) - 1));
                if (band.Bottom - Math.Max(tear, band.Y) >= FrameCodeReader.AgreeingLines)
                    expected.Add((below, Math.Max(tear, band.Y), band.Bottom - 1));
            }
            var reading = _reader.Read(grey, w, h);
            Assert.Equal(expected, reading.Sightings.Select(s => (s.Fields, s.FirstRow, s.LastRow)));
            Assert.Empty(reading.Refusals);
        }
    }

    [Fact]
    public void TwoFieldsWovenIntoOnePictureAreSaidAndNotRead()
    {
        var f = new FrameCodeFields(900, 0, 1, 0xBEEF);
        var next = FrameCode.OfStep(f.Step + 2, 1, 0xBEEF);
        var reading = Picture(12, y => Drawn((y & 1) == 0 ? f : next, 4, 0.3));
        Assert.Empty(reading.Sightings);
        Assert.Equal(FrameCodeRefusal.Interlaced, reading.Reason);
        Assert.Equal("interlaced: give a progressive capture", FrameCodeReading.Words(reading.Reason));
    }

    [Fact]
    public void TwoOutputsSideBySideAreTwoSightingsByNodeAndOutput()
    {
        var left = Drawn(new FrameCodeFields(10, 0, 2, 7), 3, 0.3);
        var right = Drawn(new FrameCodeFields(11, 0, 1, 7), 3, 0.3);
        var other = Drawn(new FrameCodeFields(12, 0, 3, 5), 3, 0.3);
        var reading = Picture(6, _ => [.. left, .. right, .. other]);
        Assert.Equal([(5, 3, 12), (7, 1, 11), (7, 2, 10)], reading.Sightings.Select(s => (s.Fields.Node, s.Fields.Output, s.Fields.Frame)));
        Assert.Equal([2, 1, 0], reading.Sightings.Select(s => (int)(s.Left / left.Length)));
        Assert.Empty(reading.Refusals);
    }

    // ---- refusals, each by its own reason --------------------------------------------------------------------

    [Fact]
    public void EachRefusalSaysItsOwnReason()
    {
        var f = new FrameCodeFields(31000, 1, 4, 0xC0DE);
        var whole = Drawn(f, 4, 0.3);
        var half = whole.Length / 2;

        Refused(FrameCodeRefusal.NoStrip, "no strip", _ => new double[600]);
        Refused(FrameCodeRefusal.NoStrip, "no strip", _ => [.. Enumerable.Range(0, 600).Select(x => x / 24 % 2 * 200.0)]);
        Refused(FrameCodeRefusal.TooSmall, "too small", _ => Drawn(f, 1.4, 0.1));
        Refused(FrameCodeRefusal.TooFaint, "too faint", _ => Drawn(f, 4, 0.3, dark: 60, light: 66));
        // Two neighbouring frames in one even exposure: where they differ a pair's cells are level, beside pairs that are not.
        var next = Drawn(FrameCode.OfStep(f.Step + 4, f.Output, f.Node), 4, 0.3);
        Refused(FrameCodeRefusal.TooFaint, "too faint", _ => [.. whole.Zip(next, (a, b) => (a + b) / 2)]);
        // The right half outside the picture, the left half outside it, and the right half under black.
        Refused(FrameCodeRefusal.CutOff, "cut off", _ => whole[..half]);
        Refused(FrameCodeRefusal.CutOff, "cut off", _ => whole[half..]);
        Refused(FrameCodeRefusal.CutOff, "cut off", _ => [.. whole[..half], .. new double[half]]);
        Refused(FrameCodeRefusal.LinesDisagree, "lines disagree", y => Drawn(FrameCode.OfStep(f.Step + 5 * y, f.Output, f.Node), 4, 0.3));
        // Two lines that agree are not three.
        Refused(FrameCodeRefusal.LinesDisagree, "lines disagree", y => Drawn(FrameCode.OfStep(f.Step + 5 * (y / 2), f.Output, f.Node), 4, 0.3));

        var strip = new byte[FrameCode.Modules];
        FrameCode.Strip(f, strip);
        (strip[40], strip[41]) = (strip[41], strip[40]);
        Refused(FrameCodeRefusal.CheckBitsWrong, "check bits wrong", _ => Drawn(strip, 4, 0.3, 40, 12, 230));
        Assert.Equal("", FrameCodeReading.Words(FrameCodeRefusal.None));
    }

    [Fact]
    public void AStripUnderTheLeastModuleIsTooSmallAtEverySizeAndOneOverItReads()
    {
        var strip = new byte[FrameCode.Modules];
        for (var hundredths = 105; hundredths <= 180; hundredths += 3)
            for (var n = 0; n < 6; n++)
            {
                var fields = FrameCode.OfStep(40_000 * n + 7 * hundredths, 1 + 9 * n, 0x1357 * n);
                FrameCode.Strip(fields, strip);
                // Sharp, each pixel the light over its width, the strip anywhere on the pixels.
                var line = Drawn(strip, hundredths / 100.0, 0, 40 + n / 6.0, 12, 230);
                foreach (var seen in (double[][])[line, [.. line.Reverse()]])
                {
                    var reading = Picture(8, _ => seen);
                    // At the least itself a line may say either.
                    if (hundredths <= 153)
                        Assert.True(reading is { Sightings.IsEmpty: true, Reason: FrameCodeRefusal.TooSmall }, $"{hundredths / 100.0} pixels a module: {reading.Reason}, not too small");
                    else if (hundredths >= 162)
                        Assert.Equal(fields, Assert.Single(reading.Sightings).Fields);
                    else
                        Assert.All(reading.Sightings, s => Assert.Equal(fields, s.Fields));
                }
            }
    }

    [Fact]
    public void AStripBlurredAwayIsNeverCalledTooSmall()
    {
        // Moving the camera closer would not help: the blur leaves steps finer than its modules, and they are nobody's strip.
        for (var n = 0; n < 60; n++)
            Assert.NotEqual(FrameCodeRefusal.TooSmall, Picture(8, _ => Drawn(FrameCode.OfStep(4000 * n, 4, 0xC0DE), 3 + n % 4, 0.65 + 0.005 * n)).Reason);
    }

    [Fact]
    public void AStripUnderEightLevelsIsTooFaintAndOneJustOverReads()
    {
        var f = new FrameCodeFields(5, 0, 1, 1);
        Assert.Equal(FrameCodeRefusal.TooFaint, Picture(8, _ => Drawn(f, 6, 0, dark: 60, light: 67)).Reason);
        Assert.Equal(f, Assert.Single(Picture(8, _ => Drawn(f, 6, 0, dark: 60, light: 69)).Sightings).Fields);
    }

    [Fact]
    public void NoiseAndStripesNeverReadAsACode()
    {
        var rng = new Pcg32(97);
        var line = new byte[640];
        for (var n = 0; n < 10_000; n++)
        {
            switch (n % 3)
            {
                case 0:
                    foreach (ref var v in line.AsSpan())
                        v = (byte)rng.NextInt(256);
                    break;
                case 1:
                    // Stripes of one to four modules: what looks most like a strip.
                    var module = 2 + rng.NextInt(4);
                    for (int x = 0, lit = 0; x < line.Length; lit ^= 1)
                        for (var end = Math.Min(line.Length, x + module * (1 + rng.NextInt(4))); x < end; x++)
                            line[x] = (byte)(lit * 200);
                    break;
                default:
                    // A real strip whose pairs are all chance.
                    var strip = new byte[FrameCode.Modules];
                    FrameCode.Strip(default, strip);
                    for (var i = 0; i < FrameCode.Pairs; i++)
                    {
                        var a = (byte)rng.NextInt(2);
                        (strip[FrameCode.FirstPairModule + 2 * i], strip[FrameCode.FirstPairModule + 2 * i + 1]) = (a, (byte)(1 - a));
                    }
                    for (var x = 0; x < line.Length; x++)
                        line[x] = (byte)(x / 4 < strip.Length ? strip[x / 4] * 200 : 0);
                    break;
            }
            Assert.NotEqual(FrameCodeRefusal.None, _reader.Line(line).Reason);
        }
        // Whole pictures, the sloped lines too.
        var grey = new byte[320 * 60];
        for (var n = 0; n < 20; n++)
        {
            foreach (ref var v in grey.AsSpan())
                v = (byte)rng.NextInt(256);
            Assert.Empty(_reader.Read(grey, 320, 60).Sightings);
        }
    }

    // ---- making pictures -------------------------------------------------------------------------------------

    private delegate double[] MakeLine(ref Pcg32 rng, FrameCodeFields fields);

    /// <summary>Reads so many lines, each another code: none may say another number, and at least so many must say theirs.</summary>
    private int Lines(string what, int count, int least, MakeLine make)
    {
        var rng = new Pcg32(2024);
        var read = 0;
        for (var n = 0; n < count; n++)
        {
            var fields = Any(ref rng);
            var (reason, said) = _reader.Line(Bytes(make(ref rng, fields)));
            if (reason != FrameCodeRefusal.None)
                continue;
            Assert.Equal(fields, said);
            read++;
        }
        output.WriteLine($"{what}: {read} of {count} read, {least} the least, none wrong");
        Assert.True(read >= least, $"{what}: {read} of {count} read, {least} is the least");
        return read;
    }

    /// <summary>A camera's picture of outputs showing the code at 1280 × 720: each at its place across, half way down, at a scale, tilted by
    /// so many degrees, and with one pair the wrong way round on every line where it is damaged.</summary>
    private static byte[] Grey(int width, int height, params (FrameCodeFields Fields, double Across, double Scale, double Degrees, bool Damaged)[] outputs)
    {
        const int w = 1280, h = 720, finer = 2, share = finer * finer;
        var layout = FrameCode.Layout(w, h);
        var light = new int[width * height];
        var strip = new byte[FrameCode.Modules];
        foreach (var o in outputs)
        {
            FrameCode.Strip(o.Fields, strip);
            if (o.Damaged)
                (strip[40], strip[41]) = (strip[41], strip[40]);
            var (sin, cos) = Math.SinCos(o.Degrees * Math.PI / 180);
            for (var y = 0; y < height * finer; y++)
                for (var x = 0; x < width * finer; x++)
                {
                    var (dx, dy) = (((x + 0.5) / finer - o.Across) / o.Scale, ((y + 0.5) / finer - height / 2.0) / o.Scale);
                    var v = (int)(dy * cos - dx * sin + h / 2.0);
                    var banded = (v >= layout.Top && v < layout.Top + layout.BandHeight) || (v >= layout.Middle && v < layout.Middle + layout.BandHeight)
                        || (v >= layout.Bottom && v < layout.Bottom + layout.BandHeight);
                    if (!banded)
                        continue;
                    var m = (int)Math.Floor((dx * cos + dy * sin + w / 2.0 - layout.X) / layout.Module);
                    if (m >= 0 && m < strip.Length)
                        light[y / finer * width + x / finer] += strip[m];
                }
        }
        return [.. light.Select(l => (byte)(15 + 205 * Math.Min(l, share) / share))];
    }

    private static FrameCodeFields Any(ref Pcg32 rng) =>
        FrameCode.OfStep(rng.NextInt(FrameCode.Steps), rng.NextInt(64), rng.NextInt(65536));

    /// <summary>A line of one strip with a random share of a pixel and of a margin before it.</summary>
    private static double[] Line(ref Pcg32 rng, FrameCodeFields fields, double module, double blur, double dark = 15, double light = 225, Func<double, double>? seen = null)
    {
        var strip = new byte[FrameCode.Modules];
        FrameCode.Strip(fields, strip);
        return Drawn(strip, module, blur, rng.Range(10.0, 40.0), dark, light, seen);
    }

    private static double[] Drawn(FrameCodeFields fields, double module, double blur, double dark = 12, double light = 230)
    {
        var strip = new byte[FrameCode.Modules];
        FrameCode.Strip(fields, strip);
        return Drawn(strip, module, blur, 40, dark, light);
    }

    /// <summary>One line of a strip as a lens and a sensor have it: the modules at their places, a Gaussian blur (a share of a module),
    /// and each pixel the light over its whole width. <paramref name="seen"/> answers where module u starts, in pixels past the margin.</summary>
    private static double[] Drawn(ReadOnlySpan<byte> strip, double module, double blur, double margin, double dark, double light, Func<double, double>? seen = null)
    {
        seen ??= u => u * module;
        var width = (int)Math.Ceiling(seen(FrameCode.Modules) + 2 * margin);
        var fine = new double[width * Finer];
        for (var m = 0; m < FrameCode.Modules; m++)
        {
            if (strip[m] == 0)
                continue;
            var (from, to) = ((margin + seen(m)) * Finer, (margin + seen(m + 1)) * Finer);
            for (var x = (int)from; x < Math.Min(fine.Length, Math.Ceiling(to)); x++)
                fine[x] += Math.Min(to, x + 1) - Math.Max(from, x);
        }
        var sigma = blur * module * Finer;
        if (sigma > 0)
        {
            var reach = (int)Math.Ceiling(3.5 * sigma);
            var weights = new double[2 * reach + 1];
            for (var i = -reach; i <= reach; i++)
                weights[i + reach] = Math.Exp(-0.5 * i * i / (sigma * sigma));
            var all = weights.Sum();
            var soft = new double[fine.Length];
            for (var x = 0; x < fine.Length; x++)
            {
                var sum = 0.0;
                for (var i = Math.Max(0, x - reach); i <= Math.Min(fine.Length - 1, x + reach); i++)
                    sum += fine[i] * weights[i - x + reach];
                soft[x] = sum / all;
            }
            fine = soft;
        }
        var line = new double[width];
        for (var x = 0; x < width; x++)
        {
            var sum = 0.0;
            for (var i = 0; i < Finer; i++)
                sum += fine[x * Finer + i];
            line[x] = dark + (light - dark) * sum / Finer;
        }
        return line;
    }

    private static byte[] Bytes(double[] line) => [.. line.Select(v => (byte)Math.Clamp(Math.Round(v), 0, 255))];

    private static byte[] Rows(int rows, Func<int, double[]> line) => [.. Enumerable.Range(0, rows).SelectMany(y => Bytes(line(y)))];

    private FrameCodeReading Picture(int rows, Func<int, double[]> line) => _reader.Read(Rows(rows, line), line(0).Length, rows);

    private void Refused(FrameCodeRefusal reason, string words, Func<int, double[]> line)
    {
        var reading = Picture(12, line);
        Assert.Empty(reading.Sightings);
        Assert.Equal(reason, reading.Reason);
        Assert.Equal(words, FrameCodeReading.Words(reading.Reason));
    }

    private static IEnumerable<FrameCodeSighting> Three(FrameCodeReading reading, FrameCodeFields fields)
    {
        Assert.Equal(FrameCode.Bands, reading.Sightings.Length);
        Assert.All(reading.Sightings, s => Assert.Equal(fields, s.Fields));
        return reading.Sightings;
    }
}
