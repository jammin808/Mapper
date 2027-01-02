using PlayMap.Core.Led;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;
using PlayMap.Engine.Rendering;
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

    private static string Off(string freeze) => freeze == "FREEZE ON" ? "FREEZE OFF" : "PANIC CLEAR FADE 0";

    /// <summary>The room is frozen, a new look is sent and the freeze let go of, and a second freeze waits all the while: the picture it
    /// keeps is the one of its own turn, never the first one's.</summary>
    [Theory]
    [InlineData("FREEZE ON", "FREEZE ON")]
    [InlineData("FREEZE ON", "PANIC FREEZE")]
    [InlineData("PANIC FREEZE", "FREEZE ON")]
    [InlineData("PANIC FREEZE", "PANIC FREEZE")]
    public async Task ASecondFreezeThatWaitedKeepsThePictureOfItsOwnTurn(string first, string second)
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok(first);
        await Pass(rig, 100);
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        Assert.Equal(Red, await Centre(rig));
        var still = Hear(rig.Engine, second);
        await Pass(rig, 102);
        await rig.Ok(Off(first));
        await Pass(rig, 100);
        // A PANIC over what stands as it would leave it holds from the moment that ends, so the picture it holds is the one let go to.
        Assert.Equal((first, second) == ("PANIC FREEZE", "PANIC FREEZE") ? Green : Red, await Centre(rig));
        await Turn(rig, still);
        await Pass(rig, 300);
        Assert.Equal(Green, await Centre(rig));
        await rig.Ok("OUTPUT SOURCE op_1 color:#0000FF");
        await Pass(rig, 100);
        Assert.Equal(Green, await Centre(rig));
    }

    /// <summary>Runs a body while the render thread draws nothing.</summary>
    private static async Task WithNoFrame(RenderHost host, Func<Task> body)
    {
        using var begun = new SemaphoreSlim(0);
        using var go = new ManualResetEventSlim();
        var blocked = host.InvokeAsync(_ =>
        {
            begun.Release();
            return go.Wait(HostRig.Patience);
        });
        Assert.True(await begun.WaitAsync(HostRig.Patience), "the render thread did not take the work");
        try
        {
            await body();
        }
        finally
        {
            go.Set();
            Assert.True(await blocked.WaitAsync(HostRig.Patience), "the render thread was held too long");
        }
    }

    /// <summary>Moves the clock on and waits for the lane's tick, never for a frame.</summary>
    private static async Task Tick(EngineCore engine, PlayMap.Core.Time.ManualClock clock, double ms)
    {
        clock.AdvanceMs(ms);
        var now = engine.LeaderNowNs;
        Assert.True(await OpsRig.Eventually(() => engine.ShowTickedNs >= now), "the lane did not tick");
        // The next frame is for an instant behind that tick, as on a clock that runs.
        clock.AdvanceMs(1);
    }

    /// <summary>A freeze is let go of and a second one's hold begins before a frame is drawn between them: the hold keeps the picture the
    /// room was let go to, never the first freeze's. A hold that lay before the first was let go of keeps what it lay over.</summary>
    [Theory]
    [InlineData("PANIC FREEZE", "PANIC FREEZE", true, true)]
    [InlineData("PANIC FREEZE", "PANIC FREEZE", false, true)]
    [InlineData("PANIC FREEZE", "FREEZE ON", false, true)]
    [InlineData("FREEZE ON", "FREEZE ON", false, true)]
    [InlineData("FREEZE ON", "PANIC FREEZE", false, true)]
    [InlineData("PANIC FREEZE", "FREEZE ON", true, false)]
    [InlineData("FREEZE ON", "FREEZE ON", true, false)]
    [InlineData("FREEZE ON", "PANIC FREEZE", true, false)]
    public async Task AHoldThatBeginsBehindAFreezesEndKeepsWhatTheRoomWasLetGoTo(string first, string second, bool laidBefore, bool own)
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok(first);
        await Pass(rig, 100);
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        Assert.Equal(Red, await Centre(rig));
        var still = Hear(rig.Engine, second);
        await Pass(rig, laidBefore ? 110 : 50);
        await WithNoFrame(rig.Host, async () =>
        {
            await rig.Ok(Off(first));
            await Tick(rig.Engine, rig.Clock, 60);
        });
        await Pass(rig, 50);
        Assert.Equal(own ? Green : Red, await Centre(rig));
        await rig.Ok("OUTPUT SOURCE op_1 color:#0000FF");
        await Pass(rig, 50);
        Assert.Equal(own ? Green : Red, await Centre(rig));
        // Let go of without its turn, the show is back.
        still.Dispose();
        await Pass(rig, 300);
        Assert.Equal((0, 0, 255), await Centre(rig));
    }

    /// <summary>Two outputs, one let go of: it keeps what it was let go to, and the one still frozen what it had, also where more is sent
    /// before a frame is drawn.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("MASTER 50; MASTER 100")]
    [InlineData("SET op_2 name \"Side\"")]
    [InlineData("FREEZE ON; FREEZE OFF")]
    public async Task AHoldBehindOneOutputsEndLeavesTheOtherAsItWas(string behind)
    {
        await using var rig = HostRig.Start(HostRig.WithOutputs(HostRig.Screen("op_1", SourceRef.Solid("#FF0000"), 64, 48), HostRig.Screen("op_2", SourceRef.Solid("#FF0000"), 64, 48)));
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok("PANIC FREEZE");
        await Pass(rig, 100);
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await rig.Ok("OUTPUT SOURCE op_2 color:#00FF00");
        var still = Hear(rig.Engine, "PANIC FREEZE");
        await Pass(rig, 110);
        await WithNoFrame(rig.Host, async () =>
        {
            await rig.Ok("PANIC CLEAR ON op_1 FADE 0");
            await Tick(rig.Engine, rig.Clock, 10);
            foreach (var line in behind.Split("; ", StringSplitOptions.RemoveEmptyEntries))
                await rig.Ok(line);
        });
        await Pass(rig, 50);
        Assert.Equal(Green, await Centre(rig));
        Assert.Equal(Red, await Centre(rig, "op_2"));
        await Turn(rig, still);
        await Pass(rig, 300);
        Assert.Equal(Green, await Centre(rig));
    }

    /// <summary>A PANIC FREEZE at an instant of its own, which comes before a frame is drawn since the last freeze's end.</summary>
    [Theory]
    [InlineData("FREEZE ON")]
    [InlineData("PANIC FREEZE")]
    public async Task AFreezeAtItsOwnInstantBehindAFreezesEndKeepsWhatTheRoomWasLetGoTo(string first)
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok(first);
        await Pass(rig, 100);
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        Assert.Equal(Red, await Centre(rig));
        await WithNoFrame(rig.Host, async () =>
        {
            await rig.Ok(Off(first));
            await rig.Ok("PANIC FREEZE AT +30");
            await Tick(rig.Engine, rig.Clock, 60);
        });
        await Pass(rig, 50);
        await rig.Ok("OUTPUT SOURCE op_1 color:#0000FF");
        await Pass(rig, 100);
        Assert.Equal(Green, await Centre(rig));
    }

    /// <summary>A strip on a canvas with two outputs: it stays with an output that is still frozen, and once none is it keeps what the room
    /// was let go to, whichever output the hold behind is over. The same with a frame drawn in between and with none.</summary>
    [Theory]
    [InlineData("PANIC FREEZE", "PANIC FREEZE", "PANIC CLEAR ON op_1 FADE 0", false)]
    [InlineData("PANIC FREEZE", "PANIC FREEZE", "PANIC CLEAR FADE 0", true)]
    [InlineData("PANIC FREEZE ON op_2", "PANIC FREEZE ON op_1", "PANIC CLEAR FADE 0", true)]
    [InlineData("PANIC FREEZE ON op_2", "PANIC FREEZE ON op_1", "OUTPUT ENABLE op_2 OFF", true)]
    [InlineData("PANIC FREEZE ON op_2", "FREEZE ON", "PANIC CLEAR FADE 0", true)]
    public async Task AStripOnACanvasFollowsTheLastOutputLetGoOf(string first, string second, string clear, bool own)
    {
        foreach (var paced in (bool[])[true, false])
        {
            await using var leds = await Strips.Start(two: true);
            var rig = leds.Rig;
            await LedVerbTests.Ok(rig.Engine, first);
            await leds.Step(100);
            await LedVerbTests.Ok(rig.Engine, Green1);
            await leds.Step(100);
            Assert.Equal([255, 0, 0], (await leds.Slots())[12..15]);
            using var still = Hear(rig.Engine, second);
            await leds.Step(50);
            if (paced)
            {
                await LedVerbTests.Ok(rig.Engine, clear);
                await leds.Step(60);
            }
            else
            {
                await WithNoFrame(rig.Host, async () =>
                {
                    await LedVerbTests.Ok(rig.Engine, clear);
                    await Tick(rig.Engine, rig.Clock, 60);
                });
            }
            await leds.Step(50);
            await LedVerbTests.Ok(rig.Engine, Blue1);
            await leds.Step(100);
            byte[] colour = own ? [0, 255, 0] : [255, 0, 0];
            Assert.Equal(colour, (await leds.Slots())[12..15]);
        }
    }

    /// <summary>A send that follows two outputs, one of them let go of or switched off, a test pattern on both or none: what it keeps behind
    /// a freeze's end is the same whether a frame was drawn before the next hold began or not.</summary>
    [Theory]
    [InlineData("PANIC FREEZE", "", "PANIC CLEAR FADE 0", true)]
    [InlineData("PANIC FREEZE", "", "PANIC CLEAR ON op_1 FADE 0", true)]
    [InlineData("PANIC FREEZE ON op_1", "PATTERN GRID", "PANIC CLEAR FADE 0", true)]
    [InlineData("FREEZE ON", "", "FREEZE OFF; OUTPUT ENABLE op_1 OFF", true)]
    public async Task ASendKeepsTheSameBehindAFreezesEndWithAFrameOrWithout(string first, string over, string clear, bool moves)
    {
        var kept = new List<byte>();
        foreach (var paced in (bool[])[true, false])
        {
            await using var send = new SendRig(two: true);
            var rig = send.Rig;
            await rig.Ok(first);
            await Pass(rig, 100);
            await rig.Ok("SET cv_main background \"#606060\"");
            if (over.Length > 0)
                await rig.Ok(over);
            var before = await send.Luma();
            using var still = Hear(rig.Engine, "FREEZE ON");
            await Pass(rig, 50);
            async Task End()
            {
                foreach (var line in clear.Split("; "))
                    await rig.Ok(line);
            }
            if (paced)
            {
                await End();
                await Pass(rig, 60);
            }
            else
            {
                await WithNoFrame(rig.Host, async () =>
                {
                    await End();
                    await Tick(rig.Engine, rig.Clock, 60);
                });
            }
            await Pass(rig, 50);
            await rig.Ok("SET cv_main background \"#000000\"");
            kept.Add(await send.Luma());
            Assert.Equal(moves, Math.Abs(kept[^1] - before) > 20);
        }
        Assert.Equal(kept[0], kept[1]);
    }

    /// <summary>A send stays on what it has while every output is still, one by the air's freeze and one by a line that waits, whatever
    /// else of the air is let go of meanwhile.</summary>
    [Theory]
    [InlineData("PANIC FREEZE ON op_2; PATTERN GRID", "PANIC FREEZE ON op_1", "PATTERN OFF")]
    [InlineData("PANIC FREEZE", "PANIC FX-OFF ON op_1", "PANIC CLEAR ON op_1 FADE 0")]
    public async Task ASendStaysWhereEveryOutputIsStillOneWayOrTheOther(string first, string second, string clear)
    {
        await using var send = new SendRig(two: true);
        var rig = send.Rig;
        foreach (var line in first.Split("; "))
        {
            await rig.Ok(line);
            await Pass(rig, 100);
        }
        var before = await send.Luma();
        using var still = Hear(rig.Engine, second);
        await Pass(rig, 110);
        await rig.Ok("SET cv_main background \"#000000\"");
        await rig.Ok(clear);
        await Pass(rig, 100);
        Assert.Equal(before, await send.Luma());
    }

    /// <summary>A look sent behind the freeze's end, before the next hold begins and before a frame is drawn, is what the hold keeps.</summary>
    [Theory]
    [InlineData("FREEZE ON")]
    [InlineData("PANIC FREEZE")]
    public async Task ALookSentBehindAFreezesEndIsWhatTheHoldKeeps(string first)
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok(first);
        await Pass(rig, 100);
        using var still = Hear(rig.Engine, "FREEZE ON");
        await Pass(rig, 50);
        await WithNoFrame(rig.Host, async () =>
        {
            await rig.Ok(Off(first));
            await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
            await Tick(rig.Engine, rig.Clock, 60);
        });
        await Pass(rig, 50);
        Assert.Equal(Green, await Centre(rig));
    }

    /// <summary>An output that was off as the freeze was let go of and is on again before a frame is drawn.</summary>
    [Fact]
    public async Task AnOutputOffAsTheFreezeEndsKeepsNothingOfItEither()
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok("FREEZE ON");
        await Pass(rig, 100);
        await rig.Ok("OUTPUT ENABLE op_1 OFF");
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        using var still = Hear(rig.Engine, "FREEZE ON");
        await Pass(rig, 50);
        await WithNoFrame(rig.Host, async () =>
        {
            await rig.Ok("FREEZE OFF");
            await rig.Ok("OUTPUT ENABLE op_1 ON");
            await Tick(rig.Engine, rig.Clock, 60);
        });
        await Pass(rig, 50);
        Assert.Equal(Green, await Centre(rig));
    }

    /// <summary>The send that follows the air and the strips keep the same as the output does there.</summary>
    [Theory]
    [InlineData("PANIC FREEZE", "PANIC FREEZE", true, true)]
    [InlineData("FREEZE ON", "FREEZE ON", false, true)]
    [InlineData("FREEZE ON", "FREEZE ON", true, false)]
    public async Task TheSendAndTheLedsKeepWhatTheRoomWasLetGoToAsWell(string first, string second, bool laidBefore, bool own)
    {
        await using (var send = new SendRig())
        {
            var rig = send.Rig;
            var lit = await send.Luma();
            await rig.Ok(first);
            await Pass(rig, 100);
            await rig.Ok("SET cv_main background \"#606060\"");
            Assert.Equal(lit, await send.Luma());
            using var still = Hear(rig.Engine, second);
            await Pass(rig, laidBefore ? 110 : 50);
            await WithNoFrame(rig.Host, async () =>
            {
                await rig.Ok(Off(first));
                await Tick(rig.Engine, rig.Clock, 60);
            });
            await Pass(rig, 50);
            await rig.Ok("SET cv_main background \"#000000\"");
            var kept = await send.Luma();
            Assert.InRange(kept, own ? 60 : lit, own ? lit - 40 : lit);
        }
        await using var leds = await Strips.Start();
        await LedVerbTests.Ok(leds.Rig.Engine, first);
        await leds.Step(100);
        await LedVerbTests.Ok(leds.Rig.Engine, Green1);
        await leds.Step(100);
        using var waits = Hear(leds.Rig.Engine, second);
        await leds.Step(laidBefore ? 110 : 50);
        await WithNoFrame(leds.Rig.Host, async () =>
        {
            await LedVerbTests.Ok(leds.Rig.Engine, Off(first));
            await Tick(leds.Rig.Engine, leds.Rig.Clock, 60);
        });
        await leds.Step(50);
        await LedVerbTests.Ok(leds.Rig.Engine, Blue1);
        await leds.Step(100);
        byte[] colour = own ? [0, 255, 0] : [255, 0, 0];
        var slots = await leds.Slots();
        Assert.Equal(colour, slots[..3]);
        Assert.Equal(colour, slots[12..15]);
    }

    /// <summary>Lines that run one right behind the other, no frame drawn between them, end as they do with frames between.</summary>
    [Theory]
    [InlineData("FREEZE ON", "OUTPUT SOURCE op_1 color:#00FF00; FREEZE OFF; FREEZE ON", 0, 255, 0)]
    [InlineData("FREEZE ON", "OUTPUT SOURCE op_1 color:#00FF00; FREEZE OFF; PANIC FREEZE", 0, 255, 0)]
    [InlineData("PANIC FREEZE", "OUTPUT SOURCE op_1 color:#00FF00; PANIC CLEAR FADE 0; PANIC FREEZE", 0, 255, 0)]
    [InlineData("FREEZE ON", "FREEZE OFF; OUTPUT SOURCE op_1 color:#00FF00; FREEZE ON; OUTPUT SOURCE op_1 color:#0000FF", 0, 255, 0)]
    [InlineData("", "OUTPUT SOURCE op_1 color:#00FF00; FREEZE ON", 0, 255, 0)]
    [InlineData("", "OUTPUT SOURCE op_1 color:#00FF00; PANIC FREEZE; OUTPUT SOURCE op_1 color:#0000FF", 0, 255, 0)]
    [InlineData("", "FREEZE ON; BLACKOUT ON; OUTPUT SOURCE op_1 color:#00FF00; BLACKOUT OFF", 255, 0, 0)]
    [InlineData("FREEZE ON", "OUTPUT SOURCE op_1 color:#00FF00; BLACKOUT ON; BLACKOUT OFF", 255, 0, 0)]
    [InlineData("", "BLACKOUT ON; FREEZE ON; BLACKOUT OFF", 0, 0, 0)]
    [InlineData("BLACKOUT ON", "BLACKOUT OFF; FREEZE ON", 255, 0, 0)]
    // An output switched on, or resized, under a freeze keeps the picture of that turn; off and on within one freeze, the one it had.
    [InlineData("OUTPUT ENABLE op_1 OFF; FREEZE ON", "OUTPUT ENABLE op_1 ON; OUTPUT SOURCE op_1 color:#00FF00", 255, 0, 0)]
    [InlineData("OUTPUT ENABLE op_1 OFF; PANIC FREEZE", "OUTPUT SOURCE op_1 color:#00FF00; OUTPUT ENABLE op_1 ON; OUTPUT SOURCE op_1 color:#0000FF", 0, 255, 0)]
    [InlineData("BLACKOUT ON; OUTPUT ENABLE op_1 OFF; FREEZE ON", "OUTPUT ENABLE op_1 ON; BLACKOUT OFF", 0, 0, 0)]
    [InlineData("OUTPUT ENABLE op_1 OFF; FREEZE ON", "OUTPUT ENABLE op_1 ON; BLACKOUT ON; OUTPUT SOURCE op_1 color:#00FF00; BLACKOUT OFF", 255, 0, 0)]
    [InlineData("FREEZE ON", "OUTPUT SOURCE op_1 color:#00FF00; OUTPUT ENABLE op_1 OFF; OUTPUT ENABLE op_1 ON", 255, 0, 0)]
    [InlineData("FREEZE ON; OUTPUT ENABLE op_1 OFF", "FREEZE OFF; OUTPUT SOURCE op_1 color:#00FF00; FREEZE ON; OUTPUT ENABLE op_1 ON; OUTPUT SOURCE op_1 color:#0000FF", 0, 255, 0)]
    [InlineData("FREEZE ON", "OUTPUT SOURCE op_1 color:#00FF00; SET op_1 height 50; OUTPUT SOURCE op_1 color:#0000FF", 0, 255, 0)]
    public async Task ABurstEndsAsTheSameLinesDoOneAtATime(string before, string burst, int r, int g, int b)
    {
        foreach (var paced in (bool[])[true, false])
        {
            await using var rig = One();
            Assert.Equal(Red, await Centre(rig));
            foreach (var line in before.Split("; ", StringSplitOptions.RemoveEmptyEntries))
            {
                await rig.Ok(line);
                await Pass(rig, 100);
            }
            foreach (var line in burst.Split("; "))
            {
                await rig.Ok(line);
                if (paced)
                    await Pass(rig, 100);
            }
            await Pass(rig, 300);
            Assert.Equal((r, g, b), await Centre(rig));
        }
    }

    /// <summary>A blackout that came over a frozen room and went leaves it frozen, as a panic does; a look sent meanwhile is not on it.</summary>
    [Theory]
    [InlineData("FREEZE ON")]
    [InlineData("PANIC FREEZE")]
    public async Task ABlackoutOverAFrozenRoomGivesItsPictureBack(string freeze)
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok(freeze);
        await rig.Ok("BLACKOUT ON");
        await Pass(rig, 100);
        Assert.Equal(Black, await Centre(rig));
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        await rig.Ok("BLACKOUT OFF");
        await Pass(rig, 100);
        Assert.Equal(Red, await Centre(rig));
        // The same with a hold before the blackout's own turn.
        var black = Hear(rig.Engine, "BLACKOUT ON");
        await Pass(rig, 102);
        await Pass(rig, 10);
        Assert.Equal(Black, await Centre(rig));
        await Turn(rig, black);
        await Pass(rig, 50);
        await rig.Ok("BLACKOUT OFF");
        await Pass(rig, 1000);
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok(Off(freeze));
        await Pass(rig, 100);
        Assert.Equal(Green, await Centre(rig));
    }

    /// <summary>An output switched off in one freeze and on in the next shows nothing of the first.</summary>
    [Fact]
    public async Task AnOutputSwitchedOnInALaterFreezeShowsNothingOfTheFirst()
    {
        await using var rig = One();
        Assert.Equal(Red, await Centre(rig));
        await rig.Ok("FREEZE ON");
        await Pass(rig, 100);
        await rig.Ok("OUTPUT ENABLE op_1 OFF");
        await Pass(rig, 100);
        await rig.Ok("FREEZE OFF");
        await rig.Ok("OUTPUT SOURCE op_1 color:#00FF00");
        await Pass(rig, 100);
        await rig.Ok("FREEZE ON");
        await Pass(rig, 100);
        await rig.Ok("OUTPUT ENABLE op_1 ON");
        await Pass(rig, 100);
        Assert.Equal(Green, await Centre(rig));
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

        public SendRig(bool screen = true, bool two = false)
        {
            var clock = new PlayMap.Core.Time.ManualClock(5_000_000_000);
            _provider = new FakeVideoProvider(LiveProtocol.Omt, clock);
            var canvas = new Canvas("cv_main", "Main", 64, 36, "#C0C0C0", []);
            var send = new VideoSend("sd_air", "Air", SendProtocol.Omt, "canvas:cv_main", 0, 0, 0, SendFormat.Uyvy, true) { OnlyWhenWatched = false };
            Rig = HostRig.Start(HostRig.WithOutputs(two ? [HostRig.Screen("op_1", SourceRef.Canvas("cv_main"), 64, 36), HostRig.Screen("op_2", SourceRef.Canvas("cv_main"), 64, 36)]
                : screen ? [HostRig.Screen("op_1", SourceRef.Canvas("cv_main"), 64, 36)] : []) with { Canvases = [canvas], Sends = [send] },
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

    /// <summary>A second freeze keeps the send's picture of its own turn too, whether it waited or came right behind the first's end.</summary>
    [Theory]
    [InlineData("FREEZE ON", "FREEZE ON", true)]
    [InlineData("FREEZE ON", "PANIC FREEZE", true)]
    [InlineData("PANIC FREEZE", "FREEZE ON", true)]
    [InlineData("FREEZE ON", "FREEZE ON", false)]
    public async Task ASendsSecondFreezeKeepsThePictureOfItsOwnTurn(string first, string second, bool waits)
    {
        await using var send = new SendRig();
        var rig = send.Rig;
        var lit = await send.Luma();
        await rig.Ok(first);
        await Pass(rig, 100);
        await rig.Ok("SET cv_main background \"#606060\"");
        await Pass(rig, 100);
        Assert.Equal(lit, await send.Luma());
        if (waits)
        {
            var still = Hear(rig.Engine, second);
            await Pass(rig, 102);
            await rig.Ok(Off(first));
            await Pass(rig, 100);
            Assert.Equal(lit, await send.Luma());
            await Turn(rig, still);
        }
        else
        {
            await rig.Ok(Off(first));
            await rig.Ok(second);
        }
        await Pass(rig, 300);
        var own = await send.Luma();
        Assert.InRange(own, 60, lit - 40);
        await rig.Ok("SET cv_main background \"#FFFFFF\"");
        Assert.Equal(own, await send.Luma());
    }

    /// <summary>A send holds from the turn at which no output shows the live show any more, whichever line that was: it keeps the look of
    /// that turn, and an output that comes on frozen later changes nothing of it.</summary>
    [Theory]
    [InlineData("PANIC FREEZE ON op_1", "LOOK; OUTPUT ENABLE op_2 OFF; NEXT", true)]
    [InlineData("PANIC FREEZE ON op_1", "LOOK; PATTERN GRID ON op_2; NEXT", true)]
    [InlineData("PANIC FREEZE ON op_1", "LOOK; PANIC FREEZE ON op_2; NEXT", true)]
    [InlineData("OUTPUT ENABLE op_1 OFF; FREEZE ON", "LOOK; OUTPUT ENABLE op_1 ON; NEXT", false)]
    [InlineData("PATTERN GRID ON op_1", "PANIC FREEZE; LOOK; SET op_2 height 40; PANIC CLEAR FADE 0 ON op_1; NEXT", false)]
    [InlineData("MASTER 50; OUTPUT ENABLE op_1 OFF; FREEZE ON", "LOOK; OUTPUT ENABLE op_1 ON; MASTER 100; NEXT", false)]
    public async Task ASendKeepsTheLookOfTheTurnItsOwnHoldBegan(string before, string burst, bool look)
    {
        foreach (var paced in (bool[])[true, false])
        {
            await using var send = new SendRig(two: true);
            var rig = send.Rig;
            var lit = await send.Luma();
            foreach (var line in before.Split("; "))
            {
                await rig.Ok(line);
                await Pass(rig, 100);
            }
            foreach (var line in burst.Split("; "))
            {
                await rig.Ok(line switch
                {
                    "LOOK" => "SET cv_main background \"#606060\"",
                    "NEXT" => "SET cv_main background \"#202020\"",
                    _ => line,
                });
                if (paced)
                    await Pass(rig, 100);
            }
            await Pass(rig, 300);
            var kept = await send.Luma();
            if (look)
                Assert.InRange(kept, 80, lit - 40);
            else
                Assert.Equal(lit, kept);
        }
    }

    /// <summary>A send whose air was frozen before a blackout, or with no frame between them, goes dark with it and comes back as it was;
    /// one whose freeze met the blackout keeps its black, as the outputs do.</summary>
    [Theory]
    [InlineData("FREEZE ON", true)]
    [InlineData("PANIC FREEZE", true)]
    [InlineData("FREEZE ON", false)]
    [InlineData("PANIC FREEZE", false)]
    public async Task ABlackoutOverAFrozenSendGivesItsPictureBack(string freeze, bool frames)
    {
        await using var send = new SendRig();
        var rig = send.Rig;
        var lit = await send.Luma();
        await rig.Ok(freeze);
        if (frames)
            await Pass(rig, 100);
        await rig.Ok("BLACKOUT ON");
        await rig.Ok("SET cv_main background \"#400000\"");
        Assert.Equal(16, await send.Luma());
        await rig.Ok("BLACKOUT OFF");
        Assert.Equal(lit, await send.Luma());
        await rig.Ok(Off(freeze));
        await rig.Ok("BLACKOUT ON");
        await Pass(rig, 100);
        await rig.Ok(freeze);
        await rig.Ok("BLACKOUT OFF");
        Assert.Equal(16, await send.Luma());
    }

    /// <summary>A strip that samples an output and one that samples a canvas: both lit at the end, with nothing sent after the freeze.</summary>
    [Theory]
    [InlineData("FREEZE ON", false)]
    [InlineData("PANIC FREEZE", false)]
    [InlineData("FREEZE ON", true)]
    [InlineData("PANIC FREEZE", true)]
    public async Task TheLedsAreLitAtTheEndToo(string freeze, bool look)
    {
        await using var leds = await Strips.Start();
        var rig = leds.Rig;
        var lit = await leds.Slots();
        Assert.Equal([255, 0, 0], lit[..3]);
        Assert.Equal([255, 0, 0], lit[12..15]);
        var black = Hear(rig.Engine, "BLACKOUT ON");
        var still = Hear(rig.Engine, freeze);
        await leds.Step(102);
        await leds.Step(50);
        Assert.All(await leds.Slots(), b => Assert.Equal(0, b));
        black.Begin();
        await LedVerbTests.Ok(rig.Engine, "BLACKOUT ON");
        black.Dispose();
        await LedVerbTests.Ok(rig.Engine, "BLACKOUT OFF");
        still.Begin();
        await LedVerbTests.Ok(rig.Engine, freeze);
        if (look)
            await LedVerbTests.Ok(rig.Engine, "SET cv_main background \"#00FF00\"");
        still.Dispose();
        await leds.Step(1000);
        await leds.Step(100);
        Assert.Equal(lit, await leds.Slots());
    }

    /// <summary>The same two strips and a second freeze, that waited through the end of the first or came right behind it: both show the look
    /// of its own turn, as the output does.</summary>
    [Theory]
    [InlineData("FREEZE ON", "FREEZE ON", true)]
    [InlineData("FREEZE ON", "PANIC FREEZE", true)]
    [InlineData("PANIC FREEZE", "FREEZE ON", true)]
    [InlineData("FREEZE ON", "FREEZE ON", false)]
    public async Task TheLedsSecondFreezeKeepsTheLookOfItsOwnTurn(string first, string second, bool waits)
    {
        await using var leds = await Strips.Start();
        var rig = leds.Rig;
        await LedVerbTests.Ok(rig.Engine, first);
        await leds.Step(100);
        await LedVerbTests.Ok(rig.Engine, "SET cv_main background \"#00FF00\"");
        await leds.Step(100);
        Assert.Equal([255, 0, 0], (await leds.Slots())[..3]);
        if (waits)
        {
            var still = Hear(rig.Engine, second);
            await leds.Step(102);
            await LedVerbTests.Ok(rig.Engine, Off(first));
            await leds.Step(100);
            still.Begin();
            await LedVerbTests.Ok(rig.Engine, second);
            still.Dispose();
        }
        else
        {
            await LedVerbTests.Ok(rig.Engine, Off(first));
            await LedVerbTests.Ok(rig.Engine, second);
        }
        await leds.Step(300);
        await LedVerbTests.Ok(rig.Engine, "SET cv_main background \"#0000FF\"");
        await leds.Step(100);
        var own = await leds.Slots();
        Assert.Equal([0, 255, 0], own[..3]);
        Assert.Equal([0, 255, 0], own[12..15]);
    }

    private const string Green1 = "SET cv_main background \"#00FF00\"";
    private const string Blue1 = "SET cv_main background \"#0000FF\"";

    /// <summary>A strip bound to no output holds from the turn the first output froze, whatever froze or came on after it: the outputs taken
    /// one by one, a waiting line holding the others meanwhile, a freeze partly taken back before a frame was drawn.</summary>
    [Theory]
    [InlineData("", $"HEAR; {Green1}; PANIC FREEZE ON op_2; TURN", 0, 255, 0)]
    [InlineData("", $"HEAR; {Green1}; PANIC FREEZE ON op_1; TURN; {Blue1}", 0, 255, 0)]
    [InlineData("", $"HEAR; {Green1}; PANIC FREEZE ON op_2; {Blue1}; TURN", 0, 255, 0)]
    [InlineData("", $"HEAR; {Green1}; PANIC FREEZE ON op_2 AT +150; TURN; {Blue1}", 0, 255, 0)]
    [InlineData("FREEZE ON", $"HEAR; {Green1}; FREEZE OFF; PANIC FREEZE ON op_2; TURN", 0, 255, 0)]
    [InlineData("PANIC FREEZE ON op_1", $"HEAR; {Green1}; PANIC CLEAR FADE 0; PANIC FREEZE ON op_2; TURN", 0, 255, 0)]
    [InlineData("PANIC FREEZE ON op_1", $"{Green1}; FREEZE ON; PANIC FREEZE ON op_2; PANIC CLEAR FADE 0; FREEZE OFF; FREEZE TOGGLE; PANIC FREEZE ON op_1; FREEZE OFF; {Blue1}", 0, 255, 0)]
    [InlineData("OUTPUT ENABLE op_1 OFF; PANIC FREEZE ON op_1", $"{Green1}; OUTPUT ENABLE op_1 ON; {Blue1}", 0, 255, 0)]
    [InlineData("OUTPUT ENABLE op_1 OFF; FREEZE ON", $"{Green1}; OUTPUT ENABLE op_1 ON; {Blue1}", 255, 0, 0)]
    [InlineData("OUTPUT ENABLE op_1 OFF; FREEZE ON; BLACKOUT ON", $"{Green1}; OUTPUT ENABLE op_1 ON; {Blue1}; BLACKOUT OFF", 255, 0, 0)]
    [InlineData("FREEZE ON", $"{Green1}; SET op_1 height 50; {Blue1}", 255, 0, 0)]
    [InlineData("PANIC FREEZE", $"{Green1}; SET op_1 height 50; {Blue1}", 255, 0, 0)]
    public async Task AStripOnACanvasKeepsTheLookOfTheTurnTheFirstOutputFroze(string before, string script, int r, int g, int b)
    {
        foreach (var paced in (bool[])[true, false])
        {
            await using var leds = await Strips.Start(two: true);
            var rig = leds.Rig;
            foreach (var line in before.Split("; ", StringSplitOptions.RemoveEmptyEntries))
            {
                await LedVerbTests.Ok(rig.Engine, line);
                await leds.Step(100);
            }
            HeldLine? waits = null;
            foreach (var line in script.Split("; "))
            {
                // Paced, nothing waits: the freeze runs in its own turn.
                if (line == "HEAR")
                    waits = paced ? null : Hear(rig.Engine, "FREEZE ON");
                else if (line == "TURN")
                {
                    waits?.Begin();
                    await LedVerbTests.Ok(rig.Engine, "FREEZE ON");
                    waits?.Dispose();
                }
                else
                    await LedVerbTests.Ok(rig.Engine, line);
                if (paced || waits is not null)
                    await leds.Step(line.Contains(" AT ", StringComparison.Ordinal) ? 300 : 110);
            }
            await leds.Step(300);
            Assert.Equal([(byte)r, (byte)g, (byte)b], (await leds.Slots())[12..15]);
        }
    }

    /// <summary>A strip on an output that was off as its freeze ended shows what the output does once it is on under the next.</summary>
    [Fact]
    public async Task AStripFollowsAnOutputSwitchedOnInALaterFreeze()
    {
        await using var leds = await Strips.Start();
        foreach (var line in (string[])["FREEZE ON", "OUTPUT ENABLE op_1 OFF", "FREEZE OFF", "SET cv_main background \"#00FF00\"", "FREEZE ON", "OUTPUT ENABLE op_1 ON"])
        {
            await LedVerbTests.Ok(leds.Rig.Engine, line);
            await leds.Step(100);
        }
        await leds.Step(200);
        Assert.Equal([0, 255, 0], (await leds.Slots())[..3]);
    }

    /// <summary>A node with no screen of its own, only a send and strips: they keep the look of each freeze's own turn, and give it back
    /// after a blackout, as where an output holds.</summary>
    [Fact]
    public async Task WithNoOutputTheSendsAndTheLedsKeepTheSame()
    {
        await using (var send = new SendRig(screen: false))
        {
            var rig = send.Rig;
            var lit = await send.Luma();
            await rig.Ok("FREEZE ON");
            Assert.Equal(lit, await send.Luma());
            await rig.Ok("SET cv_main background \"#606060\"");
            await rig.Ok("FREEZE OFF");
            await rig.Ok("FREEZE ON");
            var own = await send.Luma();
            Assert.InRange(own, 60, lit - 40);
            await rig.Ok("SET cv_main background \"#FFFFFF\"");
            await rig.Ok("BLACKOUT ON");
            Assert.Equal(16, await send.Luma());
            await rig.Ok("BLACKOUT OFF");
            Assert.Equal(own, await send.Luma());
        }
        await using var leds = await Strips.Start(screen: false);
        await LedVerbTests.Ok(leds.Rig.Engine, "FREEZE ON");
        await leds.Step(100);
        await LedVerbTests.Ok(leds.Rig.Engine, "SET cv_main background \"#00FF00\"");
        await leds.Step(100);
        Assert.Equal([255, 0, 0], (await leds.Slots())[12..15]);
        await LedVerbTests.Ok(leds.Rig.Engine, "FREEZE OFF");
        await LedVerbTests.Ok(leds.Rig.Engine, "FREEZE ON");
        await leds.Step(300);
        Assert.Equal([0, 255, 0], (await leds.Slots())[12..15]);
    }

    /// <summary>A freeze that met a blackout: the output keeps its black, and both strips are dark with it.</summary>
    [Theory]
    [InlineData("FREEZE ON")]
    [InlineData("PANIC FREEZE")]
    public async Task TheLedsAreDarkWhereAFreezeMetABlackout(string freeze)
    {
        await using var leds = await Strips.Start();
        var rig = leds.Rig;
        await LedVerbTests.Ok(rig.Engine, "BLACKOUT ON");
        await leds.Step(100);
        await LedVerbTests.Ok(rig.Engine, freeze);
        await leds.Step(100);
        await LedVerbTests.Ok(rig.Engine, "BLACKOUT OFF");
        await leds.Step(200);
        Assert.All(await leds.Slots(), b => Assert.Equal(0, b));
        // Let go of, they are lit again.
        await LedVerbTests.Ok(rig.Engine, Off(freeze));
        await leds.Step(200);
        Assert.Equal([255, 0, 0], (await leds.Slots())[..3]);
        Assert.Equal([255, 0, 0], (await leds.Slots())[12..15]);
    }

    /// <summary>A strip that samples the output op_1 (slots 0 to 11) and one that samples the canvas it shows (12 to 23), red.</summary>
    private sealed class Strips : IAsyncDisposable
    {
        private const string Node = "ln00000001";

        private Strips(LedHostRig rig) => Rig = rig;

        public LedHostRig Rig { get; }

        public static async Task<Strips> Start(bool screen = true, bool two = false)
        {
            static LedFixture Strip(string id, LedSpace space, string of, int first) =>
                new(id, id, "builtin:rgb", space, of, Transform3.Identity with { Position = new Vec3d(0, 16, 0) },
                    new LedLayout(LedShape.Line, 4, 1, new Vec3d(63, 0, 0), LedStart.TopLeft, false, false, []), new LedPatch(Node, 0, first), LedSampling.Point, 0,
                    LedColor.Neutral, true, false, false, "#FF8800", []);
            var project = HostRig.WithOutputs(two ? [HostRig.Screen("op_1", SourceRef.Canvas("cv_main"), 64, 36), HostRig.Screen("op_2", SourceRef.Canvas("cv_main"), 64, 36)]
                : screen ? [HostRig.Screen("op_1", SourceRef.Canvas("cv_main"), 64, 36)] : []) with
            {
                Canvases = [new Canvas("cv_main", "Main", 64, 36, "#FF0000", [])],
                Leds = new LedRig
                {
                    Nodes = [new LedNode(Node, "Bar", LedProtocol.Ddp, LedHostRig.Address(72), 0, true, 0, 0, LedSync.Latch, 510, "#FFFFFF")],
                    Fixtures = [Strip("lf00000001", LedSpace.Output, "op_1", 1), Strip("lf00000002", LedSpace.Canvas, "cv_main", 13)],
                },
            };
            var strips = new Strips(LedHostRig.Start(project));
            await LedVerbTests.Ok(strips.Rig.Engine, "LED OUTPUT ON");
            await strips.Step(200);
            return strips;
        }

        /// <summary>Moves the clock on in steps a frame and a tick see each of.</summary>
        public async Task Step(double ms)
        {
            for (var left = ms; left > 0; left -= 100)
            {
                Rig.Clock.AdvanceMs(Math.Min(left, 100));
                var now = Rig.Engine.LeaderNowNs;
                Assert.True(await OpsRig.Eventually(() => Rig.Engine.ShowTickedNs >= now), "the lane did not tick");
                await Rig.Step(1);
            }
        }

        public async Task<byte[]> Slots() => (await Rig.Monitor(Node, 0)).Slots[..24];

        public ValueTask DisposeAsync() => Rig.DisposeAsync();
    }
}
