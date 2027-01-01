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
public sealed partial class PanicLineTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    /// <summary>One shutter command that reached the projector, unanswered until the test answers it.</summary>
    private sealed record Ask(bool Closed, string Name, CancellationToken CalledBack, string Host = "")
    {
        private readonly TaskCompletionSource _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Answer() => _answer.TrySetResult();

        public void Fail(string words) => _answer.TrySetException(new IOException(words));

        public Task AnswerAsync() => _answer.Task.WaitAsync(CalledBack);
    }

    /// <summary>A projector that has a shutter and nothing else; with <paramref name="reads"/>, a status too.</summary>
    private sealed class Projector(bool reads) : IProjectorDriverFactory
    {
        private readonly Channel<Ask> _asks = Channel.CreateUnbounded<Ask>();
        private readonly Channel<Ask> _polls = Channel.CreateUnbounded<Ask>();

        private bool Reads => reads;

        public IProjectorDriver Create(ProjectorLink link) => new Driver(link, _asks.Writer, this);

        public Task<Ask> NextAsync() => _asks.Reader.ReadAsync().AsTask().WaitAsync(Limit);

        public bool HasMore => _asks.Reader.TryPeek(out _);

        /// <summary>The link whose status polls wait until the test answers them; every other's are answered at once.</summary>
        public string HeldPolls { get; set; } = "";

        /// <summary>What a command of it throws: a fault no driver says in words.</summary>
        public string Fault { get; set; } = "";

        public Task<Ask> NextPollAsync() => _polls.Reader.ReadAsync().AsTask().WaitAsync(Limit);

        private sealed class Driver(ProjectorLink link, ChannelWriter<Ask> asks, Projector owner)
            : ProjectorDriverBase(link, new InMemoryCredentialStore(), DeviceLog.To(_ => { }), DriverTimings.Fast)
        {
            public override ProjectorProtocol Protocol => ProjectorProtocol.PjLink;

            public override DriverProvenance Provenance => DriverProvenance.VendorDocument;

            public override ProjectorCapabilities Capabilities => owner.Fault.Length > 0 ? throw new IOException(owner.Fault)
                : owner.Reads ? ProjectorCapabilities.Shutter | ProjectorCapabilities.Status : ProjectorCapabilities.Shutter;

            protected override Task<CommandResult> ConnectCoreAsync(CancellationToken ct) => Task.FromResult(CommandResult.Observed("connect", "ok"));

            protected override Task<CommandResult> RawCoreAsync(string line, CancellationToken ct) => NotPublished("raw lines");

            protected override async Task<CommandResult> ShutterCoreAsync(bool closed, CancellationToken ct)
            {
                var ask = new Ask(closed, Link.Name, ct, Link.Host);
                await asks.WriteAsync(ask, ct);
                await ask.AnswerAsync();
                return CommandResult.Observed("shutter", closed ? "closed" : "open");
            }

            protected override async Task<DriverReading> StatusCoreAsync(CancellationToken ct)
            {
                if (owner.HeldPolls == Link.Id)
                {
                    var poll = new Ask(false, Link.Name, ct, Link.Host);
                    await owner._polls.Writer.WriteAsync(poll, ct);
                    await poll.AnswerAsync();
                }
                return new DriverReading(CommandResult.Observed("status", "on"), Blank());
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
        private readonly PlayMap.Core.Time.ManualClock _clock = new(5_000_000_000);

        /// <param name="twoOutputs">The projector shows a second output, op_2, beside op_1.</param>
        /// <param name="reads">The projectors are read, and there is a second one, dv_2, that belongs to no output.</param>
        /// <param name="unfit">There is a link that cannot be one, dv_3: it has no host.</param>
        /// <param name="name">The name of dv_1.</param>
        /// <param name="keys">The node's keys; none when the test needs none.</param>
        public Rig(bool twoOutputs = false, bool reads = false, bool unfit = false, string name = "Box", ICredentialStore? keys = null)
        {
            Projector = new Projector(reads);
            _devices = new DeviceService(keys ?? new InMemoryCredentialStore(), _clock, new DeviceServiceOptions { PjLinkUdpPort = -1, Drivers = Projector });
            var project = ShowRig.OneScreen().WithStage(s => s with
            {
                Devices = [new DeviceLink("dv_1", name, "pjlink", "127.0.0.1", 1, "", twoOutputs ? "pj_1" : "", "op_1", 0, false)],
            });
            if (reads)
                project = project.WithStage(s => s with { Devices = [.. s.Devices, new DeviceLink("dv_2", "Other", "pjlink", "127.0.0.9", 1, "", "", "", 0, false)] });
            if (unfit)
                project = project.WithStage(s => s with { Devices = [.. s.Devices, new DeviceLink("dv_3", "Unfit", "pjlink", "", 1, "", "", "", 0, false)] });
            if (twoOutputs)
            {
                var one = project.Outputs[0] with { ProjectorId = "pj_1" };
                project = project with { Outputs = [one, one with { Id = "op_2", Name = "Two" }] };
            }
            Show = new ShowRig(project, s => s with { Devices = _devices });
            _attached = _devices.Attach(Show.Engine);
        }

        public Projector Projector { get; }

        public ShowRig Show { get; }

        public EngineCore Engine => Show.Engine;

        public string Stage(string key) => StageOf(Show, key);

        /// <summary>The name of the link the manager works with now; null when it has none.</summary>
        public string? LinkName => Link("dv_1")?.Name;

        public ProjectorLink? Link(string device) => _devices.Manager.Driver(device)?.Link;

        /// <summary>A status poll of the projector is under way, until the test answers it.</summary>
        public async Task<Ask> PollUnderWayAsync(string device)
        {
            Projector.HeldPolls = device;
            _clock.AdvanceMs(60_000);
            return await Projector.NextPollAsync();
        }

        /// <summary>dv_1 is read, and then a poll of it falls due behind whatever stands at its door. The manager starts the polls that are due
        /// and then judges who has been silent too long, so a pass that began after the first step of the clock has ended once the second step is
        /// judged.</summary>
        public async Task PollFallsDueBehindAsync()
        {
            foreach (var silent in new[] { DeviceLiveness.Stale, DeviceLiveness.Gone })
            {
                _clock.AdvanceMs(30_000);
                Assert.True(await ShowRig.Eventually(() => _devices.State("dv_1")?.Liveness == silent), "the manager did not judge dv_1 " + silent);
            }
        }

        public async Task ReadAsync()
        {
            _clock.AdvanceMs(60_000);
            Assert.True(await ShowRig.Eventually(() => _devices.State("dv_1")?.Liveness == DeviceLiveness.Live), "dv_1 was not read");
        }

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

    /// <summary>The projector's link is edited while a PANIC's line stands at its door behind a hand's: it is the same projector, so the line goes as
    /// that has answered the hand's, by the link that is there now. One that has given way to the CLEAR's goes nowhere.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALineWhoseDriverAnEditTookAwayGoesByTheNewOne(bool clearFirst)
    {
        await using var rig = new Rig();
        var hand = rig.Show.Run("DEVICE SHUTTER dv_1 OPEN");
        var byHand = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC SHUTTER");
        if (clearFirst)
            await rig.Show.Ok("PANIC CLEAR");
        await rig.Show.Ok("SET dv_1 name \"Box two\"");
        await rig.Show.Ticked();
        Assert.False(rig.Projector.HasMore, "the line went beside the hand's");
        byHand.Answer();
        Assert.True((await hand).Ok);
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
        Assert.Equal(clearFirst ? 0 : 1, rig.Ran("DEVICE SHUTTER dv_1 CLOSE"));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>The projector's link is edited while it carries out the PANIC's line: the last press's waits for that answer as it would have,
    /// and goes to the projector the device is by then, however often it was edited.</summary>
    [Theory]
    [InlineData("name", "Box ")]
    [InlineData("host", "127.0.0.")]
    public async Task ALineUnderWayAtADoorAnEditTookAwayIsStillWaitedFor(string field, string value)
    {
        await using var rig = new Rig();
        await rig.Show.Ok("PANIC SHUTTER");
        var close = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC CLEAR");
        await rig.Show.Ok("PANIC SHUTTER");
        foreach (var edit in new[] { value + "2", value + "3" })
        {
            await rig.Show.Ok($"SET dv_1 {field} \"{edit}\"");
            Assert.True(await ShowRig.Eventually(() => rig.Link("dv_1") is { } link && (field == "name" ? link.Name : link.Host) == edit));
            await rig.Show.Ticked();
            await rig.Show.Ticked();
        }
        Assert.Equal("waiting", rig.Stage("dv_1"));
        Assert.False(rig.Projector.HasMore);

        close.Answer();
        var second = await rig.Projector.NextAsync();
        Assert.Equal((true, field == "host" ? "127.0.0.3" : "127.0.0.1"), (second.Closed, second.Host));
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

    /// <summary>The PANIC's line is refused as the device is taken out, and UNDO puts the device back before the line's row is written: the line that
    /// leaves the door late takes nothing of the device that is back with it.</summary>
    [Fact]
    public async Task ADevicePutBackIsNotTakenOutByALineThatLeavesLate()
    {
        await using var rig = new Rig();
        var hand = rig.Show.Run(Open);
        var open = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC SHUTTER");
        var rows = new Rows(rig.Engine, Close);
        await rig.Show.Ok("DEVICE REMOVE dv_1");
        open.Answer();
        await rows.ReachedAsync(Close);
        Assert.True((await hand).Ok);
        await rig.Show.Ok("UNDO");
        Assert.Equal("Box", rig.LinkName);
        await EndedAsync(rig, rows, Close);
        Assert.StartsWith("refused: ", rig.Stage("dv_1"), StringComparison.Ordinal);
        Assert.Equal("Box", rig.LinkName);

        var byHand = rig.Show.Run(Open);
        (await rig.Projector.NextAsync()).Answer();
        Assert.True((await byHand).Ok);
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

    /// <summary>Before its place is taken each command makes the node's links the project's, a panic's line once as a hand's does. Each time writes a
    /// row for a link that cannot be one, and that tells how many there were.</summary>
    [Fact]
    public async Task APanicsLineMakesTheLinksTheProjectsOnceAsAHandsDoes()
    {
        await using var rig = new Rig(unfit: true);
        int Passes() => rig.Engine.Journal.Recent(200).Count(r => r.Kind == "device" && r.Text.StartsWith("Unfit: ", StringComparison.Ordinal));
        var before = Passes();
        foreach (var line in new[] { "DEVICE SHUTTER dv_1 OPEN", "PANIC SHUTTER", "PANIC CLEAR" })
        {
            var went = rig.Show.Run(line);
            var ask = await rig.Projector.NextAsync();
            Assert.Equal(++before, Passes());
            ask.Answer();
            Assert.True((await went).Ok);
        }
    }

    /// <summary>A PANIC's line, a hand's later command and a poll stand at the projector's door behind a slow command as the device is edited. Where
    /// it still is the same projector each keeps its place; where it is another, the line goes to that one at once, and the hand's, given for the one
    /// before, is refused.</summary>
    [Theory]
    [InlineData("name \"Box two\"")]
    [InlineData("pollIntervalMs 20000")]
    [InlineData("host \"127.0.0.2\"")]
    public async Task AnEditedDevicesLineKeepsItsPlaceBeforeWhatCameLater(string edit)
    {
        await using var rig = new Rig(reads: true);
        await rig.ReadAsync();
        var first = rig.Show.Run("DEVICE SHUTTER dv_1 OPEN");
        var slow = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC SHUTTER");
        var hand = rig.Show.Run("DEVICE SHUTTER dv_1 OPEN");
        await rig.PollFallsDueBehindAsync();
        await rig.Show.Ok("SET dv_1 " + edit);
        await rig.Show.Ticked();
        var moved = edit.StartsWith("host", StringComparison.Ordinal);
        if (!moved)
        {
            Assert.False(rig.Projector.HasMore, "the line went beside the slow command");
            slow.Answer();
        }
        foreach (var closed in moved ? new[] { true } : [true, false])
        {
            var next = await rig.Projector.NextAsync();
            Assert.Equal((closed, moved ? "127.0.0.2" : "127.0.0.1"), (next.Closed, next.Host));
            next.Answer();
        }
        slow.Answer();
        Assert.True((await first).Ok);
        var byHand = await hand;
        Assert.Equal(!moved, byHand.Ok);
        if (moved)
            Assert.Contains("not sent: the device was set to another projector", byHand.Payload, StringComparison.Ordinal);
        Assert.True(await ShowRig.Eventually(() => rig.Stage("dv_1") == "applied"), rig.Stage("dv_1"));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>A projector on a dead line is being read as it is edited: the lines to the others, a PANIC's and a hand's, do not wait for it.</summary>
    [Fact]
    public async Task AnEditOfOneProjectorHoldsNoLineToAnother()
    {
        await using var rig = new Rig(reads: true);
        var poll = await rig.PollUnderWayAsync("dv_2");
        await rig.Show.Ok("SET dv_2 name \"Other two\"");
        await rig.Show.Ok("PANIC SHUTTER");
        var close = await rig.Projector.NextAsync();
        Assert.Equal((true, "127.0.0.1"), (close.Closed, close.Host));
        close.Answer();
        var hand = rig.Show.Run("DEVICE SHUTTER dv_1 OPEN");
        (await rig.Projector.NextAsync()).Answer();
        Assert.True((await hand).Ok);
        rig.Projector.HeldPolls = "";
        poll.Answer();
    }

    /// <summary>A hand's commands wait at a projector as its device is edited, and one is under way: each is answered with what became of it, and has its
    /// row.</summary>
    [Fact]
    public async Task AHandsCommandIsAnsweredThoughTheDeviceWasEdited()
    {
        await using var rig = new Rig();
        var (close, open) = (rig.Show.Run("DEVICE SHUTTER dv_1 CLOSE"), rig.Show.Run("DEVICE SHUTTER dv_1 OPEN"));
        var first = await rig.Projector.NextAsync();
        Assert.True(first.Closed);
        await rig.Show.Ok("SET dv_1 name \"Box two\"");
        first.Answer();
        Assert.True((await close.WaitAsync(Limit)).Ok);
        var second = await rig.Projector.NextAsync();
        Assert.Equal((false, "Box two"), (second.Closed, second.Name));
        second.Answer();
        Assert.True((await open.WaitAsync(Limit)).Ok);
        Assert.Equal((1, 1), (rig.Ran("DEVICE SHUTTER dv_1 CLOSE"), rig.Ran("DEVICE SHUTTER dv_1 OPEN")));
    }

    /// <summary>The node stops while a PANIC's line stands at the projector's door behind a hand's: the line has its row, and its stage is its
    /// end.</summary>
    [Fact]
    public async Task ALineAtTheDoorAsTheNodeStopsHasItsRow()
    {
        var rig = new Rig();
        Ask byHand;
        Task<CommandReply> hand;
        try
        {
            hand = rig.Show.Run("DEVICE SHUTTER dv_1 OPEN");
            byHand = await rig.Projector.NextAsync();
            await rig.Show.Ok("PANIC SHUTTER");
        }
        finally
        {
            await rig.DisposeAsync();
        }
        Assert.Equal("not sent: the node is stopping", rig.Stage("dv_1"));
        var row = Assert.Single(rig.Engine.Journal.Recent(200), r => r.Line == "DEVICE SHUTTER dv_1 CLOSE");
        Assert.Equal(("refused", "not sent: the node is stopping", "PlayMap"), (row.Kind, row.Text, row.Who));
        Assert.True((await hand.WaitAsync(Limit)).Ok);
        Assert.Contains("the node stopped before the projector answered", (await hand).Payload, StringComparison.Ordinal);
        byHand.Answer();
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>The PANIC's line stands behind a poll as the device is edited, and goes from the door the edit took away. A hand's command given
    /// after the edit stands at the new one, and goes only as the line has ended, also where the lane had no tick in between to see the edit.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatComesToTheNewDoorWaitsForTheLineThatWentFromTheOld(bool ticks)
    {
        await using var rig = new Rig(reads: true);
        var poll = await rig.PollUnderWayAsync("dv_1");
        await rig.Show.Ok("PANIC SHUTTER");
        await rig.Show.Ok("SET dv_1 name \"Box two\"");
        using var busy = new ManualResetEventSlim(ticks);
        rig.Engine.Lane.Post(() => busy.Wait(Limit));
        Assert.True(await ShowRig.Eventually(() => rig.LinkName == "Box two"));
        await Task.Delay(ticks ? 200 : 0);
        rig.Projector.HeldPolls = "";
        poll.Answer();
        var close = await rig.Projector.NextAsync();
        Assert.True(close.Closed);
        // What stands there for the line has come to the door by now; no word of the node's says so.
        await Task.Delay(200);
        var hand = rig.Show.Run("DEVICE SHUTTER dv_1 OPEN");
        await Task.Delay(200);
        Assert.False(rig.Projector.HasMore, "the hand's command went beside the line under way");
        busy.Set();
        close.Answer();
        var open = await rig.Projector.NextAsync();
        Assert.False(open.Closed);
        open.Answer();
        Assert.True((await hand).Ok);
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>A link's name carries a secret the node keeps: the row of a panic's line masks it as the row of a hand's does, and so does what
    /// STATE says of a line that was refused.</summary>
    [Fact]
    public async Task ThePanicsRowMasksWhatAHandsDoes()
    {
        const string secret = "Hall9Secret"; // a made-up password
        var keys = new NodeCredentialStore(null);
        keys.Set("cr_1", new Credential("", secret));
        await using var rig = new Rig(name: "Box " + secret, keys: keys);
        var hand = rig.Show.Run("DEVICE SHUTTER dv_1 CLOSE");
        (await rig.Projector.NextAsync()).Answer();
        Assert.True((await hand).Ok);
        await rig.Show.Ok("PANIC SHUTTER");
        (await rig.Projector.NextAsync()).Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Said("DEVICE SHUTTER dv_1 CLOSE")));
        var rows = rig.Engine.Journal.Recent(200).Where(r => r.Line == "DEVICE SHUTTER dv_1 CLOSE").ToList();
        Assert.Equal(2, rows.Count);
        Assert.StartsWith("Box [secret]: shutter closed", rows[0].Text, StringComparison.Ordinal);
        Assert.Equal(rows[0].Text, rows[1].Text);

        // Pressed again, so that STATE still has a panic to speak of.
        await rig.Show.Ok("PANIC CLEAR");
        (await rig.Projector.NextAsync()).Answer();
        await rig.Show.Ok("PANIC SHUTTER");
        (await rig.Projector.NextAsync()).Fail("no answer from " + secret);
        Assert.True(await ShowRig.Eventually(() => rig.Stage("dv_1").StartsWith("refused: ", StringComparison.Ordinal)));
        Assert.Contains("no answer from [secret]", rig.Stage("dv_1"), StringComparison.Ordinal);
        var refused = rig.Engine.Journal.Recent(200).Single(r => r.Kind == "refused");
        Assert.Contains("no answer from [secret]", refused.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, rig.Stage("dv_1") + refused.Text, StringComparison.Ordinal);

        rig.Projector.Fault = "the cable of " + secret;
        Assert.False((await rig.Show.Run("DEVICE SHUTTER dv_1 CLOSE")).Ok);
        await rig.Show.Ok("PANIC CLEAR");
        List<JournalRow> Faults() => [.. rig.Engine.Journal.Recent(200).Where(r => r.Kind == "fault")];
        Assert.True(await ShowRig.Eventually(() => Faults().Count == 2));
        Assert.All(Faults(), f => Assert.EndsWith("IOException: the cable of [secret]", f.Text, StringComparison.Ordinal));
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
