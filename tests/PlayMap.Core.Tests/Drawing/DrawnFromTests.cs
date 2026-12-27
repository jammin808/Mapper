using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>What a surface remembers of its drawing, when everything on the stage is moved together.</summary>
public sealed class DrawnFromTests
{
    [Fact]
    public void AStageMoveCarriesWhereADrawingPutASurfaceAndLeavesItsPlaceInTheDrawing()
    {
        var origin = new Vec3d(512_345.123, 5_401_234.567, 112.4);
        var from = new SiteFrame("EPSG:25832", "", origin, 0, 1, 0);
        var to = new SiteFrame("EPSG:25832", "", origin + new Vec3d(30, -12, 4), 20, 1, 0);
        var drawn = new DrawnFrom("0f0e0d0c-0b0a-4908-8706-050403020100", "venue.mvr", 12, new Vec3d(4, 2, 0.1), 16.8, new Vec3d(0.1, 0, 0),
            new Vec3d(3, 1, -7), Transform3.Identity with { Position = new Vec3d(3, 1, -7), Rotation = new Vec3d(0, 0.4, 0) });
        // A hand has moved the surface off the place the drawing gave it.
        var stood = Transform3.Identity with { Position = new Vec3d(3.42, 1, -7) };
        Surface Of(string id, DrawnFrom? drawing) => new(id, id, "ms_1", stood, [], SurfaceContent.Empty, 1, [], true, false, "#FFFFFF", []) { Drawing = drawing };
        var stage = Project.CreateDefault("Move").Stage with { Surfaces = [Of("sf_drawn", drawn), Of("sf_own", null)] };

        var after = StageMove.Between(from, to).Apply(stage);

        var d = after.Surfaces[0].Drawing!;
        foreach (var p in new[] { Vec3d.Zero, new Vec3d(1, 2, 3), new Vec3d(-4, 0.5, 2) })
        {
            Assert.True((to.ToGrid(d.Placed.Apply(p)) - from.ToGrid(drawn.Placed.Apply(p))).Length < 1e-9, $"{p}: {d.Placed.Apply(p)}");
            Assert.True((to.ToGrid(after.Surfaces[0].Transform.Apply(p)) - from.ToGrid(stood.Apply(p))).Length < 1e-9);
        }
        Assert.Equal(drawn, d with { Placed = drawn.Placed });
        Assert.Null(after.Surfaces[1].Drawing);
    }
}
