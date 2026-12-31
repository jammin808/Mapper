using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Media.Export;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Optimise;

namespace PlayMap.Media.Tests.Export;

/// <summary>One output's file as AV1, by the FFmpeg this node ships: every frame at its instant, tagged as it was made, compared with the
/// planes the encoder was given, and refused with its reason where it cannot be made.</summary>
public sealed unsafe class Av1FileTests : IDisposable
{
    private const int Width = 128, Height = 72, Frames = 75;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-av1file-");

    public Av1FileTests() => TestMedia.Ensure();

    public void Dispose() => _folder.Delete(recursive: true);

    private string Mp4 => Path.Combine(_folder.FullName, "out.mp4");

    /// <summary>A picture by its pixels, as the outputs are read: B, G, R, A.</summary>
    private static byte[] Picture(Func<int, int, (int R, int G, int B)> at)
    {
        var bgra = new byte[Width * Height * 4];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var (r, g, b) = at(i / 4 % Width, i / 4 / Width);
            (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = ((byte)b, (byte)g, (byte)r, 255);
        }
        return bgra;
    }

    private static byte[] Moving(int k) => Picture((x, y) => (60 + k, 90 + x / 2, x / 8 == k / 4 ? 250 : 40 + y));

    private static byte[] Noise(ref Pcg32 random)
    {
        var bgra = new byte[Width * Height * 4];
        foreach (ref var pixel in MemoryMarshal.Cast<byte, uint>(bgra.AsSpan()))
            pixel = random.NextUInt() | 0xFF000000u;
        return bgra;
    }

    [Fact]
    public void EveryFrameIsAtItsInstantInTenBitsTaggedAsItWasMade()
    {
        ExportFileResult made;
        using (var file = new Av1File(Mp4, Width, Height, FrameRate.Fps2997, Frames))
        {
            for (var k = 0; k < Frames; k++)
                file.Write(Moving(k));
            made = file.Finish(() => { }, CancellationToken.None);
        }
        Assert.Equal((Frames, 3, ""), (made.Frames, made.Quality.Sampled, made.Note));
        Assert.InRange(made.Quality.PsnrMin, 35, 100);
        Assert.Equal(Enumerable.Range(0, Frames).Select(k => FrameRate.Fps2997.TimeOf(k)), PictureTimes.Of(Mp4));

        using var input = MediaInput.Open(Mp4);
        Assert.Contains("mp4", input.ContainerName, StringComparison.Ordinal);
        var track = input.Stream(input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO))->codecpar;
        Assert.Equal((AVCodecID.AV_CODEC_ID_AV1, AVPixelFormat.AV_PIX_FMT_YUV420P10LE, Width, Height), (track->codec_id, (AVPixelFormat)track->format, track->width, track->height));
        Assert.Equal((AVColorPrimaries.AVCOL_PRI_BT709, AVColorTransferCharacteristic.AVCOL_TRC_BT709, AVColorSpace.AVCOL_SPC_BT709, AVColorRange.AVCOL_RANGE_MPEG),
            (track->color_primaries, track->color_trc, track->color_space, track->color_range));
        Assert.Equal(AVChromaLocation.AVCHROMA_LOC_LEFT, track->chroma_location);
        Assert.Equal([0, 30, 60], Keys(input));
    }

    /// <summary>The places of the frames a player can begin at.</summary>
    private static List<int> Keys(MediaInput input)
    {
        var keys = new List<int>();
        var packet = ffmpeg.av_packet_alloc();
        for (var k = 0; ffmpeg.av_read_frame(input.Format, packet) >= 0; k++)
        {
            if ((packet->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0)
                keys.Add(k);
            ffmpeg.av_packet_unref(packet);
        }
        ffmpeg.av_packet_free(&packet);
        return keys;
    }

    /// <summary>The first picture as straight RGBA, by the matrix and range the file says.</summary>
    private byte[] First()
    {
        using var input = MediaInput.Open(Mp4);
        var video = input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
        using var decoder = StreamDecoder.Open(input.Stream(video), new DecoderOptions { AllowHardware = false });
        using var scaler = new RgbaScaler();
        var packet = ffmpeg.av_packet_alloc();
        var frame = ffmpeg.av_frame_alloc();
        try
        {
            while (ffmpeg.avcodec_receive_frame(decoder.Context, frame) < 0)
            {
                ffmpeg.avcodec_send_packet(decoder.Context, ffmpeg.av_read_frame(input.Format, packet) < 0 ? null : packet);
                ffmpeg.av_packet_unref(packet);
            }
            return scaler.Convert(frame).ToArray();
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            ffmpeg.av_packet_free(&packet);
        }
    }

    [Fact]
    public void RedStaysRedAndGreyStaysAsBright()
    {
        using (var file = new Av1File(Mp4, Width, Height, FrameRate.Fps25, 1))
        {
            file.Write(Picture((x, _) => x < Width / 2 ? (220, 40, 10) : (128, 128, 128)));
            file.Finish(() => { }, CancellationToken.None);
        }
        var rgba = First();
        void Near(int x, int r, int g, int b)
        {
            var at = (Height / 2 * Width + x) * 4;
            Assert.True(Math.Abs(rgba[at] - r) < 4 && Math.Abs(rgba[at + 1] - g) < 4 && Math.Abs(rgba[at + 2] - b) < 4, $"at {x}: {rgba[at]} {rgba[at + 1]} {rgba[at + 2]}");
        }
        Near(20, 220, 40, 10);
        Near(108, 128, 128, 128);
    }

    /// <summary>Colour is where its brightness is: a wave of red across the picture keeps its place in the colour planes, whose samples the file
    /// says are on the left of their two pixels.</summary>
    [Fact]
    public void ColourSitsWhereTheFileSaysItDoes()
    {
        const double Turn = 2 * Math.PI / 16;
        using (var file = new Av1File(Mp4, Width, Height, FrameRate.Fps25, 1))
        {
            file.Write(Picture((x, _) => ((int)Math.Round(128 + 60 * Math.Sin(Turn * x)), 128, 128)));
            file.Finish(() => { }, CancellationToken.None);
        }
        var (row, _) = Planes();
        double sine = 0, cosine = 0;
        for (var x = 0; x < Width / 2; x++)
        {
            sine += row[x] * Math.Sin(Turn * 2 * x);
            cosine += row[x] * Math.Cos(Turn * 2 * x);
        }
        Assert.InRange(Math.Atan2(cosine, sine) / Turn, -0.1, 0.1);
    }

    /// <summary>A row of the first picture's red difference, and its format.</summary>
    private (ushort[] Row, AVPixelFormat Format) Planes()
    {
        using var input = MediaInput.Open(Mp4);
        using var decoder = StreamDecoder.Open(input.Stream(input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO)), new DecoderOptions { AllowHardware = false });
        var packet = ffmpeg.av_packet_alloc();
        var frame = ffmpeg.av_frame_alloc();
        try
        {
            while (ffmpeg.avcodec_receive_frame(decoder.Context, frame) < 0)
            {
                ffmpeg.avcodec_send_packet(decoder.Context, ffmpeg.av_read_frame(input.Format, packet) < 0 ? null : packet);
                ffmpeg.av_packet_unref(packet);
            }
            return (new ReadOnlySpan<ushort>(frame->data[2] + (nint)(Height / 4) * frame->linesize[2], Width / 2).ToArray(), (AVPixelFormat)frame->format);
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            ffmpeg.av_packet_free(&packet);
        }
    }

    /// <summary>A file that is not the pictures it was given is found out wherever in it the fault is, and one that says another colour too.</summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("swapped", "is not the picture it was given at 0:00 (frame 20)")]
    [InlineData("held", "is not the picture it was given at 0:01 (frame 26)")]
    [InlineData("matrix", "is not the picture it was given at 0:0")]
    [InlineData("range", "is not the picture it was given at 0:0")]
    [InlineData("tags", "says another colour than it was made in")]
    public void AFileOfOtherPicturesIsRefused(string fault, string words)
    {
        byte[] Given(int k)
        {
            var picture = Picture((x, y) => (40 + (k * 37 + x) % 200, 90 + x / 2, y > Height / 2 ? 230 : 20));
            return fault is not ("matrix" or "range") ? picture : Other(picture, fault == "range");
        }
        var other = Path.Combine(_folder.FullName, "other.mp4");
        if (fault.Length > 0)
        {
            using var made = new Av1File(other, Width, Height, FrameRate.Fps25, Frames);
            for (var k = 0; k < Frames; k++)
                made.Write(Given(fault switch { "swapped" when k is 20 or 21 => 41 - k, "held" when k == 26 => 25, _ => k }));
            made.Finish(() => { }, CancellationToken.None);
        }
        if (fault == "tags")
        {
            // The container's own word for the matrix: BT.601's in the place of BT.709's.
            var bytes = File.ReadAllBytes(other);
            var at = bytes.AsSpan().IndexOf("colrnclx"u8);
            Assert.Equal(1, bytes[at + 13]);
            bytes[at + 13] = 6;
            File.WriteAllBytes(other, bytes);
        }
        using var file = new Av1File(Mp4, Width, Height, FrameRate.Fps25, Frames) { Written = () => { if (fault.Length > 0) File.Move(other, Mp4, overwrite: true); } };
        for (var k = 0; k < Frames; k++)
            file.Write(Picture((x, y) => (40 + (k * 37 + x) % 200, 90 + x / 2, y > Height / 2 ? 230 : 20)));
        if (fault.Length == 0)
            Assert.Equal(Frames, file.Finish(() => { }, CancellationToken.None).Frames);
        else
            Assert.Contains(words, Assert.Throws<InvalidDataException>(() => file.Finish(() => { }, CancellationToken.None)).Message, StringComparison.Ordinal);
    }

    /// <summary>The picture a player would show of planes made by BT.601's matrix, or in full range, and read by the file's own.</summary>
    private static byte[] Other(byte[] bgra, bool range)
    {
        var made = (byte[])bgra.Clone();
        for (var i = 0; i < made.Length; i += 4)
        {
            double b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            if (range)
            {
                (r, g, b) = ((r + 16 * 0.859) / 1.164 + 3, (g + 16 * 0.859) / 1.164 + 3, (b + 16 * 0.859) / 1.164 + 3);
            }
            else
            {
                var y = 0.299 * r + 0.587 * g + 0.114 * b;
                var (u, v) = ((b - y) / 1.772, (r - y) / 1.402);
                (r, g, b) = (y + 1.5748 * v, y - 0.1873 * u - 0.4681 * v, y + 1.8556 * u);
            }
            (made[i], made[i + 1], made[i + 2]) = ((byte)Math.Clamp(b, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(r, 0, 255));
        }
        return made;
    }

    /// <summary>How far the encoder itself moves a mark, over what it finds hardest: what is refused is twice as far.</summary>
    [Theory]
    [InlineData("noise")]
    [InlineData("checks")]
    [InlineData("dark")]
    [InlineData("cuts")]
    [InlineData("flashes")]
    public void AnHonestFilesMarksStayNear(string kind)
    {
        var random = new Pcg32(3);
        using var file = new Av1File(Mp4, Width, Height, FrameRate.Fps25, Frames);
        for (var k = 0; k < Frames; k++)
        {
            var step = k;
            file.Write(kind switch
            {
                "noise" => Noise(ref random),
                "checks" => Picture((x, y) => (x + y + step) % 2 == 0 ? (255, 0, 255) : (0, 255, 0)),
                "flashes" => Picture((_, _) => (step % 2 * 255, step % 2 * 255, step % 2 * 255)),
                "dark" => Picture((x, _) => ((x + step) / 16, (x + step) / 16, (x + step) / 20)),
                _ => Picture((x, y) => ((step * 7919 + x) % 256, (step * 104729 + y) % 256, step % 2 * 255)),
            });
        }
        file.Finish(() => { }, CancellationToken.None);
        Assert.InRange(file.Furthest, 0, PictureMarks.Most / 2);
    }

    /// <summary>One pixel red, the next blue: a colour for each two by two of them keeps none of it, whatever the encoder does.</summary>
    [Fact]
    public void AGoodFileThatALookAtItsRgbWouldRefusePasses()
    {
        var picture = Picture((x, y) => (x + y) % 2 == 0 ? (255, 0, 0) : (0, 0, 255));
        using (var file = new Av1File(Mp4, Width, Height, FrameRate.Fps25, 2))
        {
            file.Write(picture);
            file.Write(picture);
            var made = file.Finish(() => { }, CancellationToken.None);
            Assert.True(made is { Note: "", Quality.PsnrMin: > ExportFileResult.Soft }, made.ToString());
        }
        for (var i = 0; i < picture.Length; i += 4)
            (picture[i], picture[i + 2]) = (picture[i + 2], picture[i]);
        Assert.InRange(Psnr.Rgb(First(), picture), 0, ExportFileResult.Broken - 5);
    }

    [Theory]
    [InlineData("63", null)]
    [InlineData("45", "soft at 0:0")]
    [InlineData("24", "")]
    public void APictureTheEncoderLostIsBrokenAndASoftOneSaysWhere(string crf, string? note)
    {
        var random = new Pcg32(7);
        using var file = new Av1File(Mp4, Width, Height, FrameRate.Fps25, 25, null, crf);
        for (var k = 0; k < 25; k++)
            file.Write(Noise(ref random));
        if (note is null)
        {
            Assert.Contains("is not the picture it was given at 0:0", Assert.Throws<InvalidDataException>(() => file.Finish(() => { }, CancellationToken.None)).Message, StringComparison.Ordinal);
            return;
        }
        var made = file.Finish(() => { }, CancellationToken.None);
        Assert.True(note.Length == 0 ? made.Note.Length == 0 : made.Note.StartsWith(note, StringComparison.Ordinal), made.ToString());
    }

    [Theory]
    [InlineData(Frames - 1)]
    [InlineData(Frames + 1)]
    public void AFileOfAnotherLengthIsRefused(int frames)
    {
        using var file = new Av1File(Mp4, Width, Height, FrameRate.Fps25, Frames);
        for (var k = 0; k < frames; k++)
            file.Write(Moving(k % 40));
        Assert.Contains($"holds {frames} frames; {Frames} were", Assert.Throws<InvalidDataException>(() => file.Finish(() => { }, CancellationToken.None)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOddSideAndAnFfmpegWithoutTheEncoderAreRefusedByName()
    {
        Assert.Equal("AV1 needs even sides, and this picture is 127 × 72: make it as HAP Q",
            Assert.Throws<NotSupportedException>(() => new Av1File(Mp4, 127, 72, FrameRate.Fps25, 1)).Message);
        Assert.Equal("this node's FFmpeg has no libsvtav1x, which makes AV1 files: HAP Q needs none", Av1File.Without("libsvtav1x"));
        Assert.Equal("this node's FFmpeg has no aacx encoder, which makes their sound: HAP Q needs none", Av1File.Without(sound: "aacx"));
        foreach (var decoder in (string?[])[null, "av1"])
            Assert.Equal("this node's FFmpeg has no AV1 decoder of its own, which reads a finished file back: HAP Q needs none", Av1File.Without(decoder: () => decoder));
        Assert.Equal("", Av1File.Refusal);
        Assert.False(File.Exists(Mp4));
    }

    [Fact]
    public void AFileNobodyFinishedLetsGoOfItsFile()
    {
        using (var file = new Av1File(Mp4, Width, Height, FrameRate.Fps25, Frames))
            file.Write(Moving(0));
        File.Delete(Mp4);
        Assert.Empty(_folder.EnumerateFiles());
    }
}
