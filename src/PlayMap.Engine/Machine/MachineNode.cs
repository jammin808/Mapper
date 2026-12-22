using System.Collections.Immutable;
using PlayMap.Core.Machine;
using PlayMap.Core.Threading;
using PlayMap.Core.Time;

namespace PlayMap.Engine.Machine;

/// <summary>This node's machine settings (MACHINE SET's claims and MACHINE LOCK's driver set), kept in the node's own settings file by
/// its one writer (the network host) and never in the project, and the runtimes their owners fill into the identity. Any thread.</summary>
public sealed class MachineNode
{
    private readonly Action<MachineSettings> _save;
    private MachineSettings _saved;
    private RuntimeIdentity _runtimes = RuntimeIdentity.Empty;

    public MachineNode(MachineSettings saved, Action<MachineSettings> save)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(save);
        _saved = saved;
        _save = save;
    }

    /// <summary>The settings kept now.</summary>
    public MachineSettings Saved => Volatile.Read(ref _saved);

    /// <summary>Keeps <paramref name="settings"/> (a write that fails throws, and the node keeps what it had).</summary>
    public void Save(MachineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _save(settings);
        Volatile.Write(ref _saved, settings);
        Changed?.Invoke(settings);
    }

    /// <summary>Raised after a save, on the saving thread.</summary>
    public event Action<MachineSettings>? Changed;

    /// <summary>Whether keep-awake is held now, as the platform read it back after the machine part asked (an enabled display output in
    /// the project, AWAKE ON) or let go: never what was wanted.</summary>
    public bool AwakeHeld
    {
        get => Volatile.Read(ref _awakeHeld);
        internal set => Volatile.Write(ref _awakeHeld, value);
    }

    private bool _awakeHeld;

    /// <summary>The collector's mode the GC hook holds while armed ("sustainedLowLatency"), "" when it holds none.</summary>
    public string GcHeld
    {
        get => Volatile.Read(ref _gcHeld);
        internal set => Volatile.Write(ref _gcHeld, value);
    }

    private string _gcHeld = "";

    /// <summary>The collector's pauses, counted while the machine part runs (null before it starts, and on a node without it).</summary>
    public GcPauseSummary? Pauses => _pauses?.Summary();

    private GcPauses? _pauses;

    internal void CountPauses(GcPauses? pauses) => _pauses = pauses;

    /// <summary>The runtimes their owners filled: the Direct3D 12 Agility runtime (wp3-d3d12-core), FFmpeg's build (Media), the sync
    /// board's firmware (wp3-framelock).</summary>
    public RuntimeIdentity Runtimes => Volatile.Read(ref _runtimes);

    /// <summary>An owner fills its runtime ("" leaves the field as it is).</summary>
    public void FillRuntimes(string agility = "", string ffmpeg = "", string syncFirmware = "")
    {
        RuntimeIdentity was, next;
        do
        {
            was = Runtimes;
            next = new RuntimeIdentity(agility.Length > 0 ? agility : was.Agility, ffmpeg.Length > 0 ? ffmpeg : was.Ffmpeg,
                syncFirmware.Length > 0 ? syncFirmware : was.SyncFirmware);
        }
        while (!ReferenceEquals(Interlocked.CompareExchange(ref _runtimes, next, was), was));
    }
}

/// <summary>The node's platform as the engine reads it back: every claim made through it (the process's, keep-awake's while it is asked,
/// and each role's latest thread claims) kept with what Windows answered, the kind of the last deadline timer made and every deadline
/// wait's lateness, whether keep-awake is held and the power plan as the platform read them, and the identity carrying the runtimes their
/// owners filled. It hands the platform every saved setting (<see cref="Use"/>) and otherwise changes nothing the platform does. A
/// platform that claims nothing attempts no thread claim, so none is recorded. Any thread.</summary>
public sealed class RecordedPlatform : IMachinePlatform
{
    private const int Window = 1000;

    private readonly IMachinePlatform _inner;
    private readonly IMonoClock _clock;
    private readonly Func<RuntimeIdentity> _runtimes;
    private readonly Lock _gate = new();
    private readonly List<Claim> _threads = [];
    private readonly double[] _lateUs = new double[Window];
    private ImmutableArray<Claim> _process = [];
    private string _timerMode = NoTimer;
    private volatile string _software = "";
    private int _next;
    private int _waits;

    /// <summary>The timer's mode before any deadline timer is made.</summary>
    public const string NoTimer = "none";

    public RecordedPlatform(IMachinePlatform inner, IMonoClock clock, Func<RuntimeIdentity> runtimes)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(runtimes);
        _inner = inner;
        _clock = clock;
        _runtimes = runtimes;
        // Every deadline thread records each wait's lateness under the gate while STATE reads it and the claims: a first wait for the
        // other allocates nothing.
        LockWaits.Prepare(_gate);
    }

    /// <summary>The platform underneath.</summary>
    public IMachinePlatform Inner => _inner;

    public string Name => _inner.Name;

    public string Words => _inner.Words;

    /// <summary>The renderer's name while this node draws in software, or "": the process's next claim follows it
    /// (<see cref="PlatformPolicy.ForRenderer"/>).</summary>
    public string SoftwareRenderer
    {
        get => _software;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _software = value;
        }
    }

    /// <summary>The platform's process claims under the settings as this node's renderer has them; an applied priority claim carries
    /// what drawing in software changed, or costs, in its words.</summary>
    public ImmutableArray<Claim> ClaimProcess(MachineSettings settings)
    {
        var renderer = _software;
        var words = PlatformPolicy.SoftwareWords(settings, renderer);
        var claims = _inner.ClaimProcess(PlatformPolicy.ForRenderer(settings, renderer.Length > 0));
        if (words.Length > 0)
            claims = [.. claims.Select(c => c is { What: "process.priority", Applied: true } ? c with { Words = words } : c)];
        lock (_gate)
            _process = claims;
        return claims;
    }

    /// <summary>Hands the platform the settings just saved, so each thread's next claim, the next timer, keep-awake and the facts follow
    /// them; a platform that uses none takes nothing.</summary>
    public void Use(MachineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _inner.Use(settings);
    }

    public IThreadClaim ClaimThread(ThreadRole role)
    {
        var claim = _inner.ClaimThread(role);
        // A platform that claims nothing attempted nothing: its one grey process claim already says so.
        if (_inner.Name == "none")
            return claim;
        lock (_gate)
        {
            _threads.RemoveAll(c => claim.Claims.Any(n => string.Equals(n.What, c.What, StringComparison.Ordinal)));
            _threads.AddRange(claim.Claims);
        }
        return claim;
    }

    public IDeadlineTimer CreateTimer()
    {
        var timer = _inner.CreateTimer();
        Volatile.Write(ref _timerMode, _inner.TimerMode(timer));
        return new Counted(timer, this);
    }

    /// <summary>The kind the platform made a timer of, asked of a timer this platform handed out (its own counted timer) or of one the
    /// platform underneath made.</summary>
    string IMachinePlatform.TimerMode(IDeadlineTimer timer)
    {
        ArgumentNullException.ThrowIfNull(timer);
        return _inner.TimerMode(timer is Counted counted ? counted.Inner : timer);
    }

    /// <summary>The kind of the last deadline timer made: "high" (the high-resolution waitable timer), "default" (the runtime's own wait),
    /// <see cref="NoTimer"/> before any.</summary>
    public string TimerMode => Volatile.Read(ref _timerMode);

    public IDisposable KeepAwake() => _inner.KeepAwake();

    /// <summary>Whether keep-awake is held now, as the platform reads it back: false on a platform that holds nothing.</summary>
    public bool AwakeHeld => _inner.AwakeClaim is { Applied: true };

    /// <summary>Keep-awake's claim while it is asked (applied, or refused with the words), or null.</summary>
    public Claim? AwakeClaim => _inner.AwakeClaim;

    /// <summary>The power settings as the platform last read them (the active plan's name and kind among them); unread on a platform
    /// that reads none.</summary>
    public PowerReading Power => _inner.Power;

    public NodeIdentity Identity() => _inner.Identity() with { Runtimes = _runtimes() };

    public CapabilitySnapshot Capabilities() => _inner.Capabilities();

    public ImmutableArray<MachineFact> Facts() => _inner.Facts();

    /// <summary>Every claim made so far: the process's, keep-awake's while it is asked, then each role's latest, in the order they were
    /// made.</summary>
    public ImmutableArray<Claim> Claims
    {
        get
        {
            var awake = AwakeClaim;
            lock (_gate)
                return awake is { } a ? [.. _process, a, .. _threads] : [.. _process, .. _threads];
        }
    }

    /// <summary>The deadline waits counted (at most the last 1 000) and their p99 lateness (µs; 0 before any).</summary>
    public (int Waits, double LateP99Us) Lateness
    {
        get
        {
            double[] late;
            lock (_gate)
            {
                if (_waits == 0)
                    return (0, 0);
                late = _lateUs.AsSpan(0, _waits).ToArray();
            }
            Array.Sort(late);
            return (late.Length, late[Math.Min(late.Length - 1, (int)Math.Ceiling(0.99 * late.Length) - 1)]);
        }
    }

    private void Record(double lateUs)
    {
        lock (_gate)
        {
            _lateUs[_next] = Math.Max(0, lateUs);
            _next = (_next + 1) % Window;
            _waits = Math.Min(_waits + 1, Window);
        }
    }

    public void Dispose() => _inner.Dispose();

    private sealed class Counted(IDeadlineTimer inner, RecordedPlatform owner) : IDeadlineTimer
    {
        /// <summary>The timer the platform underneath made.</summary>
        public IDeadlineTimer Inner => inner;

        public double LateP99Us => inner.LateP99Us;

        public bool WaitUntil(long monoNs, WaitHandle? cancel = null)
        {
            if (!inner.WaitUntil(monoNs, cancel))
                return false;
            owner.Record((owner._clock.NowNs - monoNs) / 1e3);
            return true;
        }

        public void Dispose() => inner.Dispose();
    }
}
