using System.Buffers;
using System.Text.Json;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Show;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Devices.Tests.Simulators;
using PlayMap.Engine.Tests.Host;
using PlayMap.Engine.Tests.Sync;

namespace PlayMap.Engine.Tests.Show;

/// <summary>The air held while a make-safe line waits for its turn, on a manual show clock with the lines heard by hand: what each line
/// makes of the room and what it never touches (the air's own state, the project, the lists), that the room does not flash as the turn
/// comes, when the light comes back, and who may hold it at all.</summary>
public sealed class AirHoldTests
{
    private const double Tolerance = 1e-6;
    private const long Ms = 1_000_000;

    private static HeldLine Hear(EngineCore engine, string line, SessionInfo? session = null)
    {
        Assert.True(WireGrammar.TryParse(line, out var parsed, out var error), error?.Reason);
        var ticket = new HeldLine(parsed, session ?? ShowRig.Remote);
        engine.Hear(ticket);
        return ticket;
    }

    private static async Task Pass(ShowRig rig, double ms)
    {
        rig.Advance(ms);
        await rig.Ticked();
    }

    /// <summary>A line heard, taken in by the lane and waited for long enough that its hold is laid; the clock stands at its start.</summary>
    private static async Task<HeldLine> Held(ShowRig rig, string line, SessionInfo? session = null)
    {
        var ticket = Hear(rig.Engine, line, session);
        await Pass(rig, 1);
        await Pass(rig, MakeSafe.TurnWaitMs);
        return ticket;
    }

    /// <summary>The line's turn, as its reader gives it.</summary>
    private static async Task<CommandReply> Turn(ShowRig rig, HeldLine ticket)
    {
        ticket.Begin();
        try
        {
            return await rig.Engine.HandleAsync(ticket.Line, ticket.Session, CancellationToken.None);
        }
        finally
        {
            ticket.Dispose();
        }
    }

    private static float Gain(ShowRig rig, string output = "op_1") => rig.Engine.AirGain(output, rig.Now);

    private static Project Two(PanicOutcome one = PanicOutcome.Black, SourceRef? look = null)
    {
        var p = ShowRig.OneScreen();
        return p with
        {
            Outputs = p.Outputs.Add(p.Outputs[0] with { Id = "op_2", Name = "Right" }),
            Show = p.Show with { Panic = look is null ? [new OutputPanicPlan("op_1", one, 1000, null)] : [new OutputPanicPlan("op_1", one, 1000, look), new OutputPanicPlan("op_2", PanicOutcome.Black, 1000, look)] },
        };
    }

    [Theory]
    [InlineData("PANIC FADE 1000", 1000, true)]
    [InlineData("PANIC NEXT FADE 400", 400, true)]
    [InlineData("PANIC HARD FADE 400", 0, true)]
    [InlineData("PANIC SAFE FADE 1000", 500, true)]
    [InlineData("BLACKOUT ON", 0, false)]
    [InlineData("BLACKOUT TOGGLE", 0, false)]
    [InlineData("MASTER 0 FADE 600", 600, true)]
    [InlineData("MASTER 0", 0, true)]
    public async Task ALineThatDarkensHoldsTheRoomDarkAndChangesNothingElse(string line, int fadeMs, bool silent)
    {
        await using var rig = new ShowRig(Two(PanicOutcome.Black, SourceRef.Solid("#FF0000")));
        await rig.Ok("PLAYLIST GO pl_show");
        var air = rig.Engine.Air;
        var project = rig.Engine.Store.Project;
        var ticket = Hear(rig.Engine, line);
        await Pass(rig, 1);
        await Pass(rig, 98);
        Assert.Null(rig.Engine.AirLevelsNow);
        await Pass(rig, 2);
        var start = rig.Now;
        foreach (var output in new[] { "op_1", "op_2" })
        {
            Assert.Equal(1.0, rig.Engine.AirGain(output, start), Tolerance);
            if (fadeMs > 0)
                Assert.Equal(0.5, rig.Engine.AirGain(output, start + fadeMs * Ms / 2), Tolerance);
            Assert.Equal(0.0, rig.Engine.AirGain(output, start + fadeMs * Ms + 1), Tolerance);
        }
        Assert.Equal(silent ? 0.0 : 1.0, rig.Engine.AirAudioGain(start + fadeMs * Ms + 1), Tolerance);
        Assert.False(rig.Engine.AirLevelsNow!.Hold("op_1", start + 1));
        Assert.Same(air, rig.Engine.Air);
        Assert.Same(project, rig.Engine.Store.Project);
        Assert.Equal("it_a", rig.Engine.Playback.Lane("pl_show")!.ItemId);
        var row = Assert.Single(rig.Engine.Journal.Recent(50), r => r.Kind == "hold");
        Assert.Equal($"held dark: {line} by Remote desk waits for its turn", row.Text);
        ticket.Dispose();
    }

    [Theory]
    [InlineData("FREEZE ON")]
    [InlineData("FREEZE TOGGLE")]
    [InlineData("PANIC FREEZE")]
    [InlineData("PANIC FX-OFF")]
    public async Task ALineThatKeepsThePictureHoldsItStillAndLit(string line)
    {
        await using var rig = new ShowRig();
        using var ticket = await Held(rig, line);
        await Pass(rig, 1);
        Assert.True(rig.Engine.AirLevelsNow!.Hold("op_1", rig.Now));
        Assert.Equal(1.0, Gain(rig), Tolerance);
        Assert.Equal(1.0, rig.Engine.AirAudioGain(rig.Now), Tolerance);
        Assert.False(rig.Engine.Air.Frozen);
        Assert.DoesNotContain(rig.Engine.Journal.Recent(50), r => r.Line == "FX BYPASS ALL ON");
    }

    [Theory]
    [InlineData("PANIC CLEAR")]
    [InlineData("BLACKOUT OFF")]
    [InlineData("MASTER 50")]
    [InlineData("MASTER 0 FADE soon")]
    [InlineData("PANIC SIDEWAYS")]
    [InlineData("PANIC FADE soon")]
    [InlineData("PANIC AT soon")]
    [InlineData("PANIC SHUTTER")]
    [InlineData("DEVICE SHUTTER nobody CLOSE")]
    public async Task ALineThatWouldNotDarkenOrThatItsOwnWordsRefuseHoldsNothing(string line)
    {
        await using var rig = new ShowRig();
        using var ticket = await Held(rig, line);
        await Pass(rig, 50);
        Assert.True(rig.Engine.AirLevelsNow is null || Gain(rig) == 1);
        Assert.DoesNotContain(rig.Engine.Journal.Recent(50), r => r.Kind == "hold");
    }

    [Fact]
    public async Task AnUnpairedPeerAnAssistantAndALineInShowModesDraftHoldNothing()
    {
        await using var rig = new ShowRig();
        await rig.Ok("SHOW ARM");
        var sessions = new[] { ShowRig.Unpaired, ShowRig.Mcp, ShowRig.Assistant };
        var tickets = sessions.Select(s => Hear(rig.Engine, "PANIC", s)).ToList();
        await Pass(rig, 1);
        await Pass(rig, 200);
        Assert.Null(rig.Engine.AirLevelsNow);
        using var remote = await Held(rig, "PANIC", ShowRig.Remote);
        Assert.NotNull(rig.Engine.AirLevelsNow);
        tickets.ForEach(t => t.Dispose());
    }

    [Fact]
    public async Task ALineWhoseTurnCameOrThatIsOverBeforeTheWaitHoldsNothing()
    {
        await using var rig = new ShowRig();
        using var begun = Hear(rig.Engine, "PANIC");
        var over = Hear(rig.Engine, "BLACKOUT ON");
        await Pass(rig, 50);
        begun.Begin();
        over.Dispose();
        await Pass(rig, 200);
        Assert.Null(rig.Engine.AirLevelsNow);
        Assert.DoesNotContain(rig.Engine.Journal.Recent(50), r => r.Kind == "hold");
    }

    /// <summary>The node's clock, whose reader on the lane a test can stand in for: a tick reads the machine's clock once it has taken its
    /// own instant and before it takes the lines in, so what is done in that read is done between the two.</summary>
    private sealed class TickClock(ManualClock clock) : IMonoClock
    {
        private readonly Lock _gate = new();
        private (Action Work, TaskCompletionSource Done)? _next;

        public long NowNs
        {
            get
            {
                if (Thread.CurrentThread.Name == "PlayMap control" && Take() is { } next)
                {
                    next.Work();
                    next.Done.SetResult();
                }
                return clock.NowNs;
            }
        }

        /// <summary>Done inside one tick of the lane, the next that reads this clock.</summary>
        public Task InATickAsync(Action work)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
                _next = (work, done);
            return done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }

        private (Action Work, TaskCompletionSource Done)? Take()
        {
            lock (_gate)
            {
                var next = _next;
                _next = null;
                return next;
            }
        }
    }

    private static (ShowRig Rig, TickClock Clock) Ticking()
    {
        TickClock? clock = null;
        var rig = new ShowRig(services: s =>
        {
            clock = new TickClock((ManualClock)s.Mono);
            return s with { Mono = clock };
        });
        return (rig, clock!);
    }

    [Fact]
    public async Task TimeThatPassesInsideTheTickThatTakesALineInIsNotCountedAsItsWait()
    {
        var (rig, clock) = Ticking();
        await using var engine = rig;
        HeldLine? line = null;
        await clock.InATickAsync(() =>
        {
            line = Hear(rig.Engine, "PANIC FADE 1000");
            rig.Advance(5);
        });
        using var ticket = line!;
        await rig.Ticked();
        await Pass(rig, MakeSafe.TurnWaitMs - 6);
        Assert.Null(rig.Engine.AirLevelsNow);
        await Pass(rig, 1);
        Assert.IsType<HeldLevels>(rig.Engine.AirLevelsNow);
    }

    /// <summary>A tick that stood still past a line's wait before it took the line in lays the hold itself, ahead of the work that queued
    /// behind it meanwhile.</summary>
    [Fact]
    public async Task ATickThatStoodStillPastALinesWaitLaysItsHoldBeforeWhatQueuedBehindIt()
    {
        var (rig, clock) = Ticking();
        await using var engine = rig;
        HeldLine? line = null;
        var behind = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await CaughtUpAsync(rig);
        await clock.InATickAsync(() =>
        {
            QueueBehind(rig, () => behind.SetResult(rig.Engine.AirLevelsNow is HeldLevels));
            line = Hear(rig.Engine, "BLACKOUT ON");
            rig.Advance(5 * MakeSafe.TurnWaitMs);
        });
        using var ticket = line!;
        Assert.True(await behind.Task.WaitAsync(TimeSpan.FromSeconds(30)), "the work behind the tick ran in a lit room");
    }

    /// <summary>Waits until the lane has run what queued on it as the engine started, so its next tick is the only work before it.</summary>
    private static async Task CaughtUpAsync(ShowRig rig)
    {
        for (var i = 0; i < 3; i++)
        {
            var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            QueueBehind(rig, ran.SetResult);
            await ran.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    /// <summary>Queues work behind what the lane runs now, from another thread: what the lane gives itself runs at once.</summary>
    private static void QueueBehind(ShowRig rig, Action work)
    {
        var other = new Thread(() => rig.Engine.Services.Clock.StepOn!(work));
        other.Start();
        other.Join();
    }

    /// <summary>A PANIC's own instant counts from when it was heard, however late in the lane's tick its hold is laid.</summary>
    [Fact]
    public async Task APanicsOwnInstantCountsFromWhenItWasHeardWhateverPassesInsideTheTickThatLaysItsHold()
    {
        var (rig, clock) = Ticking();
        await using var engine = rig;
        var heard = rig.Now;
        using var ticket = Hear(rig.Engine, "PANIC FADE 0 AT +300");
        await CaughtUpAsync(rig);
        // Its wait is over inside one tick, and 5 ms more go by inside the next: the hold is laid in one or the other.
        var next = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        await clock.InATickAsync(() =>
        {
            QueueBehind(rig, () => next.SetResult(clock.InATickAsync(() => rig.Advance(5))));
            rig.Advance(MakeSafe.TurnWaitMs);
        });
        await await next.Task;
        await rig.Ticked();
        Assert.Equal((1f, 0f), (rig.Engine.AirGain("op_1", heard + 300 * Ms), rig.Engine.AirGain("op_1", heard + 300 * Ms + 1)));
    }

    /// <summary>The hold began before the line's own fade, so at every instant it is at or below it: as the turn comes nothing gets lighter,
    /// and once the panic is dark itself the hold goes unseen.</summary>
    [Fact]
    public async Task TheRoomNeverGetsLighterAsTheTurnComes()
    {
        await using var rig = new ShowRig();
        var ticket = await Held(rig, "PANIC FADE 2000");
        var last = 1f;
        async Task Watch(int ms)
        {
            for (var i = 0; i < ms; i++)
            {
                if (i % 50 == 0)
                    await rig.Ticked();
                var gain = Gain(rig);
                Assert.True(gain <= last + 1e-6f, $"the light rose from {last} to {gain} at {i} ms");
                last = gain;
                rig.Advance(1);
            }
        }
        await Watch(1000);
        Assert.Equal(0.5f, last, 2);
        Assert.True((await Turn(rig, ticket)).Ok);
        await Watch(2800);
        Assert.Equal(0f, last);
        await Pass(rig, 1100);
        Assert.False(rig.Engine.AirLevelsNow is HeldLevels, "the hold never went");
        var rows = rig.Engine.Journal.Recent(50).Where(r => r.Kind == "hold").Select(r => r.Text).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal("held dark: PANIC FADE 2000 by Remote desk waits for its turn", rows[0]);
        // Let go on the lane's first tick after the turn, which the clock may have moved on from.
        Assert.Matches("^let go after 10[0-9][0-9] ms: PANIC FADE 2000 by Remote desk$", rows[1]);
        await rig.Ok("PANIC CLEAR FADE 0");
        Assert.Equal(1.0, Gain(rig), Tolerance);
    }

    /// <summary>A blackout and its way back, both waiting: dark once, and once over, light again over half a second.</summary>
    [Fact]
    public async Task TheLightComesBackSoftlyOnceTheAirIsLit()
    {
        await using var rig = new ShowRig();
        var ticket = await Held(rig, "BLACKOUT ON");
        await Pass(rig, 1);
        Assert.Equal(0f, Gain(rig));
        Assert.True((await Turn(rig, ticket)).Ok);
        await rig.Ok("BLACKOUT OFF");
        // The clock stands still until a tick has begun the way back, so whichever tick does it begins it at this instant.
        var t = rig.Now;
        Assert.True(await ShowRig.Eventually(() => rig.Engine.AirGain("op_1", t + 600 * Ms) == 1f), "the light never came back");
        Assert.Equal(0f, rig.Engine.AirGain("op_1", t + 100 * Ms));
        Assert.Equal(0.5, rig.Engine.AirGain("op_1", t + 350 * Ms), Tolerance);
        Assert.Equal(1f, rig.Engine.AirGain("op_1", t + 600 * Ms));
        await Pass(rig, 700);
        Assert.True(await ShowRig.Eventually(() =>
        {
            rig.Advance(100);
            return rig.Engine.AirLevelsNow is null;
        }), "the air never went back to its own");
    }

    [Fact]
    public async Task ARefusedLineGivesTheLightBack()
    {
        await using var rig = new ShowRig(Two());
        // An unknown name may be one a waiting line is about to make: every output is held, and the line itself is refused in its turn.
        var ticket = await Held(rig, "PANIC ON Nine FADE 0");
        await Pass(rig, 1);
        Assert.Equal((0f, 0f), (Gain(rig), Gain(rig, "op_2")));
        var reply = await Turn(rig, ticket);
        Assert.Equal((false, "no output Nine"), (reply.Ok, reply.Payload));
        await Pass(rig, 1);
        await Pass(rig, 600);
        Assert.Equal((1f, 1f), (Gain(rig), Gain(rig, "op_2")));
        Assert.Null(rig.Engine.Air.Panic);
    }

    [Fact]
    public async Task APressWhileAnotherWaitsIsBlackAtOnceOnTheOutputsOfBoth()
    {
        await using var rig = new ShowRig(Two(PanicOutcome.Freeze));
        using var first = Hear(rig.Engine, "PANIC ON op_1 FADE 5000");
        using var second = Hear(rig.Engine, "PANIC ON op_2 FADE 5000");
        await Pass(rig, 1);
        await Pass(rig, 100);
        await Pass(rig, 1);
        Assert.Equal((0f, 0f), (Gain(rig), Gain(rig, "op_2")));
    }

    [Fact]
    public async Task APressWhileThePanicOnTheAirStillFadesIsBlackAtOnce()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PANIC FADE 5000");
        using var second = await Held(rig, "PANIC");
        await Pass(rig, 1);
        Assert.Equal(0f, Gain(rig));
        Assert.False(rig.Engine.Air.Panic!.Hard);
    }

    /// <summary>A second press on a look that stands is refused in its turn: the look is not blacked meanwhile.</summary>
    [Fact]
    public async Task ASafeLookThatStandsIsNotHeld()
    {
        await using var rig = new ShowRig(Two(PanicOutcome.Safe, SourceRef.Solid("#FF0000")));
        await rig.Ok("PANIC FADE 200 ON op_1");
        await Pass(rig, 500);
        using var again = await Held(rig, "PANIC ON op_1");
        await Pass(rig, 10);
        Assert.Equal(1f, Gain(rig));
        Assert.DoesNotContain(rig.Engine.Journal.Recent(50), r => r.Kind == "hold");
    }

    /// <summary>A PANIC pressed on a room already black holds it black all the same: a way back that runs before its turn, from another
    /// connection or sent before it on its own, lights nothing.</summary>
    [Theory]
    [InlineData("PANIC", false)]
    [InlineData("PANIC HARD", false)]
    [InlineData("PANIC ON op_1", false)]
    [InlineData("PANIC NEXT", false)]
    [InlineData("PANIC", true)]
    public async Task AWayBackBeforeAPressOnABlackRoomLightsNothing(string press, bool own)
    {
        await using var rig = new ShowRig();
        await rig.Ok(press + " FADE 0");
        await Pass(rig, 50);
        await Pass(rig, 2000);
        Assert.Equal(0f, Gain(rig));
        var ticket = await Held(rig, press);
        await Pass(rig, 1);
        await rig.Ok("PANIC CLEAR FADE 0", own ? ShowRig.Remote : ShowRig.Companion);
        Assert.Null(rig.Engine.Air.Panic);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(0f, Gain(rig));
            await Pass(rig, 100);
        }
        Assert.Equal("all", rig.State().GetProperty("air").GetProperty("held").GetProperty("outputs").GetString());
        Assert.True((await Turn(rig, ticket)).Ok);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(0f, Gain(rig));
            await Pass(rig, 100);
        }
        Assert.NotNull(rig.Engine.Air.Panic);
    }

    /// <summary>An output that stands as the waiting PANIC leaves it, lit, is held once a way back has moved it.</summary>
    [Fact]
    public async Task ALookThatStandsIsHeldOnceAWayBackHasTakenItOff()
    {
        await using var rig = new ShowRig(Two(PanicOutcome.Safe, SourceRef.Solid("#FF0000")));
        await rig.Ok("PANIC FADE 200 ON op_1");
        await Pass(rig, 500);
        using var again = await Held(rig, "PANIC FADE 0 ON op_1");
        await Pass(rig, 10);
        Assert.Equal(1f, Gain(rig));
        await rig.Ok("PANIC CLEAR FADE 0", ShowRig.Companion);
        await Pass(rig, 1);
        await Pass(rig, 1);
        Assert.Equal((0f, 1f), (Gain(rig), Gain(rig, "op_2")));
        Assert.StartsWith("held dark", rig.State().GetProperty("air").GetProperty("held").GetProperty("words").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATogglesHoldFollowsTheFact()
    {
        await using var rig = new ShowRig();
        await rig.Ok("BLACKOUT ON");
        await rig.Ok("FREEZE ON");
        using var black = Hear(rig.Engine, "BLACKOUT TOGGLE");
        using var still = await Held(rig, "FREEZE TOGGLE");
        Assert.Null(rig.Engine.AirLevelsNow);
    }

    /// <summary>A line with an instant of its own holds the air from it, and the hold lasts past it: AT +300 counts from when the line was
    /// heard, and the panic it runs as counts from its turn.</summary>
    [Fact]
    public async Task ATimedPanicHoldsFromItsInstantAndTheRoomIsNotLitBetween()
    {
        var project = ShowRig.OneScreen();
        await using var rig = new ShowRig(project with { Show = project.Show with { Rules = project.Show.Rules with { PanicLeadMs = 500 } } });
        var heard = rig.Now;
        var ticket = await Held(rig, "PANIC FADE 0 AT +300");
        Assert.Equal(1f, rig.Engine.AirGain("op_1", heard + 800 * Ms));
        Assert.Equal(0f, rig.Engine.AirGain("op_1", heard + 800 * Ms + 1));
        await Pass(rig, 1000);
        Assert.Equal(0f, Gain(rig));
        Assert.True((await Turn(rig, ticket)).Ok);
        var turn = rig.Now;
        await Pass(rig, 1);
        // The panic itself is dark at the turn's +800 ms: the hold stays until then.
        for (var ms = 0; ms <= 1700; ms += 10)
            Assert.True(rig.Engine.AirGain("op_1", turn + ms * Ms) == 0f, $"lit at +{ms} ms");
        await Pass(rig, 2000);
        Assert.Equal(0f, Gain(rig));
        await Pass(rig, 1100);
        Assert.False(rig.Engine.AirLevelsNow is HeldLevels);
    }

    /// <summary>A way back that ran in the same burst ends the wait for the panic's own fade.</summary>
    [Fact]
    public async Task AWayBackBehindItEndsTheWait()
    {
        await using var rig = new ShowRig();
        var ticket = await Held(rig, "PANIC FADE 10000");
        await Pass(rig, 10_100);
        Assert.Equal(0f, Gain(rig));
        Assert.True((await Turn(rig, ticket)).Ok);
        await Pass(rig, 1);
        await rig.Ok("PANIC CLEAR FADE 0");
        await Pass(rig, 1);
        await Pass(rig, 601);
        Assert.Equal(1f, Gain(rig));
    }

    [Fact]
    public async Task AnotherConnectionsWayBackRunsAtOnceAndTheRoomStaysDarkUntilTheTurn()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PANIC FADE 0");
        await rig.Ok("MASTER 0");
        var ticket = await Held(rig, "BLACKOUT ON");
        await rig.Ok("PANIC CLEAR FADE 0", ShowRig.Companion);
        await rig.Ok("MASTER 100", ShowRig.Companion);
        await Pass(rig, 1);
        Assert.Null(rig.Engine.Air.Panic);
        Assert.Equal(1f, rig.Engine.Air.Master.To);
        Assert.Equal(0f, Gain(rig));
        Assert.Equal(1.0, rig.Engine.AirAudioGain(rig.Now), Tolerance);
        ticket.Dispose();
        await Pass(rig, 1);
        await Pass(rig, 601);
        Assert.Equal(1f, Gain(rig));
    }

    [Fact]
    public async Task AnOutputAddedAndAShowOpenedWhileTheAirIsHeldAreDarkToo()
    {
        await using var rig = new ShowRig(Two());
        var ticket = await Held(rig, "PANIC FADE 0");
        await rig.Ok("ADD output {\"name\":\"Nine\",\"w\":640,\"h\":360}");
        var nine = rig.Engine.Store.Project.Outputs.Single(o => o.Name == "Nine").Id;
        await Pass(rig, 1);
        Assert.Equal(0f, Gain(rig, nine));
        await rig.Ok("PROJECT NEW Other");
        await Pass(rig, 1);
        Assert.NotEmpty(rig.Engine.Store.Project.Outputs);
        Assert.All(rig.Engine.Store.Project.Outputs, o => Assert.Equal(0f, Gain(rig, o.Id)));
        ticket.Dispose();
        await Pass(rig, 1);
        await Pass(rig, 601);
        Assert.All(rig.Engine.Store.Project.Outputs, o => Assert.Equal(1f, Gain(rig, o.Id)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-2)]
    public async Task TheHoldMovesWithAStepOfTheShowClock(int seconds)
    {
        var clock = new ManualClock(1_000 * SyncRig.Second);
        await using var leader = await SyncRig.StartAsync("FOH", SyncRig.LeaderId, new OffsetClock(clock, seconds * SyncRig.Second));
        await using var node = await SyncRig.StartAsync("Stage", SyncRig.FollowerId, clock);
        await SyncRig.OpenShowAsync(leader);
        await SyncRig.OpenShowAsync(node);
        var ticket = Hear(node.Engine, "BLACKOUT ON");
        float Level() => node.Engine.AirGain("op_1", node.Engine.LeaderNowNs);
        Assert.True(await Eventually.TrueAsync(() =>
        {
            clock.AdvanceMs(20);
            return Level() == 0;
        }), "never held");
        await SyncRig.GroupAsync(leader, node);
        Assert.Equal(1, SyncRig.Sync(node).GetProperty("steps").GetInt64());
        Assert.Equal(0f, Level());
        ticket.Dispose();
        var from = clock.NowNs;
        Assert.True(await Eventually.TrueAsync(() =>
        {
            clock.AdvanceMs(20);
            return Level() == 1;
        }), "never let go");
        Assert.True(clock.NowNs - from < 1500 * Ms, $"let go after {(clock.NowNs - from) / Ms} ms");
    }

    private static Project Projected() => ShowRig.OneScreen().WithStage(s => s with
    {
        Projectors =
        [
            new Projector("pj00000001", "Left", Intrinsics.FromThrowRatio(256, 160, 1.4), LensDistortion.None,
                Pose.LookAt(new Vec3d(0.1, 1.5, 2.3), new Vec3d(0, 0.2, 0), Vec3d.UnitY), 0, "#FF8800", false, [], SolveLocks.None, 0),
        ],
    });

    /// <summary>A shutter that answered late: the room stays dark until the projector has taken it and its blades have had a second.</summary>
    [Theory]
    [InlineData("PANIC SHUTTER FADE 0")]
    [InlineData("DEVICE SHUTTER {0} CLOSE")]
    public async Task AShuttersHoldLastsUntilTheProjectorHasAnsweredAndTheBladesHaveClosed(string text)
    {
        await using var projector = new PjLinkSimulator();
        var clock = new ManualClock(5_000_000_000);
        var rig = new OpsRig(project: Projected(), clock: clock);
        try
        {
            var dv = await rig.Ok($"DEVICE ADD \"Left box\" pjlink 127.0.0.1:{projector.Port} OUTPUT op_1");
            await rig.Ok($"DEVICE POWER {dv} ON");
            var line = string.Format(System.Globalization.CultureInfo.InvariantCulture, text, dv);
            var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            rig.Engine.RowHeldForTests = (l, _) => l.Raw.StartsWith("DEVICE SHUTTER", StringComparison.Ordinal) ? answer.Task : Task.CompletedTask;
            async Task Pass(double ms)
            {
                clock.AdvanceMs(ms);
                var now = rig.Engine.LeaderNowNs;
                Assert.True(await OpsRig.Eventually(() => rig.Engine.ShowTickedNs >= now));
            }
            float Level() => rig.Engine.AirGain("op_1", rig.Engine.LeaderNowNs);

            var ticket = Hear(rig.Engine, line);
            await Pass(1);
            await Pass(100);
            await Pass(1);
            Assert.Equal(0f, Level());
            Assert.Equal(1f, rig.Engine.AirAudioGain(rig.Engine.LeaderNowNs));
            ticket.Begin();
            var turn = rig.Engine.HandleAsync(ticket.Line, ticket.Session, CancellationToken.None).AsTask();
            Assert.True(await OpsRig.Eventually(() => projector.Avmt == "31"), $"AVMT {projector.Avmt}");
            if (text.StartsWith("PANIC", StringComparison.Ordinal))
            {
                Assert.True((await turn).Ok);
                ticket.Dispose();
            }
            await Pass(5000);
            Assert.Equal(0f, Level());
            answer.SetResult();
            Assert.True((await turn).Ok);
            ticket.Dispose();
            if (text.StartsWith("PANIC", StringComparison.Ordinal))
                Assert.True(await OpsRig.Eventually(() => rig.State().GetProperty("air").GetProperty("panic").GetProperty("devices")[0].GetProperty("stage").GetString() is "applied" or "accepted"));
            await Pass(1);
            await Pass(MakeSafe.ShutterBladesMs);
            Assert.Equal(0f, Level());
            await Pass(MakeSafe.ReturnAfterMs + MakeSafe.ReturnMs + 1);
            Assert.Equal(1f, Level());
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>A projector that refuses holds nothing longer than the turn; one that never answers is waited for thirty seconds.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProjectorThatRefusesOrNeverAnswersGivesTheLightBack(bool refuses)
    {
        var project = Projected();
        project = project.WithStage(s => s with { Devices = [new DeviceLink("dv_1", "Box", DeviceLink.DefaultProtocol, "127.0.0.1", 1, "", "", "op_1", 5000, false)] });
        await using var rig = new ShowRig(project);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!refuses)
            rig.Engine.RowHeldForTests = (l, _) => l.Raw.StartsWith("DEVICE SHUTTER", StringComparison.Ordinal) ? answer.Task : Task.CompletedTask;
        var ticket = await Held(rig, "PANIC SHUTTER FADE 0");
        await Pass(rig, 1);
        Assert.Equal(0f, Gain(rig));
        Assert.True((await Turn(rig, ticket)).Ok);
        if (refuses)
        {
            Assert.True(await ShowRig.Eventually(() => rig.State().GetProperty("air").GetProperty("panic").GetProperty("devices")[0].GetProperty("stage").GetString()!
                .StartsWith("refused", StringComparison.Ordinal)));
        }
        else
        {
            await Pass(rig, 1);
            await Pass(rig, MakeSafe.AnswerMs - 100);
            Assert.Equal(0f, Gain(rig));
        }
        await Pass(rig, 200);
        await Pass(rig, 601);
        Assert.Equal(1f, Gain(rig));
        answer.TrySetResult();
    }

    /// <summary>A PANIC's line that waits for the line before it, here a CLEAR's the projector has not answered, has had no answer either: the
    /// room stays dark for it until that line has gone and come to something.</summary>
    [Fact]
    public async Task AShutterThatWaitsForTheLineBeforeItHoldsTheRoomDark()
    {
        var project = Projected();
        project = project.WithStage(s => s with { Devices = [new DeviceLink("dv_1", "Box", DeviceLink.DefaultProtocol, "127.0.0.1", 1, "", "", "op_1", 5000, false)] });
        await using var rig = new ShowRig(project);
        string Stage() => rig.State().GetProperty("air").GetProperty("panic").GetProperty("devices")[0].GetProperty("stage").GetString()!;
        await rig.Ok("PANIC SHUTTER FADE 0");
        Assert.True(await ShowRig.Eventually(() => Stage().StartsWith("refused", StringComparison.Ordinal)));
        var opens = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Engine.RowHeldForTests = (l, _) => l.Raw == "DEVICE SHUTTER dv_1 OPEN" ? opens.Task : Task.CompletedTask;
        await rig.Ok("PANIC CLEAR FADE 0");
        await Pass(rig, 1);
        Assert.Equal(1f, Gain(rig));

        var ticket = await Held(rig, "PANIC SHUTTER FADE 0");
        await Pass(rig, 1);
        Assert.True((await Turn(rig, ticket)).Ok);
        Assert.Equal("waiting", Stage());
        await Pass(rig, MakeSafe.ShutterBladesMs);
        await Pass(rig, 5000);
        Assert.Equal(0f, Gain(rig));
        opens.SetResult();
        Assert.True(await ShowRig.Eventually(() => Stage().StartsWith("refused", StringComparison.Ordinal)));
        await Pass(rig, 200);
        await Pass(rig, 601);
        Assert.Equal(1f, Gain(rig));
    }

    /// <summary>A reader that never pauses, on a thread of its own: one on the thread pool keeps the thread it was given to its end, and on a
    /// machine of four processors two of them beside another busy test leave none for the sockets and timers of every test that runs then.</summary>
    private static Task<long> Reading(Func<long> reads) => Task.Factory.StartNew(() =>
    {
        Assert.False(Thread.CurrentThread.IsThreadPoolThread);
        return reads();
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>STATE and the context are written on whichever thread asks, while the lane lays holds and takes them off: a reader has the
    /// holds whole, as they were before a change or after it. The first line's hold is of many parts, each looked for in a long list of
    /// outputs, so a reader is among the holds for most of its read and every change of theirs falls inside one.</summary>
    [Fact]
    public async Task AReaderOffTheLaneHasTheHoldsWholeWhileTheyAreLaidAndTakenOff()
    {
        const int changes = 20;
        var p = ShowRig.OneScreen();
        var off = p.Outputs[0] with { Enabled = false };
        await using var rig = new ShowRig(p with { Outputs = [.. Enumerable.Range(1000, 2000).Select(i => off with { Id = $"op_{i}", Name = $"Output {i}" })] });
        using var first = await Held(rig, "PANIC ON " + string.Join(' ', rig.Engine.Store.Project.Outputs[^200..].Select(o => o.Id)) + " FADE 0");
        await Pass(rig, 1);
        const string words = "held dark, waiting for its turn: ";
        Assert.Contains(words + "PANIC ON op_2800 ", rig.Engine.Context(), StringComparison.Ordinal);
        using var stop = new CancellationTokenSource();
        long Reads()
        {
            var reads = 0L;
            for (; !stop.IsCancellationRequested; reads++)
                Assert.Contains(words, rig.Engine.Context(), StringComparison.Ordinal);
            return reads;
        }
        Task<long>[] readers = [Reading(Reads), Reading(Reads)];
        try
        {
            for (var i = 0; i < changes && !readers.Any(r => r.IsCompleted); i++)
            {
                var second = await Held(rig, "BLACKOUT ON");
                await Pass(rig, 1);
                Assert.Contains(words + "BLACKOUT ON by Remote desk", rig.Engine.Context(), StringComparison.Ordinal);
                second.Dispose();
                await Pass(rig, 1);
                await Pass(rig, 1_000);
            }
        }
        finally
        {
            await stop.CancelAsync();
        }
        Assert.All(await Task.WhenAll(readers), reads => Assert.True(reads > 0));
        Assert.Contains(words + "PANIC ON op_2800 ", rig.Engine.Context(), StringComparison.Ordinal);
    }

    /// <summary>Whoever is told that STATE moved and asks for it there and then has the holds it moved for, and the STATE kept for the next
    /// reader says the same. The master fades throughout, so STATE is not said to move once more as the air settles.</summary>
    [Fact]
    public async Task AStateAskedForAsItIsSaidToMoveHasTheHoldsItMovedFor()
    {
        await using var rig = new ShowRig(Two());
        await rig.Ok("MASTER 50 FADE 60000");
        var told = -1;
        rig.Engine.StateChanged += _ =>
        {
            if (Thread.CurrentThread.Name == "PlayMap control")
                Volatile.Write(ref told, Lines(rig));
        };
        var one = await Held(rig, "PANIC ON op_1 FADE 0");
        await Pass(rig, 1);
        Assert.Equal((1, 1), (Volatile.Read(ref told), Lines(rig)));
        var two = await Held(rig, "FREEZE ON");
        await Pass(rig, 1);
        Assert.Equal((2, 2), (Volatile.Read(ref told), Lines(rig)));
        two.Dispose();
        await Pass(rig, 1);
        Assert.Equal((1, 1), (Volatile.Read(ref told), Lines(rig)));
        one.Dispose();
        await Pass(rig, 1);
        await Pass(rig, 1_000);
        Assert.Equal((0, 0), (Volatile.Read(ref told), Lines(rig)));
    }

    /// <summary>The lines STATE says hold the air.</summary>
    private static int Lines(ShowRig rig)
    {
        var held = rig.State().GetProperty("air").GetProperty("held");
        return held.ValueKind == JsonValueKind.Null ? 0 : held.GetProperty("lines").GetInt32();
    }

    /// <summary>An output whose light is back is no longer said to be held, however long another output of the same line still is.</summary>
    [Fact]
    public async Task AnOutputWhoseLightIsBackIsNotSaidToBeHeldWhileAnotherStillIs()
    {
        var project = Two();
        project = (project with
        {
            Show = project.Show with { Panic = [new OutputPanicPlan("op_1", PanicOutcome.Black, 0, null), new OutputPanicPlan("op_2", PanicOutcome.Shutter, 0, null)] },
        }).WithStage(s => s with { Devices = [new DeviceLink("dv_1", "Box", DeviceLink.DefaultProtocol, "127.0.0.1", 1, "", "", "op_2", 5000, false)] });
        await using var rig = new ShowRig(project);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Engine.RowHeldForTests = (l, _) => l.Raw.StartsWith("DEVICE SHUTTER", StringComparison.Ordinal) ? answer.Task : Task.CompletedTask;
        string Outputs() => rig.State().GetProperty("air").GetProperty("held").GetProperty("outputs").GetRawText();
        var ticket = await Held(rig, "PANIC FADE 0");
        await Pass(rig, 1);
        Assert.True((await Turn(rig, ticket)).Ok);
        await Pass(rig, 1);
        await Pass(rig, MakeSafe.ReturnAfterMs);
        Assert.Equal("\"all\"", Outputs());
        await Pass(rig, MakeSafe.ReturnMs + 1);
        await Pass(rig, 1);
        Assert.Equal("[\"op_2\"]", Outputs());
        answer.TrySetResult();
    }

    /// <summary>A show whose one output closes the shutters of so many projectors in a PANIC. Nothing answers for any of them.</summary>
    private static Project WithShutters(int projectors) => ShowRig.OneScreen().WithStage(s => s with
    {
        Devices = [.. Enumerable.Range(1, projectors).Select(i => new DeviceLink($"dv_{i}", $"Box {i}", DeviceLink.DefaultProtocol, "127.0.0.1", 1, "", "", "op_1", 5000, false))],
    });

    /// <summary>What a panic asked of the projectors is written on whichever thread asks for STATE, while the lane adds a line for each and
    /// drops the ones that never went: a reader has lines, each with its projector, and never a fault. The readers write nothing but the panic,
    /// so they are among its lines for most of the time.</summary>
    [Fact]
    public async Task AReaderOffTheLaneHasThePanicsLinesWholeWhileTheyAreAddedAndDropped()
    {
        const int rounds = 500;
        const int projectors = 40;
        await using var rig = new ShowRig(WithShutters(projectors));
        await rig.Ok("PANIC SHUTTER FADE 0 AT +5000");
        var panic = rig.Engine.Air.Panic;
        using var stop = new CancellationTokenSource();
        long Reads()
        {
            var reads = 0L;
            var bytes = new ArrayBufferWriter<byte>();
            using var w = new Utf8JsonWriter(bytes);
            for (; !stop.IsCancellationRequested; reads++)
            {
                bytes.ResetWrittenCount();
                w.Reset(bytes);
                rig.Engine.WritePanic(w, panic);
                w.Flush();
                Assert.Equal(-1, bytes.WrittenSpan.IndexOf("null"u8));
            }
            return reads;
        }
        Task<long>[] readers = [Reading(Reads), Reading(Reads)];
        try
        {
            for (var i = 0; i < rounds && !readers.Any(r => r.IsCompleted); i++)
            {
                await rig.Ok("PANIC CLEAR FADE 0");
                await rig.Ok("PANIC SHUTTER FADE 0 AT +5000");
            }
        }
        finally
        {
            await stop.CancelAsync();
        }
        Assert.All(await Task.WhenAll(readers), reads => Assert.True(reads > 0));
        Assert.Equal(projectors, rig.Show().GetProperty("panic").GetProperty("devices").GetArrayLength());
    }

    [Fact]
    public async Task ReadingTheHeldLevelsAllocatesNothing()
    {
        await using var rig = new ShowRig(Two());
        using var dark = Hear(rig.Engine, "PANIC ON op_1 FADE 100");
        using var still = await Held(rig, "FREEZE ON");
        await rig.Ok("FREEZE ON");
        await Pass(rig, 1);
        var levels = Assert.IsType<HeldLevels>(rig.Engine.AirLevelsNow);
        var sum = Read(levels, rig.Now, 10);
        var before = Allocations.Start();
        sum += Read(levels, rig.Now, 100_000);
        Assert.Equal(0, Allocations.Since(before));
        Assert.True(sum > 0);
    }

    private static double Read(HeldLevels levels, long now, int times)
    {
        var sum = 0.0;
        for (var i = 0; i < times; i++)
        {
            var t = now + i;
            sum += levels.Gain("op_1", t) + levels.AudioGain(t) + (levels.Hold("op_2", t) ? 1 : 0) + (levels.IsBlack(t) ? 1 : 0)
                + (levels.Override("op_1", t) is null ? 0 : 1);
        }
        return sum;
    }
}
