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
            made = file.Finish(CancellationToken.None);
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
            file.Finish(CancellationToken.None);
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

    /// <summary>One pixel red, the next blue: a colour for each two by two of them keeps none of it, whatever the encoder does.</summary>
    [Fact]
    public void AGoodFileThatALookAtItsRgbWouldRefusePasses()
    {
        var picture = Picture((x, y) => (x + y) % 2 == 0 ? (255, 0, 0) : (0, 0, 255));
        using (var file = new Av1File(Mp4, Width, Height, FrameRate.Fps25, 2))
        {
            file.Write(picture);
            file.Write(picture);
            var made = file.Finish(CancellationToken.None);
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
            Assert.Contains("is not the picture it was given at 0:0", Assert.Throws<InvalidDataException>(() => file.Finish(CancellationToken.None)).Message, StringComparison.Ordinal);
            return;
        }
        var made = file.Finish(CancellationToken.None);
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
        Assert.Contains($"holds {frames} frames; {Frames} were", Assert.Throws<InvalidDataException>(() => file.Finish(CancellationToken.None)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOddSideAndAnFfmpegWithoutTheEncoderAreRefusedByName()
    {
        Assert.Equal("AV1 needs even sides, and this picture is 127 × 72: make it as HAP Q",
            Assert.Throws<NotSupportedException>(() => new Av1File(Mp4, 127, 72, FrameRate.Fps25, 1)).Message);
        Assert.Equal("this node's FFmpeg has no libsvtav1x, which makes AV1 files: HAP Q needs none", Av1File.Without("libsvtav1x"));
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
