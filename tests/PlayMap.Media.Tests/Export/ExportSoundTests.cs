using FFmpeg.AutoGen;
using PlayMap.Core.Export;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Media.Audio;
using PlayMap.Media.Export;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Tests.Optimise;

namespace PlayMap.Media.Tests.Export;

/// <summary>A run's sound: each item at its own instants, from its own place and at its own volume, as long as the pictures; and what a player
/// gets of it from a finished file, beside the picture it belongs to.</summary>
public sealed unsafe class ExportSoundTests : IDisposable
{
    private const long Second = 1_000_000_000;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-exportsound-");

    public ExportSoundTests() => TestMedia.Ensure();

    public void Dispose() => _folder.Delete(recursive: true);

    private string At(string name) => Path.Combine(_folder.FullName, name);

    /// <summary>A WAV whose left is a wave of a sample's place, and whose right is half that.</summary>
    private string Wave(string name, double seconds, Func<long, double> left)
    {
        var samples = (long)(seconds * ExportSound.Rate);
        using var file = File.Create(At(name));
        file.Write(ExportSound.Header(samples * ExportSound.FrameBytes));
        for (long n = 0; n < samples; n++)
        {
            foreach (var share in (double[])[1, 0.5])
            {
                var value = (int)Math.Round(left(n) * share * 8_388_607);
                file.Write([(byte)value, (byte)(value >> 8), (byte)(value >> 16)]);
            }
        }
        return At(name);
    }

    /// <summary>One sample alone at a time in seconds.</summary>
    private string Click(string name, double seconds, double at) => Wave(name, seconds, n => n == (long)Math.Round(at * ExportSound.Rate) ? 0.8 : 0);

    /// <summary>A stretch of 2 ms at a time in seconds: what a lossy encoder keeps of a click.</summary>
    private string Knock(string name, double seconds, double at) => Wave(name, seconds, n => n >= (long)Math.Round(at * ExportSound.Rate) && n < (long)Math.Round(at * ExportSound.Rate) + 96 ? 0.8 : 0);

    private float[] Written(IEnumerable<RunSound> sounds, double seconds)
    {
        var samples = (long)(seconds * ExportSound.Rate);
        ExportSound.Write(At("run.wav"), sounds, samples, () => { });
        var bytes = File.ReadAllBytes(At("run.wav"));
        Assert.Equal(ExportSound.HeaderBytes + samples * ExportSound.FrameBytes, bytes.Length);
        return Heard(At("run.wav"));
    }

    private static float[] Heard(string file)
    {
        using var decoder = new FfmpegAudioDecoder(file);
        var heard = new List<float>();
        var block = new float[9600];
        int read;
        while ((read = decoder.Read(block)) > 0)
            heard.AddRange(block.AsSpan(0, read * 2));
        return [.. heard];
    }

    /// <summary>Where the left is loud, by sample, and how loud.</summary>
    private static List<(long At, double Level)> Loud(float[] stereo) =>
        [.. Enumerable.Range(0, stereo.Length / 2).Where(n => Math.Abs(stereo[n * 2]) > 0.05).Select(n => ((long)n, Math.Round(stereo[n * 2], 3)))];

    [Fact]
    public void EachItemIsHeardFromItsInstantAtItsVolumeAndNothingBetween()
    {
        var (a, b) = (Click("a.wav", 2, 0.75), Click("b.wav", 2, 0.25));
        var heard = Written([new("a", a, 0, Second, Second / 2, 1, 0.5), new("b", b, 3 * Second / 2, 2 * Second, 0, 1, 2)], 2.5);
        Assert.Equal(5 * ExportSound.Rate, heard.Length);
        // Louder than a file holds is held at its loudest, as the air's own output holds it.
        Assert.Equal([(12_000, 0.4), (84_000, 1.0)], Loud(heard));
        Assert.Equal(0.2, heard[12_000 * 2 + 1], 3);
    }

    [Fact]
    public void AnItemThatEndsBeforeItsFileDoesIsCutThereAndAFileThatEndsFirstIsFollowedBySilence()
    {
        var steady = Wave("steady.wav", 1, _ => 0.5);
        var heard = Written([new("a", steady, 0, Second / 10, 0, 1, 1), new("b", steady, Second / 5, 2 * Second, Second / 2, 1, 1)], 2);
        var loud = Loud(heard).Select(l => l.At).ToList();
        Assert.Equal(4800 + 24_000, loud.Count);
        Assert.Equal((0, 4799, 9600, 33_599), (loud[0], loud[4799], loud[4800], loud[^1]));
    }

    /// <summary>The pitch goes with the rate, as on the air.</summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(1.25)]
    [InlineData(2.0)]
    public void ARateMovesTheSoundWithThePicture(double rate)
    {
        const double Tone = 2 * Math.PI * 500 / ExportSound.Rate;
        var heard = Written([new("a", Wave("tone.wav", 2, n => 0.5 * Math.Sin(Tone * n)), 0, 9 * Second / 10, 0, rate, 1)], 0.9);
        // The file is silent before its first sample, so what lies between that and the next is none of the wave's.
        var worst = Enumerable.Range(2, heard.Length / 2 - 2).Max(n => Math.Abs(heard[n * 2] - 0.5 * Math.Sin(Tone * n * rate)));
        Assert.True(worst < 0.002, $"{worst}");
        Assert.Equal((AudioOut.MinRate, AudioOut.MaxRate), (ExportPlan.SlowestHeard, ExportPlan.FastestHeard));
    }

    [Fact]
    public void AFileThatCannotBeReadIsNamedWithoutItsFolder()
    {
        foreach (var name in (string[])["gone.wav", "text.wav"])
        {
            File.WriteAllText(At("text.wav"), "no sound at all");
            var words = Assert.Throws<InvalidDataException>(() => Written([new("a", At(name), 0, Second, 0, 1, 1)], 1)).Message;
            Assert.Equal($"{name} has no sound this node can read", words);
        }
    }

    [Fact]
    public void ItIsAskedBetweenItsBlocksWhetherToGoOn()
    {
        var asked = 0;
        ExportSound.Write(At("run.wav"), [], ExportSound.Rate, () => asked++);
        Assert.Equal(10, asked);
        Assert.Throws<OperationCanceledException>(() => ExportSound.Write(At("run.wav"), [], ExportSound.Rate, () => throw new OperationCanceledException()));
    }

    /// <summary>Four hours and a half are more bytes than the four a WAV counts in.</summary>
    [Fact]
    public void ALengthPastFourGigabytesIsKeptWhole()
    {
        // 5 GB said by a file that ends after its header and a second.
        const long Samples = 5_000_000_000 / ExportSound.FrameBytes;
        foreach (var (samples, kind) in ((long, string)[])[(ExportSound.Rate, "RIFF"), (Samples, "RF64")])
        {
            using (var file = File.Create(At("long.wav")))
            {
                file.Write(ExportSound.Header(samples * ExportSound.FrameBytes));
                file.Write(new byte[ExportSound.Rate * ExportSound.FrameBytes]);
            }
            Assert.Equal(kind, System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(At("long.wav")), 0, 4));
            using var input = MediaInput.Open(At("long.wav"));
            Assert.Equal(samples, input.Stream(0)->duration);
        }
        Assert.Equal((long)Math.Round(215_785 * 1001m / 60_000 * 48_000), ExportSound.Samples(FrameRate.Fps5994, 215_785));
        Assert.Equal(80 + 7200L * 288_000, ExportSound.Bytes(FrameRate.Fps25, 7200 * 25));
    }

    /// <summary>What is heard as picture n comes up is heard there in the file: in the first item, on the second one's first picture, and
    /// after it, at a rate whose frames begin between samples.</summary>
    [Theory]
    [InlineData("hap-q")]
    [InlineData("av1")]
    public void AClickOnAPictureStaysOnItAcrossTheItemsOfARun(string kind)
    {
        const int Width = 64, Height = 64, Frames = 90;
        var rate = FrameRate.Fps2997;
        int[] clicks = [10, 45, 70];
        double In(int frame, int from) => (rate.TimeOf(frame) - rate.TimeOf(from)) / 1e9;
        var first = Knock("first.wav", 2, In(10, 0));
        var second = At("second.wav");
        using (var file = File.Create(second))
        {
            file.Write(ExportSound.Header(2L * ExportSound.Rate * ExportSound.FrameBytes));
            var bytes = new byte[2 * ExportSound.Rate * ExportSound.FrameBytes];
            foreach (var at in (double[])[0, In(70, 45)])
                bytes.AsSpan((int)Math.Round(at * ExportSound.Rate) * ExportSound.FrameBytes, 96 * ExportSound.FrameBytes).Fill(0x60);
            file.Write(bytes);
        }
        ExportSound.Write(At("run.wav"), [new("a", first, 0, rate.TimeOf(45), 0, 1, 1), new("b", second, rate.TimeOf(45), rate.TimeOf(Frames), 0, 1, 1)],
            ExportSound.Samples(rate, Frames), () => { });

        using var hap = new PlainHap(HapCodec.HapQ);
        var made = At("made" + ExportFormat.Find(kind)!.Ending);
        using (IExportFile file = kind == "av1" ? new Av1File(made, Width, Height, rate, Frames, At("run.wav")) : new ExportFile(made, Width, Height, rate, Frames, hap.Encode, At("run.wav")))
        {
            var picture = new byte[Width * Height * 4];
            for (var k = 0; k < Frames; k++)
            {
                picture.AsSpan().Fill(clicks.Contains(k) ? (byte)255 : (byte)40);
                file.Write(picture);
            }
            var whole = file.Finish(() => { }, CancellationToken.None);
            Assert.Equal((Frames, kind == "av1" ? "aac, 256 kbit/s" : "pcm_s24le copied"), (whole.Frames, whole.Sound));
        }

        Assert.Equal(rate.TimeOf(clicks[1]), PictureTimes.Of(made)[clicks[1]]);
        using (var input = MediaInput.Open(made))
        {
            Assert.Equal((0, 0), (input.StartTs(input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO)), input.StartTs(input.BestStream(AVMediaType.AVMEDIA_TYPE_AUDIO))));
        }
        var heard = Heard(made);
        Assert.InRange(heard.Length / 2, ExportSound.Samples(rate, Frames), ExportSound.Samples(rate, Frames) + 1024);
        var loud = Enumerable.Range(0, heard.Length / 2).Where(n => Math.Abs(heard[n * 2]) > 0.3).Select(n => n * 1000.0 / ExportSound.Rate).ToList();
        foreach (var click in clicks)
        {
            var at = rate.TimeOf(click) / 1e6;
            // A frame is 33 ms; what an encoder smears of a click is a few.
            Assert.Contains(loud, l => Math.Abs(l - at) < 1);
            loud.RemoveAll(l => l > at - 5 && l < at + 7);
        }
        Assert.Empty(loud);
    }

    [Theory]
    [InlineData("hap-q")]
    [InlineData("av1")]
    public void AFileWhoseSoundIsShorterThanItsPicturesIsRefused(string kind)
    {
        ExportSound.Write(At("run.wav"), [], ExportSound.Rate / 2, () => { });
        using var hap = new PlainHap(HapCodec.HapQ);
        var made = At("made" + ExportFormat.Find(kind)!.Ending);
        using IExportFile file = kind == "av1" ? new Av1File(made, 64, 64, FrameRate.Fps25, 25, At("run.wav")) : new ExportFile(made, 64, 64, FrameRate.Fps25, 25, hap.Encode, At("run.wav"));
        for (var k = 0; k < 25; k++)
            file.Write(new byte[64 * 64 * 4]);
        Assert.Contains("samples of sound; 48000 were given", Assert.Throws<InvalidDataException>(() => file.Finish(() => { }, CancellationToken.None)).Message, StringComparison.Ordinal);
    }

    /// <summary>A file whose sound is late, silent, on the other side or another's is found out.</summary>
    [Theory]
    [InlineData("hap-q", "")]
    [InlineData("av1", "")]
    [InlineData("hap-q", "late")]
    [InlineData("av1", "late")]
    [InlineData("hap-q", "a little late")]
    [InlineData("av1", "a little late")]
    [InlineData("hap-q", "silent")]
    [InlineData("av1", "silent")]
    [InlineData("hap-q", "sides")]
    [InlineData("av1", "sides")]
    public void AFileOfAnotherSoundIsRefused(string kind, string fault)
    {
        const int Frames = 50;
        var random = new Pcg32(11);
        // Noise, a sweep to past what anyone hears, and a stretch of silence.
        double Left(long n) => n < 24_000 ? random.NextUInt() / (double)uint.MaxValue - 0.5
            : n < 60_000 ? 0.5 * Math.Sin(Math.PI * (n - 24_000.0) * (n - 24_000.0) / 36_000 * 23_000 / ExportSound.Rate) : n < 72_000 ? 0 : 0.3 * Math.Sin(n * 0.05);
        var wave = Wave("run.wav", 2, Left);
        using var hap = new PlainHap(HapCodec.HapQ);
        var ending = ExportFormat.Find(kind)!.Ending;
        IExportFile Make(string path, string sound, Action? written = null) => kind == "av1" ? new Av1File(path, 64, 64, FrameRate.Fps25, Frames, sound) { Written = written }
            : new ExportFile(path, 64, 64, FrameRate.Fps25, Frames, hap.Encode, sound) { Written = written };
        void Fill(IExportFile file)
        {
            for (var k = 0; k < Frames; k++)
                file.Write(new byte[64 * 64 * 4]);
        }
        var (made, other) = (At("made" + ending), At("other" + ending));
        if (fault is "silent" or "sides")
        {
            var bytes = File.ReadAllBytes(wave);
            for (var at = ExportSound.HeaderBytes; at < bytes.Length; at += ExportSound.FrameBytes)
            {
                if (fault == "silent")
                    bytes.AsSpan(at, ExportSound.FrameBytes).Clear();
                else
                    (bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3], bytes[at + 4], bytes[at + 5]) = (bytes[at + 3], bytes[at + 4], bytes[at + 5], bytes[at], bytes[at + 1], bytes[at + 2]);
            }
            File.WriteAllBytes(At("other.wav"), bytes);
            using var file = Make(other, At("other.wav"));
            Fill(file);
            file.Finish(() => { }, CancellationToken.None);
        }
        using var asked = Make(made, wave, () =>
        {
            if (fault is "silent" or "sides")
                File.Move(other, made, overwrite: true);
            if (!fault.EndsWith("late", StringComparison.Ordinal))
                return;
            TestMedia.Run("-i", made, "-itsoffset", fault == "late" ? "0.5" : "0.02", "-i", made, "-map", "0:v", "-map", "1:a", "-c", "copy", other);
            File.Move(other, made, overwrite: true);
        });
        Fill(asked);
        if (fault.Length == 0)
        {
            Assert.Equal(Frames, asked.Finish(() => { }, CancellationToken.None).Frames);
            return;
        }
        Assert.Contains(fault.EndsWith("late", StringComparison.Ordinal) ? "sound is at another instant than its pictures" : "is not the sound it was given",
            Assert.Throws<InvalidDataException>(() => asked.Finish(() => { }, CancellationToken.None)).Message, StringComparison.Ordinal);
    }

    private string Say(string file, double seconds) =>
        ExportSound.Write(At("run.wav"), [new("a", At(file), 0, (long)(seconds * Second), 0, 1, 1)], (long)(seconds * ExportSound.Rate), () => { });

    /// <summary>A stretch of a file's bytes gone, as a bad copy leaves it.</summary>
    private void Spoil(string from, string to, double at, double until)
    {
        var bytes = File.ReadAllBytes(At(from));
        bytes.AsSpan((int)(bytes.Length * at), (int)(bytes.Length * (until - at))).Clear();
        File.WriteAllBytes(At(to), bytes);
    }

    [Fact]
    public void SoundThatCannotBeReadStopsTheFileAndNamesItsClip()
    {
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:d=7.2", "-c:a", "aac", At("tone.m4a"));
        Spoil("tone.m4a", "bad.m4a", 0.4, 0.6);
        Assert.Equal("", Say("tone.m4a", 7.2));
        var words = Assert.Throws<InvalidDataException>(() => Say("bad.m4a", 7.2)).Message;
        Assert.Matches("^bad\\.m4a's sound cannot be read from 0:0[23] on: replace the file, or set its item's volume to 0$", words);
        Assert.Equal("", Say("bad.m4a", 2));
    }

    /// <summary>So does sound of which nothing can be read from the item's beginning to the file's end: no silent file is made of it.</summary>
    [Theory]
    [InlineData("aac", 0, 0, 6)]
    [InlineData("aac", 3, 4, 2)]
    [InlineData("aac", 3, 4, 0.5)]
    [InlineData("libmp3lame", 0, 0, 6)]
    [InlineData("libmp3lame", 3, 4, 2)]
    public void SoundThatCannotBeReadToItsEndStopsTheFile(string codec, double damaged, double from, double seconds)
    {
        TestMedia.Run("-f", "lavfi", "-i", "testsrc2=s=64x64:r=25:d=6", "-f", "lavfi", "-i", "sine=440:r=48000:d=6", "-c:v", "mpeg4", "-c:a", codec,
            "-bsf:a", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"noise=amount=gte(pts*tb\\,{damaged})"), At("film.mp4"));
        var words = Assert.Throws<InvalidDataException>(() => ExportSound.Write(At("run.wav"),
            [new("a", At("film.mp4"), 0, (long)(seconds * Second), (long)(from * Second), 1, 1)], (long)(seconds * ExportSound.Rate), () => { })).Message;
        Assert.Matches($"^film\\.mp4's sound cannot be read from 0:0{from} on: ", words);
    }

    /// <summary>A repaired MP4 whose last packet before a hole is damaged, and says it is as long as the hole: the hole is said, and no more than the
    /// packet is held to be lost.</summary>
    [Theory]
    [InlineData("aac", 1024)]
    [InlineData("flac", 4608)]
    public void ADamagedPacketBeforeAHoleIsNoLongerThanAPacket(string codec, int frame)
    {
        var (packet, after) = (2 * 48000 / frame, 4 * 48000 / frame);
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:r=48000:d=8", "-c:a", codec, "-frame_size", frame.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-bsf:a", $"noise=amount=eq(n\\,{packet}):drop=between(n\\,{packet + 1}\\,{after})", At("mended.mp4"));
        Assert.Matches("^mended\\.mp4's sound has a hole of (1\\.9|2\\.0|2\\.1) s at 0:0[12]: it is silent there$", Say("mended.mp4", 7.5));
    }

    /// <summary>A fragmented MP4 whose sound begins after its picture says 0 for the sound's first time: that is no hole.</summary>
    [Fact]
    public void ALateSoundInAFragmentedFilmIsNoHole()
    {
        TestMedia.Run("-f", "lavfi", "-i", "testsrc2=s=64x64:r=25:d=4", "-itsoffset", "0.6", "-f", "lavfi", "-i", "sine=440:d=3", "-c:v", "mpeg4", "-c:a", "aac",
            "-movflags", "frag_keyframe+empty_moov", At("late.mp4"));
        Assert.Equal("", Say("late.mp4", 3));
        Assert.Equal("", ExportSound.Write(At("run.wav"), [new("a", At("late.mp4"), 0, Second, Second / 4, 1, 1)], ExportSound.Rate, () => { }));
    }

    /// <summary>A hole in a file's sound, and sound that begins before its picture: a person is told. Sound that begins after its picture is where
    /// it belongs, and nothing is said of it.</summary>
    [Fact]
    public void SoundThatIsNotBesideItsPictureIsSaid()
    {
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:d=7.2", "-c:a", "mp2", At("tone.ts"));
        Spoil("tone.ts", "bad.ts", 0.4, 0.6);
        Assert.Equal("", Say("tone.ts", 7.2));
        Assert.Matches("^bad\\.ts's sound has a hole of 1\\.[45] s at 0:02: it is silent there$", Say("bad.ts", 7.2));
        TestMedia.Run("-f", "lavfi", "-i", "testsrc2=s=64x64:r=25:d=3", "-itsoffset", "0.5", "-f", "lavfi", "-i", "sine=440:d=2", "-c:v", "mpeg4", "-c:a", "aac", At("late.mp4"));
        Assert.Equal("", Say("late.mp4", 3));
        TestMedia.Run("-itsoffset", "0.4", "-f", "lavfi", "-i", "testsrc2=s=64x64:r=25:d=3", "-f", "lavfi", "-i", "sine=440:d=3.4", "-c:v", "mpeg4", "-c:a", "aac", At("early.mp4"));
        Assert.Equal("early.mp4's sound begins 0.4 s before its picture: that much of it is not heard", Say("early.mp4", 3));
        // Of a hole that runs on past its item's end, what the item has.
        Assert.Matches("^bad\\.ts's sound has a hole of 0\\.[45] s at 0:02: it is silent there$", Say("bad.ts", 3.3));
        // An item that begins further on has all of its sound.
        Assert.Equal("", ExportSound.Write(At("run.wav"), [new("a", At("early.mp4"), 0, Second, Second, 1, 1)], ExportSound.Rate, () => { }));
    }

    /// <summary>A hole in an MP4, which has no packet there but one before it that is stated as long as the hole.</summary>
    [Fact]
    public void AHoleInAnMp4IsSaid()
    {
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:d=6", "-c:a", "aac", "-bsf:a", "noise=drop=gte(n\\,94)*lt(n\\,141)", At("hole.mp4"));
        Assert.Matches("^hole\\.mp4's sound has a hole of 1\\.1 s at 0:02: it is silent there$", Say("hole.mp4", 5.9));
    }

    /// <summary>A hole is said by what the item has of it: from its own beginning on, the longest of several, and none that it only touches.</summary>
    [Theory]
    [InlineData("hole.mp4", "aac")]
    [InlineData("hole.mkv", "aac")]
    [InlineData("hole.ts", "aac")]
    [InlineData("hole.nut", "aac")]
    public void AHoleIsSaidByWhatItsItemHasOfIt(string name, string codec)
    {
        // Silent from 1.00 to 1.19 s, and from 3.0 to 5.0.
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:r=48000:d=8", "-c:a", codec, "-bsf:a", "noise=drop=between(n\\,47\\,55)+between(n\\,142\\,233)", At(name));
        string Of(double from, double seconds) => ExportSound.Write(At("run.wav"),
            [new("a", At(name), 0, (long)(seconds * Second), (long)(from * Second), 1, 1)], (long)(seconds * ExportSound.Rate), () => { });
        Assert.Equal($"{name}'s sound has a hole of 2.0 s at 0:03: it is silent there", Of(0, 7));
        Assert.Equal($"{name}'s sound has a hole of 1.0 s at 0:04: it is silent there", Of(4, 3));
        Assert.Equal($"{name}'s sound has a hole of 0.5 s at 0:04: it is silent there", Of(4, 0.5));
        Assert.Equal("", Of(4.95, 2));
    }

    /// <summary>What lies past an item's end is not the item's: a hole that is mostly there is said by the part before it, a longer one before it is
    /// not hidden by it, and what will not decode there stops nothing.</summary>
    [Fact]
    public void WhatIsPastAnItemsEndIsNotSaid()
    {
        // Silent from 2.0 to 3.0 s and from 10.0 to 16.0.
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:r=48000:d=20", "-c:a", "aac", "-bsf:a", "noise=drop=between(n\\,95\\,140)+between(n\\,470\\,750)", At("two.mkv"));
        Assert.Equal("two.mkv's sound has a hole of 1.0 s at 0:02: it is silent there", Say("two.mkv", 9.8));
        Assert.Equal("two.mkv's sound has a hole of 1.0 s at 0:02: it is silent there", Say("two.mkv", 10.3));
        Assert.Matches("^two\\.mkv's sound has a hole of [56]\\.\\d s at 0:(09|10): it is silent there$", Say("two.mkv", 16));
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:r=48000:d=20", "-c:a", "aac", "-bsf:a", "noise=amount=between(n\\,470\\,560)", At("spoilt.mkv"));
        Assert.Equal("", Say("spoilt.mkv", 9.8));
        Assert.Equal("", Say("spoilt.mkv", 9.95));
        Assert.Matches("^spoilt\\.mkv's sound cannot be read from 0:10 on:", Assert.Throws<InvalidDataException>(() => Say("spoilt.mkv", 12)).Message);
        // Nor what will not decode before it, or just past it.
        string From(string file, double from, double seconds, double rate = 1) => ExportSound.Write(At("run.wav"),
            [new("a", At(file), 0, (long)(seconds / rate * Second), (long)(from * Second), rate, 1)], (long)(seconds / rate * ExportSound.Rate), () => { });
        Assert.Equal("", Say("spoilt.mkv", 10.05));
        Assert.Equal("", From("spoilt.mkv", 12.05, 2));
        // The least that is said is so at any speed.
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:r=48000:d=16", "-c:a", "pcm_s16le", "-af", "asetnsamples=n=480", "-bsf:a", "noise=drop=between(n\\,1000\\,1012)", At("little.mkv"));
        Assert.Equal("little.mkv's sound has a hole of 0.1 s at 0:10: it is silent there", From("little.mkv", 8, 4));
        Assert.Equal("little.mkv's sound has a hole of 0.1 s at 0:10: it is silent there", From("little.mkv", 8, 6, 3));
        Assert.Equal("", From("little.mkv", 8, 1, 3));
        // An item shorter than what is decoded as its file is opened.
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:r=48000:d=5", "-c:a", "aac", "-bsf:a", "noise=amount=between(n\\,29\\,43)", At("short.mka"));
        Assert.Equal("", Say("short.mka", 0.5));
        Assert.Throws<InvalidDataException>(() => Say("short.mka", 2));
    }

    /// <summary>What an edit list leaves out before a film's first picture, and the first frames an encoder makes of its own, are nobody's sound: no
    /// word is said of them.</summary>
    [Fact]
    public void SoundThatWasCutAwayIsNotMissed()
    {
        string[] film = ["-f", "lavfi", "-i", "testsrc2=s=64x64:r=25:d=6", "-f", "lavfi", "-i", "sine=440:d=6", "-c:v", "mpeg4", "-g", "50"];
        TestMedia.Run([.. film, "-c:a", "aac", At("long.mp4")]);
        TestMedia.Run([.. film, "-c:a", "alac", At("long.mov")]);
        TestMedia.Run("-ss", "1.3", "-i", At("long.mp4"), "-c", "copy", At("trimmed.mp4"));
        TestMedia.Run("-ss", "1.3", "-i", At("long.mov"), "-c", "copy", At("trimmed.mov"));
        TestMedia.Run("-f", "lavfi", "-i", "sine=440:r=8000:d=5", "-c:a", "aac", At("speech.m4a"));
        Assert.All((string[])["trimmed.mp4", "trimmed.mov", "speech.m4a"], file => Assert.Equal("", Say(file, 4)));
    }

    /// <summary>A film's sound is in a run where the film has it: a knock on a picture stays on it, whichever of the two the film begins with.</summary>
    [Theory]
    [InlineData(0.52)]
    [InlineData(-0.4)]
    public void AFilmsSoundIsBesideItsPictureInTheRun(double late)
    {
        var knock = Knock("knock.wav", 2, 1);
        string Offset(double by) => by.ToString(System.Globalization.CultureInfo.InvariantCulture);
        TestMedia.Run("-itsoffset", Offset(Math.Max(0, -late)), "-f", "lavfi", "-i", "testsrc2=s=64x64:r=25:d=3", "-itsoffset", Offset(Math.Max(0, late)), "-i", knock, "-c:v", "mpeg4", "-c:a", "alac", At("film.mov"));
        // The item begins half a second into the film, a tenth of a second into the run.
        var heard = Written([new("a", At("film.mov"), Second / 10, 2 * Second, Second / 2, 1, 1)], 2);
        var begins = (long)Math.Round((1 + late - 0.5 + 0.1) * ExportSound.Rate);
        Assert.Equal((begins, begins + 95), (Loud(heard)[0].At, Loud(heard)[^1].At));
    }

    /// <summary>A sound alone that is shorter than its item was measured: the file has changed. A film's own sound may end before its picture.</summary>
    [Fact]
    public void ASoundThatEndsBeforeItsItemIsSaid()
    {
        var bytes = File.ReadAllBytes(Wave("whole.wav", 7.2, _ => 0.5));
        File.WriteAllBytes(At("cut.wav"), bytes[..(bytes.Length / 4)]);
        Assert.Equal("", Say("whole.wav", 7.2));
        Assert.Equal("cut.wav ends at 0:01, before its item does", Say("cut.wav", 7.2));
        TestMedia.Run("-f", "lavfi", "-i", "testsrc2=s=64x64:r=25:d=3", "-f", "lavfi", "-i", "sine=440:d=1", "-c:v", "mpeg4", "-c:a", "aac", At("film.mp4"));
        Assert.Equal("", Say("film.mp4", 3));
    }
}
