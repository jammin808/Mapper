using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>What a line takes in from a drawing: each piece once, by itself or with its layer, and never one that is here.</summary>
public sealed class DrawingTakeTests
{
    /// <summary>Rows: 1 LED, 2 Wall, 3 Riser, 4 a damaged one, 5 Leg, 6 PJ.</summary>
    private static DrawingProposal Venue() => new StageDrawing()
        .Layer("Set")
        .Box(1, "Wall", (10000, 200, 5000), (-5000, 3000, 0))
        .Box(2, "Riser", (3000, 2000, 400), (-1500, 0, 0))
        .Shape(3, "Damaged", new ZipBytes("bad.3ds", [1, 2, 3]), (0, 0, 0))
        .Box(4, "LED", (4000, 100, 2000), (-2000, 1000, 1000), screen: true)
        .Layer("Masking")
        .Box(5, "Leg", (1200, 50, 6000), (-6000, 500, 0))
        .Layer("Rig")
        .Projector(6, "PJ", (0, -12400, 7200))
        .Read();

    private static (DrawingTake? Take, string Why) Of(DrawingProposal proposal, Project project, string words)
    {
        var take = DrawingTake.Of(DrawingPlan.Against(proposal, project), words.Split(' '), out var why);
        Assert.Equal(take is null, why.Length > 0);
        return (take, why);
    }

    private static string[] Names(DrawingTake? take) => [.. take!.Pieces.Select(p => $"{(p.IsLayer ? "layer " : p.IsScreen ? "screen " : "")}{p.Name}: {string.Join(' ', p.Rows.Select(r => r.Number))}")];

    [Fact]
    public void TheFourFormsNameTheirPieces()
    {
        var venue = Venue();
        var empty = Project.CreateDefault("Empty");
        Assert.Equal(["LED", "Wall", "Riser", "Damaged", "Leg", "PJ"], venue.Rows.Select(r => r.Title));

        var all = Of(venue, empty, "ALL").Take;
        Assert.Equal(["screen LED: 1", "layer Set: 2 3", "layer Masking: 5"], Names(all));
        Assert.Equal(["left out 1 piece of Set that cannot be read"], all!.Words.AsEnumerable());
        Assert.Equal(["screen LED: 1"], Names(Of(venue, empty, "screens").Take));
        Assert.Equal(["layer Set: 2 3"], Names(Of(venue, empty, "LAYER 1").Take));
        Assert.Equal(StageDrawing.LayerId(1), Of(venue, empty, "LAYER 1").Take!.Pieces[0].Uuid);
        Assert.Equal(["Riser: 3", "screen LED: 1"], Names(Of(venue, empty, "ROWS 3 1").Take));
    }

    [Theory]
    [InlineData("ALL 1", DrawingTake.Usage)]
    [InlineData("LAYER", DrawingTake.Usage)]
    [InlineData("LAYER one", DrawingTake.Usage)]
    [InlineData("LAYER 0", DrawingTake.Usage)]
    [InlineData("LAYER 1 2", DrawingTake.Usage)]
    [InlineData("ROWS", DrawingTake.Usage)]
    [InlineData("ROWS 1 +2", DrawingTake.Usage)]
    [InlineData("EVERYTHING", DrawingTake.Usage)]
    [InlineData("LAYER 4", "there is no layer 4 — venue.mvr has 3")]
    [InlineData("LAYER 3", "layer 3 'Rig' is not taken: no object in it but screens and what is not taken in")]
    [InlineData("ROWS 7", "there is no row 7 — venue.mvr has 6")]
    [InlineData("ROWS 1 2 1", "row 1 is named twice")]
    public void WhatNamesNothingIsRefused(string words, string expected) => Assert.Equal(expected, Of(Venue(), Project.CreateDefault("Empty"), words).Why);

    [Fact]
    public void ALineWithOneBadRowTakesNone()
    {
        var empty = Project.CreateDefault("Empty");
        Assert.StartsWith("row 6 'PJ' is not taken: at 0.00 7.20 12.40 m", Of(Venue(), empty, "ROWS 1 6").Why, StringComparison.Ordinal);
        Assert.StartsWith("row 4 'Damaged' is not taken: not offered: ", Of(Venue(), empty, "ROWS 1 4").Why, StringComparison.Ordinal);
    }

    [Fact]
    public void APieceByItselfIsLeftOutOfItsLayerAndALayersPieceIsNotTakenAgain()
    {
        var venue = Venue();
        var walled = StageDrawing.Holding(venue, 1, 2);
        var layer = Of(venue, walled, "LAYER 1").Take;
        Assert.Equal(["layer Set: 3"], Names(layer));
        Assert.Equal(["left out 1 piece that is here by itself", "left out 1 piece that cannot be read"], layer!.Words.AsEnumerable());
        Assert.Equal(["layer Set: 3", "layer Masking: 5"], Names(Of(venue, walled, "ALL").Take));
        Assert.Equal("row 2 'Wall' is not taken: here, as drawn", Of(venue, walled, "ROWS 2").Why);
        Assert.Equal("none of its 1 screen is new: 'LED' is here, as drawn", Of(venue, walled, "SCREENS").Why);

        var layered = StageDrawing.Holding(StageDrawing.Whole("sf_set", DrawingPlan.Against(venue, Project.CreateDefault("Empty")).Layers[0]));
        Assert.Equal("row 2 'Wall' is not taken: here with the whole of its layer, on 'Set' (sf_set)", Of(venue, layered, "ROWS 2").Why);
        Assert.Equal("layer 1 'Set' is not taken: here, as drawn", Of(venue, layered, "LAYER 1").Why);
        Assert.Equal(["screen LED: 1"], Names(Of(venue, layered, "ROWS 1").Take));
    }

    [Fact]
    public void AllTakesWhatIsDrawnIntoALayerThatIsHereByItselfAndNoPieceOfOneAgain()
    {
        StageDrawing Set() => new StageDrawing().Layer("Set").Box(1, "Wall", (10000, 200, 5000), (-5000, 3000, 0));
        var first = Set().Box(2, "LED wall", (4000, 100, 2000), (-2000, 1000, 1000)).Read();
        var project = StageDrawing.Holding(StageDrawing.Whole("sf_set", DrawingPlan.Against(first, Project.CreateDefault("Empty")).Layers[0]));
        var later = Set().Box(3, "Riser", (3000, 2000, 400), (-1500, 0, 0)).Layer("Video").Box(2, "LED wall", (4000, 100, 2000), (-2000, 1000, 1000)).Box(4, "Header", (4000, 100, 500), (-2000, 1000, 3000));
        var all = Of(later.Read(), project, "ALL").Take;
        Assert.Equal(["Riser: 2", "layer Video: 4"], Names(all));
        Assert.Equal(["left out 1 piece of Video that is here with another layer"], all!.Words.AsEnumerable());
    }

    [Fact]
    public void WithNothingNewItSaysWhatIsHere()
    {
        var one = new StageDrawing().Layer("Set").Box(1, "LED", (4000, 100, 2000), (0, 0, 0), screen: true).Read();
        Assert.Equal("there is nothing new to take in: 1 screen, 0 objects, 0 projectors; 1 here already", Of(one, StageDrawing.Holding(one, 1), "ALL").Why);
        var none = new StageDrawing().Layer("Set").Box(1, "Wall", (4000, 100, 2000), (0, 0, 0)).Read();
        Assert.StartsWith("the drawing has no screen", Of(none, Project.CreateDefault("Empty"), "SCREENS").Why, StringComparison.Ordinal);
    }

    [Fact]
    public void ALineMakesAtMostTwoHundredSurfaces()
    {
        var many = new StageDrawing().Layer("Set");
        for (var i = 1; i <= 201; i++)
            many.Box(i, "S", (1000, 100, 1000), (i * 1500, 0, 0), screen: true);
        var proposal = many.Read();
        var empty = Project.CreateDefault("Empty");
        Assert.Equal("that is 201 surfaces — a line makes at most 200: take them by ROWS, or by LAYER", Of(proposal, empty, "SCREENS").Why);
        Assert.Equal("that is 201 rows — a line makes at most 200 surfaces", Of(proposal, empty, "ROWS " + string.Join(' ', Enumerable.Range(1, 201))).Why);
        Assert.Equal(200, Of(proposal, empty, "ROWS " + string.Join(' ', Enumerable.Range(2, 200))).Take!.Pieces.Length);
    }

    [Fact]
    public void WhereWhatIsHereDisagreesNothingNewIsTaken()
    {
        var venue = Venue();
        var project = StageDrawing.Holding(venue, 1, 2);
        var moved = project.WithStage(st => st with
        {
            Surfaces = st.Surfaces.SetItem(1, st.Surfaces[1] with
            {
                Drawing = st.Surfaces[1].Drawing! with { Placed = st.Surfaces[1].Transform with { Position = st.Surfaces[1].Transform.Position + new Vec3d(1, 0, 0) } },
            }),
        });
        Assert.StartsWith("what is here disagrees about where the drawing stands", Of(venue, moved, "ROWS 3").Why, StringComparison.Ordinal);
        Assert.StartsWith("row 1 'LED' is not taken: here", Of(venue, moved, "ROWS 1").Why, StringComparison.Ordinal);
    }
}
