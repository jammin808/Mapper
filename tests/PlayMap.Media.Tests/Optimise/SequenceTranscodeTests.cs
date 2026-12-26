using FFmpeg.AutoGen;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Hap;
using PlayMap.Media.Optimise;
using PlayMap.Media.Sources;
using PlayMap.Media.Tests.Hap;
using PlayMap.Tests;

namespace PlayMap.Media.Tests.Optimise;

/// <summary>An image sequence made into a HAP .mov: its pictures at their exact times, nothing stretched, patched or left out, the colour
/// under clear texels filled where alpha is kept, and refused by a picture's name whenever the file would not be the pictures the project
/// names. The encoder is a small one of the tests' own (<see cref="PlainHap"/>).</summary>
public sealed class SequenceTranscodeTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private readonly Pictures _pictures = new();

    public void Dispose() => _pictures.Dispose();

    private static HapTranscodeResult Run(SequenceTranscodeRequest ask, Action<int>? after = null, List<byte[]>? encoded = null, CancellationToken ct = default)
    {
        using var plain = new PlainHap(ask.Codec);
        var n = 0;
        return SequenceTranscode.Run(ask, (ReadOnlySpan<byte> rgba, int w, int h, ref byte[] packet) =>
        {
            encoded?.Add(rgba.ToArray());
            return plain.Encode(rgba, w, h, ref packet);
        }, null, _ => after?.Invoke(n++), ct);
    }

    private static string Refused(SequenceTranscodeRequest ask, Action<int>? after = null) => Assert.Throws<InvalidDataException>(() => Run(ask, after)).Message;

    /// <summary>A picture that carries its number where <see cref="TestMedia.ReadIndex"/> and <see cref="HapClips.ReadIndex"/> read it.</summary>
    private static byte[] Numbered(int index)
    {
        const int w = 160, h = 44;
        var rgb = new byte[w * h * 3];
        for (var i = 0; i < w * h; i++)
            rgb.AsSpan(i * 3, 3).Fill((byte)((index >> i % w / 20 & 1) != 0 ? 235 : 16));
        return Pictures.Png(w, h, 3, rgb);
    }

    public static TheoryData<int, int, int> Rates()
    {
        var rows = new TheoryData<int, int, int>();
        foreach (var (over, under) in new[] { (24000, 1001), (25, 1), (30000, 1001), (50, 1), (60000, 1001), (60, 1) })
        {
            rows.Add(over, under, 1);
            rows.Add(over, under, 121);
        }
        return rows;
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public async Task TheVersionShowsTheSequencesPictureAtEveryInstant(int over, int under, int count)
    {
        var rate = new FrameRate(over, under);
        var ask = await _pictures.Ask(_pictures.Folder(count, Numbered), HapCodec.Hap, rate);
        var made = Run(ask);
        Assert.Equal((count, count, 160, 44, "no audio", ""), ((int)made.Frames, (int)made.Parsed, made.Width, made.Height, made.Audio, made.Note));

        var probe = await MediaProbe.ProbeAsync(ask.Output);
        Assert.Equal($"{over}/{under}", probe.Info.FrameRate);
        Assert.InRange(rate.TimeOf(count) - probe.Info.DurationNs, 0, 1);

        using var pictures = new ImageSequenceSource(ask.Source, rate);
        using var version = new HapVideoSource(ask.Output);
        Assert.True(await pictures.Opened, pictures.Health.Status);
        Assert.True(await version.Opened, version.Health.Status);
        for (var i = 0; i < count; i++)
        {
            foreach (var t in new[] { rate.TimeOf(i), rate.TimeOf(i + 1) - 1 })
            {
                pictures.Prepare(t, true, 1);
                version.Prepare(t, true, 1);
                Assert.True(pictures.WaitUntilReady(t, Wait), pictures.Health.Status);
                Assert.True(version.WaitUntilReady(t, Wait), version.Health.Status);
                using var from = pictures.Acquire(t)!;
                using var to = version.Acquire(t)!;
                Assert.Equal((i, i, 0L), (TestMedia.ReadIndex(from), HapClips.ReadIndex(to), to.PtsNs - from.PtsNs));
            }
        }
    }

    [Theory]
    [InlineData(HapCodec.HapQAlpha)]
    [InlineData(HapCodec.HapAlpha)]
    public async Task ATitleKeepsItsAlphaAndIsComparedWithItsEdgeFilled(HapCodec codec)
    {
        const int w = 96, h = 64;
        var titles = Enumerable.Range(0, 7).Select(i => Pictures.Title(w, h, i)).ToList();
        var encoded = new List<byte[]>();
        var made = Run(await _pictures.Ask(_pictures.Folder(7, i => Pictures.Png(w, h, 4, titles[i])), codec), encoded: encoded);
        Assert.Equal(7, encoded.Count);
        for (var i = 0; i < 7; i++)
        {
            for (var p = 0; p < w * h; p++)
            {
                Assert.Equal(titles[i][p * 4 + 3], encoded[i][p * 4 + 3]);
                if (titles[i][p * 4 + 3] > 0)
                    Assert.Equal(titles[i].AsSpan(p * 4, 3).ToArray(), encoded[i].AsSpan(p * 4, 3).ToArray());
            }
            new AlphaEdge().Fill(titles[i], w, h);
            Assert.Equal(titles[i], encoded[i]);
        }
        // The filled title is one colour to the edge's far side, which an encoder of one colour a block keeps; the picture on the disk is not.
        Assert.Equal(3, made.Quality.Sampled);
        Assert.InRange(made.Quality.PsnrMin, 30, 99);
    }

    [Theory]
    [InlineData(HapCodec.HapQAlpha)]
    [InlineData(HapCodec.HapAlpha)]
    public async Task AlphaThatComesLateIsKept(HapCodec codec)
    {
        const int w = 64, h = 48;
        var opaque = Pictures.Title(w, h, 0);
        for (var i = 3; i < opaque.Length; i += 4)
            opaque[i] = 255;
        var ask = await _pictures.Ask(_pictures.Folder(6, i => i < 4 ? Pictures.Png(w, h, 3, Without(opaque)) : Pictures.Png(w, h, 4, Pictures.Title(w, h, i))), codec);
        Run(ask);
        using var version = new HapVideoSource(ask.Output);
        Assert.True(await version.Opened, version.Health.Status);
        Assert.True(version.Info.HasAlpha);
        foreach (var i in new[] { 0, 3, 4, 5 })
        {
            var t = ask.Rate.TimeOf(i);
            version.Prepare(t, false, 1);
            Assert.True(version.WaitUntilReady(t, Wait), version.Health.Status);
            using var lease = version.Acquire(t)!;
            // The corner's block: its alpha's two ends are both the picture's one alpha there.
            var alpha = HapClips.PlaneBytes(lease, codec == HapCodec.HapQAlpha ? 1 : 0);
            Assert.Equal(i < 4 ? (255, 255) : (0, 0), (alpha[0], alpha[1]));
        }

        static byte[] Without(byte[] rgba) => [.. rgba.Where((_, i) => i % 4 != 3)];
    }

    [Theory]
    [InlineData(HapCodec.HapQ)]
    [InlineData(HapCodec.Hap)]
    public async Task ACodecWithoutAlphaTakesNoPictureThatHasSome(HapCodec codec)
    {
        const int w = 64, h = 48;
        var opaque = new byte[w * h * 4];
        Array.Fill(opaque, (byte)255);
        var one = opaque.ToArray();
        one[^1] = 254;
        // Opaque pictures in a format with alpha are opaque pictures.
        Assert.Equal(14, Run(await _pictures.Ask(_pictures.Folder(14, _ => Pictures.Png(w, h, 4, opaque)), codec)).Frames);
        var ask = await _pictures.Ask(_pictures.Folder(14, i => Pictures.Png(w, h, 4, i == 12 ? one : opaque)), codec);
        Assert.Equal("titles_00012.png is not opaque — optimise it TO hap-q-alpha", Refused(ask));
    }

    [Fact]
    public async Task APictureOfAnotherSizeIsRefusedByItsNameAndBothSizes()
    {
        var ask = await _pictures.Ask(_pictures.Folder(5, i => Pictures.Png(i == 3 ? 48 : 64, i == 3 ? 32 : 48, 4, new byte[64 * 48 * 4])), HapCodec.HapQAlpha);
        Assert.Equal("titles_00003.png is 48×32 and titles_00000.png is 64×48: a version is of pictures of one size", Refused(ask));
    }

    [Fact]
    public async Task AnotherDepthOrLayoutIsConvertedAndSixteenBitsAreSaid()
    {
        const int w = 64, h = 48;
        var encoded = new List<byte[]>();
        byte[] Flat(int i) => i switch
        {
            0 => Pictures.Png(w, h, 4, Repeat([90, 120, 150, 255])),
            1 => Pictures.Png(w, h, 3, Repeat([90, 120, 150])),
            2 => Pictures.Png(w, h, 1, Repeat([77])),
            3 => Pictures.Png(w, h, 3, Repeat([90, 90, 120, 120, 150, 150]), 16),
            _ => Pictures.Png(w, h, 4, Repeat([90, 90, 120, 120, 150, 150, 255, 255]), 16),
        };
        var ask = await _pictures.Ask(_pictures.Folder(5, Flat), HapCodec.HapQAlpha);
        Assert.Equal("16-bit pictures, 8-bit version", Run(ask, encoded: encoded).Note);
        for (var i = 0; i < 5; i++)
        {
            // Eight bits pass as they are; sixteen come to the nearest level or the one beside it.
            var (texel, off) = (i == 2 ? [77, 77, 77, 255] : new byte[] { 90, 120, 150, 255 }, 0);
            for (var b = 0; b < encoded[i].Length; b++)
                off = Math.Max(off, Math.Abs(encoded[i][b] - texel[b % 4]));
            Assert.True(off <= (i < 3 ? 0 : 1), $"picture {i} is {off} levels off");
        }
        Assert.Equal("", Run(await _pictures.Ask(_pictures.Folder(3, Flat), HapCodec.HapQAlpha)).Note);

        static byte[] Repeat(byte[] texel) => [.. Enumerable.Range(0, w * h).SelectMany(_ => texel)];
    }

    [Fact]
    public async Task ItIsJudgedByPicturesWithSomethingDrawn()
    {
        const int w = 64, h = 48;
        // Hard for the encoder where anything is drawn, so an empty picture among those compared would lift the mean.
        byte[] Shot(int i)
        {
            var rgba = Pictures.Title(w, h, i);
            for (var p = 0; p < w * h; p++)
                rgba.AsSpan(p * 4, 3).Fill((byte)(p % 3 * 100));
            return rgba;
        }
        var ask = await _pictures.Ask(_pictures.Folder(12, i => Pictures.Png(w, h, 4, i is > 1 and < 9 ? Shot(i) : new byte[w * h * 4])), HapCodec.HapQAlpha);
        var made = Run(ask);
        Assert.Equal(3, made.Quality.Sampled);
        Assert.InRange(made.Quality.PsnrAvg, 5, 40);
        Assert.Contains(made.Quality.WorstAtMs, new long[] { 40, 120, 160 });

        // Nothing drawn anywhere: the first picture is the one compared.
        var empty = Run(await _pictures.Ask(_pictures.Folder(5, _ => Pictures.Png(w, h, 4, new byte[w * h * 4])), HapCodec.HapQAlpha));
        Assert.Equal((5L, 1, 0L), (empty.Frames, empty.Quality.Sampled, empty.Quality.WorstAtMs));
    }

    [Theory]
    [InlineData("cut", "png")]
    [InlineData("damaged", "png")]
    [InlineData("empty", "png")]
    [InlineData("cut", "jpg")]
    [InlineData("cut", "tif")]
    [InlineData("cut", "webp")]
    [InlineData("cut", "jp2")]
    [InlineData("cut", "bmp")]
    [InlineData("cut", "dpx")]
    [InlineData("cut", "tga")]
    public async Task ACutOrDamagedPictureIsRefusedByItsName(string how, string ending)
    {
        var good = ending == "png" ? Pictures.Png(64, 48, 4, Pictures.Title(64, 48, 0)) : Made(ending, 64, 48);
        var bad = how switch { "cut" => good[..(good.Length * 2 / 3)], "empty" => [], _ => good.ToArray() };
        if (how == "damaged")
            bad[good.Length / 2] ^= 0x55;
        var folder = _pictures.Folder(6, i => i == 4 ? bad : good, ending);
        var why = Refused(await _pictures.Ask(folder, HapCodec.HapQAlpha));
        Assert.Contains($"titles_00004.{ending}", why, StringComparison.Ordinal);
        Assert.DoesNotContain("import the folder again", why, StringComparison.Ordinal);
        Assert.DoesNotContain(folder, why, StringComparison.Ordinal);
    }

    /// <summary>What is said of a sequence reaches STATE and the journal: a picture is named there, and never the folder it is in.</summary>
    [Fact]
    public async Task APictureThatDoesNotOpenIsNamedWithoutItsFolder()
    {
        const string words = "titles_00000.png: Invalid data found when processing input";
        var folder = _pictures.Folder(3, i => i == 0 ? [] : Pictures.Png(64, 48, 4, Pictures.Title(64, 48, i)));
        Assert.EndsWith(words, Refused(await _pictures.Ask(folder, HapCodec.HapQAlpha)), StringComparison.Ordinal);
        Assert.Equal("cannot open " + words, SequenceTranscode.FirstRefused(folder));
        Assert.Equal("cannot open " + words, Assert.Throws<MediaOpenException>(() => OptimiseProbe.Read(folder, Item(folder))).Message);
        Directory.Delete(folder, true);
        Assert.Equal("no folder " + Path.GetFileName(folder), SequenceTranscode.Unlike(folder, 3, 0));
        Assert.Equal("no folder " + Path.GetFileName(folder), SequenceTranscode.Unlike(Path.Combine(folder, "titles_%05d.png"), 3, 0));
    }

    /// <summary>EXR says that it is linear light and Radiance does not: both go on above white, which eight bits would cut off.</summary>
    [Theory]
    [InlineData("exr", "gbrpf32le", "linear")]
    [InlineData("hdr", "gbrpf32le", "linear")]
    [InlineData("png", "gbrpf32le", "sdr")]
    public async Task FloatingPointPicturesAreLinearLight(string ending, string format, string transfer)
    {
        var path = Path.Combine(_pictures.Root, "one." + ending);
        TestMedia.Run("-f", "lavfi", "-i", $"color=s=64x48:d=1,format={format},geq=r='4':g='0.25':b='1'", "-frames:v", "1", path);
        var folder = _pictures.Folder(2, _ => File.ReadAllBytes(path), ending);
        var probe = OptimiseProbe.Read(folder, Item(folder) with { Info = (await MediaProbe.ProbeAsync(folder)).Info });
        Assert.Equal((transfer, transfer == "linear"), (probe.Transfer, probe.Hdr));
    }

    private static MediaItem Item(string folder) => new("m", "Titles", MediaKind.ImageSequence, folder, "", 0, MediaInfo.Unknown, []);

    [Fact]
    public async Task PicturesOfOtherKindsAndOddSizesAreMade()
    {
        var jpeg = Made("jpg", 64, 48);
        var made = Run(await _pictures.Ask(_pictures.Folder(4, _ => jpeg, "jpg"), HapCodec.HapQ));
        Assert.Equal((4L, 64, 48, ""), (made.Frames, made.Width, made.Height, made.Note));
        const int w = 541, h = 303;
        var encoded = new List<byte[]>();
        var ask = await _pictures.Ask(_pictures.Folder(3, i => Pictures.Png(w, h, 4, Pictures.Title(w, h, i))), HapCodec.HapQAlpha);
        made = Run(ask, encoded: encoded);
        Assert.Equal((3L, 541, 303), (made.Frames, made.Width, made.Height));
        Assert.All(encoded, e => Assert.Equal(w * h * 4, e.Length));
        Assert.InRange(made.Quality.PsnrMin, 30, 99);
        var probe = await MediaProbe.ProbeAsync(ask.Output);
        Assert.Equal((541, 303), (probe.Info.Width, probe.Info.Height));
    }

    [Fact]
    public async Task PicturesThatAreNotTheOnesNamedAreRefusedBeforeTheFirst()
    {
        const string again = ") — import the folder again";
        string Other() => _pictures.Folder(12, Numbered);

        var more = Other();
        var ask = await _pictures.Ask(more, HapCodec.Hap);
        File.Copy(Pictures.At(more, 11), Pictures.At(more, 12));
        Assert.Equal("the pictures are not the ones imported (12, now 13" + again, Refused(ask, _ => Assert.Fail("a picture was made")));

        var fewer = Other();
        ask = await _pictures.Ask(fewer, HapCodec.Hap);
        File.Delete(Pictures.At(fewer, 11));
        Assert.Equal("the pictures are not the ones imported (12, now 11" + again, Refused(ask, _ => Assert.Fail("a picture was made")));

        var longer = Other();
        ask = await _pictures.Ask(longer, HapCodec.Hap);
        File.AppendAllText(Pictures.At(longer, 5), "more");
        Assert.Equal("the pictures are not the ones imported (their size is another now" + again, Refused(ask, _ => Assert.Fail("a picture was made")));

        // Of the same size and time: the hash is what tells.
        var same = _pictures.Folder(12, i => Pictures.Png(64, 48, 1, Enumerable.Repeat((byte)(20 + i), 64 * 48).ToArray()));
        ask = await _pictures.Ask(same, HapCodec.Hap);
        Swap(same, 5, 6);
        Assert.Equal("the pictures are not the ones imported (one of them is another now" + again, Refused(ask));

        var gone = Other();
        ask = await _pictures.Ask(gone, HapCodec.Hap);
        Directory.Delete(gone, true);
        Assert.StartsWith("no folder ", Refused(ask), StringComparison.Ordinal);

        static void Swap(string folder, int a, int b)
        {
            var (first, second) = (File.ReadAllBytes(Pictures.At(folder, a)), File.ReadAllBytes(Pictures.At(folder, b)));
            Assert.Equal(first.Length, second.Length);
            var at = File.GetLastWriteTimeUtc(Pictures.At(folder, a));
            File.WriteAllBytes(Pictures.At(folder, a), second);
            File.WriteAllBytes(Pictures.At(folder, b), first);
            File.SetLastWriteTimeUtc(Pictures.At(folder, a), at);
            File.SetLastWriteTimeUtc(Pictures.At(folder, b), at);
        }
    }

    [Theory]
    [InlineData("changed", "titles_00009.png is another now")]
    [InlineData("gone", "titles_00009.png cannot be read")]
    [InlineData("read-gone", "12, now 11")]
    [InlineData("more", "12, now 13")]
    public async Task APictureThatMovesWhileTheFileIsMadeIsNoticed(string what, string words)
    {
        var folder = _pictures.Folder(12, Numbered);
        var ask = await _pictures.Ask(folder, HapCodec.Hap);
        var why = Refused(ask, i =>
        {
            if (i != 4)
                return;
            switch (what)
            {
                case "changed":
                    File.WriteAllBytes(Pictures.At(folder, 9), Numbered(77));
                    File.SetLastWriteTimeUtc(Pictures.At(folder, 9), DateTime.UtcNow.AddMinutes(-5));
                    break;
                case "gone":
                    File.Delete(Pictures.At(folder, 9));
                    break;
                case "read-gone":
                    File.Delete(Pictures.At(folder, 2));
                    break;
                default:
                    File.WriteAllBytes(Pictures.At(folder, 12), Numbered(12));
                    break;
            }
        });
        Assert.Equal($"the pictures are not the ones imported ({words}) — import the folder again", why);
    }

    [Fact]
    public async Task ADiskThatFillsFailsItAndAStopStopsIt()
    {
        var ask = await _pictures.Ask(_pictures.Folder(12, i => Pictures.Png(256, 144, 4, Pictures.Title(256, 144, i))), HapCodec.HapQAlpha);
        var whole = Run(ask);
        var size = new FileInfo(ask.Output).Length;
        Assert.Equal(12, whole.Frames);
        foreach (var room in new[] { 0, size / 2, size - 1 })
        {
            using var full = new FullDisk(ask.Output + room, room);
            var ex = Assert.Throws<FfmpegException>(() => Run(ask with { Output = full.Path, To = full }));
            Assert.Equal(-28, ex.Error);
            Assert.True(full.Closed);
        }

        using var stop = new CancellationTokenSource();
        var reached = 0;
        var stopped = ask with { Output = ask.Output + ".stopped" };
        Assert.ThrowsAny<OperationCanceledException>(() => Run(stopped, i =>
        {
            reached = i;
            if (i == 3)
                stop.Cancel();
        }, ct: stop.Token));
        Assert.Equal(3, reached);
        File.Delete(stopped.Output);
        Assert.False(File.Exists(stopped.Output));
    }

    private byte[] Made(string ending, int width, int height)
    {
        var path = Path.Combine(_pictures.Root, "one." + ending);
        TestMedia.Run("-f", "lavfi", "-i", $"testsrc2=s={width}x{height}", "-frames:v", "1", path);
        var bytes = File.ReadAllBytes(path);
        File.Delete(path);
        return bytes;
    }

    /// <summary>A disk with room for so many bytes: a write past them fails as the machine's own does when it is full.</summary>
    private sealed unsafe class FullDisk(string path, long room) : HapOutput(path), IDisposable
    {
        private const int NoSpaceLeft = 28;
        private readonly FileStream _file = new(path, FileMode.Create, FileAccess.ReadWrite);
        private avio_alloc_context_write_packet? _write;
        private avio_alloc_context_seek? _seek;

        public bool Closed { get; private set; }

        public void Dispose() => _file.Dispose();

        public override AVIOContext* Open()
        {
            _write = (_, bytes, count) =>
            {
                if (_file.Position + count > room)
                    return -NoSpaceLeft;
                _file.Write(new ReadOnlySpan<byte>(bytes, count));
                return count;
            };
            _seek = (_, offset, whence) => whence == ffmpeg.AVSEEK_SIZE ? _file.Length : _file.Seek(offset, (SeekOrigin)whence);
            const int buffer = 4096;
            return ffmpeg.avio_alloc_context((byte*)ffmpeg.av_malloc(buffer), buffer, 1, null, null, _write, _seek);
        }

        public override void Close(AVIOContext* io)
        {
            ffmpeg.avio_flush(io);
            ffmpeg.av_freep(&io->buffer);
            ffmpeg.avio_context_free(&io);
            _file.Dispose();
            File.Delete(Path);
            Closed = true;
        }
    }
}

/// <summary>A sequence's transcode holds a few pictures, however many there are. Alone, for what the process holds is measured.</summary>
[Collection(MeasuredMemoryCollection.Name)]
public sealed class SequenceMemoryTests : IDisposable
{
    private readonly Pictures _pictures = new();

    public void Dispose() => _pictures.Dispose();

    [Fact]
    public async Task TwoThousandPicturesTakeWhatTwoHundredDo()
    {
        const int w = 256, h = 144;
        var png = Pictures.Png(w, h, 4, Pictures.Title(w, h, 0));
        await Peak(20);
        var few = await Peak(200);
        var many = await Peak(2000);
        // 1,800 pictures more are 265 MB as decoded and 66 MB as packed.
        Assert.InRange(many.Held - few.Held, long.MinValue, 48L << 20);
        Assert.InRange(many.Made / 2000.0, 0, w * h * 2);

        async Task<(long Held, long Made)> Peak(int count)
        {
            var ask = await _pictures.Ask(_pictures.Folder(count, _ => png), HapCodec.HapQAlpha);
            using var plain = new PlainHap(ask.Codec);
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            var (n, held, made) = (0, 0L, GC.GetTotalAllocatedBytes(true));
            var result = SequenceTranscode.Run(ask, plain.Encode, null, _ =>
            {
                if (n++ % 20 != 0)
                    return;
                self.Refresh();
                held = Math.Max(held, self.WorkingSet64);
            }, CancellationToken.None);
            made = GC.GetTotalAllocatedBytes(true) - made;
            Assert.Equal(count, result.Frames);
            File.Delete(ask.Output);
            Directory.Delete(ask.Source, true);
            return (held, made);
        }
    }
}

/// <summary>Tests that measure the process's memory run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MeasuredMemoryCollection
{
    public const string Name = "Process memory measured";
}
