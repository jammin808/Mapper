using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using PlayMap.Core.Geometry;
using PlayMap.Core.Numerics;
using PlayMap.Tests;

namespace PlayMap.Core.Tests.Facade;

/// <summary>A glTF being imported is a stranger's file: it reads only the files in its own folder, an extension it requires that is not
/// read here refuses it by name, its nodes are trees of a bounded depth, what is left out is said, and its triangles are counted
/// before memory is taken for them. The same file named by a saved project reads as it always did, so a show opens as it did. Each
/// file is written here by hand, byte by byte.</summary>
public sealed class GltfImportTests : IDisposable
{
    private const long Limit = 1000;

    private static readonly GeometryReadOptions Importing = GeometryReadOptions.AsStored with { Import = new ModelImportRules(Limit) };

    private readonly string _root = Directory.CreateTempSubdirectory("playmap-gltf-").FullName;

    /// <summary>The model's own folder; what is beside it is a stranger's to reach for.</summary>
    private string Folder => Path.Combine(_root, "model");

    public GltfImportTests() => Directory.CreateDirectory(Folder);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>One triangle: (0,0,0) (1,0,0) (0,1,0) as floats, then the indices 0 1 2 as 16-bit numbers.</summary>
    private static byte[] Triangle()
    {
        var bytes = new byte[42];
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(12), 1);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(38), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(40), 2);
        return bytes;
    }

    private static readonly string Inline = "data:application/octet-stream;base64," + Convert.ToBase64String(Triangle());

    private const string OneTriangle = """[{"primitives":[{"attributes":{"POSITION":0},"indices":1}]}]""";

    private const string Views = """[{"buffer":0,"byteOffset":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":6}]""";

    private const string Accessors =
        """[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"},{"bufferView":1,"componentType":5123,"count":3,"type":"SCALAR"}]""";

    private static string Json(string? uri = null, string nodes = """[{"mesh":0}]""", string scenes = """[{"nodes":[0]}]""", string meshes = OneTriangle,
        string views = Views, string accessors = Accessors, string extra = "") =>
        "{\"asset\":{\"version\":\"2.0\"}," + (scenes.Length > 0 ? $"\"scenes\":{scenes}," : "") + $"\"nodes\":{nodes},\"meshes\":{meshes},"
        + $"\"buffers\":[{{\"byteLength\":42,\"uri\":\"{uri ?? Inline}\"}}],\"bufferViews\":{views},\"accessors\":{accessors}{extra}}}";

    private string Write(string json)
    {
        var path = Path.Combine(Folder, "stage.gltf");
        File.WriteAllText(path, json);
        return path;
    }

    private static MeshData Plain(string path) => MeshIO.Load(path).Mesh!;

    private static MeshData Import(string path) => MeshIO.Load(path, Importing).Mesh!;

    private static string Refused(string path) => Assert.ThrowsAny<Exception>(() => MeshIO.Load(path, Importing)).Message;

    private static void IsTheTriangle(MeshData m)
    {
        Assert.Equal([0f, 0, 0, 1, 0, 0, 0, 1, 0], m.Positions);
        Assert.Equal([0u, 1, 2], m.Indices);
        Assert.False(m.HasNormals || m.HasUvs);
    }

    [Theory]
    [InlineData("buffers/tri.bin")]
    [InlineData("./tri.bin")]
    [InlineData("buffers/../tri.bin")]
    [InlineData("two%20words.bin")]
    [InlineData("..tri.bin")]
    public void ABufferInTheModelsFolderOrBelowItIsRead(string uri)
    {
        Directory.CreateDirectory(Path.Combine(Folder, "buffers"));
        foreach (var name in new[] { "buffers/tri.bin", "tri.bin", "two words.bin", "..tri.bin" })
            File.WriteAllBytes(Path.Combine(Folder, name), Triangle());
        var path = Write(Json(uri));
        IsTheTriangle(Import(path));
        IsTheTriangle(Plain(path));
    }

    [Theory]
    [InlineData("../secret.bin")]
    [InlineData("%2E%2E/secret.bin")]
    [InlineData("%2e%2e%2fsecret.bin")]
    [InlineData("..\\\\secret.bin")]
    [InlineData("buffers/../../secret.bin")]
    [InlineData("../model/tri.bin")]
    public void ABufferAboveTheModelsFolderIsRefusedAndNotOpened(string uri)
    {
        Directory.CreateDirectory(Path.Combine(Folder, "buffers"));
        File.WriteAllBytes(Path.Combine(_root, "secret.bin"), Triangle());
        File.WriteAllBytes(Path.Combine(Folder, "tri.bin"), Triangle());
        var why = Refused(Write(Json(uri)));
        Assert.Contains("outside its folder", why, StringComparison.Ordinal);
        Assert.Contains("only the files in its own folder", why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/etc/hostname")]
    [InlineData("%2Fetc/hostname")]
    [InlineData("\\\\\\\\host\\\\share\\\\tri.bin")]
    [InlineData("//host/share/tri.bin")]
    [InlineData("C:/shows/tri.bin")]
    [InlineData("C%3A/shows/tri.bin")]
    [InlineData("C:tri.bin")]
    [InlineData("file:///etc/hostname")]
    [InlineData("https://example.com/tri.bin")]
    public void AnAbsolutePathAShareOrAnAddressIsRefused(string uri) =>
        Assert.Contains("an absolute path or an address", Refused(Write(Json(uri))), StringComparison.Ordinal);

    [Fact]
    public void AnAbsolutePathToTheModelsOwnFileIsRefusedToo()
    {
        var own = Path.Combine(Folder, "tri.bin");
        File.WriteAllBytes(own, Triangle());
        var path = Write(Json(own.Replace("\\", "\\\\", StringComparison.Ordinal)));
        Assert.Contains("an absolute path", Refused(path), StringComparison.Ordinal);
        IsTheTriangle(Plain(path));
    }

    [Fact]
    public void ALinkThatLeadsOutOfTheModelsFolderIsNotFollowed()
    {
        // Windows gives a link's making to an administrator or to developer mode; where it is not given there is no link to follow.
        var outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
        File.WriteAllBytes(Path.Combine(outside, "secret.bin"), Triangle());
        try
        {
            File.CreateSymbolicLink(Path.Combine(Folder, "tri.bin"), Path.Combine(outside, "secret.bin"));
            Directory.CreateSymbolicLink(Path.Combine(Folder, "buffers"), outside);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            return;
        }
        Assert.Contains("through a link", Refused(Write(Json("tri.bin"))), StringComparison.Ordinal);
        var path = Write(Json("buffers/secret.bin"));
        Assert.Contains("through a link", Refused(path), StringComparison.Ordinal);
        IsTheTriangle(Plain(path));
    }

    [Fact]
    public void AFoldersLinkIsFoundBeforeAnythingBeyondItIsLookedAt()
    {
        // Behind the first link lies a second: a walk that names it has already followed the first one out.
        var outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
        var further = Directory.CreateDirectory(Path.Combine(_root, "further")).FullName;
        File.WriteAllBytes(Path.Combine(further, "secret.bin"), Triangle());
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(Folder, "buffers"), outside);
            Directory.CreateSymbolicLink(Path.Combine(outside, "deeper"), further);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            return;
        }
        Assert.Contains("through a link, 'buffers' in 'buffers/deeper/secret.bin'", Refused(Write(Json("buffers/deeper/secret.bin"))), StringComparison.Ordinal);
        // Nor is it told whether there is such a file.
        Assert.Contains("through a link, 'buffers' in", Refused(Write(Json("buffers/none.bin"))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1_000_000, "2,000,005 characters")]
    [InlineData(1_000, "1,001 folders deep")]
    public async Task ANameOfEndlessStepsIsRefusedAtOnce(int steps, string said)
    {
        var path = Write(Json(string.Concat(Enumerable.Repeat("a/", steps)) + "x.bin"));
        using var stop = new CancellationTokenSource();
        var read = Task.Run(() => MeshIO.Load(path, Importing, stop.Token));
        try
        {
            var why = await Assert.ThrowsAsync<FormatException>(() => read.WaitAsync(TimeSpan.FromSeconds(20)));
            Assert.Contains(said, why.Message, StringComparison.Ordinal);
            Assert.True(why.Message.Length < 250, why.Message);
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    [Fact]
    public void ABufferThatCannotBeReadIsSaidWithoutThisMachinesFolders()
    {
        Directory.CreateDirectory(Path.Combine(Folder, "sub"));
        foreach (var (uri, said) in new[]
        {
            ("missing.bin", "a buffer that is not there, 'missing.bin'"), ("none/x.bin", "a buffer that is not there, 'none/x.bin'"),
            ("a%0AFAKE.bin", "a buffer that is not there"), ("sub/", "a buffer that cannot be read, 'sub/'"),
            (new string('a', 3000) + ".bin", "a buffer that"), ("nul%00.bin", "a buffer that cannot be read"),
        })
        {
            var why = Refused(Write(Json(uri)));
            Assert.Contains(said, why, StringComparison.Ordinal);
            Assert.DoesNotContain(_root, why, StringComparison.Ordinal);
            Assert.True(why.Length < 250 && !why.Any(char.IsControl), why);
        }
    }

    [Fact]
    public void AFileManyBuffersNameIsReadOnceAndAllOfThemAreHeldToALimit()
    {
        const int Size = 4_000_000, Buffers = 20;
        File.WriteAllBytes(Path.Combine(Folder, "big.bin"), [.. Triangle(), .. new byte[Size - 42]]);
        File.Copy(Path.Combine(Folder, "big.bin"), Path.Combine(Folder, "other.bin"));
        // Each buffer is asked for by a primitive of no vertices, which no count of triangles sees.
        string Many(string second) => "{\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0}},"
            + string.Join(",", Enumerable.Range(1, Buffers - 1).Select(i => $"{{\"attributes\":{{\"POSITION\":{i}}}}}")) + "]}],\"buffers\":["
            + string.Join(",", Enumerable.Range(0, Buffers).Select(i => $"{{\"byteLength\":{Size},\"uri\":\"{(i == 1 ? second : i % 2 == 0 ? "big.bin" : "./big.bin")}\"}}")) + "],\"bufferViews\":["
            + string.Join(",", Enumerable.Range(0, Buffers).Select(i => $"{{\"buffer\":{i},\"byteLength\":36}}")) + "],\"accessors\":["
            + string.Join(",", Enumerable.Range(0, Buffers).Select(i => $"{{\"bufferView\":{i},\"componentType\":5126,\"count\":{(i == 0 ? 3 : 0)},\"type\":\"VEC3\"}}")) + "]}";
        var held = GeometryReadOptions.AsStored with { Import = new ModelImportRules(Limit, Size + 100) };

        var path = Write(Many("big.bin"));
        var before = Allocations.Start();
        IsTheTriangle(MeshIO.Load(path, held).Mesh!);
        var allocated = Allocations.Since(before);
        Assert.True(allocated < 2 * Size, string.Create(CultureInfo.InvariantCulture, $"{allocated:N0} bytes allocated for a buffer of {Size:N0}"));

        path = Write(Many("other.bin"));
        before = Allocations.Start();
        Assert.Contains("more than 4,000,100 bytes in all", Assert.Throws<FormatException>(() => MeshIO.Load(path, held)).Message, StringComparison.Ordinal);
        Assert.True(Allocations.Since(before) < 2 * Size);
        IsTheTriangle(Import(path));
    }

    [Fact]
    public void ASavedProjectsMeshReadsABufferBesideItsFolderAsItAlwaysDid()
    {
        File.WriteAllBytes(Path.Combine(_root, "shared.bin"), Triangle());
        var path = Write(Json("../shared.bin", extra: ""","extensionsRequired":["KHR_draco_mesh_compression"]"""));
        IsTheTriangle(Plain(path));
        Assert.Contains("KHR_draco_mesh_compression", Refused(path), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""["KHR_draco_mesh_compression"]""", "KHR_draco_mesh_compression")]
    [InlineData("""["KHR_mesh_quantization","EXT_meshopt_compression"]""", "EXT_meshopt_compression")]
    [InlineData("\"KHR_draco_mesh_compression\"", "KHR_draco_mesh_compression")]
    [InlineData("[7]", "7")]
    [InlineData("""["KHR_texture_basisu","EXT_mesh_gpu_instancing"]""", "EXT_mesh_gpu_instancing")]
    [InlineData("""["KHR_materials_unknown_displacement"]""", "KHR_materials_unknown_displacement")]
    [InlineData("""["khr_texture_basisu"]""", "khr_texture_basisu")]
    public void AnExtensionTheModelRequiresAndThisReaderHasNotRefusesItByName(string required, string named)
    {
        var path = Write(Json(extra: $",\"extensionsRequired\":{required}"));
        Assert.Contains("requires the extension " + named + ",", Refused(path), StringComparison.Ordinal);
        IsTheTriangle(Plain(path));
    }

    [Theory]
    [InlineData("KHR_texture_basisu")]
    [InlineData("EXT_texture_webp")]
    [InlineData("KHR_texture_transform")]
    [InlineData("KHR_materials_unlit")]
    [InlineData("KHR_lights_punctual")]
    public void AnExtensionOfTheModelsLookIsNotReadAndNamed(string look)
    {
        var file = MeshIO.Load(Write(Json(extra: $",\"extensionsRequired\":[\"{look}\",\"KHR_mesh_quantization\",\"{look}\"]")), Importing);
        IsTheTriangle(file.Mesh!);
        Assert.Equal("left out, as only the shape is read and not the look: " + look, file.LeftOut);
    }

    [Fact]
    public void WhatIsLeftOutOfAModelIsSaidTogether() =>
        Assert.Equal("left out, as only separate triangles are read: 1 × lines; left out, as only the shape is read and not the look: EXT_texture_webp, KHR_materials_ior",
            MeshIO.Load(Write(Json(meshes: """[{"primitives":[{"attributes":{"POSITION":0},"indices":1},{"attributes":{"POSITION":0},"mode":1}]}]""",
                extra: ""","extensionsRequired":["KHR_materials_ior","EXT_texture_webp"]""")), Importing).LeftOut);

    [Fact]
    public void AnExtensionsNameIsCutBeforeItIsSaid()
    {
        var why = Refused(Write(Json(extra: $",\"extensionsRequired\":[\"A\\n{new string('x', 5000)}\"]")));
        Assert.True(why.Length < 250, why);
        Assert.Contains("A?xxx", why, StringComparison.Ordinal);
    }

    [Fact]
    public void AQuantizedModelIsReadAsItsNumbersStand()
    {
        // KHR_mesh_quantization keeps positions as integers, here signed 16-bit ones, eight bytes to a point, and the node scales them
        // back: (0,0,0) (1000,0,0) (0,1000,0) by a thousandth.
        var bytes = new byte[30];
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(8), 1000);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(18), 1000);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28), 2);
        var path = Write(Json("data:application/octet-stream;base64," + Convert.ToBase64String(bytes),
            nodes: """[{"mesh":0,"scale":[0.001,0.001,0.001]}]""",
            views: """[{"buffer":0,"byteOffset":0,"byteLength":24,"byteStride":8},{"buffer":0,"byteOffset":24,"byteLength":6}]""",
            accessors: """[{"bufferView":0,"componentType":5122,"count":3,"type":"VEC3"},{"bufferView":1,"componentType":5123,"count":3,"type":"SCALAR"}]""",
            extra: ""","extensionsRequired":["KHR_mesh_quantization"]"""));
        var m = Import(path);
        Assert.Equal(new Vec3d(1, 0, 0), Rounded(m.Position(1)));
        Assert.Equal(new Vec3d(0, 1, 0), Rounded(m.Position(2)));
    }

    private static Vec3d Rounded(Vec3d p) => new(Math.Round(p.X, 6), Math.Round(p.Y, 6), Math.Round(p.Z, 6));

    [Theory]
    [InlineData("""[{"mesh":0,"children":[1]},{"children":[0]}]""", """[{"nodes":[0]}]""")]
    [InlineData("""[{"children":[0]}]""", """[{"nodes":[0]}]""")]
    [InlineData("""[{"children":[2]},{"children":[2]},{"mesh":0}]""", """[{"nodes":[0,1]}]""")]
    [InlineData("""[{"children":[1,1]},{"mesh":0}]""", """[{"nodes":[0]}]""")]
    [InlineData("""[{"mesh":0}]""", """[{"nodes":[0,0]}]""")]
    public void ANodeReachedTwiceIsRefused(string nodes, string scenes) =>
        Assert.Contains("is reached twice", Refused(Write(Json(nodes: nodes, scenes: scenes))), StringComparison.Ordinal);

    [Fact]
    public void ALoopNoSceneReachesIsRefusedAndNotLeftOutUnsaid()
    {
        // No scenes, so the roots are the nodes no other lists: the first is one, and the other two list each other.
        var path = Write(Json(nodes: """[{"mesh":0},{"mesh":0,"children":[2]},{"children":[1]}]""", scenes: ""));
        Assert.Contains("make a loop", Refused(path), StringComparison.Ordinal);
        IsTheTriangle(Plain(path));
        // A node another scene holds is no loop.
        IsTheTriangle(Import(Write(Json(nodes: """[{"mesh":0},{"mesh":0}]""", scenes: """[{"nodes":[0]},{"nodes":[1]}]"""))));
    }

    [Fact]
    public async Task ATreeOfDoubledNodesIsRefusedAtItsFirstRepeat()
    {
        // Forty nodes, each listing the next twice: a walk that follows every listing visits the last one 2^39 times.
        var nodes = string.Join(",", Enumerable.Range(1, 39).Select(i => string.Create(CultureInfo.InvariantCulture, $"{{\"children\":[{i},{i}]}}"))) + ",{\"mesh\":0}";
        var path = Write(Json(nodes: $"[{nodes}]"));
        using var stop = new CancellationTokenSource();
        var read = Task.Run(() => MeshIO.Load(path, Importing, stop.Token));
        try
        {
            var why = await Assert.ThrowsAsync<FormatException>(() => read.WaitAsync(TimeSpan.FromSeconds(20)));
            Assert.Contains("is reached twice", why.Message, StringComparison.Ordinal);
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    /// <summary>A chain of nodes, the mesh on the last, which is <paramref name="depth"/> below the root.</summary>
    private static string Chain(int depth) => "["
        + string.Concat(Enumerable.Range(1, depth).Select(i => string.Create(CultureInfo.InvariantCulture, $"{{\"children\":[{i}]}},"))) + "{\"mesh\":0}]";

    [Fact]
    public void NodesNestedPastTheLimitAreRefusedAndNotDroppedUnsaid()
    {
        IsTheTriangle(Import(Write(Json(nodes: Chain(64)))));
        var deep = Write(Json(nodes: Chain(65)));
        Assert.Contains("more than 64 deep", Refused(deep), StringComparison.Ordinal);
        Assert.Equal(0, Plain(deep).TriangleCount);
    }

    [Fact]
    public void PrimitivesThatAreNotTrianglesAreLeftOutAndSaid()
    {
        var path = Write(Json(meshes: """
            [{"primitives":[{"attributes":{"POSITION":0},"indices":1},{"attributes":{"POSITION":0},"mode":1},{"attributes":{"POSITION":0},"mode":5},
              {"attributes":{"POSITION":0},"mode":1},{"attributes":{"NORMAL":0}}]}]
            """));
        // Placed, so that what is said outlives the change of axes and origin too.
        var file = MeshIO.Load(path, new GeometryReadOptions(1, false, null, AutoSite: true) { Import = new ModelImportRules(Limit) });
        Assert.Equal(1, file.Mesh!.TriangleCount);
        Assert.Equal("left out, as only separate triangles are read: 2 × lines, 1 × triangle strip, 1 × triangles without positions", file.LeftOut);
        Assert.Equal("", MeshIO.Load(Write(Json()), Importing).LeftOut);
    }

    /// <summary>Accessors that declare <paramref name="vertices"/> points and <paramref name="indices"/> indices with no buffer view.</summary>
    private static string Declared(long vertices, long indices) => string.Create(CultureInfo.InvariantCulture,
        $"[{{\"componentType\":5126,\"count\":{vertices},\"type\":\"VEC3\"}},{{\"componentType\":5125,\"count\":{indices},\"type\":\"SCALAR\"}}]");

    [Fact]
    public void TrianglesAreCountedAsPlacedAndBeforeMemoryIsTakenForThem()
    {
        // A mesh of 400 triangles placed twice is within the thousand, placed three times it is not.
        string Placed(int times) => Write(Json(nodes: "[" + string.Join(",", Enumerable.Repeat("{\"mesh\":0}", times)) + "]",
            scenes: $$"""[{"nodes":[{{string.Join(",", Enumerable.Range(0, times))}}]}]""", accessors: Declared(3, 1200)));
        Assert.Equal(800, Import(Placed(2)).TriangleCount);
        Assert.Contains("more than 1,000 triangles", Refused(Placed(3)), StringComparison.Ordinal);
        Assert.Equal(1200, Plain(Placed(3)).TriangleCount);

        // Vertices that no triangle uses take memory too.
        Assert.Contains("more than 1,000 triangles", Refused(Write(Json(accessors: Declared(3001, 3)))), StringComparison.Ordinal);
        Assert.Contains("more than 1,000 triangles", Refused(Write(Json(accessors: Declared(3, 3).Replace("]", ",{\"componentType\":5126,\"count\":3001,\"type\":\"VEC3\"}]", StringComparison.Ordinal),
            meshes: OneTriangle.Replace("\"POSITION\":0", "\"POSITION\":0,\"NORMAL\":2", StringComparison.Ordinal)))), StringComparison.Ordinal);

        // Two hundred million points in a file of a few hundred bytes: refused with nothing allocated for them.
        var path = Write(Json(accessors: Declared(200_000_000, 3)));
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Contains("more than 1,000 triangles", Refused(path), StringComparison.Ordinal);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 10_000_000);
    }

    [Fact]
    public void TheWholeFileIsCountedBeforeAnyOfItIsRead()
    {
        // Twelve meshes of 20,000 triangles, each within the hundred thousand allowed and their sum past it, over one honest buffer.
        const int Vertices = 60_000;
        File.WriteAllBytes(Path.Combine(Folder, "tri.bin"), new byte[Vertices * 12]);
        string Meshes(int count) => Write(Json("tri.bin", nodes: "[" + string.Join(",", Enumerable.Range(0, count).Select(i => $"{{\"mesh\":{i}}}")) + "]",
            scenes: "", meshes: "[" + string.Join(",", Enumerable.Repeat("""{"primitives":[{"attributes":{"POSITION":0}}]}""", count)) + "]",
            views: """[{"buffer":0}]""", accessors: $$"""[{"bufferView":0,"componentType":5126,"count":{{Vertices}},"type":"VEC3"}]"""));
        var held = GeometryReadOptions.AsStored with { Import = new ModelImportRules(100_000) };
        Assert.Equal(100_000, MeshIO.Load(Meshes(5), held).Mesh!.TriangleCount);
        var path = Meshes(12);
        var before = Allocations.Start();
        var why = Assert.Throws<FormatException>(() => MeshIO.Load(path, held)).Message;
        Assert.Contains("more than 100,000 triangles", why, StringComparison.Ordinal);
        Assert.Contains("120,000 triangles and 360,000 vertices in 6 parts", why, StringComparison.Ordinal);
        Assert.True(Allocations.Since(before) < 500_000);
    }

    [Fact]
    public void ACountBelowNoneTakesNothingOffTheSum()
    {
        var path = Write(Json(meshes: """[{"primitives":[{"attributes":{"POSITION":0},"indices":1},{"attributes":{"POSITION":0},"indices":2}]}]""",
            accessors: """[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"},{"componentType":5125,"count":1200000,"type":"SCALAR"},{"componentType":5125,"count":-2000000000,"type":"SCALAR"}]"""));
        var before = Allocations.Start();
        Assert.Contains("declares -2000000000 elements", Refused(path), StringComparison.Ordinal);
        Assert.True(Allocations.Since(before) < 1_000_000);
    }

    [Fact]
    public void ValuesNoBufferHoldsAreFewInAnImport()
    {
        var many = GeometryReadOptions.AsStored with { Import = new ModelImportRules(20_000_000) };
        var path = Write(Json(accessors: Declared(60_000_000, 60_000_000)));
        var before = Allocations.Start();
        Assert.Contains("120,000,000 values that no buffer holds", Assert.Throws<FormatException>(() => MeshIO.Load(path, many)).Message, StringComparison.Ordinal);
        Assert.True(Allocations.Since(before) < 1_000_000);
        Assert.Equal(1000, MeshIO.Load(Write(Json(accessors: Declared(3, 3000))), many).Mesh!.TriangleCount);
    }

    [Fact]
    public void ASparseAccessorIsNamedForWhatItIsHoweverManyValuesItHas()
    {
        // As an exporter writes a mesh's few changed values: no buffer view, and a count past what an import takes without one.
        var path = Write(Json(accessors: Declared(3, 65_538).Replace("\"count\":65538", "\"count\":65538,\"sparse\":{\"count\":1}", StringComparison.Ordinal)));
        Assert.Equal("Sparse glTF accessors are not read.", Assert.Throws<NotSupportedException>(() => MeshIO.Load(path, GeometryReadOptions.AsStored with { Import = new ModelImportRules(100_000) })).Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("-12")]
    [InlineData("11")]
    public void ElementsThatLieOverEachOtherAreRefusedInAnImport(string stride)
    {
        // Three points' bytes read as three hundred: a stride of nothing lets one element be any number of them.
        var path = Write(Json(views: Views.Replace("\"byteLength\":36", $"\"byteLength\":36,\"byteStride\":{stride}", StringComparison.Ordinal)));
        Assert.Contains($"byteStride of {stride} is less than the 12 bytes", Refused(path), StringComparison.Ordinal);
        Assert.Equal(1, Import(Write(Json(views: Views.Replace("\"byteLength\":36", "\"byteLength\":36,\"byteStride\":12", StringComparison.Ordinal)))).TriangleCount);
    }

    [Fact]
    public void PartsOfNoTrianglesAreCountedToo()
    {
        // Lines, 30 of them a mesh, placed 40 times: 1,200 parts, and not a triangle.
        var lines = "[{\"primitives\":[" + string.Join(",", Enumerable.Repeat("""{"attributes":{"POSITION":0},"mode":1}""", 30)) + "]}]";
        var path = Write(Json(nodes: "[" + string.Join(",", Enumerable.Repeat("{\"mesh\":0}", 40)) + "]", scenes: "", meshes: lines));
        Assert.Contains("0 triangles and 0 vertices in 1,020 parts", Refused(path), StringComparison.Ordinal);
    }

    [Fact]
    public void VerticesThatAMeshesPrimitivesShareAreTakenInOnce()
    {
        // A mesh split into forty groups over one pool of 100 points: 4,000 vertices copied for each, past the 3,000 allowed.
        const int Points = 100, Groups = 40;
        var bytes = new byte[Points * 12 + Groups * 6];
        for (var i = 0; i < Points; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 12), i);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 12 + 4), i * i);
        }
        for (var g = 0; g < Groups; g++)
            for (var k = 0; k < 3; k++)
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(Points * 12 + g * 6 + k * 2), (ushort)(g * 2 + k));
        File.WriteAllBytes(Path.Combine(Folder, "tri.bin"), bytes);
        string Mesh(string nodes) => Write(Json("tri.bin", nodes, scenes: "",
            meshes: "[{\"primitives\":[" + string.Join(",", Enumerable.Range(1, Groups).Select(g => $"{{\"attributes\":{{\"POSITION\":0}},\"indices\":{g}}}")) + "]}]",
            views: $$"""[{"buffer":0},{"buffer":0,"byteOffset":{{Points * 12}}}]""",
            accessors: $$"""[{"bufferView":0,"componentType":5126,"count":{{Points}},"type":"VEC3"},"""
                + string.Join(",", Enumerable.Range(0, Groups).Select(g => $"{{\"bufferView\":1,\"byteOffset\":{g * 6},\"componentType\":5123,\"count\":3,\"type\":\"SCALAR\"}}")) + "]"));

        // Placed twice, once mirrored: the same triangles as a reader that copies, and each placing has its own vertices.
        var path = Mesh("""[{"mesh":0},{"mesh":0,"scale":[-1,1,1]}]""");
        var plain = Plain(path);
        var once = Import(path);
        Assert.Equal(2 * Points * Groups, plain.VertexCount);
        Assert.Equal(2 * Points, once.VertexCount);
        Assert.Equal(2 * Groups, once.TriangleCount);
        Assert.Equal(plain.Indices.Select(i => plain.Position((int)i)), once.Indices.Select(i => once.Position((int)i)));
        // Twenty-five placings are the thousand triangles allowed; one more is refused, its vertices counted once for each.
        string Placed(int times) => Mesh("[" + string.Join(",", Enumerable.Repeat("{\"mesh\":0}", times)) + "]");
        Assert.Equal(25 * Points, Import(Placed(25)).VertexCount);
        Assert.Contains("1,040 triangles and 2,600 vertices in 1,040 parts", Refused(Placed(26)), StringComparison.Ordinal);
    }

    [Fact]
    public void WhatAModelOfManyPartsCostsGrowsWithItsPartsAndNotWithTheirSquare()
    {
        // Each part a node, a mesh and an accessor of its own. A lookup that copied the document's lists would take 20 bytes and more
        // for every part, for every part.
        const int Parts = 4000;
        var path = Write(Json(nodes: "[" + string.Join(",", Enumerable.Range(0, Parts).Select(i => $"{{\"mesh\":{i}}}")) + "]", scenes: "",
            meshes: "[" + string.Join(",", Enumerable.Range(0, Parts).Select(i => $"{{\"primitives\":[{{\"attributes\":{{\"POSITION\":{i}}}}}]}}")) + "]",
            accessors: "[" + string.Join(",", Enumerable.Repeat("""{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"}""", Parts)) + "]"));
        foreach (var options in new[] { GeometryReadOptions.AsStored, GeometryReadOptions.AsStored with { Import = new ModelImportRules(Parts) } })
        {
            var before = Allocations.Start();
            Assert.Equal(Parts, MeshIO.Load(path, options).Mesh!.TriangleCount);
            var allocated = Allocations.Since(before);
            Assert.True(allocated < 40_000_000, string.Create(CultureInfo.InvariantCulture, $"{allocated:N0} bytes allocated for {Parts:N0} parts"));
        }
    }

    [Fact]
    public void AnAccessorPastItsBufferIsRefusedBeforeMemoryIsTakenByEveryReader()
    {
        var path = Write(Json(accessors: Accessors.Replace("\"count\":3,\"type\":\"VEC3\"", "\"count\":200000000,\"type\":\"VEC3\"", StringComparison.Ordinal)));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var why = Assert.Throws<FormatException>(() => MeshIO.Load(path));
        Assert.Contains("reads past its buffer", why.Message, StringComparison.Ordinal);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 10_000_000);

        // The last element is held to the buffer to the byte: three points fit in its first 36 bytes, a fourth ends 6 past its 42.
        string Points(int count) => Write(Json(accessors: Accessors.Replace("\"count\":3,\"type\":\"VEC3\"",
            string.Create(CultureInfo.InvariantCulture, $"\"count\":{count},\"type\":\"VEC3\""), StringComparison.Ordinal)));
        IsTheTriangle(Plain(Points(3)));
        Assert.Contains("reads past its buffer", Assert.Throws<FormatException>(() => MeshIO.Load(Points(4))).Message, StringComparison.Ordinal);
        Assert.Contains("cannot be held", Assert.Throws<FormatException>(() => MeshIO.Load(Points(-1))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAccessorWithNoBufferViewStillReadsAsZeros()
    {
        var path = Write(Json(accessors: """[{"componentType":5126,"count":3,"type":"VEC3"},{"bufferView":1,"componentType":5123,"count":3,"type":"SCALAR"}]"""));
        foreach (var m in new[] { Plain(path), Import(path) })
        {
            Assert.Equal(new float[9], m.Positions);
            Assert.Equal([0u, 1, 2], m.Indices);
        }
    }

    [Fact]
    public async Task AGlbChunkThatClaimsToBeLongerThanTheFileIsRefusedByEveryReader()
    {
        // A chunk of an unknown kind, 4 294 967 288 bytes long, which read as a signed number is −8: the step past it would be none.
        byte[] glb = [.. "glTF"u8, 2, 0, 0, 0, 28, 0, 0, 0, 0xF8, 0xFF, 0xFF, 0xFF, .. "JUNK"u8, 0, 0, 0, 0, 0, 0, 0, 0];
        var path = Path.Combine(Folder, "stage.glb");
        await File.WriteAllBytesAsync(path, glb);
        var read = Task.Run(() => MeshIO.Load(path));
        var why = await Assert.ThrowsAsync<FormatException>(() => read.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Contains("runs past the file", why.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnImportsReadStopsWhenItIsToldTo()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => MeshIO.Load(Write(Json()), Importing, stop.Token));
    }

    [Fact]
    public void AModelImportedWithTheRulesIsTheOneReadWithoutThem()
    {
        // Normals, UVs, indices and a mirrored, turned, scaled node under a moved parent.
        var cube = Primitives.Box(2, 3, 4);
        var bytes = MeshIO.WriteGlb(cube);
        var path = Path.Combine(Folder, "cube.glb");
        File.WriteAllBytes(path, bytes);
        var many = GeometryReadOptions.AsStored with { Import = new ModelImportRules(1_000_000) };
        var plain = Plain(path);
        var strict = MeshIO.Load(path, many).Mesh!;
        Assert.Equal(plain.Positions, strict.Positions);
        Assert.Equal(plain.Normals, strict.Normals);
        Assert.Equal(plain.Uvs, strict.Uvs);
        Assert.Equal(plain.Indices, strict.Indices);
        Assert.Equal(cube.TriangleCount, strict.TriangleCount);

        var placed = Write(Json(nodes: """[{"children":[1],"translation":[10,0,0]},{"mesh":0,"scale":[-2,2,2],"rotation":[0,0.70710677,0,0.70710677]}]"""));
        Assert.Equal(Plain(placed).Positions, Import(placed).Positions);
        Assert.Equal([0u, 2, 1], Import(placed).Indices);
    }
}
