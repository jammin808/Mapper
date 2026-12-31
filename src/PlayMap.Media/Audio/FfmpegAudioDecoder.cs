using System.Globalization;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using PlayMap.Core.Model;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Media.Audio;

/// <summary>Where a file's sound lies on its item's media time, for everything that reads it: the air, an export and what is said of either.
/// </summary>
internal static unsafe class SoundPlace
{
    /// <summary>How long before a place a packed sound's reading begins: a decoder set down in a file's middle needs a few packets to give what
    /// one that came from its start gives (a tenth of a second is the longest a codec here asks for, Opus's 80 ms).</summary>
    public const long RunInNs = 100_000_000;

    /// <summary>Whether a codec's packets need those before them.</summary>
    public static bool RunsIn(AVCodecID codec)
    {
        var known = ffmpeg.avcodec_descriptor_get(codec);
        return known is null || (known->props & ffmpeg.AV_CODEC_PROP_LOSSLESS) == 0;
    }

    /// <summary>Media time 0 in the file's own time: its picture's first instant, as the picture counts it, else the sound's own.</summary>
    /// <param name="video">The file's picture (<see cref="MediaInput.BestStream"/>, which passes over a cover), or below 0.</param>
    public static long ZeroNs(MediaInput input, int video, int audio)
    {
        var stream = video >= 0 ? video : audio;
        return FfmpegUtil.ToNs(input.StartTs(stream), input.Stream(stream)->time_base);
    }

    /// <summary>The media time the sound ends at by the file's own word; 0 where it has none.</summary>
    public static long EndNs(MediaInput input, int video, int audio)
    {
        var zero = ZeroNs(input, video, audio);
        var s = input.Stream(audio);
        if (s->duration > 0 && s->duration != ffmpeg.AV_NOPTS_VALUE)
            return Math.Max(0, FfmpegUtil.ToNs(input.StartTs(audio), s->time_base) - zero + FfmpegUtil.DurationNs(s->duration, s->time_base));
        // The whole file's length runs from the first of its streams' instants.
        var length = input.DurationNs(audio);
        var start = input.Format->start_time;
        return length == 0 || video < 0 || start == ffmpeg.AV_NOPTS_VALUE ? length : Math.Max(0, start * 1000 + length - zero);
    }

    /// <summary>The media time the sound ends at where the file states that sound's own length; else 0. One worked out from its bytes or its
    /// last times is no statement, and of the films only MOV and MP4 state a length for each of their tracks: the length another gives a film's
    /// sound may be its picture's.</summary>
    public static long StatedEndNs(MediaInput input, int video, int audio)
    {
        var fmt = input.Format;
        var s = input.Stream(audio);
        if (fmt->duration_estimation_method != AVDurationEstimationMethod.AVFMT_DURATION_FROM_STREAM)
            return 0;
        var counted = s->duration > 0 && s->duration != ffmpeg.AV_NOPTS_VALUE;
        var own = video < 0 ? counted || fmt->nb_streams == 1 : counted && input.ContainerName.StartsWith("mov", StringComparison.Ordinal);
        return own ? EndNs(input, video, audio) : 0;
    }

    /// <summary>What stopped <c>av_read_frame</c> answering <paramref name="read"/>: 0 for the file's end. A read that failed under the
    /// demuxer may come back as an end, with the failure left on the file it reads from.</summary>
    public static int ReadError(MediaInput input, int read)
    {
        var from = input.Format->pb;
        return read != ffmpeg.AVERROR_EOF ? read : from is not null && from->error < 0 && from->error != ffmpeg.AVERROR_EOF ? from->error : 0;
    }

    /// <summary>A place in a file for a person: minutes and seconds.</summary>
    public static string At(long ns) => string.Create(CultureInfo.InvariantCulture, $"{ns / 60_000_000_000}:{ns / 1_000_000_000 % 60:00}");

    /// <summary>Moves to the last packet at or before a time, or to the first one where none is: a read never goes on from where it stood.</summary>
    public static void Seek(MediaInput input, int stream, long ts)
    {
        var fmt = input.Format;
        if (fmt->pb is not null)
        {
            // What failed before is no failure of the reading that begins here. A connection that dropped is made again only by a seek away
            // from where it stands.
            var failed = fmt->pb->error < 0 && fmt->pb->error != ffmpeg.AVERROR_EOF;
            (fmt->pb->error, fmt->pb->eof_reached) = (0, 0);
            if (failed)
                ffmpeg.avio_seek(fmt->pb, 0, 0);
        }
        if (ffmpeg.avformat_seek_file(fmt, stream, long.MinValue, ts, ts, 0) >= 0
            || ffmpeg.av_seek_frame(fmt, stream, ts, ffmpeg.AVSEEK_FLAG_BACKWARD) >= 0
            || ffmpeg.avformat_seek_file(fmt, stream, long.MinValue, ts, long.MaxValue, 0) >= 0)
            return;
        ffmpeg.av_seek_frame(fmt, -1, 0, ffmpeg.AVSEEK_FLAG_BYTE);
    }
}

/// <summary>A file's sound as interleaved float32 stereo at 48 kHz: demuxed, decoded and resampled
/// (swresample), read in blocks of any size. Media time begins with the file's picture (<see cref="SoundPlace"/>):
/// what sounds before it is not heard, and where the sound begins after it, or has a hole, silence of the real
/// length is, counted and never stored. What overlaps is passed by. <see cref="PositionNs"/> is the media time of the next sample <see cref="Read"/> returns,
/// counted in output samples, so it advances exactly with what is read. <see cref="Seek"/> is sample-exact: back to
/// a packet before the target, decode, and pass by what lies before it. Owned by one thread at a time.</summary>
public sealed unsafe class FfmpegAudioDecoder : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    /// <summary>How far a frame's time may be from where the sound before it ended without anything being done, in samples: 10 ms. A container
    /// that writes milliseconds was measured to put a frame up to 1 ms from its place, at 44.1 kHz too, and moving the sound for that would
    /// tick at every frame; one lost packet is 20 ms or more in every common codec, and smaller losses add up to this and are moved then.</summary>
    internal const int Tolerance = SampleRate / 100;

    /// <summary>What two frames running may differ by in a file whose times only run slow or fast, above a millisecond's rounding both ways:
    /// 3 ms, in samples. The sound is eased onto such times; at a larger step something is missing, or doubled.</summary>
    private const int Step = SampleRate * 3 / 1000;

    /// <summary>Sound is eased onto its file's times by one sample in so many (0.2 %, less than the 0.5 % the output steers a device's clock
    /// by), and moved there at once when it is twice the tolerance off.</summary>
    private const int EaseShare = 500;

    /// <summary>A time that goes back further than this, a second, is no overlap: the file's times began again, as in two recordings joined, and
    /// the sound goes on from where it is.</summary>
    private const int Restart = SampleRate;

    /// <summary>How much of a file's stated length may be missing at its end without a word: an encoder rounds it, and leaves a packet off.</summary>
    private const long ShortNs = 250_000_000;

    private readonly MediaInput _input;
    private readonly StreamDecoder _decoder;
    private readonly int _stream;
    private readonly AVRational _tb;
    private readonly long _firstTs;
    private readonly long _zeroNs;
    private readonly bool _runsIn;
    private readonly long _statedEndNs;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private AVFrame* _ahead;
    private SwrContext* _swr;
    private AVChannelLayout* _swrInLayout;
    private int _swrInRate;
    private AVSampleFormat _swrInFormat = AVSampleFormat.AV_SAMPLE_FMT_NONE;

    private float* _fifo;       // what one frame gave: filled only when it is empty
    private int _fifoCapacity;  // frames
    private int _fifoStart;     // frames
    private int _fifoCount;     // frames
    private long _silence;      // frames of silence owed after the FIFO's
    private long _headSample;   // the place of the next sample read: the FIFO's first
    private long _nextSample;   // the place of the next sample the resampler gives
    private bool _placed;       // a frame since the open or the seek has said where the output stands
    private bool _held;         // _frame waits for what is before it to be read
    private bool _aheadHeld;    // _ahead is the frame after _frame, decoded to see whether it bears its time out
    private long _off;          // how far the last frame's time was from its place
    private long _shift;        // what the file's times are behind the sound's place since they began again
    private long _easedTo;      // the place an easing ends at
    private bool _eased;        // the resampler has been stretched: it holds samples back at 48 kHz too
    private long _readToNs;     // where what was read of the file ends, on its own times; the place asked for before anything is
    private bool _readAny;      // a packet was read since the open or the seek
    private bool _heardSince;   // samples were given since a seek
    private volatile string _problem = "";
    private bool _draining;
    private bool _flushed;
    private bool _disposed;

    /// <summary>Opens the file's best audio stream; throws <see cref="MediaOpenException"/> (no audio stream,
    /// decoder not available) or <see cref="FfmpegUnavailableException"/>.</summary>
    public FfmpegAudioDecoder(string path)
    {
        Path = path;
        _input = MediaInput.Open(path);
        try
        {
            _stream = _input.BestStream(AVMediaType.AVMEDIA_TYPE_AUDIO);
            var video = _input.BestStream(AVMediaType.AVMEDIA_TYPE_VIDEO);
            Info = MediaInfoReader.Read(_input, video, _stream, path);
            if (_stream < 0)
                throw new MediaOpenException(MediaProblem.NoStream, "no audio stream in " + System.IO.Path.GetFileName(path));
            _input.KeepOnly(_stream);
            var s = _input.Stream(_stream);
            _tb = s->time_base;
            _firstTs = _input.StartTs(_stream);
            _zeroNs = SoundPlace.ZeroNs(_input, video, _stream);
            DurationNs = SoundPlace.EndNs(_input, video, _stream);
            _statedEndNs = SoundPlace.StatedEndNs(_input, video, _stream);
            _runsIn = SoundPlace.RunsIn(s->codecpar->codec_id);
            _decoder = StreamDecoder.Open(s, DecoderOptions.Default);
            _packet = ffmpeg.av_packet_alloc();
            _frame = ffmpeg.av_frame_alloc();
            _ahead = ffmpeg.av_frame_alloc();
            _swrInLayout = (AVChannelLayout*)NativeMemory.AllocZeroed((nuint)sizeof(AVChannelLayout));
            Grow(SampleRate / 4);
        }
        catch
        {
            _decoder?.Dispose();
            _input.Dispose();
            throw;
        }
    }

    public string Path { get; }

    public MediaInfo Info { get; }

    /// <summary>The media time the sound ends at, as the file says; 0 when it does not.</summary>
    public long DurationNs { get; }

    public string Codec => _decoder.Name;

    /// <summary>Why the sound stopped before its end, in words for a person, without the file's folder; "" while it reads. A seek that hears the
    /// file again takes it back. Read from any thread.</summary>
    public string Problem => _problem;

    /// <summary>The media time of the next sample <see cref="Read"/> returns.</summary>
    public long PositionNs => SampleToNs(_headSample);

    /// <summary>Output samples (stereo frames) read since open or the last seek, plus the seek target.</summary>
    public long PositionSamples => _headSample;

    /// <summary>True when every sample has been read.</summary>
    public bool EndOfStream => _flushed && _fifoCount == 0 && _silence == 0;

    /// <summary>The frames decoded since open: the work the reads and skips did; a seek decodes nothing until the next read, and silence
    /// costs none.</summary>
    internal long FramesDecoded { get; private set; }

    /// <summary>The frames there is room for in what is held of the sound.</summary>
    internal int Room => _fifoCapacity;

    public static long SampleToNs(long sample) => (long)Math.Round(sample * 1e9 / SampleRate);

    public static long NsToSample(long ns) => (long)Math.Round(ns * (SampleRate / 1e9));

    /// <summary>Fills the span with interleaved stereo frames; returns the frames written (fewer only at the
    /// end).</summary>
    public int Read(Span<float> interleaved)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var want = interleaved.Length / Channels;
        var done = 0;
        while (done < want)
        {
            var into = interleaved.Slice(done * Channels, (want - done) * Channels);
            if (_fifoCount > 0)
            {
                var n = Math.Min(want - done, _fifoCount);
                new ReadOnlySpan<float>(_fifo + (nint)_fifoStart * Channels, n * Channels).CopyTo(into);
                done += Consume(n);
            }
            else if (_silence > 0)
            {
                var n = (int)Math.Min(want - done, _silence);
                into[..(n * Channels)].Clear();
                done += PassSilence(n);
            }
            else if (!Produce())
            {
                break;
            }
        }
        return done;
    }

    /// <summary>Discards frames (the null output's consumption, a resync's skip); returns the frames skipped. Silence is passed by at once,
    /// however long it is.</summary>
    public long Skip(long frames)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        long done = 0;
        while (done < frames)
        {
            if (_fifoCount > 0)
                done += Consume((int)Math.Min(frames - done, _fifoCount));
            else if (_silence > 0)
                done += PassSilence(Math.Min(frames - done, _silence));
            else if (!Produce())
                break;
        }
        return done;
    }

    /// <summary>Moves to a media time, sample-exact.</summary>
    public void Seek(long mediaNs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var target = Math.Max(0, NsToSample(mediaNs));
        var from = SampleToNs(target) + _zeroNs - (_runsIn ? SoundPlace.RunInNs : 0);
        SoundPlace.Seek(_input, _stream, Math.Max(_firstTs, FfmpegUtil.FromNs(from, _tb)));
        ffmpeg.avcodec_flush_buffers(_decoder.Context);
        FreeResampler();
        ffmpeg.av_frame_unref(_frame);
        ffmpeg.av_frame_unref(_ahead);
        _held = false;
        _aheadHeld = false;
        _placed = false;
        _shift = 0;
        _fifoStart = 0;
        _fifoCount = 0;
        _silence = 0;
        _headSample = target;
        _readToNs = SampleToNs(target);
        _readAny = false;
        _heardSince = false;
        _draining = false;
        _flushed = false;
    }

    // One turn towards the next sample, asked once everything before it is read: the samples of a frame, or the silence before them. False
    // at the end.
    private bool Produce()
    {
        if (_flushed)
            return false;
        if (!_held)
        {
            if (!Next(_frame))
            {
                FlushResampler();
                _flushed = true;
                return _fifoCount > 0;
            }
            _held = true;
            Place(_frame);
            _silence = Math.Max(0, _nextSample - _headSample - _fifoCount);
            if (_fifoCount > 0 || _silence > 0)
                return true;
        }
        Convert(_frame);
        ffmpeg.av_frame_unref(_frame);
        _held = false;
        return true;
    }

    // The next frame, the one looked ahead at first; false at the end.
    private bool Next(AVFrame* frame)
    {
        if (!_aheadHeld)
            return Decode(frame);
        ffmpeg.av_frame_move_ref(frame, _ahead);
        _aheadHeld = false;
        return true;
    }

    // The stream's next decoded frame; false at its end.
    private bool Decode(AVFrame* frame)
    {
        while (true)
        {
            var r = ffmpeg.avcodec_receive_frame(_decoder.Context, frame);
            if (r == 0)
                return true;
            if (r == ffmpeg.AVERROR_EOF || (r != FfmpegUtil.ErrorAgain && _draining))
                return false;
            if (r != FfmpegUtil.ErrorAgain)
                continue; // A broken frame: the decoder recovers at the next packet.
            r = ffmpeg.av_read_frame(_input.Format, _packet);
            if (r < 0)
            {
                Judge(SoundPlace.ReadError(_input, r));
                ffmpeg.avcodec_send_packet(_decoder.Context, null);
                _draining = true;
                continue;
            }
            if (_packet->stream_index == _stream)
            {
                Note(_packet);
                ffmpeg.avcodec_send_packet(_decoder.Context, _packet);
            }
            ffmpeg.av_packet_unref(_packet);
        }
    }

    // How far the file has been read, by its own times.
    private void Note(AVPacket* packet)
    {
        var ts = packet->pts != ffmpeg.AV_NOPTS_VALUE ? packet->pts : packet->dts;
        var ends = (ts != ffmpeg.AV_NOPTS_VALUE ? FfmpegUtil.ToNs(ts, _tb) - _zeroNs : _readToNs) + FfmpegUtil.DurationNs(packet->duration, _tb);
        _readToNs = _readAny ? Math.Max(_readToNs, ends) : ends;
        _readAny = true;
    }

    // The reading ended: at the file's end, or because it cannot be read further. The output asks for the same place many times a second then:
    // what was said stands until something is heard again.
    private void Judge(int error)
    {
        var cut = _readToNs < _statedEndNs - ShortNs;
        if (_problem.Length > 0 && !_heardSince && (error < 0 || cut || !_readAny))
            return;
        var name = System.IO.Path.GetFileName(Path);
        var at = SoundPlace.At(Math.Max(0, _readToNs));
        _problem = error < 0 ? $"{name}'s sound cannot be read from {at} on ({FfmpegUtil.ErrorText(error)}): check the file, and the drive or network it is on"
            : cut ? $"{name}'s sound cannot be read from {at} on: the file is cut short, copy it again"
            : "";
    }

    // Where the frame's first sample goes: the first one since the open or a seek at its own time, each after it where the one before ended.
    // A time further than the tolerance from there moves it, if the next frame bears it out: one time astray moves nothing.
    private void Place(AVFrame* frame)
    {
        var ts = Time(frame);
        if (!_placed)
        {
            _placed = true;
            _off = 0;
            _nextSample = ts != ffmpeg.AV_NOPTS_VALUE ? PlaceOf(ts) : Peek(out var after) ? after - Length(frame) : _headSample;
            return;
        }
        if (ts == ffmpeg.AV_NOPTS_VALUE)
            return;
        var place = PlaceOf(ts);
        var ended = _nextSample + (_swr is null ? 0 : ffmpeg.swr_get_delay(_swr, SampleRate));
        var off = place - ended;
        var slowly = Math.Abs(off - _off) < Step && Math.Abs(off) < 2 * Tolerance;
        _off = off;
        if (Math.Abs(off) <= Tolerance || (slowly && _nextSample < _easedTo)
            || (Peek(out var next) && Math.Abs(next - ended - Length(frame)) <= Tolerance))
            return;
        if (off < -Restart)
        {
            _shift -= off;
        }
        else if (slowly)
        {
            Ease(off);
            return;
        }
        else
        {
            EndRun();
            _nextSample = place;
        }
        _off = 0;
    }

    // The place of the frame after this one; false where there is none, or none that says its time.
    private bool Peek(out long place)
    {
        place = 0;
        if (!_aheadHeld)
            _aheadHeld = Decode(_ahead);
        if (!_aheadHeld)
            return false;
        var ts = Time(_ahead);
        if (ts == ffmpeg.AV_NOPTS_VALUE)
            return false;
        place = PlaceOf(ts);
        return true;
    }

    // Stretches (or, below 0, tightens) what follows by so many samples, too slowly to be heard.
    private void Ease(long samples)
    {
        var over = Math.Abs(samples) * EaseShare;
        if (_swr is null || ffmpeg.swr_set_compensation(_swr, (int)samples, (int)over) < 0)
            return;
        _easedTo = _nextSample + over;
        _eased = true;
    }

    // The sound up to here ends: what the resampler holds back of it is given, and what follows begins anew.
    private void EndRun()
    {
        if (_swrInRate == SampleRate && !_eased)
            return;
        FlushResampler();
        FreeResampler();
    }

    private static long Length(AVFrame* frame) => frame->sample_rate > 0 ? (long)Math.Round(frame->nb_samples * (double)SampleRate / frame->sample_rate) : 0;

    private static long Time(AVFrame* frame) => frame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE ? frame->best_effort_timestamp : frame->pts;

    private long PlaceOf(long ts) => NsToSample(FfmpegUtil.ToNs(ts, _tb) - _zeroNs) + _shift;

    private void Convert(AVFrame* frame)
    {
        EnsureResampler(frame);
        var most = ffmpeg.swr_get_out_samples(_swr, frame->nb_samples);
        if (most <= 0)
            return;
        Grow(most);
        var dst = (byte*)_fifo;
        Keep(ffmpeg.swr_convert(_swr, &dst, most, frame->extended_data, frame->nb_samples));
    }

    private void FlushResampler()
    {
        if (_swr is null)
            return;
        var most = ffmpeg.swr_get_out_samples(_swr, 0);
        if (most <= 0)
            return;
        Grow(most);
        var dst = (byte*)_fifo;
        Keep(ffmpeg.swr_convert(_swr, &dst, most, null, 0));
    }

    // The samples just given into the empty FIFO: those behind the next one to be read (before a seek's target, or the picture) are passed by.
    private void Keep(int got)
    {
        if (got <= 0)
            return;
        var behind = (int)Math.Clamp(_headSample - _nextSample, 0, got);
        _fifoStart = behind;
        _fifoCount = got - behind;
        _nextSample += got;
        FramesDecoded += got;
        if (_fifoCount == 0 || _heardSince)
            return;
        _heardSince = true;
        if (!_draining && _problem.Length > 0)
            _problem = "";
    }

    private void EnsureResampler(AVFrame* frame)
    {
        var format = (AVSampleFormat)frame->format;
        var layout = frame->ch_layout;
        if (layout.nb_channels == 0)
            layout = _decoder.Context->ch_layout;
        if (_swr is not null && format == _swrInFormat && frame->sample_rate == _swrInRate && SameLayout(layout))
            return;
        FreeResampler();
        AVChannelLayout stereo;
        ffmpeg.av_channel_layout_default(&stereo, Channels);
        SwrContext* swr = null;
        var r = ffmpeg.swr_alloc_set_opts2(&swr, &stereo, AVSampleFormat.AV_SAMPLE_FMT_FLT, SampleRate, &layout, format, frame->sample_rate, 0, null);
        if (r < 0 || ffmpeg.swr_init(swr) < 0)
        {
            ffmpeg.swr_free(&swr);
            throw new FfmpegException("audio resampler", r < 0 ? r : ffmpeg.AVERROR_EXTERNAL);
        }
        _swr = swr;
        _swrInFormat = format;
        _swrInRate = frame->sample_rate;
        ffmpeg.av_channel_layout_uninit(_swrInLayout);
        ffmpeg.av_channel_layout_copy(_swrInLayout, &layout);
    }

    private bool SameLayout(AVChannelLayout layout) => ffmpeg.av_channel_layout_compare(_swrInLayout, &layout) == 0;

    private void FreeResampler()
    {
        if (_swr is null)
            return;
        var swr = _swr;
        ffmpeg.swr_free(&swr);
        _swr = null;
        _eased = false;
        _easedTo = 0;
    }

    private int Consume(int n)
    {
        _fifoStart += n;
        _fifoCount -= n;
        _headSample += n;
        return n;
    }

    private int PassSilence(long n)
    {
        _silence -= n;
        _headSample += n;
        return (int)n;
    }

    // Room for a frame's samples in the empty FIFO.
    private void Grow(int frames)
    {
        if (frames <= _fifoCapacity)
            return;
        NativeMemory.Free(_fifo);
        _fifo = null;
        _fifoCapacity = 0;
        _fifo = (float*)NativeMemory.Alloc((nuint)frames * Channels * sizeof(float));
        _fifoCapacity = frames;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        FreeResampler();
        if (_swrInLayout is not null)
        {
            ffmpeg.av_channel_layout_uninit(_swrInLayout);
            NativeMemory.Free(_swrInLayout);
            _swrInLayout = null;
        }
        if (_frame is not null)
        {
            var f = _frame;
            ffmpeg.av_frame_free(&f);
            _frame = null;
        }
        if (_ahead is not null)
        {
            var f = _ahead;
            ffmpeg.av_frame_free(&f);
            _ahead = null;
        }
        if (_packet is not null)
        {
            var p = _packet;
            ffmpeg.av_packet_free(&p);
            _packet = null;
        }
        _decoder.Dispose();
        _input.Dispose();
        if (_fifo is not null)
        {
            NativeMemory.Free(_fifo);
            _fifo = null;
        }
    }
}
