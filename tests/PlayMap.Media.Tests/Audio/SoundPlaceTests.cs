using System.Globalization;
using System.Runtime.InteropServices;
using PlayMap.Core.Numerics;
using PlayMap.Media.Audio;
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
}
