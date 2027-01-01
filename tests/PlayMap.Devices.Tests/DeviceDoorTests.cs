using System.Collections.Concurrent;
using System.Threading.Channels;
using PlayMap.Core.Time;
using PlayMap.Devices.Commands;
using PlayMap.Devices.Drivers;
using PlayMap.Devices.Manager;
using PlayMap.Devices.Model;

namespace PlayMap.Devices.Tests;

/// <summary>A projector's door while its device is edited, taken out of the show and put back: nobody waits for the edit, nobody is lost, one
/// command at a time reaches the projector in the order they were given, and none goes to a projector it was not given for. The projectors
/// answer when the test says so.</summary>
public sealed class DeviceDoorTests
{
    private const string Id = "dv00000001";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static ProjectorLink Link(string host = "10.0.0.1", string id = Id) => TestSupport.Link(ProjectorProtocol.PjLink, 1, pollMs: 1000) with { Id = id, Host = host };

    private static Task<CommandResult> Shut(DeviceManager m, bool closed, string id = Id) =>
        m.RunAsync(id, (d, ct) => d.SetShutterAsync(closed, ct), CancellationToken.None);

    /// <summary>A new name leaves the door as it is: the command under way is answered by the driver it went to, those that wait go one after the
    /// other, in their order, by the new one, and the old one is closed as nobody uses it any more.</summary>
    [Fact]
    public async Task ARenamedProjectorAnswersEveryCommandInItsOrder()
    {
        var wall = new Wall();
        await using var m = new DeviceManager(wall, new ManualClock(), DeviceLog.None);
        await m.SetLinksAsync([Link()]).WaitAsync(Limit);
        var first = Shut(m, true);
        var asked = await wall.NextAsync();
        var waiting = new[] { Shut(m, false), Shut(m, true) };
        var old = Assert.Single(wall.Made);
        await m.SetLinksAsync([Link() with { Name = "Box two" }]).WaitAsync(Limit);
        var later = Shut(m, false);
        Assert.False(wall.HasMore, "a command went beside the one under way");
        Assert.False(old.IsClosed, "the driver was closed under the command it carries out");
        asked.Answer();
        Assert.Equal(CommandStage.Observed, (await first.WaitAsync(Limit)).Stage);
        foreach (var (command, closed) in new[] { (waiting[0], false), (waiting[1], true), (later, false) })
        {
            var next = await wall.NextAsync();
            Assert.Equal((closed, "Box two"), (next.Closed, next.Link.Name));
            Assert.False(wall.HasMore, "two commands at once");
            next.Answer();
            Assert.Equal(CommandStage.Observed, (await command.WaitAsync(Limit)).Stage);
        }
        Assert.True(await Until(() => old.IsClosed), "the driver nobody uses is still open");
    }

    /// <summary>The device is another projector now: what waited for the one before is answered that it was not sent, and what is given for the new
    /// one goes at once, though the one before still carries its command out.</summary>
    [Theory]
    [InlineData("host")]
    [InlineData("port")]
    [InlineData("protocol")]
    public async Task ACommandForTheProjectorBeforeNeverGoesToTheNextOne(string edit)
    {
        var wall = new Wall();
        await using var m = new DeviceManager(wall, new ManualClock(), DeviceLog.None);
        await m.SetLinksAsync([Link()]).WaitAsync(Limit);
        var first = Shut(m, true);
        var asked = await wall.NextAsync();
        var waits = Shut(m, false);
        var moved = edit switch
        {
            "host" => Link() with { Host = "10.0.0.2" },
            "port" => Link() with { Port = 2 },
            _ => Link() with { Protocol = ProjectorProtocol.BarcoPulse },
        };
        await m.SetLinksAsync([moved]).WaitAsync(Limit);
        var refused = await waits.WaitAsync(Limit);
        Assert.Equal((CommandStage.Refused, "not sent: the device was set to another projector while this waited for the one before"), (refused.Stage, refused.Words));

        var next = Shut(m, false);
        var there = await wall.NextAsync();
        Assert.Equal((false, moved), (there.Closed, there.Link));
        there.Answer();
        Assert.Equal(CommandStage.Observed, (await next.WaitAsync(Limit)).Stage);
        asked.Answer();
        Assert.Equal(CommandStage.Observed, (await first.WaitAsync(Limit)).Stage);
        Assert.False(wall.HasMore);
    }

    /// <summary>A poll of a dead address is under way as the address is corrected: nobody waits for its time-outs, the edit or a command.</summary>
    [Fact]
    public async Task ACorrectedAddressWaitsForNothingOfTheDeadOne()
    {
        var wall = new Wall { HoldsPolls = true };
        var clock = new ManualClock();
        await using var m = new DeviceManager(wall, clock, DeviceLog.None);
        await m.SetLinksAsync([Link("10.0.0.99")]).WaitAsync(Limit);
        clock.AdvanceMs(1000);
        var polling = m.PollDueAsync(CancellationToken.None);
        var poll = await wall.NextPollAsync();
        await m.SetLinksAsync([Link()]).WaitAsync(Limit);
        var command = Shut(m, true);
        var asked = await wall.NextAsync();
        Assert.Equal("10.0.0.1", asked.Link.Host);
        asked.Answer();
        Assert.Equal(CommandStage.Observed, (await command.WaitAsync(Limit)).Stage);
        await polling.WaitAsync(Limit);
        Assert.True(poll.CalledBack.IsCancellationRequested, "nobody let go of the dead one's poll");
        Assert.Equal(DeviceLiveness.Unknown, m.State(Id)!.Liveness);
    }

    /// <summary>One projector's command is under way on a dead line as it is edited and another is taken out: a third's commands do not notice.</summary>
    [Fact]
    public async Task AnEditOfOneProjectorHoldsNoOtherUp()
    {
        var wall = new Wall();
        await using var m = new DeviceManager(wall, new ManualClock(), DeviceLog.None);
        ProjectorLink[] links = [Link(), Link("10.0.0.2", "dv00000002"), Link("10.0.0.3", "dv00000003")];
        await m.SetLinksAsync(links).WaitAsync(Limit);
        var dead = new[] { Shut(m, true), Shut(m, true, "dv00000002") };
        _ = await wall.NextAsync();
        _ = await wall.NextAsync();
        await m.SetLinksAsync([links[0] with { PollIntervalMs = 2000 }, links[2]]).WaitAsync(Limit);
        var other = Shut(m, false, "dv00000003");
        var asked = await wall.NextAsync();
        Assert.Equal("10.0.0.3", asked.Link.Host);
        asked.Answer();
        Assert.Equal(CommandStage.Observed, (await other.WaitAsync(Limit)).Stage);
        Assert.All(dead, d => Assert.False(d.IsCompleted));
    }

    /// <summary>The device is taken out of the show: what waits is answered, and says so. Put back while the projector still carries a command out,
    /// it takes the next only as that has ended.</summary>
    [Fact]
    public async Task ADeviceTakenOutAnswersWhatWaitsAndComesBackToTheSameDoor()
    {
        var wall = new Wall();
        await using var m = new DeviceManager(wall, new ManualClock(), DeviceLog.None);
        await m.SetLinksAsync([Link()]).WaitAsync(Limit);
        var first = Shut(m, true);
        var asked = await wall.NextAsync();
        var waits = Shut(m, false);
        await m.SetLinksAsync([]).WaitAsync(Limit);
        var refused = await waits.WaitAsync(Limit);
        Assert.Equal((CommandStage.Refused, "not sent: the device was taken out of the show while this waited"), (refused.Stage, refused.Words));
        Assert.Equal((CommandStage.Refused, $"No projector link '{Id}'."), await Words(Shut(m, false)));

        await m.SetLinksAsync([Link()]).WaitAsync(Limit);
        var next = Shut(m, false);
        Assert.False(wall.HasMore, "a command went beside the one under way");
        asked.Answer();
        Assert.Equal(CommandStage.Observed, (await first.WaitAsync(Limit)).Stage);
        (await wall.NextAsync()).Answer();
        Assert.Equal(CommandStage.Observed, (await next.WaitAsync(Limit)).Stage);
    }

    /// <summary>The manager closes: who waits is told, the command under way is said to have been sent, and the close waits for no projector.</summary>
    [Fact]
    public async Task WhoWaitsAsTheManagerClosesIsAnswered()
    {
        var wall = new Wall();
        var m = new DeviceManager(wall, new ManualClock(), DeviceLog.None);
        await m.SetLinksAsync([Link()]).WaitAsync(Limit);
        var first = Shut(m, true);
        var asked = await wall.NextAsync();
        var waits = Shut(m, false);
        await m.DisposeAsync().AsTask().WaitAsync(Limit);
        Assert.Equal((CommandStage.Refused, "not sent: the node is stopping"), await Words(waits));
        Assert.Equal(CommandStage.Sent, (await first.WaitAsync(Limit)).Stage);
        Assert.Equal((CommandStage.Refused, "not sent: the node is stopping"), await Words(Shut(m, false)));
        Assert.False(wall.Made.Single().IsClosed, "the driver was closed under the command it carries out");
        asked.Answer();
        Assert.True(await Until(() => wall.Made.Single().IsClosed));
    }

    /// <summary>A command that fails gives its own fault, whatever became of the device meanwhile, and the next goes.</summary>
    [Fact]
    public async Task ACommandsOwnFaultIsSaidThoughTheDeviceWasEdited()
    {
        var wall = new Wall();
        await using var m = new DeviceManager(wall, new ManualClock(), DeviceLog.None);
        await m.SetLinksAsync([Link()]).WaitAsync(Limit);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fails = m.RunAsync(Id, async (_, _) =>
        {
            await gate.Task;
            throw new IOException("the cable");
        }, CancellationToken.None);
        var edit = m.SetLinksAsync([Link() with { Name = "Box two" }]);
        var next = Shut(m, true);
        gate.SetResult();
        Assert.Equal("the cable", (await Assert.ThrowsAsync<IOException>(() => fails.WaitAsync(Limit))).Message);
        await edit.WaitAsync(Limit);
        (await wall.NextAsync()).Answer();
        Assert.Equal(CommandStage.Observed, (await next.WaitAsync(Limit)).Stage);
    }

    private static async Task<(CommandStage Stage, string Words)> Words(Task<CommandResult> command)
    {
        var result = await command.WaitAsync(Limit);
        return (result.Stage, result.Words);
    }

    private static async Task<bool> Until(Func<bool> condition)
    {
        for (var i = 0; i < 1000 && !condition(); i++)
            await Task.Delay(10);
        return condition();
    }

    /// <summary>One question a projector was asked.</summary>
    private sealed record Ask(ProjectorLink Link, bool Closed, CancellationToken CalledBack)
    {
        private readonly TaskCompletionSource _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Answer() => _answer.TrySetResult();

        public Task AnswerAsync(CancellationToken ct) => _answer.Task.WaitAsync(ct);
    }

    /// <summary>The projectors of a rig: what each is asked comes here, and is answered by the test. Polls are answered at once unless held.</summary>
    private sealed class Wall : IProjectorDriverFactory
    {
        private readonly Channel<Ask> _asks = Channel.CreateUnbounded<Ask>();
        private readonly Channel<Ask> _polls = Channel.CreateUnbounded<Ask>();
        private readonly ConcurrentQueue<Driver> _made = new();

        public bool HoldsPolls { get; init; }

        public IReadOnlyCollection<Driver> Made => _made;

        public bool HasMore => _asks.Reader.TryPeek(out _);

        public Task<Ask> NextAsync() => _asks.Reader.ReadAsync().AsTask().WaitAsync(Limit);

        public Task<Ask> NextPollAsync() => _polls.Reader.ReadAsync().AsTask().WaitAsync(Limit);

        public IProjectorDriver Create(ProjectorLink link)
        {
            var driver = new Driver(link, this);
            _made.Enqueue(driver);
            return driver;
        }

        public sealed class Driver(ProjectorLink link, Wall wall) : ProjectorDriverBase(link, new InMemoryCredentialStore(), DeviceLog.None, DriverTimings.Fast)
        {
            private volatile bool _closed;

            public bool IsClosed => _closed;

            public override ProjectorProtocol Protocol => ProjectorProtocol.PjLink;

            public override DriverProvenance Provenance => DriverProvenance.VendorDocument;

            public override ProjectorCapabilities Capabilities => ProjectorCapabilities.Shutter | ProjectorCapabilities.Status;

            protected override Task<CommandResult> ConnectCoreAsync(CancellationToken ct) => Task.FromResult(CommandResult.Observed("connect", "ok"));

            protected override Task<CommandResult> RawCoreAsync(string line, CancellationToken ct) => NotPublished("raw lines");

            protected override async Task<CommandResult> ShutterCoreAsync(bool closed, CancellationToken ct)
            {
                var ask = new Ask(Link, closed, ct);
                await wall._asks.Writer.WriteAsync(ask, ct);
                await ask.AnswerAsync(ct);
                return CommandResult.Observed("shutter", closed ? "closed" : "open");
            }

            protected override async Task<DriverReading> StatusCoreAsync(CancellationToken ct)
            {
                if (wall.HoldsPolls)
                {
                    var poll = new Ask(Link, false, ct);
                    await wall._polls.Writer.WriteAsync(poll, ct);
                    await poll.AnswerAsync(ct);
                }
                return new DriverReading(CommandResult.Observed("status", "on"), Blank());
            }

            public override ValueTask DisposeAsync()
            {
                _closed = true;
                return ValueTask.CompletedTask;
            }
        }
    }
}
