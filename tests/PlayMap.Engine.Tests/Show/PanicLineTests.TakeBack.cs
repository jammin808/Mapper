using System.Text.Json;
using PlayMap.Core.Model;

namespace PlayMap.Engine.Tests.Show;

/// <summary>What PANIC CLEAR takes back: each line that was sent and that no output still in the panic asked for, whatever the outputs are in by then
/// and wherever the devices belong since; no line that only waited for its instant.</summary>
public sealed partial class PanicLineTests
{
    private const string Close = "DEVICE SHUTTER dv_1 CLOSE";
    private const string Open = "DEVICE SHUTTER dv_1 OPEN";

    private static async Task<Rig> WithEffectsAsync()
    {
        var rig = new Rig(twoOutputs: true);
        await rig.Show.Ok("FX ADD op_1 fx.invert");
        return rig;
    }

    private static async Task AnswerAsync(Rig rig, bool closed)
    {
        var next = await rig.Projector.NextAsync();
        Assert.Equal(closed, next.Closed);
        next.Answer();
        Assert.True(await ShowRig.Eventually(() => rig.Engine.Journal.Recent(200).LastOrDefault(r => r.Line is Close or Open)?.Line == (closed ? Close : Open)
            && rig.Engine.Lane.RunAsync(() => true).Result));
    }

    /// <summary>The second press makes every outcome HARD: the clear opens the blades and lets the effects back all the same.</summary>
    [Fact]
    public async Task AClearAfterTheSecondPressTakesBackWhatTheFirstSent()
    {
        await using var rig = await WithEffectsAsync();
        await rig.Show.Ok("PANIC FX-OFF ON op_1");
        Assert.True(await ShowRig.Eventually(() => rig.Bypassed));
        await rig.Show.Ok("PANIC SHUTTER ON op_2 AT +500");
        await rig.Show.Ok("PANIC");
        Assert.Equal("hard", Outcomes(rig));
        await AnswerAsync(rig, closed: true);

        await rig.Show.Ok("PANIC CLEAR");
        await AnswerAsync(rig, closed: false);
        Assert.True(await ShowRig.Eventually(() => !rig.Bypassed), "the effects stayed bypassed");
        Assert.Equal((1, 1), (rig.Ran("FX BYPASS ALL OFF"), rig.Ran(Open)));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>After the second press the outputs are cleared one at a time: a line goes back as no output is left that asked for it.</summary>
    [Fact]
    public async Task AHardPanicClearedInPartsTakesBackWhatNobodyLeftAskedFor()
    {
        await using var rig = await WithEffectsAsync();
        await rig.Show.Ok("PANIC SHUTTER ON op_1");
        await AnswerAsync(rig, closed: true);
        await rig.Show.Ok("PANIC FX-OFF ON op_2 AT +500");
        await rig.Show.Ok("PANIC");
        Assert.True(await ShowRig.Eventually(() => rig.Bypassed));
        await rig.Show.Ok("PANIC CLEAR ON op_2");
        Assert.True(await ShowRig.Eventually(() => !rig.Bypassed), "the effects stayed bypassed");
        await rig.Show.Ticked();
        Assert.False(rig.Projector.HasMore, "the blades op_1 asked for were opened");
        await rig.Show.Ok("PANIC CLEAR ON op_1");
        await AnswerAsync(rig, closed: false);
        Assert.Equal(1, rig.Ran("FX BYPASS ALL OFF"));
    }

    /// <summary>One output's line went, another's for the same key waits for its instant as the clear comes: what went is taken back.</summary>
    [Theory]
    [InlineData("FX-OFF")]
    [InlineData("SHUTTER")]
    public async Task AClearBeforeTheSecondsInstantTakesBackTheFirsts(string outcome)
    {
        await using var rig = await WithEffectsAsync();
        await rig.Show.Ok($"PANIC {outcome} ON op_1");
        if (outcome == "SHUTTER")
            await AnswerAsync(rig, closed: true);
        else
            Assert.True(await ShowRig.Eventually(() => rig.Bypassed));
        await rig.Show.Ok($"PANIC {outcome} ON op_2 AT +500");
        await rig.Show.Ok("PANIC CLEAR");
        if (outcome == "SHUTTER")
            await AnswerAsync(rig, closed: false);
        else
            Assert.True(await ShowRig.Eventually(() => !rig.Bypassed), "the effects stayed bypassed");
        rig.Show.Advance(1000);
        await rig.Show.Ticked();
        Assert.False(rig.Projector.HasMore);
        Assert.Equal(1, rig.Ran(outcome == "SHUTTER" ? Close : "FX BYPASS ALL ON"));
    }

    /// <summary>The output whose line only waited is cleared: it is dropped, the other's stays, and STATE says again what became of that one.
    /// The other one cleared instead, the line that waits stays, and so do the blades until that output is cleared too.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOutputClearedLeavesTheOthersLine(bool clearsTheOneThatWaits)
    {
        await using var rig = await WithEffectsAsync();
        await rig.Show.Ok("PANIC SHUTTER ON op_1");
        await AnswerAsync(rig, closed: true);
        Assert.True(await ShowRig.Eventually(() => rig.Stage("dv_1") == "applied"));
        await rig.Show.Ok("PANIC SHUTTER ON op_2 AT +500");
        Assert.Equal("scheduled", rig.Stage("dv_1"));
        await rig.Show.Ok("PANIC CLEAR ON " + (clearsTheOneThatWaits ? "op_2" : "op_1"));
        Assert.Equal(clearsTheOneThatWaits ? "applied" : "scheduled", rig.Stage("dv_1"));
        rig.Show.Advance(500);
        await rig.Show.Ticked();
        if (!clearsTheOneThatWaits)
            await AnswerAsync(rig, closed: true);
        Assert.False(rig.Projector.HasMore);
        await rig.Show.Ok("PANIC CLEAR");
        await AnswerAsync(rig, closed: false);
    }

    /// <summary>Both outputs' panics wait for instants of their own and the one whose comes first is cleared: the other's line goes at its
    /// instant.</summary>
    [Fact]
    public async Task OfTwoThatWaitOnlyTheClearedOnesLineIsDropped()
    {
        await using var rig = await WithEffectsAsync();
        await rig.Show.Ok("PANIC SHUTTER ON op_1 AT +500");
        await rig.Show.Ok("PANIC CLEAR ON op_1");
        await rig.Show.Ok("PANIC SHUTTER ON op_2 AT +1000");
        rig.Show.Advance(700);
        await rig.Show.Ticked();
        Assert.False(rig.Projector.HasMore, "the line of the cleared output went");
        rig.Show.Advance(300);
        await AnswerAsync(rig, closed: true);
        await rig.Show.Ok("PANIC CLEAR");
        await AnswerAsync(rig, closed: false);
    }

    /// <summary>The PANIC's line stands at the door behind a hand's as the clear comes: it is under way as far as anyone can tell, so it is taken back,
    /// and only the last of the two goes.</summary>
    [Fact]
    public async Task ALineThatWaitsAtTheDoorIsTakenBackAfterASecondPressToo()
    {
        await using var rig = await WithEffectsAsync();
        var hand = rig.Show.Run(Close);
        var byHand = await rig.Projector.NextAsync();
        await rig.Show.Ok("PANIC SHUTTER ON op_1 AT +500");
        await rig.Show.Ok("PANIC");
        await rig.Show.Ok("PANIC CLEAR");
        byHand.Answer();
        Assert.True((await hand).Ok);
        await AnswerAsync(rig, closed: false);
        Assert.True(rig.GaveWay(Close));
        Assert.False(rig.Projector.HasMore);
    }

    /// <summary>Between the press and the clear the device is linked to no output any more, and its output is taken out of the show: it is opened
    /// all the same, and the room is out of the panic.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeviceThatBelongsElsewhereSinceIsOpened(bool withoutItsOutput)
    {
        await using var rig = new Rig();
        var project = rig.Engine.Store.Project;
        rig.Engine.Store.Replace(project with { Outputs = project.Outputs.Add(project.Outputs[0] with { Id = "op_2", Name = "Two" }) }, "opened");
        await rig.Show.Ok("PANIC SHUTTER ON op_1");
        await AnswerAsync(rig, closed: true);
        await rig.Show.Ok("SET dv_1 outputId \"\"");
        if (withoutItsOutput)
            await rig.Show.Ok("REMOVE op_1");
        await rig.Show.Ok("PANIC CLEAR");
        await AnswerAsync(rig, closed: false);
        Assert.Equal(JsonValueKind.Null, rig.Show.State().GetProperty("air").GetProperty("panic").ValueKind);
    }

    /// <summary>A node started again in a panic takes back what the one before it sent, from a record that says only what each output is in.</summary>
    [Fact]
    public async Task ANodeStartedAgainInAPanicTakesItBack()
    {
        Project project;
        RecoveryRecord record;
        await using (var before = await WithEffectsAsync())
        {
            await before.Show.Ok("PANIC FX-OFF ON op_1");
            Assert.True(await ShowRig.Eventually(() => before.Bypassed));
            await before.Show.Ok("PANIC SHUTTER ON op_2");
            await AnswerAsync(before, closed: true);
            record = await before.Engine.Lane.RunAsync(() => RecoveryRecord.Capture(before.Engine));
            project = before.Engine.Store.Project;
        }
        await using var rig = new Rig(twoOutputs: true);
        rig.Engine.Store.Replace(project, "opened");
        await rig.Engine.RestoreAsync(record);
        Assert.True(rig.Bypassed);
        await rig.Show.Ok("PANIC CLEAR ON op_1");
        Assert.True(await ShowRig.Eventually(() => !rig.Bypassed), "the effects stayed bypassed");
        Assert.False(rig.Projector.HasMore);
        await rig.Show.Ok("PANIC CLEAR");
        await AnswerAsync(rig, closed: false);
    }

    private static string Outcomes(Rig rig) => string.Join(',', rig.Show.State().GetProperty("air").GetProperty("panic").GetProperty("outputs").EnumerateArray()
        .Select(o => o.GetProperty("outcome").GetString()).Distinct());
}
