using FFmpeg.AutoGen;
using PlayMap.Core.Media.Hap;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Frames;

namespace PlayMap.Media.Optimise;

/// <summary>The source frames kept for the comparison: the first, the one at the middle of what was expected, and the last. Of frames that
/// differ in it only those with something drawn are taken — the first, the first at or after the middle, and the latest — for a decoder is
/// never wrong about an empty one; where none is drawn the first frame is kept. Each is copied as it passes: three pictures' memory,
/// however many go by.</summary>
internal sealed class KeptFrames(long expected)
{
    private readonly long _middle = expected > 2 ? expected / 2 : long.MaxValue;
    private (long Index, byte[] Rgba, long AtMs) _first = (-1, [], 0);
    private (long Index, byte[] Rgba, long AtMs) _mid = (-1, [], 0);
    private (long Index, byte[] Rgba, long AtMs) _last = (-1, [], 0);
    private bool _drawn;

    public void Offer(long index, long atMs, ReadOnlySpan<byte> rgba, bool drawn)
    {
        if (!drawn)
        {
            if (_first.Index < 0)
                Keep(ref _first, index, atMs, rgba);
            return;
        }
        if (!_drawn)
            Keep(ref _first, index, atMs, rgba);
        _drawn = true;
        if (_mid.Index < 0 && index >= _middle)
            Keep(ref _mid, index, atMs, rgba);
        Keep(ref _last, index, atMs, rgba);
    }

    public bool TryGet(long index, out byte[] rgba, out long atMs)
    {
        foreach (var kept in (ReadOnlySpan<(long Index, byte[] Rgba, long AtMs)>)[_first, _mid, _last])
        {
            if (kept.Index != index)
                continue;
            (rgba, atMs) = (kept.Rgba, kept.AtMs);
            return true;
        }
        (rgba, atMs) = ([], 0);
        return false;
    }

    private static void Keep(ref (long Index, byte[] Rgba, long AtMs) into, long index, long atMs, ReadOnlySpan<byte> rgba)
    {
        var buffer = into.Rgba.Length == rgba.Length ? into.Rgba : new byte[rgba.Length];
        rgba.CopyTo(buffer);
        into = (index, buffer, atMs);
    }
}

/// <summary>Any decoded picture as straight RGBA, 8 bits a channel, rows tight; YUV through the frame's own matrix and range.</summary>
internal sealed unsafe class RgbaScaler : IDisposable
{
    private const int PastTheEnd = 64;
    private SwsContext* _sws;
    private byte[] _rgba = [];
    private (int Matrix, AVPixelFormat Format, int Width, int Height) _key;

    /// <summary>The picture, in a buffer that is this scaler's and is written again by the next.</summary>
    public Span<byte> Convert(AVFrame* frame)
    {
        var w = frame->width;
        var h = frame->height;
        var format = (AVPixelFormat)frame->format;
        // swscale's vector code may write past a row's end, and past the last row there would be another object of this process.
        if (_rgba.Length != w * h * 4 + PastTheEnd)
            _rgba = new byte[w * h * 4 + PastTheEnd];
        _sws = ffmpeg.sws_getCachedContext(_sws, w, h, format, w, h, AVPixelFormat.AV_PIX_FMT_RGBA,
            (int)SwsFlags.SWS_BICUBIC | (int)SwsFlags.SWS_ACCURATE_RND | (int)SwsFlags.SWS_FULL_CHR_H_INT, null, null, null);
        if (_sws is null)
            throw new FfmpegException($"no conversion from {FrameFormats.Name(format)} to rgba");
        var desc = ffmpeg.av_pix_fmt_desc_get(format);
        if (desc is not null && (desc->flags & (ulong)ffmpeg.AV_PIX_FMT_FLAG_RGB) == 0)
        {
            var cs = FrameFormats.SwsColorspace(frame->colorspace, h);
            var full = FrameFormats.Range(frame->color_range, format) == PlayMap.Core.Media.ColorRange.Full ? 1 : 0;
            if ((cs * 2 + full, format, w, h) != _key)
            {
                var coefficients = ffmpeg.sws_getCoefficients(cs);
                var inv = default(int_array4);
                for (uint i = 0; i < 4; i++)
                    inv[i] = coefficients[i];
                var table = inv;
                ffmpeg.sws_setColorspaceDetails(_sws, in inv, full, in table, 1, 0, 1 << 16, 1 << 16);
                _key = (cs * 2 + full, format, w, h);
            }
        }
        else
        {
            // A new conversion forgets the matrix that was set: the next YUV picture sets its own again.
            _key = default;
        }
        fixed (byte* dst = _rgba)
        {
            var srcData = new byte*[8];
            var srcStride = new int[8];
            for (uint i = 0; i < 8; i++)
            {
                srcData[i] = frame->data[i];
                srcStride[i] = frame->linesize[i];
            }
            var rows = ffmpeg.sws_scale(_sws, srcData, srcStride, 0, h, [dst], [w * 4]);
            if (rows < 0)
                throw new FfmpegException("scale", rows);
        }
        return _rgba.AsSpan(0, w * h * 4);
    }

    public void Dispose()
    {
        if (_sws is not null)
            ffmpeg.sws_freeContext(_sws);
        _sws = null;
    }
}

/// <summary>What a version's video track says of itself: its size, the time base its frames' times are given in, its rate, its pixels' shape
/// and its colour tags.</summary>
internal readonly record struct HapTrack(int Width, int Height, AVRational TimeBase, AVRational Rate, AVRational Aspect,
    AVColorPrimaries Primaries, AVColorTransferCharacteristic Transfer, AVColorSpace Matrix)
{
    /// <summary>A source stream's own.</summary>
    public static unsafe HapTrack Of(AVStream* stream, AVRational rate)
    {
        var par = stream->codecpar;
        return new HapTrack(par->width, par->height, stream->time_base, rate, par->sample_aspect_ratio, par->color_primaries, par->color_trc, par->color_space);
    }
}

/// <summary>Where a version is written: a file on the disk.</summary>
internal unsafe class HapOutput(string path)
{
    public string Path { get; } = path;

    public virtual AVIOContext* Open()
    {
        AVIOContext* io = null;
        FfmpegUtil.Check(ffmpeg.avio_open(&io, Path, ffmpeg.AVIO_FLAG_WRITE), "the output file");
        return io;
    }

    public virtual void Close(AVIOContext* io) => ffmpeg.avio_closep(&io);
}

/// <summary>The .mov: one HAP video stream tagged with the codec's fourcc, at the track's time base and rate, and the source's
/// audio stream copied when the muxer takes its codec.</summary>
internal sealed unsafe class HapMux : IDisposable
{
    private readonly HapOutput _output;
    private AVFormatContext* _oc;
    private readonly AVRational _videoIn;
    private readonly AVRational _audioIn;
    private readonly int _audioOut = -1;
    private bool _open;
    private bool _begun;
    private bool _finished;
    private AVPacket* _pkt;

    public HapMux(HapOutput output, HapCodec codec, HapTrack video, AVStream* audio)
    {
        _output = output;
        AVFormatContext* oc = null;
        FfmpegUtil.Check(ffmpeg.avformat_alloc_output_context2(&oc, null, "mov", output.Path), "the mov muxer");
        _oc = oc;
        _pkt = ffmpeg.av_packet_alloc();
        try
        {
            var vs = ffmpeg.avformat_new_stream(oc, null);
            var p = vs->codecpar;
            p->codec_type = AVMediaType.AVMEDIA_TYPE_VIDEO;
            p->codec_id = AVCodecID.AV_CODEC_ID_HAP;
            p->codec_tag = HapCodecs.Tag(codec);
            p->width = video.Width;
            p->height = video.Height;
            p->sample_aspect_ratio = video.Aspect;
            p->color_primaries = video.Primaries;
            p->color_trc = video.Transfer;
            p->color_space = video.Matrix;
            vs->time_base = video.TimeBase;
            vs->avg_frame_rate = video.Rate;
            vs->r_frame_rate = video.Rate;
            _videoIn = video.TimeBase;
            AudioWords = "no audio";
            if (audio is not null)
            {
                var id = audio->codecpar->codec_id;
                var name = ffmpeg.avcodec_get_name(id) ?? "audio";
                if (ffmpeg.avformat_query_codec(oc->oformat, id, ffmpeg.FF_COMPLIANCE_NORMAL) == 1)
                {
                    var a = ffmpeg.avformat_new_stream(oc, null);
                    FfmpegUtil.Check(ffmpeg.avcodec_parameters_copy(a->codecpar, audio->codecpar), "audio parameters");
                    a->codecpar->codec_tag = 0;
                    a->time_base = audio->time_base;
                    _audioIn = audio->time_base;
                    _audioOut = a->index;
                    AudioWords = name + " copied";
                }
                else
                {
                    AudioWords = $"the source's {name} audio does not go in a .mov without re-encoding: the version is silent";
                }
            }
            oc->pb = output.Open();
            _open = true;
            FfmpegUtil.Check(ffmpeg.avformat_write_header(oc, null), "the mov header");
            _begun = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string AudioWords { get; } = "";

    public void WriteAudio(AVPacket* packet)
    {
        if (_audioOut < 0)
        {
            ffmpeg.av_packet_unref(packet);
            return;
        }
        var to = _oc->streams[_audioOut]->time_base;
        ffmpeg.av_packet_rescale_ts(packet, _audioIn, to);
        packet->stream_index = _audioOut;
        packet->pos = -1;
        FfmpegUtil.Check(ffmpeg.av_interleaved_write_frame(_oc, packet), "an audio packet");
    }

    public void WriteVideo(ReadOnlySpan<byte> frame, long pts, long duration)
    {
        FfmpegUtil.Check(ffmpeg.av_new_packet(_pkt, frame.Length), "a video packet");
        frame.CopyTo(new Span<byte>(_pkt->data, frame.Length));
        var to = _oc->streams[0]->time_base;
        _pkt->pts = pts == ffmpeg.AV_NOPTS_VALUE ? ffmpeg.AV_NOPTS_VALUE : ffmpeg.av_rescale_q(pts, _videoIn, to);
        _pkt->dts = _pkt->pts;
        _pkt->duration = duration > 0 ? ffmpeg.av_rescale_q(duration, _videoIn, to) : 0;
        _pkt->flags |= ffmpeg.AV_PKT_FLAG_KEY;
        _pkt->stream_index = 0;
        FfmpegUtil.Check(ffmpeg.av_interleaved_write_frame(_oc, _pkt), "a video packet");
    }

    public void Finish()
    {
        // Asked for once, whatever comes of it: FFmpeg lets the muxer go with its trailer, written or failed.
        _finished = true;
        FfmpegUtil.Check(ffmpeg.av_write_trailer(_oc), "the mov trailer");
    }

    public void Dispose()
    {
        if (_pkt is not null)
        {
            var p = _pkt;
            ffmpeg.av_packet_free(&p);
            _pkt = null;
        }
        if (_oc is null)
            return;
        // A trailer ends only what a header began and no trailer has ended: FFmpeg lets the muxer go at a header that fails and at any trailer,
        // and a trailer asked of it after that takes the process with it.
        if (_begun && !_finished)
            ffmpeg.av_write_trailer(_oc);
        if (_open)
        {
            _output.Close(_oc->pb);
            _oc->pb = null;
        }
        ffmpeg.avformat_free_context(_oc);
        _oc = null;
    }
}
