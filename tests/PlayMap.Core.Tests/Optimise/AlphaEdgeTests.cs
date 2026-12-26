using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Optimise;

/// <summary>The colour given to clear texels: worked by hand on small pictures, then held to the rule written the plain way over seeded
/// ones of every awkward size. No alpha and no drawn texel ever moves.</summary>
public sealed class AlphaEdgeTests
{
    private static byte[] Clear(int width, int height, byte r = 0, byte g = 0, byte b = 0)
    {
        var p = new byte[width * height * 4];
        for (var i = 0; i < p.Length; i += 4)
            (p[i], p[i + 1], p[i + 2]) = (r, g, b);
        return p;
    }

    private static void Set(byte[] p, int width, int x, int y, byte r, byte g, byte b, byte a)
    {
        var i = (y * width + x) * 4;
        (p[i], p[i + 1], p[i + 2], p[i + 3]) = (r, g, b, a);
    }

    private static (byte, byte, byte, byte) At(byte[] p, int width, int x, int y)
    {
        var i = (y * width + x) * 4;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static byte[] Filled(byte[] picture, int width, int height)
    {
        var p = (byte[])picture.Clone();
        new AlphaEdge().Fill(p, width, height);
        return p;
    }

    /// <summary>The rule, written the plain way.</summary>
    private static byte[] ByTheRule(byte[] p, int width, int height)
    {
        var filled = (byte[])p.Clone();
        double[]? Mean(int bx, int by)
        {
            double r = 0, g = 0, b = 0, w = 0;
            for (var y = by * 4; y < Math.Min(height, by * 4 + 4); y++)
            {
                for (var x = bx * 4; x < Math.Min(width, bx * 4 + 4); x++)
                {
                    var (tr, tg, tb, ta) = At(p, width, x, y);
                    (r, g, b, w) = (r + tr * ta, g + tg * ta, b + tb * ta, w + ta);
                }
            }
            return w == 0 ? null : [Whole(r / w), Whole(g / w), Whole(b / w)];
        }
        static double Whole(double v) => Math.Floor(v + 0.5);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (At(p, width, x, y).Item4 != 0)
                    continue;
                var (bx, by) = (x / 4, y / 4);
                var colour = Mean(bx, by);
                if (colour is null)
                {
                    var round = new List<double[]>();
                    for (var ny = by - 1; ny <= by + 1; ny++)
                    {
                        for (var nx = bx - 1; nx <= bx + 1; nx++)
                        {
                            if (nx >= 0 && ny >= 0 && nx * 4 < width && ny * 4 < height && Mean(nx, ny) is { } m)
                                round.Add(m);
                        }
                    }
                    if (round.Count > 0)
                        colour = [.. Enumerable.Range(0, 3).Select(c => Whole(round.Average(m => m[c])))];
                }
                if (colour is not null)
                    Set(filled, width, x, y, (byte)colour[0], (byte)colour[1], (byte)colour[2], 0);
            }
        }
        return filled;
    }

    [Fact]
    public void AClearTexelTakesItsBlocksDrawnColourByTheWeightOfItsAlpha()
    {
        // 200 at full alpha and 80 at a fifth of it: (200·255 + 80·51) / 306 = 180, where a plain mean says 140.
        var p = Clear(4, 4);
        Set(p, 4, 0, 0, 200, 10, 0, 255);
        Set(p, 4, 3, 3, 80, 70, 0, 51);
        var f = Filled(p, 4, 4);
        Assert.Equal((180, 20, 0, 0), At(f, 4, 1, 0));
        Assert.Equal((180, 20, 0, 0), At(f, 4, 2, 3));
        // What is drawn, however faintly, is as it was.
        Assert.Equal((200, 10, 0, 255), At(f, 4, 0, 0));
        Assert.Equal((80, 70, 0, 51), At(f, 4, 3, 3));
    }

    [Fact]
    public void ABlockWithNothingDrawnTakesWhatIsDrawnRoundItAndNoFurther()
    {
        // Seven blocks by seven, one texel drawn in the middle one: the ring round it is coloured, corners too, and nothing past it.
        const int side = 28;
        var p = Clear(side, side, 9, 9, 9);
        Set(p, side, 13, 14, 60, 120, 240, 128);
        var f = Filled(p, side, side);
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                if ((x, y) == (13, 14))
                    continue;
                var near = Math.Abs(x / 4 - 3) <= 1 && Math.Abs(y / 4 - 3) <= 1;
                Assert.Equal(near ? (60, 120, 240, 0) : (9, 9, 9, 0), At(f, side, x, y));
            }
        }
        // Between two drawn blocks: the mean of the two means, whatever each one's weight.
        var q = Clear(12, 4);
        Set(q, 12, 0, 0, 100, 0, 0, 255);
        Set(q, 12, 11, 3, 200, 0, 0, 1);
        Assert.Equal((150, 0, 0, 0), At(Filled(q, 12, 4), 12, 5, 2));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 9)]
    [InlineData(5, 3)]
    [InlineData(6, 5)]
    [InlineData(7, 8)]
    [InlineData(17, 13)]
    [InlineData(64, 40)]
    [InlineData(541, 303)]
    public void OverSeededPicturesTheRuleHoldsAndNoAlphaOrDrawnTexelMoves(int width, int height)
    {
        var random = new Pcg32(20_261_224, (ulong)(width * 1000 + height));
        for (var round = 0; round < (width > 500 ? 1 : 40); round++)
        {
            var p = new byte[width * height * 4];
            for (var i = 0; i < p.Length; i++)
                p[i] = (byte)random.NextUInt();
            // Islands of what is drawn in a clear picture: whole blocks clear, blocks part clear, faint texels and full ones.
            var density = round % 4;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var island = ((x / 6 + y / 5 * 3 + round) % 7) <= density;
                    var a = !island || random.NextUInt() % 3 == 0 ? 0 : random.NextUInt() % 4 == 0 ? 255 : 1 + random.NextUInt() % 254;
                    p[(y * width + x) * 4 + 3] = (byte)a;
                }
            }
            var f = Filled(p, width, height);
            for (var i = 0; i < p.Length; i += 4)
            {
                Assert.Equal(p[i + 3], f[i + 3]);
                if (p[i + 3] != 0)
                    Assert.Equal((p[i], p[i + 1], p[i + 2]), (f[i], f[i + 1], f[i + 2]));
            }
            Assert.True(ByTheRule(p, width, height).AsSpan().SequenceEqual(f), $"{width}×{height}, picture {round}");
            Assert.Equal(f, Filled(p, width, height));
        }
    }

    [Fact]
    public void TheLastRowAndColumnOfAPictureThatIsNoWholeNumberOfBlocksAreFilledToo()
    {
        var p = Clear(9, 9);
        Set(p, 9, 7, 7, 40, 50, 60, 255);
        var f = Filled(p, 9, 9);
        // The corner's block is one texel, the last column's and row's blocks one wide and one high: all beside the drawn one.
        Assert.Equal((40, 50, 60, 0), At(f, 9, 8, 8));
        Assert.Equal((40, 50, 60, 0), At(f, 9, 8, 0));
        Assert.Equal((40, 50, 60, 0), At(f, 9, 0, 8));
        // And the last ones hold what is drawn as any other does.
        var q = Clear(5, 5);
        Set(q, 5, 4, 4, 1, 2, 3, 255);
        Assert.Equal((1, 2, 3, 0), At(Filled(q, 5, 5), 5, 0, 0));
    }

    [Fact]
    public void APictureWithNothingDrawnAndOneWithNoClearTexelStayAsTheyAre()
    {
        var clear = Clear(23, 11, 7, 8, 9);
        Assert.Equal(clear, Filled(clear, 23, 11));
        Assert.Equal((false, false), AlphaEdge.Look(clear));
        var opaque = Clear(23, 11, 7, 8, 9);
        for (var i = 3; i < opaque.Length; i += 4)
            opaque[i] = 255;
        Assert.Equal(opaque, Filled(opaque, 23, 11));
        Assert.Equal((true, true), AlphaEdge.Look(opaque));
        // One texel a level short of opaque is not an opaque picture, wherever it is; one level of alpha is something drawn.
        opaque[^1] = 254;
        Assert.Equal((false, true), AlphaEdge.Look(opaque));
        clear[3] = 1;
        Assert.Equal((false, true), AlphaEdge.Look(clear));
    }

    [Fact]
    public void ASecondPictureOfASizeAllocatesNothing()
    {
        var edge = new AlphaEdge();
        var p = Clear(320, 180);
        Set(p, 320, 100, 90, 200, 100, 50, 200);
        var first = (byte[])p.Clone();
        edge.Fill(first, 320, 180);
        var second = (byte[])p.Clone();
        var before = GC.GetAllocatedBytesForCurrentThread();
        edge.Fill(second, 320, 180);
        AlphaEdge.Look(second);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(first, second);
        // A smaller one uses the same buffer: nothing of the larger one is left in what it is given.
        var small = Clear(8, 4);
        Set(small, 8, 0, 0, 10, 20, 30, 255);
        edge.Fill(small, 8, 4);
        Assert.Equal((10, 20, 30, 0), At(small, 8, 7, 3));
    }

    [Fact]
    public void ASizeThatIsNotThePicturesIsRefused()
    {
        Assert.Throws<ArgumentException>(() => new AlphaEdge().Fill(new byte[64], 4, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AlphaEdge().Fill([], 0, 0));
        Assert.Throws<ArgumentException>(() => AlphaEdge.Look(new byte[7]));
    }
}
