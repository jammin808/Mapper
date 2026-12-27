using System.Globalization;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>What a drawing may cost the node that holds it: what it lists is bounded, since it is told against the stage after every edit.</summary>
[Collection(SurveyPerfCollection.Name)]
public sealed class DrawingBoundTests(ITestOutputHelper log)
{
    private static async Task<(string State, string Words)> Read(SiteRig rig, DrawingFile drawing)
    {
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(drawing.Write(rig.File("rows.mvr"))));
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(2));
        return (rig.Engine.Drawing!.State, rig.Engine.Drawing.Words);
    }

    private static string Many(string node, int n) => string.Concat(Enumerable.Repeat(node, n));

    [Theory]
    [InlineData("<Projector/>")]
    [InlineData("<SceneObject><Geometries><Geometry3D/></Geometries></SceneObject>")]
    [InlineData("<VideoScreen><Geometries><Geometry3D/></Geometries></VideoScreen>")]
    public async Task ADrawingOfMoreRowsThanAreTakenIsRefused(string node)
    {
        await using var rig = new SiteRig();
        // Its layer is one of them.
        var (state, words) = await Read(rig, new DrawingFile().Node(Many(node, 10_000)));
        Assert.Equal(("refused", "rows.mvr has more than 10,000 layers, screens, objects and projectors in all, which is the most taken"), (state, words));
    }

    [Fact]
    public async Task ADrawingOfMoreLayersThanAreTakenIsRefused()
    {
        await using var rig = new SiteRig();
        var drawing = new DrawingFile();
        for (var i = 0; i <= 10_000; i++)
            drawing.Layer("L");
        Assert.Equal("refused", (await Read(rig, drawing)).State);
    }

    /// <summary>The most rows there may be, the stage edited since they were told: the lane is held no longer than a survey's slice, whatever
    /// the rows are and however many of them went into a layer that is here.</summary>
    [Theory]
    [InlineData("projectors with no name", false)]
    [InlineData("objects", false)]
    [InlineData("objects", true)]
    public async Task TheMostRowsAreToldAgainstAnEditedStageInASlice(string rows, bool layerIsHere)
    {
        await using var rig = new SiteRig();
        var surface = await rig.Ok("ADD surface {\"name\":\"Plain\"}");
        // The wall is counted with its layer, and the objects with theirs.
        var drawing = new DrawingFile().Layer("Front").Box(1, "Wall", (1000, 200, 500), (0, 0, 0));
        if (rows == "objects")
        {
            drawing.Layer("Set").Node(string.Concat(Enumerable.Range(2, 9_997).Select(i => string.Create(CultureInfo.InvariantCulture,
                $"<SceneObject name=\"P{i}\" uuid=\"{DrawingFile.Id(i)}\"><Geometries><Geometry3D fileName=\"s0.3ds\"/></Geometries></SceneObject>"))));
        }
        else
        {
            drawing.Node(Many("<Projector/>", 9_998));
        }
        Assert.Equal("ready", (await Read(rig, drawing)).State);
        if (layerIsHere)
        {
            await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} LAYER 2");
            await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
            Assert.Equal(9_997, rig.Engine.Store.Project.Stage.Surfaces[^1].Drawing!.Pieces.Length);
        }
        var held = new List<double>();
        for (var i = 0; i < 9; i++)
        {
            await rig.Ok(string.Create(CultureInfo.InvariantCulture, $"SET {surface} transform.position {{\"x\":{i},\"y\":0,\"z\":0}}"));
            await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ROWS 1");
            await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
            held.Add(rig.Engine.DrawingHeld.BoundMs);
            await rig.Ok("UNDO");
        }
        held.Sort();
        log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"the lane was held {held[0]:0.00} to {held[^1]:0.00} ms, {held[4]:0.00} in the middle"));
        Assert.InRange(held[4], 0, SurveyImportTests.LaneSliceBudgetMs);
    }
}
