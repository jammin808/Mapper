using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;
using PlayMap.Engine.Tests.Wall;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>A SITE ORIGIN staged in a blind draft and the record of a drawing's zero: committed, discarded, undone and refused over what the
/// live side did meanwhile, the record stands where the pieces do.</summary>
public sealed class DrawingDraftCommitTests
{
    private static readonly SessionInfo Other = new("t2", "desk", "127.0.0.1", true, "Another desk", true);

    private static Stage Stage(SiteRig rig) => rig.Engine.Store.Project.Stage;

    /// <summary>Rows: 1 LED, 2 Back wall, 3 Riser.</summary>
    private static async Task Read(SiteRig rig)
    {
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(DrawingReadTests.Venue().Write(rig.File("venue.mvr"))), Other);
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(2));
        Assert.Equal("ready", rig.Engine.Drawing!.State);
    }

    private static async Task Accept(SiteRig rig, int row)
    {
        var had = Stage(rig).Surfaces.Length;
        await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ROWS {row}", Other);
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(2));
        Assert.Equal(had + 1, Stage(rig).Surfaces.Length);
    }

    private static async Task Lands(SiteRig rig)
    {
        rig.Clock.AdvanceMs(200);
        await WallRig.Until(() => rig.Engine.Snapshot.Draft is null, "the commit");
    }

    private static Vec3d Grid(SiteRig rig, Transform3 at) => Stage(rig).Site.ToGrid(at.Position);

    private static void Near(Vec3d expected, Vec3d got) => Assert.True(Vec3d.Distance(expected, got) < 1e-6, $"{got} is not {expected}");

    [Fact]
    public async Task ACommittedSiteOriginPutsWhatIsTakenInNextWhereItWouldHaveStood()
    {
        await using var rig = new SiteRig();
        await rig.Ok("SITE ORIGIN 100 200 5");
        await Read(rig);
        await Accept(rig, 1);
        var stood = Grid(rig, Stage(rig).Surfaces[^1].Transform);
        var zero = Grid(rig, Stage(rig).Drawings!.Value[0].Zero);

        await rig.Ok("BLIND ON");
        await rig.Ok("SITE ORIGIN 130 188 9 ROTATE 20");
        await rig.Ok("BLIND COMMIT");
        await Lands(rig);
        Assert.Equal(130, Stage(rig).Site.Origin.X);
        Near(zero, Grid(rig, Stage(rig).Drawings!.Value[0].Zero));

        await rig.Ok("REMOVE " + Stage(rig).Surfaces[^1].Id);
        await Accept(rig, 1);
        Near(stood, Grid(rig, Stage(rig).Surfaces[^1].Transform));
    }

    [Fact]
    public async Task ADiscardAndAnUndoLeaveTheRecordWithThePieces()
    {
        await using var rig = new SiteRig();
        await rig.Ok("SITE ORIGIN 100 200 5");
        await Read(rig);
        await Accept(rig, 1);
        var before = Stage(rig);

        await rig.Ok("BLIND ON");
        await rig.Ok("SITE ORIGIN 130 188 9 ROTATE 20");
        await rig.Ok("BLIND DISCARD");
        Assert.Same(before, Stage(rig));

        await rig.Ok("BLIND ON");
        await rig.Ok("SITE ORIGIN 130 188 9 ROTATE 20");
        await rig.Ok("BLIND COMMIT");
        await Lands(rig);
        Assert.NotEqual(before.Drawings, Stage(rig).Drawings);
        await rig.Ok("UNDO");
        Assert.Same(before, Stage(rig));
    }

    [Fact]
    public async Task ADrawingTakenInSinceTheDraftBeganIsAConflictAndAForcedCommitKeepsBothRecords()
    {
        await using var rig = new SiteRig();
        await rig.Ok("SITE ORIGIN 100 200 5");
        await Read(rig);
        await Accept(rig, 1);
        await rig.Ok("BLIND ON");
        await rig.Ok("SITE ORIGIN 130 188 9 ROTATE 20");
        await Accept(rig, 2);
        Assert.Contains("drawings' zeros", await rig.Refused("BLIND COMMIT"), StringComparison.Ordinal);
        await rig.Ok("BLIND COMMIT FORCE");
        await Lands(rig);
        var zero = Assert.Single(Stage(rig).Drawings!.Value).Zero;
        Assert.All(Stage(rig).Surfaces.Where(s => s.Drawing is not null), s => Near(zero.Apply(s.Drawing!.Drawn), s.Drawing.Placed.Position));
    }

    [Fact]
    public async Task TheFirstDrawingTakenInLiveSinceTheDraftBeganIsNoConflictAndStaysWhereItStandsOnTheStage()
    {
        await using var rig = new SiteRig();
        await rig.Ok("SITE ORIGIN 100 200 5");
        await rig.Ok("BLIND ON");
        await rig.Ok("SITE ORIGIN 130 188 9 ROTATE 20");
        await Read(rig);
        await Accept(rig, 1);
        var (piece, zeros) = (Stage(rig).Surfaces[^1], Stage(rig).Drawings!.Value);
        Assert.Contains("\"conflicts\":[]", await rig.Ok("BLIND DIFF"), StringComparison.Ordinal);

        await rig.Ok("BLIND COMMIT");
        await Lands(rig);
        Assert.Equal(130, Stage(rig).Site.Origin.X);
        Assert.Equal(piece, Stage(rig).Surfaces[^1]);
        Assert.Equal(zeros, Stage(rig).Drawings!.Value);
        Near(new Vec3d(130, 188, 9), Grid(rig, zeros[0].Zero));
    }

    private static DrawingFile Screens(int first)
    {
        var file = new DrawingFile().Layer("Set");
        for (var i = 0; i < 70; i++)
            file.Box(first + i, $"Box {i + 1}", (1000 + i * 10, 200, 1000), (i * 1500, 0, 0), screen: true);
        return file;
    }

    [Fact]
    public async Task ARenamedPieceThatNoRecordNamesKeepsItsOwnDrawingsZeroBesideANewerDrawingOfTheSameFileName()
    {
        await using var rig = new SiteRig();
        async Task Take(string path, string what)
        {
            await rig.Ok("DRAWING READ " + WireGrammar.Quote(path), Other);
            await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(2));
            if (what.Length > 0)
                await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} {what}", Other);
            await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(2));
        }
        // An export that gives new identifiers each time: the same file name, and none of the first one's pieces.
        Directory.CreateDirectory(rig.File("new"));
        var (first, second) = (Screens(1).Write(rig.File("venue.mvr")), Screens(1001).Write(rig.File("new/venue.mvr"), layers: 51));
        await rig.Ok("SITE ORIGIN 100 200 5");
        await Take(first, "SCREENS");
        await rig.Ok("SITE ORIGIN 130 200 5");
        var record = Assert.Single(Stage(rig).Drawings!.Value);
        var piece = Stage(rig).Surfaces.Last(s => s.Drawing is { } d && !record.Uuids.Contains(d.Uuid));

        await rig.Ok("BLIND ON");
        await rig.Ok($"SET {piece.Id} name Upstage");
        await Take(second, "ALL");
        Assert.Equal(["venue.mvr", "venue.mvr"], Stage(rig).Drawings!.Value.Select(z => z.File));
        Assert.NotEqual(Stage(rig).Drawings!.Value[0].Zero, Stage(rig).Drawings!.Value[1].Zero);
        await rig.Ok("BLIND COMMIT");
        await Lands(rig);

        var landed = Stage(rig).Surfaces.Single(s => s.Id == piece.Id);
        Assert.Equal("Upstage", landed.Name);
        Assert.Equal(piece.Drawing, landed.Drawing);
        await Take(first, "");
        var plan = DrawingPlan.Against(rig.Engine.Drawing!.Proposal!, rig.Engine.Store.Project);
        Assert.Equal("", plan.FrameFault);
        Assert.All(plan.Rows, r => Assert.Equal(DrawnState.Here, r.State));
    }
}
