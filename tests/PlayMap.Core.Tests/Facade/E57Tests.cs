using PlayMap.Core.Geometry;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Facade;

/// <summary>The managed E57 reader against files from the test writer: two stations (ScaledInteger and Float, both with colour, one
/// structured on a row/column grid with invalid cells), each read back point for point within its scale with its pose applied; a
/// single flipped byte fails its page's CRC-32C with the page number in the words; Float single and an unknown codec.</summary>
public sealed class E57Tests
{
    private static (E57TestScan Structured, E57TestScan Loose) TwoStations()
    {
        var rng = new Pcg32(57, 1);
        const int Cols = 40, Rows = 25;
        var gridPts = new Vec3d[Cols * Rows];
        var cells = new (int, int)[Cols * Rows];
        var invalid = new bool[Cols * Rows];
        var colours = new int[Cols * Rows];
        for (var r = 0; r < Rows; r++)
            for (var c = 0; c < Cols; c++)
            {
                var i = r * Cols + c;
                gridPts[i] = new Vec3d(c * 0.05 - 1, 12.5 + 0.02 * Math.Sin(c * 0.3), r * 0.05 + 0.3 * Math.Cos(r * 0.2));
                cells[i] = (r, c);
                invalid[i] = (i % 37) == 5;
                colours[i] = (int)(rng.NextUInt() & 0xFFFFFF);
            }
        var structured = new E57TestScan("Station 1", gridPts)
        {
            Cells = cells, Invalid = invalid, Colours = colours, Storage = "scaled", Scale = 0.0005,
            Rotation = (Math.Cos(0.2), 0, 0, Math.Sin(0.2)), Translation = new Vec3d(512_345.123, 5_401_234.567, 112.4),
        };
        var loose = new Vec3d[1500];
        var looseColours = new int[loose.Length];
        for (var i = 0; i < loose.Length; i++)
        {
            loose[i] = new Vec3d(rng.Range(-20.0, 20.0), rng.Range(5.0, 30.0), rng.Range(0.0, 15.0));
            looseColours[i] = (int)(rng.NextUInt() & 0xFFFFFF);
        }
        var floatScan = new E57TestScan("Station 2", loose)
        {
            Colours = looseColours, Storage = "double", Rotation = (0.9, 0.1, -0.2, 0.3), Translation = new Vec3d(512_360, 5_401_250, 110),
            PerPacket = 211,
        };
        return (structured, floatScan);
    }

    private static Mat3d Rotation((double W, double X, double Y, double Z) q)
    {
        var n = Math.Sqrt(q.W * q.W + q.X * q.X + q.Y * q.Y + q.Z * q.Z);
        double w = q.W / n, x = q.X / n, y = q.Y / n, z = q.Z / n;
        return new Mat3d(
            1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
            2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
            2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y));
    }

    [Fact]
    public void TwoStationsReadBackPointForPointWithinTheirScale()
    {
        var (structured, loose) = TwoStations();
        var bytes = E57TestWriter.Write([structured, loose], "PROJCS[\"ETRS89 / UTM zone 32N\",AUTHORITY[\"EPSG\",\"25832\"]]");
        Assert.Equal(0, bytes.Length % 1024);
        var file = MeshIO.ReadE57(new MemoryStream(bytes));
        Assert.Equal(1, file.Major);
        Assert.Contains("25832", file.CoordinateMetadata, StringComparison.Ordinal);
        Assert.Equal(2, file.Scans.Count);

        var a = file.Scans[0];
        Assert.Equal("Station 1", a.Name);
        Assert.True(a.Structured);
        Assert.Equal(40, a.Points.GridWidth);
        Assert.Equal(25, a.Points.GridHeight);
        Assert.True(a.Points.HasColors);
        var ra = Rotation(structured.Rotation);
        var checkedA = 0;
        for (var i = 0; i < structured.Points.Length; i++)
        {
            var got = a.Points.Points[i];
            if (structured.Invalid![i])
            {
                Assert.False(PointCloud.IsValid(got));
                continue;
            }
            var want = ra * structured.Points[i] + structured.Translation;
            // Within the scale: half a step of rounding on each axis, turned.
            Assert.True((got - want).Length <= structured.Scale * 0.87 + 1e-9, $"{i}: {got} vs {want}");
            Assert.Equal(structured.Colours![i], a.Points.Colors[i]);
            checkedA++;
        }
        Assert.Equal(structured.Points.Length - structured.Invalid!.Count(x => x), checkedA);

        var b = file.Scans[1];
        Assert.False(b.Structured);
        Assert.Equal(loose.Points.Length, b.Points.Count);
        var rb = Rotation(loose.Rotation);
        for (var i = 0; i < loose.Points.Length; i++)
        {
            Assert.True((b.Points.Points[i] - (rb * loose.Points[i] + loose.Translation)).Length < 1e-8, $"{i}");
            Assert.Equal(loose.Colours![i], b.Points.Colors[i]);
        }
    }

    /// <summary>A station of a wall at y = 10 in cells of 2 cm, its scanner's rows and columns starting where it was cropped.</summary>
    private static E57TestScan Wall(string name, int rows, int columns, int row0 = 0, int column0 = 0) =>
        new(name, [.. Enumerable.Range(0, rows * columns).Select(i => new Vec3d(i % columns * 0.02, 10, i / columns * 0.02))])
        {
            Cells = [.. Enumerable.Range(0, rows * columns).Select(i => (row0 + i / columns, column0 + i % columns))],
            Invalid = [.. Enumerable.Range(0, rows * columns).Select(i => i == columns + 1)],
        };

    [Fact]
    public void AStationCroppedOutOfALargeGridCostsItsOwnWindow()
    {
        // Two stations of a scanner's 4 000 rows of 10 000 columns, each cropped to a far corner: 80 M cells if the grid began at nought.
        var bytes = E57TestWriter.Write([Wall("Station 1", 40, 50, 3960, 9950), Wall("Station 2", 40, 50, 10, 9950)]);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var file = MeshIO.ReadE57(new MemoryStream(bytes));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 16L * 1024 * 1024);
        Assert.Equal([(3960, 9950), (10, 9950)], file.Scans.Select(s => s.Origin));
        foreach (var points in file.Scans.Select(s => s.Points))
        {
            Assert.Equal((50, 40), (points.GridWidth, points.GridHeight));
            Assert.False(PointCloud.IsValid(points.Points[51]));
            Assert.True((points.Points[39 * 50 + 49] - new Vec3d(49 * 0.02, 10, 39 * 0.02)).Length < 1e-9);
        }
        // Meshed as the whole grid would be: the invalid cell takes four triangles, and a UV is a place on the scanner's own grid.
        var meshes = MeshIO.MeshE57(file, p => p, new ModelImportRules(10_000));
        Assert.Equal("", meshes.Words);
        Assert.All(meshes.Stations, m => Assert.Equal(2 * 39 * 49 - 4, m.TriangleCount));
        var uv = meshes.Stations[0].Uvs;
        Assert.Equal((9950.5f / 10_000, 3960.5f / 4000), (uv.Where((_, i) => i % 2 == 0).Min(), uv.Where((_, i) => i % 2 == 1).Min()));
    }

    [Fact]
    public void StationsPastTheTrianglesTakenAreMeshedFromFewerOfTheirPoints()
    {
        // The invalid cell of each takes four triangles of it.
        var file = MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([Wall("Station 1", 100, 200), Wall("Station 2", 10, 10), Wall("Station 3", 100, 200)])));
        const int Large = 2 * 99 * 199 - 4, Small = 2 * 81 - 4;
        var every = MeshIO.MeshE57(file, p => p, new ModelImportRules(2 * Large + Small));
        Assert.Equal([Large, Small, Large], every.Stations.Select(m => m.TriangleCount));
        Assert.Equal("", every.Words);

        var most = Large;
        var shared = MeshIO.MeshE57(file, p => p, new ModelImportRules(most));
        Assert.True(shared.Stations.Sum(m => m.TriangleCount) <= most);
        // The small station keeps every point, and the two alike are taken alike: every row and every second column, no more than it takes.
        Assert.Equal([2 * 99 * 99, Small, 2 * 99 * 99], shared.Stations.Select(m => m.TriangleCount));
        var (min, max) = shared.Stations[0].Bounds();
        Assert.True((max - min - new Vec3d(198 * 0.02, 0, 99 * 0.02)).Length < 1e-5, $"{max - min}");
        Assert.Equal((198.5f / 200, 99.5f / 100), (shared.Stations[0].Uvs.Where((_, i) => i % 2 == 0).Max(), shared.Stations[0].Uvs.Where((_, i) => i % 2 == 1).Max()));
        Assert.Equal("the stations' grids make up to 78,954 triangles, more than the 39,398 an import takes, so 2 of the 3 stations are meshed from one point in 2; "
            + "thin parts may be missing from that mesh, and the deviation is from it and not from the points left out; the cloud is thinned from every point", shared.Words);

        // However little is taken, the mesh is never past it.
        Assert.All(new[] { 1, 10, 200, 3000 }, few => Assert.True(MeshIO.MeshE57(file, p => p, new ModelImportRules(few)).Stations.Sum(m => m.TriangleCount) <= few));
    }

    /// <summary>A wall at 10 m, rough by a millimetre, with what is <paramref name="near"/> two metres before it.</summary>
    private static E57File Parts(int rows, int columns, Func<int, int, bool> near)
    {
        var rough = new Pcg32(9, 9);
        return MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([Wall("Station 1", rows, columns) with
        {
            Points = [.. Enumerable.Range(0, rows * columns).Select(i =>
                new Vec3d(i % columns * 0.02, (near(i / columns, i % columns) ? 8 : 10) + rough.Range(0.0, 0.001), i / columns * 0.02))],
            PerPacket = 2000,
        }])));
    }

    [Theory]
    [InlineData(610, 600, 3, 3)]
    [InlineData(4, 70_001, 3, 3)]
    [InlineData(4, 70_001, 4, 1)]
    public void WhatTheDepthLeavesOutOfAStationsMeshIsNotCountedAgainstIt(int rows, int columns, int near, int far)
    {
        // Posts, and gaps between them two metres deeper: the two cells in each post and gap that span the depth make nothing. The grid is
        // counted in pieces, of its rows and, where they are long, of its columns, which one of the posts' edges falls on.
        var file = Parts(rows, columns, (_, column) => column % (near + far) < near);
        var whole = Assert.Single(MeshIO.MeshE57(file, p => p).Stations).TriangleCount;
        var cells = 2 * (rows - 1) * (columns - 1);
        Assert.InRange((double)whole / cells, (near + far - 2.0) / (near + far) - 0.01, (near + far - 2.0) / (near + far) + 0.01);
        var every = MeshIO.MeshE57(file, p => p, new ModelImportRules(whole));
        Assert.Equal((whole, ""), (Assert.Single(every.Stations).TriangleCount, every.Words));
        var fewer = MeshIO.MeshE57(file, p => p, new ModelImportRules(whole - 1));
        Assert.InRange(Assert.Single(fewer.Stations).TriangleCount, whole / 3, whole - 1);
        Assert.Contains(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"make up to {cells - 4:N0} triangles"), fewer.Words, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, 15_000, 60)]
    [InlineData(false, 15_000, 60)]
    [InlineData(true, 10_000, 40)]
    [InlineData(false, 10_000, 40)]
    [InlineData(true, 5000, 24)]
    [InlineData(false, 5000, 24)]
    public void ThinPartsKeepThePointsAcrossThem(bool upright, int most, int along)
    {
        // Two points across: with every second of those left out a part is a line, and gone, though the wall about it then makes more
        // triangles than one point in three along the parts does, and comes under the lower two limits first.
        bool Near(int row, int column) => (upright ? column : row) % 12 is 1 or 2;
        var file = Parts(121, 121, Near);
        var mesh = Assert.Single(MeshIO.MeshE57(file, p => p, new ModelImportRules(most)).Stations);
        // Ten parts, each a strip of one cell by as many as the points taken along it make.
        Assert.Equal(10 * along * 2, Enumerable.Range(0, mesh.TriangleCount).Count(t => mesh.Position(mesh.Triangle(t).A).Y < 9));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThinPartsWithNothingBehindThemAreNotThinnedAway(bool upright)
    {
        // Thirty parts of two points and then two of no return, seven thousand triangles: across them one point in two makes none.
        var bars = Wall("Station 1", 121, 121) with { Invalid = [.. Enumerable.Range(0, 121 * 121).Select(i => (upright ? i % 121 : i / 121) % 4 is 0 or 3)] };
        var file = MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([bars])));
        Assert.Equal(30 * 40 * 2, Assert.Single(MeshIO.MeshE57(file, p => p, new ModelImportRules(3000)).Stations).TriangleCount);
    }

    [Theory]
    [InlineData(2, 1000, 700, 2 * 333)]
    [InlineData(1000, 2, 700, 2 * 333)]
    [InlineData(3, 1000, 600, 2 * 2 * 142)]
    [InlineData(1000, 3, 600, 2 * 2 * 142)]
    public void AStationOfFewRowsOrColumnsIsThinnedAlongThem(int rows, int columns, int most, int triangles)
    {
        var file = MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([Wall("Station 1", rows, columns) with { Invalid = null }])));
        var meshes = MeshIO.MeshE57(file, p => p, new ModelImportRules(most));
        Assert.Equal(triangles, Assert.Single(meshes.Stations).TriangleCount);
        Assert.Contains("the station is meshed from one point in ", meshes.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void AStationJustPastAWholeStepIsNotThinnedBeyondIt()
    {
        // A little over four times what is taken, and one row and column in two is under it by the row and the column left at the edge.
        var file = MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([Wall("Station 1", 40, 40) with { Invalid = null }])));
        Assert.Equal(2 * 19 * 19, Assert.Single(MeshIO.MeshE57(file, p => p, new ModelImportRules(2 * 19 * 19)).Stations).TriangleCount);
    }

    [Theory]
    [InlineData(900)]
    [InlineData(100)]
    [InlineData(30)]
    public void AStationInPiecesSmallerThanTheStepStillHasAMesh(int most)
    {
        // Two points in five have a return, so no run is as long as the step a fiftieth of the triangles asks for.
        var rng = new Pcg32(5, 7);
        var broken = Wall("Station 1", 240, 320) with { Invalid = [.. Enumerable.Range(0, 240 * 320).Select(_ => rng.Range(0.0, 1.0) > 0.4)] };
        var meshes = MeshIO.MeshE57(MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([broken]))), p => p, new ModelImportRules(most));
        Assert.InRange(Assert.Single(meshes.Stations).TriangleCount, most / 2, most);
        Assert.Contains("so the station is meshed from one point in ", meshes.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatAChanceStepMakesDoesNotEndTheSearchForAFinerOne()
    {
        // Patches of six rows by three columns: the first steps tried lose every one of them for sure but for what they happen to meet, and
        // finer ones keep far more under the share.
        var patches = Wall("Station 1", 55, 200) with { Invalid = [.. Enumerable.Range(0, 55 * 200).Select(i => i / 200 % 12 > 5 || i % 200 % 5 > 2)] };
        var meshes = MeshIO.MeshE57(MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([patches]))), p => p, new ModelImportRules(210));
        Assert.Equal(200, Assert.Single(meshes.Stations).TriangleCount);
        Assert.Contains("so the station is meshed from one point in 8; ", meshes.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void AStationThatEndsWithNoMeshIsSaidToHaveNone()
    {
        // Patches of two points by two with no return between them: one point in two makes no triangle anywhere, and one row in four
        // with one column in three meets some of them.
        var patches = Wall("Station 1", 40, 40) with { Invalid = [.. Enumerable.Range(0, 1600).Select(i => i / 40 % 4 > 1 || i % 40 % 4 > 1)] };
        var met = MeshIO.MeshE57(MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([patches]))), p => p, new ModelImportRules(100));
        Assert.Equal(54, Assert.Single(met.Stations).TriangleCount);
        Assert.Contains("so the station is meshed from one point in 12; ", met.Words, StringComparison.Ordinal);

        // Twelve patches down a diagonal, no two in one row or column: whatever is left out, no three of the points taken make a triangle.
        var apart = Wall("Station 1", 48, 48) with { Invalid = [.. Enumerable.Range(0, 48 * 48).Select(i => i / 48 / 4 != i % 48 / 4 || i / 48 % 4 > 1 || i % 48 % 4 > 1)] };
        var alone = MeshIO.MeshE57(MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([apart]))), p => p, new ModelImportRules(20));
        Assert.Empty(alone.Stations);
        Assert.Equal("the stations' grids make up to 24 triangles, more than the 20 an import takes, so the station has no mesh, as none was found under its share; "
            + "the cloud is thinned from every point", alone.Words);
        var file = MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([apart, Wall("Station 2", 40, 40) with { Invalid = null }])));
        var both = MeshIO.MeshE57(file, p => p, new ModelImportRules(40));
        Assert.InRange(Assert.Single(both.Stations).TriangleCount, 10, 20);
        Assert.Contains("so 1 of the 2 stations are meshed from one point in ", both.Words, StringComparison.Ordinal);
        Assert.Contains(" and 1 of the 2 stations have no mesh, as none was found under their share; thin parts", both.Words, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACancelIsHeardInsideAVeryLongRow(bool counted)
    {
        var file = MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([Wall("Station 1", 2, 300_000) with { PerPacket = 2000 }])));
        using var stop = new CancellationTokenSource();
        long after = 0;
        Assert.ThrowsAny<OperationCanceledException>(() => MeshIO.MeshE57(file, p =>
        {
            if (stop.IsCancellationRequested)
                after++;
            else if (p.X > 1)
                stop.Cancel();
            return p;
        }, counted ? new ModelImportRules(1000) : null, stop.Token));
        Assert.InRange(after, 1, 70_000);
    }

    [Theory]
    [InlineData(2_147_483_642, 2_147_483_547)]
    [InlineData(5_000_000_000, 5_000_000_000)]
    [InlineData(2_147_483_627, 2_147_483_627)]
    [InlineData(0, 1L << 62)]
    public void RowsAndColumnsNoGridHasAreRefusedAsDamaged(long row, long column)
    {
        var station = Wall("Station 1", 40, 50) with { CellsFrom = (row, column) };
        var e = Assert.Throws<FormatException>(() => MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([station]))));
        Assert.Contains("Station 1", e.Message, StringComparison.Ordinal);
        Assert.Contains("row and column indices are damaged", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4_000_000)]
    [InlineData(5_000_000)]
    [InlineData(2_147_483_000)]
    public void RowsAndColumnsNumberedPastAnyScannersComeInWhole(long from)
    {
        // The points say how large the grid is, whatever its numbers begin at, and no two of its rows or columns share a UV.
        var file = MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([Wall("Station 1", 40, 50) with { CellsFrom = (from, from) }])));
        var mesh = Assert.Single(MeshIO.MeshE57(file, p => p).Stations);
        Assert.Equal(2 * 39 * 49 - 4, mesh.TriangleCount);
        Assert.Equal((50, 40), (mesh.Uvs.Where((_, i) => i % 2 == 0).Distinct().Count(), mesh.Uvs.Where((_, i) => i % 2 == 1).Distinct().Count()));
        Assert.All(mesh.Uvs, x => Assert.InRange(x, 0, 1));
    }

    [Fact]
    public void APointNoFloatHoldsIsNoPointOfAStationsMesh()
    {
        var wall = Wall("Station 1", 5, 5) with { Storage = "double", Invalid = null };
        wall.Points[12] = new Vec3d(0.04, 10, 1e300);
        var mesh = Assert.Single(MeshIO.MeshE57(MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([wall]))), p => p, new ModelImportRules(100)).Stations);
        Assert.Equal(2 * 16 - 4, mesh.TriangleCount);
        Assert.All(mesh.Positions, x => Assert.True(float.IsFinite(x)));
    }

    [Fact]
    public void AStationWithNoPointLeftMakesNoMeshAndStopsNoOther()
    {
        var none = Wall("Station 1", 3, 3) with { Invalid = [.. Enumerable.Repeat(true, 9)] };
        var file = MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([none, Wall("Station 2", 3, 3)])));
        Assert.Equal(4, Assert.Single(MeshIO.MeshE57(file, p => p).Stations).TriangleCount);
    }

    [Fact]
    public void OneFlippedByteFailsItsPagesCrcWithThePageInTheWords()
    {
        var (structured, loose) = TwoStations();
        var bytes = E57TestWriter.Write([structured, loose]);
        var page = bytes.Length / 1024 / 2;
        bytes[page * 1024 + 100] ^= 0x10;
        var ex = Assert.Throws<FormatException>(() => MeshIO.ReadE57(new MemoryStream(bytes)));
        Assert.Contains($"page {page} ", ex.Message, StringComparison.Ordinal);
        Assert.Contains("CRC-32C", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SinglePrecisionFloatsReadAsStored()
    {
        var pts = Enumerable.Range(0, 300).Select(i => new Vec3d(i * 0.1, -i * 0.05, 3 + i * 0.01)).ToArray();
        var bytes = E57TestWriter.Write([new E57TestScan("S", pts) { Storage = "single", PerPacket = 50 }]);
        var scan = MeshIO.ReadE57(new MemoryStream(bytes)).Scans[0];
        for (var i = 0; i < pts.Length; i++)
            Assert.Equal(new Vec3d((float)pts[i].X, (float)pts[i].Y, (float)pts[i].Z), scan.Points.Points[i]);
    }

    [Fact]
    public void ScaledIntegersWithoutLimitsTakeTheWholeInt64Range()
    {
        var pts = Enumerable.Range(0, 120).Select(i => new Vec3d(i * 0.25 - 10, 3.5, -i * 0.125)).ToArray();
        var bytes = E57TestWriter.Write([new E57TestScan("S", pts) { OmitLimits = true, Scale = 0.001, PerPacket = 33 }]);
        var scan = MeshIO.ReadE57(new MemoryStream(bytes)).Scans[0];
        for (var i = 0; i < pts.Length; i++)
            Assert.True((scan.Points.Points[i] - pts[i]).Length < 1e-6, $"{i}: {scan.Points.Points[i]}");
    }

    [Fact]
    public void TheCrcIsCastagnolis()
    {
        // The standard check value of CRC-32C over "123456789".
        Assert.Equal(0xE3069283u, MeshIO.Crc32C("123456789"u8));
    }

    [Fact]
    public void NotAnE57FileIsRefusedWithWords()
    {
        var bytes = new byte[2048];
        Array.Fill(bytes, (byte)7);
        var ex = Assert.Throws<FormatException>(() => MeshIO.ReadE57(new MemoryStream(bytes)));
        Assert.Contains("CRC-32C", ex.Message, StringComparison.Ordinal);
    }
}
