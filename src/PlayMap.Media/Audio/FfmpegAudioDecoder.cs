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

    /// <summary>Whether a file's packets have times of their own, by which a hole can be told. Every other container's are counted by FFmpeg from
    /// blocks or a bit rate, for many a packed sound wrong (AVI, WAV with WMA in it, a bare AC-3 or DTS).</summary>
    public static bool Timed(MediaInput input) =>
        input.ContainerName is "matroska,webm" or "mov,mp4,m4a,3gp,3g2,mj2" or "mpegts" or "mpeg" or "flv" or "ogg" or "asf" or "nut";

    /// <summary>How a file's sound is decoded, for all that read it: on one thread. FFmpeg's frame threads give nothing for a good packet beside one
    /// that a trimmed film's edit list leaves out.</summary>
    public static readonly DecoderOptions Decoding = new() { AllowHardware = false, Threads = 1 };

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
        // A WAV's length is its bytes', and the times of a packed sound in one are counted wrong: it cannot be told from a whole one.
        if (fmt->duration_estimation_method != AVDurationEstimationMethod.AVFMT_DURATION_FROM_STREAM || input.ContainerName is "wav" or "w64")
            return 0;
        var counted = s->duration > 0 && s->duration != ffmpeg.AV_NOPTS_VALUE;
        var own = video < 0 ? counted || fmt->nb_streams == 1 : counted && input.ContainerName.StartsWith("mov", StringComparison.Ordinal);
        if (!own)
            return 0;
        var end = EndNs(input, video, audio);
        // Where an edit list begins with nothing, the length has more in it than is played: no sound is said to be past the index's last packet.
        var packets = s->nb_frames > 0 ? ffmpeg.avformat_index_get_entries_count(s) : 0;
        return packets == 0 ? end
            : Math.Min(end, FfmpegUtil.ToNs(ffmpeg.avformat_index_get_entry(s, packets - 1)->timestamp, s->time_base) - ZeroNs(input, video, audio));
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
            // from where it stands; not to the file's first byte, after which the MOV reader finds nothing more.
            var failed = fmt->pb->error < 0 && fmt->pb->error != ffmpeg.AVERROR_EOF;
            (fmt->pb->error, fmt->pb->eof_reached) = (0, 0);
            if (failed)
                ffmpeg.avio_seek(fmt->pb, 1, 0);
        }
        if (ffmpeg.avformat_seek_file(fmt, stream, long.MinValue, ts, ts, 0) >= 0
            || ffmpeg.av_seek_frame(fmt, stream, ts, ffmpeg.AVSEEK_FLAG_BACKWARD) >= 0
            || ffmpeg.avformat_seek_file(fmt, stream, long.MinValue, ts, long.MaxValue, 0) >= 0)
            return;
        ffmpeg.av_seek_frame(fmt, -1, 0, ffmpeg.AVSEEK_FLAG_BYTE);
    }
}

/// <summary>A file's sound as interleaved float32 stereo at 48 kHz: demuxed, decoded and resampled (swresample), read in blocks of any size.
/// Media time begins with the file's picture (<see cref="SoundPlace"/>): what sounds before it is not heard, and where the sound begins after it, or
/// has a hole, silence of the real length is, counted and never stored. What overlaps is passed by. <see cref="PositionNs"/> is the media time of the
/// next sample <see cref="Read"/> returns, counted in output samples, so it advances exactly with what is read. <see cref="Seek"/> is sample-exact:
/// back to a packet before the target, decode, and pass by what lies before it. Owned by one thread at a time.</summary>
public sealed unsafe class FfmpegAudioDecoder : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    /// <summary>How far a frame's time may be from where the sound before it ended without anything being done, in samples: 10 ms. A container
    /// that writes milliseconds was measured to put a frame up to 1 ms from its place, at 44.1 kHz too.</summary>
    internal const int Tolerance = SampleRate / 100;

    /// <summary>What moves the sound at once: a tenth of a second that lasts, and nothing else does. Under that nothing is cut and nothing is put in:
    /// the times of sound healthy files were measured to swing by up to 80 ms round where it belongs (Vorbis from other muxers, WMA, and
    /// recordings stamped as their packets came in).</summary>
    internal const int Jump = SampleRate / 10;

    /// <summary>How long a distance is weighed: what lasts of it is the least the times are off by over a second, on one side. One damaged field
    /// makes the times of several frames wrong together, less than a second of them in a transport stream; a hole's length lasts.
    /// A small distance is weighed over the second behind, and eased away; one of <see cref="Jump"/> or more over the second to come.</summary>
    private const int Window = SampleRate;

    /// <summary>The most frames that are decoded ahead to weigh a distance.</summary>
    private const int MostAhead = 512;

    /// <summary>The most a second is stretched or tightened by, in samples: 0.4 %, less than the 0.5 % the output steers a device's clock by.</summary>
    private const int EaseMost = Window / 250;

    /// <summary>A time that goes back further than this, a second, or to the file's first, is no overlap: the file's times began again, as in two
    /// recordings joined, and the sound goes on from where it is. One this far past the end the file states is no hole but wrong, unless the
    /// sound itself is past that end: the length of recordings joined is one part's.</summary>
    private const int Restart = SampleRate;

    /// <summary>How many times over a read that says "again" is made again: a damaged stretch of a transport stream says so every 64 KB.</summary>
    private const int Agains = 1000;

    /// <summary>How much of a file's stated length may be missing at its end without a word: an encoder rounds it, and leaves a packet off.</summary>
    private const long ShortNs = 250_000_000;

    private readonly MediaInput _input;
    private readonly StreamDecoder _decoder;
    private readonly int _stream;
    private readonly AVRational _tb;
    private readonly long _firstTs;
    private readonly long _zeroNs;
    private readonly bool _runsIn;
    private readonly bool _timed;
    private readonly long _statedEndNs;
    private readonly bool _ownLength;
    private readonly long _beyond; // no sound of the file's is from this sample on
    private readonly AVFrame*[] _ahead = new AVFrame*[MostAhead]; // the frames after _frame, in a ring, decoded to weigh its time
    private int _aheadFirst;
    private int _aheadCount;
    private AVPacket* _packet;
    private AVFrame* _frame;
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
    private long _off;          // the least a frame's time has been from its place while it was off to one side
    private long _offFor;       // how long it has been, in this second
    private bool _easing;       // the second before was eased: what is left of the distance is too, to nothing
    private long _shift;        // what the file's times are behind the sound's place since they began again
    private long _moved;        // how far off the times were when they last left their line
    private long _leftAt;       // where the sound stood then
    private long _leftShift;    // and what _shift was
    private bool _astray;       // the frame before this one was a jump off, and was not believed
    private bool _eased;        // the resampler has been stretched: it holds samples back at 48 kHz too
    private long _readToNs;     // where what was read of the file ends, on its own times; the place asked for before anything is
    private long _packetNs, _packetLongNs; // the packet read last: its time and its length
    private bool _readAny;      // a packet was read since the open or the seek
    private long _beganNs;      // the first one's time
    private bool _heardSince;   // samples were given since a seek
    private long _askedNs;      // the last seek's target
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
            HasPicture = video >= 0;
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
            _ownLength = _input.ContainerName.StartsWith("mov", StringComparison.Ordinal);
            // A length worked out from the file's bytes holds nothing against a hole.
            _beyond = DurationNs > 0 && _input.Format->duration_estimation_method != AVDurationEstimationMethod.AVFMT_DURATION_FROM_BITRATE
                ? NsToSample(DurationNs) + Restart : long.MaxValue;
            _runsIn = SoundPlace.RunsIn(s->codecpar->codec_id);
            _timed = SoundPlace.Timed(_input);
            _decoder = StreamDecoder.Open(s, SoundPlace.Decoding);
            _packet = ffmpeg.av_packet_alloc();
            _frame = ffmpeg.av_frame_alloc();
            // Opus is decoded at 48 kHz whatever was coded, but where a WebM's sound begins FFmpeg counts at the rate of what was: a sound alone may
            // begin earlier than it says.
            if (video < 0 && s->codecpar->codec_id == AVCodecID.AV_CODEC_ID_OPUS && Peek(out var first))
                _zeroNs += Math.Min(0, SampleToNs(first));
            // Where times are only counted, a file's sound begins with its first packet, also where a coder gives nothing for that one. What a file
            // says to leave out of its beginning is no such delay: its stream begins after its first packet then.
            else if (!_timed && Peek(out first) && _beganNs == FfmpegUtil.ToNs(_firstTs, _tb) - _zeroNs)
                _zeroNs += SampleToNs(first) - _beganNs;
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

    /// <summary>Whether its file has a picture it is to be beside.</summary>
    internal bool HasPicture { get; }

    /// <summary>The longest silence read since the last seek, from its target on, that has sound of the file before it, in samples: from where, and
    /// to where. None: 0 to 0.</summary>
    internal (long From, long Until) Hole { get; private set; }

    /// <summary>How much was read since the last seek, from its target on, that would not decode, and where the first of it is.</summary>
    internal (long Ns, long FromNs) Broken { get; private set; }

    /// <summary>How long before media time 0 the sound begins: that much of it is not heard.</summary>
    internal long BeforeNs => Math.Max(0, _zeroNs - FfmpegUtil.ToNs(_firstTs, _tb));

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
                PassSilence(n);
                done += n;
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
        // A packed sound's first packet may lie before the first time the file states: what it gives there is passed by.
        SoundPlace.Seek(_input, _stream, FfmpegUtil.FromNs(SampleToNs(target) + _zeroNs - (_runsIn ? SoundPlace.RunInNs : 0), _tb));
        ffmpeg.avcodec_flush_buffers(_decoder.Context);
        FreeResampler();
        ffmpeg.av_frame_unref(_frame);
        for (; _aheadCount > 0; _aheadCount--)
            ffmpeg.av_frame_unref(Ahead(_aheadCount - 1));
        _held = false;
        _placed = false;
        _offFor = 0;
        _easing = false;
        _shift = 0;
        _moved = 0;
        _astray = false;
        _fifoStart = 0;
        _fifoCount = 0;
        _silence = 0;
        _headSample = target;
        _askedNs = SampleToNs(target);
        _readToNs = _askedNs;
        _readAny = false;
        _heardSince = false;
        Hole = default;
        Broken = default;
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
            var sounded = _placed;
            Place(_frame);
            var heard = _headSample + _fifoCount;
            _silence = Math.Max(0, _nextSample - heard);
            if (_silence > Hole.Until - Hole.From && (sounded || heard > PlaceOf(_firstTs)))
                Hole = (heard, _nextSample);
            if (_fifoCount > 0 || _silence > 0)
                return true;
        }
        Convert(_frame);
        ffmpeg.av_frame_unref(_frame);
        _held = false;
        return true;
    }

    // The next frame, those decoded ahead first; false at the end.
    private bool Next(AVFrame* frame)
    {
        if (_aheadCount == 0)
            return Decode(frame);
        ffmpeg.av_frame_move_ref(frame, Ahead(0));
        _aheadFirst = (_aheadFirst + 1) % MostAhead;
        _aheadCount--;
        return true;
    }

    private AVFrame* Ahead(int n) => _ahead[(_aheadFirst + n) % MostAhead];

    // Whether there is an n-th frame after this one, decoded if it was not yet; none is passed over.
    private bool HasAhead(int n)
    {
        if (n < _aheadCount)
            return true;
        if (n >= MostAhead)
            return false;
        ref var frame = ref _ahead[(_aheadFirst + n) % MostAhead];
        if (frame is null)
            frame = ffmpeg.av_frame_alloc();
        if (!Decode(frame))
            return false;
        _aheadCount++;
        return true;
    }

    // The stream's next decoded frame; false at its end.
    private bool Decode(AVFrame* frame)
    {
        var again = 0;
        while (true)
        {
            var r = ffmpeg.avcodec_receive_frame(_decoder.Context, frame);
            if (r == 0)
                return true;
            if (r == ffmpeg.AVERROR_EOF || (r != FfmpegUtil.ErrorAgain && _draining))
                return false;
            if (r != FfmpegUtil.ErrorAgain)
            {
                Break(); // The decoder recovers at the next packet.
                continue;
            }
            r = ffmpeg.av_read_frame(_input.Format, _packet);
            if (r == FfmpegUtil.ErrorAgain && ++again < Agains)
                continue;
            if (r < 0)
            {
                Judge(r == FfmpegUtil.ErrorAgain ? ffmpeg.AVERROR_INVALIDDATA : SoundPlace.ReadError(_input, r));
                ffmpeg.avcodec_send_packet(_decoder.Context, null);
                _draining = true;
                continue;
            }
            if (_packet->stream_index == _stream)
            {
                Note(_packet);
                if (ffmpeg.avcodec_send_packet(_decoder.Context, _packet) < 0)
                    Break();
            }
            ffmpeg.av_packet_unref(_packet);
        }
    }

    // The packet read last would not decode.
    private void Break()
    {
        if (_packetNs >= _askedNs)
            Broken = (Broken.Ns + _packetLongNs, Broken.Ns == 0 ? _packetNs : Broken.FromNs);
    }

    // How far the file has been read, by its own times.
    private void Note(AVPacket* packet)
    {
        var ts = packet->pts != ffmpeg.AV_NOPTS_VALUE ? packet->pts : packet->dts;
        _packetNs = ts != ffmpeg.AV_NOPTS_VALUE ? FfmpegUtil.ToNs(ts, _tb) - _zeroNs : _readToNs;
        _packetLongNs = FfmpegUtil.DurationNs(packet->duration, _tb);
        if (!_readAny)
            (_beganNs, _readToNs) = (_packetNs, 0);
        _readToNs = Math.Max(_readToNs, _packetNs + _packetLongNs);
        _readAny = true;
    }

    // The reading ended: at the file's end, or because it cannot be read further. The output asks for the same place many times a second then:
    // what was said stands until something is heard again.
    private void Judge(int error)
    {
        // Some containers count the length of a part cut out of a recording from the recording's 0, and not from its own beginning.
        // MOV and MP4 count it from its beginning.
        var cut = _statedEndNs > 0 && _readToNs + (_ownLength ? 0 : Math.Max(0, _zeroNs)) < _statedEndNs - ShortNs;
        if (_problem.Length > 0 && !_heardSince && (error < 0 || cut || !_readAny))
            return;
        if (error >= 0 && !cut)
        {
            _problem = "";
            return;
        }
        var name = System.IO.Path.GetFileName(Path);
        var at = SoundPlace.At(Math.Max(0, _readToNs));
        _problem = error < 0 ? $"{name}'s sound cannot be read from {at} on ({FfmpegUtil.ErrorText(error)}): check the file, and the drive or network it is on"
            : $"{name}'s sound ends at {at}, but the file says {SoundPlace.At(_statedEndNs)}: it may be cut short, copy it again";
    }

    // Where the frame's first sample goes: the first one since the open or a seek at its own time, each after it where the one before ended. A
    // distance of a jump or more moves it by what lasts of it; a smaller one that stays is eased away.
    private void Place(AVFrame* frame)
    {
        var ts = Time(frame);
        if (!_placed)
        {
            _placed = true;
            _nextSample = ts != ffmpeg.AV_NOPTS_VALUE ? PlaceOf(ts) : Peek(out var after) ? after - Length(frame) : _headSample;
            return;
        }
        if (ts == ffmpeg.AV_NOPTS_VALUE || !_timed)
            return;
        var length = Length(frame);
        var at = _nextSample + (_swr is null ? 0 : ffmpeg.swr_get_delay(_swr, SampleRate));
        var off = PlaceOf(ts) - at;
        var astray = _astray;
        _astray = false;
        if (Math.Abs(off) >= Jump)
        {
            var lasts = Lasts(ts, off, length, astray);
            if (Math.Abs(lasts) >= Jump)
            {
                Move(ts, at, lasts);
                lasts = 0;
            }
            else
            {
                _astray = true;
            }
            if (lasts == 0)
            {
                (_offFor, _easing) = (0, false);
                return;
            }
        }
        if (Math.Abs(off) <= (_easing ? 0 : Tolerance) || ((_easing || _offFor > 0) && Math.Sign(off) != Math.Sign(_off)))
        {
            (_offFor, _easing) = (0, false);
            return;
        }
        _off = _offFor == 0 || Math.Abs(off) < Math.Abs(_off) ? off : _off;
        _offFor += length;
        if (_offFor < Window)
            return;
        (_offFor, _easing) = (0, true);
        if (_swr is not null && ffmpeg.swr_set_compensation(_swr, (int)Math.Clamp(_off, -EaseMost, EaseMost), Window) >= 0)
            _eased = true;
    }

    // What lasts of a distance over the second to come: the least of it, 0 where the times come back or do not go on as the sound does (a
    // clock that stands still says nothing). The file's last frame has none after it to bear it out: only a hole the file has room for is believed.
    private long Lasts(long ts, long off, long length, bool astray)
    {
        var from = PlaceOf(ts);
        var (least, run, to, until) = (off, length, from, 0L);
        for (var n = 0; run < Window && HasAhead(n); n++)
        {
            var frame = Ahead(n);
            if (Time(frame) is var time && time != ffmpeg.AV_NOPTS_VALUE)
            {
                (to, until) = (PlaceOf(time), run);
                var by = off + to - from - run;
                if (Math.Sign(by) != Math.Sign(off))
                    return 0;
                least = Math.Abs(by) < Math.Abs(least) ? by : least;
            }
            run += Length(frame);
        }
        if (until == 0)
            return off > 0 && !astray && _beyond < long.MaxValue && from - _shift < _beyond ? off : 0;
        return (to - from) * 2 < until ? 0 : least;
    }

    // The times left their line for good, by so much. The sound is moved with them, unless they began again or say what the file cannot hold: it
    // goes on then. Times that come back to the line they left were wrong meanwhile: the sound is put where that line has it, less what was lost.
    private void Move(long ts, long at, long by)
    {
        var own = PlaceOf(ts) - _shift;
        var back = at + by + _leftShift - _shift;
        long shift, place;
        if (Math.Sign(by) == -Math.Sign(_moved) && Math.Abs(by + _moved) * 2 < Math.Abs(_moved) && back >= _leftAt)
        {
            (shift, place) = (_leftShift, back);
            by = 0;
        }
        else
        {
            var goesOn = by > 0 ? own >= _beyond && at - _shift < _beyond
                : by < -Restart || own <= NsToSample(FfmpegUtil.ToNs(_firstTs, _tb) - _zeroNs) + Tolerance;
            (shift, place) = goesOn ? (_shift - by, at) : (_shift, at + by);
        }
        (_moved, _leftAt, _leftShift, _shift) = (by, at, _shift, shift);
        if (place == at)
            return;
        EndRun();
        _nextSample = place;
    }

    // The place of the frame after this one; false where there is none, or none that says its time.
    private bool Peek(out long place)
    {
        place = 0;
        if (!HasAhead(0))
            return false;
        var ts = Time(Ahead(0));
        if (ts == ffmpeg.AV_NOPTS_VALUE)
            return false;
        place = PlaceOf(ts);
        return true;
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
    }

    private int Consume(int n)
    {
        _fifoStart += n;
        _fifoCount -= n;
        _headSample += n;
        return n;
    }

    private long PassSilence(long n)
    {
        _silence -= n;
        _headSample += n;
        return n;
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
        for (var n = 0; n < MostAhead; n++)
        {
            var f = _ahead[n];
            if (f is not null)
                ffmpeg.av_frame_free(&f);
            _ahead[n] = null;
        }
        _aheadCount = 0;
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
