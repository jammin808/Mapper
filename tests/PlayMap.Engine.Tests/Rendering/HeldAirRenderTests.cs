using PlayMap.Core.Led;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Led;
using PlayMap.Engine.Tests.VideoIo;

namespace PlayMap.Engine.Tests.Rendering;

/// <summary>What a room shows while the air is held and once it is let go, read back from the render host: a freeze that began under a hold
/// takes one fresh frame, output by output, so what stays is the picture of the line's own turn at the air's light, on the outputs, in a
/// send that follows the air and on LEDs alike; a picture frozen before the hold is the picture that comes back.</summary>
[Collection("render host")]
public sealed class HeldAirRenderTests
{
    private static readonly SessionInfo Remote = new("w1", "wire", "10.0.0.9", false, "Remote desk", true);

    private static HeldLine Hear(EngineCore engine, string line)
    {
        Assert.True(WireGrammar.TryParse(line, out var parsed, out var error), error?.Reason);
        var ticket = new HeldLine(parsed, Remote);
        engine.Hear(ticket);
        return ticket;
    }

    private static async Task Turn(HostRig rig, HeldLine ticket)
    {
        ticket.Begin();
        Assert.True((await rig.Engine.HandleAsync(ticket.Line, ticket.Session, CancellationToken.None)).Ok, ticket.Line.Raw);
        ticket.Dispose();
    }

    /// <summary>Moves the clock on in steps a frame and a tick see each of.</summary>
    private static async Task Pass(HostRig rig, double ms)
    {
        for (var left = ms; left > 0; left -= 100)
        {
            rig.Clock.AdvanceMs(Math.Min(left, 100));
            var now = rig.Engine.LeaderNowNs;
            Assert.True(await OpsRig.Eventually(() => rig.Engine.ShowTickedNs >= now), "the lane did not tick");
            await rig.Host.FramesAsync(2).WaitAsync(HostRig.Patience);
        }
    }

    private static async Task<(int R, int G, int B)> Centre(HostRig rig, string output = "op_1") => HostRig.At(await rig.Read(output), 64, 32, 24);

    private static HostRig One(string colour = "#FF0000") => HostRig.Start(HostRig.WithOutputs(HostRig.Screen("op_1", SourceRef.Solid(colour), 64, 48)));

    private static readonly (int, int, int) Red = (255, 0, 0);
    private static readonly (int, int, int) Green = (0, 255, 0);
    private static readonly (int, int, int) Black = (0, 0, 0);

    [Theory]
    [InlineData("FREEZE ON")]
    [InlineData("PANIC FREEZE")]
    public async Task AFreezeSentBehindABlackoutAndItsWayBackKeepsTheLitPicture(string freeze)
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        var black = Hear(rig.Engine, "BLACKOUT ON");
        var still = Hear(rig.Engine, freeze);
        await Pass(rig, 102);
        await Pass(rig, 10);
        Assert.Equal(Black, await Centre(rig));
        await Turn(rig, black);
        await rig.Ok("BLACKOUT OFF");
        await Turn(rig, still);
        await Pass(rig, 1000);
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok(freeze == "FREEZE ON" ? "FREEZE OFF" : "PANIC CLEAR FADE 0");
        await Pass(rig, 100);
        Assert.Equal(Green, await Centre(rig));
    }

    [Theory]
    [InlineData("FREEZE ON")]
    [InlineData("PANIC FREEZE")]
    public async Task TheFreezeKeepsThePictureOfItsOwnTurn(string freeze)
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        var still = Hear(rig.Engine, freeze);
        await Pass(rig, 102);
        await Pass(rig, 10);
        // The line before it, still running as the hold was laid, changes the picture: the hold keeps the old one until the turn.
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        Assert.Equal(Red, await Centre(rig));
        await Turn(rig, still);
        await Pass(rig, 300);
        Assert.Equal(Green, await Centre(rig));
        await rig.Ok("OUTPUT SOURCE op_1 color:#0000FF");
        await Pass(rig, 100);
        Assert.Equal(Green, await Centre(rig));
    }

    /// <summary>What is sent behind a freeze is not on the air: the picture kept is the one the freeze met in its own turn, whatever ran
    /// before the next frame was drawn.</summary>
    [Theory]
    [InlineData("FREEZE ON", "OUTPUT SOURCE op_1 color:#00FF00")]
    [InlineData("PANIC FREEZE", "PATTERN GRID")]
    [InlineData("PANIC FREEZE", "OUTPUT SOURCE op_1 color:#00FF00")]
    [InlineData("FREEZE ON", "PATTERN GRID")]
    public async Task ALookSentBehindAFreezeThatWaitedIsNotInThePictureItKeeps(string freeze, string look)
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        var lit = await rig.Read("op_1");
        var still = Hear(rig.Engine, freeze);
        await Pass(rig, 102);
        await Pass(rig, 10);
        await Turn(rig, still);
        await rig.Ok(look);
        await Pass(rig, 1000);
        Assert.Equal(lit, await rig.Read("op_1"));
    }

    /// <summary>One person's freeze while the air is dark for another's line that waits, and a look after it: what comes back with the light
    /// is what the freeze met.</summary>
    [Theory]
    [InlineData("BLACKOUT ON", "BLACKOUT OFF", "FREEZE ON")]
    [InlineData("BLACKOUT ON", "BLACKOUT OFF", "PANIC FREEZE")]
    [InlineData("MASTER 0", "MASTER 100", "FREEZE ON")]
    [InlineData("PANIC HARD", "PANIC CLEAR FADE 0", "FREEZE ON")]
    public async Task AFreezeUnderAnothersDarkHoldKeepsWhatItMet(string dark, string back, string freeze)
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        var waits = Hear(rig.Engine, dark);
        await Pass(rig, 102);
        await Pass(rig, 10);
        Assert.Equal(Black, await Centre(rig));
        await rig.Ok(freeze);
        await Pass(rig, 100);
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        Assert.Equal(Black, await Centre(rig));
        await Turn(rig, waits);
        await rig.Ok(back);
        await Pass(rig, 1000);
        Assert.Equal(Red, await Centre(rig));
    }

    /// <summary>A freeze whose own turn came under a blackout keeps its black, as it does with nothing slow before it.</summary>
    [Fact]
    public async Task AFreezeThatMetABlackoutStaysBlack()
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        var black = Hear(rig.Engine, "BLACKOUT ON");
        var still = Hear(rig.Engine, "FREEZE ON");
        await Pass(rig, 102);
        await Pass(rig, 10);
        await Turn(rig, black);
        await Turn(rig, still);
        await Pass(rig, 200);
        await rig.Ok("BLACKOUT OFF");
        await Pass(rig, 1000);
        Assert.Equal(Black, await Centre(rig));
        await rig.Ok("FREEZE OFF");
        await Pass(rig, 100);
        Assert.Equal(Red, await Centre(rig));
    }

    /// <summary>A blackout and its way back have run and the freeze still waits: the room is lit and still, not left black.</summary>
    [Fact]
    public async Task AFreezeThatStillWaitsAfterABlackoutLeavesTheLightOn()
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        var black = Hear(rig.Engine, "BLACKOUT ON");
        var still = Hear(rig.Engine, "FREEZE ON");
        await Pass(rig, 102);
        await Turn(rig, black);
        await Pass(rig, 50);
        await rig.Ok("BLACKOUT OFF");
        await Pass(rig, 1000);
        Assert.Equal(Red, await Centre(rig));
        still.Dispose();
    }

    /// <summary>The same on a room the master has darkened, with nothing waiting at all.</summary>
    [Fact]
    public async Task AFreezeOnADimmedRoomKeepsWhatItMet()
    {
        await using var rig = One();
        await rig.Ok("MASTER 50");
        await Pass(rig, 100);
        Assert.InRange((await Centre(rig)).R, 126, 129);
        await rig.Ok("FREEZE ON");
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        await rig.Ok("MASTER 100");
        await Pass(rig, 100);
        Assert.Equal(Red, await Centre(rig));
    }

    /// <summary>A scan's own frame is black under a blackout that waits, as it is under one that ran, and is shown again if the line is
    /// refused; the scan is told nothing.</summary>
    [Fact]
    public async Task AScansOwnFrameIsBlackUnderABlackoutThatWaits()
    {
        await using var rig = One();
        var gray = new byte[64 * 48];
        Array.Fill(gray, (byte)200);
        await rig.Host.ShowAsync("op_1", gray, 64, 48, CancellationToken.None).WaitAsync(HostRig.Patience);
        Assert.Equal((200, 200, 200), await Centre(rig));
        var black = Hear(rig.Engine, "BLACKOUT ON");
        await Pass(rig, 102);
        await Pass(rig, 10);
        Assert.Equal(Black, await Centre(rig));
        // The next frame of the same scan is taken and answered, and lights nothing.
        await rig.Host.ShowAsync("op_1", gray, 64, 48, CancellationToken.None).WaitAsync(HostRig.Patience);
        Assert.Equal(Black, await Centre(rig));
        black.Dispose();
        await Pass(rig, 1000);
        Assert.Equal((200, 200, 200), await Centre(rig));
    }

    [Fact]
    public async Task APictureFrozenBeforeTheHoldComesBackAsItWas()
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok("FREEZE ON");
        await Pass(rig, 50);
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        var panic = Hear(rig.Engine, "PANIC HARD");
        await Pass(rig, 102);
        await Pass(rig, 10);
        Assert.Equal(Black, await Centre(rig));
        await Turn(rig, panic);
        await rig.Ok("PANIC CLEAR FADE 0");
        await Pass(rig, 1000);
        Assert.Equal(Red, await Centre(rig));
    }

    /// <summary>MASTER 0, FREEZE ON, MASTER 100 in one burst: dark while they wait, the frozen picture lit at the end.</summary>
    [Fact]
    public async Task AFreezeBetweenAMasterDownAndUpIsLitAtTheEnd()
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        var down = Hear(rig.Engine, "MASTER 0");
        var still = Hear(rig.Engine, "FREEZE ON");
        await Pass(rig, 102);
        await Pass(rig, 10);
        Assert.Equal(Black, await Centre(rig));
        await Turn(rig, down);
        await Turn(rig, still);
        await rig.Ok("MASTER 100");
        await Pass(rig, 1000);
        Assert.Equal(Red, await Centre(rig));
    }

    /// <summary>Another operator's freeze while a hold lies on one output alone: the others are still from that frame on.</summary>
    [Fact]
    public async Task AFreezeWhileOneOutputIsHeldStillsTheOthersAtOnce()
    {
        await using var rig = HostRig.Start(HostRig.WithOutputs(HostRig.Screen("op_1", SourceRef.Solid("#FF0000"), 64, 48), HostRig.Screen("op_2", SourceRef.Solid("#FF0000"), 64, 48)));
        Assert.Equal((Red, Red), (await Centre(rig), await Centre(rig, "op_2")));
        var panic = Hear(rig.Engine, "PANIC HARD ON op_1");
        await Pass(rig, 102);
        await Pass(rig, 10);
        await rig.Ok("FREEZE ON");
        await Pass(rig, 20);
        await rig.Ok("OUTPUT SOURCE op_2 color:#00FF00");
        await Pass(rig, 100);
        Assert.Equal((Black, Red), (await Centre(rig), await Centre(rig, "op_2")));
        await Turn(rig, panic);
        await Pass(rig, 1000);
        Assert.Equal((Black, Red), (await Centre(rig), await Centre(rig, "op_2")));
        await rig.Ok("PANIC CLEAR FADE 0");
        await Pass(rig, 100);
        Assert.Equal((Red, Red), (await Centre(rig), await Centre(rig, "op_2")));
    }

    [Fact]
    public async Task NoIdentifyCardIsDrawnOverABlackoutThatWaits()
    {
        await using var rig = One("#000000");
        await rig.Ok("OUTPUT IDENTIFY ALL 60");
        await Pass(rig, 50);
        Assert.Contains(await rig.Read("op_1"), b => b is > 0 and < 255);
        var black = Hear(rig.Engine, "BLACKOUT ON");
        await Pass(rig, 102);
        await Pass(rig, 10);
        var px = await rig.Read("op_1");
        Assert.All(Enumerable.Range(0, px.Length / 4), i => Assert.Equal((0, 0, 0), (px[i * 4], px[i * 4 + 1], px[i * 4 + 2])));
        black.Dispose();
        await Pass(rig, 1000);
        Assert.Contains(await rig.Read("op_1"), b => b is > 0 and < 255);
    }

    /// <summary>A canvas sent as the air is, beside an output that shows it.</summary>
    private sealed class SendRig : IAsyncDisposable
    {
        private readonly FakeVideoProvider _provider;
        private readonly FakeSink _sink;

        public SendRig()
        {
            var clock = new PlayMap.Core.Time.ManualClock(5_000_000_000);
            _provider = new FakeVideoProvider(LiveProtocol.Omt, clock);
            var canvas = new Canvas("cv_main", "Main", 64, 36, "#C0C0C0", []);
            var send = new VideoSend("sd_air", "Air", SendProtocol.Omt, "canvas:cv_main", 0, 0, 0, SendFormat.Uyvy, true) { OnlyWhenWatched = false };
            Rig = HostRig.Start(HostRig.WithOutputs(HostRig.Screen("op_1", SourceRef.Canvas("cv_main"), 64, 36)) with { Canvases = [canvas], Sends = [send] },
                clock: clock, services: s => s with { SendProviders = [_provider] });
            Rig.Engine.VideoIo.Reconcile(Rig.Engine.Store.Project);
            _sink = Assert.Single(_provider.Sinks);
        }

        public HostRig Rig { get; }

        public async Task<byte> Luma()
        {
            var sent = _sink.Stats.Sent;
            for (var i = 0; i < 200 && _sink.Stats.Sent < sent + 4; i++)
                await Pass(Rig, 20);
            lock (_sink.Frames)
                return _sink.Frames[^1][1];
        }

        public async ValueTask DisposeAsync()
        {
            await Rig.DisposeAsync();
            _provider.Dispose();
        }
    }

    /// <summary>A canvas sent as the air is, with nobody else's levels: lit at the end, as the output is.</summary>
    [Theory]
    [InlineData("FREEZE ON")]
    [InlineData("PANIC FREEZE")]
    public async Task ASendThatFollowsTheAirIsLitAtTheEndToo(string freeze)
    {
        await using var send = new SendRig();
        var rig = send.Rig;
        var lit = await send.Luma();
        Assert.True(lit > 150, $"the send began at luma {lit}");
        var black = Hear(rig.Engine, "BLACKOUT ON");
        var still = Hear(rig.Engine, freeze);
        await Pass(rig, 102);
        Assert.Equal(16, await send.Luma());
        await Turn(rig, black);
        await rig.Ok("BLACKOUT OFF");
        await Turn(rig, still);
        await Pass(rig, 1000);
        Assert.Equal(lit, await send.Luma());
    }

    /// <summary>A send whose air was still before the hold goes dark with the outputs, half dark with them, and comes back as it was.</summary>
    [Theory]
    [InlineData("FREEZE ON", "BLACKOUT ON")]
    [InlineData("PANIC FREEZE", "BLACKOUT ON")]
    [InlineData("FREEZE ON", "MASTER 0")]
    [InlineData("FREEZE ON", "PANIC HARD")]
    public async Task ASendStillBeforeTheHoldGoesDarkWithTheOutputs(string freeze, string dark)
    {
        await using var send = new SendRig();
        var rig = send.Rig;
        var lit = await send.Luma();
        await rig.Ok(freeze);
        await Pass(rig, 50);
        await rig.Ok("SET cv_main background \"#400000\"");
        Assert.Equal(lit, await send.Luma());
        var waits = Hear(rig.Engine, dark);
        await Pass(rig, 102);
        await Pass(rig, 10);
        Assert.Equal(16, await send.Luma());
        waits.Dispose();
        await Pass(rig, 1000);
        Assert.Equal(lit, await send.Luma());
    }

    /// <summary>The picture a send keeps is the freeze's own too: not the dark of the hold it came under, nor a look sent after it.</summary>
    [Fact]
    public async Task ASendsFreezeUnderAnothersDarkHoldKeepsWhatItMet()
    {
        await using var send = new SendRig();
        var rig = send.Rig;
        var lit = await send.Luma();
        var waits = Hear(rig.Engine, "BLACKOUT ON");
        await Pass(rig, 102);
        Assert.Equal(16, await send.Luma());
        await rig.Ok("FREEZE ON");
        await rig.Ok("SET cv_main background \"#400000\"");
        await Pass(rig, 100);
        waits.Dispose();
        await Pass(rig, 1000);
        Assert.Equal(lit, await send.Luma());
    }

    /// <summary>A strip that samples an output and one that samples a canvas: both lit at the end, with nothing sent after the freeze.</summary>
    [Theory]
    [InlineData("FREEZE ON", false)]
    [InlineData("PANIC FREEZE", false)]
    [InlineData("FREEZE ON", true)]
    [InlineData("PANIC FREEZE", true)]
    public async Task TheLedsAreLitAtTheEndToo(string freeze, bool look)
    {
        const string Node = "ln00000001";
        LedFixture Strip(string id, LedSpace space, string of, int first) =>
            new(id, id, "builtin:rgb", space, of, Transform3.Identity with { Position = new Vec3d(0, 16, 0) },
                new LedLayout(LedShape.Line, 4, 1, new Vec3d(63, 0, 0), LedStart.TopLeft, false, false, []), new LedPatch(Node, 0, first), LedSampling.Point, 0,
                LedColor.Neutral, true, false, false, "#FF8800", []);
        var project = HostRig.WithOutputs(HostRig.Screen("op_1", SourceRef.Canvas("cv_main"), 64, 36)) with
        {
            Canvases = [new Canvas("cv_main", "Main", 64, 36, "#FF0000", [])],
            Leds = new LedRig
            {
                Nodes = [new LedNode(Node, "Bar", LedProtocol.Ddp, LedHostRig.Address(72), 0, true, 0, 0, LedSync.Latch, 510, "#FFFFFF")],
                Fixtures = [Strip("lf00000001", LedSpace.Output, "op_1", 1), Strip("lf00000002", LedSpace.Canvas, "cv_main", 13)],
            },
        };
        await using var rig = LedHostRig.Start(project);
        await LedVerbTests.Ok(rig.Engine, "LED OUTPUT ON");
        async Task Step(double ms)
        {
            for (var left = ms; left > 0; left -= 100)
            {
                rig.Clock.AdvanceMs(Math.Min(left, 100));
                var now = rig.Engine.LeaderNowNs;
                Assert.True(await OpsRig.Eventually(() => rig.Engine.ShowTickedNs >= now), "the lane did not tick");
                await rig.Step(1);
            }
        }
        async Task<byte[]> Slots() => (await rig.Monitor(Node, 0)).Slots[..24];
        await Step(200);
        var lit = await Slots();
        Assert.Equal([255, 0, 0], lit[..3]);
        Assert.Equal([255, 0, 0], lit[12..15]);
        var black = Hear(rig.Engine, "BLACKOUT ON");
        var still = Hear(rig.Engine, freeze);
        await Step(102);
        await Step(50);
        Assert.All(await Slots(), b => Assert.Equal(0, b));
        black.Begin();
        await LedVerbTests.Ok(rig.Engine, "BLACKOUT ON");
        black.Dispose();
        await LedVerbTests.Ok(rig.Engine, "BLACKOUT OFF");
        still.Begin();
        await LedVerbTests.Ok(rig.Engine, freeze);
        if (look)
            await LedVerbTests.Ok(rig.Engine, "SET cv_main background \"#00FF00\"");
        still.Dispose();
        await Step(1000);
        await Step(100);
        Assert.Equal(lit, await Slots());
    }
}
