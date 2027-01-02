using System.Diagnostics;
using System.Numerics;
using PlayMap.Core.Geometry;
using PlayMap.Core.Numerics;
using PlayMap.Core.Tests.Calibration;

namespace PlayMap.Core.Tests.Facade;

/// <summary>Quadric edge-collapse decimation: a flat grid collapses to its boundary's worth with no deviation; a relief facade meets
/// its budget with the measured deviation reported and independently re-measured (vertices both ways and the result's face centres,
/// brute force); a triangle soup decimates like its indexed mesh and a budget not met is said; the
/// boundary and UV seams keep every vertex where it was; no face turns over.</summary>
public sealed class DecimatorTests
{
    /// <summary>A cols × rows grid over w × h metres at z = depth(x, y), UVs continuous unless a seam column is asked for.</summary>
    internal static MeshData Grid(int cols, int rows, double w, double h, Func<double, double, double> depth, int seamColumn = -1)
    {
        var pos = new List<float>();
        var uv = new List<float>();
        var idx = new List<uint>();
        var index = new Dictionary<(int, int, int), uint>();
        uint V(int c, int r, int side)
        {
            var key = (c, r, c == seamColumn ? side : 0);
            if (index.TryGetValue(key, out var v))
                return v;
            v = (uint)(pos.Count / 3);
            index[key] = v;
            double x = c * w / (cols - 1), y = r * h / (rows - 1);
            pos.AddRange([(float)x, (float)y, (float)depth(x, y)]);
            uv.AddRange([(float)(c / (cols - 1.0) + (c == seamColumn && side == 1 ? 0.5 : 0)), (float)(r / (rows - 1.0))]);
            return v;
        }
        for (var r = 0; r + 1 < rows; r++)
            for (var c = 0; c + 1 < cols; c++)
            {
                // The cell's left side is the seam column's right copy, its right side the seam's left copy.
                uint a = V(c, r, 1), b = V(c + 1, r, 0), d = V(c, r + 1, 1), e = V(c + 1, r + 1, 0);
                idx.AddRange([a, b, e, a, e, d]);
            }
        return new MeshData([.. pos], [], [.. uv], [.. idx]);
    }

    private static double BruteDistance(Vec3d p, MeshData m)
    {
        var best = double.PositiveInfinity;
        for (var t = 0; t < m.TriangleCount; t++)
        {
            var (a, b, c) = m.Triangle(t);
            best = Math.Min(best, (MeshDistance.ClosestOnTriangle(p, m.Position(a), m.Position(b), m.Position(c)) - p).Length);
        }
        return best;
    }

    [Fact]
    public void AFlatGridCollapsesWithNoDeviation()
    {
        var grid = Grid(41, 21, 40, 20, (_, _) => 0);
        var d = MeshDecimator.Decimate(grid, 200, 0.005);
        Assert.True(d.TrianglesAfter <= 400, $"{d.TrianglesAfter}");
        Assert.True(d.DeviationM <= MeshDecimator.DeviationSlackM + 1e-9, $"{d.DeviationM}");
        Assert.False(d.StoppedAtError);
    }

    [Fact]
    public void AReliefFacadeMeetsItsBudgetWithinTheReportedDeviation()
    {
        static double Relief(double x, double y) => (x % 8 < 1.5 ? 1.0 : 0) + 0.3 * Math.Sin(y * 0.4) + 0.2 * Math.Sin(x * 0.3) + (y > 17 ? 0.6 : 0);
        var grid = Grid(161, 81, 40, 20, Relief);
        var d = MeshDecimator.Decimate(grid, 5000, 0.05);
        Assert.True(d.TrianglesAfter <= 5000, d.Words);
        Assert.True(d.DeviationM > 0 && d.DeviationM <= 0.05 * 3, d.Words);
        var rng = new Pcg32(4, 4);
        var worst = 0.0;
        for (var k = 0; k < 300; k++)
        {
            worst = Math.Max(worst, BruteDistance(grid.Position(rng.NextInt(grid.VertexCount)), d.Mesh));
            worst = Math.Max(worst, BruteDistance(d.Mesh.Position(rng.NextInt(d.Mesh.VertexCount)), grid));
            var (a, b, c) = d.Mesh.Triangle(rng.NextInt(d.Mesh.TriangleCount));
            worst = Math.Max(worst, BruteDistance((d.Mesh.Position(a) + d.Mesh.Position(b) + d.Mesh.Position(c)) / 3, grid));
        }
        Assert.True(worst <= d.DeviationM + 1e-9, $"measured {worst} against the reported {d.DeviationM}");
        // No face turned over: every face still faces +z (the grid's winding).
        for (var t = 0; t < d.Mesh.TriangleCount; t++)
        {
            var (a, b, c) = d.Mesh.Triangle(t);
            Assert.True(Vec3d.Cross(d.Mesh.Position(b) - d.Mesh.Position(a), d.Mesh.Position(c) - d.Mesh.Position(a)).Z > 0);
        }
    }

    [Fact]
    public void BoundariesAndUvSeamsAreNotMoved()
    {
        var grid = Grid(61, 31, 30, 15, (x, y) => 0.2 * Math.Sin(x) * Math.Cos(y), seamColumn: 30);
        var d = MeshDecimator.Decimate(grid, 1500, 1.0);
        var kept = new HashSet<(float, float, float, float, float)>();
        for (var v = 0; v < d.Mesh.VertexCount; v++)
            kept.Add((d.Mesh.Positions[v * 3], d.Mesh.Positions[v * 3 + 1], d.Mesh.Positions[v * 3 + 2], d.Mesh.Uvs[v * 2], d.Mesh.Uvs[v * 2 + 1]));
        for (var v = 0; v < grid.VertexCount; v++)
        {
            var x = grid.Positions[v * 3];
            var y = grid.Positions[v * 3 + 1];
            var boundary = x == 0 || y == 0 || Math.Abs(x - 30) < 1e-4 || Math.Abs(y - 15) < 1e-4 || Math.Abs(x - 15) < 1e-4;
            if (boundary)
                Assert.Contains((x, y, grid.Positions[v * 3 + 2], grid.Uvs[v * 2], grid.Uvs[v * 2 + 1]), kept);
        }
        Assert.True(d.TrianglesAfter < grid.TriangleCount / 2, d.Words);
    }

    [Fact]
    public void ATriangleSoupDecimatesLikeItsIndexedMesh()
    {
        var grid = Grid(41, 21, 40, 20, (_, _) => 0);
        // Every triangle with its own three vertices, attributes equal at each position: one surface, not 1 600 seams.
        var pos = new List<float>();
        var uv = new List<float>();
        for (var t = 0; t < grid.TriangleCount; t++)
        {
            var (a, b, c) = grid.Triangle(t);
            foreach (var v in new[] { a, b, c })
            {
                pos.AddRange(grid.Positions.AsSpan(v * 3, 3).ToArray());
                uv.AddRange(grid.Uvs.AsSpan(v * 2, 2).ToArray());
            }
        }
        var soup = new MeshData([.. pos], [], [.. uv], [.. Enumerable.Range(0, pos.Count / 3).Select(i => (uint)i)]);
        var d = MeshDecimator.Decimate(soup, 200, 0.005);
        Assert.True(d.TrianglesAfter <= 400, d.Words);
        var stuck = MeshDecimator.Decimate(Grid(41, 21, 40, 20, (_, _) => 0, seamColumn: 20), 10, 0.005);
        Assert.Contains("short of the 10 budget", stuck.Words, StringComparison.Ordinal);
    }

    /// <summary>Closed upright columns, ten to a row, of straight sides in rings, their two caps fans about a centre or, without one,
    /// about a corner.</summary>
    private static MeshData Column(double radius, double height, int sides, int rings, double flute = 0, bool centre = true, int count = 1)
    {
        var pos = new List<float>();
        var idx = new List<uint>();
        for (var n = 0; n < count; n++)
        {
            var at = pos.Count / 3;
            double x = n % 10 * 4 * radius, z = n / 10 * 4 * radius;
            for (var y = 0; y <= rings; y++)
                for (var s = 0; s < sides; s++)
                {
                    var (sin, cos) = Math.SinCos(2 * Math.PI * s / sides);
                    var r = radius + flute * Math.Cos(48 * Math.PI * s / sides);
                    pos.AddRange([(float)(x + r * cos), (float)(height * y / rings), (float)(z + r * sin)]);
                }
            uint V(int y, int s) => (uint)(at + y * sides + s % sides);
            for (var y = 0; y < rings; y++)
                for (var s = 0; s < sides; s++)
                    idx.AddRange([V(y, s), V(y + 1, s), V(y + 1, s + 1), V(y, s), V(y + 1, s + 1), V(y, s + 1)]);
            if (centre)
            {
                var hub = (uint)(pos.Count / 3);
                pos.AddRange([(float)x, 0, (float)z, (float)x, (float)height, (float)z]);
                for (var s = 0; s < sides; s++)
                    idx.AddRange([hub, V(0, s), V(0, s + 1), hub + 1, V(rings, s + 1), V(rings, s)]);
            }
            else
            {
                for (var s = 1; s + 1 < sides; s++)
                    idx.AddRange([V(0, 0), V(0, s), V(0, s + 1), V(rings, 0), V(rings, s + 1), V(rings, s)]);
            }
        }
        return new MeshData([.. pos], [], [], [.. idx]);
    }

    [Theory]
    [InlineData(12, 0.4, 6, 200, 60, 0)]
    [InlineData(16, 0.4, 6, 256, 40, 0)]
    [InlineData(100, 0.024, 3, 24, 50, 0)]
    [InlineData(12, 0.4, 6, 360, 40, 0.02)]
    public void ColumnsAndPipesThatLoseNothingAreMeasuredToHaveLostNothing(int count, double radius, double height, int sides, int rings, double flute)
    {
        // At two fifths of their triangles only rings are gone, and straight parts are the same without them. What is left is slivers up to
        // as long as the part, where a point's own corners are metres away and a search looks at hundreds of faces.
        var parts = Column(radius, height, sides, rings, flute, count: count);
        var budget = parts.TriangleCount * 2 / 5;
        var d = MeshDecimator.Decimate(parts, budget, 0.005);
        Assert.True(d.TrianglesAfter <= budget, d.Words);
        Assert.True(d.DeviationMeasured && d.DeviationM <= 2 * MeshDecimator.DeviationSlackM, d.Words);
        Assert.EndsWith(" triangles, deviation 0.01 mm", d.Words, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(360, true, 1000)]
    [InlineData(257, true, 1000)]
    [InlineData(720, true, 1200)]
    [InlineData(256, false, 1000)]
    public void ARoundPartsCapsAreThinnedHoweverManySidesItHas(int sides, bool centre, int budget)
    {
        // Every vertex but the caps' centres lies on a large fan's rim, and the rim is thinned as any edge.
        var parts = Column(0.4, 6, sides, 1, centre: centre, count: 4);
        var d = MeshDecimator.Decimate(parts, budget, 0.005);
        Assert.True(d.TrianglesAfter <= budget, d.Words);
        Assert.True(d.DeviationMeasured && d.DeviationM <= 0.005, d.Words);
        // Still closed: every edge has its two faces.
        var edges = Enumerable.Range(0, d.Mesh.Indices.Length).Select(i => (A: d.Mesh.Indices[i], B: d.Mesh.Indices[i % 3 == 2 ? i - 2 : i + 1]));
        Assert.All(edges.CountBy(e => (Math.Min(e.A, e.B), Math.Max(e.A, e.B))), e => Assert.Equal(2, e.Value));
    }

    [Fact]
    public void AFanLeftForItsSizeIsNamed()
    {
        // The rim's normals differ at every point, so it is a seam and only the hub's size is left to say.
        var fan = Column(1, 1, 400, 1);
        var soup = new MeshData([.. fan.Indices.SelectMany(i => fan.Positions.AsSpan((int)i * 3, 3).ToArray())], [],
            [.. Enumerable.Range(0, fan.Indices.Length).SelectMany(i => new float[] { i, 0 })], [.. Enumerable.Range(0, fan.Indices.Length).Select(i => (uint)i)]);
        Assert.Contains("(short of the 10 budget: the rest hold boundaries, seams or edges no collapse may take, or meet at a vertex of more than 256 faces, 2 in all)",
            MeshDecimator.Decimate(soup, 10, 0.005).Words, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AVertexOfManyThousandFacesCostsNoSquare()
    {
        // Two poles, each joined to every point of a rim: whatever walks a pole's faces at each of its edges, or searches them for each
        // point of the rim, costs their square. The rim is thinned without either.
        const int Rim = 60_000;
        var pos = new float[(Rim + 2) * 3];
        pos[2] = 0.001f;
        var idx = new uint[Rim * 6];
        for (var i = 0; i < Rim; i++)
        {
            var (y, x) = Math.SinCos(2 * Math.PI * i / Rim);
            pos[(i + 2) * 3] = (float)(100 * x);
            pos[(i + 2) * 3 + 1] = (float)(100 * y);
            uint a = (uint)i + 2, b = (uint)((i + 1) % Rim) + 2;
            new uint[] { 0, a, b, 1, b, a }.CopyTo(idx, i * 6);
        }
        var d = await Within(new MeshData(pos, [], [], idx), 4000);
        Assert.True(d.TrianglesAfter <= 4000, d.Words);
        Assert.True(d.DeviationMeasured && d.DeviationM <= 0.005, d.Words);
    }

    /// <summary>Flat discs, each a rim of so many points about poles that all join every one of them.</summary>
    private static MeshData Discs(int count, int rim, int poles, bool poleFirst, Func<int, (double Angle, double Radius)> at)
    {
        var pos = new List<float>();
        var idx = new List<uint>();
        for (var n = 0; n < count; n++)
        {
            var first = (uint)(pos.Count / 3);
            var (pole, edge) = poleFirst ? (first, first + (uint)poles) : (first + (uint)rim, first);
            var places = Enumerable.Range(0, rim).Select(i =>
            {
                var (angle, radius) = at(i);
                return ((float)(n * 3 + radius * Math.Cos(angle)), (float)(radius * Math.Sin(angle)), 0f);
            }).ToList();
            places.InsertRange(poleFirst ? 0 : rim, Enumerable.Range(0, poles).Select(p => (n * 3f, 0f, 1e-4f * (p + 1))));
            foreach (var (x, y, z) in places)
                pos.AddRange([x, y, z]);
            for (var i = 0u; i < rim; i++)
                for (var p = 0u; p < poles; p++)
                {
                    uint a = edge + i, b = edge + (i + 1) % (uint)rim;
                    idx.AddRange(p % 2 == 0 ? [pole + p, a, b] : [pole + p, b, a]);
                }
        }
        return new MeshData([.. pos], [], [], [.. idx]);
    }

    [Fact]
    public void AVertexOfTooManyFacesToGoIsPassedOverUnwalked()
    {
        // Four poles to a rim: no edge of the rim has two faces, so nothing may go, and every pole is asked at each of its edges. As many
        // triangles and edges either way; poles of more than 256 faces are passed over at once, so the others are when they cost no more.
        const int Triangles = 2_400_000;
        TimeSpan Cost(int rim)
        {
            var discs = Discs(Triangles / 4 / rim, rim, 4, poleFirst: false, i => (2 * Math.PI * i / rim, 1));
            var from = Stopwatch.GetTimestamp();
            Assert.Equal(Triangles, MeshDecimator.Decimate(discs, 1000, 0.005).TrianglesAfter);
            return Stopwatch.GetElapsedTime(from);
        }
        // One turn of three is enough: what else the machine does may fall on one of the two, and a walk falls on the 250 in every turn.
        var turns = new List<string>();
        while (turns.Count < 3)
        {
            var (few, many) = (Cost(250), Cost(300));
            if (few < 2 * many)
                return;
            turns.Add($"{few.TotalSeconds:0.0} s against {many.TotalSeconds:0.0} s");
        }
        Assert.Fail(string.Join(", ", turns));
    }

    [Fact]
    public async Task AVertexOfManyThousandFacesIsNotWalkedForEachItLoses()
    {
        // Rim points strewn over the disc: its edges and the poles' are of all lengths, so a pole is asked again after each face it loses.
        const int Rim = 200_000;
        var strewn = new Pcg32(11, 11);
        var d = await Within(Discs(1, Rim, 2, poleFirst: true, _ => (strewn.Range(0, 2 * Math.PI), strewn.Range(0.1, 1.0))), 1000);
        Assert.True(d.TrianglesAfter < Rim, d.Words);
    }

    [Fact]
    public async Task FacesNoCollapseMovedAreNotSearchedFor()
    {
        // The same small sheet 5 000 times over: no edge has two faces, so nothing moves, and any search meets every copy.
        var sheet = Grid(6, 6, 1, 1, (x, y) => 0.01 * x * y);
        var d = await Within(new MeshData(sheet.Positions, [], [], [.. Enumerable.Repeat(sheet.Indices, 5000).SelectMany(i => i)]), 1000);
        Assert.Equal((250_000, MeshDecimator.DeviationSlackM), (d.TrianglesAfter, d.DeviationM));
    }

    [Fact]
    public async Task SliversThatLieThroughEachOtherAreNotAllSearchedForEachPoint()
    {
        // Rough strips 2 m by 10 mm, each turned another way about one point: every sliver's box is near every point.
        var strip = Grid(3, 101, 2, 0.01, (x, y) => 5e-5 * Math.Sin(x * 7919 + y * 1e9));
        var random = new Pcg32(3, 3);
        var pos = new List<float>();
        var idx = new List<uint>();
        for (var i = 0; i < 50; i++)
        {
            var turn = Quaternion.Normalize(new(random.NextInt(2001) - 1000, random.NextInt(2001) - 1000, random.NextInt(2001) - 1000, 1));
            idx.AddRange(strip.Indices.Select(v => v + (uint)(pos.Count / 3)));
            for (var v = 0; v < strip.VertexCount; v++)
            {
                var p = Vector3.Transform(new((float)strip.Position(v).X - 1, (float)strip.Position(v).Y, (float)strip.Position(v).Z), turn);
                pos.AddRange([p.X, p.Y, p.Z]);
            }
        }
        var d = await Within(new MeshData([.. pos], [], [], [.. idx]), 1000);
        // Each point is met on its own strip, so what is said is what the strip is from its remains.
        Assert.True(d.DeviationMeasured && d.DeviationM < 0.0002, d.Words);
        Assert.DoesNotContain("beyond", d.Words, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeviationNotMeasuredToItsEndIsSaidToBeABound()
    {
        // Forty square tubes of 400 rings amid 30 000 slivers 4 m long that all pass through the same half metre. The tubes thin to faces
        // as long as they are, their middles far from any corner, and to search for one is to look at the slivers.
        var random = new Pcg32(5, 5);
        float Some() => random.NextInt(20_001) / 10_000f - 1;
        Vector3 Within(float size) => new Vector3(Some(), Some(), Some()) * size;
        var pos = new List<float>();
        var idx = new List<uint>();
        for (var i = 0; i < 30_000; i++)
        {
            var (at, along) = (Within(0.2f), 2 * Vector3.Normalize(Within(1)));
            foreach (var p in new[] { at + along, at - along, at - along + Within(0.001f) })
            {
                idx.Add((uint)(pos.Count / 3));
                pos.AddRange([p.X, p.Y, p.Z]);
            }
        }
        var tube = Column(0.007, 0.4, 4, 400);
        for (var i = 0; i < 40; i++)
        {
            var at = Within(0.2f) - new Vector3(0, 0.2f, 0);
            idx.AddRange(tube.Indices.Select(v => v + (uint)(pos.Count / 3)));
            for (var v = 0; v < tube.Positions.Length; v += 3)
                pos.AddRange([tube.Positions[v] + at.X, tube.Positions[v + 1] + at.Y, tube.Positions[v + 2] + at.Z]);
        }
        var d = await DecimatorTests.Within(new MeshData([.. pos], [], [], [.. idx]), 30_640);
        // A straight tube loses nothing: what is said past that is a bound, as long as a face, and never a deviation past the limit.
        Assert.False(d.DeviationMeasured);
        Assert.InRange(d.DeviationM, 0.005, 0.4);
        Assert.Contains(" triangles, deviation not measured to its end: no more than ", d.Words, StringComparison.Ordinal);
        Assert.DoesNotContain("beyond", d.Words, StringComparison.Ordinal);
    }

    /// <summary>Decimates in a second or two, or fails; a run over its time is stopped, not left to the tests after it.</summary>
    private static async Task<DecimationResult> Within(MeshData mesh, int budget)
    {
        using var stop = new CancellationTokenSource();
        var run = Task.Run(() => MeshDecimator.Decimate(mesh, budget, 0.005, ct: stop.Token));
        try
        {
            return await run.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    [Fact]
    public void AMeshWithinItsBudgetIsKept()
    {
        var grid = Grid(5, 5, 4, 4, (_, _) => 0);
        var d = MeshDecimator.Decimate(grid, 100, 0.005);
        Assert.Same(grid, d.Mesh);
        Assert.Equal(0, d.DeviationM);
    }
}

/// <summary>What a decimation holds in memory while it works.</summary>
[Collection(TimedSolves.Name)]
public sealed class DecimatorMemoryTests
{
    /// <summary>What a decimation holds while it works is a few large arrays, whatever the mesh's size. A collection that meets an object
    /// for each vertex stops the whole process while it copies them (a quarter of a second for ten million triangles), and every frame
    /// with it. Small objects are counted by the bytes that outlive a collection on the small-object heap, asked for from a report of the
    /// collapses' progress. The heap is the whole process's, so this runs with no test beside it.</summary>
    [Fact]
    public void ADecimationHoldsNoObjectForEachVertex()
    {
        const int Side = 701;
        var mesh = DecimatorTests.Grid(Side, Side, 7, 7, (x, y) => 0.01 * Math.Sin(x * 3) * Math.Cos(y * 5));
        var before = LiveSmallObjects();
        long during = -1;
        var result = MeshDecimator.Decimate(mesh, mesh.TriangleCount / 2, 10, progress: new Told(() =>
        {
            if (during < 0)
                during = LiveSmallObjects();
        }));
        Assert.InRange(result.Mesh.TriangleCount, 1, mesh.TriangleCount / 2);
        Assert.True(during >= 0, "the collapses never said how far they were");
        Assert.True(during - before < 20L * mesh.VertexCount,
            $"{(during - before) >> 20} MB of small objects came to be held while {mesh.VertexCount} vertices were thinned");
    }

    /// <summary>The bytes the small-object heap's generations hold after a collection of all of them.</summary>
    private static long LiveSmallObjects()
    {
        GC.Collect();
        long live = 0;
        foreach (var generation in GC.GetGCMemoryInfo(GCKind.FullBlocking).GenerationInfo[..3])
            live += generation.SizeAfterBytes - generation.FragmentationAfterBytes;
        return live;
    }

    private sealed class Told(Action told) : IProgress<double>
    {
        public void Report(double value) => told();
    }
}
