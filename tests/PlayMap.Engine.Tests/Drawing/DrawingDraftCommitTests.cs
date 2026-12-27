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
}
