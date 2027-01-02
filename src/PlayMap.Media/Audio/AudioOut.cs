using PlayMap.Core.Machine;
using PlayMap.Core.Playback;
using PlayMap.Core.Threading;
using PlayMap.Core.Time;
using Silk.NET.OpenAL;

namespace PlayMap.Media.Audio;

/// <summary>Where a timeline is now: its media time, whether it runs, and its rate.</summary>
public readonly record struct TimelinePosition(long MediaNs, bool Running, double Rate);

/// <summary>The timeline an audio output follows (the engine's lane: a transport over the leader's clock). It reads no clock of its
/// own: the output reads its clock and asks the timeline where it is at that instant, once as a service step begins, and in a step that reads the file
/// again, later, as each block read is handed over.</summary>
public interface IAudioTimeline
{
    /// <summary>The position at <paramref name="localNs"/>, an instant of the output's clock.</summary>
    TimelinePosition At(long localNs);
}

/// <summary>A timeline from an anchor read fresh each step, at the leader instant of the output's instant.</summary>
public sealed class AnchorTimeline(Func<TimelineAnchor> anchor, Func<long, long> leaderAt) : IAudioTimeline
{
    /// <summary>The anchor on the output's own clock (a node that leads its own time line).</summary>
    public AnchorTimeline(Func<TimelineAnchor> anchor) : this(anchor, static localNs => localNs)
    {
    }

    /// <summary>The anchor on the leader's time line as <paramref name="clock"/> maps this machine's instants to it (the output
    /// runs on <see cref="NetworkClock.Local"/>).</summary>
    public AnchorTimeline(Func<TimelineAnchor> anchor, NetworkClock clock) : this(anchor, clock.ToLeader)
    {
    }

    public TimelinePosition At(long localNs) => Position(anchor(), leaderAt(localNs));

    /// <summary>An anchor's position at a leader instant.</summary>
    public static TimelinePosition Position(TimelineAnchor anchor, long leaderNs) =>
        new(anchor.MediaAt(leaderNs), anchor.Running && leaderNs >= anchor.LeaderNs, anchor.Rate);
}

/// <summary>How an audio output plays.</summary>
public enum AudioOutMode
{
    /// <summary>An OpenAL Soft device: a feeder thread keeps its queue topped up.</summary>
    Device,

    /// <summary>OpenAL Soft's loopback device: nothing plays until <see cref="AudioOut.Render"/> pulls the mix
    /// (tests; routing the mix elsewhere).</summary>
    Loopback,

    /// <summary>No sound at all: the samples are consumed on the output's clock at the slaved rate (a machine
    /// with no device; CI).</summary>
    Null,
}

/// <summary>Audio slaved to a timeline. Each service step goes by one reading of the output's clock — a device's position (the media time of
/// the sample at its output) read together with it, before anything else the step does — and compares the audio clock with the
/// timeline at that one instant: within the hard-resync window the playback rate is nudged by at most ±0.5 % (the source's pitch,
/// a resample) so the clock converges and stays within ±10 ms; beyond it (a seek, a jump, a resume elsewhere) the output resyncs
/// hard: queue dropped, decoder seeked to the timeline, refilled. Sound plays rates from <see cref="MinRate"/> to
/// <see cref="MaxRate"/>, with the correction's room beyond either end; at any other rate, as while the timeline is paused, the
/// output holds silent. Every mode runs this one step: a device's thread (OpenAL Soft over WASAPI, PulseAudio, ALSA or
/// CoreAudio), the loopback's pull, the null output's thread. A thread steps every 5 ms, waiting on a deadline timer it makes as it
/// starts for instants on the machine's monotonic clock, so no wait reads the output's clock. The null output's playhead is a
/// function of its clock — the media time at the instant its rate was last set, plus the time since at that rate, never run back
/// by a clock read before its last step — so a step consumes the whole frames up to its instant and carries the part of a frame
/// after them: no step loses or invents a frame, wherever the clock steps. While the timeline is paused the playhead holds at the
/// paused media time; a step whose frames span more than the hard-resync window passes them by a seek, so no step decodes more than
/// the window.
/// <para>A step asks the file under no lock: it says under the output's gate what it needs, reads with the gate free, and hands over under the gate
/// what it read, if that is still what plays: the clock is read again for each block then, and the timeline asked for the volume at that instant. So no
/// caller waits for a file, however long the system holds a read of a share that does not answer. An
/// output's thread that is in a file as the next sound comes is left there, and a new one serves the output from then on; the one left ends, and
/// closes its decoder if that was disposed meanwhile, as its read returns. An output leaves no more threads behind than there are decoders
/// its caller let it play that are not closed (<see cref="FfmpegAudioDecoder.Closed"/>): bounding those bounds the threads.</para>
/// <para>Where the file says its sound has ended, as a film's may long before its picture, the output waits, silent and beside the timeline. The end is
/// known once sound was heard to it from the file's first packet on, and one ask from there or beyond gave nothing: the file is asked nothing more
/// then. Any other place that gave nothing is asked about again after a quarter of a second, a half, one and so on, always twice as long: in two
/// recordings joined into one file what a place gives depends on where the file was entered, and sound may follow. Where an ask has ended a silence,
/// or a look has found the file written to, and looks are rare, any place is asked four times a second until it has been silent for twice as long as
/// then, the time the output held for the timeline not counted. A file that failed to read, or ends before it says,
/// is never taken to have ended: it is asked about again a twentieth of a second after, and then twice as long each time, but for no longer than the last
/// such ask takes at a megabyte a second, nor than a sixty-fourth of the silence, a second at most. So a share that does not answer, which gives no byte,
/// is asked as often as at first until it does, and the sound beyond a place that cannot be read, or at one that can be read again, is heard at most
/// that much late, and by what an ask there fails for. Where an ask reads tens of megabytes the wait is as long as it takes at fifty megabytes a second
/// instead, though never more than an eighth of the silence. An ask that read on past where every one before it had broken off may be behind the damage
/// and have found no way in: the next few are made as soon as the first. Whatever is believed, a jump of the timeline asks at once.</para>
/// <para>Where a place gave nothing and the reading did not break off, a file that is written to meanwhile is asked again sooner than that. Whether it is
/// written to is told by its size, asked for through the open file, and by its time, asked for by its path, which a share may take long to answer though
/// it reads quickly. So both are asked only while the output waits, in a step of its own, and each no more than a twentieth of the time: never on the way
/// to sound, and never while the reading is broken off. A share that is gone may hold such a question long after it reads again, and there the asks
/// themselves find that it is back, or that a copy goes on.</para>
/// <para>The decoder is the caller's; this class only reads it, one step at a time. The caller may dispose it at any time, best once the output was
/// stopped or plays another.</para></summary>
public sealed unsafe class AudioOut : IDisposable
{
    public const int BlockFrames = 480;
    public const int QueueBlocks = 4;
    public const double MaxCorrection = 0.005;

    /// <summary>The slowest rate sound plays (its pitch may go <see cref="MaxCorrection"/> below it to steer).</summary>
    public const double MinRate = 0.5;

    /// <summary>The fastest rate sound plays (its pitch may go <see cref="MaxCorrection"/> above it to steer).</summary>
    public const double MaxRate = 2.0;

    private const int AlFormatStereoFloat32 = 0x10011;
    private const int AlcFormatChannelsSoft = 0x1990;
    private const int AlcFormatTypeSoft = 0x1991;
    private const int AlcStereoSoft = 0x1501;
    private const int AlcFloatSoft = 0x1406;
    private const int AlcFrequency = 0x1007;
    private const int AlSampleOffsetLatencySoft = 0x1200;

    /// <summary>How long the feeder waits after one service step before the next (ns, on its cadence clock).</summary>
    private const long FeedPeriodNs = 5_000_000;

    /// <summary>How long after a place gave nothing it is asked about again, where that is not known to be the sound's end; twice as long each time
    /// after. A file that is being written to, and goes on giving nothing, is asked no more often than this.</summary>
    private const long FirstAgainNs = 250_000_000;

    /// <summary>How long after an ask that broke off, or ended short of what the file says, the same is asked again at first: as soon as a playhead
    /// that left the sound behind is noticed, so that a share that was gone for a moment is heard as it comes back.</summary>
    private const long BrokeAgainNs = 50_000_000;

    /// <summary>The waits after such asks double, but none is longer than this for each byte the ask read, a megabyte a second: one that costs little
    /// goes on being made often.</summary>
    private const long AgainNsPerByte = 1_000;

    /// <summary>Nor is a wait longer than this part of the silence so far, a second at most, whatever the ask read: sound may follow a place that cannot
    /// be read, or the place may be read again, and an ask made close behind the damage may find no way in where the next one does.</summary>
    private const long SilencesPerAgain = 64;
    private const long MostOfSilenceNs = 1_000_000_000;

    /// <summary>Only an ask that reads tens of megabytes may be waited after for longer than that: this long for each byte, 50 megabytes a second, and an
    /// eighth of the silence at most.</summary>
    private const long RestNsPerByte = 20;
    private const long SilencesPerRest = 8;

    /// <summary>How many asks follow without a longer wait than the first on one that read on past where those before it had broken off. Some of
    /// the asks that land close behind the damage find no way in, seldom several in a row; and each may read the file up to there again: so a few.</summary>
    private const int ShortAgains = 4;

    /// <summary>How long the output waits at least before it looks whether the file was written to, and from one look to the next.</summary>
    private const long LookAfterNs = 50_000_000;

    /// <summary>How long the output waits at least before it first asks when the file was written, by its path: a loop or a seek leaves most ends of a
    /// sound before that, and how long a share takes over such an answer is not known until it has given one.</summary>
    private const long FirstByPathNs = 300_000_000;

    /// <summary>For how many times as long as the last silence that an ask ended, or a look found the file written to in, a place that gives nothing is
    /// asked about with no longer waits between, where the system is slow to say when the file was written and so is seldom asked: a file the player
    /// catches up with time after time may have more as soon as the last time.</summary>
    private const long GapsLike = 2;

    /// <summary>How many times as long as the last look took the output waits before the next: who seeks out of the end waits for one under way.</summary>
    private const long LookRests = 20;

    /// <summary>How long <see cref="Dispose"/> waits for a read under way: one of a file that answers is over by then.</summary>
    private static readonly TimeSpan ReadEnds = TimeSpan.FromSeconds(1);

    private static readonly Lock GlobalContextGate = LockWaits.Prepared();

    private readonly Lock _gate = new(); // held for no file, ever
    private readonly uint[] _buffers = new uint[QueueBlocks];
    private readonly Queue<uint> _free = new(QueueBlocks);
    private readonly Queue<(uint Buffer, long Frames)> _queued = new(QueueBlocks);
    private readonly ManualResetEventSlim _stopFeeder = new(false);
    private readonly Device* _device;
    private readonly Context* _context;
    private readonly delegate* unmanaged[Cdecl]<Context*, byte> _setThreadContext;
    private readonly delegate* unmanaged[Cdecl]<Device*, void*, int, void> _renderSamples;
    private readonly delegate* unmanaged[Cdecl]<uint, int, long*, void> _getSourceI64;
    private readonly uint _source;
    private readonly IMonoClock _clock;
    private readonly IMonoClock _cadence;
    private readonly Func<IDeadlineTimer> _timers;

    private Thread? _feeder;      // the output's thread, or none (the loopback, a pulled null output)
    private bool _feederReads;    // it is in a file
    private long _readingSinceNs = -1;
    private Voice? _voice;        // what plays
    private bool _started;
    private bool _paused;
    private long _headSample;     // output sample index of the first queued buffer's first frame
    private long _nullPosition;   // null mode: the frames consumed (the sample at the output)
    private long _nullBaseNs;     // null mode: the instant the playhead's rate was last set
    private double _nullBaseMediaNs; // null mode: the playhead's media time at that instant
    private double _nullHeadNs;   // null mode: the playhead's media time at _nullAtNs
    private long _nullAtNs;       // null mode: the latest instant a step put the playhead at
    private double _pitch = 1;
    private float _volume = 1;
    private bool _volumeDirty;
    private long _resyncs;
    private double _lastErrorMs;
    private long _framesFed;
    private bool _disposed;

    /// <param name="cadence">The clock the feeder's waits are on (the machine's monotonic clock by default), never the output's.</param>
    /// <param name="timers">Makes the feeder's deadline timer, on its thread as it starts (the thread disposes it); null:
    /// <see cref="ThreadClaims.CreateTimer"/> on <paramref name="cadence"/>.</param>
    private AudioOut(AudioOutMode mode, string status, Device* device, Context* context, IMonoClock clock, bool feeder = true,
        IMonoClock? cadence = null, Func<IDeadlineTimer>? timers = null)
    {
        Mode = mode;
        Status = status;
        _device = device;
        _context = context;
        _clock = clock;
        var paced = cadence ?? MonoClock.Instance;
        _cadence = paced;
        _timers = timers ?? (() => ThreadClaims.CreateTimer(paced));
        // The feeder steps under the gate on its deadlines while readers take it too: a first wait allocates nothing.
        LockWaits.Prepare(_gate);
        if (mode != AudioOutMode.Null)
        {
            var alc = OpenAlLibrary.Alc;
            _setThreadContext = (delegate* unmanaged[Cdecl]<Context*, byte>)alc.GetProcAddress(null, "alcSetThreadContext");
            _renderSamples = (delegate* unmanaged[Cdecl]<Device*, void*, int, void>)alc.GetProcAddress(null, "alcRenderSamplesSOFT");
            using (Use())
            {
                var al = OpenAlLibrary.Al;
                _getSourceI64 = (delegate* unmanaged[Cdecl]<uint, int, long*, void>)al.GetProcAddress("alGetSourcei64vSOFT");
                _source = al.GenSource();
                fixed (uint* b = _buffers)
                    al.GenBuffers(QueueBlocks, b);
                foreach (var b in _buffers)
                    _free.Enqueue(b);
            }
        }
        if (mode != AudioOutMode.Loopback && feeder)
        {
            lock (_gate)
                StartFeederLocked();
        }
    }

    public AudioOutMode Mode { get; }

    /// <summary>The device's name, or why the output is the null one.</summary>
    public string Status { get; }

    /// <summary>The clock a service step reads as it begins: the instant the timeline is asked about (and, for the null output, the
    /// instant its playhead is at). A step that reads the file reads it again as it hands over each block.</summary>
    public IMonoClock Clock => _clock;

    /// <summary>The playback rate applied now (the timeline's rate × the correction).</summary>
    public double Pitch
    {
        get
        {
            lock (_gate)
                return _pitch;
        }
    }

    /// <summary>True when sound plays <paramref name="rate"/> (<see cref="MinRate"/> to <see cref="MaxRate"/>).</summary>
    public static bool Plays(double rate) => rate is >= MinRate and <= MaxRate;

    /// <summary>Hard resyncs so far (jumps, seeks, resumes elsewhere).</summary>
    public long Resyncs => Interlocked.Read(ref _resyncs);

    /// <summary>Audio clock minus timeline at the last service step, milliseconds.</summary>
    public double LastErrorMs
    {
        get
        {
            lock (_gate)
                return _lastErrorMs;
        }
    }

    /// <summary>Frames handed to the output (queued, or consumed by the null output).</summary>
    public long FramesFed => Interlocked.Read(ref _framesFed);

    /// <summary>The instant of the output's clock since which a step is in the file of what plays, or -1 while none is: in one that answers a step is
    /// for milliseconds. Read from any thread; it waits for nothing.</summary>
    public long ReadingSinceNs => Interlocked.Read(ref _readingSinceNs);

    /// <summary>The window within which the clock is steered by rate; beyond it the output resyncs hard.</summary>
    public long HardResyncNs { get; init; } = 50_000_000;

    /// <summary>The correction per second of error (1.0: a 5 ms error asks for the full 0.5 %).</summary>
    public double Gain { get; init; } = 1.0;

    public float Volume
    {
        get
        {
            lock (_gate)
                return _volume;
        }
        set
        {
            lock (_gate)
            {
                var volume = Math.Clamp(value, 0f, 4f);
                _volumeDirty |= volume != _volume;
                _volume = volume;
            }
        }
    }

    /// <summary>Opens the default (or a named) OpenAL Soft device, serviced on <paramref name="clock"/> (the process's monotonic
    /// clock by default); when there is none the output is the null one on that clock and <see cref="Status"/> says why.</summary>
    public static AudioOut OpenDevice(string? deviceName = null, IMonoClock? clock = null) => OpenDevice(deviceName, OpenAlLibrary.Current, clock);

    /// <summary><see cref="OpenDevice(string?, IMonoClock?)"/> given the process's OpenAL load (a failed load is the null output
    /// with its words). Every output speaks through the process's one load, so a loaded state must be that one.</summary>
    internal static AudioOut OpenDevice(string? deviceName, OpenAlLibrary.State library, IMonoClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(library);
        var on = clock ?? MonoClock.Instance;
        if (library.Handle == 0)
            return OpenNull(library.Words, on);
        if (!ReferenceEquals(library, OpenAlLibrary.Current))
            throw new ArgumentException("an output opens only through the process's OpenAL load", nameof(library));
        var device = OpenAlLibrary.Alc.OpenDevice(deviceName!);
        if (device is null)
            return OpenNull("no audio device" + (deviceName is null ? "" : " named " + deviceName), on);
        var context = OpenAlLibrary.Alc.CreateContext(device, null);
        if (context is null)
        {
            OpenAlLibrary.Alc.CloseDevice(device);
            return OpenNull("the audio device refused a context", on);
        }
        return new AudioOut(AudioOutMode.Device, deviceName ?? "default device", device, context, on);
    }

    /// <summary>Opens OpenAL Soft's loopback device (float stereo 48 kHz), serviced on <paramref name="clock"/> (the process's
    /// monotonic clock by default): the mix is pulled by <see cref="Render"/>. Throws <see cref="InvalidOperationException"/>
    /// with the reason when no OpenAL loads or the loopback device cannot open.</summary>
    public static AudioOut OpenLoopback(IMonoClock? clock = null)
    {
        if (!OpenAlLibrary.Loaded)
            throw new InvalidOperationException(OpenAlLibrary.Words);
        var alc = OpenAlLibrary.Alc;
        var open = (delegate* unmanaged[Cdecl]<byte*, Device*>)alc.GetProcAddress(null, "alcLoopbackOpenDeviceSOFT");
        if (open is null)
            throw new InvalidOperationException("this OpenAL has no loopback device (ALC_SOFT_loopback)");
        var device = open(null);
        if (device is null)
            throw new InvalidOperationException("the loopback device did not open");
        var attributes = stackalloc int[] { AlcFormatChannelsSoft, AlcStereoSoft, AlcFormatTypeSoft, AlcFloatSoft, AlcFrequency, FfmpegAudioDecoder.SampleRate, 0 };
        var context = alc.CreateContext(device, attributes);
        if (context is null)
        {
            alc.CloseDevice(device);
            throw new InvalidOperationException("the loopback device refused float stereo at 48 kHz");
        }
        return new AudioOut(AudioOutMode.Loopback, "loopback", device, context, clock ?? MonoClock.Instance);
    }

    /// <summary>An output with no sound: samples are consumed on the clock at the slaved rate.</summary>
    public static AudioOut OpenNull(string why = "no sound requested", IMonoClock? clock = null) =>
        new(AudioOutMode.Null, why, null, null, clock ?? MonoClock.Instance);

    /// <summary>A null output with no thread of its own: each service step is a call of <see cref="Service"/> (tests: every step at
    /// an instant the test sets).</summary>
    internal static AudioOut OpenNullPulled(string why, IMonoClock clock) => new(AudioOutMode.Null, why, null, null, clock, feeder: false);

    /// <summary>A null output whose feeder waits on the timer <paramref name="timers"/> makes on its thread, for instants on
    /// <paramref name="cadence"/> (tests: every wait of the feeder seen, and its cadence moved by the test's timer).</summary>
    internal static AudioOut OpenNullPaced(string why, IMonoClock clock, IMonoClock cadence, Func<IDeadlineTimer> timers) =>
        new(AudioOutMode.Null, why, null, null, clock, feeder: true, cadence, timers);

    /// <summary>One service step of a pulled null output.</summary>
    internal void Service()
    {
        if (Mode != AudioOutMode.Null || _feeder is not null)
            throw new InvalidOperationException("Service steps a pulled null output only");
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
        Step();
    }

    /// <summary>Plays a decoder slaved to a timeline (replacing what played). The first service step syncs
    /// hard to the timeline. It waits for no file: a thread still in the one before is left there.</summary>
    public void Play(FfmpegAudioDecoder decoder, IAudioTimeline timeline)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            StopLocked();
            _voice = new Voice(decoder, timeline);
            if (_feederReads)
                StartFeederLocked();
        }
    }

    /// <summary>Stops and lets go of the decoder; a read of it under way ends by itself, and nothing of it is heard.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            if (!_disposed)
                StopLocked();
        }
    }

    /// <summary>The media time of the sample at the output now (or −1 when nothing plays): a device's read with its context current
    /// on the calling thread.</summary>
    public long AudioClockNs
    {
        get
        {
            lock (_gate)
            {
                if (_voice is null || !_started)
                    return -1;
                using (Use())
                    return ClockLocked();
            }
        }
    }

    /// <summary>Loopback only: one service step, then the mix of <c>output.Length / 2</c> stereo frames.</summary>
    public void Render(Span<float> output)
    {
        if (Mode != AudioOutMode.Loopback)
            throw new InvalidOperationException("Render pulls a loopback output only");
        Step();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using (Use())
            {
                fixed (float* p = output)
                    _renderSamples(_device, p, output.Length / FfmpegAudioDecoder.Channels);
            }
        }
    }

    /// <summary>Loopback only: the device plays <c>output.Length / 2</c> stereo frames of the mix with no service step (tests: a device
    /// that plays on while a step runs).</summary>
    internal void Pull(Span<float> output)
    {
        if (Mode != AudioOutMode.Loopback)
            throw new InvalidOperationException("Pull mixes a loopback output only");
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            fixed (float* p = output)
                _renderSamples(_device, p, output.Length / FfmpegAudioDecoder.Channels);
        }
    }

    /// <summary>Silences the output and closes its device. It waits no longer than a second for a file, and not at all for one that has
    /// not answered for a second already: a thread still in one then ends as its read returns, and touches nothing of the output.</summary>
    public void Dispose()
    {
        Thread? feeder;
        bool reads;
        bool answers;
        lock (_gate)
        {
            if (_disposed)
                return;
            answers = ReadingSinceNs is var since && (since < 0 || _clock.NowNs - since <= ReadEnds.Ticks * TimeSpan.NanosecondsPerTick);
            StopLocked();
            _disposed = true;
            (feeder, reads) = (_feeder, _feederReads);
        }
        _stopFeeder.Set();
        // Disposed, the output sends no thread into a file any more: one that is in none ends at once. A read that has already taken longer than one of
        // a file that answers is waited for no further.
        if (!reads)
            feeder?.Join();
        else if (answers)
            feeder?.Join(ReadEnds);
        lock (_gate)
        {
            if (Mode != AudioOutMode.Null)
            {
                using (Use())
                {
                    var al = OpenAlLibrary.Al;
                    al.SourceStop(_source);
                    al.SetSourceProperty(_source, SourceInteger.Buffer, 0);
                    al.DeleteSource(_source);
                    fixed (uint* b = _buffers)
                        al.DeleteBuffers(QueueBlocks, b);
                }
                var alc = OpenAlLibrary.Alc;
                if (_setThreadContext is null)
                {
                    lock (GlobalContextGate)
                        alc.MakeContextCurrent(null);
                }
                alc.DestroyContext(_context);
                alc.CloseDevice(_device);
            }
        }
        _stopFeeder.Dispose();
    }

    // ---- the service step: what it needs under _gate with the context current, the file under no lock ----------

    // What plays. Its plain fields are a step's own, and one step at a time is in it (Reading, under _gate).
    private sealed class Voice(FfmpegAudioDecoder decoder, IAudioTimeline timeline)
    {
        private bool _heard;                    // something was heard since the last seek
        private bool _played;                   // something was heard since the timeline last jumped
        private long _ends = long.MaxValue;     // the sample the file's sound ended at, heard from its first packet on
        private bool _ended;                    // an ask from there on gave nothing: that is its end
        private long _nothing = long.MaxValue;  // from here on it gave nothing, and may yet: it is asked again at _againNs
        private long _againNs;
        private long _againInNs;
        private long _askedNs;                  // the instant it was last asked for a place
        private long _seekFrom;                 // what the decoder had read of the file before that
        private long _cost;                     // the bytes that asks which gave nothing have read of late
        private long _most;                     // the most that one ask of this silence that broke off has read
        private long _gotOnNs;                  // how long the silence was as such an ask last got further than every one before it
        private int _shortly;                   // so many asks more are made without a longer wait than the first, for that
        private long _idleNs;                   // how long after that a file that was written to is asked again: nothing, until such asks give nothing
        private bool _wrote;                    // the next ask is one of a file that was written to, or looked at for the first time
        private bool _broke;                    // the last read broke off: what is there by now the asks themselves find
        private bool _breaks;                   // this silence began so, or had an ask that broke off: that sound came after it does not say that the file grows
        private bool _silent;                   // the output waits since _silentNs, and no ask from there on gave anything
        private long _silentNs;                 // moved on by every time the timeline was held since
        private long _gapNs;                    // how long the last silence was when an ask ended it or a look found the file written to
        private long? _size;                    // the file's size as last said by the system, and when it was written; null before it has said any
        private long? _time;
        private Rest _sizeRests = new(0, LookAfterNs); // from the last look at its size, or the silence's begin
        private Rest _timeRests = new(0, FirstByPathNs); // and at its time
        private (long MediaNs, long AtNs, double Rate, bool Held) _was; // where the timeline was at the last step, and whether sound was held for it

        public FfmpegAudioDecoder Decoder => decoder;

        public IAudioTimeline Timeline => timeline;

        /// <summary>One block, its own: a read that returns late writes into nothing that plays.</summary>
        public float[] Block { get; } = new float[BlockFrames * FfmpegAudioDecoder.Channels];

        /// <summary>A step is in the decoder.</summary>
        public bool Reading { get; set; }

        /// <summary>The output waits at a place the file has no sound at: the decoder stands elsewhere.</summary>
        public bool Waits { get; private set; }

        /// <summary>From here on the output waits. An ask in between that gave nothing begins no silence anew: the looks rest on.</summary>
        public void Wait(long atNs)
        {
            Waits = true;
            if (_silent)
                return;
            (_silent, _silentNs, _breaks) = (true, atNs, _broke);
            (_most, _gotOnNs, _shortly) = (0, 0, 0);
            (_sizeRests, _timeRests) = (_sizeRests with { SinceNs = atNs }, _timeRests with { SinceNs = atNs });
        }

        /// <summary>Whether the output has waited long enough for a look at the file, and the last one is long enough ago. Never while the reading is broken
        /// off: a share that is gone may hold such an ask long after it reads again, and every ask for sound and every seek with it.</summary>
        public bool MayLook(long atNs) => !_broke && (_sizeRests.IsOver(atNs) || _timeRests.IsOver(atNs));

        /// <summary>Whether the file is asked for nothing at a place, at an instant.</summary>
        public bool NothingAt(long sample, long atNs) => (_ended && sample >= _ends) || (sample >= _nothing && atNs < _againNs);

        /// <summary>Whether the file had no sound from before a place on when it was last asked: to ask there again is no resync.</summary>
        public bool PastItsEnd(long sample) => sample >= Math.Min(_ends, _nothing);

        /// <summary>The timeline is here at a step. Where it did not come by going on, a person or the show put it there: the file is asked, whatever is
        /// believed of its end.</summary>
        public void At(TimelinePosition now, long atNs, long windowNs)
        {
            // While it is held nothing could be heard whatever the file had: that says nothing of how long there was no more of it.
            if (_was.Held)
                _silentNs += atNs - _was.AtNs;
            if (Math.Abs(now.MediaNs - _was.MediaNs - (atNs - _was.AtNs) * _was.Rate) > windowNs)
            {
                AskAgain(atNs, beyond: SampleAt(now.MediaNs) >= _ends);
                (_played, _silent, _idleNs, _cost) = (false, false, 0, 0);
            }
            _was = (now.MediaNs, atNs, now.Running ? now.Rate : 0, !now.Running || !Plays(now.Rate));
        }

        public void Seek(long mediaNs, long atNs)
        {
            _askedNs = atNs;
            _seekFrom = decoder.BytesRead;
            decoder.Seek(mediaNs);
            _heard = false;
            Waits = false;
        }

        /// <summary>Looks whether the file was written to since the last look: it may have more sound then.</summary>
        public void Look(long atNs, IMonoClock clock)
        {
            // What was written after the last ask and before the first look at either, no look tells: that ask is made once more. A place the timeline was
            // put at that is asked about again by itself needs none.
            var first = _ended || _played;
            var grows = false;
            var asks = false;
            var from = atNs;
            // Where the system does not say, the last it said stands: an answer that failed is no writing, nor is the next one that does not.
            if (_sizeRests.IsOver(atNs))
            {
                if (decoder.Size is { } size)
                {
                    (grows, asks) = (_size is { } was && was != size, _size is null && first);
                    _size = size;
                }
                _sizeRests = Rest.After(from, clock.NowNs);
                from = clock.NowNs;
            }
            if (_timeRests.IsOver(atNs))
            {
                if (decoder.WrittenAt() is { } time)
                {
                    grows |= _time is { } was && was != time;
                    asks |= _time is null && first;
                    _time = time;
                }
                _timeRests = Rest.After(from, clock.NowNs);
            }
            if (grows)
                _gapNs = Math.Max(_gapNs, atNs - _silentNs);
            if (grows || asks)
            {
                _wrote = true;
                AskAgain(_askedNs + _idleNs, beyond: true);
            }
        }

        /// <summary>What a read that gave so many frames says of the sound's end. Silence inside the file is frames too; only an end gives none.</summary>
        public void Gave(long frames, long atNs)
        {
            var here = decoder.PositionSamples;
            if (frames > 0)
            {
                _heard = _played = true;
                if (_silent)
                {
                    (_silent, _gapNs) = (false, atNs - _silentNs);
                    // A file that gave nothing and then more is being written to: the first look at the time need wait no longer than any other. Of one
                    // that broke off and reads again that is not known, and its next end is most likely left by a loop or a seek.
                    if (_time is null && !_breaks)
                        _timeRests = _timeRests with { ForNs = LookAfterNs };
                }
                (_nothing, _againInNs, _idleNs, _cost) = (long.MaxValue, 0, 0, 0);
                // A coder may end a few samples later when it was set down in the file's middle: that is the same end.
                if (here > _ends && here - _ends > BlockFrames)
                    (_ends, _ended) = (long.MaxValue, false);
            }
            // Where the reading broke off or the file is short of what it says, that is never its sound's end.
            var broke = decoder.EndOfStream && decoder.Problem.Length > 0;
            // A silence that is no break any more is looked at no sooner than one that begins here.
            if (_broke && !broke)
                (_sizeRests, _timeRests) = (_sizeRests.NotBefore(atNs + LookAfterNs), _timeRests.NotBefore(atNs + FirstByPathNs));
            _broke = broke;
            _breaks |= broke;
            if (!decoder.EndOfStream)
                return;
            if (broke)
                (_ends, _ended) = (long.MaxValue, false);
            if (!broke && _heard && _ends == long.MaxValue && decoder.FromFirstPacket)
                _ends = here;
            else if (_heard)
                (_nothing, _againNs) = (here, atNs);
            else
            {
                Wait(atNs);
                if (_wrote)
                    _idleNs = Math.Clamp(_idleNs * 2, LookAfterNs, FirstAgainNs);
                _wrote = false;
                // Where the looks come often enough they tell it, and cost no read.
                var soon = _timeRests.ForNs > FirstAgainNs && atNs - _silentNs < _gapNs * GapsLike;
                if (here >= _ends && !soon)
                {
                    _ended = true;
                    return;
                }
                _nothing = Math.Min(_nothing, here);
                // What such a place costs to ask says how soon it may be asked again: nothing while a share does not answer, and up to the whole file
                // where the way to a place is searched for in it. An ask after one that read to the break may find itself there and read nothing:
                // the cost goes by halves, so it stands for the two of them.
                var read = ReadSinceSeek();
                _cost = Math.Max(read, _cost / 2);
                _againInNs = broke ? Math.Max(BrokeAgainNs, Math.Min(_againInNs * 2, MostAgainNs(atNs - _silentNs)))
                    : soon ? FirstAgainNs : Math.Max(FirstAgainNs, _againInNs * 2);
                _againNs = atNs + (broke && GetsOn(read, atNs - _silentNs) ? BrokeAgainNs : _againInNs);
            }
        }

        // Whether an ask that broke off, or one of the few before it, read on past where every one before had broken off: the place can be read by then, and
        // a next ask soon finds the way in. Where each ask gets further than the one before that counts again only after as long a silence once more.
        private bool GetsOn(long read, long silentNs)
        {
            if (read > _most && silentNs >= _gotOnNs * 2)
                (_gotOnNs, _shortly) = (Math.Max(silentNs, FirstAgainNs), ShortAgains);
            _most = Math.Max(_most, read);
            return _shortly > 0 && _shortly-- > 0;
        }

        // The longest wait after an ask that broke off, for what it cost and how long it was silent for.
        private long MostAgainNs(long silentNs) => Math.Min(_cost * AgainNsPerByte,
            Math.Max(Math.Min(silentNs / SilencesPerAgain, MostOfSilenceNs), Math.Min(silentNs / SilencesPerRest, _cost * RestNsPerByte)));

        // What the ask since the last seek read of the file. A decoder that opened it anew for that counts from there.
        private long ReadSinceSeek() => decoder.BytesRead is var now && now >= _seekFrom ? now - _seekFrom : now;

        // What gave nothing is asked about once more, from an instant on, and then as if for the first time: what lies beyond the sound's end too, or not.
        private void AskAgain(long fromNs, bool beyond)
        {
            if (_ended && beyond)
                (_nothing, _ended) = (Math.Min(_nothing, _ends), false);
            (_againNs, _againInNs) = (fromNs, 0);
        }

        // How long the system is not asked again after an instant: so many times as long as its last answer took.
        private readonly record struct Rest(long SinceNs, long ForNs)
        {
            public static Rest After(long fromNs, long toNs) => new(toNs, Math.Max(LookAfterNs, (toNs - fromNs) * LookRests));

            public bool IsOver(long atNs) => atNs - SinceNs >= ForNs;

            public Rest NotBefore(long atNs) => this with { SinceNs = Math.Max(SinceNs, atNs - ForNs) };
        }
    }

    // What a step asks of the file, at its instant: to pass so many frames up to a sample (the null output), then to go to a place, then to fill the
    // queue from there or from where it stands; or only whether it was written to.
    private readonly record struct Ask(long AtNs, long Pass = 0, long PassTo = 0, bool Sync = false, long MediaNs = 0, double Rate = 1,
        bool Fill = false, bool Look = false)
    {
        public bool IsNone => Pass == 0 && !Sync && !Fill && !Look;
    }

    // One service step. Answers whether the calling thread goes on serving the output: not once it is disposed, nor one that was replaced.
    private bool Step()
    {
        Voice? voice;
        Ask ask;
        lock (_gate)
        {
            if (_disposed)
                return false;
            voice = _voice;
            if (voice is null || voice.Reading)
                return true;
            using (Use())
                ask = PlanLocked(voice);
            if (ask.IsNone)
                return true;
            if (!voice.Decoder.Hold())
            {
                // Its owner disposed it, or a read it was played for before has not ended: silent, and synced anew once it can be read.
                if (_started)
                    SilenceLocked();
                return true;
            }
            voice.Reading = true;
            _feederReads |= Thread.CurrentThread == _feeder;
            Interlocked.Exchange(ref _readingSinceNs, ask.AtNs);
        }
        try
        {
            Carry(voice, ask);
        }
        finally
        {
            // Before the thread is said to be out of the file: this may close it.
            voice.Decoder.Release();
            lock (_gate)
            {
                voice.Reading = false;
                if (Thread.CurrentThread == _feeder)
                    _feederReads = false;
                if (voice == _voice)
                    Interlocked.Exchange(ref _readingSinceNs, -1);
            }
        }
        return !Volatile.Read(ref _disposed) && Thread.CurrentThread == Volatile.Read(ref _feeder);
    }

    // What the step does at its one instant, and what it needs of the file for it.
    private Ask PlanLocked(Voice voice)
    {
        // The one instant of this step, read right after a device's position and before anything else: the timeline is asked about
        // it, the device's position is compared there, and the null output's playhead is there.
        var played = Mode == AudioOutMode.Null ? 0 : DevicePositionLocked();
        var at = _clock.NowNs;
        var now = voice.Timeline.At(at);
        ApplyVolumeLocked();
        voice.At(now, at, HardResyncNs);
        if (!now.Running || !Plays(now.Rate))
            return HoldLocked(voice, now, at);
        if (!_started)
            return SyncLocked(now, at, pass: 0, counted: false);
        if (_paused)
        {
            // The playhead held while the output held: it runs on from here.
            _paused = false;
            _nullAtNs = Math.Max(at, _nullAtNs);
            _nullBaseNs = _nullAtNs;
            _nullBaseMediaNs = _nullHeadNs;
            if (Mode != AudioOutMode.Null)
                OpenAlLibrary.Al.SourcePlay(_source);
        }
        var pass = 0L;
        if (Mode == AudioOutMode.Null)
        {
            pass = AdvanceNullLocked(at);
            played = (long)Math.Round(_nullHeadNs);
        }
        var error = played - now.MediaNs;
        _lastErrorMs = error / 1e6;
        var place = SampleAt(now.MediaNs);
        var off = Math.Abs(error) > HardResyncNs;
        // What a device holds of the sound's end is played before the output waits.
        if (voice.NothingAt(place, at)
            && (voice.Waits || off || (Mode == AudioOutMode.Null ? voice.NothingAt(_nullPosition - pass, at) : _queued.Count == 0)))
            return WaitLocked(voice, place, now.Rate, error, off, at);
        if (off || voice.Waits)
            return SyncLocked(now, at, pass, counted: !voice.PastItsEnd(place));
        SteerLocked(now.Rate, error);
        if (Mode == AudioOutMode.Null)
            return new Ask(at, pass, _nullPosition);
        if (_free.Count > 0)
            return new Ask(at, Fill: true);
        StartLocked();
        return default;
    }

    // The timeline does not run, or runs at a rate sound does not play: the output holds silent. The null output's playhead holds
    // at a paused timeline's media time: a step plays it on to there (consuming the whole frames before it) when that is ahead of
    // it within the hard-resync window, so the step that resumes finds the audio clock on the timeline; it never runs back.
    private Ask HoldLocked(Voice voice, TimelinePosition now, long at)
    {
        if (!_started)
            return default;
        if (!_paused)
        {
            _paused = true;
            if (Mode != AudioOutMode.Null)
                OpenAlLibrary.Al.SourcePause(_source);
        }
        if (Mode != AudioOutMode.Null || now.Running)
            return default;
        var ahead = now.MediaNs - _nullHeadNs;
        if (ahead <= 0 || ahead > HardResyncNs)
            return default;
        _nullHeadNs = now.MediaNs;
        _nullAtNs = Math.Max(at, _nullAtNs);
        var pass = PassNullLocked();
        return voice.Waits ? default : new Ask(at, pass, _nullPosition);
    }

    // The output goes to the timeline's place by a seek: a device's queue once that is made, the null output's playhead at once.
    private Ask SyncLocked(TimelinePosition now, long at, long pass, bool counted)
    {
        if (counted)
            Interlocked.Increment(ref _resyncs);
        var passTo = _nullPosition;
        if (Mode == AudioOutMode.Null)
            PlaceLocked(SampleAt(now.MediaNs), now.Rate, at);
        return new Ask(at, pass, passTo, Sync: true, now.MediaNs, now.Rate, Fill: Mode != AudioOutMode.Null);
    }

    // The file has no sound where the timeline is: the output is silent beside it, and only looks now and then whether the file is written to.
    private Ask WaitLocked(Voice voice, long place, double rate, long error, bool off, long at)
    {
        if (!voice.Waits)
            voice.Wait(at);
        if (Mode != AudioOutMode.Null && _queued.Count > 0)
            EmptyLocked();
        if (Mode != AudioOutMode.Null || off)
            PlaceLocked(place, rate, at);
        else
            SteerLocked(rate, error);
        return voice.MayLook(at) ? new Ask(at, Look: true) : default;
    }

    // The output stands at a sample from an instant on.
    private void PlaceLocked(long sample, double rate, long at)
    {
        _headSample = sample;
        _nullPosition = sample;
        _nullHeadNs = sample * 1e9 / FfmpegAudioDecoder.SampleRate;
        _nullAtNs = at;
        _nullBaseNs = at;
        _nullBaseMediaNs = _nullHeadNs;
        _started = true;
        _paused = false;
        _lastErrorMs = 0;
        SetPitchLocked(rate);
    }

    // The rate is in the range sound plays, so the pitch stays within its correction of that range.
    private void SteerLocked(double rate, long error) =>
        SetPitchLocked(rate * (1 - Math.Clamp(error / 1e9 * Gain, -MaxCorrection, MaxCorrection)));

    // The sample a seek to a media time goes to.
    private static long SampleAt(long mediaNs) => Math.Max(0, FfmpegAudioDecoder.NsToSample(mediaNs));

    // What a step asked of the file, done under no lock: however long it takes, it holds nobody but the thread it runs on. What comes of it is
    // handed over while its sound still plays, block by block.
    private void Carry(Voice voice, in Ask ask)
    {
        var decoder = voice.Decoder;
        if (ask.Look)
        {
            voice.Look(ask.AtNs, _clock);
            return;
        }
        if (ask.Pass > 0)
            Pass(voice, ask);
        if (ask.Sync)
        {
            voice.Seek(ask.MediaNs, ask.AtNs);
            lock (_gate)
            {
                if (voice != _voice)
                    return;
                if (Mode != AudioOutMode.Null)
                {
                    using (Use())
                    {
                        PlaceLocked(decoder.PositionSamples, ask.Rate, ask.AtNs);
                        EmptyLocked();
                    }
                }
            }
        }
        var more = ask.Fill;
        while (more)
        {
            var n = decoder.Read(voice.Block);
            voice.Gave(n, ask.AtNs);
            lock (_gate)
            {
                if (voice != _voice)
                    return;
                using (Use())
                {
                    // However long the read took: what it gave sounds as loud as the timeline has it now, and not where that has stopped since.
                    var now = voice.Timeline.At(_clock.NowNs);
                    ApplyVolumeLocked();
                    if (n > 0)
                        QueueLocked(voice.Block, n);
                    more = n > 0 && _free.Count > 0;
                    if (!more && now.Running && Plays(now.Rate))
                        StartLocked();
                }
            }
        }
    }

    // The null output's frames consumed. Frames spanning more than the hard-resync window (a thread that did not step for that long) are passed by
    // a seek, never decoded inside one step.
    private void Pass(Voice voice, in Ask ask)
    {
        var decoder = voice.Decoder;
        long done;
        if (ask.Pass > FfmpegAudioDecoder.NsToSample(HardResyncNs))
        {
            voice.Seek(FfmpegAudioDecoder.SampleToNs(ask.PassTo), ask.AtNs);
            done = decoder.DurationNs > 0
                ? Math.Clamp(FfmpegAudioDecoder.NsToSample(decoder.DurationNs) - (ask.PassTo - ask.Pass), 0, ask.Pass) : ask.Pass;
        }
        else
        {
            done = decoder.Skip(ask.Pass);
            voice.Gave(done, ask.AtNs);
        }
        lock (_gate)
        {
            if (voice == _voice)
                Interlocked.Add(ref _framesFed, done);
        }
    }

    // The volume as last set, which a timeline may do as it is asked: before anything that is to be at it is queued or begins.
    private void ApplyVolumeLocked()
    {
        if (!_volumeDirty || Mode == AudioOutMode.Null)
            return;
        OpenAlLibrary.Al.SetSourceProperty(_source, SourceFloat.Gain, _volume);
        _volumeDirty = false;
    }

    // A new rate from the null output's playhead on: it runs on from where it is at its instant (its step has consumed up to it),
    // so the part of a frame it holds carries over.
    private void SetPitchLocked(double pitch)
    {
        if (Math.Abs(pitch - _pitch) < 1e-7)
            return;
        _pitch = pitch;
        if (Mode != AudioOutMode.Null)
        {
            OpenAlLibrary.Al.SetSourceProperty(_source, SourceFloat.Pitch, (float)pitch);
            return;
        }
        _nullBaseNs = _nullAtNs;
        _nullBaseMediaNs = _nullHeadNs;
    }

    // A device's position now: its played buffers unqueued, then the media time of the sample at its output.
    private long DevicePositionLocked()
    {
        ReclaimLocked();
        return ClockLocked();
    }

    // Unqueues played buffers; the queue's head moves on by their frames.
    private void ReclaimLocked()
    {
        var al = OpenAlLibrary.Al;
        al.GetSourceProperty(_source, GetSourceInteger.BuffersProcessed, out int processed);
        while (processed-- > 0 && _queued.Count > 0)
        {
            var (buffer, frames) = _queued.Dequeue();
            var b = buffer;
            al.SourceUnqueueBuffers(_source, 1, &b);
            _headSample += frames;
            _free.Enqueue(buffer);
        }
    }

    private void QueueLocked(float[] block, int frames)
    {
        var al = OpenAlLibrary.Al;
        var buffer = _free.Dequeue();
        fixed (float* p = block)
            al.BufferData(buffer, (BufferFormat)AlFormatStereoFloat32, p, frames * FfmpegAudioDecoder.Channels * sizeof(float), FfmpegAudioDecoder.SampleRate);
        al.SourceQueueBuffers(_source, 1, &buffer);
        _queued.Enqueue((buffer, frames));
        Interlocked.Add(ref _framesFed, frames);
    }

    // A queue that ran dry plays again once it holds something.
    private void StartLocked()
    {
        var al = OpenAlLibrary.Al;
        al.GetSourceProperty(_source, GetSourceInteger.SourceState, out int state);
        if (state != (int)SourceState.Playing && !_paused && _queued.Count > 0)
            al.SourcePlay(_source);
    }

    // The source stops, its queue dropped: detaching the buffer list unqueues everything, played or not.
    private void EmptyLocked()
    {
        var al = OpenAlLibrary.Al;
        al.SourceStop(_source);
        al.SetSourceProperty(_source, SourceInteger.Buffer, 0);
        while (_queued.Count > 0)
            _free.Enqueue(_queued.Dequeue().Buffer);
    }

    // The null output's playhead at instant at: the media time at its base plus the time since at its rate. A clock read at or
    // before the playhead's instant leaves it where it is. Answers the frames to consume for it.
    private long AdvanceNullLocked(long at)
    {
        if (at <= _nullAtNs)
            return 0;
        _nullAtNs = at;
        _nullHeadNs = _nullBaseMediaNs + (at - _nullBaseNs) * _pitch;
        return PassNullLocked();
    }

    // The whole frames before the null output's playhead, which count as consumed from here on; what is less than a frame stays in the playhead
    // for the next step.
    private long PassNullLocked()
    {
        var whole = (long)Math.Floor(_nullHeadNs * FfmpegAudioDecoder.SampleRate / 1e9);
        var gap = whole - _nullPosition;
        if (gap <= 0)
            return 0;
        _nullPosition = whole;
        return gap;
    }

    // The media time of the sample at the output: the queue head plus the source's offset into the queue, less
    // what the device still has to play when it can say (AL_SOFT_source_latency).
    private long ClockLocked()
    {
        if (Mode == AudioOutMode.Null)
            return (long)Math.Round(_nullHeadNs);
        if (_getSourceI64 is not null)
        {
            var values = stackalloc long[2];
            _getSourceI64(_source, AlSampleOffsetLatencySoft, values);
            var offsetFrames = values[0] / (double)(1L << 32);
            var latencyNs = Mode == AudioOutMode.Device ? values[1] : 0;
            return FfmpegAudioDecoder.SampleToNs(_headSample) + (long)Math.Round(offsetFrames * 1e9 / FfmpegAudioDecoder.SampleRate) - (long)(latencyNs * _pitch);
        }
        OpenAlLibrary.Al.GetSourceProperty(_source, GetSourceInteger.SampleOffset, out int offset);
        return FfmpegAudioDecoder.SampleToNs(_headSample + offset);
    }

    private void StopLocked()
    {
        if (_started)
            SilenceLocked();
        _voice = null;
        Interlocked.Exchange(ref _readingSinceNs, -1);
    }

    // Nothing sounds: what plays next, or again, syncs anew.
    private void SilenceLocked()
    {
        if (Mode != AudioOutMode.Null)
        {
            using (Use())
                EmptyLocked();
        }
        _started = false;
        _paused = false;
    }

    // ---- threads and contexts ---------------------------------------------------------------------------

    // The output's thread, or the next one where that is in a file.
    private void StartFeederLocked()
    {
        _feederReads = false;
        _feeder = new Thread(Feed) { IsBackground = true, Name = "audio out", Priority = ThreadPriority.AboveNormal };
        _feeder.Start();
    }

    // The thread has no context current outside a step's locked parts: one that is left in a file holds nothing of the output's.
    private void Feed()
    {
        using var claim = Core.Machine.ThreadClaims.Claim(Core.Machine.ThreadRole.Audio);
        // The feeder's waits are on its cadence clock, never the output's, which only a service step reads.
        using var timer = _timers();
        var stop = _stopFeeder.WaitHandle;
        while (timer.WaitUntil(_cadence.NowNs + FeedPeriodNs, stop))
        {
            if (!Step())
                break;
        }
    }

    // Makes this output's context current for the calling thread (thread-local where OpenAL Soft offers it,
    // otherwise process-wide under a global lock) until the scope ends. The null output has none.
    private ContextScope Use()
    {
        if (Mode == AudioOutMode.Null)
            return default;
        if (_setThreadContext is not null)
        {
            _setThreadContext(_context);
            return new ContextScope(this);
        }
        GlobalContextGate.Enter();
        OpenAlLibrary.Alc.MakeContextCurrent(_context);
        return new ContextScope(null, global: true);
    }

    private readonly struct ContextScope(AudioOut? owner, bool global = false) : IDisposable
    {
        public void Dispose()
        {
            if (global)
                GlobalContextGate.Exit();
            else if (owner is not null)
                owner._setThreadContext(null);
        }
    }
}
