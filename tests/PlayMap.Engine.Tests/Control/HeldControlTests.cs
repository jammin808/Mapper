using System.Net.Sockets;
using System.Text.Json;
using PlayMap.Core.Bus;
using PlayMap.Core.Control;
using PlayMap.Core.Control.Osc;
using PlayMap.Core.Model;
using PlayMap.Core.Show;
using PlayMap.Core.Time;
using PlayMap.Devices.Midi;

namespace PlayMap.Engine.Tests.Control;

/// <summary>What the control surfaces send while one of their lines is held on a gate: a make-safe line that waits holds the air, whatever
/// surface it came from; every line runs once, in the order it was heard, and nothing is left held however its turn ended.</summary>
public sealed class HeldControlTests
{
    private const string Slow = "SYNC APPLY";

    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<string> _ran = [];

    /// <summary>Held until the test opens it, and never for good: a test that failed before it did still ends.</summary>
    private Task Gate() => Task.WhenAny(_gate.Task, Task.Delay(TimeSpan.FromSeconds(60)));

    private async Task<ControlRig> StartAsync(FakeMidiBackend? midi = null, Func<NodeSettings, NodeSettings>? node = null)
    {
        var rig = await ControlRig.StartAsync(BindingEngineTests.Show(), service: true, midi: midi, clock: new ManualClock(1_000_000_000), node: node);
        return rig;
    }

    /// <summary>The slow line runs and is held; what runs after it is kept in its order.</summary>
    private async Task HoldAsync(ControlRig rig, Socket surface)
    {
        rig.Engine.RowHeldForTests = (line, _) =>
        {
            if (line.Raw == Slow)
            {
                _reached.TrySetResult();
                return Gate();
            }
            lock (_ran)
                _ran.Add(line.Raw);
            return Task.CompletedTask;
        };
        await SendAsync(surface, rig, Text(Slow));
        await _reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private string[] Ran
    {
        get
        {
            lock (_ran)
                return [.. _ran];
        }
    }

    private static Socket Client() => ControlRig.Udp(ControlRig.Loopback, 0);

    private static OscMessage Text(string line) => OscMessage.Of("/playmap/line", OscArg.S(line));

    private static Task SendAsync(Socket surface, ControlRig rig, IOscPacket packet) =>
        surface.SendToAsync(OscCodec.Write(packet), SocketFlags.None, rig.Service!.OscLocal!);

    private static async Task Pass(ControlRig rig, double ms)
    {
        rig.Clock!.AdvanceMs(ms);
        var now = rig.Engine.LeaderNowNs;
        await ControlRig.Until(() => rig.Engine.ShowTickedNs >= now, "the lane's tick");
    }

    /// <summary>As many make-safe lines are heard, and long enough ago that each has its hold.</summary>
    private static async Task HeardAsync(ControlRig rig, int held)
    {
        await ControlRig.Until(() => rig.Service!.Held == held, $"{held} lines heard", () => $"{rig.Service!.Held}");
        await Pass(rig, 1);
        await Pass(rig, MakeSafe.TurnWaitMs);
        await Pass(rig, 5_000);
    }

    private static float Gain(ControlRig rig) => rig.Engine.Air.EffectiveBlackout ? 0 : rig.Engine.AirGain("op_1", rig.Engine.LeaderNowNs);

    private async Task EndsAsync(ControlRig rig, params string[] ran)
    {
        Assert.Empty(Ran);
        _gate.TrySetResult();
        await ControlRig.Until(() => Ran.Length >= ran.Length && rig.Service!.Held == 0, "the lines' turns", () => string.Join("; ", Ran));
        Assert.Equal(ran, Ran);
    }

    [Fact]
    public async Task AnOscPanicBehindAnotherSurfacesLineHoldsTheRoomDarkUntilItsTurn()
    {
        await using var rig = await StartAsync();
        using var slow = Client();
        using var surface = Client();
        await HoldAsync(rig, slow);
        await SendAsync(surface, rig, Text("MASTER 60"));
        await SendAsync(surface, rig, Text("PANIC"));
        await HeardAsync(rig, 1);
        Assert.Equal(0f, Gain(rig));
        Assert.Null(rig.Engine.Air.Panic);
        Assert.Contains(rig.Engine.Journal.Recent(20), r => r.Kind == "hold" && r.Text.StartsWith("held dark: PANIC by OSC ", StringComparison.Ordinal));
        await EndsAsync(rig, "MASTER 60", "PANIC");
        Assert.NotNull(rig.Engine.Air.Panic);
    }

    /// <summary>A bundle's own slow line holds up the make-safe line after it as another surface's would, and a way back after that has its
    /// turn.</summary>
    [Fact]
    public async Task ABundleIsHeldByItsOwnSlowLineAndEndsInStrictOrder()
    {
        await using var rig = await StartAsync();
        using var surface = Client();
        rig.Engine.RowHeldForTests = (line, _) => line.Raw == Slow ? Gate() : Task.CompletedTask;
        await SendAsync(surface, rig, new OscBundle(OscBundle.Immediately, [Text(Slow), Text("BLACKOUT ON"), Text("BLACKOUT OFF"), Text("MASTER 40")]));
        await HeardAsync(rig, 1);
        Assert.Equal(0f, Gain(rig));
        Assert.False(rig.Engine.Air.Blackout);
        _gate.TrySetResult();
        await ControlRig.Until(() => Math.Abs(rig.Engine.Air.Master.To - 0.4f) < 1e-6f && rig.Service!.Held == 0, "the bundle's last line");
        await Pass(rig, 1);
        await Pass(rig, 5_000);
        Assert.Equal(0.4f, Gain(rig), 3);
    }

    /// <summary>A pad pressed twice is two presses: the fact is read at each one's own turn, so the room ends as strict order has it.</summary>
    [Theory]
    [InlineData("BLACKOUT TOGGLE", 250)]
    [InlineData("BLACKOUT TOGGLE", 60)]
    [InlineData("FREEZE TOGGLE", 250)]
    [InlineData("BLACKOUT ON", 250)]
    public async Task APadPressedTwiceBehindASlowLineEndsWhereItBegan(string target, int apartMs)
    {
        var midi = new FakeMidiBackend();
        midi.Plug("PAD");
        await using var rig = await StartAsync(midi);
        using var bound = JsonDocument.Parse((await rig.Ok($"BIND ADD MIDI NOTE 1 60 TO {target}")).Payload!);
        if (target == "BLACKOUT ON")
            await rig.Ok($"SET {bound.RootElement.GetProperty("id").GetString()} shape.behaviour toggle");
        using var slow = Client();
        await HoldAsync(rig, slow);
        Assert.Equal(1, midi.Play("PAD", [0x90, 60, 127], rig.Clock!.NowNs));
        await Pass(rig, apartMs);
        Assert.Equal(1, midi.Play("PAD", [0x90, 60, 127], rig.Clock.NowNs));
        await HeardAsync(rig, 2);
        if (target.StartsWith("BLACKOUT", StringComparison.Ordinal))
            Assert.Equal(0f, Gain(rig));
        else
            Assert.True(rig.Engine.AirLevelsNow!.Hold("op_1", rig.Engine.LeaderNowNs));
        _gate.TrySetResult();
        await ControlRig.Until(() => Ran.Length == 2 && rig.Service!.Held == 0, "both presses' turns", () => string.Join("; ", Ran));
        Assert.True(rig.Engine.Air is { Blackout: false, Frozen: false });
        await Pass(rig, 1);
        await Pass(rig, 5_000);
        Assert.Equal(1f, Gain(rig));
        Assert.NotEqual(true, rig.Engine.AirLevelsNow?.Hold("op_1", rig.Engine.LeaderNowNs));
    }

    /// <summary>A press that fires only once held is no line yet, so it holds nothing; released before its turn it fires nothing.</summary>
    [Fact]
    public async Task AHoldToFirePressHoldsNothing()
    {
        var midi = new FakeMidiBackend();
        midi.Plug("PAD");
        await using var rig = await StartAsync(midi);
        using var bound = JsonDocument.Parse((await rig.Ok("BIND ADD MIDI NOTE 1 60 TO PANIC")).Payload!);
        await rig.Ok($"SET {bound.RootElement.GetProperty("id").GetString()} shape.holdMs 500");
        using var slow = Client();
        await HoldAsync(rig, slow);
        Assert.Equal(1, midi.Play("PAD", [0x90, 60, 127], rig.Clock!.NowNs));
        await Pass(rig, 1_000);
        Assert.Equal(1, midi.Play("PAD", [0x80, 60, 0], rig.Clock.NowNs));
        Assert.Equal(0, rig.Service!.Held);
        Assert.Null(rig.Engine.AirLevelsNow);
        _gate.TrySetResult();
        await SendAsync(slow, rig, Text("MASTER 60"));
        await ControlRig.Until(() => Ran.Contains("MASTER 60"), "the line after both");
        Assert.Equal(["MASTER 60"], Ran);
        Assert.Null(rig.Engine.Air.Panic);
    }

    /// <summary>A bound address, a press as T and as a level that rises, holds the air; the level's fall, a sender that is not paired and a
    /// learn that waits for a control do not.</summary>
    [Fact]
    public async Task ABoundOscPressHoldsTheAirAndWhatFiresNothingDoesNot()
    {
        await using var rig = await StartAsync();
        await rig.Ok("BIND ADD OSC /1/push1 TO PANIC");
        await rig.Ok("BIND ADD OSC /1/push2 TO BLACKOUT ON");
        using var slow = Client();
        using var surface = Client();
        await HoldAsync(rig, slow);
        await SendAsync(surface, rig, OscMessage.Of("/1/push1", OscArg.F(0f)));
        await SendAsync(surface, rig, OscMessage.Of("/1/push1", OscArg.F(1f)));
        await HeardAsync(rig, 1);
        Assert.Equal(0f, Gain(rig));
        await SendAsync(surface, rig, OscMessage.Of("/1/push2", OscArg.Bool(true)));
        await ControlRig.Until(() => rig.Service!.Held == 2, "the second press");
        await EndsAsync(rig, "PANIC", "BLACKOUT ON");
    }

    [Fact]
    public async Task ASenderThatIsNotPairedHoldsNothing()
    {
        await using var rig = await StartAsync(node: n => n with { Token = "token-of-the-node", TrustLoopback = false });
        using var surface = Client();
        for (var i = 0; i < 50; i++)
            await SendAsync(surface, rig, Text("PANIC"));
        await SendAsync(surface, rig, OscMessage.Of("/playmap/ping"));
        await ControlRig.Until(() => rig.State().GetProperty("control").GetProperty("osc").GetProperty("refused").GetInt64() >= 50, "the refusals");
        Assert.Equal(0, rig.Service!.Held);
        Assert.Null(rig.Engine.AirLevelsNow);
    }

    [Fact]
    public async Task WhileALearnListensNothingItMightTakeIsHeldFor()
    {
        var midi = new FakeMidiBackend();
        midi.Plug("PAD");
        await using var rig = await StartAsync(midi);
        await rig.Ok("BIND ADD MIDI NOTE 1 60 TO PANIC");
        await rig.Ok("BIND LEARN MASTER");
        Assert.Empty(rig.Engine.ControlInput.Hears(new InputEvent(InputAddress.Parse("MIDI NOTE 1 60", out _)!.Value, InputKind.Press, 1, 127, 7, 0)));
        await rig.Ok("BIND LEARN OFF");
        Assert.Single(rig.Engine.ControlInput.Hears(new InputEvent(InputAddress.Parse("MIDI NOTE 1 60", out _)!.Value, InputKind.Press, 1, 127, 7, 0)));
    }

    /// <summary>However an item leaves the queue its tickets are over: the queue full, the service stopped, an item offered after.</summary>
    [Fact]
    public async Task ADroppedItemAndOneOfferedAfterTheStopAreLetGo()
    {
        var midi = new FakeMidiBackend();
        midi.Plug("PAD");
        await using var rig = await StartAsync(midi);
        await rig.Ok("BIND ADD MIDI NOTE 1 60 TO PANIC");
        await rig.Ok("BIND ADD MIDI NOTE 1 61 TO MASTER 0");
        using var slow = Client();
        await HoldAsync(rig, slow);
        for (var i = 0; i < 9_000; i++)
            midi.Play("PAD", [0x90, 62, 127], rig.Clock!.NowNs);
        midi.Play("PAD", [0x90, 60, 127], rig.Clock!.NowNs);
        Assert.Equal(0, rig.Service!.Held);
        Assert.Contains(rig.Engine.Journal.Recent(50), r => r.Text.StartsWith("control input is lost", StringComparison.Ordinal));
        var stop = rig.Service.DisposeAsync().AsTask();
        _gate.TrySetResult();
        await stop.WaitAsync(TimeSpan.FromSeconds(30));
        midi.Play("PAD", [0x90, 61, 127], rig.Clock.NowNs);
        Assert.Equal(0, rig.Service.Held);
        await Pass(rig, 1);
        await Pass(rig, 2_000);
        Assert.Equal(1f, Gain(rig));
        Assert.DoesNotContain(rig.Engine.Journal.Recent(50), r => r.Kind == "hold");
    }

    /// <summary>What waits when the service stops is let go with it, though the line before it never ended.</summary>
    [Fact]
    public async Task WhatWaitsWhenTheServiceStopsIsLetGo()
    {
        var midi = new FakeMidiBackend();
        midi.Plug("PAD");
        await using var rig = await StartAsync(midi);
        await rig.Ok("BIND ADD MIDI NOTE 1 60 TO PANIC");
        using var slow = Client();
        await HoldAsync(rig, slow);
        midi.Play("PAD", [0x90, 60, 127], rig.Clock!.NowNs);
        await HeardAsync(rig, 1);
        Assert.Equal(0f, Gain(rig));
        var stop = rig.Service!.DisposeAsync().AsTask();
        _gate.TrySetResult();
        await stop.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(0, rig.Service.Held);
        await Pass(rig, 1);
        await Pass(rig, 1);
        await Pass(rig, 2_000);
        Assert.Equal(1f, Gain(rig));
    }
}
