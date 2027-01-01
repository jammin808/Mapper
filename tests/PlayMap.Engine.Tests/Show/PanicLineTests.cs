using System.Threading.Channels;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;
using PlayMap.Devices.Commands;
using PlayMap.Devices.Drivers;
using PlayMap.Devices.Model;
using PlayMap.Engine.Devices;

namespace PlayMap.Engine.Tests.Show;

/// <summary>A PANIC (or its CLEAR) that comes while the one before it still sends its lines: a line under way is let end, the newest goes as
/// it does, one between them is never sent, and STATE says of each key only what became of its last line. The projector answers when the test
/// says so, and the rows of the journal are held on gates, so nothing depends on how the threads run.</summary>
public sealed class PanicLineTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    /// <summary>One shutter command that reached the projector, unanswered until the test answers it.</summary>
    private sealed record Ask(bool Closed, string Name, CancellationToken CalledBack)
    {
        private readonly TaskCompletionSource _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Answer() => _answer.TrySetResult();

        public Task AnswerAsync() => _answer.Task.WaitAsync(CalledBack);
    }

    /// <summary>A projector that has a shutter and nothing else.</summary>
    private sealed class Projector : IProjectorDriverFactory
    {
        private readonly Channel<Ask> _asks = Channel.CreateUnbounded<Ask>();

        public IProjectorDriver Create(ProjectorLink link) => new Driver(link, _asks.Writer);

        public Task<Ask> NextAsync() => _asks.Reader.ReadAsync().AsTask().WaitAsync(Limit);

        public bool HasMore => _asks.Reader.TryPeek(out _);

        private sealed class Driver(ProjectorLink link, ChannelWriter<Ask> asks)
            : ProjectorDriverBase(link, new InMemoryCredentialStore(), DeviceLog.To(_ => { }), DriverTimings.Fast)
        {
            public override ProjectorProtocol Protocol => ProjectorProtocol.PjLink;

            public override DriverProvenance Provenance => DriverProvenance.VendorDocument;

            public override ProjectorCapabilities Capabilities => ProjectorCapabilities.Shutter;

            protected override Task<CommandResult> ConnectCoreAsync(CancellationToken ct) => Task.FromResult(CommandResult.Observed("connect", "ok"));

            protected override Task<CommandResult> RawCoreAsync(string line, CancellationToken ct) => NotPublished("raw lines");

            protected override async Task<CommandResult> ShutterCoreAsync(bool closed, CancellationToken ct)
            {
                var ask = new Ask(closed, Link.Name, ct);
                await asks.WriteAsync(ask, ct);
                await ask.AnswerAsync();
                return CommandResult.Observed("shutter", closed ? "closed" : "open");
            }

            public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>Holds the rows of chosen lines: a line whose row is held has had its turn, and what it sends has not begun.</summary>
    private sealed class Rows
    {
        private readonly Dictionary<string, (TaskCompletionSource Reached, TaskCompletionSource Open)> _held = new(StringComparer.Ordinal);

        public Rows(EngineCore engine, params string[] lines)
        {
            foreach (var line in lines)
                _held[line] = (new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously));
            engine.RowHeldForTests = (line, _) =>
            {
                if (!_held.TryGetValue(line.Raw, out var gate))
                    return Task.CompletedTask;
                gate.Reached.TrySetResult();
                return gate.Open.Task;
            };
        }

        public Task ReachedAsync(string line) => _held[line].Reached.Task.WaitAsync(Limit);

        public void Open(string line) => _held[line].Open.TrySetResult();
    }

    private static string StageOf(ShowRig show, string key) => show.State().GetProperty("show").GetProperty("panic").GetProperty("devices").EnumerateArray()
        .Single(d => d.GetProperty("id").GetString() == key).GetProperty("stage").GetString()!;

    private sealed class Rig : IAsyncDisposable
    {
        private readonly DeviceService _devices;
        private readonly IAsyncDisposable _attached;

        /// <param name="twoOutputs">The projector shows a second output, op_2, beside op_1.</param>
        public Rig(bool twoOutputs = false)
        {
            var clock = new PlayMap.Core.Time.ManualClock(5_000_000_000);
            _devices = new DeviceService(new InMemoryCredentialStore(), clock, new DeviceServiceOptions { PjLinkUdpPort = -1, Drivers = Projector });
            var project = ShowRig.OneScreen().WithStage(s => s with
            {
                Devices = [new DeviceLink("dv_1", "Box", "pjlink", "127.0.0.1", 1, "", twoOutputs ? "pj_1" : "", "op_1", 0, false)],
            });
            if (twoOutputs)
            {
                var one = project.Outputs[0] with { ProjectorId = "pj_1" };
                project = project with { Outputs = [one, one with { Id = "op_2", Name = "Two" }] };
            }
            Show = new ShowRig(project, s => s with { Devices = _devices });
            _attached = _devices.Attach(Show.Engine);
        }

        public Projector Projector { get; } = new();

        public ShowRig Show { get; }

        public EngineCore Engine => Show.Engine;

        public string Stage(string key) => StageOf(Show, key);

        /// <summary>The name of the link the manager works with now; null when it has none.</summary>
        public string? LinkName => _devices.Manager.Driver("dv_1")?.Link.Name;

        public int Ran(string line) => Engine.Journal.Recent(200).Count(r => r.Line == line && r.Kind == "verb");

        public bool Said(string line) => Engine.Journal.Recent(200).Any(r => r.Line == line && r.Who == "PlayMap");

        public bool GaveWay(string line) => Engine.Journal.Recent(200).Any(r => r.Kind == "panic" && r.Text.StartsWith(line + " gave way", StringComparison.Ordinal));

        public bool Bypassed => Engine.Store.Project.Outputs[0].Fx.Slots[0].Bypass;

        public async ValueTask DisposeAsync()
        {
            await _attached.DisposeAsync();
            await _devices.DisposeAsync();
            await Show.DisposeAsync();
        }
    }

    /// <summary>A command that has left cannot be taken back, so the CLEAR's waits for the answer to the PANIC's.</summary>
    [Fact]
    public async Task AClearsLineGoesAsTheProjectorAnswersThePanics()
    {
        await using var rig = new Rig();
        await rig.Show.Ok("PANIC SHUTTER");
        var close = await rig.Projector.NextAsync();
        Assert.True(close.Closed);
        await rig.Show.Ok("PANIC CLEAR");
        close.Answer();
        var open = await rig.Projector.NextAsync();
        Assert.False(open.Closed);
        Assert.False(close.CalledBack.IsCancellationRequested);
        open.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Ran("DEVICE SHUTTER dv_1 OPEN") == 1));
        Assert.Equal(1, rig.Ran("DEVICE SHUTTER dv_1 CLOSE"));
        Assert.False(rig.GaveWay("DEVICE SHUTTER dv_1 CLOSE"));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>Presses in a row while the projector carries out the first: of those that come since, only the last goes, and each of the
    /// others is said to have given way, behind the row of the press that took its place.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task OfPressesInARowOnlyTheLastGoesBehindTheFirst(int presses)
    {
        await using var rig = new Rig();
        string[] lines = ["PANIC SHUTTER", "PANIC CLEAR", "PANIC SHUTTER", "PANIC CLEAR"];
        foreach (var line in lines[..presses])
            await rig.Show.Ok(line);
        var first = await rig.Projector.NextAsync();
        Assert.True(first.Closed);
        first.Answer();
        var last = await rig.Projector.NextAsync();
        Assert.Equal(presses % 2 == 1, last.Closed);
        last.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Ran("DEVICE SHUTTER dv_1 OPEN") + rig.Ran("DEVICE SHUTTER dv_1 CLOSE") == 2));
        Assert.False(rig.Projector.HasMore);
        var rows = rig.Engine.Journal.Recent(200);
        var gone = rows.Where(r => r.Kind == "panic" && r.Text.Contains(" gave way unsent ", StringComparison.Ordinal)).ToList();
        Assert.Equal(presses - 2, gone.Count);
        for (var i = 0; i < gone.Count; i++)
        {
            Assert.StartsWith(i == 0 ? "DEVICE SHUTTER dv_1 OPEN " : "DEVICE SHUTTER dv_1 CLOSE ", gone[i].Text, StringComparison.Ordinal);
            var took = rows.Where(r => r.Line is "PANIC SHUTTER" or "PANIC CLEAR").ElementAt(i + 2);
            Assert.True(rows.ToList().IndexOf(took) < rows.ToList().IndexOf(gone[i]), "said before the press that took its place");
        }
    }

    /// <summary>The PANIC has had its turn and its row is late, so its line begins after the CLEAR's has run.</summary>
    [Fact]
    public async Task APanicsLineThatBeginsAfterTheClearsNeverReachesTheProjector()
    {
        await using var rig = new Rig();
        var rows = new Rows(rig.Engine, "PANIC SHUTTER");
        var panic = rig.Show.Run("PANIC SHUTTER");
        await rows.ReachedAsync("PANIC SHUTTER");
        await rig.Show.Ok("PANIC CLEAR");
        var open = await rig.Projector.NextAsync();
        Assert.False(open.Closed);
        open.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Said("DEVICE SHUTTER dv_1 OPEN")));

        rows.Open("PANIC SHUTTER");
        Assert.True((await panic).Ok);
        Assert.True(await ShowRig.Eventually(() => rig.GaveWay("DEVICE SHUTTER dv_1 CLOSE") || rig.Projector.HasMore));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>A PANIC's line stands at the projector's door behind a hand's: nothing of it has been sent, so it gives way too, and only the last
    /// goes.</summary>
    [Fact]
    public async Task BehindTheLineAtTheProjectorsDoorOnlyTheLastGoes()
    {
        await using var rig = new Rig();
        var hand = rig.Show.Run("DEVICE SHUTTER dv_1 OPEN");
        var byHand = await rig.Projector.NextAsync();
        foreach (var line in new[] { "PANIC SHUTTER", "PANIC CLEAR", "PANIC SHUTTER", "PANIC CLEAR" })
            await rig.Show.Ok(line);
        byHand.Answer();
        Assert.True((await hand).Ok);
        var last = await rig.Projector.NextAsync();
        Assert.False(last.Closed);
        last.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Ran("DEVICE SHUTTER dv_1 OPEN") == 2));
        Assert.Equal(0, rig.Ran("DEVICE SHUTTER dv_1 CLOSE"));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>A second output of the same projector is panicked while that still carries out the first's: the second's goes behind it all the
    /// same, so what a hand sent between the two does not stand.</summary>
    [Fact]
    public async Task TheSameLineSaidAgainGoesBehindTheFirstAndAHandsBetween()
    {
        await using var rig = new Rig(twoOutputs: true);
        await rig.Show.Ok("PANIC SHUTTER ON op_1");
        var first = await rig.Projector.NextAsync();
        Assert.True(first.Closed);
        var hand = rig.Show.Run("DEVICE SHUTTER dv_1 OPEN");
        await rig.Show.Ok("PANIC SHUTTER ON op_2");
        Assert.Equal("waiting", rig.Stage("dv_1"));
        first.Answer();

        var byHand = await rig.Projector.NextAsync();
        Assert.False(byHand.Closed);
        byHand.Answer();
        Assert.True((await hand).Ok);
        var second = await rig.Projector.NextAsync();
        Assert.True(second.Closed);
        second.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Ran("DEVICE SHUTTER dv_1 CLOSE") == 2));
        Assert.False(rig.GaveWay("DEVICE SHUTTER dv_1 CLOSE"));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>The projector's link is edited while a PANIC's line stands at its door behind a hand's: the line goes to the door that is there
    /// now. One that has given way to the CLEAR's goes nowhere.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALineWhoseDoorAnEditTookAwayGoesToTheNewOne(bool clearFirst)
    {
        await using var rig = new Rig();
        var hand = rig.Show.Run("DEVICE SHUTTER dv_1 OPEN");
        var byHand = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC SHUTTER");
        if (clearFirst)
            await rig.Show.Ok("PANIC CLEAR");
        await rig.Show.Ok("SET dv_1 name \"Box two\"");
        if (!clearFirst)
        {
            var close = await rig.Projector.NextAsync();
            Assert.Equal((true, "Box two"), (close.Closed, close.Name));
            close.Answer();
            Assert.True(await ShowRig.Eventually(() => rig.Stage("dv_1") == "applied"), rig.Stage("dv_1"));
            await rig.Show.Ok("PANIC CLEAR");
        }
        var open = await rig.Projector.NextAsync();
        Assert.Equal((false, "Box two"), (open.Closed, open.Name));
        open.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Said("DEVICE SHUTTER dv_1 OPEN")));
        byHand.Answer();
        await hand;
        Assert.Equal(clearFirst ? 0 : 1, rig.Ran("DEVICE SHUTTER dv_1 CLOSE"));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>The projector's link is edited while it carries out the PANIC's line: the last press's waits for that answer as it would have,
    /// and goes to the device as it is by then, however often it was edited.</summary>
    [Fact]
    public async Task ALineUnderWayAtADoorAnEditTookAwayIsStillWaitedFor()
    {
        await using var rig = new Rig();
        await rig.Show.Ok("PANIC SHUTTER");
        var close = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC CLEAR");
        await rig.Show.Ok("PANIC SHUTTER");
        foreach (var name in new[] { "Box two", "Box three" })
        {
            await rig.Show.Ok($"SET dv_1 name \"{name}\"");
            Assert.True(await ShowRig.Eventually(() => rig.LinkName == name));
            await rig.Show.Ticked();
            await rig.Show.Ticked();
        }
        Assert.Equal("waiting", rig.Stage("dv_1"));
        Assert.False(rig.Projector.HasMore);

        close.Answer();
        var second = await rig.Projector.NextAsync();
        Assert.Equal((true, "Box three"), (second.Closed, second.Name));
        second.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Ran("DEVICE SHUTTER dv_1 CLOSE") == 2));
        Assert.True(await ShowRig.Eventually(() => rig.Stage("dv_1") == "applied"), rig.Stage("dv_1"));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>The device is taken out of the show while it carries out the PANIC's line and the CLEAR's waits. Back by the time the projector has
    /// answered, it is sent the CLEAR's; gone, the line is refused, and the next PANIC of a device put back goes as ever.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeviceTakenOutWhileALineWaitsKeepsNothingWaiting(bool backInTime)
    {
        await using var rig = new Rig();
        await rig.Show.Ok("PANIC SHUTTER");
        var close = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC CLEAR");
        await rig.Show.Ok("DEVICE REMOVE dv_1");
        Assert.True(await ShowRig.Eventually(() => rig.LinkName is null));
        await rig.Show.Ticked();
        await rig.Show.Ticked();
        if (backInTime)
            await rig.Show.Ok("UNDO");
        close.Answer();
        if (!backInTime)
        {
            Assert.True(await ShowRig.Eventually(() => rig.Said("DEVICE SHUTTER dv_1 OPEN")));
            Assert.False(rig.Projector.HasMore);
            await rig.Show.Ok("UNDO");
            await rig.Show.Ok("PANIC SHUTTER");
        }
        var next = await rig.Projector.NextAsync();
        Assert.Equal(!backInTime, next.Closed);
        next.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Ran($"DEVICE SHUTTER dv_1 {(backInTime ? "OPEN" : "CLOSE")}") == (backInTime ? 1 : 2)));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>A hand's command given while the CLEAR's line waits goes behind it, so the last command given stands.</summary>
    [Fact]
    public async Task AHandsCommandGoesBehindTheLineThatWaits()
    {
        await using var rig = new Rig();
        await rig.Show.Ok("PANIC SHUTTER");
        var close = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC CLEAR");
        var hand = rig.Show.Run("DEVICE SHUTTER dv_1 CLOSE");
        close.Answer();
        foreach (var closed in new[] { false, true })
        {
            var next = await rig.Projector.NextAsync();
            Assert.Equal(closed, next.Closed);
            next.Answer();
        }
        Assert.True((await hand).Ok);
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>Whoever listens to STATE fails as the PANIC's line ends: the CLEAR's goes all the same.</summary>
    [Fact]
    public async Task AListenerThatFailsKeepsNoLineWaiting()
    {
        await using var rig = new Rig();
        await rig.Show.Ok("PANIC SHUTTER");
        var close = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC CLEAR");
        void Fails(long key)
        {
            if (!rig.Engine.Lane.IsOnLane)
                throw new InvalidOperationException("a listener that fails");
        }
        rig.Engine.StateChanged += Fails;
        try
        {
            close.Answer();
            var open = await rig.Projector.NextAsync();
            Assert.False(open.Closed);
            open.Answer();
            Assert.True(await ShowRig.Eventually(() => rig.Said("DEVICE SHUTTER dv_1 OPEN")));
        }
        finally
        {
            rig.Engine.StateChanged -= Fails;
        }
        await rig.Show.Ok("PANIC SHUTTER");
        (await rig.Projector.NextAsync()).Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Stage("dv_1") is "applied" or "accepted"));
    }

    /// <summary>The node stops, its projectors' links closed, while the last PANIC's line waits for the answer to the first's.</summary>
    [Fact]
    public async Task ALineThatWaitedUntilTheNodeStoppedSaysItWasNotSent()
    {
        var rig = new Rig();
        Ask close;
        try
        {
            await rig.Show.Ok("PANIC SHUTTER");
            close = await rig.Projector.NextAsync();
            await rig.Show.Ok("PANIC CLEAR");
            await rig.Show.Ok("PANIC SHUTTER");
            Assert.Equal("waiting", rig.Stage("dv_1"));
        }
        finally
        {
            await rig.DisposeAsync();
        }
        close.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Stage("dv_1") == "not sent: the node is stopping"), rig.Stage("dv_1"));
        Assert.False(rig.Projector.HasMore);
    }

    [Fact]
    public async Task APanicsEffectsLineThatBeginsAfterTheClearsNeverRuns()
    {
        await using var rig = new Rig();
        await rig.Show.Ok("FX ADD op_1 fx.invert");
        var rows = new Rows(rig.Engine, "PANIC FX-OFF");
        var panic = rig.Show.Run("PANIC FX-OFF");
        await rows.ReachedAsync("PANIC FX-OFF");
        await rig.Show.Ok("PANIC CLEAR");
        Assert.True(await ShowRig.Eventually(() => rig.Said("FX BYPASS ALL OFF")));

        rows.Open("PANIC FX-OFF");
        Assert.True((await panic).Ok);
        Assert.True(await ShowRig.Eventually(() => rig.GaveWay("FX BYPASS ALL ON") || rig.Said("FX BYPASS ALL ON")));
        Assert.False(rig.Bypassed);
    }

    /// <summary>The PANIC's line waits for the lane behind the CLEAR: it is asked in its own turn, not as it was sent, so it does not touch the
    /// effects after the CLEAR has had its turn. The CLEAR's row is held, so its own line has not run and hides nothing.</summary>
    [Fact]
    public async Task APanicsEffectsLineWhoseTurnComesAfterTheClearsNeverRuns()
    {
        await using var rig = new Rig();
        await rig.Show.Ok("FX ADD op_1 fx.invert");
        var rows = new Rows(rig.Engine, "PANIC FX-OFF", "PANIC CLEAR");
        var panic = rig.Show.Run("PANIC FX-OFF");
        await rows.ReachedAsync("PANIC FX-OFF");
        using var busy = new ManualResetEventSlim(false);
        rig.Engine.Lane.Post(() => busy.Wait(Limit));
        var clear = rig.Show.Run("PANIC CLEAR");
        rows.Open("PANIC FX-OFF");
        Assert.True((await panic).Ok);
        busy.Set();
        await rows.ReachedAsync("PANIC CLEAR");
        await rig.Engine.Lane.RunAsync(() => true);
        Assert.False(rig.Bypassed);

        rows.Open("PANIC CLEAR");
        Assert.True((await clear).Ok);
        Assert.True(await ShowRig.Eventually(() => rig.GaveWay("FX BYPASS ALL ON") && rig.Said("FX BYPASS ALL OFF")));
        Assert.False(rig.Bypassed);
    }

    [Fact]
    public async Task AnEffectsLineThatFindsTheNodeStoppedSaysItWasNotSent()
    {
        var show = new ShowRig();
        Task<CommandReply> panic;
        var rows = new Rows(show.Engine, "PANIC FX-OFF");
        try
        {
            panic = show.Run("PANIC FX-OFF");
            await rows.ReachedAsync("PANIC FX-OFF");
            Assert.Equal("sent", StageOf(show, "fx"));
        }
        finally
        {
            await show.DisposeAsync();
        }
        rows.Open("PANIC FX-OFF");
        await panic;
        Assert.True(await ShowRig.Eventually(() => StageOf(show, "fx") == "not sent: the node is stopping"));
    }

    /// <summary>The CLEAR's line has run and its row is late as the next PANIC comes: what is said of the effects is that PANIC's, waiting until
    /// the line before it has ended and sent from then on.</summary>
    [Fact]
    public async Task ALineThatEndsSaysNothingOfTheLineAskedForSince()
    {
        await using var rig = new Rig();
        await rig.Show.Ok("FX ADD op_1 fx.invert");
        await rig.Show.Ok("PANIC FX-OFF");
        Assert.True(await ShowRig.Eventually(() => rig.Stage("fx") == "applied"));
        var rows = new Rows(rig.Engine, "FX BYPASS ALL OFF", "FX BYPASS ALL ON");
        await rig.Show.Ok("PANIC CLEAR");
        await rows.ReachedAsync("FX BYPASS ALL OFF");
        await rig.Show.Ok("PANIC FX-OFF");
        Assert.Equal("waiting", rig.Stage("fx"));
        Assert.False(rig.Bypassed);

        rows.Open("FX BYPASS ALL OFF");
        await rows.ReachedAsync("FX BYPASS ALL ON");
        Assert.Equal("sent", rig.Stage("fx"));
        rows.Open("FX BYPASS ALL ON");
        Assert.True(await ShowRig.Eventually(() => rig.Stage("fx") == "applied"));
        Assert.True(rig.Bypassed);
    }

    /// <summary>A panic that only waits for its instant leaves the line before it alone, and is said to wait whatever becomes of that one.</summary>
    [Fact]
    public async Task APanicThatWaitsForItsInstantLetsTheLineBeforeItEnd()
    {
        await using var rig = new Rig();
        await rig.Show.Ok("FX ADD op_1 fx.invert");
        await rig.Show.Ok("PANIC FX-OFF");
        Assert.True(await ShowRig.Eventually(() => rig.Stage("fx") == "applied"));
        var rows = new Rows(rig.Engine, "FX BYPASS ALL OFF");
        await rig.Show.Ok("PANIC CLEAR");
        await rows.ReachedAsync("FX BYPASS ALL OFF");
        await rig.Show.Ok("PANIC FX-OFF AT +500");
        await EndedAsync(rig, rows, "FX BYPASS ALL OFF");
        Assert.Equal("scheduled", rig.Stage("fx"));
        Assert.False(rig.Bypassed);

        rig.Show.Advance(500);
        Assert.True(await ShowRig.Eventually(() => rig.Stage("fx") == "applied"));
        Assert.True(rig.Bypassed);
    }

    /// <summary>The CLEAR's line is at a projector that is slow to answer as a panic for a later instant is pressed: the room is to be lit until
    /// then, so the panic takes its place only as its instant comes, and goes as the projector has answered.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APanicTakesItsPlaceOnlyAsItsInstantComes(bool answersBefore)
    {
        await using var rig = new Rig();
        await rig.Show.Ok("PANIC SHUTTER");
        (await rig.Projector.NextAsync()).Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Ran("DEVICE SHUTTER dv_1 CLOSE") == 1));
        await rig.Show.Ok("PANIC CLEAR");
        var open = await rig.Projector.NextAsync();
        Assert.False(open.Closed);

        await rig.Show.Ok("PANIC SHUTTER AT +500");
        if (answersBefore)
        {
            open.Answer();
            Assert.True(await ShowRig.Eventually(() => rig.Ran("DEVICE SHUTTER dv_1 OPEN") == 1));
        }
        await rig.Show.Ticked();
        Assert.Equal("scheduled", rig.Stage("dv_1"));
        Assert.False(rig.Projector.HasMore);

        rig.Show.Advance(500);
        await rig.Show.Ticked();
        if (!answersBefore)
        {
            Assert.Equal("waiting", rig.Stage("dv_1"));
            open.Answer();
        }
        var close = await rig.Projector.NextAsync();
        Assert.True(close.Closed);
        Assert.False(open.CalledBack.IsCancellationRequested);
        close.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Stage("dv_1") is "applied" or "accepted"));
    }

    /// <summary>Lets a held row go and waits for what its line says of itself after it: STATE moves once that is written.</summary>
    private static async Task EndedAsync(Rig rig, Rows rows, string line)
    {
        var moved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Moved(long key) => moved.TrySetResult();
        rig.Engine.StateChanged += Moved;
        try
        {
            rows.Open(line);
            await moved.Task.WaitAsync(Limit);
        }
        finally
        {
            rig.Engine.StateChanged -= Moved;
        }
    }
}
