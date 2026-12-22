using System.Globalization;
using PlayMap.Core.Fleet;
using PlayMap.Core.Machine;

namespace PlayMap.Supervisor.Policy;

/// <summary>What the supervisor is doing about the engine.</summary>
public enum SupervisorState
{
    /// <summary>No show user's session to start the engine in.</summary>
    WaitingForSession,
    /// <summary>An engine was started and is coming up.</summary>
    Starting,
    /// <summary>An engine runs (started or adopted).</summary>
    Running,
    /// <summary>The engine was asked to stop (frozen, or a person asked); it is terminated after the grace.</summary>
    Stopping,
    /// <summary>The engine stopped; the next start waits out the backoff.</summary>
    Backoff,
    /// <summary>Five restarts in ten minutes: nothing is started until <c>resume</c>.</summary>
    StoppedTooManyRestarts,
    /// <summary>A person stopped the engine: nothing is started until <c>resume</c>.</summary>
    Held,
}

/// <summary>What the supervisor does after a step.</summary>
public enum SupervisorAction
{
    None,
    /// <summary>Start the engine in the show user's session.</summary>
    Start,
    /// <summary>Set the engine's stop event: a normal stop.</summary>
    RequestStop,
    /// <summary>End the engine's process: the grace has passed.</summary>
    Terminate,
}

/// <summary>What the supervisor saw at one step: whether a show session is there and the engine runs, the engine's heartbeat as it read
/// it (<see cref="EngineBeat"/>; null when the engine has no section, has written nothing yet, or the record names another process), and
/// how long after it was due (one tick after the step before began) the step read it, on the supervisor's own monotonic clock: by that
/// alone the supervisor tells its own hold from the engine's silence.</summary>
public readonly record struct SupervisorFacts(bool ShowSessionActive, bool EngineAlive, EngineBeatRecord? Beat = null, long LateNs = 0);

/// <summary>Pure: given the time on a monotonic clock (ns) and what it observed, what the supervisor does next. It restarts an engine
/// that exits with backoff and stops trying after too many restarts in the window. It stops an engine whose heartbeat goes on while its
/// open outputs' shown frames stand still for the stale time, or whose heartbeat, having said the GPU ran with an output open, does not
/// move for <c>BeatSilent</c> (10 s) — each counted over steps the supervisor ran on time; never one that writes no heartbeat, never one
/// with no output open, never during a start or a rebuild within its budget. A step the supervisor ran late
/// (<see cref="HeldMargin"/>) decides nothing and adds nothing: a hold of any length, a machine asleep among them, is the supervisor's
/// and not the engine's. The cost: on a machine so busy that the supervisor is late at every step, a truly frozen engine is caught only
/// once the supervisor has run on time for as long. Every stop and restart keeps its cause in words, which name only what the engine
/// wrote.</summary>
public sealed class SupervisorCore
{
    private const long NsPerTick = 100;

    private readonly SupervisorPolicy _policy;
    private readonly Queue<long> _restarts = new();
    private int _failures;
    private long _startedAtNs = -1;
    private long _dueNs;
    private long _stopAtNs;
    private EngineBeatRecord? _beat;
    private long _stillNs;
    private long _silentNs;
    private long _phaseNs;
    private long _heldNs;
    private long _lastStepNs;
    private SupervisorState _afterStop = SupervisorState.Backoff;

    public SupervisorCore(SupervisorPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        _policy = policy;
    }

    public SupervisorState State { get; private set; } = SupervisorState.WaitingForSession;

    /// <summary>How long after its due time a step may read the heartbeat and still be a supervisor that ran on time: one tick of the step
    /// loop (500 ms), since a step more than a tick late missed a tick. Set equal to a tick, not measured on a real node.</summary>
    public static readonly TimeSpan HeldMargin = TimeSpan.FromMilliseconds(500);

    /// <summary>The freeze rule's words while the engine has written no heartbeat.</summary>
    public const string WaitsForBeat = "the engine writes no heartbeat: the freeze rule waits for it";

    /// <summary>The freeze rule's words while the heartbeat names no GPU phase (its render loop has ended).</summary>
    public const string WaitsForPhase = "the engine reports no GPU phase: the freeze rule waits for it";

    /// <summary>Whether the last step ran late, and so decided nothing.</summary>
    internal bool LastStepHeld { get; private set; }

    /// <summary>Steps of a watched engine that ran late since this core was made.</summary>
    internal long HeldSteps { get; private set; }

    /// <summary>What the last late step read ("" none yet).</summary>
    internal string LastHeld { get; private set; } = "";

    /// <summary>Restarts within the window now.</summary>
    public int Restarts => _restarts.Count;

    /// <summary>Why the engine last stopped or was stopped ("" none yet).</summary>
    public string LastCause { get; private set; } = "";

    /// <summary>The freeze rule as the status file says it: active, or what it waits for.</summary>
    public string FreezeRule { get; private set; } = WaitsForBeat;

    /// <summary>Whether the freeze rule watches the engine now (its heartbeat says the GPU runs, starts or rebuilds).</summary>
    public bool FreezeRuleActive { get; private set; }

    /// <summary>A person stopped the engine: a running engine is asked to stop (and terminated after the grace), and nothing starts
    /// it again until <see cref="Resume"/>.</summary>
    public SupervisorAction Hold(long nowNs, string why)
    {
        LastCause = why;
        if (State is SupervisorState.Running or SupervisorState.Starting)
        {
            BeginStop(nowNs, SupervisorState.Held);
            return SupervisorAction.RequestStop;
        }
        if (State == SupervisorState.Stopping)
            _afterStop = SupervisorState.Held;
        else
            State = SupervisorState.Held;
        return SupervisorAction.None;
    }

    /// <summary>Ends a hold or the too-many-restarts stop: the window is cleared and the next step may start the engine. False, with
    /// nothing changed, when there is neither.</summary>
    public bool Resume()
    {
        if (State == SupervisorState.Stopping && _afterStop == SupervisorState.Held)
            _afterStop = SupervisorState.Backoff;
        else if (State is SupervisorState.Held or SupervisorState.StoppedTooManyRestarts)
            State = SupervisorState.Backoff;
        else
            return false;
        _restarts.Clear();
        _failures = 0;
        _dueNs = long.MinValue;
        return true;
    }

    /// <summary>Pure: whether the engine's stop event is cleared after a step that answered <paramref name="action"/>, with the policy
    /// in <paramref name="state"/> and the engine <paramref name="engineAlive"/>. Before a start, so a new engine never sees an old
    /// stop; otherwise only when no stop is pending and no engine runs — never while one is pending, so an engine that looks at the
    /// event between steps, or starts waiting after it was set, still sees it.</summary>
    public static bool ShouldResetStopEvent(SupervisorAction action, SupervisorState state, bool engineAlive) =>
        action == SupervisorAction.Start || (state != SupervisorState.Stopping && !engineAlive);

    public SupervisorAction Step(long nowNs, in SupervisorFacts facts)
    {
        switch (State)
        {
            case SupervisorState.Stopping:
                if (!facts.EngineAlive)
                    return Exited(nowNs, facts, LastCause);
                return nowNs >= _stopAtNs ? SupervisorAction.Terminate : SupervisorAction.None;

            case SupervisorState.Starting or SupervisorState.Running:
                if (!facts.EngineAlive)
                    return Exited(nowNs, facts, "the engine exited");
                State = SupervisorState.Running;
                return Watch(nowNs, facts);

            case SupervisorState.Held or SupervisorState.StoppedTooManyRestarts:
                return SupervisorAction.None;

            default:
                if (facts.EngineAlive)
                {
                    // An engine already running (a supervisor restart, an upgrade's re-start) is adopted, never started twice.
                    Adopt(nowNs);
                    return Watch(nowNs, facts);
                }
                if (!facts.ShowSessionActive)
                {
                    State = SupervisorState.WaitingForSession;
                    return SupervisorAction.None;
                }
                if (State == SupervisorState.Backoff && nowNs < _dueNs)
                    return SupervisorAction.None;
                State = SupervisorState.Starting;
                Adopt(nowNs);
                return SupervisorAction.Start;
        }
    }

    private void Adopt(long nowNs)
    {
        if (State != SupervisorState.Starting)
            State = SupervisorState.Running;
        _startedAtNs = nowNs;
        _beat = null;
        _stillNs = _silentNs = _phaseNs = _heldNs = 0;
        _lastStepNs = nowNs;
        LastStepHeld = false;
        FreezeRuleActive = false;
        FreezeRule = WaitsForBeat;
    }

    private SupervisorAction Exited(long nowNs, in SupervisorFacts facts, string cause)
    {
        LastCause = cause;
        FreezeRuleActive = false;
        if (_afterStop == SupervisorState.Held)
        {
            _afterStop = SupervisorState.Backoff;
            State = SupervisorState.Held;
            return SupervisorAction.None;
        }
        var ran = _startedAtNs < 0 ? 0 : nowNs - _startedAtNs;
        if (ran >= _policy.HealthyRun.Ticks * NsPerTick)
            _failures = 0;
        while (_restarts.Count > 0 && nowNs - _restarts.Peek() >= _policy.RestartWindow.Ticks * NsPerTick)
            _restarts.Dequeue();
        if (_restarts.Count >= _policy.MaxRestarts)
        {
            State = SupervisorState.StoppedTooManyRestarts;
            LastCause = string.Create(CultureInfo.InvariantCulture,
                $"{cause}; {_restarts.Count} restarts in {_policy.RestartWindow.TotalMinutes:0} minutes: the supervisor stopped trying (PlayMap.Supervisor.exe resume)");
            return SupervisorAction.None;
        }
        _restarts.Enqueue(nowNs);
        _dueNs = nowNs + _policy.Backoff(_failures).Ticks * NsPerTick;
        _failures++;
        State = SupervisorState.Backoff;
        return facts.ShowSessionActive && _dueNs <= nowNs ? Step(nowNs, facts) : SupervisorAction.None;
    }

    private SupervisorAction Watch(long nowNs, in SupervisorFacts facts)
    {
        // The time since the step before counts toward a stop only when this step ran on time: a late step's time is the supervisor's.
        var counted = nowNs - _lastStepNs;
        _lastStepNs = nowNs;
        LastStepHeld = facts.LateNs > HeldMargin.Ticks * NsPerTick;
        if (LastStepHeld)
        {
            HeldSteps++;
            _heldNs += counted;
            counted = 0;
            LastHeld = string.Create(CultureInfo.InvariantCulture,
                $"the supervisor was held: the step read the heartbeat {Seconds(facts.LateNs):0.0#} s after it was due, so it decides nothing");
        }

        var before = _beat;
        var written = facts.Beat is { } read && (before is null || read.Stamp != before.Value.Stamp);
        if (written)
            _beat = facts.Beat;
        if (_beat is not { } beat)
            return SupervisorAction.None;

        if (beat.Phase is GpuPhase.Starting or GpuPhase.Rebuilding)
            return Exempt(nowNs, beat, before, counted);
        _phaseNs = 0;
        if (beat.Phase != GpuPhase.Running)
        {
            FreezeRuleActive = false;
            FreezeRule = WaitsForPhase;
            _stillNs = _silentNs = _heldNs = 0;
            return SupervisorAction.None;
        }
        FreezeRuleActive = true;
        FreezeRule = string.Create(CultureInfo.InvariantCulture,
            $"active: open outputs' shown frames may stand still {_policy.StaleTime.TotalSeconds:0.#} s while the GPU runs");

        if (!written)
        {
            // The render thread wrote no frame since the step before. With no output open there is no picture to be frozen.
            if (beat.OpenOutputs == 0)
                return SupervisorAction.None;
            _silentNs += counted;
            return counted > 0 && _silentNs >= _policy.BeatSilent.Ticks * NsPerTick
                ? Frozen(nowNs, string.Create(CultureInfo.InvariantCulture,
                    $"no frame drawn for {Seconds(_silentNs):0.#} s of on-time steps{HeldWords()} (the last heartbeat said the GPU ran with {beat.OpenOutputs} {(beat.OpenOutputs == 1 ? "output" : "outputs")} open, shown frames at {beat.ShownFrames})"))
                : SupervisorAction.None;
        }

        _silentNs = 0;
        // The count is the engine's; that it moved is read from the count and from when it last changed, so an output that closes as
        // another opens is never two equal sums. A new device epoch starts the count again.
        if (beat.OpenOutputs == 0 || before is not { } last || last.Phase != GpuPhase.Running || last.Epoch != beat.Epoch
            || last.ShownFrames != beat.ShownFrames || last.ShownChanged != beat.ShownChanged || last.OpenOutputs != beat.OpenOutputs)
        {
            _stillNs = _heldNs = 0;
            return SupervisorAction.None;
        }
        _stillNs += counted;
        return counted > 0 && _stillNs >= _policy.StaleTime.Ticks * NsPerTick
            ? Frozen(nowNs, string.Create(CultureInfo.InvariantCulture,
                $"frozen: shown frames stood at {beat.ShownFrames} for {Seconds(_stillNs):0.#} s while the GPU ran{HeldWords()}"))
            : SupervisorAction.None;
    }

    /// <summary>A start or a rebuild: no frames are expected within the phase's budget, whether or not the heartbeat goes on; past it the
    /// engine is stopped.</summary>
    private SupervisorAction Exempt(long nowNs, in EngineBeatRecord beat, in EngineBeatRecord? before, long counted)
    {
        FreezeRuleActive = true;
        FreezeRule = "exempt while " + HealthGpu.Word(beat.Phase) + ", up to " + _policy.PhaseBudgetWords;
        _stillNs = _silentNs = 0;
        if (before is not { } last || last.Phase != beat.Phase || last.Epoch != beat.Epoch)
        {
            _phaseNs = _heldNs = 0;
            return SupervisorAction.None;
        }
        _phaseNs += counted;
        return counted > 0 && _phaseNs > _policy.PhaseBudget.Ticks * NsPerTick
            ? Frozen(nowNs, string.Create(CultureInfo.InvariantCulture,
                $"the GPU stayed {HealthGpu.Word(beat.Phase)} for {Seconds(_phaseNs):0.#} s, past its budget of {_policy.PhaseBudgetWords}"))
            : SupervisorAction.None;
    }

    private static double Seconds(long ns) => ns / 1_000_000_000.0;

    private string HeldWords() => _heldNs > 0 ? string.Create(CultureInfo.InvariantCulture, $", beside {Seconds(_heldNs):0.#} s the supervisor was held") : "";

    private SupervisorAction Frozen(long nowNs, string cause)
    {
        LastCause = cause;
        BeginStop(nowNs, SupervisorState.Backoff);
        return SupervisorAction.RequestStop;
    }

    private void BeginStop(long nowNs, SupervisorState after)
    {
        _afterStop = after;
        State = SupervisorState.Stopping;
        _stopAtNs = nowNs + _policy.StopGrace.Ticks * NsPerTick;
    }
}
