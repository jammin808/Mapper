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

    [Fact]
    public void ADrawingTakenInLiveInTheSteadOfOneFromTheSameTemplateKeepsItsOwnZero()
    {
        // The draft moves a drawing that was taken away live, and the one that came there shares its layer and nothing else.
        var layer = StageDrawing.LayerId(1);
        var start = Bare().WithStage(st => st with { Drawings = [Record("a.mvr", layer, "a1")] });
        var hall = WithAnother(Bare()).WithStage(st => st with { Drawings = [Record("hall.mvr", layer, DrawingBytes.Id(77))] });
        var draft = SiteOrigin(start, Drafted);
        var landed = Land(start, draft, hall, "drawings");
        Assert.Equal([("a.mvr", draft.Stage.Drawings!.Value[0].Zero), ("hall.mvr", Transform3.Identity)], landed.Stage.Drawings!.Value.Select(z => (z.File, z.Zero)));
        Assert.Equal(hall.Stage.Surfaces, landed.Stage.Surfaces);
    }

    [Theory]
    [InlineData("venue v2.mvr", "venue.mvr", "b1")] // by the name its file had
    [InlineData("venue v2.mvr", "", "a1")] // by all that it was known by
    public void ADrawingWhoseFileWasRenamedLiveSinceIsStillOneRecord(string file, string before, string uuid)
    {
        var layer = StageDrawing.LayerId(1);
        var start = Bare().WithStage(st => st with { Drawings = [Record("venue.mvr", layer, "a1")] });
        var live = start.WithStage(st => st with { Drawings = [Record(file, layer, "c1", uuid) with { Files = before.Length > 0 ? [before] : [] }] });
        var draft = SiteOrigin(start, Drafted);
        var landed = Assert.Single(Land(start, draft, live, "drawings").Stage.Drawings!.Value);
        Assert.Equal((file, draft.Stage.Drawings!.Value[0].Zero), (landed.File, landed.Zero));
    }

    private static Transform3 At(double x) => Transform3.Identity with { Position = new Vec3d(x, 0, 0) };

    /// <summary>The project once its drawing's zero stands at <paramref name="x"/> and its record, whose file is called
    /// <paramref name="file"/> by now, has more identifiers than it can keep: the first piece is not among them.</summary>
    private static Project Unnamed(double x, string file = "venue.mvr") => Here().WithStage(st => new StageMove(Mat3d.Identity, new Vec3d(x, 0, 0)).Apply(st) with
    {
        Drawings = [new DrawingZero(file, At(x)) { Uuids = [StageDrawing.LayerId(1), st.Surfaces[1].Drawing!.Uuid] }],
    });

    /// <summary>The project once a drawing that shares its file's name with the first was taken in too.</summary>
    private static Project WithNamesake(Project p) => p.WithStage(st => st with
    {
        Surfaces = st.Surfaces.Add(StageDrawing.Surface("sf_new", "New", DrawingBytes.Id(88), Venue().Rows[0].Facts!)),
        Drawings = [.. st.Drawings ?? [], Record("venue.mvr", StageDrawing.LayerId(9), DrawingBytes.Id(88))],
    });

    private static Vec3d ZeroOf(Surface s) => s.Drawing!.Placed.Position - Mat3d.FromRotationVector(s.Drawing.Placed.Rotation) * s.Drawing.Drawn;

    private static void Remembers(DrawingZero zero, Project p, string id) => Assert.True(Vec3d.Distance(zero.Zero.Position, ZeroOf(p.Stage.Surfaces.Single(s => s.Id == id))) < 1e-9, $"{id} is of a zero at {ZeroOf(p.Stage.Surfaces.Single(s => s.Id == id))}, and its record's is at {zero.Zero.Position}");

    [Fact]
    public void APieceThatNoRecordNamesIsNotFollowedToANamesakesZero()
    {
        var start = Unnamed(-30);
        var draft = Renamed(start);
        var landed = Land(start, draft, WithNamesake(start));
        Assert.Equal(draft.Stage.Surfaces[0], landed.Stage.Surfaces[0]);
    }

    [Fact]
    public void ACopyThatNoRecordNamesFollowsItsOwnDrawingAndNotTheNamesake()
    {
        var start = Unnamed(-30);
        var landed = Land(start, SiteOrigin(start, Drafted), WithNamesake(Copied(start)), "drawings");
        var (own, namesake) = (landed.Stage.Drawings!.Value[0], landed.Stage.Drawings.Value[1]);
        Remembers(own, landed, "sf_1");
        Remembers(own, landed, "sf_copy");
        Remembers(namesake, landed, "sf_new");
    }

    [Fact]
    public void ACopyThatNoRecordNamesFollowsItsDrawingWhoseFileWasRenamedSince()
    {
        var start = Unnamed(-30, "venue v2.mvr");
        var landed = Land(start, SiteOrigin(start, Drafted), Copied(start));
        Remembers(Assert.Single(landed.Stage.Drawings!.Value), landed, "sf_copy");
    }

    [Fact]
    public void ACopyThatNoRecordNamesIsOfTheDrawingWhoseFileHadItsNameBefore()
    {
        // The other drawing's zero is the same one, and the draft knows nothing of it.
        var start = Unnamed(0, "venue v2.mvr").WithStage(st => st with { Drawings = [st.Drawings!.Value[0] with { Files = ["venue v1.mvr", "venue.mvr"] }] });
        var landed = Land(start, SiteOrigin(start, Drafted), WithAnother(Copied(start)), "drawings");
        Remembers(landed.Stage.Drawings!.Value[0], landed, "sf_copy");
        Remembers(landed.Stage.Drawings.Value[1], landed, "sf_hall");
    }

    [Fact]
    public void APieceThatEitherOfTwoNamesakesCanBeTheDrawingOfRemembersWhatItDid()
    {
        // Both zeros are the stage's, and only one moves: which is the copy's cannot be told.
        var start = Unnamed(0);
        var live = WithNamesake(Copied(start));
        var landed = Land(start, SiteOrigin(start, Drafted), live, "drawings");
        Assert.Equal(live.Stage.Surfaces.Single(s => s.Id == "sf_copy"), landed.Stage.Surfaces.Single(s => s.Id == "sf_copy"));
        Remembers(landed.Stage.Drawings!.Value[1], landed, "sf_new");
        // Where both move alike it follows them.
        var both = WithNamesake(start);
        landed = Land(both, SiteOrigin(both, Drafted), Copied(both));
        Remembers(landed.Stage.Drawings!.Value[0], landed, "sf_copy");
    }

    [Fact]
    public void ARecordThatAnotherHoldsTheWholeOfIsStillItsOwn()
    {
        var start = Bare().WithStage(st => st with { Drawings = [Record("a", "l") with { Zero = At(7) }, Record("b", "l", "b1")] });
        var landed = Land(start, SiteOrigin(start, Drafted), start).Stage.Drawings!.Value;
        Assert.Equal(SiteOrigin(start, Drafted).Stage.Drawings!.Value.Select(z => (z.File, z.Zero)), landed.Select(z => (z.File, z.Zero)));
    }
}
