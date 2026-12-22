using PlayMap.Core.Fleet;
using PlayMap.Core.Machine;
using PlayMap.Supervisor.Policy;
using PlayMap.Supervisor.Status;

namespace PlayMap.Supervisor.Tests.Policy;

/// <summary><see cref="SupervisorCore"/> on a manual clock: the backoff, the freeze rule on the engine's heartbeat (still shown frames stop
/// it, moving ones never do, a record that stands still stops it after 10 s of steps the supervisor ran on time, closed outputs or no
/// record never do), a step that ran late deciding nothing at any length and however the holds add up, a start and a rebuild exempt within
/// the budget and frozen past it, the five-in-ten-minutes stop, adoption, a person's hold and resume — each asserted by the action, the
/// state and the status fields.</summary>
public sealed class SupervisorTests
{
    private const long S = 1_000_000_000;

    /// <summary>The supervisor's monotonic clock, in nanoseconds, moved by hand.</summary>
    private sealed class ManualClock(long now = 0)
    {
        public long Now { get; private set; } = now;

        public long Advance(long by)
        {
            Now += by;
            return Now;
        }
    }

    private static long _stamp;

    private static SupervisorFacts Session(bool alive) => new(true, alive);

    /// <summary>A heartbeat written since the step before: the GPU runs, <paramref name="frames"/> shown in all.</summary>
    private static SupervisorFacts Running(long frames, long epoch = 1, bool open = true) => Beat(GpuPhase.Running, frames, epoch, open);

    private static SupervisorFacts Beat(GpuPhase phase, long frames = 0, long epoch = 1, bool open = true)
    {
        var stamp = Interlocked.Increment(ref _stamp);
        return new(true, true, new EngineBeatRecord(4120, stamp, stamp, frames, frames, open ? 1 : 0, phase, epoch));
    }

    [Fact]
    public void TheBackoffDoublesFromOneSecondToThirty()
    {
        var p = SupervisorPolicy.Default;
        Assert.Equal(new[] { 1, 2, 4, 8, 16, 30, 30 }, Enumerable.Range(0, 7).Select(i => (int)p.Backoff(i).TotalSeconds));
    }

    [Fact]
    public void NoSessionStartsNothingAndASessionStartsTheEngine()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        Assert.Equal(SupervisorAction.None, core.Step(0, new SupervisorFacts(false, false)));
        Assert.Equal(SupervisorState.WaitingForSession, core.State);
        Assert.Equal(SupervisorAction.Start, core.Step(S, Session(false)));
        Assert.Equal(SupervisorState.Starting, core.State);
        Assert.Equal(SupervisorAction.None, core.Step(2 * S, Session(true)));
        Assert.Equal(SupervisorState.Running, core.State);
    }

    [Fact]
    public void AnEngineThatExitsIsRestartedAfterTheBackoffDoublingEachTime()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        Assert.Equal(SupervisorAction.Start, core.Step(clock.Now, Session(false)));
        var starts = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            clock.Advance(S / 2);
            Assert.Equal(SupervisorAction.None, core.Step(clock.Now, Session(false)));
            Assert.Equal(SupervisorState.Backoff, core.State);
            Assert.Equal("the engine exited", core.LastCause);
            var exited = clock.Now;
            while (core.Step(clock.Advance(S / 10), Session(false)) != SupervisorAction.Start)
                Assert.True(clock.Now - exited < 40 * S);
            starts.Add((clock.Now - exited) / (S / 10));
        }
        // 1 s, 2 s, 4 s, 8 s after each exit, to the tenth of a second the manual clock steps.
        Assert.Equal(new long[] { 10, 20, 40, 80 }, starts);
        Assert.Equal(4, core.Restarts);
    }

    [Fact]
    public void FiveRestartsInTenMinutesStopTheTryingUntilResume()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(false));
        for (var i = 0; i < 5; i++)
        {
            core.Step(clock.Advance(S), Session(false));
            var waited = 0;
            while (core.Step(clock.Advance(S), Session(false)) != SupervisorAction.Start)
                Assert.True(++waited < 60);
        }
        Assert.Equal(5, core.Restarts);
        Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S), Session(false)));
        Assert.Equal(SupervisorState.StoppedTooManyRestarts, core.State);
        Assert.Contains("5 restarts in 10 minutes: the supervisor stopped trying", core.LastCause, StringComparison.Ordinal);
        Assert.Equal("stopped-too-many-restarts", SupervisorStatusWords.Of(core, 0, 1).State);
        for (var i = 0; i < 100; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S), Session(false)));
        Assert.True(core.Resume());
        Assert.Equal(0, core.Restarts);
        Assert.Equal(SupervisorAction.Start, core.Step(clock.Advance(S), Session(false)));
    }

    [Fact]
    public void RestartsOutsideTheWindowAreForgotten()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(false));
        for (var i = 0; i < 12; i++)
        {
            // Each run lasts three minutes: never five exits within ten minutes.
            core.Step(clock.Advance(180 * S), Session(true));
            core.Step(clock.Advance(S), Session(false));
            var waited = 0;
            while (core.Step(clock.Advance(S), Session(false)) != SupervisorAction.Start)
                Assert.True(++waited < 60);
            Assert.NotEqual(SupervisorState.StoppedTooManyRestarts, core.State);
        }
        Assert.InRange(core.Restarts, 1, 4);
    }

    [Fact]
    public void ARunningEngineIsAdoptedNeverStartedTwice()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        Assert.Equal(SupervisorAction.None, core.Step(0, Session(true)));
        Assert.Equal(SupervisorState.Running, core.State);
        Assert.Equal(SupervisorAction.None, core.Step(S, Running(100)));
    }

    [Fact]
    public void ShownFramesThatStandStillWhileTheGpuRunsStopTheEngineThenTerminateAfterTheGrace()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(true));
        var frames = 0L;
        for (var i = 0; i < 20; i++)
        {
            frames += 30;
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), Running(frames)));
        }
        Assert.True(core.FreezeRuleActive);
        Assert.StartsWith("active: open outputs' shown frames may stand still 3 s", core.FreezeRule, StringComparison.Ordinal);
        var stopped = clock.Now;
        SupervisorAction a;
        while ((a = core.Step(clock.Advance(S / 2), Running(frames))) == SupervisorAction.None)
            Assert.True(clock.Now - stopped <= 3 * S);
        Assert.Equal(SupervisorAction.RequestStop, a);
        Assert.Equal(3 * S, clock.Now - stopped);
        Assert.Equal(SupervisorState.Stopping, core.State);
        Assert.Equal("frozen: shown frames stood at 600 for 3 s while the GPU ran", core.LastCause);
        // The grace: 5 s for the normal stop, then termination.
        for (var i = 0; i < 9; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), Running(frames)));
        Assert.Equal(SupervisorAction.Terminate, core.Step(clock.Advance(S / 2), Running(frames)));
        // It ends: a restart after the backoff, the cause kept.
        Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), Session(false)));
        Assert.Equal(SupervisorState.Backoff, core.State);
        Assert.Equal(1, core.Restarts);
        Assert.Equal("frozen: shown frames stood at 600 for 3 s while the GPU ran", core.LastCause);
    }

    private const long Ms = 1_000_000;

    /// <summary>The supervisor's margin, as the core states it.</summary>
    private const long Margin = 500 * Ms;

    /// <summary>An adopted engine whose heartbeat is read every half second for 10 s, its shown frames moving while an output is open: the
    /// freeze rule watches, the last record written at 10 s.</summary>
    private static (SupervisorCore Core, ManualClock Clock, SupervisorFacts Last) TenSecondsOfFrames(bool open = true)
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(true));
        SupervisorFacts last = default;
        for (var i = 1; i <= 20; i++)
        {
            last = Running(open ? i * 30 : 0, open: open);
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), last));
        }
        Assert.True(core.FreezeRuleActive);
        Assert.Equal(10 * S, clock.Now);
        return (core, clock, last);
    }

    [Fact]
    public void ASlowPictureThatMovesNeverStopsTheEngine()
    {
        // A frame every 2 s: three steps in four read the record they had read, and each new one shows another picture.
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(true));
        SupervisorFacts last = default;
        for (var i = 0; i < 80; i++)
        {
            if (i % 4 == 0)
                last = Running(i);
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), last));
        }
        Assert.Equal(SupervisorState.Running, core.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARecordThatStandsStillOrIsNotSeenForTenSecondsOfOnTimeStepsStopsTheEngine(bool seen)
    {
        var (core, clock, last) = TenSecondsOfFrames();
        var silent = seen ? last : Session(true);
        var from = clock.Now;
        SupervisorAction a;
        while ((a = core.Step(clock.Advance(S / 2), silent with { LateNs = 20 * Ms })) == SupervisorAction.None)
            Assert.True(clock.Now - from < 10 * S);
        Assert.Equal(SupervisorAction.RequestStop, a);
        Assert.Equal(10 * S, clock.Now - from);
        Assert.False(core.LastStepHeld);
        Assert.Equal(0, core.HeldSteps);
        Assert.Equal("no frame drawn for 10 s of on-time steps (the last heartbeat said the GPU ran with 1 output open, shown frames at 600)", core.LastCause);
    }

    [Theory]
    // One hold of H ms: the step that ends it reads the record as the hold left it (standing still, or fresh), and decides nothing.
    [InlineData(9_400, false)]
    [InlineData(12_000, false)]
    [InlineData(3_600_000, false)]
    [InlineData(9_400, true)]
    [InlineData(12_000, true)]
    [InlineData(3_600_000, true)]
    public void AHoldFollowedByAFreshRecordStopsNothing(int holdMs, bool freshAtOnce)
    {
        var (core, clock, last) = TenSecondsOfFrames();
        var hold = holdMs * Ms;
        Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2 + hold), (freshAtOnce ? Running(630) : last) with { LateNs = hold }));
        Assert.Equal(SupervisorState.Running, core.State);
        Assert.Equal("", core.LastCause);
        Assert.True(core.LastStepHeld);
        Assert.Equal(1, core.HeldSteps);
        Assert.StartsWith("the supervisor was held: ", core.LastHeld, StringComparison.Ordinal);
        Assert.EndsWith("so it decides nothing", core.LastHeld, StringComparison.Ordinal);
        for (var i = 1; i <= 10; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), Running(630 + i * 30)));
        Assert.False(core.LastStepHeld);
        Assert.Equal(SupervisorState.Running, core.State);
    }

    [Fact]
    public void AHeldStepThatReadsTheSameShownFramesCountsNoneOfItsTimeAsAFrozenPicture()
    {
        var (core, clock, _) = TenSecondsOfFrames();
        Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2 + 20 * S), Running(600) with { LateNs = 20 * S }));
        // Frozen in truth: stopped after 3 s of steps on time, and the cause says what the hold was.
        var from = clock.Now;
        while (core.Step(clock.Advance(S / 2), Running(600)) == SupervisorAction.None)
            Assert.True(clock.Now - from < 3 * S);
        Assert.Equal(3 * S, clock.Now - from);
        Assert.Equal("frozen: shown frames stood at 600 for 3 s while the GPU ran, beside 20.5 s the supervisor was held", core.LastCause);
    }

    [Fact]
    public void HoldsNeitherAddToTheSilenceNorClearWhatWasCounted()
    {
        var (core, clock, last) = TenSecondsOfFrames();
        for (var i = 0; i < 12; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), last));
        // Two holds of 5 s after 6 s of silence counted: their time is the supervisor's, and the 6 s stand.
        for (var i = 0; i < 2; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(5 * S), last with { LateNs = 5 * S - S / 2 }));
        Assert.True(core.LastStepHeld);
        Assert.Equal(2, core.HeldSteps);
        var from = clock.Now;
        SupervisorAction a;
        while ((a = core.Step(clock.Advance(S / 2), last)) == SupervisorAction.None)
            Assert.True(clock.Now - from < 4 * S);
        Assert.Equal(SupervisorAction.RequestStop, a);
        Assert.Equal(4 * S, clock.Now - from);
        Assert.Equal(
            "no frame drawn for 10 s of on-time steps, beside 10 s the supervisor was held (the last heartbeat said the GPU ran with 1 output open, shown frames at 600)",
            core.LastCause);
    }

    [Theory]
    // A step up to the margin late is the supervisor on time; a nanosecond more is the supervisor held.
    [InlineData(0, true)]
    [InlineData(Margin, true)]
    [InlineData(Margin + 1, false)]
    public void TheMarginDividesTheSupervisorOnTimeFromTheSupervisorHeld(long late, bool stops)
    {
        Assert.Equal(TimeSpan.FromTicks(Margin / 100), SupervisorCore.HeldMargin);
        var (core, clock, last) = TenSecondsOfFrames();
        var stopped = false;
        for (var i = 0; i < 40 && !stopped; i++)
            stopped = core.Step(clock.Advance(S / 2), last with { LateNs = late }) == SupervisorAction.RequestStop;
        Assert.Equal(stops, stopped);
        Assert.Equal(!stops, core.LastStepHeld);
    }

    [Fact]
    public void AnEngineWhoseRenderLoopEndedIsNotReadAsSilent()
    {
        var (core, clock, _) = TenSecondsOfFrames();
        var ended = Beat(GpuPhase.Unknown, 600);
        for (var i = 0; i < 100; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), ended));
        Assert.False(core.FreezeRuleActive);
        Assert.Equal("the engine reports no GPU phase: the freeze rule waits for it", SupervisorStatusWords.Of(core, 7, 1).FreezeRule);
    }

    [Fact]
    public void AnOutputThatClosesAsAnotherOpensStartsTheCountAgain()
    {
        var (core, clock, _) = TenSecondsOfFrames();
        for (var i = 0; i < 5; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), Running(600)));
        var moved = Running(600);
        moved = moved with { Beat = moved.Beat!.Value with { ShownChanged = 601 } };
        Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), moved));
        Assert.Equal(SupervisorState.Running, core.State);
    }

    [Fact]
    public void AnEngineThatWritesNoHeartbeatIsNeverStoppedAndTheStatusSaysSo()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(true));
        for (var i = 0; i < 200; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), Session(true)));
        Assert.False(core.FreezeRuleActive);
        Assert.Equal("the engine writes no heartbeat: the freeze rule waits for it", core.FreezeRule);
        Assert.Equal("the engine writes no heartbeat: the freeze rule waits for it", SupervisorStatusWords.Of(core, 7, 1).FreezeRule);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClosedOutputsNeverReadAsFrozen(bool written)
    {
        var (core, clock, last) = TenSecondsOfFrames(open: false);
        for (var i = 0; i < 100; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), written ? Running(0, open: false) : last));
        Assert.Equal(SupervisorState.Running, core.State);
    }

    [Theory]
    [InlineData(GpuPhase.Starting, "starting")]
    [InlineData(GpuPhase.Rebuilding, "rebuilding")]
    public void AStartOrARebuildIsExemptWithinItsBudgetAndFrozenPastIt(GpuPhase phase, string word)
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock(10 * S);
        core.Step(clock.Now, Session(true));
        // 30 s of the phase while the first good frame is unmeasured, its record written once: no stop at 30 s, a stop past it.
        var once = Beat(phase, epoch: 2);
        Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), once));
        var since = clock.Now;
        while (clock.Now - since < 30 * S)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), once));
        Assert.Equal("exempt while " + word + ", up to 30 s (the rebuild's first good frame is unmeasured on a real node)", core.FreezeRule);
        Assert.Equal(SupervisorAction.RequestStop, core.Step(clock.Advance(S / 2), once));
        Assert.Equal($"the GPU stayed {word} for 30.5 s, past its budget of 30 s (the rebuild's first good frame is unmeasured on a real node)", core.LastCause);
    }

    [Fact]
    public void AMeasuredFirstGoodFrameSetsTheStaleTimeAndTheBudgetToFourOfIt()
    {
        var p = SupervisorPolicy.Default with { FirstGoodFrame = TimeSpan.FromSeconds(2) };
        Assert.Equal(TimeSpan.FromSeconds(8), p.StaleTime);
        Assert.Equal(TimeSpan.FromSeconds(8), p.PhaseBudget);
        Assert.Equal(TimeSpan.FromSeconds(3), (SupervisorPolicy.Default with { FirstGoodFrame = TimeSpan.FromMilliseconds(500) }).StaleTime);
        var core = new SupervisorCore(p);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(true));
        core.Step(clock.Advance(S / 2), Running(5));
        var from = clock.Now;
        while (core.Step(clock.Advance(S / 2), Running(5)) == SupervisorAction.None)
            Assert.True(clock.Now - from <= 8 * S);
        Assert.Equal(8 * S, clock.Now - from);
    }

    [Fact]
    public void ANewEpochAfterARebuildStartsTheCountAgain()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(true));
        core.Step(clock.Advance(S / 2), Running(500, epoch: 1));
        core.Step(clock.Advance(S / 2), Beat(GpuPhase.Rebuilding, epoch: 2));
        // The new device's count starts at 0 and moves: no stop, though it is lower than the old device's.
        for (var i = 1; i <= 20; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S / 2), Running(i * 30, epoch: 2)));
        Assert.Equal(SupervisorState.Running, core.State);
    }

    [Fact]
    public void APersonsHoldStopsTheEngineAndNothingStartsItUntilResume()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(true));
        Assert.Equal(SupervisorAction.RequestStop, core.Hold(clock.Advance(S), "stopped by a person"));
        Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S), Session(false)));
        Assert.Equal(SupervisorState.Held, core.State);
        Assert.Equal(0, core.Restarts);
        for (var i = 0; i < 100; i++)
            Assert.Equal(SupervisorAction.None, core.Step(clock.Advance(S), Session(false)));
        Assert.Equal("held", SupervisorStatusWords.Of(core, 0, 1).State);
        Assert.True(core.Resume());
        Assert.False(core.Resume());
        Assert.Equal(SupervisorAction.Start, core.Step(clock.Advance(S), Session(false)));
    }

    [Theory]
    // A stop pending: the event stays set until the engine is gone, whatever the step answered, so an engine that looks at it
    // between steps, or starts waiting after it was set, still sees it.
    [InlineData(SupervisorAction.RequestStop, SupervisorState.Stopping, true, false)]
    [InlineData(SupervisorAction.None, SupervisorState.Stopping, true, false)]
    [InlineData(SupervisorAction.Terminate, SupervisorState.Stopping, true, false)]
    [InlineData(SupervisorAction.None, SupervisorState.Stopping, false, false)]
    // An engine running with no stop pending: nothing to clear.
    [InlineData(SupervisorAction.None, SupervisorState.Running, true, false)]
    // No engine and no stop pending: cleared; and always before a start, so a new engine never sees an old stop.
    [InlineData(SupervisorAction.None, SupervisorState.Backoff, false, true)]
    [InlineData(SupervisorAction.None, SupervisorState.Held, false, true)]
    [InlineData(SupervisorAction.Start, SupervisorState.Starting, false, true)]
    public void TheStopEventIsClearedOnlyWhenNoStopIsPending(SupervisorAction action, SupervisorState state, bool alive, bool reset) =>
        Assert.Equal(reset, SupervisorCore.ShouldResetStopEvent(action, state, alive));

    [Theory]
    [InlineData("S-1-5-18", true)]
    [InlineData("S-1-5-32-544", true)]
    [InlineData("S-1-5-21-1000-2000-3000-1001", false)]
    [InlineData("S-1-1-0", false)]
    [InlineData("", false)]
    public void AStopEventIsUsedOnlyWhenSystemOrAdministratorsMadeIt(string owner, bool kept) =>
        Assert.Equal(kept, PlayMap.Supervisor.Install.MachinePlan.StopEventOwnerTrusted(owner));

    [Fact]
    public void AStopAskedOfARunningEngineStaysSetThroughEveryStepOfItsGrace()
    {
        var core = new SupervisorCore(SupervisorPolicy.Default);
        var clock = new ManualClock();
        core.Step(clock.Now, Session(false));
        core.Step(clock.Advance(S), Session(true));
        var asked = core.Hold(clock.Advance(S), "stopped by a person");
        Assert.Equal(SupervisorAction.RequestStop, asked);
        Assert.False(SupervisorCore.ShouldResetStopEvent(asked, core.State, true));
        // Every half-second step of the grace, the engine still alive: never cleared.
        for (var i = 0; i < 9; i++)
        {
            var action = core.Step(clock.Advance(S / 2), Session(true));
            Assert.Equal(SupervisorAction.None, action);
            Assert.False(SupervisorCore.ShouldResetStopEvent(action, core.State, true));
        }
        // The engine stopped within its grace: held, and the event cleared for the next engine.
        var after = core.Step(clock.Advance(S / 2), Session(false));
        Assert.Equal(SupervisorState.Held, core.State);
        Assert.True(SupervisorCore.ShouldResetStopEvent(after, core.State, false));
    }

    [Fact]
    public void TheSupervisorCardListsEveryStateTheStatusFileSays()
    {
        // The desk's Supervisor card (tests/fixtures/state/install.cards.json, written by the engine's fixture test) lights each state the
        // supervisor writes, and no other: the block's light and the preflight row are held to the card's for each of them.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PlayMap.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        using var cards = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "tests", "fixtures", "state", "install.cards.json")));
        var light = cards.RootElement.EnumerateArray().Single(c => c.GetProperty("title").GetString() == "Supervisor").GetProperty("light");
        var listed = new[] { "red", "amber", "green" }.SelectMany(w => light.GetProperty(w).EnumerateArray().Select(e => e.GetString()!)).Order(StringComparer.Ordinal);
        var written = Enum.GetValues<SupervisorState>().Select(SupervisorStatusWords.Word).Order(StringComparer.Ordinal);
        Assert.Equal(written, listed);
    }
}
