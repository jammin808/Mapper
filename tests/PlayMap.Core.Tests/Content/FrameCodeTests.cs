using System.Numerics;
using PlayMap.Core.Content;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Content;

/// <summary>The frame code's number, bits and bands: its golden codes, its frame against the show frame every generator counts, one
/// payload bit changed by a whole frame's step at every step there is, one white in every pair, the check's six bits of distance over
/// all the errors that proves, the node's tag, and where the bands lie at each raster.</summary>
public sealed class FrameCodeTests
{
    [Theory]
    [InlineData(0, 0, 0, 0x0000, 0x0000000000UL, 0x04CE)]
    [InlineData(12345, 2, 3, 0xC0DE, 0x2825C3C0DEUL, 0x0C15)]
    [InlineData(65535, 3, 63, 0xFFFF, 0x8000BFFFFFUL, 0x83D6)]
    public void TheGoldenCodesHoldTheLayoutAndItsCheck(int frame, int quarter, int output, int node, ulong payload, int check)
    {
        var fields = new FrameCodeFields(frame, quarter, output, node);
        Assert.Equal(payload, FrameCode.Payload(fields));
        Assert.Equal(check, FrameCode.Check(payload));
        Assert.True(FrameCode.TryDecode((payload << 16) | (uint)check, out var read));
        Assert.Equal(fields, read);
        Assert.False(FrameCode.TryDecode((payload << 16) | (uint)(check ^ 1), out _));
    }

    [Theory]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(60000.0 / 1001)]
    [InlineData(60)]
    [InlineData(120)]
    public void TheFrameIsTheShowFrameAndTheQuarterItsQuarterForHours(double rate)
    {
        var rng = new Pcg32(7);
        for (var i = 0; i < 200_000; i++)
        {
            // Any instant of twelve hours, in the leader's whole nanoseconds.
            var seconds = (long)(rng.NextDouble() * 12 * 3600 * 1e9) / 1e9;
            var step = FrameCode.StepAt(seconds, rate);
            // The show frame as the renderer counts it.
            var showFrame = (long)Math.Floor(Math.Max(0, seconds) * rate + 1e-6);
            Assert.Equal(showFrame, step >> 2);
            Assert.Equal((int)(showFrame & 0xFFFF), FrameCode.At(seconds, rate, 1, 1).Frame);
        }
        // An instant on a quarter's own boundary, rounded to a nanosecond, is that quarter, never the one before.
        for (var step = 0L; step < 12 * 3600 * 4 * (long)rate; step += 997)
            Assert.Equal(step, FrameCode.StepAt((long)Math.Round(step / (4 * rate) * 1e9) / 1e9, rate));
        Assert.Equal(0, FrameCode.StepAt(-3, rate));
    }

    [Fact]
    public void AWholeFramesStepChangesOnePayloadBitAtEveryStepTheWrapIncluded()
    {
        for (var step = 0; step < FrameCode.Steps; step++)
        {
            var here = FrameCode.OfStep(step, 5, 0xBEEF);
            var payload = FrameCode.Payload(here);
            Assert.Equal(step, here.Step);
            Assert.True(FrameCode.TryDecode(FrameCode.Code(here), out var read) && read == here);
            var frameOn = FrameCode.Payload(FrameCode.OfStep(step + 4, 5, 0xBEEF));
            if (BitOperations.PopCount(payload ^ frameOn) != 1)
                Assert.Fail($"step {step} to {step + 4} changes {BitOperations.PopCount(payload ^ frameOn)} payload bits");
            // A quarter's step changes one, and at a frame's boundary the frame's bit as well.
            var quarterOn = FrameCode.Payload(FrameCode.OfStep(step + 1, 5, 0xBEEF));
            Assert.Equal((step & 3) == 3 ? 2 : 1, BitOperations.PopCount(payload ^ quarterOn));
        }
        Assert.Equal(0, FrameCode.OfStep(FrameCode.Steps, 0, 0).Step);
    }

    [Fact]
    public void EveryPairHasOneWhiteAndTheGuardsStandWhereTheReaderLooks()
    {
        Assert.Equal(131, FrameCode.Modules);
        var rng = new Pcg32(11);
        var strip = new byte[FrameCode.Modules];
        for (var n = 0; n < 2000; n++)
        {
            var fields = Any(ref rng);
            FrameCode.Strip(fields, strip);
            Assert.Equal([0, 0, 0, 0, 1, 1, 1, 1, 0, 0], strip[..10]);
            Assert.Equal([0, 0, 0, 1, 1, 0, 0, 0, 0], strip[^9..]);
            var code = 0UL;
            for (var i = 0; i < FrameCode.Pairs; i++)
            {
                var (a, b) = (strip[FrameCode.FirstPairModule + 2 * i], strip[FrameCode.FirstPairModule + 2 * i + 1]);
                Assert.Equal(1, a + b);
                code = (code << 1) | a;
            }
            Assert.Equal(FrameCode.Code(fields), code);
            // The start's four whites occur nowhere else, read either way.
            var word = string.Concat(strip);
            Assert.Equal(word.IndexOf("1111", StringComparison.Ordinal), word.LastIndexOf("1111", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void AnySetOfUpToFiveWrongBitsIsCaught()
    {
        // The check is linear past its start value, so a set of wrong bits passes exactly when their syndromes sum to nothing: no two
        // sets of at most two and at most three bits may have one sum.
        var syndromes = new int[FrameCode.Pairs];
        for (var i = 0; i < FrameCode.PayloadBits; i++)
            syndromes[i] = FrameCode.Check(1UL << i) ^ FrameCode.Check(0);
        for (var i = 0; i < FrameCode.CheckBits; i++)
            syndromes[FrameCode.PayloadBits + i] = 1 << i;
        var small = new HashSet<int> { 0 };
        for (var a = 0; a < syndromes.Length; a++)
        {
            Assert.True(small.Add(syndromes[a]), $"bit {a} wrong is another set of at most two");
            for (var b = 0; b < a; b++)
                Assert.True(small.Add(syndromes[a] ^ syndromes[b]), $"bits {a}, {b} wrong are another set of at most two");
        }
        Assert.Equal(1 + 56 + 1540, small.Count);
        for (var a = 0; a < syndromes.Length; a++)
            for (var b = 0; b < a; b++)
                for (var c = 0; c < b; c++)
                    if (small.Contains(syndromes[a] ^ syndromes[b] ^ syndromes[c]))
                        Assert.Fail($"bits {a}, {b}, {c} wrong sum to a set of at most two: five wrong bits pass the check");
    }

    [Fact]
    public void ACodeWithUpToFiveBitsFlippedNeverReads()
    {
        var rng = new Pcg32(13);
        for (var n = 0; n < 50_000; n++)
        {
            var code = FrameCode.Code(Any(ref rng));
            var wrong = 0UL;
            var bits = 1 + rng.NextInt(5);
            while (BitOperations.PopCount(wrong) < bits)
                wrong |= 1UL << rng.NextInt(FrameCode.Pairs);
            Assert.False(FrameCode.TryDecode(code ^ wrong, out _));
        }
        Assert.False(FrameCode.TryDecode(FrameCode.Code(default) | (1UL << 60), out _));
    }

    [Fact]
    public void AFieldPastItsBitsIsRefusedNeverWrapped()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameCode.Payload(new FrameCodeFields(65536, 0, 1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameCode.Payload(new FrameCodeFields(0, 4, 1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameCode.Payload(new FrameCodeFields(0, 0, 64, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameCode.Payload(new FrameCodeFields(0, 0, 1, 0x10000)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameCode.Payload(new FrameCodeFields(-1, 0, 1, 1)));
        Assert.Equal("output 64 is past the frame code's 63", FrameCode.Refusal(1920, 1080, 64));
        Assert.Equal("", FrameCode.Refusal(1920, 1080, 63));
    }

    [Fact]
    public void ANodesTagIsTheEndOfItsIdOrItsHashAndNeverNone()
    {
        Assert.Equal(0xC0DE, FrameCode.NodeTag("1a2bc0de"));
        Assert.Equal(0xC0DE, FrameCode.NodeTag("1A2BC0DE"));
        Assert.Equal(0, FrameCode.NodeTag(""));
        Assert.Equal(0, FrameCode.NodeTag(null));
        Assert.Equal(0x6789, FrameCode.NodeTag("123456789"));
        // An id whose end is not hexadecimal, or shorter than four characters, is hashed.
        Assert.Equal((int)(Core.Phone.Crc32.Of("stage-left"u8) & 0xFFFF), FrameCode.NodeTag("stage-left"));
        Assert.Equal((int)(Core.Phone.Crc32.Of("abc"u8) & 0xFFFF), FrameCode.NodeTag("abc"));
        Assert.NotEqual(0, FrameCode.NodeTag("1a2b0000"));
        Assert.Equal(("C0DE", "00FF", "none"), (FrameCode.NodeWord(0xC0DE), FrameCode.NodeWord(0xFF), FrameCode.NodeWord(0)));
    }

    [Theory]
    [InlineData(1280, 720, 5)]
    [InlineData(1920, 1080, 8)]
    [InlineData(3072, 3072, 12)]
    [InlineData(3840, 2160, 16)]
    [InlineData(320, 180, 2)]
    [InlineData(292, 54, 2)]
    [InlineData(582, 300, 3)]
    [InlineData(583, 300, 4)]
    [InlineData(1080, 1920, 4)]
    public void TheBandsLieInsideTheRasterAtWholePixels(int width, int height, int module)
    {
        Assert.Equal("", FrameCode.Refusal(width, height, 1));
        var layout = FrameCode.Layout(width, height);
        Assert.Equal((module, height / 18, module * 131), (layout.Module, layout.BandHeight, layout.BandWidth));
        Assert.True(layout.X >= 0 && layout.X + layout.BandWidth <= width);
        Assert.InRange(layout.X + layout.BandWidth / 2.0 - width / 2.0, -0.5, 0.5);
        Assert.True(layout.Top >= 0 && layout.Top + layout.BandHeight < layout.Middle && layout.Middle + layout.BandHeight < layout.Bottom);
        Assert.Equal(height * 96 / 100, layout.Band(2).Bottom);

        var grey = new byte[width * height];
        Array.Fill(grey, (byte)77);
        var fields = new FrameCodeFields(4321, 1, 9, 0xA5A5);
        FrameCode.Paint(grey, width, height, fields, black: 10, white: 200);
        var strip = new byte[FrameCode.Modules];
        FrameCode.Strip(fields, strip);
        var painted = 0;
        for (var b = 0; b < FrameCode.Bands; b++)
        {
            var rect = layout.Band(b);
            for (var y = rect.Y; y < rect.Bottom; y++)
                for (var x = 0; x < rect.Width; x++, painted++)
                    if (grey[y * width + rect.X + x] != (strip[x / module] != 0 ? 200 : 10))
                        Assert.Fail($"band {b}, pixel {x}, row {y}");
        }
        Assert.Equal(width * height - painted, grey.Count(g => g == 77));
    }

    [Fact]
    public void ARasterTooSmallIsRefusedInWords()
    {
        Assert.Equal("too narrow for a frame code: 292 pixels across is the least", FrameCode.Refusal(291, 200, 1));
        Assert.Equal("too short for a frame code: 54 rows is the least", FrameCode.Refusal(1920, 53, 1));
        Assert.Throws<ArgumentException>(() => FrameCode.Layout(200, 200));
    }

    [Fact]
    public void TheKindKeepsTheLeadersClockAndMayFlashAndTakesNoPrecisionWarning()
    {
        var kind = GeneratorCatalog.Find("pattern.framecode")!;
        Assert.Equal(("pattern", true, 0), (kind.Family, kind.Animated, kind.Params.Count));
        var traits = GeneratorTraits.Of("pattern.framecode");
        Assert.Equal((TimeClass.Pure, true, false, false), (traits.Time, traits.MayFlash, traits.ReadsAudio, traits.DrawsBindings));
        Assert.True(GeneratorTraits.OnLeaderClock("pattern.framecode"));
        // RETIME moves nothing of it, so a warning whose fix is RETIME would have no answer.
        Assert.False(ContentTime.PrecisionLost("pattern.framecode", 1e6));
    }

    private static FrameCodeFields Any(ref Pcg32 rng) =>
        FrameCode.OfStep(rng.NextInt(FrameCode.Steps), rng.NextInt(64), rng.NextInt(65536));
}
