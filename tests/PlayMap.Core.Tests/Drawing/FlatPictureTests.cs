using PlayMap.Core.Geometry;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>A picture laid flat on a finely curved piece: the rectangle it fills is the least one, found in a few walks of the piece's
/// outline, and a cancel is heard on the way.</summary>
public sealed class FlatPictureTests
{
    /// <summary>A convex outline, counter-clockwise: points of an ellipse in the order of their angles, the whole of it turned.</summary>
    private static Vec2d[] Outline(double[] angles, double wide, double high, double turn)
    {
        var (s, c) = Math.SinCos(turn);
        return [.. angles.Order().Select(a => new Vec2d(wide * Math.Cos(a), high * Math.Sin(a))).Select(p => new Vec2d(p.X * c - p.Y * s, p.X * s + p.Y * c))];
    }

    private static double Area(Vec2d[] outline, double angle)
    {
        var (s, c) = Math.SinCos(angle);
        var (along, across) = (outline.Select(p => p.X * c + p.Y * s).ToArray(), outline.Select(p => p.Y * c - p.X * s).ToArray());
        return (along.Max() - along.Min()) * (across.Max() - across.Min());
    }

    [Fact]
    public void TheLeastRectangleIsTheLeastOfEveryEdges()
    {
        var rng = new Pcg32(3, 5);
        for (var k = 0; k < 500; k++)
        {
            var outline = Outline([.. Enumerable.Range(0, (int)rng.Range(3.0, 40.0)).Select(_ => rng.Range(0, Math.Tau))], rng.Range(0.1, 10), rng.Range(0.1, 10), rng.Range(0, Math.Tau));
            var least = Enumerable.Range(0, outline.Length).Select(i => outline[(i + 1) % outline.Length] - outline[i]).Min(e => Area(outline, Math.Atan2(e.Y, e.X)));
            Assert.Equal(least, Area(outline, UvMapping.LeastRectangle(outline)), 9);
            // A closed shape's front and back lie on each other but for rounding, and the edge between the two runs any way.
            Vec2d[] twice = [.. outline.SelectMany(p => new[] { p, p + new Vec2d(rng.Range(-1e-15, 1e-15), rng.Range(-1e-15, 1e-15)) })];
            Assert.Equal(least, Area(outline, UvMapping.LeastRectangle(twice)), 6);
        }
        Assert.Equal(0.0, UvMapping.LeastRectangle([new Vec2d(0, 0), new Vec2d(2, 0), new Vec2d(2, 1), new Vec2d(0, 1)]));
        Assert.Equal(0.0, UvMapping.LeastRectangle([]));
        Assert.Equal(Math.PI / 4, UvMapping.LeastRectangle([new Vec2d(0, 0), new Vec2d(1, 1)]), 12);
    }

    [Fact]
    public void AFineRoundOutlineCostsAFewWalksOfIt()
    {
        // Two hundred thousand points: a walk of them all for each edge is forty thousand million steps.
        const int n = 200_000;
        var round = Outline([.. Enumerable.Range(0, n).Select(i => Math.Tau * i / n)], 10, 9, 0.3);
        using var late = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Assert.Equal(360, Area(round, UvMapping.LeastRectangle(round, late.Token)), 3);
    }

    [Fact]
    public void ACancelIsHeardWhereThePictureIsLaid()
    {
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        var sheet = Primitives.Plane(2, 1, 3, 3);
        Assert.Equal(sheet.TriangleCount, UvMapping.Planar(sheet).Mesh.TriangleCount);
        Assert.ThrowsAny<OperationCanceledException>(() => UvMapping.Planar(sheet, ct: stopped.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => UvMapping.LeastRectangle([new Vec2d(0, 0), new Vec2d(1, 0), new Vec2d(0, 1)], stopped.Token));
    }
}
