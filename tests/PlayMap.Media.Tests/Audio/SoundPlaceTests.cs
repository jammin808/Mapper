using System.Globalization;
using System.Runtime.InteropServices;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Numerics;
using PlayMap.Media.Audio;
using PlayMap.Media.Optimise;
using PlayMap.Tests;
using Xunit.Abstractions;

namespace PlayMap.Media.Tests.Audio;

/// <summary>Sound is heard beside its picture. Every file here is made of samples known before it was made, put at instants known before it was
/// made: what is heard at each instant is compared with those, never with another answer of the decoder's.</summary>
public sealed class SoundPlaceTests(ITestOutputHelper log) : IDisposable
{
    private const int Rate = FfmpegAudioDecoder.SampleRate;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-soundplace-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string At(string name) => Path.Combine(_folder.FullName, name);

    /// <summary>Noise no two samples of which can be taken for each other, as interleaved stereo.</summary>
    private static short[] Noise(double seconds, ulong seed)
    {
        var random = new Pcg32(seed);
        var noise = new short[(int)(seconds * Rate) * 2];
        for (var i = 0; i < noise.Length; i++)
            noise[i] = (short)((random.NextUInt() >> 16) - 32768);
        return noise;
    }

    /// <summary>A WAV of the samples, begun so long after the file's other parts.</summary>
    private string[] Raw(short[] stereo, string name, double lateS = 0)
    {
        using (var file = new BinaryWriter(File.Create(At(name))))
        {
            file.Write("RIFF"u8);
            file.Write(36 + stereo.Length * 2);
            file.Write("WAVEfmt "u8);
            file.Write(16);
            file.Write((short)1);
            file.Write((short)2);
            file.Write(Rate);
            file.Write(Rate * 4);
            file.Write((short)4);
            file.Write((short)16);
            file.Write("data"u8);
            file.Write(stereo.Length * 2);
            file.Write(MemoryMarshal.AsBytes(stereo.AsSpan()));
        }
        return ["-itsoffset", lateS.ToString(CultureInfo.InvariantCulture), "-i", At(name)];
    }

    private static string[] Picture(double seconds, double lateS = 0) =>
        ["-itsoffset", lateS.ToString(CultureInfo.InvariantCulture), "-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"testsrc2=s=64x64:r=25:d={seconds}")];

    /// <summary>How each container keeps the samples as they are; in packets of ten milliseconds where its times are milliseconds.</summary>
    private static string[] Kept(string name) => Path.GetExtension(name) switch
    {
        ".ts" => ["-c:a", "s302m", "-strict", "-2", "-af", "asetnsamples=n=480"],
        ".mov" => ["-c:a", "alac"],
        _ => ["-c:a", "pcm_s16le", "-af", "asetnsamples=n=480"],
    };

    /// <summary>The time a packet is decoded at, for one whose own is changed: FFmpeg writes another time where a packet's own is before that. Matroska
    /// keeps none; a transport stream's stay as they are.</summary>
    private static string Decoded(string name) => Path.GetExtension(name) == ".ts" ? "DTS" : "PTS-4/TB";

    private string Make(string name, params string[][] parts)
    {
        TestMedia.Run([.. parts.SelectMany(p => p), At(name)]);
        return At(name);
    }

    private static float[] Read(FfmpegAudioDecoder decoder, int frames)
    {
        var heard = new float[frames * 2];
        var read = decoder.Read(heard);
        return heard[..(read * 2)];
    }

    private static float[] All(string file)
    {
        using var decoder = new FfmpegAudioDecoder(file);
        var heard = new List<float>();
        while (Read(decoder, 1000) is { Length: > 0 } block)
            heard.AddRange(block);
        return [.. heard];
    }

    /// <summary>What was heard from a sample on is what <paramref name="timeline"/> has there, sample for sample.</summary>
    private static void Same(float[] heard, short[] timeline, long from, string what)
    {
        for (var i = 0; i < heard.Length; i++)
        {
            var at = from * 2 + i;
            var want = at < timeline.Length ? timeline[at] / 32768f : 0;
            if (heard[i] != want)
                Assert.Fail($"{what}: sample {at / 2} ({at / 2 * 1000.0 / Rate:0.00} ms), {i / 2} after the first: {heard[i]} heard, {want} is there");
        }
    }

    /// <summary>A straight read, a skip, and seeks to each place asked, the file read to its end before each: every one hears the timeline.</summary>
    private static void HeardAs(string file, short[] timeline, params long[] places)
    {
        var name = Path.GetFileName(file);
        var all = All(file);
        Same(all, timeline, 0, name + " read");
        Assert.Equal(timeline.Length, all.Length);
        foreach (var place in places)
        {
            using var skipping = new FfmpegAudioDecoder(file);
            Assert.Equal(place, skipping.Skip(place));
            Same(Read(skipping, 3000), timeline, place, $"{name} skipped to {place}");
            long rest;
            do
                rest = skipping.Skip(Rate);
            while (rest > 0);
            Assert.True(skipping.EndOfStream);
            skipping.Seek(FfmpegAudioDecoder.SampleToNs(place));
            Assert.Equal(place, skipping.PositionSamples);
            var heard = Read(skipping, 3000);
            Assert.Equal((int)Math.Clamp(timeline.Length / 2 - place, 0, 3000), heard.Length / 2);
            Same(heard, timeline, place, $"{name} sought {place}");
        }
    }

    /// <summary>Where a file says its sound ends: within a packet of the last sample, or at the file's own end where it keeps no other.</summary>
    private static void Ends(FfmpegAudioDecoder decoder, long soundNs, long fileNs) =>
        Assert.InRange(decoder.DurationNs - (Path.GetExtension(decoder.Path) == ".mkv" ? fileNs : soundNs), -10_000_000, 1);

    /// <summary>Samples put on a silent timeline, each at its own first sample; what lies before the timeline is not on it.</summary>
    private static short[] Timeline(params (long At, short[] Stereo)[] parts)
    {
        var timeline = new short[parts.Max(p => p.At * 2 + p.Stereo.Length)];
        foreach (var (at, stereo) in parts)
        {
            var cut = (int)Math.Max(0, -at * 2);
            stereo.AsSpan(cut).CopyTo(timeline.AsSpan((int)Math.Max(0, at * 2)));
        }
        return timeline;
    }

    /// <summary>A film whose sound starts after its picture: silence of the real length, then the sound, however the place is reached.</summary>
    [Theory]
    [InlineData("late.mov")]
    [InlineData("late.mkv")]
    [InlineData("late.ts")]
    public void SoundThatBeginsAfterItsPictureIsHeardWhereItBegins(string name)
    {
        TestMedia.Ensure();
        var noise = Noise(2, 1);
        var film = Make(name, Picture(3), Raw(noise, "noise.wav", 0.52), ["-c:v", "mpeg4"], Kept(name));
        const long Begins = Rate * 52 / 100;
        var heard = All(film);
        log.WriteLine($"{name}: first sound at {Array.FindIndex(heard, s => s != 0) / 2 * 1000.0 / Rate:0.00} ms");
        HeardAs(film, Timeline((Begins, noise)), 0, 1, Begins / 2, Begins - 1, Begins, Begins + 1, Rate * 2);
        using var decoder = new FfmpegAudioDecoder(film);
        Ends(decoder, 2_520_000_000, 3_000_000_000);
    }

    /// <summary>A film whose sound starts first: its media time begins with its picture, and what sounds before that is not heard.</summary>
    [Theory]
    [InlineData("early.mov")]
    [InlineData("early.mkv")]
    [InlineData("early.ts")]
    public void SoundBeforeThePictureIsNotHeard(string name)
    {
        TestMedia.Ensure();
        var noise = Noise(2, 2);
        var film = Make(name, Picture(2, 0.4), Raw(noise, "noise.wav"), ["-c:v", "mpeg4"], Kept(name));
        HeardAs(film, Timeline((-Rate * 4 / 10, noise)), 0, 1, Rate, Rate * 3 / 2);
        using var decoder = new FfmpegAudioDecoder(film);
        Ends(decoder, 1_600_000_000, 2_000_000_000);
    }

    /// <summary>A sound alone begins with its own first instant, whatever its container says that is, and the picture on its cover is none.</summary>
    [Fact]
    public void ACoverIsNoPictureToBeBeside()
    {
        TestMedia.Ensure();
        var noise = Noise(1, 3);
        var file = Make("cover.m4a", Raw(noise, "noise.wav", 0.5), ["-i", TestMedia.Clip("still.png"), "-map", "0", "-map", "1", "-c:a", "alac", "-c:v", "png", "-disposition:v:0", "attached_pic"]);
        HeardAs(file, noise, 0, 1, Rate / 2);
        using var decoder = new FfmpegAudioDecoder(file);
        Assert.Equal(1_000_000_000, decoder.DurationNs);
    }

    /// <summary>The silence before a late sound has its whole length.</summary>
    [Fact]
    public void ALateStartIsAsLongAsItIs()
    {
        TestMedia.Ensure();
        var noise = Noise(0.5, 4);
        var film = Make("verylate.mov", Picture(1), Raw(noise, "noise.wav", 20), ["-c:v", "mpeg4", "-c:a", "alac"]);
        HeardAs(film, Timeline((20L * Rate, noise)), 0, 5L * Rate, 20L * Rate - 1, 20L * Rate);
    }

    /// <summary>A seek in a packed sound gives what a straight read gives there: a packet leans on those before it, so the reading begins earlier.</summary>
    [Theory]
    [InlineData("a.mp4", "aac")]
    [InlineData("a.mkv", "aac")]
    [InlineData("m.mp3", "libmp3lame")]
    [InlineData("o.webm", "libopus")]
    [InlineData("v.ogg", "libvorbis")]
    public void ASeekInAPackedSoundHearsWhatAStraightReadDoes(string name, string codec)
    {
        TestMedia.Ensure();
        // A tone that rises all the way: noise is made up afresh by some decoders at each reading.
        var sweep = new short[Rate * 3 * 2];
        for (var n = 0; n < sweep.Length / 2; n++)
            sweep[n * 2] = sweep[n * 2 + 1] = (short)(16_000 * Math.Sin(2 * Math.PI * (300 + 500.0 * n / Rate) * n / Rate));
        var file = Make(name, Raw(sweep, "sweep.wav"), ["-c:a", codec, "-b:a", "192k"], codec == "aac" ? ["-aac_pns", "0"] : []);
        var all = All(file);
        using var decoder = new FfmpegAudioDecoder(file);
        double worst = 0;
        foreach (var place in (int[])[0, 100, Rate / 3, Rate, Rate + 1, Rate * 2, Rate * 2 + 777])
        {
            decoder.Seek(FfmpegAudioDecoder.SampleToNs(place));
            var heard = Read(decoder, 4800);
            // A container's milliseconds may put a packet half of one from its place.
            var best = double.MaxValue;
            for (var by = -48; by <= 48; by++)
                best = Math.Min(best, Enumerable.Range(0, heard.Length).Max(i => (place + by) * 2 + i is >= 0 and var at ? Math.Abs(heard[i] - all[at]) : 0));
            worst = Math.Max(worst, best);
        }
        log.WriteLine($"{name}: {worst:0.000000}");
        // Opus carries a little of its past on; the others nothing.
        Assert.True(worst < (codec == "libopus" ? 0.06 : 0.001), $"{worst} from the straight read");
    }

    /// <summary>What leaves some of a file's packets out, by their number.</summary>
    private static string[] Without(string packets) => ["-bsf:a", $"noise=drop={packets}"];

    /// <summary>A stretch of a file's packets gone: silence of its length, and what follows it where it was. Reads, skips and seeks before it,
    /// into it and after it hear the same.</summary>
    [Theory]
    [InlineData("hole.mkv", 480, 40, 120)]
    [InlineData("hole.ts", 480, 40, 120)]
    [InlineData("hole.mov", 4096, 4, 12)]
    [InlineData("flac.mkv", 4800, 4, 12)]
    public void AHoleIsSilenceOfItsLength(string name, int packet, int from, int until)
    {
        TestMedia.Ensure();
        var noise = Noise(2, 5);
        var gone = $"gte(n\\,{from})*lt(n\\,{until})";
        var file = Make(name, Raw(noise, "noise.wav"), name == "flac.mkv" ? ["-c:a", "flac", "-af", "asetnsamples=n=4800"] : Kept(name), Without(gone));
        var (begins, ends) = (from * packet, until * packet);
        log.WriteLine($"{name}: {All(file).Length / 2 * 1000.0 / Rate:0.00} ms of 2000 heard");
        noise.AsSpan(begins * 2, (ends - begins) * 2).Clear();
        HeardAs(file, noise, begins - 1000, begins - 1, begins, begins + 1, (begins + ends) / 2, ends - 2000, ends - 1, ends, ends + 1, ends + 1000);
    }

    /// <summary>A recording that was never closed states no length: a hole in it is as long as its times say, however little of the file there is.
    /// </summary>
    [Fact]
    public void AHoleInAFileOfNoStatedLengthIsAsLongAsItIs()
    {
        TestMedia.Ensure();
        var noise = Noise(4, 21);
        var file = Make("open.mkv", Raw(noise, "noise.wav"), Kept("open.mkv"), ["-bsf:a", "setts=ts=TS+if(gte(N\\,200)\\,60/TB\\,0)", "-live", "1"]);
        HeardAs(file, Timeline((0, noise[..(Rate * 4)]), (62L * Rate, noise[(Rate * 4)..])), Rate, 30L * Rate, 62L * Rate + 5);
    }

    /// <summary>Silence of an hour is counted: it costs no wait, no memory and no decoding.</summary>
    [Fact]
    public void AnHourOfSilenceCostsNothing()
    {
        TestMedia.Ensure();
        var noise = Noise(2, 6);
        var file = Make("hour.mkv", Raw(noise, "noise.wav"), Kept("hour.mkv"), ["-bsf:a", "setts=ts=TS+if(gte(N\\,100)\\,3600/TB\\,0)"]);
        using var decoder = new FfmpegAudioDecoder(file);
        Same(Read(decoder, Rate), noise[..(Rate * 2)], 0, "before it");
        var (room, decoded) = (decoder.Room, decoder.FramesDecoded);
        Assert.Equal(Rate, Read(decoder, Rate).Count(s => s == 0) / 2);
        Assert.Equal(3598L * Rate, decoder.Skip(3598L * Rate));
        Assert.Equal((room, decoded, 3600L * Rate), (decoder.Room, decoder.FramesDecoded, decoder.PositionSamples));
        Assert.Equal(Rate, Read(decoder, Rate).Count(s => s == 0) / 2);
        Same(Read(decoder, Rate), noise[(Rate * 2)..], 0, "after it");
        decoder.Seek(1_800_000_000_000);
        Assert.All(Read(decoder, Rate), s => Assert.Equal(0f, s));
        Assert.InRange(decoder.Room, 1, Rate);
        // An output that falls behind seeks many times in it: of the file, what the silence lies between is read.
        decoded = decoder.FramesDecoded;
        for (var second = 1700; second < 1800; second++)
        {
            decoder.Seek(second * 1_000_000_000L);
            Assert.All(Read(decoder, 100), s => Assert.Equal(0f, s));
        }
        Assert.InRange(decoder.FramesDecoded - decoded, 0, 100 * 480);
        decoder.Skip(3601L * Rate - decoder.PositionSamples);
        Same(Read(decoder, Rate), noise[(Rate * 2)..], 0, "after it, from a seek into it");
    }

    /// <summary>Once it has begun, reading allocates nothing, through a hole and out of it too.</summary>
    [Fact]
    public void ReadingThroughAHoleAllocatesNothing()
    {
        TestMedia.Ensure();
        using var decoder = new FfmpegAudioDecoder(Make("hole.mkv", Raw(Noise(2, 12), "noise.wav"), Kept("hole.mkv"), Without("gte(n\\,40)*lt(n\\,120)")));
        var block = new float[960];
        Assert.Equal(480, decoder.Read(block));
        var (read, before) = (0, Allocations.Start());
        for (var i = 0; i < 180; i++)
            read += decoder.Read(block);
        Assert.Equal((0, 180 * 480), (Allocations.Since(before), read));
    }

    /// <summary>The optimised version of a film, whose sound the air plays where the film itself is gone, has its sound where the film has it.</summary>
    [Theory]
    [InlineData("late.mov", 0, 0.52)]
    [InlineData("early.mov", 0.4, 0)]
    public void AVersionsSoundIsWhereItsFilmsIs(string name, double picture, double sound)
    {
        TestMedia.Ensure();
        var noise = Noise(2, 13);
        var film = Make(name, Picture(2, picture), Raw(noise, "noise.wav", sound), ["-c:v", "mpeg4"], Kept(name));
        using var plain = new Optimise.PlainHap(HapCodec.Hap);
        var made = HapTranscode.Run(new HapTranscodeRequest(film, At("version.mov"), HapCodec.Hap), plain.Encode, null, null, CancellationToken.None);
        Assert.Equal("alac copied", made.Audio);
        HeardAs(At("version.mov"), Timeline(((long)Math.Round((sound - picture) * Rate), noise)), 0, Rate);
    }

    /// <summary>Two recordings joined whose second begins before the first has ended: beside a picture what both hold is heard once where it is under
    /// a second, and the second goes on where its times say; a sound alone has nothing to be beside, and all of both is heard.</summary>
    [Theory]
    [InlineData(true, 1.8, 0.2)]
    [InlineData(false, 1.8, 0)]
    [InlineData(true, 0.8, 0)]
    [InlineData(false, 0.8, 0)]
    public void SoundThatOverlapsIsPassedByOnlyBesideAPicture(bool film, double begins, double passed)
    {
        TestMedia.Ensure();
        var (first, second) = (Noise(2, 7), Noise(2, 8));
        string[] picture = film ? Picture(2) : [], coded = film ? ["-c:v", "mpeg4"] : [], plain = ["-muxdelay", "0", "-muxpreload", "0"];
        var a = Make("a.ts", picture, Raw(first, "a.wav"), coded, Kept(".ts"), plain);
        var b = Make("b.ts", picture, Raw(second, "b.wav"), coded, Kept(".ts"), plain, ["-output_ts_offset", begins.ToString(CultureInfo.InvariantCulture)]);
        File.WriteAllBytes(At("both.ts"), [.. File.ReadAllBytes(a), .. File.ReadAllBytes(b)]);
        var heard = All(At("both.ts"));
        Same(heard, [.. first, .. second[(int)Math.Round(passed * Rate * 2)..]], 0, "both.ts");
        Assert.Equal((int)Math.Round((4 - passed) * Rate), heard.Length / 2);
    }

    /// <summary>Times that begin again in the middle of a file silence nothing: the sound goes on from where it is, however short what was joined.</summary>
    [Theory]
    [InlineData(2, 2)]
    [InlineData(3, 0.8)]
    public void TimesThatBeginAgainDoNotSilenceTheRest(int count, double seconds)
    {
        TestMedia.Ensure();
        var parts = Enumerable.Range(0, count).Select(n => Noise(seconds, 9 + (ulong)n)).ToArray();
        File.WriteAllBytes(At("both.ts"), [.. parts.SelectMany((p, n) => File.ReadAllBytes(Make($"{n}.ts", Raw(p, $"{n}.wav"), Kept(".ts"))))]);
        var heard = All(At("both.ts"));
        Same(heard, [.. parts.SelectMany(p => p)], 0, "both.ts");
        Assert.Equal((int)(Rate * seconds) * count, heard.Length / 2);
    }

    /// <summary>Joined parts of an Ogg, each shorter than the second a time is weighed by: all of them is heard, from the first sample, after the seek
    /// to it that an output begins with too.</summary>
    [Theory]
    [InlineData("flac", 0.5)]
    [InlineData("flac", 0.95)]
    [InlineData("libvorbis", 0.5)]
    [InlineData("libvorbis", 0.95)]
    [InlineData("libopus", 0.5)]
    public void ShortPartsOfAnOggAreAllHeard(string codec, double seconds)
    {
        TestMedia.Ensure();
        var (first, second) = (Noise(seconds, 40), Noise(3, 41));
        byte[] Part(short[] noise, string name) => File.ReadAllBytes(Make(name + ".ogg", Raw(noise, name + ".wav"), ["-c:a", codec]));
        File.WriteAllBytes(At("both.ogg"), [.. Part(first, "a"), .. Part(second, "b")]);
        foreach (var sought in (bool[])[false, true])
        {
            using var decoder = new FfmpegAudioDecoder(At("both.ogg"));
            if (sought)
                decoder.Seek(0);
            var heard = Read(decoder, 5 * Rate);
            Assert.InRange(heard.Length / 2 / (double)Rate, seconds + 2.98, seconds + 3.02);
            Assert.InRange(Array.FindIndex(heard, s => Math.Abs(s) > 0.05f) / 2, 0, Rate / 50);
            if (codec == "flac")
                Same(heard, [.. first, .. second], 0, "both.ogg");
        }
    }

    /// <summary>A stream recorded while it ran, its headers and then its pages from where the recorder joined it: all of it is heard from its first
    /// sample on, whatever its pages hold, though its first page is counted from 0 and the next ones from the stream's beginning.</summary>
    [Theory]
    [InlineData(20_000, 5)]
    [InlineData(200_000, 5)]
    [InlineData(1_000_000, 5)]
    [InlineData(1_000_000, 1)]
    public void AnOggJoinedWhileItRanIsAllHeard(int page, int joined)
    {
        TestMedia.Ensure();
        var noise = Noise(12, 49);
        var stream = File.ReadAllBytes(Make("stream.ogg", Raw(noise, "noise.wav"), ["-c:a", "flac", "-page_duration", page.ToString(CultureInfo.InvariantCulture)]));
        var recorded = new List<byte>();
        for (var at = 0; at < stream.Length;)
        {
            var parts = stream.AsSpan(at + 27, stream[at + 26]);
            var length = 27 + parts.Length;
            foreach (var part in parts)
                length += part;
            if (BitConverter.ToInt64(stream, at + 6) is var ends && (ends <= 0 || ends >= (long)joined * Rate))
                recorded.AddRange(stream.AsSpan(at, length));
            at += length;
        }
        File.WriteAllBytes(At("recorded.ogg"), [.. recorded]);
        var heard = All(At("recorded.ogg"));
        Assert.InRange(heard.Length / 2, Rate * (11 - joined), Rate * (13 - joined));
        Same(heard, noise, noise.Length / 2 - heard.Length / 2, "recorded.ogg");
        using var decoder = new FfmpegAudioDecoder(At("recorded.ogg"));
        decoder.Seek(3_000_000_000);
        Same(Read(decoder, 3000), noise, noise.Length / 2 - heard.Length / 2 + 3 * Rate, "recorded.ogg sought");
    }

    /// <summary>A sound recording joined to one that has another clock is heard after it. FFmpeg takes an earlier one for one that ran over, and has the
    /// second begin a day on.</summary>
    [Theory]
    [InlineData(".ts", "7200", "5")]
    [InlineData(".ts", "0", "900")]
    [InlineData(".ogg", "0", "900")]
    [InlineData(".mpg", "0", "900")]
    [InlineData(".mpg", "7200", "5")]
    public void ASoundJoinedToOneOfAnotherClockIsAllHeard(string kind, string one, string other)
    {
        TestMedia.Ensure();
        var (first, second) = (Noise(3, 50), Noise(4, 51));
        byte[] Part(short[] noise, string name, string begins) =>
            File.ReadAllBytes(Make(name + kind, Raw(noise, name + ".wav"), kind == ".ts" ? Kept(kind) : ["-c:a", kind == ".mpg" ? "mp2" : "flac"], ["-output_ts_offset", begins]));
        File.WriteAllBytes(At("both" + kind), [.. Part(first, "a", one), .. Part(second, "b", other)]);
        short[] joined = [.. first, .. second];
        var heard = All(At("both" + kind));
        if (kind == ".mpg")
        {
            // MP2 gives no sample back as it was: its length says that no silence is in it.
            Assert.InRange(heard.Length / 2 / (double)Rate, 6.9, 7.1);
            return;
        }
        Same(heard, joined, 0, "both" + kind);
        Assert.Equal(joined.Length, heard.Length);
    }

    /// <summary>A hole in a joined part is silence of its length where it is a second or more after the join, also where it is longer than the part
    /// before and where that one had a hole. Nearer to the join its times cannot be told from the join's: no silence is, and all is heard.</summary>
    [Theory]
    [InlineData(4, 0, 2, 3, 3)]
    [InlineData(4, 0, 2, 11, 11)]
    [InlineData(4, 5, 2, 8, 8)]
    [InlineData(2, 6, 0.3, 4, 0)]
    [InlineData(2, 5, 0.3, 2, 0)]
    public void AHoleInAJoinedPartLosesNothing(double firstS, double firstHole, double at, double hole, double silent)
    {
        TestMedia.Ensure();
        var (first, second) = (Noise(firstS, 42), Noise(5, 43));
        byte[] Part(short[] noise, string name, double from, double by) => File.ReadAllBytes(Make(name + ".ts", Raw(noise, name + ".wav"), Kept(".ts"),
            ["-bsf:a", string.Create(CultureInfo.InvariantCulture, $"setts=ts=TS+gte(N\\,{from * 100})*{by}/TB")]));
        File.WriteAllBytes(At("both.ts"), [.. Part(first, "a", 1, firstHole), .. Part(second, "b", at, hole)]);
        var heard = All(At("both.ts"));
        long S(double seconds) => (long)Math.Round(seconds * Rate);
        var joined = Timeline((0, first[..(Rate * 2)]), (S(1 + firstHole), first[(Rate * 2)..]), (S(firstS + firstHole), second[..(int)(S(at) * 2)]),
            (S(firstS + firstHole + at + silent), second[(int)(S(at) * 2)..]));
        Same(heard, joined, 0, "both.ts");
        Assert.Equal(joined.Length, heard.Length);
    }

    /// <summary>Lost packets are silence of their length in each of the containers that say when a packet sounds.</summary>
    [Theory]
    [InlineData("hole.mpg", "mp2")]
    [InlineData("hole.ogg", "libvorbis")]
    [InlineData("hole.nut", "mp2")]
    [InlineData("hole.flv", "aac")]
    [InlineData("hole.webm", "libopus")]
    public void LostPacketsAreSilentInEveryContainer(string name, string codec)
    {
        TestMedia.Ensure();
        var knocks = Raw(Knocks(5), "knocks.wav");
        // Between two knocks. An OGG says a time for each page alone: each has a packet here.
        var lost = All(Make(name, knocks, ["-c:a", codec, "-bsf:a", "noise=drop=between(pts*tb\\,2.06\\,2.42)", .. name.EndsWith(".ogg", StringComparison.Ordinal) ? (string[])["-page_duration", "1"] : []]));
        var apart = Apart(lost);
        Assert.InRange(lost.Length / 2 / (double)Rate, 4.95, 5.1);
        Assert.True(apart.Length == 9 && apart.All(ms => Math.Abs(ms) < 45), string.Join(" ", apart));
    }

    /// <summary>A recording into which others were put, each with times of its own that begin again, at the recording's first or later, goes on after
    /// them: all is heard, one after the other, with no silence for what the times had gone on by when it was left.</summary>
    [Theory]
    [InlineData(3, 0, 0, 0)]
    [InlineData(0.5, 3, 0, 0)]
    [InlineData(1, 2, 1, 0)]
    [InlineData(1.5, 0, 0, 1)]
    [InlineData(0.5, 1, 0, 2)]
    public void WhatIsPutIntoARecordingLeavesNoSilence(double one, double two, double three, double clock)
    {
        TestMedia.Ensure();
        const string kind = ".ts";
        var noise = Noise(12, 60);
        byte[] Part(string name, short[] of, double at) => File.ReadAllBytes(Make(name + kind, Raw(of, name + ".wav"), Kept(kind),
            ["-output_ts_offset", at.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        var put = ((double[])[one, two, three]).Where(s => s > 0).Select((s, n) => Noise(s, 61 + (ulong)n)).ToArray();
        File.WriteAllBytes(At("all" + kind), [.. Part("a", noise[..(4 * Rate * 2)], 0), .. put.SelectMany((of, n) => Part("p" + n, of, clock)), .. Part("b", noise[(4 * Rate * 2)..], 4)]);
        short[] joined = [.. noise[..(4 * Rate * 2)], .. put.SelectMany(of => of), .. noise[(4 * Rate * 2)..]];
        var heard = All(At("all" + kind));
        Same(heard, joined, 0, "all" + kind);
        Assert.Equal(joined.Length, heard.Length);
    }

    /// <summary>The same for what is put in with a first sound later than the recording's own, and for a recording whose clock ran on under it.</summary>
    [Theory]
    [InlineData(1, 0.1, false, 6)]
    [InlineData(1, 1.5, false, 8)]
    [InlineData(2, 0, true, 4)]
    [InlineData(3, 0, true, 4)]
    [InlineData(5, 0.1, true, 4)]
    public void WhatIsPutInWithTimesOfItsOwnLeavesNoSilence(int count, double begins, bool runsOn, int at)
    {
        TestMedia.Ensure();
        var noise = Noise(at + 5, 60);
        byte[] Part(string name, short[] of, double from) => File.ReadAllBytes(Make(name + ".ts", Raw(of, name + ".wav"), ["-c:a", "aac"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        var all = new List<byte>(Part("a", noise[..(at * Rate * 2)], 0));
        for (var n = 0; n < count; n++)
            all.AddRange(Part("p" + n, Noise(3, 61 + (ulong)n), begins));
        all.AddRange(Part("b", noise[(at * Rate * 2)..], runsOn ? at + (3 * count) : at));
        File.WriteAllBytes(At("all.ts"), [.. all]);
        Assert.InRange(All(At("all.ts")).Length / 2 / (double)Rate, at + 5 + (3 * count), at + 5 + (3 * count) + (0.05 * (count + 2)));
    }

    /// <summary>A film into which another was put is heard so too, whether its clock stood under it or ran on.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0.1, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(0.1, true)]
    public void WhatIsPutIntoAFilmLeavesNoSilence(double begins, bool runsOn)
    {
        TestMedia.Ensure();
        byte[] Part(string name, double seconds, double from) => File.ReadAllBytes(Make(name + ".ts", Picture(seconds), Raw(Noise(seconds, 90), name + ".wav"),
            ["-c:v", "mpeg4", "-c:a", "aac"], ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("film.ts"), [.. Part("a", 6, 0), .. Part("p", 3, begins), .. Part("b", 5, runsOn ? 9 : 6)]);
        Assert.InRange(All(At("film.ts")).Length / 2 / (double)Rate, 13.9, 14.2);
    }

    /// <summary>What is put in need not be as long as the time it was given in the recording: nothing is silent where it runs over, and only what it
    /// falls short where it does not.</summary>
    [Theory]
    [InlineData(true, 8, 3.4, 3, 0)]
    [InlineData(true, 8, 5.6, 3, 0)]
    [InlineData(true, 8, 2.4, 3, 0.6)]
    [InlineData(true, 8, 2, 7, 5)]
    [InlineData(true, 8, 9, 4, 0)]
    [InlineData(false, 8, 3.4, 3, 0)]
    [InlineData(false, 8, 2.4, 3, 0.6)]
    [InlineData(false, 3, 6.4, 6, 0)]
    [InlineData(false, 3, 5.5, 6, 0.5)]
    public void WhatIsPutInMayBeLongerOrShorterThanItsTime(bool film, double at, double put, double given, double silent)
    {
        TestMedia.Ensure();
        byte[] Part(string name, double seconds, double from) => File.ReadAllBytes(Make(name + ".ts", film ? Picture(seconds) : [],
            Raw(Noise(seconds, 95), name + ".wav"), film ? ["-c:v", "mpeg4", "-c:a", "aac"] : ["-c:a", "aac"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("slot.ts"), [.. Part("a", at, 0), .. Part("p", put, 0), .. Part("b", 5, at + given)]);
        Assert.InRange(All(At("slot.ts")).Length / 2 / (double)Rate, at + put + silent + 4.85, at + put + silent + 5.2);
    }

    /// <summary>What has several put into it is heard to its end, whatever their clocks: one far ahead of the recording's, or so far before it that
    /// FFmpeg has it go on a day later, moves nothing, also after one that ran over its time. FFmpeg states the length by the last quarter of a
    /// megabyte, which holds the recording's own times only here.</summary>
    [Theory]
    [InlineData(true, 3600, 0, 3, 0)]
    [InlineData(true, 3600, 0, 2.6, 0)]
    [InlineData(true, 3600, 0, 3, 200)]
    [InlineData(true, 100, 50, 3, 5000)]
    [InlineData(true, 100, 50, 0, 5000)]
    [InlineData(false, 3600, 0, 3, 200)]
    [InlineData(false, 3600, 0, 0, 200)]
    public void WhatHasSeveralPutInIsHeardToItsEnd(bool film, double clock, double first, double given, double second)
    {
        TestMedia.Ensure();
        byte[] Part(string name, double seconds, double from) => File.ReadAllBytes(Make(name + ".ts", film ? Picture(seconds) : [],
            Raw(Noise(seconds, 98), name + ".wav"), film ? ["-c:v", "mpeg4", "-c:a", "aac"] : ["-c:a", "aac", "-b:a", "512k"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("two.ts"), [.. Part("a", 6, clock), .. Part("p", 3, first), .. Part("b", 6, clock + 6 + given), .. Part("q", 3, second),
            .. Part("c", 6, clock + 12 + given)]);
        Assert.InRange(All(At("two.ts")).Length / 2 / (double)Rate, 23.8, 24.6);
    }

    /// <summary>A clock that falls is no hole, which FFmpeg has go on a day later as one that ran over, wherever that is and whatever the file states:
    /// what follows is heard at once, of two films joined, of one that ends a moment after an advert, and of a sound alone after a second advert.</summary>
    [Theory]
    [InlineData(true, new double[] { 6, 7200, 6, 5 })]
    [InlineData(true, new double[] { 6, 3600, 3, 0, 1, 3606 })]
    [InlineData(true, new double[] { 6, 3600, 3, 0, 6, 3609, 3, 0, 1, 3618 })]
    [InlineData(false, new double[] { 6, 3600, 3, 0, 6, 3609, 3, 0, 1, 3618 })]
    [InlineData(false, new double[] { 6, 3600, 3, 700, 6, 3609, 3, 900, 1, 3618 })]
    [InlineData(true, new double[] { 6, 72000, 6, 100 })]
    [InlineData(false, new double[] { 6, 72000, 6, 100 })]
    [InlineData(true, new double[] { 6, 95413.7, 6, 60000 })]
    public void AClockThatFellIsNoHole(bool film, double[] parts)
    {
        TestMedia.Ensure();
        byte[] Part(double seconds, double from) => File.ReadAllBytes(Make("part.ts", film ? Picture(seconds) : [], Raw(Noise(seconds, 100), "part.wav"),
            film ? ["-c:v", "mpeg4", "-c:a", "aac"] : ["-c:a", "aac"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("fell.ts"), [.. parts.Chunk(2).SelectMany(p => Part(p[0], p[1]))]);
        var whole = parts.Chunk(2).Sum(p => p[0]);
        Assert.InRange(All(At("fell.ts")).Length / 2 / (double)Rate, whole - 0.3, whole + 0.6);
    }

    /// <summary>A transport stream's clock runs over at 95443.7 s: a hole of over a minute there is silence of its length.</summary>
    [Fact]
    public void AHoleOverTheEndOfAClockIsSilence()
    {
        TestMedia.Ensure();
        byte[] Part(double seconds, double from) => File.ReadAllBytes(Make("part.ts", Picture(seconds), Raw(Noise(seconds, 107), "part.wav"),
            ["-c:v", "mpeg4", "-c:a", "aac"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("over.ts"), [.. Part(6, 95383.7), .. Part(6, 95479.7)]);
        Assert.InRange(All(At("over.ts")).Length / 2 / (double)Rate, 101.8, 102.4);
    }

    /// <summary>One wrong bit in the time of a film's first sound, where its clock begins at 0, has FFmpeg take all that follows for a day later: the
    /// film is heard from its beginning and from any place.</summary>
    [Theory]
    [InlineData("aac")]
    [InlineData("mp2")]
    public void AFilmWhoseFirstSoundSaysAnotherTimeIsHeard(string codec)
    {
        TestMedia.Ensure();
        var file = Make("bit.ts", Picture(6), Raw(Noise(6, 111), "part.wav"), ["-c:v", "mpeg4", "-c:a", codec, "-muxdelay", "0", "-muxpreload", "0"]);
        var bytes = File.ReadAllBytes(file);
        // The first packet of the sound's stream: its time begins 9 bytes on, and that bit of it is 186 s.
        bytes[bytes.AsSpan().IndexOf((ReadOnlySpan<byte>)[0, 0, 1, 0xC0]) + 10] ^= 4;
        File.WriteAllBytes(file, bytes);
        using var decoder = new FfmpegAudioDecoder(file);
        Assert.InRange(Read(decoder, 30 * Rate).Length / 2 / (double)Rate, 5.8, 6.1);
        foreach (var at in (double[])[3, 0])
        {
            decoder.Seek((long)(at * 1e9));
            var heard = Read(decoder, Rate);
            Assert.True(heard.Length == 2 * Rate && heard.Average(Math.Abs) > 0.1, $"{at}");
        }
    }

    /// <summary>A film's sound may end long before its picture, and the output asks for the place it is at many times a second until the film ends: that
    /// reads little of the file, or, where another recording comes before, no more than the first time.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeeksAfterTheSoundsEndReadLittle(bool joined)
    {
        TestMedia.Ensure();
        byte[] Part(double seconds, double sound, double from) => File.ReadAllBytes(Make("part.ts",
            ["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"testsrc2=s=640x360:r=25:d={seconds}")], Raw(Noise(sound, 113), "part.wav"),
            ["-c:v", "mpeg2video", "-b:v", "16M", "-minrate", "16M", "-maxrate", "16M", "-bufsize", "2M", "-c:a", "aac"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("ends.ts"), joined ? [.. Part(4, 4, 100), .. Part(24, 4, 50)] : Part(24, 4, 0));
        var size = new FileInfo(At("ends.ts")).Length;
        Assert.True(size > 40_000_000, $"{size}");
        using var decoder = new FfmpegAudioDecoder(At("ends.ts"));
        decoder.Seek(15_000_000_000);
        Assert.Empty(Read(decoder, 480));
        var first = decoder.BytesRead;
        if (!joined)
            Assert.InRange(first, 0, size / 4);
        for (var n = 1; n <= 10; n++)
        {
            decoder.Seek(15_000_000_000 + (n * 60_000_000L));
            Assert.Empty(Read(decoder, 480));
        }
        Assert.InRange(decoder.BytesRead - first, 0, size / 4);
        Assert.Equal("", decoder.Problem);
        decoder.Seek(1_000_000_000);
        var heard = Read(decoder, Rate);
        Assert.True(heard.Length == 2 * Rate && heard.Average(Math.Abs) > 0.1);
    }

    /// <summary>Where a break holds two adverts, the second whose clock is a later one than the first's follows it with no silence, and the film after
    /// both.</summary>
    [Theory]
    [InlineData(3600, 0, 900)]
    [InlineData(3600, 0, 20)]
    [InlineData(3600, 900, 0)]
    [InlineData(100, 5000, 9000)]
    public void TwoAdvertsInOneBreakLeaveNoSilence(double film, double one, double other)
    {
        TestMedia.Ensure();
        byte[] Part(double seconds, double from) => File.ReadAllBytes(Make("part.ts", Picture(seconds), Raw(Noise(seconds, 101), "part.wav"),
            ["-c:v", "mpeg4", "-c:a", "aac"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("break.ts"), [.. Part(8, film), .. Part(3, one), .. Part(3, other), .. Part(6, film + 8)]);
        Assert.InRange(All(At("break.ts")).Length / 2 / (double)Rate, 19.8, 20.4);
    }

    /// <summary>An FLV of several recordings states the first one's length: what comes after that is beside its picture, not closed up, unless its clock
    /// is another one by a minute or more, and is so again once the film's own clock goes on.</summary>
    [Theory]
    [InlineData(new double[] { 8, 0, 3, 0, 5, 14 }, 19)]
    [InlineData(new double[] { 8, 100, 3, 5000, 5, 108 }, 16)]
    [InlineData(new double[] { 8, 100, 3, 5000, 5, 111 }, 16)]
    [InlineData(new double[] { 8, 0, 3, 900, 5, 11, 5, 21 }, 26)]
    [InlineData(new double[] { 8, 0, 3, 0, 3, 900, 5, 14 }, 19)]
    [InlineData(new double[] { 8, 100, 3, 5000, 3, 900, 5, 108 }, 19)]
    public void WhatFollowsTheFirstPartOfAnFlvFilmIsBesideItsPicture(double[] parts, double ends)
    {
        TestMedia.Ensure();
        byte[] Part(double seconds, double from) => File.ReadAllBytes(Make("part.flv", Picture(seconds), Raw(Noise(seconds, 102), "part.wav"),
            ["-c:v", "flv1", "-c:a", "aac"], ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture)]));
        // The header, the 4 bytes after it, and the tag that states a length: 11 bytes, as much as they say, and 4.
        static byte[] Tags(byte[] file) => file[(13 + 15 + ((file[14] << 16) | (file[15] << 8) | file[16]))..];
        File.WriteAllBytes(At("parts.flv"), [.. Part(parts[0], parts[1]), .. parts.Chunk(2).Skip(1).SelectMany(p => Tags(Part(p[0], p[1])))]);
        Assert.InRange(All(At("parts.flv")).Length / 2 / (double)Rate, ends - 0.2, ends + 0.4);
    }

    /// <summary>An OGG of several recordings is heard from its beginning, from a place in its first, and from one a
    /// little back in the one that is playing, again and again, whatever was read of it before.</summary>
    [Theory]
    [InlineData(new double[] { 6, 0, 4, 0 })]
    [InlineData(new double[] { 6, 0, 4, 6 })]
    [InlineData(new double[] { 6, 100, 4, 50 })]
    [InlineData(new double[] { 6, 0, 3, 6, 4, 9 })]
    [InlineData(new double[] { 8, 100, 3, 50, 9, 111 })]
    public void AnOggOfSeveralRecordingsIsHeardAgain(double[] parts)
    {
        TestMedia.Ensure();
        byte[] Part(double seconds, double from, ulong seed) => File.ReadAllBytes(Make("part.ogg", Raw(Noise(seconds, seed), "part.wav"), ["-c:a", "libopus", "-page_duration", "200000"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture)]));
        File.WriteAllBytes(At("several.ogg"), [.. parts.Chunk(2).SelectMany((p, n) => Part(p[0], p[1], 103 + (ulong)n))]);
        using var decoder = new FfmpegAudioDecoder(At("several.ogg"));
        var whole = Read(decoder, 30 * Rate);
        Assert.InRange(whole.Length / 2 / (double)Rate, parts.Chunk(2).Sum(p => p[0]) - 0.1, parts.Chunk(2).Sum(p => p[0]) + 0.1);
        for (var again = 0; again < 2; again++)
        {
            decoder.Seek(2_000_000_000);
            Assert.True(Read(decoder, Rate) is { Length: > 0 } heard && heard.Average(Math.Abs) > 0.1, decoder.Problem);
            decoder.Seek(0);
            Assert.Equal(whole, Read(decoder, 30 * Rate));
            if (parts[^1] <= parts[1])
                continue; // The later one's clock never comes to its place.
            decoder.Seek(0);
            Assert.True(Read(decoder, (whole.Length / 2) - Rate).Length > 0);
            decoder.Seek((long)((whole.Length / 2) - (3 * Rate)) * 1_000_000_000 / Rate);
            Assert.True(Read(decoder, Rate) is { Length: > 0 } later && later.Average(Math.Abs) > 0.1, decoder.Problem);
        }
    }

    /// <summary>An OGG that another took the place of on the disk goes on as the one that was opened. Where the system refuses the change, nothing
    /// changed.</summary>
    [Theory]
    [InlineData("libopus", "vorbis")]
    [InlineData("flac", "libopus")]
    public void AnOggReplacedWhileItPlaysGoesOnAsItWas(string codec, string other)
    {
        TestMedia.Ensure();
        string Ogg(string name, string kind, ulong seed) => Make(name, Raw(Noise(6, seed), "part.wav"), ["-c:a", kind, "-strict", "-2"]);
        var file = Ogg("on.ogg", codec, 108);
        using var decoder = new FfmpegAudioDecoder(file);
        var first = Read(decoder, 2 * Rate);
        var with = Ogg("other.ogg", other, 109);
        _ = Record.Exception(() => File.Move(with, file, overwrite: true));
        for (var again = 0; again < 2; again++)
        {
            decoder.Seek(0);
            Assert.Equal(first, Read(decoder, 2 * Rate));
        }
        Assert.Equal("", decoder.Problem);
    }

    /// <summary>What a seek decodes to come to its place is bounded, also where FFmpeg's own lands in another recording, or finds nothing for the wrong
    /// time of a last moment, and what is heard is what a straight read has there.</summary>
    [Theory]
    [InlineData(12, 50)]
    [InlineData(0.3, 80)]
    public void ASeekIntoAnotherRecordingReadsNoLongWay(double seconds, double begins)
    {
        TestMedia.Ensure();
        byte[] Part(double length, double from, ulong seed) => File.ReadAllBytes(Make("part.ts", Picture(length), Raw(Noise(length, seed), "part.wav"),
            ["-c:v", "mpeg4", "-c:a", "aac", "-aac_pns", "0"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("far.ts"), [.. Part(60, 100, 106), .. Part(seconds, begins, 110)]);
        using var decoder = new FfmpegAudioDecoder(At("far.ts"));
        var whole = Read(decoder, 60 * Rate);
        foreach (var at in (double[])[1.5, 45, 30, 0, 58, 3])
        {
            var before = decoder.FramesDecoded;
            decoder.Seek((long)(at * 1e9));
            var heard = Read(decoder, Rate / 10);
            Assert.InRange(decoder.FramesDecoded - before, 0, 14L * Rate);
            var there = whole.AsSpan((int)(at * Rate) * 2, Rate / 5);
            Assert.Equal(there.Length, heard.Length);
            Assert.True(Alike(heard, there) > 0.95, string.Create(CultureInfo.InvariantCulture, $"{at} s: {Alike(heard, there)}"));
        }
    }

    /// <summary>How alike two pieces of sound are, 1 for the same.</summary>
    private static double Alike(ReadOnlySpan<float> one, ReadOnlySpan<float> other)
    {
        double both = 0, first = 0, second = 0;
        for (var i = 0; i < one.Length; i++)
            (both, first, second) = (both + (one[i] * other[i]), first + (one[i] * one[i]), second + (other[i] * other[i]));
        return both / Math.Sqrt(first * second);
    }

    /// <summary>However many are put into a recording one after the other, it goes on after them.</summary>
    [Fact]
    public void ManyPutInOneAfterTheOtherLeaveNoSilence()
    {
        TestMedia.Ensure();
        byte[] Part(string name, double seconds, double from) => File.ReadAllBytes(Make(name + ".ts", Raw(Noise(seconds, 96), name + ".wav"), ["-c:a", "aac"],
            ["-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("many.ts"), [.. Part("a", 22, 0), .. Enumerable.Repeat(Part("p", 4, 0), 18).SelectMany(p => p), .. Part("b", 5, 22)]);
        Assert.InRange(All(At("many.ts")).Length / 2 / (double)Rate, 99, 100);
    }

    /// <summary>A file that holds half a second of a recording whose clock is ahead, at its beginning or between two others, is heard wherever it
    /// is entered.</summary>
    [Theory]
    [InlineData(12, 0, 3600, 0, new[] { 0.15, 0.4, 0.6, 1.5, 5.5 }, 5)]
    [InlineData(50.48, 20, 20, 20.48, new[] { 45.0, 49.0, 10.0, 25.0 }, 1)]
    public void ASeekPastAMomentOfAnotherRecordingIsHeard(double seconds, double from, double ahead, double back, double[] seeks, double least)
    {
        TestMedia.Ensure();
        string Steps(double rate) => string.Create(CultureInfo.InvariantCulture,
            $"setts=pts=PTS+between(N\\,{from * rate:0}\\,{((from + 0.48) * rate) - 1:0})*{ahead}/TB-gte(N\\,{(from + 0.48) * rate:0})*{back}/TB:dts=PTS-40/TB");
        var file = Make("moment.mkv", Picture(seconds), Raw(Noise(seconds, 97), "noise.wav"), ["-c:v", "mpeg4", "-bf", "0"], Kept(".mkv"),
            ["-bsf:v", Steps(25), "-bsf:a", Steps(100), "-output_ts_offset", "100"]);
        using var decoder = new FfmpegAudioDecoder(file);
        foreach (var at in seeks)
        {
            decoder.Seek((long)(at * 1e9));
            Assert.InRange(decoder.Skip(120L * Rate) / (double)Rate, least, seconds + 1);
        }
    }

    /// <summary>A file that goes on in a recording whose clock is an earlier one is heard from its beginning again once it was played, as at a loop: before
    /// its first time there is only the other recording's sound.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileThatGoesOnInAnEarlierClockBeginsAgain(bool film)
    {
        TestMedia.Ensure();
        static string Steps(double rate) => string.Create(CultureInfo.InvariantCulture, $"setts=pts=PTS-gte(N\\,{8 * rate:0})*58/TB:dts=PTS-90/TB");
        var file = Make("again.mkv", film ? Picture(17) : [], Raw(Noise(17, 99), "noise.wav"), film ? ["-c:v", "mpeg4", "-bf", "0"] : [], ["-c:a", "aac", "-aac_pns", "0"],
            [.. film ? (string[])["-bsf:v", Steps(25)] : [], "-bsf:a", Steps(Rate / 1024.0), "-output_ts_offset", "100"]);
        using var decoder = new FfmpegAudioDecoder(file);
        // Its times are whole milliseconds: from a seek on, the sound may be a part of one from where the open has it.
        Read(decoder, Rate);
        decoder.Seek(0);
        var first = Read(decoder, Rate);
        Assert.True(first.Average(Math.Abs) > 0.1);
        decoder.Skip(120L * Rate);
        decoder.Seek(0);
        Assert.Equal(first, Read(decoder, Rate));
        Assert.InRange(decoder.Skip(120L * Rate) / (double)Rate, 15.9, 16.2);
    }

    /// <summary>A true hole after a stretch of wrong times is as long as it was, however small.</summary>
    [Fact]
    public void AHoleAfterTimesThatWereWrongIsSilent()
    {
        TestMedia.Ensure();
        var noise = Noise(8, 91);
        var file = Make("after.mkv", Picture(8.5), Raw(noise, "noise.wav"), ["-c:v", "mpeg4"], Kept(".mkv"),
            ["-bsf:a", "setts=pts=PTS-between(N\\,400\\,599)*3/TB+gte(N\\,650)*0.15/TB:dts=PTS-4/TB"]);
        HeardAs(file, Timeline((0, noise[..(650 * 480 * 2)]), ((650 * 480) + 7200, noise[(650 * 480 * 2)..])));
    }

    /// <summary>A seek to the end of a recording that another was put after, with a clock behind its own, plays that end and goes on into the other, as
    /// the straight read does.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(9)]
    public void ASeekToAJoinWithAnEarlierClockSkipsNothing(double back)
    {
        TestMedia.Ensure();
        var noise = Noise(15, 92);
        string Steps(int packets) => string.Create(CultureInfo.InvariantCulture, $"setts=pts=PTS-gte(N\\,{packets})*{back}/TB:dts=PTS-9.5/TB");
        var file = Make("joined.mkv", Picture(15), Raw(noise, "noise.wav"), ["-c:v", "mpeg4", "-bf", "0"], Kept(".mkv"),
            ["-bsf:v", Steps(300), "-bsf:a", Steps(1200), "-output_ts_offset", "100"]);
        HeardAs(file, Timeline((0, noise)), [.. ((double[])[1, 11.65, 11.8, 11.92, 11.99]).Select(at => (long)(at * Rate))]);
    }

    /// <summary>Two recordings written one after the other into an FLV, the second's clock begun again a little after 0: a seek past the first's end
    /// plays the second, to its end.</summary>
    [Theory]
    [InlineData(0.03)]
    [InlineData(3)]
    public void ASeekIntoARecordingPutAfterAnotherIsHeard(double begins)
    {
        TestMedia.Ensure();
        byte[] Part(string name, double seconds) => File.ReadAllBytes(Make(name + ".flv", Picture(seconds), Raw(Noise(seconds, 93), name + ".wav"),
            ["-c:v", "flv1", "-c:a", "aac"]));
        var second = Part("b", 8);
        for (var at = 13; at + 11 < second.Length;)
        {
            var ms = (uint)((second[at + 4] << 16) | (second[at + 5] << 8) | second[at + 6]) + (uint)(begins * 1000);
            (second[at + 4], second[at + 5], second[at + 6]) = ((byte)(ms >> 16), (byte)(ms >> 8), (byte)ms);
            at += 11 + ((second[at + 1] << 16) | (second[at + 2] << 8) | second[at + 3]) + 4;
        }
        File.WriteAllBytes(At("both.flv"), [.. Part("a", 12), .. second[13..]]);
        using var decoder = new FfmpegAudioDecoder(At("both.flv"));
        foreach (var at in (double[])[12.3, 13.5, 16.7])
        {
            decoder.Seek((long)(at * 1e9));
            Assert.InRange(decoder.Skip(60L * Rate) / (double)Rate, 20 - at - 0.1, 20 - at + 0.2);
        }
    }

    /// <summary>A sound alone joined to one whose clock is a minute or more on: a seek to where the other begins plays it from there.</summary>
    [Fact]
    public void ASeekToWhereAnotherClockBeginsIsHeard()
    {
        TestMedia.Ensure();
        byte[] Part(string name, double seconds, int from) => File.ReadAllBytes(Make(name + ".ts", Raw(Noise(seconds, 94), name + ".wav"),
            ["-c:a", "aac", "-output_ts_offset", from.ToString(CultureInfo.InvariantCulture), "-muxdelay", "0", "-muxpreload", "0"]));
        File.WriteAllBytes(At("both.ts"), [.. Part("a", 6, 0), .. Part("b", 5, 80)]);
        using var decoder = new FfmpegAudioDecoder(At("both.ts"));
        decoder.Seek(80_050_000_000);
        Assert.InRange(decoder.Skip(60L * Rate) / (double)Rate, 4.8, 5.1);
    }

    /// <summary>A Matroska cluster whose damaged time is the file's first moves nothing: the times that come back after it go on as they had.</summary>
    [Theory]
    [InlineData("cluster.mka", false, 0)]
    [InlineData("cluster.mka", false, 5)]
    [InlineData("cluster.mkv", true, 0)]
    public void AClusterWhoseTimeIsTheFilesFirstSilencesNothing(string name, bool film, int ms)
    {
        TestMedia.Ensure();
        var noise = Noise(12, 48);
        string[] picture = film ? Picture(12) : [], coded = film ? ["-c:v", "mpeg4"] : [];
        var file = Make(name, picture, Raw(noise, "noise.wav"), coded, Kept(name), ["-cluster_time_limit", "2000", "-write_crc32", "0"]);
        var bytes = File.ReadAllBytes(file);
        var (at, cluster) = (0, 0);
        for (; cluster < 3; cluster++)
            at += bytes.AsSpan(at).IndexOf((byte[])[0x1F, 0x43, 0xB6, 0x75]) + 4;
        // The size of the cluster, as long as its first byte says, then its time: E7, the time's length, the time.
        at += System.Numerics.BitOperations.LeadingZeroCount((uint)bytes[at]) - 24 + 1;
        Assert.Equal(0xE7, bytes[at]);
        var time = bytes.AsSpan(at + 2, bytes[at + 1] & 0x7F);
        time.Clear();
        time[^1] = (byte)ms;
        File.WriteAllBytes(file, bytes);
        var heard = All(file);
        Same(heard, noise, 0, name);
        Assert.Equal(noise.Length, heard.Length);
    }

    /// <summary>Times of a film that go back for a second and a half, further than an overlap, and come back: all of its sound is heard.</summary>
    [Theory]
    [InlineData("back.mkv", "between(N\\,300\\,449)*-3", 8)]
    [InlineData("over.mkv", "between(N\\,200\\,399)*-1.7", 8)]
    [InlineData("end.mkv", "gte(N\\,760)*-0.5", 8)]
    public void TimesOfAFilmThatGoBackAndComeBackSilenceNothing(string name, string by, double seconds)
    {
        TestMedia.Ensure();
        var noise = Noise(8, 49);
        var heard = All(Make(name, Picture(8), Raw(noise, "noise.wav"), ["-c:v", "mpeg4"], Kept(name), ["-bsf:a", $"setts=pts=PTS+({by})/TB:dts={Decoded(name)}"]));
        Same(heard, noise, 0, name);
        Assert.Equal((int)(seconds * Rate) * 2, heard.Length);
    }

    /// <summary>What a seek answers and says of the file is what a decoder says that did nothing before it.</summary>
    [Theory]
    [InlineData("hole.mkv", "setts=ts=TS+gte(N\\,200)*1.5/TB")]
    [InlineData("back.mkv", "setts=pts=PTS+between(N\\,200\\,399)*-1.7/TB:dts=PTS-4/TB")]
    [InlineData("bad.ts", "setts=ts=TS+gte(N\\,200)*1.5/TB,noise=drop=between(n\\,300\\,330)")]
    public void ASeekIsAsNew(string name, string times)
    {
        TestMedia.Ensure();
        var file = Make(name, Picture(8), Raw(Noise(8, 50), "noise.wav"), ["-c:v", "mpeg4"], Kept(name), ["-bsf:a", times]);
        using var used = new FfmpegAudioDecoder(file);
        used.Skip(4 * Rate);
        foreach (var at in (double[])[4, 0, 6.5, 2.2, 0, 1])
        {
            using var fresh = new FfmpegAudioDecoder(file);
            fresh.Seek((long)(at * 1e9));
            used.Seek((long)(at * 1e9));
            Assert.Equal((fresh.Hole, fresh.Broken, fresh.PositionSamples), (used.Hole, used.Broken, used.PositionSamples));
            Assert.Equal(Read(fresh, 5 * Rate), Read(used, 5 * Rate));
            Assert.Equal((fresh.Hole, fresh.Broken, fresh.PositionSamples), (used.Hole, used.Broken, used.PositionSamples));
        }
    }

    /// <summary>A clock a few hundredths off its sound's is followed, by steps of a tenth of a second: the sound is never further than that and a
    /// little from its times, and all of it is heard.</summary>
    [Theory]
    [InlineData(1.02)]
    [InlineData(1.04)]
    [InlineData(0.96)]
    public void AClockALittleOffIsFollowed(double speed)
    {
        TestMedia.Ensure();
        var noise = Noise(8, 51);
        var heard = All(Make("clock.mkv", Picture(9), Raw(noise, "noise.wav"), ["-c:v", "mpeg4"], Kept("clock.mkv"),
            ["-bsf:a", string.Create(CultureInfo.InvariantCulture, $"setts=ts=TS*{speed}")]));
        Assert.InRange(heard.Length / 2 / (double)Rate, 8 * speed - 0.15, 8 * speed + 0.15);
    }

    /// <summary>Times that swing round where the sound belongs, as other muxers and recordings stamped as their packets came in write them, move
    /// nothing: every sample is there, in its place.</summary>
    [Theory]
    [InlineData("0.012*sin(N/5)")]
    [InlineData("0.04*sin(N/5)")]
    [InlineData("-0.01*mod(N\\,6)")]
    [InlineData("0.03*mod(N*7\\,5)/4-if(gt(N\\,50)\\,0.015\\,0)")]
    [InlineData("0.09*between(N\\,200\\,249)")]
    [InlineData("0.06*sin(N/32)")]
    [InlineData("-0.01*mod(N\\,30)")]
    [InlineData("-0.01*mod(N\\,80)")]
    [InlineData("gte(N\\,100)*0.05*(2*gt(mod(N\\,100)\\,49)-1)")]
    [InlineData("between(N\\,100\\,499)*0.15*(2*gt(mod(N\\,100)\\,49)-1)")]
    public void TimesThatSwingMoveNothing(string by)
    {
        TestMedia.Ensure();
        var noise = Noise(6, 14);
        var heard = All(Make("swing.mkv", Raw(noise, "noise.wav"), Kept("swing.mkv"), ["-bsf:a", $"setts=pts=PTS+({by})/TB:dts={Decoded("swing.mkv")}"]));
        Same(heard, noise, 0, by);
        Assert.Equal(noise.Length, heard.Length);
    }

    /// <summary>AVI has no times for its packets, only a count FFmpeg makes times of, for some packed sounds wrong ones: they move nothing.</summary>
    [Theory]
    [InlineData("libmp3lame", 32000, "320k")]
    [InlineData("libmp3lame", 24000, "160k")]
    [InlineData("aac", 16000, "64k")]
    public void AnAvisSoundIsAsLongAsItIs(string codec, int rate, string bits)
    {
        TestMedia.Ensure();
        var heard = All(Make("a.avi", ["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"aevalsrc=0.5*sin(2*PI*440*t):s={rate}:d=20")], ["-c:a", codec, "-b:a", bits]));
        var (sharpest, length) = (Sharpest(heard), heard.Length / 2 * 1000.0 / Rate);
        log.WriteLine($"{codec} at {rate}: sharpest turn {sharpest:0.0000}, {length:0.0} ms of 20000");
        Assert.True(sharpest < 0.01, $"a click of {sharpest}");
        Assert.InRange(length, 19_990, 20_200);
    }

    /// <summary>A film cut from a longer one without encoding has all of its sound: its edit list leaves out only what comes before it.</summary>
    [Fact]
    public void ATrimmedFilmHasAllOfItsSound()
    {
        TestMedia.Ensure();
        var whole = Make("long.mov", Picture(6), Raw(Noise(6, 15), "noise.wav"), ["-c:v", "mpeg4", "-g", "25"], Kept("long.mov"));
        var heard = All(Make("trimmed.mov", ["-ss", "1.3", "-i", whole, "-c", "copy"]));
        var silent = Enumerable.Range(0, heard.Length / 2).Count(n => heard[n * 2] == 0 && heard[n * 2 + 1] == 0);
        log.WriteLine($"{heard.Length / 2 * 1000.0 / Rate:0.0} ms, {silent} samples of silence");
        Assert.True(silent < 10, $"{silent} samples of silence");
        Assert.InRange(heard.Length / 2, Rate * 45 / 10, Rate * 5);
    }

    /// <summary>So has the first place asked for in it: what its edit list leaves out of its beginning is left out of nothing else.</summary>
    [Theory]
    [InlineData("trimmed.mov", "alac")]
    [InlineData("trimmed.mov", "pcm_s16le")]
    [InlineData("trimmed.mp4", "flac")]
    [InlineData("trimmed.mp4", "aac")]
    public void ATrimmedFilmHasItsSoundWhereItIsFirstSought(string name, string codec)
    {
        TestMedia.Ensure();
        var whole = Make("long" + Path.GetExtension(name), Picture(8), Raw(Noise(8, 48), "noise.wav"), ["-c:v", "mpeg4", "-g", "50", "-c:a", codec, .. codec == "aac" ? (string[])["-aac_pns", "0"] : []]);
        var file = Make(name, ["-ss", "3.3", "-i", whole, "-c", "copy"]);
        var all = All(file);
        foreach (var place in (int[])[Rate / 50, Rate * 3 / 10, Rate * 2])
        {
            using var decoder = new FfmpegAudioDecoder(file);
            decoder.Seek(FfmpegAudioDecoder.SampleToNs(place));
            var heard = Read(decoder, Rate);
            var apart = Enumerable.Range(0, heard.Length).Count(i => Math.Abs(heard[i] - all[place * 2 + i]) > (codec == "aac" ? 0.05 : 0));
            // A packed sound's first packets after a seek are not yet what a straight read gives.
            Assert.True(apart <= (codec == "aac" ? heard.Length / 20 : 0), $"{name} {codec} sought {place}: {apart} of {heard.Length} are others");
        }
    }

    /// <summary>A stretch of a transport stream that no reader makes anything of is a hole: what follows it is heard, and no word is said.</summary>
    [Fact]
    public void ADamagedTransportStreamIsReadToItsEnd()
    {
        TestMedia.Ensure();
        var noise = Noise(4, 16);
        var bytes = File.ReadAllBytes(Make("whole.ts", Raw(noise, "noise.wav"), Kept(".ts")));
        bytes.AsSpan(bytes.Length * 4 / 10, bytes.Length * 2 / 10).Clear();
        File.WriteAllBytes(At("bad.ts"), bytes);
        using var decoder = new FfmpegAudioDecoder(At("bad.ts"));
        decoder.Skip(3 * Rate);
        Same(Read(decoder, 2 * Rate), noise, 3 * Rate, "bad.ts");
        Assert.Equal((4L * Rate, ""), (decoder.PositionSamples, decoder.Problem));
    }

    /// <summary>A clock that stands still, far ahead of the sound, in a file a recorder stopped stamping: every sample is there, in its place, in no
    /// more room than a whole file's, whatever the distance.</summary>
    [Theory]
    [InlineData(120)]
    [InlineData(359)]
    public void AClockThatStandsStillStretchesNothing(int ahead)
    {
        TestMedia.Ensure();
        var noise = Noise(12, 17);
        var file = Make("still.mkv", Raw(noise, "noise.wav"), Kept("still.mkv"),
            ["-bsf:a", string.Create(CultureInfo.InvariantCulture, $"setts=pts=if(gte(N\\,200)\\,{ahead + 2}/TB\\,PTS):dts=DTS")]);
        using var decoder = new FfmpegAudioDecoder(file);
        Same(Read(decoder, 13 * Rate), noise, 0, "still.mkv");
        Assert.Equal((12L * Rate, true), (decoder.PositionSamples, decoder.EndOfStream));
        Assert.InRange(decoder.Room, 1, Rate);
    }

    /// <summary>Up to a second whose times are wrong together, as one damaged field leaves a transport stream's, moves nothing, wherever they point;
    /// packets lost beside it are the hole they would be without it, the one moved no more than the other is long.</summary>
    [Theory]
    [InlineData("far.ts", "between(N\\,200\\,239)*23.3", -1, -1)]
    [InlineData("in.ts", "between(N\\,200\\,239)*3", -1, -1)]
    [InlineData("back.mkv", "between(N\\,200\\,239)*-1.7", -1, -1)]
    [InlineData("two.ts", "between(N\\,200\\,239)*3+between(N\\,240\\,279)*20", -1, -1)]
    [InlineData("after.ts", "between(N\\,200\\,239)*3", 240, 259)]
    [InlineData("after.mkv", "between(N\\,200\\,239)*20", 240, 259)]
    [InlineData("before.ts", "between(N\\,200\\,239)*3", 180, 199)]
    [InlineData("small.ts", "between(N\\,200\\,239)*0.4", 180, 199)]
    [InlineData("end.ts", "gte(N\\,780)*3", -1, -1)]
    [InlineData("end.mkv", "between(N\\,760\\,798)*3", -1, -1)]
    public void TimesThatAreWrongForAWhileSilenceNothing(string name, string by, int lostFrom, int lostTo)
    {
        TestMedia.Ensure();
        var noise = Noise(8, 18);
        string[] lost = lostFrom < 0 ? [] : [$",noise=drop=between(n\\,{lostFrom}\\,{lostTo})"];
        var file = Make(name, Raw(noise, "noise.wav"), Kept(name), ["-bsf:a", $"setts=pts=PTS+({by})/TB:dts={Decoded(name)}" + string.Concat(lost)]);
        if (lostFrom < 0)
        {
            HeardAs(file, noise, Rate, 5 * Rate);
            return;
        }
        var heard = All(file);
        Same(heard[..(180 * 480 * 2)], noise, 0, "before them");
        Same(heard[(280 * 480 * 2)..], noise, 280 * 480, "after them");
        Assert.Equal(noise.Length, heard.Length);
        Assert.InRange(Enumerable.Range(0, heard.Length / 2).Count(n => heard[n * 2] == 0 && heard[n * 2 + 1] == 0), 20 * 480, 20 * 480 + 10);
    }

    /// <summary>However short its packets or however long, a time that is wrong for under a second moves nothing.</summary>
    [Theory]
    [InlineData("hd.mkv", "truehd", "anull", "between(N\\,2400\\,3479)*3")]
    [InlineData("ms.mkv", "pcm_s16le", "asetnsamples=n=48", "between(N\\,2000\\,2899)*3")]
    [InlineData("tta.mkv", "tta", "anull", "eq(N\\,3)*3")]
    [InlineData("tta.mka", "tta", "anull", "eq(N\\,3)*-2")]
    public void WrongTimesOfPacketsOfAnyLengthMoveNothing(string name, string codec, string packets, string by)
    {
        TestMedia.Ensure();
        var noise = Noise(8, 44);
        var heard = All(Make(name, Raw(noise, "noise.wav"), ["-c:a", codec, "-strict", "-2", "-af", packets, "-bsf:a", $"setts=pts=PTS+({by})/TB:dts={Decoded(name)}"]));
        Same(heard, noise, 0, name);
        Assert.InRange(noise.Length - heard.Length, 0, 80);
    }

    /// <summary>A file's first time that is wrong delays nothing: the sound begins where the times after it have it, alone and in a film.</summary>
    [Theory]
    [InlineData("first.ts", 3, false)]
    [InlineData("first.ts", 20, true)]
    [InlineData("first.mkv", 0.4, false)]
    [InlineData("first.mkv", 20, false)]
    [InlineData("first.mkv", 3, true)]
    public void AWrongFirstTimeDelaysNothing(string name, double by, bool film)
    {
        TestMedia.Ensure();
        var noise = Noise(4, 45);
        string[] picture = film ? Picture(4) : [], coded = film ? ["-c:v", "mpeg4"] : [];
        var file = Make(name, picture, Raw(noise, "noise.wav"), coded, Kept(name),
            ["-bsf:a", string.Create(CultureInfo.InvariantCulture, $"setts=pts=PTS+lt(N\\,4)*{by}/TB:dts=DTS")]);
        HeardAs(file, noise, 0, Rate);
    }

    /// <summary>So too where the coder keeps its first packet to itself, as AAC's does, and only the file says its time; or where the one after it is wrong.</summary>
    [Theory]
    [InlineData(0, 5)]
    [InlineData(0, 0.5)]
    [InlineData(1, 0.5)]
    public void AWrongFirstTimeOfAPacketThatIsNotHeardDelaysNothing(int packet, double by)
    {
        TestMedia.Ensure();
        var noise = Raw(Noise(4, 47), "noise.wav");
        var whole = All(Make("whole.mkv", noise, ["-c:a", "aac"]));
        var heard = All(Make("first.mkv", noise, ["-c:a", "aac", "-bsf:a", string.Create(CultureInfo.InvariantCulture, $"setts=pts=PTS+eq(N\\,{packet})*{by}/TB:dts=DTS")]));
        Assert.InRange(whole.Length - heard.Length, -80, 80);
        // MKV counts in milliseconds: the same samples, within two of those.
        Assert.Contains(Enumerable.Range(-80, 161), off => whole.AsSpan(Rate, 2 * Rate).SequenceEqual(heard.AsSpan(Rate + off, 2 * Rate)));
    }

    /// <summary>Sound stamped as it arrived, whose first packets all came at once: the rest of it is beside its picture.</summary>
    [Theory]
    [InlineData(30)]
    [InlineData(50)]
    [InlineData(90)]
    public void AFirstBunchOfPacketsAtOneTimeDelaysNothing(int packets)
    {
        TestMedia.Ensure();
        var noise = Noise(5, 52);
        var heard = All(Make("bunch.mkv", Picture(5), Raw(noise, "noise.wav"), ["-c:v", "mpeg4"], Kept("bunch.mkv"),
            ["-bsf:a", string.Create(CultureInfo.InvariantCulture, $"setts=ts=max(N\\,{packets})*0.01/TB")]));
        // Within the tenth of a second a distance is not believed under.
        Assert.InRange(heard.Length / 2 / (double)Rate, 4.9, 5.1);
    }

    /// <summary>A clock that runs at another speed than its sound, as a recorder's that dropped its stamps, says nothing of where the sound is: all of
    /// it is heard, with no silence in it.</summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(0.75)]
    [InlineData(1.1)]
    [InlineData(2)]
    public void AClockAtAnotherSpeedMakesNoHoles(double speed)
    {
        TestMedia.Ensure();
        var noise = Noise(8, 46);
        var heard = All(Make("clock.mkv", Raw(noise, "noise.wav"), Kept("clock.mkv"),
            ["-bsf:a", string.Create(CultureInfo.InvariantCulture, $"setts=ts=TS*{speed}")]));
        Assert.InRange(heard.Length / (double)noise.Length, 0.99, 1.01);
        var (still, most) = (0, 0);
        for (var i = 0; i < heard.Length; i++)
        {
            still = heard[i] == 0 ? still + 1 : 0;
            most = Math.Max(most, still);
        }
        Assert.InRange(most, 0, 20);
    }

    /// <summary>Wrong times that go on for more than a second and that the file could hold are a hole. Times that come back end it: what follows is
    /// where its own times say, also where packets were lost beside them, and a seek into the silence hears what the file has there.</summary>
    [Theory]
    [InlineData("astray.ts", 3, -1, -1)]
    [InlineData("lost.ts", 3, 320, 339)]
    [InlineData("far.ts", 20, 320, 339)]
    public void WrongTimesThatGoOnAreMadeGood(string name, int by, int lostFrom, int lostTo)
    {
        TestMedia.Ensure();
        var noise = Noise(8, 19);
        var file = Make(name, Raw(noise, "noise.wav"), Kept(name), ["-bsf:a", string.Create(CultureInfo.InvariantCulture,
            $"setts=pts=PTS+between(N\\,200\\,319)*{by}/TB:dts=DTS{(lostFrom < 0 ? "" : $",noise=drop=between(n\\,{lostFrom}\\,{lostTo})")}")]);
        using var decoder = new FfmpegAudioDecoder(file);
        Same(Read(decoder, 2 * Rate), noise, 0, "before them");
        Read(decoder, Rate / 2);
        decoder.Seek(3_500_000_000);
        Same(Read(decoder, Rate), noise, 35L * Rate / 10, "from a seek into their silence");
        decoder.Seek(0);
        decoder.Skip(65L * Rate / 10);
        Same(Read(decoder, 3 * Rate), noise, 65L * Rate / 10, "after them");
        Assert.Equal((8L * Rate, true), (decoder.PositionSamples, decoder.EndOfStream));
    }

    /// <summary>The length a file of joined recordings states is one part's: a hole beyond it is a hole.</summary>
    [Fact]
    public void AHoleBeyondAJoinedFilesStatedEndIsSilence()
    {
        TestMedia.Ensure();
        var (first, second) = (Noise(6, 22), Noise(1, 23));
        var (a, b) = (Make("a.ts", Raw(first, "a.wav"), Kept(".ts"), ["-bsf:a", "setts=ts=TS+if(gte(N\\,400)\\,2/TB\\,0)"]), Make("b.ts", Raw(second, "b.wav"), Kept(".ts")));
        File.WriteAllBytes(At("both.ts"), [.. File.ReadAllBytes(a), .. File.ReadAllBytes(b)]);
        using (var decoder = new FfmpegAudioDecoder(At("both.ts")))
            Assert.InRange(decoder.DurationNs, 1, 2_000_000_000);
        var heard = All(At("both.ts"));
        var joined = Timeline((0, first[..(Rate * 8)]), (6L * Rate, first[(Rate * 8)..]), (8L * Rate, second));
        Same(heard, joined, 0, "both.ts");
        Assert.Equal(joined.Length, heard.Length);
    }

    /// <summary>A hole is as long as it is though the packets after it do not bear each other's times out: five that came in with one time, lone ones
    /// with a hole behind each, and a file's last.</summary>
    [Theory]
    [InlineData("groups.mkv", "2*gte(N\\,200)-0.01*mod(N\\,5)", 200, 2.0)]
    [InlineData("last.mkv", "2*gte(N\\,399)", 399, 2.0)]
    public void AHoleIsMadeWhateverComesAfterIt(string name, string by, int from, double seconds)
    {
        TestMedia.Ensure();
        var noise = Noise(4, 24);
        var heard = All(Make(name, Raw(noise, "noise.wav"), Kept(name), ["-bsf:a", $"setts=ts=TS+({by})/TB"]));
        var begins = from * 480;
        Same(heard[..(begins * 2)], noise, 0, "before it");
        var after = Array.FindIndex(heard, begins * 2, s => s != 0) / 2;
        log.WriteLine($"{name}: {(after - begins) * 1000.0 / Rate:0.00} ms of silence");
        Assert.InRange((after - begins) / (double)Rate, seconds - 0.05, seconds + 0.001);
        Same(heard[(after * 2)..], noise[(begins * 2)..], 0, "after it");
    }

    /// <summary>A minute without sound in a film is that long: its picture goes on, so it is no other recording's clock.</summary>
    [Fact]
    public void AMinuteWithoutSoundInAFilmIsSilence()
    {
        TestMedia.Ensure();
        var noise = Noise(4, 70);
        var heard = All(Make("minute.ts", Picture(4), Raw(noise, "noise.wav"), ["-c:v", "mpeg4"], Kept(".ts"), ["-bsf:a", "setts=ts=TS+gte(N\\,200)*70/TB"]));
        var timeline = Timeline((0, noise[..(Rate * 4)]), (72L * Rate, noise[(Rate * 4)..]));
        Same(heard, timeline, 0, "minute.ts");
        Assert.Equal(timeline.Length, heard.Length);
    }

    /// <summary>Packets that come one by one, a hole behind each, are each where they say.</summary>
    [Fact]
    public void LonePacketsAreWhereTheySay()
    {
        TestMedia.Ensure();
        var noise = Noise(2, 25);
        var file = Make("lone.mkv", Raw(noise, "noise.wav"), ["-c:a", "pcm_s16le", "-af", "asetnsamples=n=4800", "-bsf:a", "setts=ts=TS+N*0.4/TB"]);
        var timeline = Timeline([.. Enumerable.Range(0, 20).Select(n => (n * 24_000L, noise[(n * 9600)..((n + 1) * 9600)]))]);
        HeardAs(file, timeline, 0, Rate / 4, 24_000, 3 * Rate);
    }

    /// <summary>What is made up for of a loss under a tenth of a second is made up for at 0.4 % at the most: no half second is heard more than two
    /// milliseconds shorter or longer.</summary>
    [Fact]
    public void AnEasingBendsNoPitch()
    {
        TestMedia.Ensure();
        var apart = Apart(All(Make("eased.mkv", Raw(Knocks(30), "knocks.wav"), Kept("eased.mkv"), Without("between(n\\,110\\,118)"))));
        log.WriteLine($"{apart.Min():0.00} to {apart.Max():0.00} ms, {apart[^1]:0.00} at last");
        Assert.InRange(apart.Min(), -91, -80);
        Assert.InRange(apart[^1], -2, 2);
        Assert.All(apart.Skip(3).Zip(apart.Skip(2), (after, before) => after - before), by => Assert.InRange(by, -0.1, 2.1));
    }

    /// <summary>A bare MP3 has all of its sound from its first sample: what its header says to leave out is left out, and no more.</summary>
    [Theory]
    [InlineData(48000)]
    [InlineData(44100)]
    public void ABareMp3HasAllOfItsSound(int rate)
    {
        TestMedia.Ensure();
        var heard = All(Make("m.mp3", Raw(Knocks(5), "knocks.wav"), ["-ar", rate.ToString(CultureInfo.InvariantCulture), "-c:a", "libmp3lame", "-b:a", "192k"]));
        Assert.InRange(heard.Length / 2 - 5 * Rate, -2, 2);
        Assert.All(Apart(heard), by => Assert.InRange(by, -1, 1));
    }

    /// <summary>A skip answers what it skipped, over a day of silence too.</summary>
    [Fact]
    public void ADayOfSilenceIsCounted()
    {
        TestMedia.Ensure();
        var file = Make("day.mkv", Raw(Noise(2, 20), "noise.wav"), Kept("day.mkv"), ["-bsf:a", "setts=ts=TS+if(gte(N\\,100)\\,86400/TB\\,0)"]);
        using var decoder = new FfmpegAudioDecoder(file);
        Assert.Equal((50_000L * Rate, 50_000L * Rate), (decoder.Skip(50_000L * Rate), decoder.PositionSamples));
    }

    /// <summary>Files that count their packets' times from a bit rate, which come out wrong, are heard sample for sample as FFmpeg decodes them.</summary>
    [Theory]
    [InlineData("w.wav", "wmav2", 48000, 40)]
    [InlineData("a.ac3", "ac3", 44100, 100)]
    [InlineData("d.dts", "dca", 44100, 60)]
    public void TimesThatAreOnlyCountedMoveNothing(string name, string codec, int rate, int seconds)
    {
        TestMedia.Ensure();
        var file = Make(name, ["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"sine=440:r={rate}:d={seconds}")], ["-c:a", codec, "-strict", "-2"]);
        var plain = File.ReadAllBytes(Make("plain.f32", ["-i", file, "-ac", "2", "-f", "f32le"]));
        using var decoder = new FfmpegAudioDecoder(file);
        long heard = 0, some;
        while ((some = decoder.Skip(Rate)) > 0)
            heard += some;
        log.WriteLine($"{name}: {heard} samples, FFmpeg {plain.Length / 8.0 * Rate / rate:0}, {decoder.Problem}");
        Assert.InRange(heard - plain.Length / 8.0 * Rate / rate, -2, 2);
        Assert.Equal("", decoder.Problem);
    }

    /// <summary>A film in AVI whose coder gives nothing for its first packet has its sound beside its picture.</summary>
    [Theory]
    [InlineData(48000)]
    [InlineData(22050)]
    public void AnAvisFirstPacketThatGivesNothingDelaysNothing(int rate)
    {
        TestMedia.Ensure();
        var knocks = $"aevalsrc=if(lt(mod(t\\,0.5)\\,0.004)\\,0.8*sin(2*PI*1000*t)\\,0):s={rate.ToString(CultureInfo.InvariantCulture)}:d=4";
        var heard = All(Make("v.avi", Picture(4), ["-f", "lavfi", "-i", knocks], ["-c:v", "mpeg4", "-c:a", "libvorbis"]));
        for (var knock = 1; knock < 8; knock++)
        {
            var from = ((knock * Rate / 2) - (Rate / 5)) * 2;
            var first = from + Array.FindIndex(heard[from..(from + (Rate * 4 / 5))], s => Math.Abs(s) > 0.3f);
            Assert.InRange((first / 2) - (knock * Rate / 2), -Rate / 200, Rate / 200);
        }
    }

    /// <summary>That beginning holds after a seek too: what is heard from there is what was heard there.</summary>
    [Fact]
    public void AnAviIsHeardTheSameAfterASeek()
    {
        TestMedia.Ensure();
        using var decoder = new FfmpegAudioDecoder(Make("w.avi", Picture(4), Raw(Noise(4, 31), "noise.wav"), ["-c:v", "mpeg4", "-c:a", "wmav2"]));
        var whole = Read(decoder, 3 * Rate);
        foreach (var at in (int[])[2 * Rate, Rate, 0])
        {
            decoder.Seek(at * 1_000_000_000L / Rate);
            var heard = Read(decoder, Rate / 4);
            Assert.InRange(heard.Zip(whole.Skip(at * 2), (a, b) => Math.Abs(a - b)).Max(), 0f, 0.002f);
        }
    }

    /// <summary>A sound alone is heard from its first sample, also where FFmpeg puts its beginning later than its packets do (Opus made of 8 kHz).</summary>
    [Fact]
    public void ASoundAloneIsHeardFromItsFirstSample()
    {
        TestMedia.Ensure();
        var file = Make("o.mka", ["-f", "lavfi", "-i", "aevalsrc=if(lt(t\\,0.02)\\,0.7*sin(2*PI*1000*t)\\,0):s=8000:d=1"], ["-c:a", "libopus"]);
        using var decoder = new FfmpegAudioDecoder(file);
        var heard = Read(decoder, Rate / 10);
        Assert.InRange(Array.FindIndex(heard, s => Math.Abs(s) > 0.3f) / 2, 0, Rate / 200);
        Assert.InRange(Array.FindLastIndex(heard, s => Math.Abs(s) > 0.3f) / 2, Rate * 17 / 1000, Rate * 25 / 1000);
        // The coder's delay is no whole number of the container's milliseconds.
        decoder.Seek(0);
        Assert.InRange(Array.FindIndex(Read(decoder, Rate / 10), s => Math.Abs(s) > 0.3f) / 2, 0, Rate / 200);
    }

    /// <summary>One packet whose time is another's moves nothing.</summary>
    [Fact]
    public void OneTimeAstrayMovesNothing()
    {
        TestMedia.Ensure();
        var noise = Noise(2, 11);
        var heard = All(Make("astray.mkv", Raw(noise, "noise.wav"), Kept("astray.mkv"), ["-bsf:a", "setts=pts=PTS+if(eq(N\\,100)\\,5/TB\\,0):dts=DTS"]));
        Same(heard, noise, 0, "astray.mkv");
        Assert.Equal(noise.Length, heard.Length);
    }

    /// <summary>Silence with a knock at each half second but the first: 2 ms, which a lossy codec leaves where it is.</summary>
    private static short[] Knocks(double seconds)
    {
        var samples = new short[(int)(seconds * Rate) * 2];
        for (var at = Rate / 2; at * 2 + 192 <= samples.Length; at += Rate / 2)
            samples.AsSpan(at * 2, 192).Fill(26_000);
        return samples;
    }

    /// <summary>How far each knock heard is from its half second, in milliseconds, by where its loudness lies.</summary>
    private static double[] Apart(float[] heard)
    {
        var apart = new List<double>();
        for (var at = Rate / 2; at + Rate / 4 < heard.Length / 2; at += Rate / 2)
        {
            double all = 0, placed = 0;
            for (var n = at - Rate / 5; n < at + Rate / 5; n++)
            {
                var power = (double)heard[n * 2] * heard[n * 2];
                all += power;
                placed += power * (n - at - 47.5);
            }
            Assert.True(all > 1, $"no knock at {at / Rate}.{at % Rate * 10 / Rate} s");
            apart.Add(placed / all * 1000 / Rate);
        }
        return [.. apart];
    }

    /// <summary>A lost packet's length is made up without a cut, a little at a time: what follows is no further from its place than what was lost
    /// is long, and ends in it. Losses that go on are made up for before they come to more than a tenth of a second.</summary>
    [Theory]
    [InlineData("aac.mkv", "aac", "eq(n\\,60)", 22.0, 2.0)]
    [InlineData("aac.mp4", "aac", "eq(n\\,60)", 22.0, 2.0)]
    [InlineData("aac.flv", "aac", "eq(n\\,60)", 22.0, 2.0)]
    [InlineData("mp3.mkv", "libmp3lame", "eq(n\\,60)", 25.0, 2.0)]
    [InlineData("opus.webm", "libopus", "eq(n\\,60)", 21.0, 2.0)]
    [InlineData("small.webm", "libopus", "eq(mod(n\\,8)\\,4)", 103.0, 103.0)]
    public void ALostPacketLeavesTheRestInItsPlace(string name, string codec, string gone, double mostMs, double atLastMs)
    {
        TestMedia.Ensure();
        string[] length = name == "small.webm" ? ["-frame_duration", "2.5"] : [];
        var whole = Apart(All(Make("whole" + Path.GetExtension(name), Raw(Knocks(10), "knocks.wav"), ["-c:a", codec, "-b:a", "192k"], length)));
        var lost = Apart(All(Make(name, Raw(Knocks(10), "knocks.wav"), ["-c:a", codec, "-b:a", "192k"], length, Without(gone))));
        // FLV keeps no word of the encoder's own first frame (21 ms), so the whole file has it too.
        double[] apart = [.. lost.Zip(whole, (l, w) => l - w)];
        log.WriteLine($"{name}: with packets lost {apart.Min():0.00} to {apart.Max():0.00} ms from the whole file, {apart[^1]:0.00} at last");
        Assert.Equal(whole.Length, lost.Length);
        Assert.All(apart, by => Assert.InRange(by, -mostMs, mostMs));
        Assert.InRange(apart[^1], -atLastMs, atLastMs);
    }

    /// <summary>The sharpest turn in a tone of 440 Hz at half scale: what is left at each sample of the two before it. A sample out of place in it is a
    /// click.</summary>
    private static double Sharpest(float[] heard)
    {
        var (turn, worst) = (2 * Math.Cos(2 * Math.PI * 440 / Rate), 0.0);
        for (var n = Rate / 4; n < heard.Length / 2 - Rate / 10; n++)
            worst = Math.Max(worst, Math.Abs(heard[n * 2] - turn * heard[n * 2 - 2] + heard[n * 2 - 4]));
        return worst;
    }

    /// <summary>Times rounded to a container's milliseconds, at 44.1 kHz and 48, move no sample; times that run a little slow or fast are followed
    /// without a click, and the sound is where they say within the tolerance.</summary>
    [Theory]
    [InlineData("a.mkv", "aac", 44100, 1.0)]
    [InlineData("m.mkv", "libmp3lame", 44100, 1.0)]
    [InlineData("a.flv", "aac", 44100, 1.0)]
    [InlineData("m.flv", "libmp3lame", 44100, 1.0)]
    [InlineData("p.mkv", "pcm_s16le", 44100, 1.0)]
    [InlineData("o.webm", "libopus", 48000, 1.0)]
    [InlineData("slow.mkv", "pcm_s16le", 48000, 1.0005)]
    [InlineData("fast.mkv", "pcm_s16le", 48000, 0.9995)]
    [InlineData("slow44.mkv", "aac", 44100, 1.0005)]
    [InlineData("fast44.mkv", "aac", 44100, 0.9995)]
    [InlineData("w.wma", "wmav2", 44100, 1.0)]
    [InlineData("w32.wma", "wmav2", 32000, 1.0)]
    public void RoundedTimesAndTimesThatRunSlowMakeNoClick(string name, string codec, int rate, double times)
    {
        TestMedia.Ensure();
        const double Seconds = 60;
        var heard = All(Make(name, ["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"aevalsrc=0.5*sin(2*PI*440*t):s={rate}:d={Seconds}")], ["-c:a", codec, "-b:a", "192k"],
            times == 1 ? [] : ["-bsf:a", string.Create(CultureInfo.InvariantCulture, $"setts=ts=TS*{times}")]));
        var (sharpest, length) = (Sharpest(heard), heard.Length / 2 * 1000.0 / Rate);
        log.WriteLine($"{name}: sharpest turn {sharpest:0.0000}, {length:0.0} ms of {Seconds * times * 1000:0.0}");
        // A millisecond of this tone left out turns it by 0.03 at the least.
        Assert.True(sharpest < 0.01, $"a click of {sharpest}");
        // WMA's encoder begins with frames of its own making, whose times count.
        Assert.InRange(length - Seconds * times * 1000, -12, codec == "wmav2" ? 100 : 40);
    }
}
