using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>The words a taking in ended in are of what is on the stage.</summary>
public sealed class DrawingWordsTests
{
    [Fact]
    public async Task WhatWasTakenInIsSaidWhileItIsOnTheStage()
    {
        await using var rig = new SiteRig();
        await rig.Ok("ADD surface {\"name\":\"In use\"}");
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(DrawingReadTests.Venue().Write(rig.File("venue.mvr"))));
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        string Words() => rig.State().GetProperty("stage").GetProperty("drawing").GetProperty("words").GetString()!;
        var before = Words();
        await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ROWS 2");
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        var added = rig.Engine.Store.Project.Stage.Surfaces[^1].Id;
        Assert.StartsWith("1 surface added, hidden: ", Words(), StringComparison.Ordinal);
        Assert.Contains($"SURFACE SHOW {added} ON", Words(), StringComparison.Ordinal);

        await rig.Ok("UNDO");
        Assert.Equal(before, Words());
        await rig.Ok("REDO");
        Assert.StartsWith("1 surface added", Words(), StringComparison.Ordinal);

        // An end that added nothing is said whatever became of the last one's.
        await rig.Ok("REMOVE " + added);
        rig.Engine.DrawingStepForTests = step =>
        {
            if (step == "piece 1")
                throw new FormatException("no such thing");
        };
        await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing.Proposal.Mark} ROWS 2");
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.StartsWith("nothing was taken in: no such thing — ", Words(), StringComparison.Ordinal);
    }
}
