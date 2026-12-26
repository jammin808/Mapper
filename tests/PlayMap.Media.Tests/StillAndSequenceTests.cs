using System.Buffers.Binary;
using System.IO.Compression;
using PlayMap.Core.Mapping;
using PlayMap.Core.Media;
using PlayMap.Core.Time;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Frames;
using PlayMap.Media.Sources;
using PlayMap.Media.Stills;

namespace PlayMap.Media.Tests;

/// <summary>Stills decode once into RGBA (half floats when deep or float) and answer every time; sequences play
/// numbered images at a rate, frame-exact, seekable and looping.</summary>
public sealed class StillAndSequenceTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task APngBecomesOneRgbaFrameWithItsAlpha()
    {
        using var still = new ImageSource(TestMedia.Clip("still.png"));
        Assert.True(await still.Opened, still.Health.Status);
        Assert.True(still.IsReadyAt(0));
        Assert.True(still.IsReadyAt(long.MaxValue / 2));
        using var lease = still.Acquire(123_456_789)!;
        Assert.Equal(PixelLayout.Rgba8, lease.Layout);
        Assert.Equal((64, 48), (lease.Width, lease.Height));
        Assert.True(lease.HasAlpha);
        Assert.Equal(ColorRange.Full, lease.Range);
        Assert.Equal(1, lease.Generation);
        Assert.Equal((51, 102, 153, 255), Pixel(lease, 10, 10));
        Assert.Equal(128, Pixel(lease, 40, 10).A);
        Assert.True(still.Health.Ready);
        Assert.Equal(1, still.Health.FramesDecoded);
        Assert.True(still.Info.HasAlpha);
    }

    [Fact]
    public async Task APngIsOneWhateverItsBytesLookLike()
    {
        // Every row is 188 bytes and holds a transport stream's marks where a packet has them.
        const int w = 187, h = 40;
        TestMedia.Ensure();
        var rows = new byte[h * (w + 1)];
        for (var y = 0; y < h; y++)
            (rows[y * (w + 1) + 1], rows[y * (w + 1) + 4]) = (0x47, 0x10);
        var path = Path.Combine(TestMedia.Dir, "looks-like-ts.png");
        File.WriteAllBytes(path, Png(w, h, rows));

        var grey = StillImageReader.Read(path);
        Assert.Equal((w, h, (byte)0x47, (byte)0), (grey.Width, grey.Height, grey.Gray8[0], grey.Gray8[1]));
        using var still = new ImageSource(path);
        Assert.True(await still.Opened, still.Health.Status);
        using var lease = still.Acquire(0)!;
        Assert.Equal((w, h), (lease.Width, lease.Height));
        Assert.Equal((0x47, 0x47, 0x47, 255), Pixel(lease, 0, 0));
    }

    [Fact]
    public void AnAnimatedPngIsStillReadAsAnAnimation()
    {
        TestMedia.Ensure();
        var path = Path.Combine(TestMedia.Dir, "moving.png");
        TestMedia.Run("-f", "lavfi", "-i", "testsrc=s=64x48:r=10:d=1", "-f", "apng", path);
        using var input = MediaInput.Open(path);
        Assert.Equal("apng", input.ContainerName);
        using var still = MediaInput.Open(TestMedia.Clip("still.png"));
        Assert.Equal("png_pipe", still.ContainerName);
    }

    /// <summary>An 8-bit grey PNG whose rows, each behind its filter byte, lie in the file as they are.</summary>
    private static byte[] Png(int width, int height, byte[] rows)
    {
        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        Chunk("IHDR"u8, header);
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.NoCompression, true))
            z.Write(rows);
        Chunk("IDAT"u8, packed.ToArray());
        Chunk("IEND"u8, []);
        return file.ToArray();

        void Chunk(ReadOnlySpan<byte> type, byte[] data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            file.Write(number);
            file.Write(type);
            file.Write(data);
            BinaryPrimitives.WriteUInt32BigEndian(number, PngWriter.Crc32(PngWriter.Crc32(0xFFFFFFFFu, type), data) ^ 0xFFFFFFFFu);
            file.Write(number);
        }
    }

    [Fact]
    public async Task ASixteenBitPngBecomesHalfFloats()
    {
        using var still = new ImageSource(TestMedia.Clip("still16.png"));
        Assert.True(await still.Opened, still.Health.Status);
        using var lease = still.Acquire(0)!;
        Assert.Equal(PixelLayout.RgbaHalf, lease.Layout);
        var (r, g, b, a) = HalfPixel(lease, 5, 5);
        Assert.Equal(40000 / 65535.0, r, 3);
        Assert.Equal(20000 / 65535.0, g, 3);
        Assert.Equal(1.0, b, 3);
        Assert.Equal(1.0, a, 3);
    }

    [Fact]
    public async Task AnExrKeepsItsFloatValues()
    {
        using var still = new ImageSource(TestMedia.Clip("still.exr"));
        Assert.True(await still.Opened, still.Health.Status);
        using var lease = still.Acquire(0)!;
        Assert.Equal(PixelLayout.RgbaHalf, lease.Layout);
        var (r, g, b, a) = HalfPixel(lease, 63, 47);
        Assert.Equal((2.5, 0.25, 1.0, 1.0), (Math.Round(r, 3), Math.Round(g, 3), Math.Round(b, 3), Math.Round(a, 3)));
        Assert.Equal(TransferFunction.Linear, lease.Transfer);
    }

    [Fact]
    public async Task AJpegBecomesRgbaOnce()
    {
        using var still = new ImageSource(TestMedia.Clip("still.jpg"));
        Assert.True(await still.Opened, still.Health.Status);
        using var lease = still.Acquire(0)!;
        Assert.Equal(PixelLayout.Rgba8, lease.Layout);
        Assert.False(lease.HasAlpha);
        Assert.InRange(Pixel(lease, 32, 24).R, 120, 136);
    }

    [Fact]
    public async Task AMissingStillSaysWhy()
    {
        using var still = new ImageSource(Path.Combine(TestMedia.Dir, "nope.png"));
        Assert.False(await still.Opened);
        Assert.Contains("cannot open", still.Health.Status, StringComparison.Ordinal);
        Assert.Null(still.Acquire(0));
    }

    [Fact]
    public async Task ASequencePlaysFrameExactFromAFolderOrAPattern()
    {
        var folder = TestMedia.Clip("seq");
        foreach (var location in new[] { folder, Path.Combine(folder, "frame_%04d.png") })
        {
            using var seq = new ImageSequenceSource(location, FrameRate.Fps25);
            Assert.True(await seq.Opened, seq.Health.Status);
            Assert.Equal(12, seq.FrameCount);
            Assert.Equal(480_000_000, seq.Info.DurationNs);
            foreach (var n in new long[] { 0, 1, 2, 7, 11, 3, 0, 9 })
            {
                var t = FrameRate.Fps25.TimeOf(n) + 1;
                seq.Prepare(t, false, 1);
                Assert.True(seq.WaitUntilReady(t, Wait), $"frame {n} of {location}: {seq.Health}");
                using var lease = seq.Acquire(t)!;
                Assert.Equal(PixelLayout.Rgba8, lease.Layout);
                Assert.Equal(n, TestMedia.ReadIndex(lease));
            }
            Assert.True(seq.Health.Ready);
        }
    }

    /// <summary>A disk lists a folder in an order of its own: two machines with one folder must still play, hash and probe one sequence.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("shot_%d.png")]
    public void FramesWithOneNumberAreInTheirNamesOrderWhateverTheDisks(string pattern)
    {
        // More than the 16 a sort leaves in the order it was given: a disk that lists by name would hide the fault from fewer.
        string[] names = [.. Enumerable.Range(0, 20).Select(zeros => $"shot_{new string('0', 19 - zeros)}7.png"), "shot_8.png"];
        foreach (var backwards in new[] { false, true })
        {
            TestMedia.Ensure();
            var folder = Path.Combine(TestMedia.Dir, $"ties{pattern.Length}{backwards}");
            Directory.CreateDirectory(folder);
            foreach (var name in backwards ? names.Reverse() : names)
                File.WriteAllBytes(Path.Combine(folder, name), []);
            Assert.Equal(names, ImageSequence.Resolve(pattern.Length > 0 ? Path.Combine(folder, pattern) : folder).Select(f => Path.GetFileName(f)));
        }
    }

    /// <summary>What plays, what is hashed and what an import judges are one list: where the reading takes a folder for one sequence, its
    /// pictures are the ones the player opens, in the same order.</summary>
    [Fact]
    public void TheReadingOfAFolderGivesThePicturesThatPlay()
    {
        TestMedia.Ensure();
        string[][] folders =
        [
            ["shot_00012_1920x1080.png", "shot_00002_1920x1080.png", "._shot_00012_1920x1080.png", "shot_00007_1920x1080.png"],
            ["f9.png", "f10.png", "f8.png", ".f1.png", "notes.txt"],
            ["title_0001_v2.png", "title_0002_v2.png"],
        ];
        for (var i = 0; i < folders.Length; i++)
        {
            var folder = Path.Combine(TestMedia.Dir, $"read{i}");
            Directory.CreateDirectory(folder);
            foreach (var name in folders[i])
                File.WriteAllBytes(Path.Combine(folder, name), []);
            var read = ImageSequence.Read(folder);
            Assert.False(read.Refused, read.Problem);
            Assert.Equal(read.Frames.ToArray(), ImageSequence.Resolve(folder).Select(f => Path.GetFileName(f)));
            Assert.DoesNotContain(read.Frames, f => f.StartsWith('.'));
            var pattern = Path.Combine(folder, i switch { 0 => "shot_%05d_1920x1080.png", 1 => "f#.png", _ => "title_%04d_v2.png" });
            Assert.True(ImageSequence.IsSequenceLocation(pattern));
            Assert.Equal(read.Frames.ToArray(), ImageSequence.Read(pattern).Frames.ToArray());
            Assert.Equal(read.Frames.ToArray(), ImageSequence.Resolve(pattern).Select(f => Path.GetFileName(f)));
        }
    }

    [Fact]
    public void AFileOfExactlyThatNameIsThatFileAndAPatternIsAnImages()
    {
        TestMedia.Ensure();
        var folder = Path.Combine(TestMedia.Dir, "exact");
        Directory.CreateDirectory(folder);
        string At(string name) => Path.Combine(folder, name);
        foreach (var name in new[] { "VT #2.mov", "still #1.png", "s_1.png" })
            File.WriteAllBytes(At(name), []);
        Assert.False(ImageSequence.IsSequenceLocation(At("VT #2.mov")));
        Assert.False(ImageSequence.IsSequenceLocation(At("still #1.png")));
        Assert.False(ImageSequence.IsSequenceLocation(At("VT #3.mov")));
        Assert.False(ImageSequence.IsSequenceLocation(At("s_1.png")));
        Assert.True(ImageSequence.IsSequenceLocation(At("s_%05d.png")));
        Assert.True(ImageSequence.IsSequenceLocation(folder));
    }

    [Fact]
    public void AFolderOfNothingToPlaySaysWhatToTakeInstead()
    {
        TestMedia.Ensure();
        var set = Path.Combine(TestMedia.Dir, "Titles");
        Directory.CreateDirectory(Path.Combine(set, "p0002", "1280x720"));
        Directory.CreateDirectory(Path.Combine(set, "p0001", "1920x1080"));
        File.WriteAllText(Path.Combine(set, "people.csv"), "");
        Assert.Equal("no pictures here — this is a Patterns set: import p0001/1920x1080", ImageSequence.Read(set).Problem);
        Assert.Equal("no pictures here — this is a Patterns set: import 1280x720", ImageSequence.Read(Path.Combine(set, "p0002")).Problem);
        Assert.Equal("no pictures in 1280x720", ImageSequence.Read(Path.Combine(set, "p0002", "1280x720")).Problem);
        Assert.Equal("no pictures match s_%05d.png", ImageSequence.Read(Path.Combine(set, "s_%05d.png")).Problem);
        // A person's folder has the name the set's list gives it: where the list stands, whatever the name.
        Directory.CreateDirectory(Path.Combine(set, "id-1042", "1920x1080"));
        Assert.Equal("no pictures in id-1042", ImageSequence.Read(Path.Combine(set, "id-1042")).Problem);
        var sheet = Path.Combine(TestMedia.Dir, "Sheet");
        Directory.CreateDirectory(Path.Combine(sheet, "id-1042", "1920x1080"));
        Assert.Equal("no pictures in Sheet", ImageSequence.Read(sheet).Problem);
        File.WriteAllText(Path.Combine(sheet, "patterns-export.json"), "{}");
        Assert.Equal("no pictures here — this is a Patterns set: import id-1042/1920x1080", ImageSequence.Read(sheet).Problem);
        Assert.Equal("no pictures here — this is a Patterns set: import 1920x1080", ImageSequence.Read(Path.Combine(sheet, "id-1042")).Problem);
        Assert.StartsWith("no folder ", ImageSequence.Read(Path.Combine(set, "gone")).Problem, StringComparison.Ordinal);
        Assert.StartsWith("no folder ", ImageSequence.Read(Path.Combine(set, "gone", "s_%d.png")).Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a_01b.png", "a_1b.png")]
    [InlineData("a_1.png", "a_01_2.png")]
    [InlineData("a_01_1.png", "a_1_2.png")]
    [InlineData("a_1_1.png", "a_01_2.png")]
    [InlineData("shot_9.png", "shot_00010.png")]
    public void OnlyANameAndItselfAreEqualInTheSequencesOrder(string first, string second)
    {
        var order = ImageSequence.NaturalComparer.Instance;
        Assert.True(order.Compare(first, second) < 0);
        Assert.True(order.Compare(second, first) > 0);
        Assert.Equal(0, order.Compare(first, string.Concat(first)));
    }

    [Fact]
    public async Task ASequenceAtAnotherRateKeepsItsFramesOnThatGrid()
    {
        using var seq = new ImageSequenceSource(TestMedia.Clip("seq"), FrameRate.Fps2997);
        Assert.True(await seq.Opened);
        for (var n = 0L; n < 12; n++)
        {
            var t = FrameRate.Fps2997.TimeOf(n);
            seq.Prepare(t, true, 1);
            Assert.True(seq.WaitUntilReady(t, Wait));
            using var lease = seq.Acquire(t)!;
            Assert.Equal(n, TestMedia.ReadIndex(lease));
            Assert.Equal(t, lease.PtsNs);
        }
    }

    /// <summary>A jump forward skips the pictures before the play head. A step back into them is not ready with the picture before the
    /// skipped ones: it is ready once its own picture is decoded.</summary>
    [Fact]
    public async Task AStepBackIntoASkippedStretchWaitsForItsOwnPicture()
    {
        var rate = FrameRate.Fps25;
        using var seq = new ImageSequenceSource(TestMedia.Clip("seq"), rate,
            new ImageSequenceOptions { Queue = QueueSettings.Default with { LookaheadNs = rate.FrameDurationNs } });
        Assert.True(await seq.Opened);
        int At(long frame)
        {
            var t = rate.TimeOf(frame);
            seq.Prepare(t, false, 1);
            Assert.True(seq.WaitUntilReady(t, Wait), $"frame {frame} never came: {seq.Health.Status}");
            using var lease = seq.Acquire(t);
            Assert.NotNull(lease);
            return TestMedia.ReadIndex(lease);
        }
        Assert.Equal([0, 1, 11, 5, 11, 6], new long[] { 0, 1, 11, 5, 11, 6 }.Select(At));
    }

    /// <summary>A jump onto a picture that cannot be read shows the nearest one before it that can, as playing up to it does, and the picture
    /// is told by its name once however often it is asked for.</summary>
    [Fact]
    public async Task AJumpOntoAnUnreadablePictureShowsTheOneBeforeIt()
    {
        var rate = FrameRate.Fps25;
        var folder = Directory.CreateTempSubdirectory("playmap-unread-");
        try
        {
            foreach (var file in Directory.GetFiles(TestMedia.Clip("seq")))
                File.Copy(file, Path.Combine(folder.FullName, Path.GetFileName(file)));
            var broken = Directory.GetFiles(folder.FullName).Order(StringComparer.Ordinal).ElementAt(8);
            await File.WriteAllTextAsync(broken, "not a picture");
            var told = new System.Collections.Concurrent.ConcurrentQueue<(string, bool)>();
            using var seq = new ImageSequenceSource(folder.FullName, rate, new ImageSequenceOptions { Unread = (name, plays) => told.Enqueue((name, plays)) });
            Assert.True(await seq.Opened);
            foreach (var (frame, shown) in new[] { (8L, 7), (0L, 0), (8L, 7), (9L, 9) })
            {
                var t = rate.TimeOf(frame);
                seq.Prepare(t, false, 1);
                Assert.True(seq.WaitUntilReady(t, Wait), $"frame {frame} never came: {seq.Health.Status}");
                using var lease = seq.Acquire(t);
                Assert.NotNull(lease);
                Assert.Equal((frame, shown), (frame, TestMedia.ReadIndex(lease)));
            }
            Assert.Equal([(Path.GetFileName(broken), true)], told);
            Assert.DoesNotContain(folder.FullName, seq.Health.Status, StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>Where none of the pictures before the one asked for can stand in its place (a loop's first; ten in a row that went), the next
    /// one that can does, and a play head that stands there asks the drive for nothing more.</summary>
    [Theory]
    [InlineData(4, 5, 4, true, 5)]
    [InlineData(1, 11, 10, false, 11)]
    public async Task WithNothingBeforeItToHoldTheNextPictureStandsInAnUnreadableOnesPlace(int firstBroken, int endBroken, int asked, bool loop, int shown)
    {
        var rate = FrameRate.Fps25;
        var folder = WithUnreadable(firstBroken, endBroken);
        try
        {
            var options = new ImageSequenceOptions { Loop = loop, InNs = loop ? rate.TimeOf(4) : 0, OutNs = loop ? rate.TimeOf(10) : 0 };
            using var seq = new ImageSequenceSource(folder.FullName, rate, options);
            Assert.True(await seq.Opened);
            var t = rate.TimeOf(asked);
            seq.Prepare(t, false, 1);
            Assert.True(seq.WaitUntilReady(t, Wait), $"frame {asked} never came: {seq.Health.Status}");
            long tried = -1;
            Assert.True(await SettledAsync());
            for (var i = 0; i < 20; i++)
            {
                seq.Prepare(t, false, 1);
                Assert.True(seq.IsReadyAt(t));
                using var lease = seq.Acquire(t);
                Assert.NotNull(lease);
                Assert.Equal(shown, TestMedia.ReadIndex(lease));
                await Task.Delay(5);
            }
            Assert.Equal(tried, seq.Health.FramesDropped);
            var next = rate.TimeOf(shown);
            seq.Prepare(next, false, 1);
            Assert.True(seq.WaitUntilReady(next, Wait));
            using var after = seq.Acquire(next);
            Assert.Equal(shown, TestMedia.ReadIndex(after!));

            // Until the queue is as full as it gets, a picture ahead may still be tried.
            async Task<bool> SettledAsync()
            {
                for (var same = 0; same < 10; await Task.Delay(20))
                {
                    var now = seq.Health.FramesDropped + seq.Health.FramesDecoded;
                    same = now == tried ? same + 1 : 0;
                    tried = now;
                }
                tried = seq.Health.FramesDropped;
                return true;
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>A loop whose pictures all went is tried once a second at most, not as fast as the drive says no.</summary>
    [Fact]
    public async Task ALoopWithNothingToReadRests()
    {
        var rate = FrameRate.Fps25;
        var folder = WithUnreadable(4, 8);
        try
        {
            using var seq = new ImageSequenceSource(folder.FullName, rate, new ImageSequenceOptions { Loop = true, InNs = rate.TimeOf(4), OutNs = rate.TimeOf(8) });
            Assert.True(await seq.Opened);
            var t = rate.TimeOf(4);
            for (var i = 0; i < 50; i++)
            {
                seq.Prepare(t, false, 1);
                using var lease = seq.Acquire(t);
                Assert.Null(lease);
                await Task.Delay(10);
            }
            Assert.InRange(seq.Health.FramesDropped, 1, 100);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>The numbered pictures, some of them no pictures.</summary>
    private static DirectoryInfo WithUnreadable(int first, int end)
    {
        var folder = Directory.CreateTempSubdirectory("playmap-unread-");
        var files = Directory.GetFiles(TestMedia.Clip("seq")).Order(StringComparer.Ordinal).ToArray();
        for (var i = 0; i < files.Length; i++)
        {
            var copy = Path.Combine(folder.FullName, Path.GetFileName(files[i]));
            if (i >= first && i < end)
                File.WriteAllText(copy, "not a picture");
            else
                File.Copy(files[i], copy);
        }
        return folder;
    }

    [Fact]
    public async Task ALoopingSequenceContinuesItsTimesAcrossTheLoopPoint()
    {
        var rate = FrameRate.Fps25;
        using var seq = new ImageSequenceSource(TestMedia.Clip("seq"), rate, new ImageSequenceOptions { Loop = true });
        Assert.True(await seq.Opened);
        var len = rate.TimeOf(12);
        long last = -1;
        for (var step = 0; step < 40; step++)
        {
            var continuous = rate.TimeOf(step) + 5;
            var wrapped = continuous % len;
            seq.Prepare(wrapped, true, 1);
            Assert.True(seq.WaitUntilReady(wrapped, Wait));
            using var lease = seq.Acquire(wrapped)!;
            Assert.Equal(step % 12, TestMedia.ReadIndex(lease));
            Assert.Equal(rate.TimeOf(step), lease.PtsNs);
            Assert.True(lease.PtsNs > last);
            last = lease.PtsNs;
        }
    }

    private static unsafe (int R, int G, int B, int A) Pixel(VideoFrameLease lease, int x, int y)
    {
        var p = (byte*)lease.Planes[0].Data + (nint)y * lease.Planes[0].Stride + x * 4;
        return (p[0], p[1], p[2], p[3]);
    }

    private static unsafe (double R, double G, double B, double A) HalfPixel(VideoFrameLease lease, int x, int y)
    {
        var p = (Half*)((byte*)lease.Planes[0].Data + (nint)y * lease.Planes[0].Stride) + x * 4;
        return ((double)p[0], (double)p[1], (double)p[2], (double)p[3]);
    }
}

/// <summary>A still beside a solve: the test holds every compute thread, so it runs alone, after the parallel tests.</summary>
[Collection(ComputeHoldCollection.Name)]
public sealed class StillBesideComputeTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>The air waits for a still's first picture, so its decode is not queued behind CPU jobs: with every compute thread held
    /// by a job as long as a solve (here, until this test lets them go), a job queued on the compute threads waits for them all, and a
    /// still opens all the same — its decode runs on the pool. The decode's time is recorded beside the measurement.</summary>
    [Fact]
    public async Task AStillOpensWhileEveryComputeThreadIsHeldByASolve()
    {
        using var held = new ManualResetEventSlim(false);
        var holding = Enumerable.Range(0, Core.Threading.Compute.Threads).Select(_ => Core.Threading.Compute.RunAsync(() => held.Wait())).ToList();
        try
        {
            var queued = Core.Threading.Compute.RunAsync(() => 1);
            var started = System.Diagnostics.Stopwatch.StartNew();
            using var still = new ImageSource(TestMedia.Clip("still.png"));
            Assert.True(await still.Opened.WaitAsync(TimeSpan.FromMinutes(1)), still.Health.Status);
            output.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"a still opened in {started.Elapsed.TotalMilliseconds:0.0} ms (its decode {still.Health.DecodeMsP95:0.000} ms) beside {Core.Threading.Compute.Threads} held compute threads"));
            Assert.False(queued.IsCompleted, "a job queued on the held compute threads ran");
        }
        finally
        {
            held.Set();
            await Task.WhenAll(holding);
        }
    }
}

/// <summary>Tests that hold the compute threads run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ComputeHoldCollection
{
    public const string Name = "Compute threads held";
}
