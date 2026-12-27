using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Engine.Tests.Facade;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>What a surface remembers of its drawing, through the wire: SITE ORIGIN moves it with the surface, and UNDO gives back what a
/// move or a removal took.</summary>
public sealed class DrawnFromTests
{
    [Fact]
    public async Task AMoveCarriesWhereADrawingPutASurfaceAndUndoAndARemoveGiveItBack()
    {
        var at = Transform3.Identity with { Position = new Vec3d(1, 0, -2), Rotation = new Vec3d(0, 0.3, 0) };
        var drawing = new DrawnFrom("0f0e0d0c-0b0a-4908-8706-050403020100", "venue.mvr", 2, new Vec3d(4, 2, 0), 8, Vec3d.Zero, new Vec3d(1, 0, -2), at);
        var p = Project.CreateDefault("Drawn");
        p = p with
        {
            Stage = p.Stage with
            {
                Meshes = [new MeshAsset("ms_drawn1", "Wall", MeshOrigin.Primitive, "", "", "plane", ParamSet.Empty, 4, 2)],
                Surfaces = [new Surface("sf_drawn1", "Wall", "ms_drawn1", at, [], SurfaceContent.Empty, 1, [], true, false, "#FFFFFF", []) { Drawing = drawing }],
            },
        };
        await using var rig = new SiteRig(p);
        await rig.Ok("SITE ORIGIN 512340 5401230 110 CRS EPSG:25832");
        var before = rig.Engine.Store.Project;
        Assert.Equal(drawing, before.Stage.Surfaces[0].Drawing);

        await rig.Ok("SITE ORIGIN 512360.5 5401221.25 108 ROTATE 15");

        var after = rig.Engine.Store.Project;
        var moved = after.Stage.Surfaces[0].Drawing!;
        foreach (var corner in new[] { Vec3d.Zero, new Vec3d(1, 2, 3) })
            Assert.True((after.Stage.Site.ToGrid(moved.Placed.Apply(corner)) - before.Stage.Site.ToGrid(at.Apply(corner))).Length < 1e-9);
        // No hand has moved it, so it still stands where the drawing put it.
        Assert.Equal(after.Stage.Surfaces[0].Transform, moved.Placed);
        Assert.Equal(drawing.Drawn, moved.Drawn);
        await rig.Ok("UNDO");
        Assert.Equal(drawing, rig.Engine.Store.Project.Stage.Surfaces[0].Drawing);

        await rig.Ok("REMOVE sf_drawn1");
        Assert.Empty(rig.Engine.Store.Project.Stage.Surfaces);
        await rig.Ok("UNDO");
        Assert.Equal(drawing, rig.Engine.Store.Project.Stage.Surfaces[0].Drawing);
    }
}
