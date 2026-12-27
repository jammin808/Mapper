using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>What a drawing is known again by: its layers' and its taken pieces' identifiers, where they are identifiers.</summary>
public sealed class DrawingKnownTests
{
    private const string Nil = "00000000-0000-0000-0000-000000000000";

    private static DrawingProposal Drawn(string file, StageDrawing drawing, string? layerUuid)
    {
        using var stream = new MemoryStream(drawing.Bytes(layerUuid));
        return DrawingProposal.Read(stream, file);
    }

    private static StageDrawing Box(int id) => new StageDrawing().Layer("Set").Box(id, "P", (1000, 200, 500), (0, 0, 0));

    /// <summary>The stage once a drawing's first row was taken in, the stage moved by ten metres and the piece deleted.</summary>
    private static Project TakenMovedAndDeleted(DrawingProposal proposal, Project project)
    {
        var plan = DrawingPlan.Against(proposal, project);
        var take = DrawingTake.Of(plan, ["ROWS", "1"], out _)!;
        return project.WithStage(st => st with { Drawings = [.. plan.Keep(st.Drawings, take.Pieces).Select(d => d with { Zero = d.Zero with { Position = d.Zero.Position + new Vec3d(-10, 0, 0) } })] });
    }

    [Theory]
    [InlineData(Nil)]
    [InlineData("1")]
    [InlineData("")]
    public void AWordThatIsNoIdentifierIsNotWhatADrawingIsKnownBy(string word)
    {
        var a = Drawn("a.mvr", Box(1).Box(2, "Q", (1000, 200, 400), (5000, 0, 0)), word);
        var project = TakenMovedAndDeleted(a, Project.CreateDefault("Show"));
        // The piece that was taken first, then what else it holds.
        Assert.Equal([DrawingBytes.Id(1), DrawingBytes.Id(2)], Assert.Single(project.Stage.Drawings!.Value).Uuids.AsEnumerable());

        // An unrelated drawing whose layer has the same word stands by its own zero, and both are kept.
        var plan = DrawingPlan.Against(Drawn("b.mvr", Box(51), word), project);
        Assert.Equal(Vec3d.Zero, plan.PlaceOf(Vec3d.Zero).Position);
        Assert.Equal(["a.mvr", "b.mvr"], plan.Keep(project.Stage.Drawings, DrawingTake.Of(plan, ["ROWS", "1"], out _)!.Pieces).Select(d => d.File));

        // A later version of the first stands where the others would have stood.
        var later = DrawingPlan.Against(Drawn("a2.mvr", Box(1).Box(3, "R", (1000, 200, 300), (9000, 0, 0)), word), project);
        Assert.Equal((-10, ""), (later.PlaceOf(Vec3d.Zero).Position.X, later.ZeroNote));
    }

    /// <summary>The piece that was taken in is on the stage no more, and not in the drawing's next version either.</summary>
    [Theory]
    [InlineData(Nil)]
    [InlineData("1")]
    [InlineData("")]
    public void ADrawingWithNoLayersNameIsKnownByWhatElseItHolds(string word)
    {
        static StageDrawing Of(params int[] ids) => ids.Aggregate(new StageDrawing().Layer("Set"), (d, id) => d.Box(id, "P", (1000 - id, 200, 500), (3000 * id, 0, 0)));
        var project = TakenMovedAndDeleted(Drawn("venue.mvr", Of(1, 2, 3), word), Project.CreateDefault("Show"));
        Assert.Equal(DrawingBytes.Id(1), project.Stage.Drawings!.Value[0].Uuids[0]);
        foreach (var file in new[] { "venue.mvr", "venue-v2.mvr" })
        {
            var later = DrawingPlan.Against(Drawn(file, Of(2, 3), word), project);
            Assert.Equal((-10, ""), (later.PlaceOf(Vec3d.Zero).Position.X, later.ZeroNote));
        }
    }

    [Fact]
    public void AKeptRecordThatNamesSuchAWordIsNotFoundByIt()
    {
        var project = Project.CreateDefault("Show").WithStage(st => st with
        {
            Drawings = [new DrawingZero("a.mvr", Transform3.Identity with { Position = new Vec3d(7, 0, 0) }) { Uuids = [Nil, "1", DrawingBytes.Id(1)] }],
        });
        Assert.Equal(0, DrawingPlan.Against(Drawn("b.mvr", Box(51), Nil), project).PlaceOf(Vec3d.Zero).Position.X);
        Assert.Equal(0, DrawingPlan.Against(Drawn("b.mvr", Box(51), "1"), project).PlaceOf(Vec3d.Zero).Position.X);
        Assert.Equal(7, DrawingPlan.Against(Drawn("a.mvr", Box(1), "1"), project).PlaceOf(Vec3d.Zero).Position.X);
    }

    /// <summary>One identifier on two layers says nothing of which layer it is, and still says which drawing.</summary>
    [Fact]
    public void AnIdentifierOnTwoLayersStillNamesTheDrawing()
    {
        StageDrawing Two(int id) => Box(id).Layer("Again").Box(id + 1, "Q", (1000, 200, 400), (0, 0, 0));
        var project = TakenMovedAndDeleted(Drawn("a.mvr", Two(1), StageDrawing.LayerId(9)), Project.CreateDefault("Show"));
        Assert.Equal(-10, DrawingPlan.Against(Drawn("a2.mvr", Two(5), StageDrawing.LayerId(9)), project).PlaceOf(Vec3d.Zero).Position.X);
    }
}
