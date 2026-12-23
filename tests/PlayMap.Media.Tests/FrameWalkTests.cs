using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Nodes;
using PlayMap.Core.Content;
using PlayMap.Core.Mapping;
using PlayMap.Core.Time;
using PlayMap.FrameRead;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Media.Tests;

/// <summary>Recordings of the frame code walked from end to end: a clip with a frame dropped, one sent twice and one torn gives exactly
/// those three through a codec that thins the colour and through one that puts its pictures out of order; stills are timed by their
/// numbers; what cannot be read to its end says so; and the tool's own command lines, their answers and their exit codes.</summary>
public sealed class FrameWalkTests
{
    private const int W = 640;
    private const int H = 360;
    private const int Pictures = 120;

    /// <summary>Two seconds at 60: frame 20 left out, frame 41 sent twice, and frame 60's picture showing 59 down to the middle of the
    /// middle band.</summary>
    private static readonly Lazy<string> Spoiled = new(() =>
    {
        var middle = FrameCode.Layout(W, H).Band(1);
        var cut = (middle.Y + middle.Height / 2) * W;
        var pictures = new List<byte[]>();
        for (var f = 0; f < Pictures; f++)
        {
            var grey = FrameCodeSequence.Picture(W, H, FrameRate.Fps60, f);
            if (f == 60)
                FrameCodeSequence.Picture(W, H, FrameRate.Fps60, 59).AsSpan(0, cut).CopyTo(grey);
            if (f != 20)
                pictures.Add(grey);
            if (f == 41)
                pictures.Add(grey);
        }
        return Folder("spoiled", pictures);
    });

    [Theory]
    [InlineData("h264.mp4", "-c:v libopenh264 -b:v 8M -g 30 -pix_fmt yuv420p")]
    [InlineData("reordered.mp4", "-c:v mpeg4 -q:v 2 -bf 2 -g 25 -pix_fmt yuv420p")]
    [InlineData("deep.mov", "-c:v prores_ks -profile:v 2 -pix_fmt yuv422p10le")]
    [InlineData("full.mov", "-c:v mjpeg -q:v 2 -pix_fmt yuvj420p")]
    public void ASpoiledClipShowsItsThreeFaultsAndEveryPictureIsCounted(string name, string codec)
    {
        var path = Encoded(Spoiled.Value, "spoiled-" + name, codec);
        if (name.StartsWith("reordered", StringComparison.Ordinal))
            Assert.Contains('B', TestMedia.FrameTypes(path));
        using var walk = FrameWalk.Open(path, default);
        var report = FrameCodeReport.Of(new FrameCodeAsk(FrameCodeSource.Capture, FrameRate.Fps60), walk.Codes()).StoppedBy(walk.Stopped);
        ThreeFaults(report);
        Assert.Equal((Pictures, ""), (walk.Count, walk.Stopped));
        Assert.Equal(60, report.FileRate, 1e-6);
        Assert.Null(walk.Next());
    }

    [Fact]
    public void AFolderOfStillsReadsAsTheClipDoes()
    {
        using var walk = FrameWalk.Open(Spoiled.Value, FrameRate.Fps60);
        ThreeFaults(FrameCodeReport.Of(new FrameCodeAsk(FrameCodeSource.Capture, FrameRate.Fps60), walk.Codes()));
    }

    private static void ThreeFaults(FrameCodeReport report)
    {
        Assert.Equal((Pictures, Pictures), (report.Pictures, report.Read));
        var middle = FrameCode.Layout(W, H).Band(1);
        Assert.Collection(report.Events,
            e => Assert.Equal((FrameCodeFinding.Missed, 21, 20, 20, 1), (e.Kind, e.Picture, e.FromFrame, e.ToFrame, e.Count)),
            e => Assert.Equal((FrameCodeFinding.Repeated, 42, 41, 41, 1), (e.Kind, e.Picture, e.FromFrame, e.ToFrame, e.Count)),
            e =>
            {
                Assert.Equal((FrameCodeFinding.Torn, 61, 59, 60), (e.Kind, e.Picture, e.FromFrame, e.ToFrame));
                Assert.InRange(e.FromRow, middle.Y + middle.Height / 2 - 4, middle.Y + middle.Height / 2 + 3);
                Assert.InRange(e.ToRow, e.FromRow, middle.Y + middle.Height / 2 + 4);
            });
        Assert.Equal((0, 0, 0), (report.FileGaps, report.Outputs.Single().NotJudged, report.EventsNotListed));
        Assert.Equal((FrameCodeVerdict.Faults, 2), (report.Verdict, report.ExitCode));
    }

    [Fact]
    public void AStillLeftOutOfTheNumbersIsTheRecordingsGap()
    {
        // 9 before 10: numbers are read as numbers, and 13 and 14 are not there.
        var folder = NewFolder("gap");
        for (var i = 7; i < 30; i++)
            if (i is not (13 or 14))
                Write(folder, $"shot_{i.ToString(CultureInfo.InvariantCulture)}.png", FrameCodeSequence.Picture(W, H, FrameRate.Fps60, i));
        using var walk = FrameWalk.Open(folder, FrameRate.Fps60);
        var pictures = walk.Codes().ToList();
        Assert.Equal(FrameRate.Fps60.TimeOf(8), pictures[6].TimeNs);
        var report = FrameCodeReport.Of(new FrameCodeAsk(FrameCodeSource.Capture, FrameRate.Fps60), pictures);
        Assert.Equal((1, 2), (report.FileGaps, report.FileMissing));
        Assert.Empty(report.Events);
        Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);
    }

    /// <summary>One name out of the count would take the numbers from all the others, and a still that was never saved would then read as a
    /// frame the output never sent.</summary>
    [Theory]
    [InlineData("cover.png", "cover.png has no number at its end")]
    [InlineData("shot_9.png", "shot_9.png and shot_000009.png have one number")]
    [InlineData("take2_000003.png", "take2_000003.png comes after shot_000029.png by its name and not by its number")]
    public void AStillWhoseNameIsNoneOfTheCountIsRefusedByName(string odd, string why)
    {
        var folder = NewFolder("odd" + odd[..5]);
        for (var i = 7; i < 30; i++)
            if (i != 13)
                Write(folder, $"shot_{i.ToString("D6", CultureInfo.InvariantCulture)}.png", FrameCodeSequence.Picture(W, H, FrameRate.Fps60, i));
        Write(folder, odd, FrameCodeSequence.Picture(W, H, FrameRate.Fps60, 9));
        var (exit, answer, said) = Tool("read", "capture", folder, "rate=60");
        Assert.Equal((Program.CannotDo, ""), (exit, answer));
        Assert.Contains(why, said, StringComparison.Ordinal);
    }

    [Fact]
    public void StillsWithoutNumbersAreTakenInTheirOrderAndThatIsSaid()
    {
        var folder = NewFolder("unnumbered");
        for (var i = 0; i < 20; i++)
            Write(folder, $"{(char)('a' + i)}.png", FrameCodeSequence.Picture(W, H, FrameRate.Fps60, i));
        var (exit, answer, said) = Tool("read", "capture", folder, "rate=60");
        Assert.True(exit == 0, answer);
        Assert.Contains("20 stills in the order of their names, which have no numbers: one left out would read as the output's", said, StringComparison.Ordinal);
    }

    [Fact]
    public void APictureNobodyCanOpenEndsTheWalkAndSaysSo()
    {
        var folder = NewFolder("broken");
        for (var i = 0; i < 20; i++)
            Write(folder, FrameCodeSequence.FileName(i), FrameCodeSequence.Picture(W, H, FrameRate.Fps60, i));
        File.WriteAllText(Path.Combine(folder, FrameCodeSequence.FileName(15)), "no picture");
        using var walk = FrameWalk.Open(folder, FrameRate.Fps60);
        var report = FrameCodeReport.Of(new FrameCodeAsk(FrameCodeSource.Capture, FrameRate.Fps60), walk.Codes()).StoppedBy(walk.Stopped);
        Assert.Equal((15, FrameCodeVerdict.CleanInWhatWasRead), (report.Pictures, report.Verdict));
        Assert.Contains(FrameCodeSequence.FileName(15), report.Stopped, StringComparison.Ordinal);
        Assert.Throws<MediaOpenException>(() => FrameWalk.Open(NewFolder("empty"), FrameRate.Fps60));
        Assert.Throws<MediaOpenException>(() => FrameWalk.Open(TestMedia.Clip("tone48.wav"), FrameRate.Fps60));
    }

    [Fact]
    public void AStripThatComesInAtAnotherTiltIsFoundAtTheNextWholeSearch()
    {
        // One strip leans one way throughout; from picture 20 another leans the other way beside it.
        var folder = NewFolder("level");
        for (var i = 0; i < 2 * FrameWalk.Block + 6; i++)
            Write(folder, FrameCodeSequence.FileName(i), FrameCodeSequence.Picture(W, H, FrameRate.Fps60, i));
        var leaning = NewFolder("leaning");
        TestMedia.Run("-framerate", "60", "-i", Path.Combine(folder, "frame_%06d.png"), "-filter_complex",
            "[0]split[a][b];[a]rotate=8*PI/180[l];[b]rotate=-8*PI/180,drawbox=t=fill:color=black:enable='lt(n,20)'[r];[l][r]hstack", "-start_number", "0",
            Path.Combine(leaning, "frame_%06d.png"));
        using var walk = FrameWalk.Open(leaning, FrameRate.Fps60);
        var pictures = walk.Codes().ToList();
        Assert.All(pictures, p => Assert.All(p.Reading.Sightings, s => Assert.Equal((int)Math.Round(p.TimeNs * 60 / 1e9), s.Fields.Frame)));
        Assert.All(pictures, p => Assert.Contains(p.Reading.Sightings, s => s.Right < W));
        Assert.All(pictures.Take(2 * FrameWalk.Block), p => Assert.DoesNotContain(p.Reading.Sightings, s => s.Left > W));
        Assert.All(pictures.Skip(2 * FrameWalk.Block), p => Assert.Contains(p.Reading.Sightings, s => s.Left > W));
    }

    [Fact]
    public void AClipThatCountsMorePicturesThanItGivesIsNotWhole()
    {
        // Cut without being encoded again: the pictures from the key picture to the cut are in the file and are never shown.
        var whole = Encoded(Spoiled.Value, "whole.mp4", "-c:v mpeg4 -q:v 2 -g 60 -pix_fmt yuv420p");
        var cut = Path.Combine(TestMedia.Dir, "cut.mp4");
        TestMedia.Run("-ss", "1.5", "-i", whole, "-c", "copy", cut);
        using var walk = FrameWalk.Open(cut, default);
        var report = FrameCodeReport.Of(new FrameCodeAsk(FrameCodeSource.Capture, FrameRate.Fps60), walk.Codes()).StoppedBy(walk.Stopped);
        Assert.Equal((30, FrameCodeVerdict.CleanInWhatWasRead), (report.Pictures, report.Verdict));
        Assert.Contains("the file counts 60 pictures and gave 30", report.Stopped, StringComparison.Ordinal);
    }

    /// <summary>A clean clip with forty bytes broken, at nineteen places: wherever the decoder notices, that is the file's and never the
    /// output's fault, and nothing is called clean. Bytes that still decode are noticed by nobody.</summary>
    [Theory]
    [InlineData("broken.mp4", "-c:v libopenh264 -b:v 8M -g 30 -pix_fmt yuv420p", 14)]
    [InlineData("broken.ts", "-c:v libopenh264 -b:v 8M -g 30 -pix_fmt yuv420p", 14)]
    [InlineData("broken2.ts", "-c:v mpeg2video -q:v 2 -bf 2 -g 30 -pix_fmt yuv420p", 14)]
    [InlineData("broken.avi", "-c:v mpeg4 -q:v 2 -bf 2 -g 25 -pix_fmt yuv420p", 14)]
    [InlineData("broken.mov", "-c:v prores_ks -profile:v 2 -pix_fmt yuv422p10le", 14)]
    [InlineData("brokenj.mov", "-c:v mjpeg -q:v 2 -pix_fmt yuvj420p", 14)]
    [InlineData("brokenh.mp4", "-c:v libkvazaar -kvazaar-params qp=22 -pix_fmt yuv420p", 5)]
    public void ADamagedFileIsNeverJudgedAsIfTheOutputHadShownIt(string name, string codec, int least)
    {
        var whole = File.ReadAllBytes(Encoded(Clean.Value, name, codec));
        var told = 0;
        for (var at = 1; at < 20; at++)
        {
            var bytes = whole.ToArray();
            for (var i = 0; i < 40; i++)
                bytes[whole.Length * at / 20 + i] = (byte)(i * 73 + 41);
            var path = Path.Combine(TestMedia.Dir, $"{at.ToString(CultureInfo.InvariantCulture)}-{name}");
            File.WriteAllBytes(path, bytes);
            var report = Read(path);
            if (!report.Unread.Any(u => u.Why.StartsWith("the file is damaged here", StringComparison.Ordinal)) && !report.Stopped.StartsWith("the file is damaged", StringComparison.Ordinal))
                continue;
            told++;
            Assert.True(report.Events.IsEmpty, $"{at}: {report.Text()}");
            Assert.True(report.Verdict == FrameCodeVerdict.CleanInWhatWasRead, $"{at}: {report.Text()}");
        }
        Assert.True(told >= least, $"{told} of 19 said the file is damaged");
    }

    /// <summary>Two pictures are shown before the third they are built on, which is decoded first. When that one is broken they are not to
    /// be believed either, though the decoder marks only the third.</summary>
    [Fact]
    public void PicturesShownBeforeTheBrokenOneTheyAreBuiltOnAreNotBelieved()
    {
        var whole = File.ReadAllBytes(Encoded(Clean.Value, "leaning.ts", "-c:v mpeg2video -q:v 2 -bf 2 -g 30 -pix_fmt yuv420p"));
        var third = 0;
        for (var at = 1; at < 20; at++)
        {
            var bytes = whole.ToArray();
            for (var i = 0; i < 40; i++)
                bytes[whole.Length * at / 20 + i] = (byte)(i * 73 + 41);
            var path = Path.Combine(TestMedia.Dir, $"{at.ToString(CultureInfo.InvariantCulture)}-leaning.ts");
            File.WriteAllBytes(path, bytes);
            using var walk = FrameWalk.Open(path, default);
            var damaged = new List<bool>();
            while (walk.Next() is { } picture)
                damaged.Add(picture.Damaged);
            var first = damaged.IndexOf(true);
            Assert.True(first <= 0 || first % 3 != 0, $"{at}: damage begins at picture {first}, which the two before it are built on");
            third += first > 0 && first % 3 == 1 && damaged.Count > first + 2 && damaged[first + 1] && damaged[first + 2] ? 1 : 0;
        }
        Assert.True(third > 5, $"{third}");
    }

    /// <summary>Among threads a decoder can hand a patched picture out before the error is on it, and most runs
    /// then called it torn. That needs a clip no encoder these tests may use makes, so the rule itself is held.</summary>
    [Fact]
    public unsafe void ADecoderThatIsToTellDamageDecodesOnOneThread()
    {
        using var input = MediaInput.Open(Encoded(Clean.Value, "threads.mp4", "-c:v libopenh264 -b:v 8M -g 30 -pix_fmt yuv420p"));
        using var decoder = StreamDecoder.Open(input.Stream(0), new DecoderOptions { AllowHardware = false, TellDamage = true, Threads = 4 });
        Assert.Equal((1, 0), (decoder.Context->thread_count, decoder.Context->active_thread_type));
    }

    [Theory]
    [InlineData("short.mkv", "-c:v libopenh264 -b:v 8M -g 30 -pix_fmt yuv420p", "the file says it lasts 2 s and ended at 1.")]
    [InlineData("shortb.mkv", "-c:v mpeg4 -q:v 2 -bf 2 -g 25 -pix_fmt yuv420p", "the file says it lasts 2 s and ended at 1.")]
    [InlineData("shortb.avi", "-c:v mpeg4 -q:v 2 -bf 2 -g 25 -pix_fmt yuv420p", "the file counts 120 pictures and gave ")]
    public void AFileCutOffIsNotWholeAndItsLastPictureIsNoFault(string name, string codec, string why)
    {
        var path = Encoded(Clean.Value, name, codec);
        Assert.Equal((FrameCodeVerdict.Clean, ""), (Read(path).Verdict, Read(path).Stopped));
        var cut = Path.Combine(TestMedia.Dir, "off-" + name);
        var whole = File.ReadAllBytes(path);
        File.WriteAllBytes(cut, whole[..(whole.Length * 6 / 10)]);
        var report = Read(cut);
        Assert.True(report.Events.IsEmpty, report.Text());
        Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);
        Assert.Contains(why, report.Stopped, StringComparison.Ordinal);
    }

    /// <summary>FFmpeg takes back the length a cut-off file's header states, and a Windows Media file then looks as whole as any.</summary>
    [Fact]
    public void AWindowsMediaFileCutOffIsNotWhole()
    {
        var path = Encoded(Clean.Value, "whole.wmv", "-c:v wmv2 -b:v 8M -g 30 -pix_fmt yuv420p");
        Assert.Equal((FrameCodeVerdict.Clean, ""), (Read(path).Verdict, Read(path).Stopped));
        // Cut between two of its packets, some of which end with a picture's last bytes, so that nothing in it is broken.
        var cut = Path.Combine(TestMedia.Dir, "off.wmv");
        var whole = File.ReadAllBytes(path);
        var packets = whole.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x36, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11]) + 50;
        for (var k = 0; k < 12; k++)
        {
            File.WriteAllBytes(cut, whole[..(packets + ((whole.Length - packets) / 3200 / 2 + k) * 3200)]);
            var report = Read(cut);
            Assert.True(report.Events.IsEmpty, report.Text());
            Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);
            Assert.Contains("the file does not hold the length its header says", report.Stopped, StringComparison.Ordinal);
        }
    }

    /// <summary>Sound beside the picture may end a little before the file's length: the pictures are held to their own.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void ThePicturesLostAtTheEndOfAFileWithSoundAreMissed(int lost)
    {
        var path = Path.Combine(TestMedia.Dir, $"end{lost}.mkv");
        TestMedia.Run("-framerate", "60", "-i", Path.Combine(Clean.Value, "frame_%06d.png"), "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=2",
            "-c:v", "mjpeg", "-q:v", "2", "-pix_fmt", "yuvj420p", "-c:a", "aac", path);
        Assert.Equal((FrameCodeVerdict.Clean, ""), (Read(path).Verdict, Read(path).Stopped));
        // The last pictures are the file's last bytes but for a little sound and the index.
        var bytes = File.ReadAllBytes(path);
        var at = bytes.Length;
        for (var i = 0; i < lost; i++)
            at = bytes.AsSpan(0, at).LastIndexOf((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);
        File.WriteAllBytes(path, bytes[..(at - 16)]);
        var report = Read(path);
        Assert.Equal(Pictures - lost, report.Pictures);
        Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);
        Assert.Contains("its pictures end at 2 s and they ended at 1.9", report.Stopped, StringComparison.Ordinal);
    }

    [Fact]
    public void SoundThatOutlastsThePictureIsNoCut()
    {
        foreach (var name in (string[])["sound.mkv", "sound.mp4"])
        {
            var path = Path.Combine(TestMedia.Dir, name);
            TestMedia.Run("-framerate", "60", "-i", Path.Combine(Clean.Value, "frame_%06d.png"), "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=3",
                "-c:v", "mpeg4", "-q:v", "2", "-pix_fmt", "yuv420p", "-c:a", "aac", path);
            var report = Read(path);
            Assert.True(report.Verdict == FrameCodeVerdict.Clean, report.Text());
        }
    }

    [Fact]
    public void APictureTooLargeIsRefusedBeforeItIsDecoded()
    {
        // 16 000 x 16 000 in 48-bit colour is a gigabyte and a half once decoded, and little in the file.
        const long most = 200L << 20;
        var folder = NewFolder("large");
        TestMedia.Run("-f", "lavfi", "-i", "color=c=black:s=16000x16000", "-frames:v", "1", "-pix_fmt", "gray", Path.Combine(folder, "a_1.png"));
        TestMedia.Run("-f", "lavfi", "-i", "color=c=black:s=16000x16000", "-frames:v", "1", "-pix_fmt", "yuvj420p", "-c:v", "mjpeg", Path.Combine(TestMedia.Dir, "large.mov"));
        var before = Peak();
        using (var walk = FrameWalk.Open(folder, FrameRate.Fps60))
        {
            Assert.Null(walk.Next());
            Assert.Contains("a_1.png gives no size: it is damaged, or too large to read", walk.Stopped, StringComparison.Ordinal);
        }
        var refused = Assert.Throws<MediaOpenException>(() => FrameWalk.Open(Path.Combine(TestMedia.Dir, "large.mov"), default));
        Assert.Contains("large.mov is 16000 x 16000: too large to read", refused.Message, StringComparison.Ordinal);
        Assert.InRange(Peak() - before, 0, most);

        static long Peak()
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            return me.PeakWorkingSet64;
        }
    }

    /// <summary>A container without a header names its streams as they come, and one picture is decoded to find out what they are.</summary>
    [Fact]
    public void APictureTooLargeInAContainerWithoutAHeaderIsRefusedByItsSize()
    {
        var path = Path.Combine(TestMedia.Dir, "large.flv");
        TestMedia.Run("-f", "lavfi", "-i", "color=c=black:s=10000x10000", "-frames:v", "1", "-pix_fmt", "yuv420p", "-c:v", "flv", path);
        var refused = Assert.Throws<MediaOpenException>(() => FrameWalk.Open(path, default));
        Assert.Contains("large.flv is 10000 x 10000: too large to read", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("png")]
    [InlineData("jpg")]
    public void ABrokenStillEndsTheWalkAndIsNotPatched(string kind)
    {
        var folder = NewFolder("brokenstill" + kind);
        TestMedia.Run("-framerate", "60", "-i", Path.Combine(Clean.Value, "frame_%06d.png"), "-frames:v", "10", "-q:v", "2", "-start_number", "0",
            Path.Combine(folder, "frame_%06d." + kind));
        var broken = "frame_000005." + kind;
        var path = Path.Combine(folder, broken);
        var bytes = File.ReadAllBytes(path);
        for (var i = 0; i < 40; i++)
            bytes[bytes.Length / 2 + i] = (byte)(i * 73 + 41);
        File.WriteAllBytes(path, bytes);
        using var walk = FrameWalk.Open(folder, FrameRate.Fps60);
        while (walk.Next() is not null)
        {
            Assert.InRange(walk.Count, 1, 5);
        }
        Assert.Equal(5, walk.Count);
        Assert.Contains(broken, walk.Stopped, StringComparison.Ordinal);
    }

    /// <summary>What a TIFF says beside its picture is no damage: a tag its decoder does not know, and an editor's own.</summary>
    [Fact]
    public void ATiffWithTagsItsDecoderDoesNotKnowIsReadLikeAnyOther()
    {
        var folder = NewFolder("tiff");
        TestMedia.Run("-framerate", "60", "-i", Path.Combine(Clean.Value, "frame_%06d.png"), "-frames:v", "20", "-start_number", "0", Path.Combine(folder, "frame_%06d.tif"));
        Assert.Equal(0, Tool("read", "capture", folder, "rate=60").Exit);
        foreach (var file in Directory.GetFiles(folder))
            File.WriteAllBytes(file, Tagged(File.ReadAllBytes(file)));
        var (exit, answer, _) = Tool("read", "capture", folder, "rate=60");
        Assert.True(exit == 0, answer);
        var clip = Encoded(Clean.Value, "tiff.mov", "-c:v tiff -pix_fmt gray");
        Assert.True(Read(clip).Verdict == FrameCodeVerdict.Clean, Read(clip).Text());

        // Artist (315) and XMP (700) beside what FFmpeg wrote, in a new directory at the end of a little-endian file.
        static byte[] Tagged(byte[] tiff)
        {
            var directory = BinaryPrimitives.ReadInt32LittleEndian(tiff.AsSpan(4));
            var count = BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(directory));
            var entries = Enumerable.Range(0, count).Select(i => tiff[(directory + 2 + 12 * i)..(directory + 14 + 12 * i)])
                .Append([0x3B, 1, 2, 0, 4, 0, 0, 0, (byte)'P', (byte)'a', (byte)'t', 0])
                .Append([0xBC, 2, 1, 0, 4, 0, 0, 0, (byte)'<', (byte)'x', (byte)'/', (byte)'>'])
                .OrderBy(e => BinaryPrimitives.ReadUInt16LittleEndian(e)).ToList();
            var tagged = new List<byte>(tiff);
            if (tagged.Count % 2 == 1)
                tagged.Add(0);
            var at = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(at, tagged.Count);
            at.CopyTo(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(tagged)[4..]);
            tagged.AddRange([(byte)entries.Count, 0, .. entries.SelectMany(e => e), 0, 0, 0, 0]);
            return [.. tagged];
        }
    }

    private static readonly Lazy<string> Clean = new(() =>
        Folder("clean", [.. Enumerable.Range(0, Pictures).Select(f => FrameCodeSequence.Picture(W, H, FrameRate.Fps60, f))]));

    private static FrameCodeReport Read(string path)
    {
        using var walk = FrameWalk.Open(path, default);
        return FrameCodeReport.Of(new FrameCodeAsk(FrameCodeSource.Capture, FrameRate.Fps60), walk.Codes()).StoppedBy(walk.Stopped);
    }

    // ---- the tool's command lines ----------------------------------------------------------------------------

    [Fact]
    public void MakeWritesASequenceAndReadFindsItCleanStraightAndThroughAnEncoder()
    {
        var folder = Path.Combine(TestMedia.Dir, "made");
        var (exit, answer, _) = Tool("make", "640x360", "60000/1001", "90", folder);
        Assert.Equal(0, exit);
        Assert.Contains("90 pictures of 640 x 360 at 59.94 a second", answer, StringComparison.Ordinal);
        Assert.Equal(90, Directory.GetFiles(folder).Length);

        (exit, answer, _) = Tool("read", "capture", folder, "rate=60000/1001", "expect=none:0");
        Assert.Equal(0, exit);
        Assert.Contains("node none output 0: clean\n", answer, StringComparison.Ordinal);
        Assert.EndsWith("\nclean\n", answer, StringComparison.Ordinal);

        var clip = Encoded(folder, "made.mp4", "-c:v mpeg4 -q:v 2 -bf 2 -g 25 -pix_fmt yuv420p", "60000/1001");
        (exit, answer, _) = Tool("read", "capture", clip, "rate=59.94", "--json");
        Assert.Equal(0, exit);
        var json = JsonNode.Parse(answer)!;
        Assert.Equal(("clean", 90, 90), ((string)json["verdict"]!, (int)json["pictures"]!, (int)json["read"]!));

        // An output it was told to look for and that is not there; a folder that holds a sequence already.
        Assert.Equal(3, Tool("read", "capture", folder, "rate=59.94", "expect=c0de:1").Exit);
        (exit, _, var said) = Tool("make", "640x360", "60", "9", folder);
        Assert.Equal(Program.CannotDo, exit);
        Assert.Contains("is not empty", said, StringComparison.Ordinal);
        Assert.Equal(90, Directory.GetFiles(folder).Length);
    }

    [Fact]
    public void ReadExitsTwoOnFaultsAndReadsATurnedPictureWhenTold()
    {
        Assert.Equal(2, Tool("read", "capture", Spoiled.Value, "rate=60").Exit);
        var folder = NewFolder("turned");
        for (var i = 0; i < 12; i++)
        {
            var grey = FrameCodeSequence.Picture(W, H, FrameRate.Fps60, i);
            var turned = new byte[grey.Length];
            for (var y = 0; y < H; y++)
                for (var x = 0; x < W; x++)
                    turned[(W - 1 - x) * H + y] = grey[y * W + x];
            Write(folder, FrameCodeSequence.FileName(i), turned, H, W);
        }
        Assert.Equal(3, Tool("read", "camera", folder, "rate=60", "stills=240").Exit);
        var (exit, answer, _) = Tool("read", "capture", folder, "rate=60", "turn=90");
        Assert.True(exit == 0, answer);

        // A phone held upright films on its side and marks the file: it reads as it is played, unless told otherwise.
        var filmed = Encoded(folder, "filmed.mp4", "-c:v mpeg4 -q:v 2 -pix_fmt yuv420p");
        foreach (var (marked, turn) in new[] { ("270", 90), ("90", 270) })
        {
            var clip = Path.Combine(TestMedia.Dir, $"marked{marked}.mp4");
            TestMedia.Run("-display_rotation", marked, "-i", filmed, "-c", "copy", clip);
            (exit, answer, var said) = Tool("read", "capture", clip, "rate=60");
            Assert.True(exit == 0, answer);
            Assert.Contains($"turned by {turn} as the file is marked", said, StringComparison.Ordinal);
            Assert.Equal(turn == 270, answer.Contains("mirrored or upside down", StringComparison.Ordinal));
            Assert.Equal(3, Tool("read", "capture", clip, "rate=60", "turn=0").Exit);
        }
    }

    [Theory]
    [InlineData("say read or make")]
    [InlineData("'look' is not read or make", "look")]
    [InlineData("say capture or camera", "read")]
    [InlineData("'screen' is not capture or camera", "read", "screen", "a.mp4")]
    [InlineData("say which file or folder", "read", "camera")]
    [InlineData("say the show's frame rate", "read", "camera", "a.mp4")]
    [InlineData("'rate=fast' is not understood", "read", "camera", "a.mp4", "rate=fast")]
    [InlineData("'rate=50' is not understood here, or is said twice", "read", "camera", "a.mp4", "rate=60", "rate=50")]
    [InlineData("'turn=45' is not understood", "read", "camera", "a.mp4", "rate=60", "turn=45")]
    [InlineData("share the tag C0DE", "read", "camera", "a.mp4", "rate=60", "expect=1111c0de:1,2222c0de:1")]
    [InlineData("cannot open", "read", "camera", "no-such-file.mp4", "rate=60")]
    [InlineData("the file or folder has no name", "read", "capture", "", "rate=60")]
    [InlineData("the file or folder has no name", "read", "capture", " ", "rate=60")]
    [InlineData("cannot open", "read", "capture", "no\0such", "rate=60")]
    [InlineData("1/1000000000 is no rate this judges", "read", "capture", "a.mp4", "rate=1/1000000000")]
    [InlineData("1/2 is no rate this judges", "read", "capture", "a.mp4", "rate=60", "refresh=1/2")]
    [InlineData("make takes a size", "make", "640x360")]
    [InlineData("the folder has no name", "make", "640x360", "60", "2", "")]
    [InlineData("is not a size", "make", "640", "60", "10", "unused")]
    [InlineData("too narrow for a frame code", "make", "200x200", "60", "10", "unused")]
    [InlineData("0 frames", "make", "640x360", "60", "0", "unused")]
    public void ACommandLineItCannotDoIsRefusedWithTheReason(string why, params string[] args)
    {
        TestMedia.Ensure();
        var (exit, answer, said) = Tool(args);
        Assert.Equal((Program.CannotDo, ""), (exit, answer));
        Assert.Contains(why, said, StringComparison.Ordinal);
        Assert.False(Directory.Exists("unused"));
    }

    [Fact]
    public void TwoRecordingsAreNeverComparedForTheyShareNoClock()
    {
        var (exit, _, said) = Tool("read", "capture", Spoiled.Value, Spoiled.Value, "rate=60");
        Assert.Equal(Program.CannotDo, exit);
        Assert.Contains("two files share no clock", said, StringComparison.Ordinal);
    }

    private static (int Exit, string Answer, string Said) Tool(params string[] args)
    {
        using var answer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        using var said = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var exit = Program.Run(args, answer, said);
        return (exit, answer.ToString(), said.ToString());
    }

    // ---- making recordings -----------------------------------------------------------------------------------

    private static string NewFolder(string name) => Directory.CreateDirectory(Path.Combine(TestMedia.Dir, "framecode-" + name)).FullName;

    private static string Folder(string name, List<byte[]> pictures)
    {
        var folder = NewFolder(name);
        for (var i = 0; i < pictures.Count; i++)
            Write(folder, FrameCodeSequence.FileName(i), pictures[i]);
        return folder;
    }

    private static void Write(string folder, string name, byte[] grey, int width = W, int height = H) =>
        File.WriteAllBytes(Path.Combine(folder, name), PngWriter.Gray8(grey, width, height));

    private static string Encoded(string folder, string name, string codec, string rate = "60")
    {
        var path = Path.Combine(TestMedia.Dir, name);
        TestMedia.Run(["-framerate", rate, "-i", Path.Combine(folder, "frame_%06d.png"), .. codec.Split(' '), path]);
        return path;
    }
}
