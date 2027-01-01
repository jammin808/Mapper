using System.Collections.Concurrent;
using PlayMap.Core.Model;
using PlayMap.Devices.Commands;
using PlayMap.Devices.Drivers;
using PlayMap.Devices.Model;
using PlayMap.Devices.Tests.Simulators;
using PlayMap.Engine.Devices;

namespace PlayMap.Engine.Tests.Show;

/// <summary>PANIC SHUTTER and its CLEAR, pressed while the blades still move, against a PJLink projector on a socket: through the node's own
/// device service, manager and driver, and in both manners projectors have. One serves a single controller and drops whoever comes while its
/// blades move; the other takes connections side by side and carries each command out in its own time. Either way the room ends as the last press has
/// it.</summary>
public sealed class PanicProjectorTests
{
    private const string Close = "DEVICE SHUTTER dv_1 CLOSE";
    private const string Open = "DEVICE SHUTTER dv_1 OPEN";

    /// <summary>A PJLink projector whose blades take a while: it answers a mute once they have moved, and moves them though whoever asked has
    /// hung up.</summary>
    private sealed class Box(bool oneAtATime, int closeMs, int openMs) : FakeTcpServer
    {
        private readonly ConcurrentQueue<string> _moved = new();
        private int _busy;
        private int _begun;
        private int _dropped;
        private volatile bool _moving;
        private volatile bool _closed;
        private readonly ConcurrentQueue<string> _heard = new();

        /// <summary>The blades come to rest no sooner than this ends.</summary>
        public Task Rest { get; set; } = Task.CompletedTask;

        /// <summary>Every line that came, in order.</summary>
        public IReadOnlyList<string> Heard => [.. _heard];

        public bool Closed => _closed;

        /// <summary>The mutes the blades have begun to carry out.</summary>
        public int Begun => Volatile.Read(ref _begun);

        /// <summary>The mutes carried out, in the order the blades came to rest.</summary>
        public string Moved => string.Join(' ', _moved);

        /// <summary>The connections that came while the blades moved, and were turned away.</summary>
        public int Dropped => Volatile.Read(ref _dropped);

        protected override async Task ServeAsync(Stream stream, CancellationToken ct)
        {
            while (oneAtATime && Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            {
                if (_moving)
                {
                    Interlocked.Increment(ref _dropped);
                    return;
                }
                // Answered already, and about to notice that the one before has hung up.
                await Task.Delay(5, ct);
            }
            try
            {
                await WriteAsync(stream, "PJLINK 0\r", ct);
                while (await ReadUntilAsync(stream, (byte)'\r', ct) is { } line)
                    await WriteAsync(stream, await AnswerAsync(line.Length > 2 ? line[2..] : "", ct), ct);
            }
            finally
            {
                if (oneAtATime)
                    Volatile.Write(ref _busy, 0);
            }
        }

        private async Task<string> AnswerAsync(string body, CancellationToken ct)
        {
            var says = body is "POWR ?" or "CLSS ?" ? "1" : "ERR1";
            _heard.Enqueue(body);
            if (body is "AVMT 31" or "AVMT 30")
            {
                var close = body == "AVMT 31";
                _moving = true;
                Interlocked.Increment(ref _begun);
                await Task.Delay(close ? closeMs : openMs, ct);
                await Rest.WaitAsync(ct);
                _moving = false;
                _closed = close;
                _moved.Enqueue(close ? "close" : "open");
                says = "OK";
            }
            else if (body == "AVMT ?")
            {
                says = _closed ? "31" : "30";
            }
            return $"%1{body[..Math.Min(4, body.Length)]}={says}\r";
        }
    }

    private sealed class Rig : IAsyncDisposable
    {
        private readonly DeviceService _devices;
        private readonly IAsyncDisposable _attached;
        private readonly PlayMap.Core.Time.ManualClock _clock = new(5_000_000_000);

        public Rig(int port, DriverTimings? timings = null)
        {
            _devices = new DeviceService(new InMemoryCredentialStore(), _clock, new DeviceServiceOptions { PjLinkUdpPort = -1, Timings = timings ?? DriverTimings.Default });
            var project = ShowRig.OneScreen().WithStage(s => s with { Devices = [new DeviceLink("dv_1", "Box", "pjlink", "127.0.0.1", port, "", "", "op_1", 0, false)] });
            Show = new ShowRig(project, s => s with { Devices = _devices });
            _attached = _devices.Attach(Show.Engine);
        }

        public ShowRig Show { get; }

        /// <summary>The projector has been read since its last command.</summary>
        public Task<bool> PolledAsync() => ShowRig.Eventually(() => _devices.State("dv_1") is { Online: true });

        /// <summary>The projector's status poll falls due, and comes to its door.</summary>
        public Task PollFallsDue()
        {
            _clock.AdvanceMs(60_000);
            return _devices.Manager.PollDueAsync(CancellationToken.None);
        }

        /// <summary>The node's own lines that have ended, in the order they did.</summary>
        public string Ended => string.Join(" / ", Show.Engine.Journal.Recent(200).Where(r => r.Kind == "verb" && r.Who == "PlayMap").Select(r => r.Line));

        public async Task EndedAsync(params string[] lines)
        {
            var all = string.Join(" / ", lines);
            await ShowRig.Eventually(() => Ended.Length >= all.Length);
            Assert.Equal(all, Ended);
        }

        public async ValueTask DisposeAsync()
        {
            await _attached.DisposeAsync();
            await _devices.DisposeAsync();
            await Show.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(true, 600)]
    [InlineData(true, 1500)]
    [InlineData(false, 600)]
    [InlineData(false, 1500)]
    public async Task AClearWhileTheBladesCloseLeavesThemOpen(bool oneAtATime, int ms)
    {
        await using var box = new Box(oneAtATime, ms, 0);
        await using var rig = new Rig(box.Port);
        await rig.Show.Ok("PANIC SHUTTER");
        Assert.True(await ShowRig.Eventually(() => box.Begun == 1));
        await rig.Show.Ok("PANIC CLEAR");
        Assert.True(await ShowRig.Eventually(() => box.Moved.Split(' ').Length == 2), $"moved: {box.Moved}; turned away: {box.Dropped}");
        await rig.EndedAsync(Close, Open);
        Assert.Equal(("close open", false, 0), (box.Moved, box.Closed, box.Dropped));
    }

    [Theory]
    [InlineData(true, 600)]
    [InlineData(true, 1500)]
    [InlineData(false, 600)]
    [InlineData(false, 1500)]
    public async Task APanicWhileTheBladesOpenLeavesThemClosed(bool oneAtATime, int ms)
    {
        await using var box = new Box(oneAtATime, 0, ms);
        await using var rig = new Rig(box.Port);
        await rig.Show.Ok("PANIC SHUTTER");
        await rig.EndedAsync(Close);
        await rig.Show.Ok("PANIC CLEAR");
        Assert.True(await ShowRig.Eventually(() => box.Begun == 2));
        await rig.Show.Ok("PANIC SHUTTER");
        Assert.True(await ShowRig.Eventually(() => box.Moved.Split(' ').Length == 3), $"moved: {box.Moved}; turned away: {box.Dropped}");
        await rig.EndedAsync(Close, Open, Close);
        Assert.Equal(("close open close", true, 0), (box.Moved, box.Closed, box.Dropped));
    }

    /// <summary>The blades move twice for four presses, not four times: the two in the middle gave way while they waited.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FourPressesWhileTheBladesCloseMoveThemOnceMore(bool oneAtATime)
    {
        await using var box = new Box(oneAtATime, 600, 0);
        await using var rig = new Rig(box.Port);
        await rig.Show.Ok("PANIC SHUTTER");
        Assert.True(await ShowRig.Eventually(() => box.Begun == 1));
        await rig.Show.Ok("PANIC CLEAR");
        await rig.Show.Ok("PANIC SHUTTER");
        await rig.Show.Ok("PANIC CLEAR");
        await rig.EndedAsync(Close, Open);
        Assert.False(box.Closed);
        // A hand's goes behind whatever has been sent before it: nothing more had.
        await rig.Show.Ok(Close);
        Assert.Equal(("close open close", 0), (box.Moved, box.Dropped));
    }

    /// <summary>The projector never answers the PANIC's line: the driver gives it up, and the CLEAR's goes then.</summary>
    [Fact]
    public async Task ALineTheDriverGivesUpKeepsTheNextNoLonger()
    {
        await using var box = new Box(false, 600_000, 0);
        await using var rig = new Rig(box.Port, DriverTimings.Fast);
        await rig.Show.Ok("PANIC SHUTTER");
        Assert.True(await ShowRig.Eventually(() => box.Begun == 1));
        await rig.Show.Ok("PANIC CLEAR");
        await rig.EndedAsync(Close, Open);
        Assert.Equal("open", box.Moved);
    }

    /// <summary>The status poll falls due after the PANIC was pressed: it is read after the PANIC's line, however long a read takes.</summary>
    [Fact]
    public async Task APollThatFallsDueAfterThePressGoesBehindItsLine()
    {
        await using var box = new Box(true, 0, 0);
        await using var rig = new Rig(box.Port);
        await rig.Show.Ok("PANIC SHUTTER");
        await rig.EndedAsync(Close);
        Assert.True(await rig.PolledAsync());
        var rest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        box.Rest = rest.Task;
        await rig.Show.Ok("PANIC CLEAR");
        Assert.True(await ShowRig.Eventually(() => box.Begun == 2));
        await rig.Show.Ok("PANIC SHUTTER");
        var poll = rig.PollFallsDue();
        rest.SetResult();
        await rig.EndedAsync(Close, Open, Close);
        await poll;
        Assert.Equal(("close open close", 0), (box.Moved, box.Dropped));
        var heard = box.Heard.SkipWhile(l => l != "AVMT 30").Skip(1).TakeWhile(l => l != "AVMT 31");
        Assert.DoesNotContain(heard, l => l != "AVMT ?");
    }

    /// <summary>The device is edited while the blades move, before the next press or after it: the line under way is let end all the same, and the
    /// next goes then, never beside it.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    public async Task ADeviceEditedWhileTheBladesMoveEndsAsTheLastPressHasIt(bool oneAtATime, bool closing, bool pressedFirst)
    {
        await using var box = new Box(oneAtATime, closing ? 1000 : 0, closing ? 0 : 1000);
        await using var rig = new Rig(box.Port);
        await rig.Show.Ok("PANIC SHUTTER");
        if (!closing)
        {
            await rig.EndedAsync(Close);
            await rig.Show.Ok("PANIC CLEAR");
        }
        Assert.True(await ShowRig.Eventually(() => box.Begun == (closing ? 1 : 2)));
        var last = closing ? "PANIC CLEAR" : "PANIC SHUTTER";
        if (pressedFirst)
            await rig.Show.Ok(last);
        await rig.Show.Ok("SET dv_1 name \"Box two\"");
        if (!pressedFirst)
            await rig.Show.Ok(last);
        await rig.EndedAsync(closing ? [Close, Open] : [Close, Open, Close]);
        Assert.Equal((closing ? "close open" : "close open close", 0), (box.Moved, box.Dropped));
    }

    /// <summary>One person clears the PANIC while the blades close, and another shuts that projector by hand: the last command given stands.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHandsCommandGivenAfterTheClearStands(bool oneAtATime)
    {
        await using var box = new Box(oneAtATime, 600, 0);
        await using var rig = new Rig(box.Port);
        await rig.Show.Ok("PANIC SHUTTER");
        Assert.True(await ShowRig.Eventually(() => box.Begun == 1));
        await rig.Show.Ok("PANIC CLEAR");
        await rig.Show.Ok(Close);
        Assert.Equal(("close open close", true, 0), (box.Moved, box.Closed, box.Dropped));
    }
}
