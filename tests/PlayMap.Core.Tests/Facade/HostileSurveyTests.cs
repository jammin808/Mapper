using System.Buffers.Binary;
using System.Globalization;
using PlayMap.Core.Geometry;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;
using PlayMap.Tests;

namespace PlayMap.Core.Tests.Facade;

/// <summary>The survey readers against damaged and hostile files: every count and offset a header or the XML declares is held to what
/// the file can hold before anything is allocated for it, so a file of a few kilobytes is refused with words (a
/// <see cref="FormatException"/>) instead of claiming gigabytes, looping without end or failing with an arithmetic fault; and the
/// text readers read a semicolon-separated export with decimal commas as the numbers it holds, never as twice as many columns.</summary>
public sealed class HostileSurveyTests
{
    private static Vec3d[] Line(int n) => [.. Enumerable.Range(0, n).Select(i => new Vec3d(i * 0.1, 10, 1 + i * 0.01))];

    private static E57File Read(byte[] bytes) => MeshIO.ReadE57(new MemoryStream(bytes));

    [Fact]
    public void AnE57DeclaringMorePointsThanItsSectionHoldsIsRefusedBeforeItAllocates()
    {
        var bytes = E57TestWriter.Write([new E57TestScan("Station 1", Line(100)) { RecordCount = 1 << 24 }]);
        var before = Allocations.Start();
        var e = Assert.Throws<FormatException>(() => Read(bytes));
        var allocated = Allocations.Since(before);
        Assert.Contains("Station 1", e.Message, StringComparison.Ordinal);
        Assert.True(allocated < 16L * 1024 * 1024, string.Create(CultureInfo.InvariantCulture, $"{allocated / 1048576.0:0.0} MB allocated for a {bytes.Length} byte file"));
    }

    [Fact]
    public void AnE57WithANegativeRecordCountIsRefusedWithWords()
    {
        var bytes = E57TestWriter.Write([new E57TestScan("Station 1", Line(10)) { RecordCount = -5 }]);
        var e = Assert.Throws<FormatException>(() => Read(bytes));
        Assert.Contains("Station 1", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnE57WhoseFieldsCarryNoBitsCannotClaimEndlessPoints()
    {
        // Every coordinate constant: a point costs no bits, so only the declared count would bound the loop.
        var bytes = E57TestWriter.Write([new E57TestScan("Station 1", Line(4)) { Constant = true, RecordCount = 1L << 40 }]);
        var e = Assert.Throws<FormatException>(() => Read(bytes));
        Assert.Contains("Station 1", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnE57GridFarLargerThanItsPointsIsRefusedBeforeItIsAllocated()
    {
        // Two points at opposite corners of a 12 000 × 12 000 grid: 144 M cells (3.5 GB) for two points.
        var bytes = E57TestWriter.Write([new E57TestScan("Station 1", Line(2)) { Cells = [(0, 0), (11_999, 11_999)] }]);
        var before = Allocations.Start();
        var e = Assert.Throws<FormatException>(() => Read(bytes));
        Assert.Contains("Station 1", e.Message, StringComparison.Ordinal);
        Assert.True(Allocations.Since(before) < 16L * 1024 * 1024);
    }

    [Fact]
    public void AnE57WhoseXmlLiesBeyondTheFileIsRefusedBeforeItIsAllocated()
    {
        var bytes = E57TestWriter.Write([new E57TestScan("Station 1", Line(10))]);
        // The XML length in the header (logical bytes 32–39, inside page 0) set to 60 MB, and page 0's CRC made good again.
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(32), 60UL * 1024 * 1024);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(1020), MeshIO.Crc32C(bytes.AsSpan(0, 1020)));
        var before = Allocations.Start();
        Assert.Throws<FormatException>(() => Read(bytes));
        Assert.True(Allocations.Since(before) < 16L * 1024 * 1024);
    }

    [Fact]
    public void ScansOfAnE57ThatNameTheSamePointsAreRefused()
    {
        var scan = new E57TestScan("Station 1", Line(3000));
        Assert.Equal(3000, Assert.Single(Read(E57TestWriter.Write([scan])).Scans).Points.Count);
        var bytes = E57TestWriter.Write([scan with { Listed = 40 }]);
        var before = Allocations.Start();
        var e = Assert.Throws<FormatException>(() => Read(bytes));
        Assert.Contains("scans share the same points", e.Message, StringComparison.Ordinal);
        Assert.True(Allocations.Since(before) < 16L * 1024 * 1024);
        // Two scans of their own points, as any two stations, are read.
        Assert.Equal(2, Read(E57TestWriter.Write([scan, scan with { Name = "Station 2" }])).Scans.Count);
    }

    [Fact]
    public void StationsWhoseGridsAreMostlyEmptyAreBoundedTogether()
    {
        // Two points at opposite corners of a 1 000 × 1 000 grid: forty of them are 960 MB of empty cells in a file of a hundred kilobytes.
        static E57TestScan Empty(int n) => new("Station " + n.ToString(CultureInfo.InvariantCulture), Line(2)) { Cells = [(0, 0), (999, 999)] };
        var scans = Read(E57TestWriter.Write([.. Enumerable.Range(1, 12).Select(Empty)])).Scans;
        Assert.Equal(12, scans.Count);
        Assert.All(scans, s => Assert.Equal((1000, 1000), (s.Points.GridWidth, s.Points.GridHeight)));
        var e = Assert.Throws<FormatException>(() => Read(E57TestWriter.Write([.. Enumerable.Range(1, 40).Select(Empty)])));
        Assert.Contains("Station 17 and the scans before it take room for 17,000,000 points and grid cells", e.Message, StringComparison.Ordinal);
        Assert.Contains("their grids are mostly empty", e.Message, StringComparison.Ordinal);
        Assert.Contains("import fewer stations at a time", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnE57sXmlIsNoDeeperThanAScansDescriptionAndHearsTheStop()
    {
        static byte[] Nested(int depth) => E57TestWriter.Write([new E57TestScan("Station 1", Line(10))],
            "]]>" + string.Concat(Enumerable.Repeat("<a>", depth)) + string.Concat(Enumerable.Repeat("</a>", depth)) + "<![CDATA[");
        Assert.Contains("nested more than 64 deep", Assert.Throws<FormatException>(() => Read(Nested(100))).Message, StringComparison.Ordinal);
        Assert.Equal(10, Assert.Single(Read(Nested(20)).Scans).Points.Count);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => MeshIO.ReadE57(new MemoryStream(E57TestWriter.Write([])), stop.Token));
    }

    [Fact]
    public void APlyOrAnObjBeingImportedIsHeldToTheTrianglesTaken()
    {
        // One face of 1 003 corners is 1 001 triangles, and a line of an OBJ names corners it has named before: a byte or two for each corner.
        static string Fan(int corners) => $"ply\nformat ascii 1.0\nelement vertex 3\nproperty float x\nproperty float y\nproperty float z\nelement face 1\nproperty list int uchar vertex_indices\nend_header\n0 0 0\n1 0 0\n0 1 0\n{corners}"
            + string.Concat(Enumerable.Range(0, corners).Select(i => i % 3 == 0 ? " 0" : i % 3 == 1 ? " 1" : " 2")) + "\n";
        Assert.Equal(1000, Ply(Fan(1002), import: true).Mesh!.TriangleCount);
        Assert.Contains("more than 1,000 triangles", Assert.Throws<FormatException>(() => Ply(Fan(1003), import: true)).Message, StringComparison.Ordinal);
        Assert.Equal(1001, Ply(Fan(1003)).Mesh!.TriangleCount);
        var many = "ply\nformat ascii 1.0\nelement vertex 3001\nproperty float x\nproperty float y\nproperty float z\nelement face 1\nproperty list uchar int vertex_indices\nend_header\n"
            + string.Concat(Enumerable.Repeat("0 0 0\n", 3001)) + "3 0 1 2\n";
        Assert.Contains("3,000 vertices", Assert.Throws<FormatException>(() => Ply(many, import: true)).Message, StringComparison.Ordinal);

        static GeometryFile Obj(int faces, bool import) => MeshIO.ReadObj(new StringReader("v 0 0 0\nv 1 0 0\nv 0 1 0\n" + string.Concat(Enumerable.Repeat("f 1 2 3\n", faces))),
            import ? GeometryReadOptions.AsStored with { Import = new ModelImportRules(1000) } : GeometryReadOptions.AsStored);
        Assert.Equal(1000, Obj(1000, import: true).Mesh!.TriangleCount);
        Assert.Contains("more than 1,000 triangles", Assert.Throws<FormatException>(() => Obj(1001, import: true)).Message, StringComparison.Ordinal);
        Assert.Equal(1001, Obj(1001, import: false).Mesh!.TriangleCount);
    }

    [Fact]
    public void AnE57OfMoreFieldsThanAStackHoldsIsRefusedAndTheProcessLives()
    {
        var bytes = E57TestWriter.Write([new E57TestScan("Station 1", Line(10)) { EmptyFields = 100_000 }]);
        string? why = null;
        var reader = new Thread(() => why = Assert.Throws<FormatException>(() => Read(bytes)).Message, 256 * 1024);
        reader.Start();
        reader.Join();
        Assert.Contains("3 streams for 100003 fields", why, StringComparison.Ordinal);
    }

    private static GeometryFile Ply(string text, bool import = false, CancellationToken ct = default) => MeshIO.ReadPly(
        new MemoryStream(System.Text.Encoding.ASCII.GetBytes(text)),
        import ? GeometryReadOptions.AsStored with { Import = new ModelImportRules(1000) } : GeometryReadOptions.AsStored, ct);

    [Theory]
    [InlineData("tristrips", "9000000000000000000")]
    [InlineData("face", "9000000000000000000")]
    [InlineData("vertex", "60000000")]
    public async Task APlyElementOfNoPropertiesCannotClaimEndlessRecords(string element, string count)
    {
        using var stop = new CancellationTokenSource();
        var read = Task.Run(() => Ply($"ply\nformat ascii 1.0\nelement {element} {count}\nend_header\n", ct: stop.Token));
        try
        {
            var e = await Assert.ThrowsAsync<FormatException>(() => read.WaitAsync(TimeSpan.FromSeconds(20)));
            Assert.Contains($"{count} {element} records that hold nothing", e.Message, StringComparison.Ordinal);
        }
        finally
        {
            await stop.CancelAsync();
        }
        // None of them is no claim at all.
        Assert.Equal(1, Ply($"ply\nformat ascii 1.0\nelement extra 0\nelement vertex 1\nproperty float x\nproperty float y\nproperty float z\nend_header\n1 2 3\n").Cloud!.Count);
    }

    [Fact]
    public void APlysOtherElementsHearTheStop()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => Ply("ply\nformat ascii 1.0\nelement extra 1\nproperty uchar a\nend_header\n1\n", ct: stop.Token));
    }

    [Fact]
    public void APlyBeingImportedNeedsAPlaceForItsVertices()
    {
        const string Flat = "ply\nformat ascii 1.0\nelement vertex 1\nproperty float x\nproperty float y\nend_header\n1 2\n";
        Assert.Contains("without an x, a y and a z", Assert.Throws<FormatException>(() => Ply(Flat, import: true)).Message, StringComparison.Ordinal);
        // One a saved project names reads as it did.
        Assert.Equal(new Vec3d(1, 2, 0), Ply(Flat).Cloud!.Points[0]);
        Assert.Equal(new Vec3d(1, 2, 3), Ply(Flat.Replace("y\nend", "y\nproperty float z\nend", StringComparison.Ordinal).Replace("1 2", "1 2 3", StringComparison.Ordinal), import: true).Cloud!.Points[0]);
    }

    [Theory]
    [InlineData("nan")]
    [InlineData("-Infinity")]
    [InlineData("1e39")]
    public void AModelBeingImportedComesWithoutTheVerticesThatHaveNoFinitePlace(string lost)
    {
        // A square about its middle and a corner no face uses, both lost: two of its four triangles stay, with their own colours and UVs.
        var path = Path.Combine(Directory.CreateTempSubdirectory("playmap-lost-").FullName, "model.ply");
        try
        {
            File.WriteAllText(path, "ply\nformat ascii 1.0\nelement vertex 6\nproperty double x\nproperty double y\nproperty double z\nproperty uchar red\nproperty uchar green\n"
                + $"property uchar blue\nproperty float s\nproperty float t\nelement face 3\nproperty list uchar int vertex_indices\nend_header\n0 {lost} 0 9 9 9 0 0\n"
                + $"0 0 0 1 0 0 0 0\n1 0 0 2 0 0 1 0\n0.5 {lost} 0 9 9 9 0 0\n1 1 0 3 0 0 1 1\n0 1 0 4 0 0 0 1\n3 1 2 4\n3 1 4 5\n3 1 2 3\n");
            var file = MeshIO.Load(path, GeometryReadOptions.AsStored with { Import = new ModelImportRules(1000) });
            Assert.Equal([0u, 1, 2, 0, 2, 3], file.Mesh!.Indices);
            Assert.Equal([0f, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0], file.Mesh.Positions);
            Assert.Equal([0x010000, 0x020000, 0x030000, 0x040000], file.MeshColors);
            Assert.Equal([0f, 1, 1, 1, 1, 0, 0, 0], file.Mesh.Uvs);
            Assert.Equal("left out, as 2 vertices have no finite place: 1 triangles", file.LeftOut);
            // One a saved project names reads as it did.
            var stored = MeshIO.Load(path);
            Assert.Equal((6, 3, ""), (stored.Mesh!.VertexCount, stored.Mesh.TriangleCount, stored.LeftOut));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    private static GeometryFile Imported(string firstZ, string lastX, string lastZ)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("playmap-lost-").FullName, "model.ply");
        try
        {
            File.WriteAllText(path, "ply\nformat ascii 1.0\nelement vertex 5\nproperty double x\nproperty double y\nproperty double z\nelement face 3\n"
                + $"property list uchar int vertex_indices\nend_header\n500 0 {firstZ}\n501 0 100\n501 1 100\n500 1 100\n{lastX} 0 {lastZ}\n3 0 1 2\n3 0 2 3\n3 0 1 4\n");
            return MeshIO.Load(path, new GeometryReadOptions(1, ZUp: true, null, AutoSite: true) { Import = new ModelImportRules(1000) });
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Theory]
    [InlineData("500", "nan")]
    [InlineData("500", "1e39")]
    [InlineData("-1e39", "100")]
    public void TheSiteAnImportPicksIsNotPlacedByAVertexThatIsLeftOut(string x, string z)
    {
        var file = Imported("100", x, z);
        Assert.Equal(new Vec3d(500, 0, 100), file.Site!.Origin);
        Assert.Equal([0u, 1, 2, 0, 2, 3], file.Mesh!.Indices);
        Assert.Equal(new Vec3d(1, 0, 0), file.Mesh.Position(1));
        Assert.Equal("left out, as 1 vertices have no finite place: 1 triangles", file.LeftOut);
    }

    [Fact]
    public void AModelLeftWithNoTriangleIsRefusedWithTheCountOfWhatWasLost() =>
        Assert.Equal("2 of the model's 5 vertices have no finite place, and every triangle uses one of them",
            Assert.Throws<FormatException>(() => Imported("nan", "500", "nan")).Message);

    private static byte[] Las(int n) =>
        LasTestWriter.Write([.. Enumerable.Range(0, n).Select(i => new Vec3d(512_000 + i, 5_401_000 + i, 100))], null, new Vec3d(0.001, 0.001, 0.001),
            new Vec3d(512_000, 5_401_000, 0));

    [Fact]
    public void ALasHeaderShorterThanItsOwnFieldsIsRefusedRatherThanReadAskew()
    {
        var bytes = Las(20);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(94), 100);
        Assert.Throws<FormatException>(() => new LasChunkSource(new MemoryStream(bytes)));
    }

    [Fact]
    public void ALasDeclaringMorePointsThanALongHoldsIsRefusedWithWords()
    {
        var bytes = Las(20);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(247), ulong.MaxValue);
        Assert.Throws<FormatException>(() => new LasChunkSource(new MemoryStream(bytes)));
    }

    [Fact]
    public void AWholeLasDeclaringMorePointsThanItHoldsIsRefusedBeforeItAllocates()
    {
        var bytes = Las(20);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(247), 1UL << 40);
        var before = Allocations.Start();
        Assert.Throws<FormatException>(() => MeshIO.ReadLas(new MemoryStream(bytes)));
        Assert.True(Allocations.Since(before) < 16L * 1024 * 1024);
        // The same file as written reads its 20 points.
        Assert.Equal(20, MeshIO.ReadLas(new MemoryStream(Las(20))).Count);
    }

    [Fact]
    public void ALasWhoseExtendedRecordsLieBeyondTheFileStillReadsItsPoints()
    {
        var bytes = Las(20);
        // Extended VLRs at an offset past the end of the file (and past what a long holds): no coordinate system, the points as they are.
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(235), ulong.MaxValue - 7);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(243), 1);
        using var source = new LasChunkSource(new MemoryStream(bytes));
        Assert.Equal("", source.Crs);
        var points = new Vec3d[64];
        Assert.Equal(20, source.Read(points, new int[64], CancellationToken.None));
        Assert.Equal(new Vec3d(512_019, 5_401_019, 100), points[19]);
    }

    [Fact]
    public void ASemicolonControlFileWithDecimalCommasReadsItsNumbers()
    {
        const string Text = "Point;Easting;Northing;Height;Code\nCP1;512345,123;5401234,567;112,400;corner\nCP2;512350,5;5401236;113;door\n";
        var read = ControlPointFile.Parse(new StringReader(Text));
        Assert.Equal(ControlOrder.Penzd, read.Order);
        Assert.Empty(read.Skipped);
        Assert.Equal(2, read.Points.Count);
        Assert.Equal(new Vec3d(512_345.123, 5_401_234.567, 112.4), read.Points[0].Grid);
        Assert.Equal("corner", read.Points[0].Code);
        Assert.Equal(new Vec3d(512_350.5, 5_401_236, 113), read.Points[1].Grid);
    }

    [Fact]
    public void ASemicolonPointFileWithDecimalCommasReadsItsNumbers()
    {
        var cloud = MeshIO.ReadXyz(new StringReader("512345,123;5401234,567;112,400\n512346,5;5401235;113\n"));
        Assert.Equal(2, cloud.Count);
        Assert.Equal(new Vec3d(512_345.123, 5_401_234.567, 112.4), cloud.Points[0]);
        Assert.Equal(new Vec3d(512_346.5, 5_401_235, 113), cloud.Points[1]);
    }
}
