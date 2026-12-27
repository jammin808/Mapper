using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Show;
using PlayMap.Core.Site;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>A blind draft and the record of where a drawing's zero stands: a SITE ORIGIN staged in one lands on both, and whatever happened on
/// the live side meanwhile, the record says the same place as the pieces it speaks of.</summary>
public sealed class DrawingDraftTests
{
    private static readonly SiteFrame Site = new("LOCAL", "", new Vec3d(100, 200, 5), 0, 1, 0);

    private static readonly SiteFrame Drafted = Site with { Origin = new Vec3d(130, 188, 9), RotationDeg = 20 };

    private static readonly SiteFrame Moved = Site with { Origin = new Vec3d(90, 210, 5), RotationDeg = 300 };

    private static DrawingProposal Venue() => new StageDrawing().Layer("Set")
        .Box(1, "Back wall", (10000, 200, 5000), (-5000, 3000, 0)).Box(2, "LED", (4000, 100, 2000), (-2000, 1000, 1000), screen: true).Read();

    private static DrawingZero Record(string file, params string[] uuids) => new(file, Transform3.Identity) { Uuids = [.. uuids] };

    /// <summary>The project two pieces of a drawing were taken into.</summary>
    private static Project Here()
    {
        var venue = Venue();
        return StageDrawing.Holding(venue, 1, 2).WithStage(st => st with { Site = Site, Drawings = [Record("venue.mvr", StageDrawing.LayerId(1), venue.Rows[0].Uuid, venue.Rows[1].Uuid)] });
    }

    private static Project Bare() => Here().WithStage(st => st with { Surfaces = [], Drawings = null });

    /// <summary>The project once another drawing's piece was taken in too.</summary>
    private static Project WithAnother(Project p) => p.WithStage(st => st with
    {
        Surfaces = st.Surfaces.Add(StageDrawing.Surface("sf_hall", "Hall", DrawingBytes.Id(77), Venue().Rows[0].Facts!, "hall.mvr")),
        Drawings = [.. st.Drawings ?? [], Record("hall.mvr", DrawingBytes.Id(77))],
    });

    private static Project SiteOrigin(Project p, SiteFrame to) => StageMove.Between(p.Stage.Site, to).Apply(p).WithStage(st => st with { Site = to });

    private static Project Renamed(Project p) => p.WithStage(st => st with { Surfaces = [st.Surfaces[0] with { Name = "Upstage" }, .. st.Surfaces[1..]] });

    /// <summary>The same drawing's piece once more, as a DUPLICATE makes it.</summary>
    private static Project Copied(Project p) => p.WithStage(st => st with { Surfaces = st.Surfaces.Add(st.Surfaces[0] with { Id = "sf_copy" }) });

    private static Project Land(Project start, Project draft, Project live, params string[] conflicts)
    {
        var patch = ProjectDiff.Between(start, draft, 1);
        var hits = patch.ConflictsWith(start, live);
        Assert.Equal(conflicts.Order(StringComparer.Ordinal), hits.Order(StringComparer.Ordinal));
        return patch.ApplyTo(live);
    }

    /// <summary>Every piece whose drawing has a record remembers the zero that the record says.</summary>
    private static void Agree(Project p, int records, int pieces)
    {
        var held = p.Stage.Drawings ?? [];
        Assert.Equal((records, pieces), (held.Length, p.Stage.Surfaces.Length));
        foreach (var s in p.Stage.Surfaces)
        {
            var d = s.Drawing!;
            var zero = held.Single(z => z.Uuids.Contains(d.Uuid)).Zero;
            Assert.True(Vec3d.Distance(zero.Apply(d.Drawn), d.Placed.Position) < 1e-9, $"{s.Id} is of a zero that puts it at {d.Placed.Position}, and the record puts it at {zero.Apply(d.Drawn)}");
            Assert.True(Vec3d.Distance(zero.Rotation, d.Placed.Rotation) < 1e-9, $"{s.Id} is turned by {d.Placed.Rotation}, and the record by {zero.Rotation}");
        }
    }

    [Fact]
    public void ASiteOriginStagedInADraftMovesTheRecordWithThePieces()
    {
        var start = Here();
        var draft = SiteOrigin(start, Drafted);
        var change = ProjectDiff.Between(start, draft, 1).Changes.Single(c => c.Id == "drawings");
        Assert.Equal(("drawings' zeros", ChangeOp.Changed), (change.Kind, change.Op));
        Assert.Contains("0.zero.position.x", change.Fields.Select(f => f.Field));

        var landed = Land(start, draft, start with { Name = "Renamed live" });
        Assert.Equal("Renamed live", landed.Name);
        Agree(landed, 1, 2);
        // What is taken in when the last piece is gone stands in the grid where it would have stood.
        var later = DrawingPlan.Against(Venue(), landed.WithStage(st => st with { Surfaces = [] }));
        foreach (var at in Venue().Rows.Select(r => r.Facts!.Pivot))
            Assert.True(Vec3d.Distance(Drafted.ToGrid(later.PlaceOf(at).Position), Site.ToGrid(at)) < 1e-6);
    }

    [Fact]
    public void ADraftThatLeavesTheRecordAloneSaysNothingOfItAndLeavesTheLiveOne()
    {
        var start = Here();
        var draft = start with { Name = "Drafted" };
        Assert.Equal(["name"], ProjectDiff.Between(start, draft, 1).Changes.Select(c => c.Id));
        var live = SiteOrigin(WithAnother(start), Moved);
        Assert.Same(live.Stage, Land(start, draft, live).Stage);
    }

    [Fact]
    public void ADrawingTakenInLiveSinceKeepsItsRecordBesideTheOneTheDraftMoved()
    {
        var start = Here();
        var draft = SiteOrigin(start, Drafted);
        var landed = Land(start, draft, WithAnother(start), "drawings");
        Assert.Equal(["venue.mvr", "hall.mvr"], landed.Stage.Drawings!.Value.Select(z => z.File));
        Agree(landed, 2, 3);
        Assert.Equal(Vec3d.Zero, landed.Stage.Drawings.Value[1].Zero.Position);
    }

    [Fact]
    public void TheFirstDrawingTakenInLiveSinceTheDraftBeganKeepsItsRecord() => Agree(Land(Bare(), SiteOrigin(Bare(), Drafted), WithAnother(Bare())), 1, 1);

    [Fact]
    public void MoreOfTheSameDrawingTakenInLiveSinceIsStillOneRecord()
    {
        var start = Here().WithStage(st => st with { Surfaces = [st.Surfaces[0]], Drawings = [Record("venue.mvr", StageDrawing.LayerId(1), st.Surfaces[0].Drawing!.Uuid)] });
        var landed = Land(start, SiteOrigin(start, Drafted), Here(), "drawings");
        Agree(landed, 1, 2);
        Assert.Equal(3, landed.Stage.Drawings!.Value[0].Uuids.Length);
    }

    [Fact]
    public void ATakingInUndoneLiveComesBackWithItsRecordWhenTheDraftIsForcedOverIt()
    {
        var start = Here();
        Agree(Land(start, SiteOrigin(start, Drafted), Bare(), "drawings", "sf_1", "sf_2"), 1, 2);
    }

    [Fact]
    public void ASiteOriginGivenLiveSinceIsFollowedByWhatTheDraftHasOfAPiece()
    {
        var start = Here();
        var landed = Land(start, Renamed(start), SiteOrigin(start, Moved), "sf_1");
        Agree(landed, 1, 2);
        Assert.Equal("Upstage", landed.Stage.Surfaces[0].Name);
        // A copy made in the draft is no conflict, and is of the same drawing.
        Agree(Land(start, Copied(start), SiteOrigin(start, Moved)), 1, 3);
    }

    [Fact]
    public void ASiteOriginStagedInADraftIsFollowedByACopyMadeLiveSince()
    {
        var start = Here();
        Agree(Land(start, SiteOrigin(start, Drafted), Copied(start)), 1, 3);
    }

    [Fact]
    public void OfTwoSiteOriginsTheForcedDraftsIsTheOneThatAllOfItSays()
    {
        var start = Here();
        var draft = SiteOrigin(start, Drafted);
        var landed = Land(start, draft, SiteOrigin(start, Moved), "drawings", "sf_1", "sf_2", "site");
        Agree(landed, 1, 2);
        Assert.Equal(draft.Stage.Drawings!.Value[0].Zero, landed.Stage.Drawings!.Value[0].Zero);
    }

    [Fact]
    public void OfRecordsThatShareALayerEachTakesTheDraftsOfItsOwn()
    {
        // Two drawings made from one template: one layer's identifier is in both.
        var layer = StageDrawing.LayerId(1);
        var start = Here().WithStage(st => st with { Surfaces = [], Drawings = [Record("a", layer, "a1", "a2") with { Zero = Transform3.Identity with { Position = new Vec3d(7, 0, 0) } }, Record("b", layer, "b1", "b2")] });
        var draft = SiteOrigin(start, Drafted);
        var live = start.WithStage(st => st with { Drawings = [st.Drawings!.Value[1], st.Drawings.Value[0] with { Uuids = [layer, "a1", "a2", "a3"] }] });
        var landed = Land(start, draft, live, "drawings").Stage.Drawings!.Value;
        Assert.Equal(["b", "a"], landed.Select(z => z.File));
        Assert.Equal([draft.Stage.Drawings!.Value[1].Zero, draft.Stage.Drawings.Value[0].Zero], landed.Select(z => z.Zero));
    }
}
