using FFmpeg.AutoGen;
using PlayMap.Core.Export;
using PlayMap.Core.Media.Hap;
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
            var whole = file.Finish(CancellationToken.None);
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
        Assert.Contains("samples of sound; 48000 were given", Assert.Throws<InvalidDataException>(() => file.Finish(CancellationToken.None)).Message, StringComparison.Ordinal);
    }
}
