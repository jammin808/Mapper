using System.Globalization;
using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Show;
using PlayMap.Core.Site;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>Whose a surface is: a layer's identifier may be a template's, so it alone makes no two drawings one, and every version of one
/// drawing is known, whatever its files are called and however many pieces of it are here.</summary>
public sealed class DrawingTemplateTests
{
    private static string Name(int id) => "P" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>A layer of the template with a drawing's own objects in it.</summary>
    private static StageDrawing Boxes(StageDrawing into, params int[] ids) =>
        ids.Aggregate(into, (d, id) => d.Box(id, Name(id), (1000 + id, 200, 500), (3000 * id, 0, 0)));

    private static StageDrawing Of(params int[] ids) => Boxes(new StageDrawing().Layer("Set"), ids);

    private static DrawingProposal HallB => Of(51, 52).Read("hall-b.mvr");

    private static Project Empty => Project.CreateDefault("Drawn");

    /// <summary>The project once a line took something of a drawing in, as an accept leaves it.</summary>
    private static Project Take(Project into, DrawingProposal of, params string[] what)
    {
        var plan = DrawingPlan.Against(of, into);
        var take = DrawingTake.Of(plan, what, out var why);
        Assert.True(take is not null, why);
        return into.WithStage(st => st with
        {
            Surfaces = [.. st.Surfaces, .. take.Pieces.Select(p => Placed(plan, p, of.File))],
            Drawings = plan.Keep(st.Drawings, take.Pieces),
        });
    }

    private static Surface Placed(DrawingPlan plan, TakenPiece piece, string file)
    {
        var s = StageDrawing.Surface("sf_" + piece.Name, piece.Name, piece.Uuid, piece.Facts, file, piece.IsLayer ? [.. piece.Rows.Select(r => r.Uuid)] : []);
        var at = plan.PlaceOf(piece.Facts.Pivot);
        return s with { Transform = at, Drawing = s.Drawing! with { Placed = at } };
    }

    /// <summary>The line's words for the pieces of a drawing by their numbers.</summary>
    private static string[] Rows(DrawingProposal of, params int[] ids) =>
        ["ROWS", .. ids.Select(id => of.Rows.Single(r => r.Name == Name(id)).Number.ToString(CultureInfo.InvariantCulture))];

    private static string[] GoneOf(DrawingProposal drawing, Project project) => [.. DrawingPlan.Against(drawing, project).Gone.Select(g => g.Name)];

    [Fact]
    public void TwoHallsDrawnFromOneTemplateMissNothingOfEachOther()
    {
        var hallA = Of(1, 2, 3, 4, 5, 6, 7).Read("hall-a.mvr");
        var project = Take(Empty, hallA, Rows(hallA, 1, 2, 3, 4, 5));
        project = Take(project, HallB, Rows(HallB, 51, 52));

        var plan = DrawingPlan.Against(HallB, project);
        Assert.Empty(plan.Gone);
        Assert.DoesNotContain("not in this drawing", plan.Words, StringComparison.Ordinal);
        Assert.Equal((0, 2), (plan.CountOf(DrawnState.Gone), plan.CountOf(DrawnState.Here)));
        Assert.Empty(GoneOf(hallA, project));

        // Each has a record of its own, which names none of the other's pieces.
        Assert.Equal(["hall-a.mvr", "hall-b.mvr"], project.Stage.Drawings!.Value.Select(d => d.File));
        Assert.DoesNotContain(DrawingBytes.Id(1), project.Stage.Drawings.Value[1].Uuids);
        Assert.Contains(DrawingBytes.Id(1), project.Stage.Drawings.Value[0].Uuids);

        // A later version of either misses its own and nothing of the other's, whatever it is called.
        Assert.Equal(["P1"], GoneOf(Of(2, 3, 4, 5).Read("hall-a v2.mvr"), project));
        Assert.Equal(["P51"], GoneOf(Of(52).Read("hall-b v2.mvr"), project));
    }

    /// <summary>What was taken whole is known by its layer's identifier, which is the template's.</summary>
    [Fact]
    public void ALayerOfTheTemplateTakenWholeJoinsNoTwoDrawings()
    {
        var hallA = Boxes(Of(1, 2).Layer("Loose"), 3).Read("hall-a.mvr");
        var project = Take(Take(Empty, hallA, "LAYER", "1"), hallA, Rows(hallA, 3));
        Assert.Empty(GoneOf(HallB, project));
        project = Take(project, HallB, Rows(HallB, 51, 52));
        Assert.Empty(GoneOf(HallB, project));
        Assert.Equal(2, project.Stage.Drawings!.Value.Length);
        // What went into it still says whose it is.
        Assert.Equal(["P3"], GoneOf(Of(1, 2).Read("hall-a v2.mvr"), project));

        // Taken in the other order it says the same.
        project = Take(Take(Take(Empty, HallB, Rows(HallB, 51, 52)), hallA, Rows(hallA, 3)), hallA, Rows(hallA, 1));
        Assert.Empty(GoneOf(HallB, project));
        Assert.Equal(["P1", "P3"], GoneOf(Boxes(Of(2).Layer("Loose"), 4).Read("hall-a.mvr"), Take(project, hallA, Rows(hallA, 2))).Order(StringComparer.Ordinal));
    }

    /// <summary>With the last of both deleted, what each stage's record says is still its own drawing's.</summary>
    [Fact]
    public void EachDrawingOfATemplateStandsByItsOwnZero()
    {
        var hallA = Of(1, 2).Read("hall-a.mvr");
        var project = Take(Take(Empty, hallA, "LAYER", "1"), HallB, Rows(HallB, 51));
        static DrawingZero At(DrawingZero d, double x) => d with { Zero = d.Zero with { Position = new Vec3d(x, 0, 0) } };
        project = project.WithStage(st => st with { Surfaces = [], Drawings = [At(st.Drawings!.Value[0], 7), At(st.Drawings.Value[1], 40)] });
        double X(DrawingProposal of) => DrawingPlan.Against(of, project).PlaceOf(Vec3d.Zero).Position.X;
        Assert.Equal((7, 40), (X(hallA), X(HallB)));

        // Taken from again, a drawing's record is the newest, and the other's is as it was.
        project = Take(project, hallA, "LAYER", "1").WithStage(st => st with { Surfaces = [] });
        Assert.Equal([("hall-b.mvr", 40.0), ("hall-a.mvr", 7.0)], project.Stage.Drawings!.Value.Select(d => (d.File, d.Zero.Position.X)));
        Assert.Equal((7, 40), (X(hallA), X(HallB)));
    }

    private static readonly SiteFrame Site = new("LOCAL", "", new Vec3d(100, 200, 5), 0, 1, 0);

    private static Project OnSite => Empty.WithStage(st => st with { Site = Site });

    /// <summary>The project once its site's origin stands 30 m further east, so everything on the stage 30 m to the west.</summary>
    private static Project East(Project p)
    {
        var to = Site with { Origin = new Vec3d(130, 200, 5) };
        return StageMove.Between(Site, to).Apply(p).WithStage(st => st with { Site = to });
    }

    private static (string File, double X)[] Zeros(Project p) => [.. p.Stage.Drawings!.Value.Select(d => (d.File, d.Zero.Position.X)).OrderBy(d => d.File, StringComparer.Ordinal)];

    /// <summary>Hall A's zero 30 m to the west and hall B's where it was, and either drawing read again agrees with its own.</summary>
    private static void StandApart(Project landed, DrawingProposal hallA, DrawingProposal hallB)
    {
        Assert.Equal([("hall-a.mvr", -30.0), ("hall-b.mvr", 0.0)], Zeros(landed));
        foreach (var project in new[] { landed, landed.WithStage(st => st with { Surfaces = [] }) })
        {
            foreach (var (of, x) in new[] { (hallA, -30.0), (hallB, 0.0) })
            {
                var plan = DrawingPlan.Against(of, project);
                Assert.Equal(("", x, 0), (plan.FrameFault, plan.PlaceOf(Vec3d.Zero).Position.X, plan.CountOf(DrawnState.ByHand)));
            }
        }
    }

    /// <summary>A SITE ORIGIN staged in a blind draft, and forced over what was taken in live since.</summary>
    [Fact]
    public void ADraftMovesTheZeroOfTheHallItKnewWhenThatWasTakenAsWholeLayers()
    {
        var hallA = Boxes(Of(1, 2).Layer("Loose"), 3).Read("hall-a.mvr");
        var hallB = Boxes(Of(51).Layer("Loose"), 52).Read("hall-b.mvr");
        var start = Take(Take(OnSite, hallA, "ALL"), hallB, Rows(hallB, 51));
        var later = Boxes(Of(1, 2, 8, 9, 10).Layer("Loose"), 3).Read("hall-a.mvr");
        var patch = ProjectDiff.Between(start, East(start), 1);
        var landed = patch.ApplyTo(Take(start, later, Rows(later, 8, 9, 10)));
        Assert.Equal([("hall-a.mvr", -30.0), ("hall-b.mvr", -30.0)], Zeros(landed));
        foreach (var of in new[] { later, hallB })
            Assert.Equal(("", -30.0), (DrawingPlan.Against(of, landed) is var plan ? plan.FrameFault : "", plan.PlaceOf(Vec3d.Zero).Position.X));
    }

    [Fact]
    public void AHallTakenInLiveInTheSteadOfAnotherTakenAsWholeLayersKeepsItsZero()
    {
        var hallA = Boxes(Of(1, 2).Layer("Loose"), 3).Read("hall-a.mvr");
        var hallB = Boxes(Of(51).Layer("Loose"), 52).Read("hall-b.mvr");
        var start = Take(OnSite, hallA, "ALL");
        var landed = ProjectDiff.Between(start, East(start), 1).ApplyTo(Take(OnSite, hallB, Rows(hallB, 51)));
        // The draft moved surfaces that were taken away live: a forced commit brings them back.
        Assert.Equal(["P51", "Loose", "Set"], landed.Stage.Surfaces.Select(s => s.Name).OrderByDescending(n => n[0] == 'P').ThenBy(n => n, StringComparer.Ordinal));
        StandApart(landed, hallA, hallB);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(70)] // more layers than a record has room for
    public void EachHallKeepsItsZeroHoweverManyLayersTheTemplateHas(int layers)
    {
        DrawingProposal Hall(string file, int id)
        {
            var drawing = Of(id);
            for (var i = 2; i <= layers; i++)
                drawing.Layer(string.Create(CultureInfo.InvariantCulture, $"L{i}"));
            return drawing.Read(file);
        }
        var (hallA, hallB) = (Hall("hall-a.mvr", 1), Hall("hall-b.mvr", 51));
        var start = Take(OnSite, hallA, Rows(hallA, 1));
        StandApart(ProjectDiff.Between(start, East(start), 1).ApplyTo(Take(start, hallB, Rows(hallB, 51))), hallA, hallB);
        // The one that the draft knew was undone live.
        StandApart(ProjectDiff.Between(start, East(start), 1).ApplyTo(Take(OnSite, hallB, Rows(hallB, 51))), hallA, hallB);
    }

    /// <summary>A layer of the template taken whole from the one says nothing of where the other stands, once that has a record of its own.</summary>
    [Fact]
    public void AHallIsPutByItsOwnPiecesAndNotByALayerTakenWholeFromAnother()
    {
        var hallA = Of(1, 2).Read("hall-a.mvr");
        var start = Take(OnSite, hallA, "LAYER", "1");
        // Until something of it is taken in, the other's layer is all there is to put it by.
        Assert.Equal(-30, DrawingPlan.Against(HallB, East(start)).PlaceOf(Vec3d.Zero).Position.X);
        StandApart(ProjectDiff.Between(start, East(start), 1).ApplyTo(Take(start, HallB, Rows(HallB, 51))), hallA, HallB);
    }

    [Fact]
    public void ALayerTakenWholeThatALaterVersionLeftOutIsGoneWhateverTheFilesWereCalled()
    {
        var first = Boxes(Of(1, 2).Layer("Riser"), 3).Read("venue-1.mvr");
        var second = Boxes(Of(1, 2).Layer("Riser"), 3, 4).Read("venue-2.mvr");
        var project = Take(Take(Empty, first, "LAYER", "1"), second, Rows(second, 4));
        Assert.Single(project.Stage.Drawings!.Value);
        // Its layer is another, and P4 is still there.
        using var stream = new MemoryStream(Boxes(new StageDrawing().Layer("Riser"), 4).Bytes(StageDrawing.LayerId(9)));
        Assert.Equal(["Set"], GoneOf(DrawingProposal.Read(stream, "venue-3.mvr"), project));
    }

    /// <summary>More pieces than a record names: the oldest of them are followed as the newest are.</summary>
    [Fact]
    public void WhatIsGoneIsSaidHoweverManyPiecesAreHere()
    {
        var all = Enumerable.Range(1, 3 * DrawingZero.MostUuids).ToArray();
        var (first, second) = (Of(all).Read("venue-1.mvr"), Of(all).Read("venue-2.mvr"));
        var project = Take(Empty, first, Rows(first, 1, 2));
        for (var i = 0; i < 3; i++)
            project = Take(project, second, Rows(second, [.. all.Skip(2 + i * 60).Take(60)]));
        Assert.Single(project.Stage.Drawings!.Value);
        Assert.Equal(["P1", "P2"], GoneOf(Of(all[2..]).Read("venue-3.mvr"), project));
        Assert.Empty(GoneOf(second, project));
    }
    /// <summary>A name is kept while something on the stage came from it, and so many of them at most.</summary>
    [Fact]
    public void ADrawingIsKnownByTheNamesOfWhatIsHere()
    {
        static string File(int n) => string.Create(CultureInfo.InvariantCulture, $"venue-{n}.mvr");
        var all = Enumerable.Range(1, DrawingZero.MostFiles + 6).ToArray();
        var project = Empty;
        foreach (var n in all)
        {
            var version = Of(all).Read(File(n));
            project = Take(project, version, Rows(version, n));
        }
        // The newest is the record's own, and the oldest have made way.
        var kept = Assert.Single(project.Stage.Drawings!.Value);
        Assert.Equal((File(all[^1]), DrawingZero.MostFiles), (kept.File, kept.Files.Length));
        Assert.Equal((File(6), File(all[^2])), (kept.Files[0], kept.Files[^1]));
        Assert.Equal(["P6"], GoneOf(Of([.. all.Except([1, 6])]).Read("venue.mvr"), project));

        var text = ProjectJson.Serialize(project);
        Assert.Equal<string>([.. kept.Files], [.. Assert.Single(ProjectJson.Deserialize(text).Stage.Drawings!.Value).Files]);
        Assert.False((kept with { Files = [.. kept.Files, "one more.mvr"] }).IsWhole);

        // Nothing of the first ones is here any more; one of them is taken in again under the name it had.
        project = project.WithStage(st => st with { Surfaces = st.Surfaces[60..] });
        var again = Of(all).Read(File(30));
        kept = Assert.Single(Take(project, again, Rows(again, 30)).Stage.Drawings!.Value);
        Assert.Equal((File(30), 10), (kept.File, kept.Files.Length));
        Assert.Equal(all[60..].Select(File), kept.Files);
    }
}
