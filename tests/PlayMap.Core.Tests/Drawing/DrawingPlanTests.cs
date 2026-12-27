using System.Globalization;
using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>What a drawing's rows are, and how each stands to the stage: known by its UUID, its shape compared before its place, and its
/// place against where a drawing last put it.</summary>
public sealed class DrawingPlanTests
{
    /// <summary>A wall 10 m by 0.2 m by 5 m, 3 m up stage, and a screen 4 m by 0.1 m by 2 m before it, 1 m up.</summary>
    private static StageDrawing Venue((double, double, double)? wall = null, (double, double, double)? at = null, bool glb = false, string name = "Back wall") => new StageDrawing()
        .Layer("Set")
        .Box(1, name, wall ?? (10000, 200, 5000), at ?? (-5000, 3000, 0), glb: glb)
        .Box(2, "LED", (4000, 100, 2000), (-2000, 1000, 1000), screen: true);

    private static PlannedRow Wall(DrawingPlan plan) => plan.Rows.Single(r => r.Row.Uuid == DrawingBytes.Id(1));

    [Fact]
    public void RowsAreScreensThenObjectsLargestFirstThenProjectorsAndSayWhatIsLeftOut()
    {
        var drawing = new StageDrawing()
            .Layer("Set")
            .Box(1, "", (12000, 300, 300), (0, 0, 6000), group: "Rig")
            .Box(2, "Wall", (6000, 100, 4000), (0, 2000, 0))
            .Projector(3, "PJ 1", (0, -12400, 7200))
            .Layer("")
            .Box(4, "Riser", (9000, 9000, 1000), (0, 0, 0))
            .Box(5, "", (4000, 100, 2000), (0, 0, 0), screen: true)
            .Node($"""<Fixture name="Spot" uuid="{DrawingBytes.Id(6)}"/>""")
            .Node($"""<Fixture name="Spot" uuid="{DrawingBytes.Id(7)}"/>""")
            .Node($"""<Truss name="T" uuid="{DrawingBytes.Id(8)}"/>""")
            .Node($"""<VideoScreen name="Empty" uuid="{DrawingBytes.Id(9)}"/>""");
        var proposal = drawing.Read();

        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(drawing.Bytes()))[..8], proposal.Mark);
        Assert.Equal(["1 Screen 'Screen 1' in 2 ", "2 Piece 'Wall' in 1 ", "3 Piece 'Piece 3' in 1 Rig", "4 Piece 'Riser' in 2 ", "5 Projector 'PJ 1' in 1 "],
            proposal.Rows.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Number} {r.Kind} '{r.Title}' in {r.Layer} {r.Group}")));
        Assert.Equal(["Set", "Layer 2"], proposal.Layers.Select(l => l.Name));
        Assert.Equal(["2 fixtures: not taken in here", "1 truss: not taken in here", "1 screen with no shape in the file"], proposal.LeftOut.AsEnumerable());
        Assert.Equal(new Vec3d(0, 7.2, 12.4), proposal.Rows[4].Place);

        var plan = DrawingPlan.Against(proposal, Project.CreateDefault("Empty"));
        Assert.All(plan.Rows.Take(4), r => Assert.Equal((DrawnState.New, "", ""), (r.State, r.SurfaceId, r.Line)));
        Assert.Equal((DrawnState.Place, "at 0.00 7.20 12.40 m — PROJECTOR PRIOR <projector> AT 0.00 7.20 12.40 takes its place; a drawing says neither which way it points nor its lens"),
            (plan.Rows[4].State, plan.Rows[4].Words));
        Assert.Equal([2, 1], plan.Layers.Select(l => l.Rows.Length));
        Assert.Equal((24, 9000 * 9000), (plan.Layers[0].Facts!.Triangles, (int)(plan.Layers[1].Facts!.Size.X * plan.Layers[1].Facts!.Size.Z * 1e6)));
        Assert.Equal("1 screen, 3 objects in 2 layers, 1 projector; 2 fixtures: not taken in here; 1 truss: not taken in here; 1 screen with no shape in the file", plan.Words);
    }

    [Fact]
    public void ALayersFactsAreThoseOfAllItsShapesTogether()
    {
        var proposal = new StageDrawing().Layer("Set").Box(1, "A", (1000, 200, 3000), (0, 0, 0)).Box(2, "B", (500, 4000, 250), (2000, -7000, 100)).Read();
        var together = DrawingPlan.Together(proposal.Rows.Select(r => r.Facts!));
        // By hand: x 0 to 2.5 m, up 0 to 3 m, and the drawing's y −7 to 0.2 m, which is z −0.2 to 7 m.
        Assert.True(Vec3d.Distance(together.Size, new Vec3d(2.5, 3, 7.2)) < 1e-6);
        Assert.True(Vec3d.Distance(together.Pivot, new Vec3d(1.25, 1.5, 3.4)) < 1e-6);
        // Each box's area is about its own middle: 2(0.2 + 3 + 0.6) and 2(2 + 0.125 + 1) m².
        var (a, b) = (7.6, 6.25);
        Assert.Equal((a + b), together.AreaM2, 6);
        var middle = (new Vec3d(0.5, 1.5, -0.1) * a + new Vec3d(2.25, 0.225, 5) * b) / (a + b) - new Vec3d(1.25, 1.5, 3.4);
        Assert.True(Vec3d.Distance(middle, together.Middle) < 1e-6);
    }

    [Theory]
    [InlineData(false, "Back wall")]
    [InlineData(true, "Back wall")]
    [InlineData(false, "Renamed since")]
    public void TheSamePieceIsHereAsDrawnWhateverItsNameAndHoweverItsShapeIsWritten(bool otherBytes, string name)
    {
        var project = StageDrawing.Holding(Venue().Read(), 2);
        var wall = Wall(DrawingPlan.Against(Venue(glb: otherBytes, name: name).Read(), project));
        Assert.Equal((DrawnState.Here, "sf_2", "here, as drawn", ""), (wall.State, wall.SurfaceId, wall.Words, wall.Line));
    }

    [Fact]
    public void AnotherPieceOfTheSameNameIsNew()
    {
        var project = StageDrawing.Holding(Venue().Read(), 2);
        var other = new StageDrawing().Layer("Set").Box(77, "Back wall", (10000, 200, 5000), (-5000, 3000, 0)).Read();
        Assert.Equal(DrawnState.New, Assert.Single(DrawingPlan.Against(other, project).Rows).State);
    }

    [Fact]
    public void AWallDrawnLongerAtOneEndHasAnotherShapeAndHasNotMoved()
    {
        var project = StageDrawing.Holding(Venue().Read(), 2);
        var plan = DrawingPlan.Against(Venue(wall: (11000, 200, 5000)).Read(), project);
        var wall = Wall(plan);
        Assert.Equal((DrawnState.Changed, "sf_2", ""), (wall.State, wall.SurfaceId, wall.Line));
        Assert.Equal("here, its shape or its turn has changed: 10.00 × 5.00 × 0.20 m then, 11.00 × 5.00 × 0.20 m now — nothing is replaced", wall.Words);
    }

    [Fact]
    public void AShapeOfTheSameSizeAndOtherTrianglesHasChanged()
    {
        var project = StageDrawing.Holding(Venue().Read(), 2);
        var sheet = new StageDrawing().Layer("Set").Shape(1, "Back wall", new ZipBytes("s.3ds",
            ShapeBytes.Tds([0, 0, 0, 10000, 200, 0, 10000, 200, 5000, 0, 0, 5000], [0, 1, 2, 0, 2, 3])), (-5000, 3000, 0)).Read();
        var wall = Assert.Single(DrawingPlan.Against(sheet, project).Rows);
        Assert.Equal(DrawnState.Changed, wall.State);
        Assert.Contains("10.00 × 5.00 × 0.20 m as before, 12 triangles", wall.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void APieceTurnedInTheDrawingHasChanged()
    {
        var project = StageDrawing.Holding(Venue().Read(), 2);
        var turned = new StageDrawing().Layer("Set").Box(1, "Back wall", (10000, 200, 5000), (0, 0, 0), turn: "{0,1,0}{-1,0,0}{0,0,1}").Read();
        Assert.Equal((DrawnState.Changed, ""), (Assert.Single(DrawingPlan.Against(turned, project).Rows).State, DrawingPlan.Against(turned, project).Rows[0].Line));
    }

    [Fact]
    public void APieceMovedInTheDrawingCarriesTheLineThatMovesItAndIsThenAsDrawn()
    {
        var project = StageDrawing.Holding(Venue().Read(), 2);
        // 0.42 m to the right and 0.56 m down stage: 0.70 m.
        var later = Venue(at: (-4580, 2440, 0)).Read("venue-v2.mvr");
        var wall = Wall(DrawingPlan.Against(later, project));
        Assert.Equal((DrawnState.Moved, "here, moved in the drawing by 0.70 m"), (wall.State, wall.Words));
        const string Start = "SET sf_2 transform.position ";
        Assert.StartsWith(Start, wall.Line, StringComparison.Ordinal);
        var to = ProjectJson.DeserializeEntity<Vec3d>(wall.Line[Start.Length..]);
        Assert.True(Vec3d.Distance(to, new Vec3d(0.42, 2.5, -2.54)) < 1e-6, $"{to}");

        // The line sent and the drawing read again: it stands where this drawing has it, though what it remembers is left behind.
        var sent = project.WithStage(st => st with { Surfaces = [st.Surfaces[0] with { Transform = st.Surfaces[0].Transform with { Position = to } }] });
        Assert.Equal((DrawnState.Here, ""), (Wall(DrawingPlan.Against(later, sent)).State, Wall(DrawingPlan.Against(later, sent)).Line));
        // Told against the first drawing it is a hand's move.
        Assert.Equal(DrawnState.ByHand, Wall(DrawingPlan.Against(Venue().Read(), sent)).State);
    }

    [Fact]
    public void APieceMovedByHandSaysHowFarAndCarriesNoLine()
    {
        var project = StageDrawing.Holding(Venue().Read(), 2);
        Project Hand(Func<Transform3, Transform3> move) => project.WithStage(st => st with { Surfaces = [st.Surfaces[0] with { Transform = move(st.Surfaces[0].Transform) }] });
        var moved = Hand(t => t with { Position = t.Position + new Vec3d(0.3, 0, 0) });

        var wall = Wall(DrawingPlan.Against(Venue().Read(), moved));
        Assert.Equal((DrawnState.ByHand, "here, moved by hand by 0.30 m", ""), (wall.State, wall.Words, wall.Line));
        wall = Wall(DrawingPlan.Against(Venue(at: (-4580, 2440, 0)).Read(), moved));
        Assert.Equal((DrawnState.ByHand, "here, moved by hand by 0.30 m; in the drawing it moved by 0.70 m", ""), (wall.State, wall.Words, wall.Line));
        wall = Wall(DrawingPlan.Against(Venue().Read(), Hand(t => t with { Rotation = new Vec3d(0, 0.01, 0) })));
        Assert.Equal((DrawnState.ByHand, "here, turned or stretched by hand"), (wall.State, wall.Words));
        // Under a millimetre and a twentieth of a degree is not a move.
        Assert.Equal(DrawnState.Here, Wall(DrawingPlan.Against(Venue().Read(), Hand(t => t with { Position = t.Position + new Vec3d(0.0009, 0, 0), Rotation = new Vec3d(0, 0.0008, 0) }))).State);
    }

    [Fact]
    public void WhatTheStagesFrameMovedHasNotBeenMovedByAHandAndNewPiecesFollow()
    {
        var first = StageDrawing.Holding(Venue().Read(), 2);
        // The stage moved as SITE ORIGIN moves it: 30° about up, and 7 m along x.
        var move = new StageMove(Mat3d.FromRotationVector(new Vec3d(0, Math.PI / 6, 0)), new Vec3d(7, 0, -1));
        var project = move.Apply(first);

        var plan = DrawingPlan.Against(Venue().Read(), project);
        Assert.Equal(DrawnState.Here, Wall(plan).State);
        Assert.True(Vec3d.Distance(plan.Frame.Apply(new Vec3d(1, 2, 3)), move.Apply(new Vec3d(1, 2, 3))) < 1e-9);

        // Moved in the drawing after that: the line is the place on the stage as it is now.
        var wall = Wall(DrawingPlan.Against(Venue(at: (-4580, 2440, 0)).Read(), project));
        Assert.Equal(DrawnState.Moved, wall.State);
        var to = ProjectJson.DeserializeEntity<Vec3d>(wall.Line["SET sf_2 transform.position ".Length..]);
        Assert.True(Vec3d.Distance(to, move.Apply(new Vec3d(0.42, 2.5, -2.54))) < 1e-6, $"{to}");

        // A projector's place is the stage's too.
        var lit = DrawingPlan.Against(Venue().Projector(3, "PJ 1", (0, -12400, 7200)).Read(), project).Rows[^1];
        var at = move.Apply(new Vec3d(0, 7.2, 12.4));
        Assert.StartsWith(string.Create(CultureInfo.InvariantCulture, $"at {at.X:F2} {at.Y:F2} {at.Z:F2} m"), lit.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void ALockedPieceCarriesNoLineAndACopiedOneIsNamedTwice()
    {
        var project = StageDrawing.Holding(Venue().Read(), 2);
        var later = Venue(at: (-4580, 2440, 0)).Read();
        var s = project.Stage.Surfaces[0];
        var flagged = project.WithStage(st => st with { Surfaces = [s with { Locked = true }] });
        var held = project with { Show = project.Show with { Locks = [new ShowLock("sf_2", LockKind.Entity, "Ben", 0, "")] } };
        foreach (var locked in new[] { flagged, held })
            Assert.Equal((DrawnState.Moved, "here, moved in the drawing by 0.70 m; it is locked", ""), (Wall(DrawingPlan.Against(later, locked)).State, Wall(DrawingPlan.Against(later, locked)).Words, Wall(DrawingPlan.Against(later, locked)).Line));

        var copied = Wall(DrawingPlan.Against(later, project.WithStage(st => st with { Surfaces = [s, s with { Id = "sf_copy", Name = "Copy" }] })));
        Assert.Equal((DrawnState.Copied, "", ""), (copied.State, copied.SurfaceId, copied.Line));
        Assert.Equal("here more than once, as 'Back wall' (sf_2), 'Copy' (sf_copy): which of them is the drawing's cannot be told", copied.Words);
    }

    [Fact]
    public void WhatIsGoneFromADrawingIsSaidAndADeletedPieceIsNewAgain()
    {
        var proposal = Venue().Read();
        var project = StageDrawing.Holding(proposal, 1, 2);
        var without = new StageDrawing().Layer("Set").Box(1, "Back wall", (10000, 200, 5000), (-5000, 3000, 0)).Read("venue-v2.mvr");
        var plan = DrawingPlan.Against(without, project);
        Assert.Equal(("sf_1", "LED", "on the stage from venue.mvr, and not in this drawing"), (Assert.Single(plan.Gone).SurfaceId, plan.Gone[0].Name, plan.Gone[0].Words));
        Assert.Equal("", plan.Before);

        var deleted = project.WithStage(st => st with { Surfaces = [st.Surfaces[0]] });
        Assert.Equal([DrawnState.Here, DrawnState.New], DrawingPlan.Against(proposal, deleted).Rows.Select(r => r.State));
    }

    [Fact]
    public void ADrawingThatHasNothingOfWhatIsHereSaysSoFirst()
    {
        var plan = DrawingPlan.Against(new StageDrawing().Layer("Set").Box(50, "Back wall", (10000, 200, 5000), (0, 0, 0)).Read("other.mvr"), StageDrawing.Holding(Venue().Read(), 1, 2));
        Assert.Empty(plan.Gone);
        Assert.StartsWith("the stage already holds 2 surfaces from venue.mvr, and this drawing has none of what they are; 0 screens, 1 object in 1 layer", plan.Words, StringComparison.Ordinal);
    }

    /// <summary>Exports named by their version: what is gone is told by the drawing it came from, not by the name of its file.</summary>
    [Fact]
    public void WhatIsGoneIsSaidWhateverTheFilesWereCalled()
    {
        static StageDrawing Of(params int[] ids) => ids.Aggregate(new StageDrawing().Layer("Set"), (d, id) => d.Box(id, "P" + id.ToString(CultureInfo.InvariantCulture), (1000, 200, 500), (3000 * id, 0, 0)));
        static Project Take(DrawingProposal of, int row, Project into) => into.WithStage(st => st with
        {
            Surfaces = st.Surfaces.Add(StageDrawing.Surface("sf_" + of.Rows[row - 1].Name, of.Rows[row - 1].Title, of.Rows[row - 1].Uuid, of.Rows[row - 1].Facts!, of.File)),
            Drawings = DrawingPlan.Against(of, into).Keep(st.Drawings, [new TakenPiece(of.Rows[row - 1].Uuid, of.Rows[row - 1].Title, false, false, [of.Rows[row - 1]], of.Rows[row - 1].Facts!)]),
        });
        var project = Take(Of(1).Read("venue-1.mvr"), 1, Project.CreateDefault("Drawn"));
        var second = Of(1, 2).Read("venue-2.mvr");
        project = Take(second, second.Rows.Single(r => r.Name == "P2").Number, project);
        // One of another drawing is not this one's to miss.
        project = project.WithStage(st => st with { Surfaces = st.Surfaces.Add(StageDrawing.Surface("sf_hall", "Hall", DrawingBytes.Id(80), second.Rows[0].Facts!, "hall.mvr")) });
        var plan = DrawingPlan.Against(Of(2).Read("venue-3.mvr"), project);
        Assert.Equal(("sf_P1", "on the stage from venue-1.mvr, and not in this drawing"), (Assert.Single(plan.Gone).SurfaceId, plan.Gone[0].Words));
        Assert.Contains("1 here and not in this drawing", plan.Words, StringComparison.Ordinal);
    }

    /// <summary>A program that keeps its layers' identifiers and gives its objects new ones: ALL would lay a second stage over the first.</summary>
    [Fact]
    public void ALayerThatIsHereWithNoneOfTheObjectsItWasMadeOfSaysSoFirst()
    {
        static StageDrawing Of(params int[] ids) => ids.Aggregate(new StageDrawing().Layer("Set"), (d, id) => d.Box(id, "P", (1000 + id, 200, 500), (3000 * id, 0, 0)));
        var project = StageDrawing.Holding(StageDrawing.Whole("sf_set", DrawingPlan.Against(Of(1, 2).Read(), Project.CreateDefault("Empty")).Layers[0]));
        var plan = DrawingPlan.Against(Of(11, 12).Read(), project);
        Assert.StartsWith("'Set' (sf_set) is here from a layer taken whole, and this drawing has none of the objects it was made of: the 2 new objects in that layer would be laid over what is here; 0 screens",
            plan.Words, StringComparison.Ordinal);
        // One object of it still there, or none in its place, is a change of the layer and no new stage.
        Assert.Equal("", DrawingPlan.Against(Of(1, 12).Read(), project).Before);
        Assert.Equal("", DrawingPlan.Against(Of().Read(), project).Before);
    }

    [Fact]
    public void PiecesThatDisagreeAboutTheDrawingsPlaceAreBothNamed()
    {
        var project = StageDrawing.Holding(Venue().Read(), 1, 2);
        var s = project.Stage.Surfaces[1];
        var apart = project.WithStage(st => st with { Surfaces = [st.Surfaces[0], s with { Drawing = s.Drawing! with { Placed = s.Drawing.Placed with { Position = s.Drawing.Placed.Position + new Vec3d(2, 0, 0) } } }] });
        Assert.Equal("what is here disagrees about where the drawing stands: 'LED' (sf_1) says that its zero is at 0.00 0.00 0.00 m and 'Back wall' (sf_2) at 2.00 0.00 0.00 m — nothing new of it can be put right",
            DrawingPlan.Against(Venue().Read(), apart).FrameFault);
    }

    [Fact]
    public void ALayerTakenWholeHoldsItsObjectsAndNotThoseHereByThemselves()
    {
        var drawing = new StageDrawing().Layer("Set").Box(1, "A", (1000, 200, 3000), (0, 0, 0)).Box(2, "B", (500, 4000, 250), (2000, -7000, 100)).Box(3, "C", (100, 100, 100), (0, 0, 0)).Box(4, "S", (4000, 100, 2000), (0, 0, 0), screen: true);
        var proposal = drawing.Read();
        var c = proposal.Rows.Single(r => r.Name == "C");
        var alone = StageDrawing.Holding(proposal, c.Number);
        var layer = Assert.Single(DrawingPlan.Against(proposal, alone).Layers);
        Assert.Equal((DrawnState.New, 2, 1), (layer.State, layer.Rows.Length, layer.BySelf));

        var whole = alone.WithStage(st => st with { Surfaces = st.Surfaces.Add(StageDrawing.Whole("sf_all", layer)) });
        var plan = DrawingPlan.Against(proposal, whole);
        Assert.Equal((DrawnState.Here, "sf_all"), (plan.Layers[0].State, plan.Layers[0].SurfaceId));
        Assert.Equal(["S New ", "A InLayer sf_all", "B InLayer sf_all", "C Here sf_" + c.Number.ToString(CultureInfo.InvariantCulture)], plan.Rows.Select(r => $"{r.Row.Name} {r.State} {r.SurfaceId}"));
        Assert.Equal("here with the whole of its layer, on 'Set' (sf_all)", plan.Rows[1].Words);
    }

    [Fact]
    public void ALayerThatIsHereIsToldByWhatWentIntoItAndAPieceOfItWhereverItIsDrawnNow()
    {
        StageDrawing Set(double left = 0) => new StageDrawing().Layer("Set").Box(1, "A", (1000, 200, 3000), (left, 0, 0));
        var first = Set().Box(2, "B", (500, 4000, 250), (2000, -7000, 100)).Read();
        var project = StageDrawing.Holding(StageDrawing.Whole("sf_set", DrawingPlan.Against(first, Project.CreateDefault("Empty")).Layers[0]));
        DrawingPlan Told(StageDrawing later) => DrawingPlan.Against(later.Read("venue-v2.mvr"), project);
        string[] States(DrawingPlan plan) => [.. plan.Rows.Select(r => $"{r.Row.Name} {r.State}")];

        // B is drawn in a layer of its own now, and C is new in the first: what went into the surface stands as drawn.
        var plan = Told(Set().Box(3, "C", (100, 100, 100), (0, 0, 0)).Layer("Other").Box(2, "B", (500, 4000, 250), (2000, -7000, 100)));
        Assert.Equal(["A InLayer", "C New", "B InLayer"], States(plan));
        Assert.Equal("here with the whole of the layer it was in, on 'Set' (sf_set)", plan.Rows[2].Words);
        Assert.Equal((DrawnState.Here, 2, "here, as drawn; 1 object drawn in it is not in that surface"), (plan.Layers[0].State, plan.Layers[0].Rows.Length, plan.Layers[0].Words));
        Assert.Equal((DrawnState.NotOffered, "every object of it with a shape is here with another layer"), (plan.Layers[1].State, plan.Layers[1].Words));

        // One of them moved, or gone, is another shape of the whole.
        Assert.Equal(DrawnState.Changed, Told(Set(left: 300).Box(2, "B", (500, 4000, 250), (2000, -7000, 100))).Layers[0].State);
        Assert.Equal(DrawnState.Changed, Told(Set()).Layers[0].State);
        // Both moved alike is a move of the whole, and carries its line.
        var moved = Told(new StageDrawing().Layer("Set").Box(1, "A", (1000, 200, 3000), (300, 0, 0)).Box(2, "B", (500, 4000, 250), (2300, -7000, 100))).Layers[0];
        Assert.Equal((DrawnState.Moved, "here, moved in the drawing by 0.30 m"), (moved.State, moved.Words));
        Assert.StartsWith("SET sf_set transform.position ", moved.Line, StringComparison.Ordinal);
        // A record that names a piece twice tells it once.
        var twice = project with { Stage = project.Stage with { Surfaces = [.. project.Stage.Surfaces.Select(s => s.Drawing is { } d ? s with { Drawing = d with { Pieces = [.. d.Pieces, .. d.Pieces] } } : s)] } };
        var again = DrawingPlan.Against(first, twice);
        Assert.Equal((DrawnState.Here, "sf_set"), (again.Layers[0].State, again.Rows[0].SurfaceId));
        // What cannot be read now is still here.
        var damaged = Told(Set().Shape(2, "B", new ZipBytes("bad.3ds", [1, 2, 3]), (0, 0, 0))).Rows[1];
        Assert.Equal((DrawnState.NotOffered, "sf_set"), (damaged.State, damaged.SurfaceId));
        Assert.EndsWith("; it is here in 'Set' (sf_set)", damaged.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void ALayerThatIsGoneFromADrawingWhosePiecesAreNotSaysHowManyAreAndHoldsTheDrawingsPlace()
    {
        var first = new StageDrawing().Layer("Set").Box(1, "A", (1000, 200, 3000), (0, 0, 0)).Box(2, "B", (500, 4000, 250), (2000, -7000, 100)).Read();
        var whole = StageDrawing.Whole("sf_old", DrawingPlan.Against(first, Project.CreateDefault("Empty")).Layers[0]);
        var move = new StageMove(Mat3d.Identity, new Vec3d(7, 0, -1));
        var project = move.Apply(StageDrawing.Holding(whole with { Drawing = whole.Drawing! with { Uuid = DrawingBytes.Id(500) } }));
        var plan = DrawingPlan.Against(new StageDrawing().Layer("Set").Box(1, "A", (1000, 200, 3000), (0, 0, 0)).Read(), project);
        Assert.Equal("on the stage from venue.mvr, and its layer is not in this drawing, which has 1 of its 2 pieces", Assert.Single(plan.Gone).Words);
        Assert.Equal(("", DrawnState.InLayer), (plan.Before, plan.Rows[0].State));
        Assert.Equal(new Vec3d(7, 0, -1), plan.Frame.T);
    }

    [Fact]
    public void APieceThatCannotBeReadIsNotOfferedAndTheRestIs()
    {
        var plan = DrawingPlan.Against(new StageDrawing().Layer("Set").Shape(1, "Bad", new ZipBytes("bad.3ds", [1, 2, 3, 4, 5, 6, 7, 8]), (0, 0, 0)).Box(2, "Good", (1000, 1000, 1000), (0, 0, 0)).Read(), Project.CreateDefault("Empty"));
        Assert.Equal(["Good New", "Bad NotOffered"], plan.Rows.Select(r => $"{r.Row.Name} {r.State}"));
        Assert.StartsWith("not offered: 'bad.3ds' cannot be taken", plan.Rows[1].Words, StringComparison.Ordinal);
        Assert.Equal((1, 1), (plan.Layers[0].Rows.Length, plan.Layers[0].NotOffered));
    }
}
