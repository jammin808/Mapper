using FFmpeg.AutoGen;
using PlayMap.Core.Time;
using PlayMap.Media.Audio;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Optimise;

namespace PlayMap.Media.Export;

/// <summary>What both kinds of file say of the sound in them.</summary>
internal static unsafe class SoundTrack
{
    /// <summary>AAC begins with a frame of its own making and ends on a whole one.</summary>
    private const int AacFrame = 1024;

    /// <summary>A tenth of a second is judged at a time, without what is above some 6 kHz: what an encoder drops where nobody hears is no fault.</summary>
    private const int Block = ExportSound.Rate / 10, Together = 8;

    /// <summary>What a level may be off by: this, and a share of the louder one, twice the eighth AAC was measured to move full-scale noise by.</summary>
    private const double Floor = 0.004, Share = 0.25;

    /// <summary>Throws for a written file whose sound does not begin with its pictures, is shorter than they are, runs on past them, or is not
    /// as loud, channel by channel, as the run's own (<see cref="ExportSound"/>) at every tenth of a second.</summary>
    public static void Check(string path, string wav, long samples, Action between)
    {
        Whole(path, samples, between);
        Levels(path, wav, between);
    }

    private static void Levels(string path, string wav, Action between)
    {
        using var written = new FfmpegAudioDecoder(path);
        using var given = new FfmpegAudioDecoder(wav);
        var (a, b) = (new float[Block * ExportSound.Channels], new float[Block * ExportSound.Channels]);
        for (long at = 0; ; at++)
        {
            between();
            var read = given.Read(b);
            if (read == 0)
                return;
            a.AsSpan(written.Read(a) * ExportSound.Channels).Clear();
            for (var c = 0; c < ExportSound.Channels; c++)
            {
                var (now, was) = (Level(a, read, c), Level(b, read, c));
                if (Math.Abs(now - was) > Floor + Math.Max(now, was) * Share)
                    throw new InvalidDataException($"the written file's sound at {at / 600}:{at / 10 % 60:00} is not the sound it was given");
            }
        }
    }

    private static double Level(ReadOnlySpan<float> stereo, int frames, int channel)
    {
        double sum = 0;
        var groups = 0;
        for (var n = 0; n + 2 * Together <= frames; n += Together)
        {
            // Each two groups as one value, the samples in their middle weighing the most.
            double together = 0;
            for (var i = 0; i < Together; i++)
                together += (i + 1) * (stereo[(n + i) * ExportSound.Channels + channel] + stereo[(n + 2 * Together - 1 - i) * ExportSound.Channels + channel]);
            together /= Together * (Together + 1);
            sum += together * together;
            groups++;
        }
        return groups == 0 ? 0 : Math.Sqrt(sum / groups);
    }

    /// <summary>Only the file's index is read.</summary>
    private static void Whole(string path, long samples, Action between)
    {
        using var input = MediaInput.Open(path);
        var sound = input.BestStream(AVMediaType.AVMEDIA_TYPE_AUDIO);
        if (sound < 0)
            throw new InvalidDataException("the written file has no sound");
        input.KeepOnly(sound);
        var tb = input.Stream(sound)->time_base;
        var packet = ffmpeg.av_packet_alloc();
        try
        {
            long held = 0, first = 0;
            while (true)
            {
                between();
                var read = ffmpeg.av_read_frame(input.Format, packet);
                if (read == ffmpeg.AVERROR_EOF)
                    break;
                FfmpegUtil.Check(read, "reading the written file's sound back");
                if (packet->stream_index == sound)
                {
                    var at = ffmpeg.av_rescale_q(packet->pts, tb, new AVRational { num = 1, den = ExportSound.Rate });
                    first = held == 0 ? at : first;
                    // The first frame is AAC's own: before the pictures, and not heard.
                    if (first != (input.Stream(sound)->codecpar->codec_id == AVCodecID.AV_CODEC_ID_AAC ? -AacFrame : 0) || at != first + held)
                        throw new InvalidDataException("the written file's sound is at another instant than its pictures");
                    held += ffmpeg.av_rescale_q(packet->duration, tb, new AVRational { num = 1, den = ExportSound.Rate });
                }
                ffmpeg.av_packet_unref(packet);
            }
            if (held < samples || held > samples + 2 * AacFrame)
                throw new InvalidDataException($"the written file holds {held} samples of sound; {samples} were given");
        }
        finally
        {
            ffmpeg.av_packet_free(&packet);
        }
    }
}

/// <summary>A run's sound into a .mov as it is, each part of it as its pictures come.</summary>
internal sealed unsafe class PcmTrack : IDisposable
{
    private readonly MediaInput _input;
    private readonly int _stream;
    private AVPacket* _packet;
    private bool _ended;
    private long _atNs;

    public PcmTrack(string wav)
    {
        _input = MediaInput.Open(wav);
        _stream = _input.BestStream(AVMediaType.AVMEDIA_TYPE_AUDIO);
        _packet = ffmpeg.av_packet_alloc();
    }

    public AVStream* Stream => _input.Stream(_stream);

    public void Feed(HapMux mux, long untilNs)
    {
        while (!_ended && _atNs < untilNs)
        {
            var read = ffmpeg.av_read_frame(_input.Format, _packet);
            if (read == ffmpeg.AVERROR_EOF)
            {
                _ended = true;
                return;
            }
            FfmpegUtil.Check(read, "reading the run's sound");
            _atNs = FfmpegUtil.ToNs(_packet->pts + _packet->duration, Stream->time_base);
            mux.WriteAudio(_packet);
        }
    }

    public void Dispose()
    {
        if (_packet is not null)
        {
            var packet = _packet;
            ffmpeg.av_packet_free(&packet);
            _packet = null;
        }
        _input.Dispose();
    }
}

/// <summary>A run's sound into a .mp4 as AAC, 256 kbit/s, each part of it as its pictures come.</summary>
internal sealed unsafe class AacTrack : IDisposable
{
    public const string Words = "aac, 256 kbit/s";

    private readonly FileStream _wav;
    private readonly AVFormatContext* _out;
    private readonly byte[] _bytes;
    private AVCodecContext* _ctx;
    private AVFrame* _frame;
    private AVPacket* _packet;
    private readonly int _stream;
    private long _at;
    private bool _ended;

    /// <summary>Adds its track to a file whose header is not written yet.</summary>
    public AacTrack(AVFormatContext* into, string wav)
    {
        _out = into;
        _wav = new FileStream(wav, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
        try
        {
            _wav.Position = ExportSound.HeaderBytes;
            var codec = ffmpeg.avcodec_find_encoder(AVCodecID.AV_CODEC_ID_AAC);
            if (codec is null)
                throw new NotSupportedException("this node's FFmpeg has no AAC encoder");
            _ctx = ffmpeg.avcodec_alloc_context3(codec);
            _ctx->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_FLTP;
            _ctx->sample_rate = ExportSound.Rate;
            _ctx->bit_rate = 256_000;
            _ctx->time_base = new AVRational { num = 1, den = ExportSound.Rate };
            ffmpeg.av_channel_layout_default(&_ctx->ch_layout, ExportSound.Channels);
            _ctx->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
            FfmpegUtil.Check(ffmpeg.avcodec_open2(_ctx, codec, null), "the AAC encoder");
            _bytes = new byte[_ctx->frame_size * ExportSound.FrameBytes];
            _packet = ffmpeg.av_packet_alloc();
            _frame = ffmpeg.av_frame_alloc();
            var stream = ffmpeg.avformat_new_stream(into, null);
            FfmpegUtil.Check(ffmpeg.avcodec_parameters_from_context(stream->codecpar, _ctx), "the sound track");
            stream->time_base = _ctx->time_base;
            _stream = stream->index;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>The sound up to an instant; all that is left with <see cref="long.MaxValue"/>.</summary>
    public void Feed(long untilNs)
    {
        while (!_ended && FfmpegUtil.ToNs(_at, _ctx->time_base) < untilNs)
        {
            var samples = _wav.ReadAtLeast(_bytes, _bytes.Length, throwOnEndOfStream: false) / ExportSound.FrameBytes;
            _ended = samples < _ctx->frame_size;
            if (samples > 0)
                Send(samples);
            if (_ended)
                FfmpegUtil.Check(ffmpeg.avcodec_send_frame(_ctx, null), "the AAC encoder");
            Drain();
        }
    }

    private void Send(int samples)
    {
        _frame->format = (int)_ctx->sample_fmt;
        _frame->sample_rate = _ctx->sample_rate;
        _frame->nb_samples = samples;
        FfmpegUtil.Check(ffmpeg.av_channel_layout_copy(&_frame->ch_layout, &_ctx->ch_layout), "the sound's channels");
        FfmpegUtil.Check(ffmpeg.av_frame_get_buffer(_frame, 0), "the sound's memory");
        for (uint c = 0; c < ExportSound.Channels; c++)
        {
            var plane = (float*)_frame->data[c];
            for (var i = 0; i < samples; i++)
            {
                var b = i * ExportSound.FrameBytes + (int)c * 3;
                plane[i] = (_bytes[b] | _bytes[b + 1] << 8 | (sbyte)_bytes[b + 2] << 16) / 8_388_608f;
            }
        }
        _frame->pts = _at;
        _at += samples;
        var sent = ffmpeg.avcodec_send_frame(_ctx, _frame);
        ffmpeg.av_frame_unref(_frame);
        FfmpegUtil.Check(sent, "the AAC encoder");
    }

    private void Drain()
    {
        while (true)
        {
            var got = ffmpeg.avcodec_receive_packet(_ctx, _packet);
            if (got == FfmpegUtil.ErrorAgain || got == ffmpeg.AVERROR_EOF)
                return;
            FfmpegUtil.Check(got, "the AAC encoder");
            ffmpeg.av_packet_rescale_ts(_packet, _ctx->time_base, _out->streams[_stream]->time_base);
            _packet->stream_index = _stream;
            FfmpegUtil.Check(ffmpeg.av_interleaved_write_frame(_out, _packet), "a sound packet");
        }
    }

    public void Dispose()
    {
        if (_ctx is not null)
        {
            var ctx = _ctx;
            ffmpeg.avcodec_free_context(&ctx);
            _ctx = null;
        }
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
        _wav.Dispose();
    }
}
