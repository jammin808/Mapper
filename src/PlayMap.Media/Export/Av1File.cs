using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using PlayMap.Core.Export;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Optimise;

namespace PlayMap.Media.Export;

/// <summary>One output's file as AV1 in a .mp4: 10-bit 4:2:0 in BT.709's limited range and tagged so, by SVT-AV1, a key frame each second,
/// frame k at k frames of its rate, a run's sound in it as AAC. The read-back compares the planes the encoder was given with those a decoder gives back, so what
/// 4:2:0 itself takes from a picture's colour is no fault of the file.</summary>
public sealed unsafe class Av1File : IExportFile
{
    private const string Encoder = "libsvtav1", Preset = "10", Crf = "24";
    private const AVPixelFormat Yuv = AVPixelFormat.AV_PIX_FMT_YUV420P10LE;

    private readonly string _path;
    private readonly (int Width, int Height) _size;
    private readonly FrameRate _rate;
    private readonly long _expected;
    private readonly KeptFrames _samples;
    private readonly byte[] _planes;
    private AVCodecContext* _ctx;
    private SwsContext* _sws;
    private AVFrame* _frame;
    private AVPacket* _packet;
    private AVFormatContext* _out;
    private AacTrack? _sound;
    private long _frames;

    /// <summary>Why this node makes no AV1 file; "" when it does.</summary>
    public static string Refusal => Without(Encoder);

    internal static string Without(string encoder) =>
        !FfmpegLoader.TryLoad(out _) ? "this node has no FFmpeg 9 libraries that load"
        : ffmpeg.avcodec_find_encoder_by_name(encoder) is null ? $"this node's FFmpeg has no {encoder}, which makes AV1 files: {ExportFormat.HapQ.Name} needs none"
        : "";

    /// <param name="sound">The run's sound (<see cref="ExportSound"/>); null for a silent file.</param>
    public Av1File(string path, int width, int height, FrameRate rate, long frames, string? sound = null) : this(path, width, height, rate, frames, sound, Crf)
    {
    }

    /// <param name="crf">How much the encoder may lose: a test has it lose too much.</param>
    internal Av1File(string path, int width, int height, FrameRate rate, long frames, string? sound, string crf)
    {
        (_path, _size, _rate, _expected) = (path, (width, height), rate, frames);
        _samples = new KeptFrames(frames);
        if (ExportFormat.Av1.Refusal(width, height) is { Length: > 0 } odd)
            throw new NotSupportedException(odd);
        if (Refusal is { Length: > 0 } without)
            throw new NotSupportedException(without);
        _planes = new byte[width * height * 3];
        try
        {
            OpenEncoder(crf);
            OpenFile(sound);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OpenEncoder(string crf)
    {
        var codec = ffmpeg.avcodec_find_encoder_by_name(Encoder);
        _ctx = ffmpeg.avcodec_alloc_context3(codec);
        _ctx->width = _size.Width;
        _ctx->height = _size.Height;
        _ctx->pix_fmt = Yuv;
        _ctx->time_base = new AVRational { num = _rate.Denominator, den = _rate.Numerator };
        _ctx->framerate = new AVRational { num = _rate.Numerator, den = _rate.Denominator };
        _ctx->sample_aspect_ratio = new AVRational { num = 1, den = 1 };
        _ctx->gop_size = Second;
        _ctx->color_primaries = AVColorPrimaries.AVCOL_PRI_BT709;
        _ctx->color_trc = AVColorTransferCharacteristic.AVCOL_TRC_BT709;
        _ctx->colorspace = AVColorSpace.AVCOL_SPC_BT709;
        _ctx->color_range = AVColorRange.AVCOL_RANGE_MPEG;
        _ctx->chroma_sample_location = AVChromaLocation.AVCHROMA_LOC_LEFT;
        // The container carries the stream's header.
        _ctx->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
        FfmpegUtil.Check(ffmpeg.av_opt_set(_ctx->priv_data, "preset", Preset, 0), "SVT-AV1's preset");
        FfmpegUtil.Check(ffmpeg.av_opt_set(_ctx->priv_data, "crf", crf, 0), "SVT-AV1's quality");
        FfmpegUtil.Check(ffmpeg.avcodec_open2(_ctx, codec, null), $"SVT-AV1 at {_size.Width} × {_size.Height}");

        _sws = ffmpeg.sws_getContext(_size.Width, _size.Height, AVPixelFormat.AV_PIX_FMT_BGRA, _size.Width, _size.Height, Yuv,
            (int)SwsFlags.SWS_BICUBIC | (int)SwsFlags.SWS_ACCURATE_RND | (int)SwsFlags.SWS_FULL_CHR_H_INP, null, null, null);
        if (_sws is null)
            throw new FfmpegException("no conversion from bgra to 10-bit yuv");
        var coefficients = ffmpeg.sws_getCoefficients(ffmpeg.SWS_CS_ITU709);
        var table = default(int_array4);
        for (uint i = 0; i < 4; i++)
            table[i] = coefficients[i];
        var same = table;
        FfmpegUtil.Check(ffmpeg.sws_setColorspaceDetails(_sws, in same, 1, in table, 0, 0, 1 << 16, 1 << 16), "BT.709's matrix");

        _packet = ffmpeg.av_packet_alloc();
        _frame = ffmpeg.av_frame_alloc();
        _frame->format = (int)Yuv;
        _frame->width = _size.Width;
        _frame->height = _size.Height;
        _frame->color_primaries = _ctx->color_primaries;
        _frame->color_trc = _ctx->color_trc;
        _frame->colorspace = _ctx->colorspace;
        _frame->color_range = _ctx->color_range;
        _frame->chroma_location = _ctx->chroma_sample_location;
        FfmpegUtil.Check(ffmpeg.av_frame_get_buffer(_frame, 0), "a picture's memory");
    }

    private void OpenFile(string? sound)
    {
        AVFormatContext* oc = null;
        FfmpegUtil.Check(ffmpeg.avformat_alloc_output_context2(&oc, null, "mp4", _path), "the mp4 muxer");
        _out = oc;
        var video = ffmpeg.avformat_new_stream(oc, null);
        FfmpegUtil.Check(ffmpeg.avcodec_parameters_from_context(video->codecpar, _ctx), "the video track");
        video->time_base = _ctx->time_base;
        video->avg_frame_rate = _ctx->framerate;
        video->r_frame_rate = _ctx->framerate;
        _sound = sound is null ? null : new AacTrack(oc, sound);
        FfmpegUtil.Check(ffmpeg.avio_open(&oc->pb, _path, ffmpeg.AVIO_FLAG_WRITE), "the output file");
        FfmpegUtil.Check(ffmpeg.avformat_write_header(oc, null), "the mp4 header");
    }

    /// <summary>The frames of a second, as near as a rate has them.</summary>
    private int Second => Math.Max(1, (int)Math.Round(_rate.Numerator / (double)_rate.Denominator));

    public void Write(ReadOnlySpan<byte> bgra)
    {
        if (bgra.Length != _size.Width * _size.Height * 4)
            throw new ArgumentException("a picture of the file's size, four bytes a pixel", nameof(bgra));
        // The encoder keeps a picture for as long as it looks ahead: the next one goes in memory of its own.
        FfmpegUtil.Check(ffmpeg.av_frame_make_writable(_frame), "a picture's memory");
        fixed (byte* from = bgra)
        {
            FfmpegUtil.Check(ffmpeg.sws_scale(_sws, [from], [_size.Width * 4], 0, _size.Height,
                [_frame->data[0], _frame->data[1], _frame->data[2]], [_frame->linesize[0], _frame->linesize[1], _frame->linesize[2]]), "a picture in yuv");
        }
        Pack(_frame, _size, _planes);
        _samples.Offer(_frames, _rate.TimeOf(_frames) / Durations.NsPerMs, _planes, MemoryMarshal.Cast<byte, uint>(bgra).ContainsAnyExcept(0xFF000000u, 0u));
        _frame->pts = _frames++;
        _frame->duration = 1;
        FfmpegUtil.Check(ffmpeg.avcodec_send_frame(_ctx, _frame), "SVT-AV1");
        Drain();
    }

    /// <summary>What the encoder has ready, into the file.</summary>
    private void Drain()
    {
        while (true)
        {
            var got = ffmpeg.avcodec_receive_packet(_ctx, _packet);
            if (got == FfmpegUtil.ErrorAgain || got == ffmpeg.AVERROR_EOF)
                return;
            FfmpegUtil.Check(got, "SVT-AV1");
            // The sound goes with the pictures that come out, not those that go in: the file holds the two side by side.
            _sound?.Feed(FfmpegUtil.ToNs(_packet->pts + 1, _ctx->time_base));
            ffmpeg.av_packet_rescale_ts(_packet, _ctx->time_base, _out->streams[0]->time_base);
            _packet->stream_index = 0;
            FfmpegUtil.Check(ffmpeg.av_interleaved_write_frame(_out, _packet), "a video packet");
        }
    }

    public ExportFileResult Finish(CancellationToken ct)
    {
        FfmpegUtil.Check(ffmpeg.avcodec_send_frame(_ctx, null), "SVT-AV1");
        Drain();
        _sound?.Feed(long.MaxValue);
        FfmpegUtil.Check(ffmpeg.av_write_trailer(_out), "the mp4 trailer");
        FfmpegUtil.Check(ffmpeg.avio_closep(&_out->pb), "the output file");
        var sounds = _sound is not null;
        Dispose();
        var quality = Verify(ct);
        if (sounds)
            SoundTrack.Check(_path, ExportSound.Samples(_rate, _expected), ct);
        return ExportFileResult.Of(_expected, quality) with { Sound = sounds ? AacTrack.Words : "no audio" };
    }

    /// <summary>The three planes, rows tight.</summary>
    private static void Pack(AVFrame* frame, (int Width, int Height) size, Span<byte> into)
    {
        for (uint p = 0; p < 3; p++)
        {
            var (row, rows) = p == 0 ? (size.Width * 2, size.Height) : (size.Width, size.Height / 2);
            for (var y = 0; y < rows; y++)
            {
                new ReadOnlySpan<byte>(frame->data[p] + (nint)y * frame->linesize[p], row).CopyTo(into);
                into = into[row..];
            }
        }
    }

    /// <summary>How near two pictures' planes are, by the plane they are furthest apart in.</summary>
    internal static double Worst(ReadOnlySpan<byte> made, ReadOnlySpan<byte> given, int pixels)
    {
        var a = MemoryMarshal.Cast<byte, ushort>(made);
        var b = MemoryMarshal.Cast<byte, ushort>(given);
        var worst = Psnr.Identical;
        foreach (var length in (ReadOnlySpan<int>)[pixels, pixels / 4, pixels / 4])
        {
            long sum = 0;
            for (var i = 0; i < length; i++)
            {
                var d = a[i] - b[i];
                sum += d * d;
            }
            worst = sum == 0 ? worst : Math.Min(worst, 10 * Math.Log10(1023.0 * 1023.0 * length / sum));
            a = a[length..];
            b = b[length..];
        }
        return worst;
    }

    /// <summary>Reads the written file back: every frame there, at its own instant and in order; then the kept ones decoded, each from the
    /// key frame before it.</summary>
    private VersionQuality Verify(CancellationToken ct)
    {
        using var input = MediaInput.Open(_path);
        var video = input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
        if (video < 0)
            throw new InvalidDataException("the written file has no video stream");
        input.KeepOnly(video);
        var tb = input.Stream(video)->time_base;
        var frameBase = new AVRational { num = _rate.Denominator, den = _rate.Numerator };
        var packet = ffmpeg.av_packet_alloc();
        var frame = ffmpeg.av_frame_alloc();
        try
        {
            long counted = 0, key = -1;
            var wanted = new List<(long Index, long KeyTs)>();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var read = ffmpeg.av_read_frame(input.Format, packet);
                if (read == ffmpeg.AVERROR_EOF)
                    break;
                FfmpegUtil.Check(read, "reading the written file back");
                // Packets the stream probe buffered before the other streams were discarded.
                if (packet->stream_index == video)
                {
                    if (ffmpeg.av_rescale_q(packet->pts, tb, frameBase) != counted)
                        throw new InvalidDataException($"the written file has frame {counted} at another instant than its own");
                    if ((packet->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0)
                        key = packet->pts;
                    if (_samples.TryGet(counted, out _, out _))
                        wanted.Add((counted, key));
                    counted++;
                }
                ffmpeg.av_packet_unref(packet);
            }
            if (counted != _expected)
                throw new InvalidDataException($"the written file holds {counted} frames; {_expected} were encoded");
            var back = new byte[_planes.Length];
            var results = new List<(double Psnr, long AtMs)>();
            foreach (var (index, keyTs) in wanted)
            {
                Decode(input, video, keyTs, _rate, index, packet, frame, ct);
                if ((AVPixelFormat)frame->format != Yuv || (frame->width, frame->height) != _size)
                    throw new InvalidDataException($"frame {index} of the written file is not a 10-bit picture of {_size.Width} × {_size.Height}");
                Pack(frame, _size, back);
                ffmpeg.av_frame_unref(frame);
                _samples.TryGet(index, out var given, out var atMs);
                results.Add((Worst(back, given, _size.Width * _size.Height), atMs));
            }
            if (results.Count == 0)
                throw new InvalidDataException("no sampled frame decoded back from the written file");
            var worst = results.MinBy(r => r.Psnr);
            return new VersionQuality(Math.Round(results.Average(r => r.Psnr), 2), Math.Round(worst.Psnr, 2), results.Count, worst.AtMs);
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            ffmpeg.av_packet_free(&packet);
        }
    }

    /// <summary>One frame of the file into <paramref name="frame"/>, by its own instant.</summary>
    private static void Decode(MediaInput input, int video, long keyTs, FrameRate rate, long index, AVPacket* packet, AVFrame* frame, CancellationToken ct)
    {
        var stream = input.Stream(video);
        var frameBase = new AVRational { num = rate.Denominator, den = rate.Numerator };
        FfmpegUtil.Check(ffmpeg.av_seek_frame(input.Format, video, keyTs, ffmpeg.AVSEEK_FLAG_BACKWARD), "the written file's key frame");
        using var decoder = StreamDecoder.Open(stream, new DecoderOptions { AllowHardware = false });
        var ended = false;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var got = ffmpeg.avcodec_receive_frame(decoder.Context, frame);
            if (got == 0)
            {
                if (ffmpeg.av_rescale_q(frame->best_effort_timestamp, stream->time_base, frameBase) == index)
                    return;
                ffmpeg.av_frame_unref(frame);
                continue;
            }
            if (got != FfmpegUtil.ErrorAgain || ended)
                throw new InvalidDataException($"FFmpeg's AV1 decoder gave no picture for frame {index} of the written file");
            var read = ffmpeg.av_read_frame(input.Format, packet);
            if (read == ffmpeg.AVERROR_EOF)
            {
                ended = true;
                ffmpeg.avcodec_send_packet(decoder.Context, null);
                continue;
            }
            FfmpegUtil.Check(read, "reading the written file back");
            if (packet->stream_index == video)
                FfmpegUtil.Check(ffmpeg.avcodec_send_packet(decoder.Context, packet), $"decoding up to frame {index} of the written file");
            ffmpeg.av_packet_unref(packet);
        }
    }

    public void Dispose()
    {
        _sound?.Dispose();
        _sound = null;
        if (_out is not null)
        {
            // A file nobody finished gets no trailer: it is nobody's file.
            if (_out->pb is not null)
                ffmpeg.avio_closep(&_out->pb);
            ffmpeg.avformat_free_context(_out);
            _out = null;
        }
        if (_ctx is not null)
        {
            var ctx = _ctx;
            ffmpeg.avcodec_free_context(&ctx);
            _ctx = null;
        }
        if (_sws is not null)
            ffmpeg.sws_freeContext(_sws);
        _sws = null;
        if (_frame is not null)
        {
            var frame = _frame;
            ffmpeg.av_frame_free(&frame);
            _frame = null;
        }
        if (_packet is not null)
        {
            var packet = _packet;
            ffmpeg.av_packet_free(&packet);
            _packet = null;
        }
    }
}
