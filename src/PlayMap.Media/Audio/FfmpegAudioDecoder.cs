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
    /// last times is no statement; and of the films only MOV and MP4 state a length for each of
    /// their tracks: the length another gives a film's sound may be its picture's.</summary>
    public static long StatedEndNs(MediaInput input, int video, int audio)
    {
        var fmt = input.Format;
        var s = input.Stream(audio);
        // A WAV's length is its bytes', and the times of a packed sound in one are counted wrong: it cannot be told from a whole one.
        if (fmt->duration_estimation_method != AVDurationEstimationMethod.AVFMT_DURATION_FROM_STREAM || input.ContainerName is "wav" or "w64")
            return 0;
        var counted = s->duration > 0 && s->duration != ffmpeg.AV_NOPTS_VALUE;
        var indexed = input.ContainerName.StartsWith("mov", StringComparison.Ordinal);
        var own = video < 0 ? counted || fmt->nb_streams == 1 : counted && indexed;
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

    /// <summary>Two places for a person: with tenths of a second where the seconds are the same.</summary>
    public static (string, string) At(long ns, long other)
    {
        var (a, b) = (At(ns), At(other));
        return a != b ? (a, b) : (Tenths(ns), Tenths(other));

        static string Tenths(long ns) => string.Create(CultureInfo.InvariantCulture, $"{At(ns)}.{ns / 100_000_000 % 10}");
    }

    /// <summary>Moves to the last packet at or before a time, or to the first one where none is: a read never goes on from where it stood.</summary>
    public static void Seek(MediaInput input, int stream, long ts)
    {
        var fmt = input.Format;
        if (fmt->pb is not null)
        {
            // What failed before is no failure of the reading that begins here. A connection that dropped is made again only by a seek away
            // from where it stands, one that FFmpeg does not make by reading on or from what it holds; not to the file's first byte, after which
            // the MOV reader finds nothing more, nor from what is held of the file's beginning, from where FFmpeg goes to that byte by itself.
            var failed = fmt->pb->error < 0 && fmt->pb->error != ffmpeg.AVERROR_EOF;
            (fmt->pb->error, fmt->pb->eof_reached) = (0, 0);
            if (failed)
            {
                var direct = fmt->pb->direct;
                fmt->pb->buf_ptr = fmt->pb->buf_end = fmt->pb->buffer;
                fmt->pb->direct = 1;
                ffmpeg.avio_seek(fmt->pb, fmt->pb->pos == 1 ? 2 : 1, 0);
                fmt->pb->direct = direct;
            }
        }
        if (ffmpeg.avformat_seek_file(fmt, stream, long.MinValue, ts, ts, 0) >= 0
            || ffmpeg.av_seek_frame(fmt, stream, ts, ffmpeg.AVSEEK_FLAG_BACKWARD) >= 0
            || ffmpeg.avformat_seek_file(fmt, stream, long.MinValue, ts, long.MaxValue, 0) >= 0)
            return;
        ffmpeg.av_seek_frame(fmt, -1, 0, ffmpeg.AVSEEK_FLAG_BYTE);
    }

    /// <summary>Moves near before the last packet at or before a time, by halving the file's bytes and no more than <see cref="MostHalvings"/> reads: for
    /// an MPEG stream FFmpeg finds no place in, which goes by the file's first and last times alone, where one of those is wrong or another recording's.
    /// Times below <paramref name="least"/> are taken for ones that come after.</summary>
    public static void SeekByBytes(MediaInput input, int stream, long ts, long least, AVPacket* packet)
    {
        var fmt = input.Format;
        var (from, until) = (0L, fmt->pb is null ? 0 : ffmpeg.avio_size(fmt->pb));
        for (var n = 0; n < MostHalvings && until - from > NearBytes; n++)
        {
            var middle = from + (until - from) / 2;
            var at = ffmpeg.AV_NOPTS_VALUE;
            if (ffmpeg.av_seek_frame(fmt, -1, middle, ffmpeg.AVSEEK_FLAG_BYTE) >= 0)
            {
                for (var read = 0; at == ffmpeg.AV_NOPTS_VALUE && read < MostHalvings && ffmpeg.av_read_frame(fmt, packet) >= 0; read++)
                {
                    at = packet->stream_index == stream ? packet->pts : at;
                    ffmpeg.av_packet_unref(packet);
                }
            }
            (from, until) = at != ffmpeg.AV_NOPTS_VALUE && at >= least && at <= ts ? (middle, until) : (from, middle);
        }
        if (fmt->pb is not null)
            (fmt->pb->error, fmt->pb->eof_reached) = (0, 0); // What failed on the way is no failure of the reading that begins here.
        ffmpeg.av_seek_frame(fmt, -1, from, ffmpeg.AVSEEK_FLAG_BYTE);
    }

    private const int MostHalvings = 32;

    private const int NearBytes = 32 * 1024;
}

/// <summary>A file's sound as interleaved float32 stereo at 48 kHz: demuxed, decoded and resampled (swresample), read in blocks of any size.
/// Media time begins with the file's picture (<see cref="SoundPlace"/>): what sounds before it is not heard, and where the sound begins after it, or
/// has a hole, silence of the real length is, counted and never stored. Sound is passed by only to be beside its picture, where the times of both
/// overlap by less than a second, or to take back silence that wrong times put in. <see cref="PositionNs"/> is the media time of the
/// next sample <see cref="Read"/> returns, counted in output samples, so it advances exactly with what is read. <see cref="Seek"/> is sample-exact:
/// back to a packet before the target, decode, and pass by what lies before it. Owned by one thread at a time, but for
/// <see cref="Dispose"/>, <see cref="Interrupt"/>, <see cref="Closed"/> and <see cref="Problem"/>, which any thread may use at any time.</summary>
public sealed unsafe class FfmpegAudioDecoder : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    /// <summary>How far a frame's time may be from where the sound before it ended without anything being done, in samples: 10 ms. A container
    /// that writes milliseconds was measured to put a frame up to 1 ms from its place, at 44.1 kHz too.</summary>
    internal const int Tolerance = SampleRate / 100;

    /// <summary>What moves the sound at once: a tenth of a second that stays (<see cref="Stays"/>), and nothing else does. Under that nothing is cut
    /// and nothing is put in: the times of sound healthy files were measured to swing by up to 80 ms round where it belongs (Vorbis from other
    /// muxers, WMA, and recordings stamped as their packets came in).</summary>
    internal const int Jump = SampleRate / 10;

    /// <summary>How long a distance is weighed: a second. One damaged field makes the times of several frames wrong together, less than a second of
    /// them in a transport stream; a hole's length stays. A small distance is weighed over the second behind, and eased away; one of
    /// <see cref="Jump"/> or more over the second to come.</summary>
    private const int Window = SampleRate;

    /// <summary>The most frames that are decoded ahead to weigh a distance: over a second of the shortest a film's sound has (TrueHD's, 1200 a
    /// second). Where they are not a second, nothing is moved.</summary>
    private const int MostAhead = 2048;

    /// <summary>The most a second is stretched or tightened by, in samples: 0.4 %, less than the 0.5 % the output steers a device's clock by.</summary>
    private const int EaseMost = Window / 250;

    /// <summary>A time that goes back further than this, a second, or to the file's first, is no overlap: the file's times began again, as in two
    /// recordings joined, and the sound goes on from where it is; a sound that has no picture always does. One this far past the end the file states is no
    /// hole but wrong, unless the sound itself is past that end: the length of recordings joined is one part's.</summary>
    private const int Restart = SampleRate;

    /// <summary>What is no hole in a sound alone in an MPEG stream or an OGG, nor in any file once its times came to the end it states, in samples: a
    /// minute. Such a stream carries the clock of what made it, and two joined have two; one that went back FFmpeg takes for one that ran over, and has
    /// the sound go on a day later.</summary>
    private const long OtherClock = 60L * SampleRate;

    /// <summary>How far on times go beside a picture, at least, where the file's clock ran out of what it can count to and it is no hole, in samples: an
    /// hour. A clock that went back is taken for one that ran over, and goes on by a day less what it went back.</summary>
    private const long RanOver = 3600L * SampleRate;

    /// <summary>How far from the file's first time a place may be that is read towards from the file's beginning, in samples: two seconds, for all before
    /// it is read, and the output asks again for a place that comes too late.</summary>
    private const int FromBeginning = 2 * SampleRate;

    /// <summary>The longest an Ogg's first page of sound is looked through for where the second has it, in samples.</summary>
    private const int FirstPage = 5 * SampleRate;

    /// <summary>How many times over a read that says "again" is made again: a damaged stretch of a transport stream says so every 64 KB.</summary>
    private const int Agains = 1000;

    /// <summary>How many lines of times that were left where others began are kept, to know when one is gone on with: the parts of a recording
    /// that is cut into this many times.</summary>
    private const int LinesLeft = 16;

    /// <summary>How much of a file's stated length may be missing at its end without a word: an encoder rounds it, and leaves a packet off.</summary>
    private const long ShortNs = 250_000_000;

    private const int Held = 1;
    private const int LetGo = 2;

    private readonly string _fullPath;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _use;            // Held while an output reads, LetGo once disposed: whoever takes the last of the two away closes the file
    private volatile bool _interrupted;
    private MediaInput _input;
    private MediaInput? _before; // what was open before the last seek opened an Ogg again, until that is heard
    private long _beforeHead;    // where the sound stood in it
    private string _beforeProblem = "";
    private readonly (AVCodecID Codec, int Rate, int Channels) _coded; // what was open first, by which it is known when it is opened again
    private readonly byte[] _codedBy;
    private readonly StreamDecoder _decoder;
    private readonly int _stream;
    private readonly AVRational _tb;
    private long _opensTs = ffmpeg.AV_NOPTS_VALUE; // the file's first packet's time: before its sound's first one where that packet gives run-in alone
    private readonly long _firstTs;
    private readonly long _wrapTs = long.MaxValue; // the time at which the file's clock begins again: 26.5 hours in a TS, 50 days in an FLV
    private readonly long _leastTs; // a time below this is no time of the file's first recording
    private readonly long _soundTs; // where its sound begins: a fragmented MP4 says 0 where that is late
    private readonly long _zeroNs;
    private readonly bool _runsIn;
    private readonly bool _timed;
    private readonly long _statedEndNs;
    private readonly bool _ownLength;
    private readonly long _countedNs; // how much of the stated length lies before the sound: some count it from their times' 0
    private readonly bool _paged;  // an Ogg
    private readonly bool _clocked; // its times are the clock's of what made it
    private readonly long _until;
    private readonly long _beyond; // no sound of the file's is from this sample on
    private readonly long _room;   // the sample the file's own word has all of its sound end by; below 0 where it gives none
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
    private bool _cameIn = true; // the last seek's landing was looked at, or none was made
    private bool _searched;     // what is read was looked for by the file's bytes
    private long _silentFrom = long.MaxValue; // looked for there or later, a place has no sound after it: a film's may end long before its picture
    private long _landedTs = ffmpeg.AV_NOPTS_VALUE; // that landing's time, while the file is read from before it
    private bool _ownTime;      // the first frame goes at its own time, whatever follows it
    private bool _placed;       // a frame since the open or the seek has said where the output stands
    private bool _held;         // _frame waits for what is before it to be read
    private long _off;          // the least a frame's time has been from its place while it was off to one side
    private long _offFor;       // how long it has been, in this second
    private bool _easing;       // the second before was eased: what is left of the distance is too, to nothing
    private long _shift;        // what the file's times are behind the sound's place since they began again
    private long _moved;        // how far the times went when they last left their line, 0 where they may not come back to it
    private long _leftShift;    // what _shift was on that line
    private readonly List<(long Own, long At)> _left = new(LinesLeft); // where times were left for others that began again: the file's and the sound's place
    private bool _ended;        // the file's times came to the end it states: that is a part's, and says nothing of what follows
    private bool _outside;      // the times read are past that end by another recording's clock
    private long _insideShift;  // what _shift was before they were
    private long _went = long.MinValue;         // the furthest the file's times have been since the open or the seek
    private bool _astray;       // the frame before this one was a jump off, and was not believed
    private bool _eased;        // the resampler has been stretched: it holds samples back at 48 kHz too
    private long _readToNs;     // where what was read of the file ends, on its own times; the place asked for before anything is
    private long _packetNs, _packetLongNs; // the packet read last: its time and its length
    private long _packetGaveNs, _mostGaveNs; // what it gave, and the most a packet has given
    private long _pageAt = -1;  // where in the file its first packet of sound is; in an Ogg, that packet's page
    private long _beganAt = -1; // where the first one read since the open or the seek is
    private long _secondTs = ffmpeg.AV_NOPTS_VALUE; // the time its second begins with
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
        : this(path, long.MaxValue)
    {
    }

    /// <param name="until">The sample from which on nothing is said of the file by <see cref="Hole"/> and <see cref="Broken"/>.</param>
    internal FfmpegAudioDecoder(string path, long until)
    {
        Path = path;
        _fullPath = path.Contains("://", StringComparison.Ordinal) ? path : System.IO.Path.GetFullPath(path);
        _until = until;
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
            _coded = Coded(s);
            _codedBy = CodedBy(s).ToArray();
            _firstTs = _input.StartTs(_stream);
            // Of a file that begins within a minute before its clock does again FFmpeg counts that minute below 0.
            if (s->pts_wrap_bits is > 0 and <= 33)
                _wrapTs = _firstTs < 0 ? 0 : 1L << s->pts_wrap_bits;
            _zeroNs = SoundPlace.ZeroNs(_input, video, _stream);
            DurationNs = SoundPlace.EndNs(_input, video, _stream);
            _statedEndNs = SoundPlace.StatedEndNs(_input, video, _stream);
            _ownLength = _input.ContainerName.StartsWith("mov", StringComparison.Ordinal);
            _paged = _input.ContainerName == "ogg";
            _clocked = _paged || _input.ContainerName is "mpegts" or "mpeg";
            // A length worked out from the file's bytes holds nothing against a hole.
            _beyond = DurationNs > 0 && _input.Format->duration_estimation_method != AVDurationEstimationMethod.AVFMT_DURATION_FROM_BITRATE
                ? NsToSample(DurationNs) + Restart : long.MaxValue;
            // One worked out from its last times has a damaged last one's word; an Ogg's is its last page's time.
            _room = DurationNs > 0 && !_paged && _input.Format->duration_estimation_method == AVDurationEstimationMethod.AVFMT_DURATION_FROM_STREAM
                ? NsToSample(DurationNs + ShortNs) : -1;
            _runsIn = SoundPlace.RunsIn(s->codecpar->codec_id);
            _timed = SoundPlace.Timed(_input);
            _decoder = StreamDecoder.Open(s, SoundPlace.Decoding);
            _packet = ffmpeg.av_packet_alloc();
            _frame = ffmpeg.av_frame_alloc();
            // What a trimmed film's edit list leaves out of the sound's beginning is left out of the first packet read, wherever that is: it is
            // read here, before any seek.
            _soundTs = HasAhead(0) && _ownLength ? Begins() : _firstTs;
            // Opus is decoded at 48 kHz whatever was coded, but where a WebM's sound begins FFmpeg counts at the rate of what was: a sound alone may
            // begin earlier than it says.
            if (video < 0 && s->codecpar->codec_id == AVCodecID.AV_CODEC_ID_OPUS && Peek(out var first))
                _zeroNs += Math.Min(0, SampleToNs(first));
            // Where times are only counted, a file's sound begins with its first packet, also where a coder gives nothing for that one. What a file
            // says to leave out of its beginning is no such delay: its stream begins after its first packet then.
            else if (!_timed && Peek(out first) && _beganNs == FfmpegUtil.ToNs(_firstTs, _tb) - _zeroNs)
                _zeroNs += SampleToNs(first) - _beganNs;
            // A sound alone has only its own times to count from: from those it keeps, where the first the file says is wrong.
            if (video < 0 && HasAhead(0) && Time(Ahead(0)) is var began && began != ffmpeg.AV_NOPTS_VALUE)
            {
                var kept = Kept(began, Length(Ahead(0)), 1);
                var begins = PlaceOf(began) + kept;
                if (begins <= -Jump || (kept > 0 && begins >= Jump))
                    (_zeroNs, _readToNs) = (_zeroNs + SampleToNs(begins), _readToNs - SampleToNs(begins));
            }
            // MKV's and FLV's of a part cut out of a recording is counted from the recording's 0; an MP4's from its sound's beginning, but a fragmented
            // one's from its times' 0 too, or from the beginning that was trimmed off.
            _countedNs = !_ownLength ? Math.Max(0, _zeroNs)
                : s->nb_frames > 0 ? 0
                : Math.Max(0, Math.Max(_zeroNs, FfmpegUtil.ToNs(_firstTs, _tb))) + (_readAny ? Math.Max(0, FfmpegUtil.ToNs(_firstTs, _tb) - _zeroNs - _beganNs) : 0);
            // Without a table of its fragments all of them were read as it was opened, and a late sound's length may be its own alone: no more of it
            // lies before the sound than it has over the last packet's time.
            if (_ownLength && s->nb_frames == 0 && s->duration > 0 && ffmpeg.avformat_index_get_entries_count(s) is > 0 and var packets)
                _countedNs = Math.Clamp(FfmpegUtil.ToNs(_firstTs + s->duration - ffmpeg.avformat_index_get_entry(s, packets - 1)->timestamp, _tb), 0, _countedNs);
            // The first time itself may be a wrong one, too late.
            _leastTs = Math.Min(_firstTs, FfmpegUtil.FromNs(_zeroNs, _tb)) - FfmpegUtil.FromNs(SampleToNs(Restart), _tb);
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

    /// <summary>Completed once the file is closed and the decoder's memory is freed: at <see cref="Dispose"/>, or at the end of a read that was under
    /// way then.</summary>
    public Task Closed => _closed.Task;

    /// <summary>The media time of the next sample <see cref="Read"/> returns.</summary>
    public long PositionNs => SampleToNs(_headSample);

    /// <summary>Output samples (stereo frames) read since open or the last seek, plus the seek target.</summary>
    public long PositionSamples => _headSample;

    /// <summary>True when every sample has been read.</summary>
    public bool EndOfStream => _flushed && _fifoCount == 0 && _silence == 0;

    /// <summary>The samples the file's sound has given since open, those passed by too: silence gives none, and a seek none until the next
    /// read.</summary>
    internal long FramesDecoded { get; private set; }

    /// <summary>The bytes read of the file since it was opened, by its index, its seeks and its sound.</summary>
    internal long BytesRead => _input.Format->pb is null ? 0 : _input.Format->pb->bytes_read;

    /// <summary>The file's size as the system says it now, asked through the open file; null where it says none. It reads nothing of the file.</summary>
    internal long? Size => _input.Format->pb is not null && ffmpeg.avio_size(_input.Format->pb) is >= 0 and var size ? size : null;

    /// <summary>When the file was last written to, as the system says it now; null where it says nothing, or that there is no such file. A file that
    /// is copied may have its whole size from the beginning, and only this tells that it has more by now. It is asked for by its
    /// path, which a share may take long to answer though it reads quickly: never to be called where sound is waited for.</summary>
    internal long? WrittenAt()
    {
        try
        {
            var at = WriteTimes(_fullPath);
            return at == NoFile ? null : at.Ticks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The time the system gives for a path at which it finds no file.</summary>
    private static readonly DateTime NoFile = DateTime.FromFileTimeUtc(0);

    /// <summary>How the system is asked when a file was written (tests: one that answers slowly, and says how often it was asked).</summary>
    internal Func<string, DateTime> WriteTimes { get; set; } = File.GetLastWriteTimeUtc;

    /// <summary>Whether what was read since the open or the last seek began with the file's first packet of sound: what was heard to the end then is all
    /// that the file has.</summary>
    internal bool FromFirstPacket => _readAny && _beganAt >= 0 && _beganAt == _pageAt;

    /// <summary>Whether its file has a picture it is to be beside.</summary>
    internal bool HasPicture { get; }

    /// <summary>The longest silence read since the last seek, from its target on, that has sound of the file before it, in samples: from where, and
    /// to where. None: 0 to 0.</summary>
    internal (long From, long Until) Hole { get; private set; }

    /// <summary>How much was read since the last seek, from its target on, that would not decode, and where the first of it is.</summary>
    internal (long Ns, long FromNs) Broken { get; private set; }

    /// <summary>How long before media time 0 the sound begins: that much of it is not heard.</summary>
    internal long BeforeNs => HasPicture ? Math.Max(0, _zeroNs - FfmpegUtil.ToNs(_firstTs, _tb)) : 0;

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
        // Nothing was read since the open or a seek to this place: what was decoded ahead for it stands. In a joined Ogg the way back to it does not, not
        // even where all of the file was read ahead.
        if (target == _headSample && !_placed && (!_draining || _aheadCount > 0))
            return;
        if (_before is not null)
            Back();
        // FFmpeg finds no way back in a joined Ogg once it has read into the next recording: the file is opened again. In what is opened anew it may find
        // none to a place in a later recording: what was open is kept until that is heard.
        if (_paged && target < _headSample && Reopened() is { } input)
        {
            (_before, _beforeHead, _beforeProblem) = (_input, _headSample, _problem);
            ReadOn(input);
        }
        // A packed sound's first packet may lie before the first time the file states: what it gives there is passed by.
        ReadFrom(TsFor(target), target);
        _cameIn = false;
    }

    // The time from which on a place is read towards.
    private long TsFor(long target) => FfmpegUtil.FromNs(SampleToNs(target) + _zeroNs - (_runsIn ? SoundPlace.RunInNs : 0), _tb);

    // Goes back to what was open before an Ogg was opened again and gave nothing.
    private void Back()
    {
        var anew = _input;
        ReadOn(_before!);
        anew.Dispose();
        (_before, _headSample, _problem) = (null, _beforeHead, _beforeProblem);
    }

    // What is read from now on. An interrupt that comes meanwhile finds it, or is found here.
    private void ReadOn(MediaInput input)
    {
        _input = input;
        Interlocked.MemoryBarrier();
        if (_interrupted)
            input.Interrupt();
    }

    // The file opened anew; null where it cannot be, or is another by now: what is open is read on from then, and says what is wrong.
    private MediaInput? Reopened()
    {
        MediaInput? input = null;
        try
        {
            input = MediaInput.Open(Path);
            if (input.BestStream(AVMediaType.AVMEDIA_TYPE_AUDIO) == _stream && input.StartTs(_stream) == _firstTs
                && input.Stream(_stream) is var s && Coded(s) == _coded && CodedBy(s).SequenceEqual(_codedBy)
                && (s->time_base.num, s->time_base.den) == (_tb.num, _tb.den))
            {
                input.KeepOnly(_stream);
                return input;
            }
        }
        catch (MediaOpenException)
        {
            return null;
        }
        input.Dispose();
        return null;
    }

    private static (AVCodecID, int, int) Coded(AVStream* s) => (s->codecpar->codec_id, s->codecpar->sample_rate, s->codecpar->ch_layout.nb_channels);

    private static ReadOnlySpan<byte> CodedBy(AVStream* s) => new(s->codecpar->extradata, s->codecpar->extradata is null ? 0 : s->codecpar->extradata_size);

    // Reads towards a place from the last packet at or before a time of the file's, as if nothing had been read before.
    private void ReadFrom(long ts, long target, bool byBytes = false)
    {
        _searched = byBytes;
        if (byBytes)
            SoundPlace.SeekByBytes(_input, _stream, ts, _leastTs, _packet);
        else
            SoundPlace.Seek(_input, _stream, ts);
        ffmpeg.avcodec_flush_buffers(_decoder.Context);
        FreeResampler();
        ffmpeg.av_frame_unref(_frame);
        for (; _aheadCount > 0; _aheadCount--)
            ffmpeg.av_frame_unref(Ahead(_aheadCount - 1));
        _held = false;
        _placed = false;
        _landedTs = ffmpeg.AV_NOPTS_VALUE;
        _ownTime = false;
        _offFor = 0;
        _easing = false;
        _shift = 0;
        _moved = 0;
        _left.Clear();
        _ended = false;
        _outside = false;
        _went = long.MinValue;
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
                if (_before is not null && !_heardSince)
                {
                    var target = _headSample;
                    Back();
                    ReadFrom(TsFor(target), target);
                    _cameIn = false;
                    return true;
                }
                if (_landedTs != ffmpeg.AV_NOPTS_VALUE && !_heardSince)
                {
                    // What lies a second before the landing by its time may lie after it in the file, in another recording, and not come to it.
                    ReadFrom(_landedTs, _headSample);
                    _ownTime = true;
                    return true;
                }
                if (_searched && !_heardSince && _problem.Length == 0)
                    _silentFrom = Math.Min(_silentFrom, _headSample);
                FlushResampler();
                _flushed = true;
                return _fifoCount > 0;
            }
            if (!_cameIn)
            {
                // Times that go back after a seek's landing are another recording's, or the landing's own is a wrong one: what is a second before it
                // tells, read in one run with it.
                _cameIn = true;
                var landed = Time(_frame);
                var second = FfmpegUtil.FromNs(SampleToNs(Window), _tb);
                if (landed != ffmpeg.AV_NOPTS_VALUE && landed < _leastTs && TsFor(_headSample) is var asked && asked > _leastTs)
                {
                    // A landing that far before the file's first time, for a place that is not before it, is in another recording or at a wrong time:
                    // what was asked for is read towards from the file's beginning, where it is near that, or else looked for.
                    var near = asked - _leastTs <= FfmpegUtil.FromNs(SampleToNs(FromBeginning + Restart), _tb);
                    if (near || (_clocked && !_paged))
                    {
                        // The output asks for a place after the sound's end many times a second, and each search reads as much as the rest of the file.
                        if (!near && _headSample >= _silentFrom)
                        {
                            _flushed = true;
                            return false;
                        }
                        ReadFrom(near ? _opensTs : asked, _headSample, !near);
                        return true;
                    }
                }
                if (landed != ffmpeg.AV_NOPTS_VALUE && landed != _firstTs && Kept(landed, Length(_frame), 0) < -Restart)
                {
                    ReadFrom(Math.Max(_firstTs, landed - second), _headSample);
                    _landedTs = landed;
                    return true;
                }
            }
            _held = true;
            Place(_frame);
            var heard = _headSample + _fifoCount;
            _silence = Math.Max(0, _nextSample - heard);
            if (Math.Min(_nextSample, _until) - heard > Hole.Until - Hole.From && _nextSample > PlaceOf(_soundTs) + Tolerance)
                Hole = (heard, Math.Min(_nextSample, _until));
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
            {
                _packetGaveNs += SampleToNs(Length(frame));
                _mostGaveNs = Math.Max(_mostGaveNs, _packetGaveNs);
                // Not every packet says how long it is.
                if (Time(frame) is var ts && ts != ffmpeg.AV_NOPTS_VALUE)
                    _readToNs = Math.Max(_readToNs, FfmpegUtil.ToNs(ts, _tb) - _zeroNs + SampleToNs(Length(frame)));
                return true;
            }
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

    // The packet read last would not decode. In a damaged MP4 repaired it says it is as long as the hole after it: no more of it is lost than a
    // packet of the file has been heard to hold.
    private void Break()
    {
        var lost = _mostGaveNs > 0 ? Math.Min(_packetLongNs, _mostGaveNs) : _packetLongNs;
        if (_packetNs >= _askedNs && NsToSample(_packetNs) < _until)
            Broken = (Broken.Ns + lost, Broken.Ns == 0 ? _packetNs : Broken.FromNs);
    }

    // How far the file has been read, by its own times.
    private void Note(AVPacket* packet)
    {
        var ts = packet->pts != ffmpeg.AV_NOPTS_VALUE ? packet->pts : packet->dts;
        _packetNs = ts != ffmpeg.AV_NOPTS_VALUE ? FfmpegUtil.ToNs(ts, _tb) - _zeroNs : _readToNs;
        _packetLongNs = FfmpegUtil.DurationNs(packet->duration, _tb);
        _packetGaveNs = 0;
        if (_opensTs == ffmpeg.AV_NOPTS_VALUE && ts != ffmpeg.AV_NOPTS_VALUE)
            _opensTs = Math.Min(ts, _firstTs);
        if (_pageAt < 0)
            _pageAt = packet->pos;
        else if (_secondTs == ffmpeg.AV_NOPTS_VALUE && packet->pos != _pageAt)
            _secondTs = ts;
        if (!_readAny)
            (_beganNs, _beganAt, _readToNs) = (_packetNs, packet->pos, 0);
        _readToNs = Math.Max(_readToNs, _packetNs + _packetLongNs);
        _readAny = true;
    }

    // The reading ended: at the file's end, or because it cannot be read further. The output asks for the same place many times a second then:
    // what was said stands until something is heard again.
    private void Judge(int error)
    {
        var cut = _statedEndNs > 0 && _readToNs + _countedNs < _statedEndNs - ShortNs;
        if (_problem.Length > 0 && !_heardSince && (error < 0 || cut || !_readAny))
            return;
        if (error >= 0 && !cut)
        {
            _problem = "";
            return;
        }
        var name = System.IO.Path.GetFileName(Path);
        var (at, said) = SoundPlace.At(Math.Max(0, _readToNs), _statedEndNs);
        _problem = error < 0 ? $"{name}'s sound cannot be read from {at} on ({FfmpegUtil.ErrorText(error)}): check the file, and the drive or network it is on"
            : $"{name}'s sound ends at {at}, but the file says {said}: it may be cut short, copy it again";
    }

    // Where the frame's first sample goes: the first one since the open or a seek at its own time, or where the times after it have it; each
    // after it where the one before ended. A distance of a jump or more moves it if it stays; a smaller one that stays is eased away.
    private void Place(AVFrame* frame)
    {
        var ts = Time(frame);
        var length = Length(frame);
        var went = _went;
        if (ts != ffmpeg.AV_NOPTS_VALUE)
            _went = Math.Max(_went, PlaceOf(ts) - _shift);
        if (!_placed)
        {
            _placed = true;
            _nextSample = ts != ffmpeg.AV_NOPTS_VALUE ? First(ts, length) : Peek(out var after) ? after - length : _headSample;
            return;
        }
        if (ts == ffmpeg.AV_NOPTS_VALUE || !_timed)
            return;
        var at = _nextSample + (_swr is null ? 0 : ffmpeg.swr_get_delay(_swr, SampleRate));
        var off = PlaceOf(ts) - at;
        var astray = _astray;
        _astray = false;
        if (Math.Abs(off) >= Jump)
        {
            (_offFor, _easing) = (0, false);
            if (Stays(ts, off, length, astray) is var by && by != 0)
                Move(ts, at, by, went);
            else
                (_astray, _moved) = (true, Math.Sign(off) == -Math.Sign(_moved) && Math.Abs(off) > Math.Abs(_moved) + Jump ? 0 : _moved);
            return;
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

    // Where the first frame since the open or a seek goes. Its own time may be a wrong one, too late: silence would be read up to it, and all that
    // follows be behind. It goes where the times after it have it then, unless they only began again.
    private long First(long ts, long length)
    {
        var place = PlaceOf(ts);
        if (_ownTime)
            return place;
        var kept = Kept(ts, length, 0);
        var starts = ts == _firstTs;
        return (starts && !HasPicture) || (kept < 0 && place + kept >= (starts ? -Jump : PlaceOf(_firstTs) - Tolerance)) ? place + kept : place;
    }

    // How far the times that follow a frame, from the n-th after it on, are from its own: 0 unless they leave it within a second, by a jump or
    // more, and then keep to one line for most of that second. Times that go back to the frame's own, once they had gone on from it, began again,
    // as at a join. Times that go on ahead are a hole after it, but where a sound alone has nothing else to say how long it is and that hole is
    // over a second, or it is an Ogg and they go on from its second page: a stream recorded while it ran begins with a page FFmpeg may count from
    // 0. MOV and MP4 have their times in an index and not at each packet.
    private long Kept(long ts, long length, int n)
    {
        if (!_timed || _ownLength)
            return 0;
        var from = PlaceOf(ts);
        var begins = _paged && !HasPicture && ts == _firstTs;
        var (run, line, held, went) = (length, 0L, length, 0L);
        for (; run < (begins ? FirstPage : Window) && HasAhead(n); n++)
        {
            var frame = Ahead(n);
            var its = Length(frame);
            if (Time(frame) is var time && time != ffmpeg.AV_NOPTS_VALUE)
            {
                var by = PlaceOf(time) - from - run;
                if (begins && time == _secondTs)
                {
                    if (by >= Jump)
                        return by;
                    begins = false;
                }
                if (Math.Abs(by - line) >= Jump)
                {
                    if (went >= Jump && Math.Abs(by + run) < Jump)
                        return 0;
                    (line, held) = (by, 0);
                }
                went = Math.Max(went, by + run);
            }
            held += its;
            run += its;
        }
        return held * 2 >= run && (line <= -Jump || (line > Restart && !HasPicture && _room < 0)) ? line : 0;
    }

    // What stays of a distance over the second to come: the least of it; 0 where the times go back by a jump or more of it, or do not go on as the
    // sound does between their jumps (a clock that stands still, runs at another speed or catches up says nothing). Where the file ends within
    // the second, only a hole that begins here is believed: one it has room for by its own word, or with half a second after it where it has none.
    private long Stays(long ts, long off, long length, bool astray)
    {
        var from = PlaceOf(ts);
        var (least, last, crept, lost, run, end, borne) = (off, off, 0L, 0L, length, from + length, 0);
        var losses = 0;
        for (var n = 0; n == 0 || run < Window; n++)
        {
            if (n == MostAhead)
                return 0;
            if (!HasAhead(n))
                return off > 0 && !astray && Steady() && (_room < 0 ? run * 2 >= Window : end - _shift <= _room) ? least : 0;
            var frame = Ahead(n);
            var its = Length(frame);
            if (Time(frame) is var time && time != ffmpeg.AV_NOPTS_VALUE)
            {
                var by = off + PlaceOf(time) - from - run;
                if (Math.Sign(by) != Math.Sign(off) || Math.Abs(by) <= Math.Abs(off) - Jump)
                    return 0;
                least = Math.Abs(by) < Math.Abs(least) ? by : least;
                var step = Math.Abs(by - last) < Jump ? by - last : 0;
                crept += step;
                if (step * 4 >= its * 3)
                    (lost, losses) = (lost + step, losses + 1);
                (last, end, borne) = (by, PlaceOf(time) + its, borne + 1);
            }
            run += its;
        }
        return borne > 0 && Steady() ? least : 0;

        // Within a twentieth, or so but for the packets lost between, where they are not every other one.
        bool Steady() => Math.Abs(crept) <= run / 20 + Tolerance || (losses * 2 < borne && Math.Abs(crept - lost) <= run / 20 + Tolerance);
    }

    // The times left their line for good, by so much. The sound is moved with them, unless they began again or say what the file cannot hold: it
    // goes on then. Times that come back to the line they left, less what was lost meanwhile, were wrong: the sound is put where that line has it, but
    // beside a picture never later than the file has them. Those that went past it, as at a join, come back to none.
    // Nor do those past the length the file states. Once its times came to that length it is a part's, and says nothing of what follows, but that times on
    // by a minute or more are another clock's; until they come back to within a minute, what is on by a second or more is a third's. Nor those that went on
    // by an hour or more to where the file's clock begins again: FFmpeg has a clock that goes back go on so, as one that ran over. That is not asked
    // of sound from before the picture, whose own time was the wrong one.
    // Where times had begun again, those that go on as the line did that was left for them, or from where it was left, are no hole: a damaged field had
    // them begin, or something was put into a recording.
    private void Move(long ts, long at, long by, long went)
    {
        var own = PlaceOf(ts) - _shift;
        var first = PlaceOf(_firstTs) - _shift;
        var began = own <= first + Tolerance && went >= first + Jump;
        var lost = by + _moved;
        var ran = at - _shift;
        _ended |= !_outside && ran >= _beyond - Restart - Window / 2;
        var past = (by > 0 && own >= _beyond && (_outside ? by >= Restart : ran < _beyond && (!_ended || by >= OtherClock)))
            || (at >= 0 && by >= RanOver && ts >= _wrapTs && at < PlaceOf(_wrapTs));
        var outside = _outside;
        _outside = (past && by >= OtherClock) || (_outside && own >= _beyond && (by > 0 || Math.Abs(own + _insideShift - at) >= OtherClock));
        _insideShift = outside ? _insideShift : _shift;
        var (shift, place) = (_shift, at + by);
        if (!began && !past && Math.Sign(by) == -Math.Sign(_moved) && lost >= -Tolerance && lost * 2 <= Math.Abs(_moved) && (!outside || !_outside))
        {
            (shift, place, by) = (_leftShift, place + _leftShift - _shift, 0);
            if (HasPicture && place > at && own < place)
            {
                var on = own - at < Jump ? at : own;
                (shift, place) = (shift + on - place, on);
            }
            for (var n = _left.Count - 1; n >= 0; n--)
            {
                if (_left[n].At - _left[n].Own == shift)
                    _left.RemoveAt(n);
            }
        }
        else if (by > 0 && GoesOn(own, at, at + by, past) is var on && on < at + by)
        {
            (shift, place) = (_shift + on - at - by, on);
        }
        else if ((by > 0 ? past || (by >= OtherClock && _clocked && !HasPicture && place > _headSample) : by < -Restart || began || !HasPicture))
        {
            (shift, place) = (_shift - by, at);
        }
        if (began || by < -Restart)
        {
            if (_left.Count == LinesLeft)
                _left.RemoveAt(1); // the first is the recording's own, which others were put into
            _left.Add((at - _shift, at));
        }
        (_moved, _leftShift, _shift) = (began ? 0 : by, _shift, shift);
        if (place == at)
            return;
        EndRun();
        _nextSample = place;
    }

    // Where times that jump on go: beside a picture never later than the file has them, for the picture knows no other times, and nowhere where they
    // are past the length the file states. In a sound alone they may be those of a line that was left where others began: they stand where it was
    // left, or come near where it would be by now, for what was put in need not have been as long as the time it was given. What it fell short is
    // silent then, nothing is where it ran over, and the lines left after that one are done with. Near is within a second for the first line and for
    // one whose place is passed with the jump, a few tenths for another. At each join a coder's own first and last samples may be heard too: up to a
    // tenth of a second for each one since is no difference.
    private long GoesOn(long own, long at, long place, bool past)
    {
        if (HasPicture)
            return past ? at : Math.Min(place, own - at < Jump ? at : own);
        var line = -1;
        for (var n = _left.Count - 1; n >= 0; n--)
        {
            var (left, joins) = (own - _left[n].Own, _left.Count - n + 1);
            var off = _left[n].At + left - at;
            var stood = Math.Abs(left) < Jump;
            var near = n == 0 || (left >= 0 && at - _shift < _left[n].Own) ? Restart : Jump * Math.Min(joins, 3);
            if (!stood && Math.Abs(off) >= near)
                continue;
            if ((stood || off < Jump * joins ? at : at + off) is var on && on < place)
                (line, place) = (n, on);
        }
        if (line >= 0)
            _left.RemoveRange(line, _left.Count - line);
        return place;
    }

    // The first frame's time, or the second's where a coder's own first one lies by itself before the sound.
    private long Begins()
    {
        var first = Time(Ahead(0));
        if (first == ffmpeg.AV_NOPTS_VALUE || !HasAhead(1))
            return _firstTs;
        var second = Time(Ahead(1));
        return Math.Max(_firstTs, second != ffmpeg.AV_NOPTS_VALUE && PlaceOf(second) - PlaceOf(first) - Length(Ahead(0)) >= Jump ? second : first);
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
        _before?.Dispose();
        _before = null;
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

    /// <summary>Ends what is being read as soon as FFmpeg can, for a decoder that is being let go: it reads nothing more after it. A wait for the network
    /// ends at once; a read the system holds, of a share that does not answer, does not. It waits for nothing.</summary>
    public void Interrupt()
    {
        _interrupted = true;
        Interlocked.MemoryBarrier();
        _input.Interrupt();
    }

    /// <summary>Takes the decoder for a read, so that <see cref="Dispose"/> on another thread waits for its end; false while another has it, or once it is
    /// disposed.</summary>
    internal bool Hold() => Interlocked.CompareExchange(ref _use, Held, 0) == 0;

    /// <summary>The read is over. Where the decoder was disposed meanwhile its file is closed here, which may take as long as the read did.</summary>
    internal void Release()
    {
        if ((Interlocked.And(ref _use, ~Held) & LetGo) != 0)
            Close();
    }

    /// <summary>Lets go of the file: closed here, which waits for the system where the file is on a share that does not answer, or at the end of an
    /// output's read under way, by that read's thread (<see cref="Closed"/>).</summary>
    public void Dispose()
    {
        if (Interlocked.Or(ref _use, LetGo) == 0)
            Close();
    }

    private void Close()
    {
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
        _before?.Dispose();
        _input.Dispose();
        if (_fifo is not null)
        {
            NativeMemory.Free(_fifo);
            _fifo = null;
        }
        _closed.SetResult();
    }
}
