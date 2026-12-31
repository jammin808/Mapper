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
        foreach (var place in (int[])[Rate / 3, Rate, Rate + 1, Rate * 2, Rate * 2 + 777])
        {
            decoder.Seek(FfmpegAudioDecoder.SampleToNs(place));
            var heard = Read(decoder, 4800);
            // A container's milliseconds may put a packet half of one from its place.
            var best = double.MaxValue;
            for (var by = -48; by <= 48; by++)
                best = Math.Min(best, Enumerable.Range(0, heard.Length).Max(i => Math.Abs(heard[i] - all[(place + by) * 2 + i])));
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

    /// <summary>Two recordings joined whose second begins before the first has ended: what both hold is heard once, and the second goes on where
    /// its times say.</summary>
    [Fact]
    public void SoundThatOverlapsGoesOnBesideThePicture()
    {
        TestMedia.Ensure();
        var (first, second) = (Noise(2, 7), Noise(2, 8));
        string[] plain = ["-muxdelay", "0", "-muxpreload", "0"];
        var (a, b) = (Make("a.ts", Raw(first, "a.wav"), Kept(".ts"), plain), Make("b.ts", Raw(second, "b.wav"), Kept(".ts"), plain, ["-output_ts_offset", "1.8"]));
        File.WriteAllBytes(At("both.ts"), [.. File.ReadAllBytes(a), .. File.ReadAllBytes(b)]);
        var heard = All(At("both.ts"));
        Same(heard, [.. first, .. second[(Rate * 4 / 10)..]], 0, "both.ts");
        Assert.Equal(Rate * 38 / 10, heard.Length / 2);
    }

    /// <summary>Times that begin again in the middle of a file silence nothing: the sound goes on from where it is.</summary>
    [Fact]
    public void TimesThatBeginAgainDoNotSilenceTheRest()
    {
        TestMedia.Ensure();
        var (first, second) = (Noise(2, 9), Noise(2, 10));
        var (a, b) = (Make("a.ts", Raw(first, "a.wav"), Kept(".ts")), Make("b.ts", Raw(second, "b.wav"), Kept(".ts")));
        File.WriteAllBytes(At("both.ts"), [.. File.ReadAllBytes(a), .. File.ReadAllBytes(b)]);
        var heard = All(At("both.ts"));
        Same(heard, [.. first, .. second], 0, "both.ts");
        Assert.Equal(Rate * 4, heard.Length / 2);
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

    /// <summary>A lost packet leaves what follows it where it was, and so do many losses each too short to be moved for.</summary>
    [Theory]
    [InlineData("aac.mkv", "aac", "eq(n\\,60)", 2.0)]
    [InlineData("aac.mp4", "aac", "eq(n\\,60)", 2.0)]
    [InlineData("aac.flv", "aac", "eq(n\\,60)", 2.0)]
    [InlineData("mp3.mkv", "libmp3lame", "eq(n\\,60)", 2.0)]
    [InlineData("opus.webm", "libopus", "eq(n\\,60)", 2.0)]
    [InlineData("small.webm", "libopus", "eq(mod(n\\,8)\\,4)", 23.0)]
    public void ALostPacketLeavesTheRestInItsPlace(string name, string codec, string gone, double mostMs)
    {
        TestMedia.Ensure();
        string[] length = name == "small.webm" ? ["-frame_duration", "2.5"] : [];
        var whole = Apart(All(Make("whole" + Path.GetExtension(name), Raw(Knocks(6), "knocks.wav"), ["-c:a", codec, "-b:a", "192k"], length)));
        var lost = Apart(All(Make(name, Raw(Knocks(6), "knocks.wav"), ["-c:a", codec, "-b:a", "192k"], length, Without(gone))));
        log.WriteLine($"{name}: whole {whole.Min():0.00} to {whole.Max():0.00} ms, with packets lost {lost.Min():0.00} to {lost.Max():0.00} ms");
        // FLV keeps no word of the encoder's own first frame (21 ms), so the whole file has it too.
        Assert.All(lost.Zip(whole), k => Assert.InRange(k.First - k.Second, -mostMs, mostMs));
    }

    /// <summary>The sharpest turn in a tone of 440 Hz at half scale: what is left at each sample of the two before it. A sample out of place in it is a
    /// click.</summary>
    private static double Sharpest(float[] heard)
    {
        var (turn, worst) = (2 * Math.Cos(2 * Math.PI * 440 / Rate), 0.0);
        for (var n = Rate / 10; n < heard.Length / 2 - Rate / 10; n++)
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
        Assert.InRange(length - Seconds * times * 1000, -12, 40);
    }
}
