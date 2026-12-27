using PlayMap.Core.Drawing;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>What a drawing still has and gives nothing of to take in: it is not gone, and the stage's piece of it says how it stands there.</summary>
public sealed class DrawingBareTests
{
    private static StageDrawing Box(int id) => new StageDrawing().Layer("Set").Box(id, "P", (1000, 200, 500), (0, 0, 0));

    [Theory]
    [InlineData("""<SceneObject name="P1" uuid="{0}"/>""", "with no shape")]
    [InlineData("""<VideoScreen name="P1" uuid="{0}"/>""", "as a screen with no shape")]
    [InlineData("""<Truss name="P1" uuid="{0}"/>""", "as a truss")]
    [InlineData("""<Support name="P1" uuid="{0}"/>""", "as a support")]
    [InlineData("""<Fixture name="P1" uuid="{0}"/>""", "as a fixture")]
    [InlineData("""<FocusPoint name="P1" uuid="{0}"/>""", "as a focus point")]
    [InlineData("""<Projector name="P1" uuid="{0}"/>""", "as a projector")]
    public void APieceThatIsInTheDrawingWithNothingToTakeInIsNotSaidToBeGone(string node, string how)
    {
        var before = Box(1).Box(3, "P3", (1000, 200, 300), (3000, 0, 0)).Read();
        var after = new StageDrawing().Layer("Set").Node(node.Replace("{0}", DrawingBytes.Id(1).ToUpperInvariant(), StringComparison.Ordinal))
            .Box(3, "P3", (1000, 200, 300), (3000, 0, 0)).Read();
        var plan = DrawingPlan.Against(after, StageDrawing.Holding(before, 1, 2));
        var still = Assert.Single(plan.Gone);
        Assert.Equal((DrawnState.Changed, "sf_1", $"on the stage from venue.mvr, and in this drawing {how}: there is nothing of it to take in, nor to compare it with"),
            (still.State, still.SurfaceId, still.Words));
        Assert.Equal((0, 1), (plan.CountOf(DrawnState.Gone), plan.CountOf(DrawnState.Changed)));
        Assert.DoesNotContain("not in this drawing", plan.Words, StringComparison.Ordinal);
        Assert.Contains("1 here and in this drawing with nothing to take in", plan.Words, StringComparison.Ordinal);
        Assert.DoesNotContain("with another shape than here", plan.Words, StringComparison.Ordinal);

        // By itself it still says that this is the drawing it came from.
        var alone = DrawingPlan.Against(after, StageDrawing.Holding(before, 1));
        Assert.Equal("", alone.Before);
        Assert.Equal(DrawnState.Changed, Assert.Single(alone.Gone).State);
    }

    [Fact]
    public void ALayersWordsSpeakOnlyOfItsObjectsWithAShape()
    {
        var before = Box(1).Read();
        var after = Box(1).Node($"""<SceneObject name="Bare" uuid="{DrawingBytes.Id(8)}"/>""").Read();
        Assert.Equal("every object of it with a shape is here by itself", Assert.Single(DrawingPlan.Against(after, StageDrawing.Holding(before, 1)).Layers).Words);
    }
}
