using System.Buffers.Binary;
using System.Globalization;
using PlayMap.Core.Geometry;

namespace PlayMap.Core.Tests.Facade;

/// <summary>The file a show's mesh names is held to an import's rules, whichever line or project named it: a glTF reads the files in its own
/// folder, or in the show's, and no others; no file is larger than the most taken; and no place is without an end. What was made on a mesh
/// names its triangles by their numbers, so a good one reads number for number as it always did.</summary>
public sealed class ShowMeshFileTests : IDisposable
{
    private static readonly ModelImportRules Rules = new(1000);

    private readonly string _root = Directory.CreateTempSubdirectory("playmap-show-mesh-").FullName;

    private string Show => Path.Combine(_root, "show");

    private string Folder => Path.Combine(Show, "meshes");

    public ShowMeshFileTests() => Directory.CreateDirectory(Folder);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Corners as floats, then the numbers of each three as 16-bit ones.</summary>
    private static byte[] Buffer(float[] places, ushort[] corners)
    {
        var bytes = new byte[places.Length * 4 + corners.Length * 2];
        for (var i = 0; i < places.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), places[i]);
        for (var i = 0; i < corners.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(places.Length * 4 + i * 2), corners[i]);
        return bytes;
    }

    private static readonly byte[] Triangle = Buffer([0, 0, 0, 1, 0, 0, 0, 1, 0], [0, 1, 2]);

    private string Gltf(string uri, int vertices = 3, int corners = 3, string nodes = """[{"mesh":0}]""", string extra = "",
        string primitives = """{"attributes":{"POSITION":0},"indices":1}""") =>
        Write("wall.gltf", "{\"asset\":{\"version\":\"2.0\"},\"scenes\":[{\"nodes\":[0]}],\"nodes\":" + nodes + ",\"meshes\":[{\"primitives\":[" + primitives
            + string.Create(CultureInfo.InvariantCulture, $"]}}],\"buffers\":[{{\"byteLength\":{vertices * 12 + corners * 2},\"uri\":\"{uri}\"}}],\"bufferViews\":[{{\"buffer\":0,\"byteLength\":{vertices * 12}}},")
            + string.Create(CultureInfo.InvariantCulture, $"{{\"buffer\":0,\"byteOffset\":{vertices * 12},\"byteLength\":{corners * 2}}}],\"accessors\":[{{\"bufferView\":0,\"componentType\":5126,\"count\":{vertices},\"type\":\"VEC3\"}},")
            + string.Create(CultureInfo.InvariantCulture, $"{{\"bufferView\":1,\"componentType\":5123,\"count\":{corners},\"type\":\"SCALAR\"}}]") + extra + "}");

    private string Write(string name, string text)
    {
        var path = Path.Combine(Folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Inline(byte[] bytes) => "data:application/octet-stream;base64," + Convert.ToBase64String(bytes);

    private MeshData Read(string path) => MeshIO.LoadOfShow(path, Rules, Show).Mesh!;

    private string Refused(string path) => Assert.ThrowsAny<FormatException>(() => MeshIO.LoadOfShow(path, Rules, Show)).Message;

    [Fact]
    public void AGltfReadsWhatLiesInItsOwnFolderOrElsewhereInTheShows()
    {
        Directory.CreateDirectory(Path.Combine(Show, "shared"));
        foreach (var at in new[] { "meshes/tri.bin", "shared/tri.bin", "../secret.bin" })
            File.WriteAllBytes(Path.Combine(Show, at), Triangle);
        Assert.Equal([0u, 1, 2], Read(Gltf("tri.bin")).Indices);
        var beside = Gltf("../shared/tri.bin");
        Assert.Equal([0u, 1, 2], Read(beside).Indices);
        // The show's folder is a reach of the show's own files: a file that lies elsewhere has its own folder alone, and so has one while the show has none.
        Assert.Contains("outside its folder, '../shared/tri.bin'", Assert.Throws<FormatException>(() => MeshIO.LoadOfShow(beside, Rules, null)).Message, StringComparison.Ordinal);
        Assert.Contains("outside its folder", Assert.Throws<FormatException>(() => MeshIO.LoadOfShow(beside, Rules, Path.Combine(_root, "sho"))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../../secret.bin", "outside its folder")]
    [InlineData("..%2F..%2Fsecret.bin", "outside its folder")]
    [InlineData("../../shows/secret.bin", "outside its folder")]
    [InlineData("/etc/hostname", "an absolute path or an address")]
    [InlineData("file:///etc/hostname", "an absolute path or an address")]
    [InlineData("//host/share/tri.bin", "an absolute path or an address")]
    public void AGltfReachesNoFileOutsideTheShow(string uri, string why)
    {
        File.WriteAllBytes(Path.Combine(_root, "secret.bin"), Triangle);
        Directory.CreateDirectory(Path.Combine(_root, "shows"));
        File.WriteAllBytes(Path.Combine(_root, "shows", "secret.bin"), Triangle);
        var path = Gltf(uri);
        Assert.Contains(why, Refused(path), StringComparison.Ordinal);
        Assert.Contains(why, Assert.ThrowsAny<FormatException>(() => MeshIO.LoadOfShowAtOnce(path, Rules)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AGltfFollowsNoLinkOutOfTheShow()
    {
        File.WriteAllBytes(Path.Combine(_root, "secret.bin"), Triangle);
        try
        {
            File.CreateSymbolicLink(Path.Combine(Folder, "own.bin"), Path.Combine(_root, "secret.bin"));
            Directory.CreateSymbolicLink(Path.Combine(Show, "shared"), _root);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            // Windows gives a link's making to an administrator or to developer mode; where it is not given there is no link to follow.
            return;
        }
        Assert.Contains("through a link, 'own.bin'", Refused(Gltf("own.bin")), StringComparison.Ordinal);
        Assert.Contains("through a link, 'shared'", Refused(Gltf("../shared/secret.bin")), StringComparison.Ordinal);
    }

    /// <summary>What an import refuses or takes in otherwise for its look, its nodes or its shared vertices: a show's mesh is the one it was.</summary>
    [Fact]
    public void AGoodMeshReadsNumberForNumberAsItAlwaysDid()
    {
        const string Nodes = """[{"children":[1,1]},{"mesh":0,"translation":[1,0,0]}]""";
        const string Shared = """{"attributes":{"POSITION":0},"indices":1},{"attributes":{"POSITION":0},"indices":1}""";
        var gltf = Gltf(Inline(Triangle), nodes: Nodes, primitives: Shared, extra: ",\"extensionsRequired\":[\"KHR_texture_transform\",\"MADE_up\"]");
        var obj = Write("wall.obj", "v 0 0 0\nv 1 0 0\nv 0 1 0\nv 1 1 0\nf 1 2 3\nf 2 4 3\n");
        var flat = Write("flat.ply", "ply\nformat ascii 1.0\nelement vertex 3\nproperty float x\nproperty float y\nelement face 1\nproperty list uchar int vertex_indices\nend_header\n0 0\n1 0\n0 1\n3 0 1 2\n");
        foreach (var path in new[] { gltf, obj, flat })
        {
            var was = MeshIO.Load(path).Mesh!;
            var now = Read(path);
            Assert.Equal(was.Positions, now.Positions);
            Assert.Equal(was.Normals, now.Normals);
            Assert.Equal(was.Uvs, now.Uvs);
            Assert.Equal(was.Indices, now.Indices);
            Assert.Equal(was.Indices, MeshIO.LoadOfShowAtOnce(path, Rules)!.Mesh!.Indices);
        }
        Assert.Equal(12, Read(gltf).VertexCount);
    }

    [Fact]
    public void NoFileBringsMoreThanTheMostTaken()
    {
        var corners = new ushort[3 * 600];
        var twice = Gltf(Inline(Buffer([0, 0, 0, 1, 0, 0, 0, 1, 0], corners)), corners: corners.Length, nodes: """[{"mesh":0,"children":[1]},{"mesh":0}]""");
        Assert.Contains("more than 1,000 triangles", Refused(twice), StringComparison.Ordinal);
        Assert.Contains("more than 1,000 triangles", Assert.Throws<FormatException>(() => MeshIO.LoadOfShowAtOnce(twice, Rules)).Message, StringComparison.Ordinal);

        var faces = string.Concat(Enumerable.Repeat("f 1 2 3\n", 1001));
        Assert.Contains("1,000", Refused(Write("large.obj", "v 0 0 0\nv 1 0 0\nv 0 1 0\n" + faces)), StringComparison.Ordinal);
        const string Header = "ply\nformat ascii 1.0\nelement vertex 3\nproperty float x\nproperty float y\n";
        var list = "element face 1001\nproperty list uchar int vertex_indices\nend_header\n";
        var three = string.Concat(Enumerable.Repeat("3 0 1 2\n", 1001));
        Assert.Contains("1,000", Refused(Write("large.ply", Header + "property float z\n" + list + "0 0 0\n1 0 0\n0 1 0\n" + three)), StringComparison.Ordinal);
        Assert.Contains("1,000", Refused(Write("flat.ply", Header + list + "0 0\n1 0\n0 1\n" + three)), StringComparison.Ordinal);
    }

    [Fact]
    public void AVertexWithNoPlaceTakesNoOtherItsNumber()
    {
        var part = Buffer([0, 0, 0, float.NaN, 0, 0, 1, 0, 0, 0, 1, 0, 0, float.PositiveInfinity, 0], [0, 1, 2, 0, 2, 3, 4, 2, 3]);
        var path = Gltf(Inline(part), vertices: 5, corners: 9);
        foreach (var mesh in new[] { Read(path), MeshIO.LoadOfShowAtOnce(path, Rules)!.Mesh! })
        {
            Assert.All(mesh.Positions, p => Assert.True(float.IsFinite(p)));
            Assert.Equal(5, mesh.VertexCount);
            Assert.Equal([0u, 0, 0, 0, 2, 3, 0, 0, 0], mesh.Indices);
        }
        Assert.Contains("no finite place", Refused(Write("none.obj", "v nan 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NodesThatDoubleAtEachStepEndTheRead()
    {
        // Sixty steps down of two each: more nodes than any machine reaches, in a file of two kilobytes.
        var nodes = "[" + string.Join(',', Enumerable.Range(0, 60).Select(i => string.Create(CultureInfo.InvariantCulture, $"{{\"children\":[{i + 1},{i + 1}]}}"))) + ",{}]";
        var path = Gltf(Inline(Triangle), nodes: nodes);
        var why = await Task.Run(() => Refused(path)).WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Contains("a node has one parent and is in no loop", why, StringComparison.Ordinal);
        // Where nothing may wait, it is left to the load.
        Assert.Null(await Task.Run(() => MeshIO.LoadOfShowAtOnce(path, Rules)).WaitAsync(TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void WhatCannotBeToldInAMomentIsLeftToTheLoad()
    {
        // A file of its own that is not there yet; one whose buffer is large; and a plain file that is.
        Assert.Null(MeshIO.LoadOfShowAtOnce(Gltf("later.bin"), Rules));
        Assert.Contains("is not there", Refused(Path.Combine(Folder, "wall.gltf")), StringComparison.Ordinal);
        File.WriteAllBytes(Path.Combine(Folder, "tri.bin"), [.. Triangle, .. new byte[1 << 20]]);
        var large = Gltf("tri.bin");
        Assert.Null(MeshIO.LoadOfShowAtOnce(large, Rules));
        Assert.Equal(1, Read(large).TriangleCount);
        var padded = Write("padded.obj", "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n" + string.Concat(Enumerable.Repeat("# nothing\n", 20_000)));
        Assert.Null(MeshIO.LoadOfShowAtOnce(padded, Rules));
        Assert.Equal(1, Read(padded).TriangleCount);
    }

    [Fact]
    public void ACloudOrAnEmptyFileIsNoMesh()
    {
        Assert.Null(MeshIO.LoadOfShow(Write("hall.xyz", "0 0 0\n1 0 0\n"), Rules, Show).Mesh);
        Assert.Null(MeshIO.LoadOfShowAtOnce(Path.Combine(Folder, "hall.xyz"), Rules)!.Mesh);
        foreach (var name in new[] { "none.obj", "none.gltf", "none.ply" })
        {
            Assert.Equal("it is empty", Refused(Write(name, "")));
            Assert.Equal("it is empty", Assert.Throws<FormatException>(() => MeshIO.LoadOfShowAtOnce(Path.Combine(Folder, name), Rules)).Message);
        }
    }

    /// <summary>A mesh may have thirty million vertices, and a float holds whole numbers only to 16,777,216.</summary>
    [Fact]
    public void EveryVertexOfALargeMeshIsNamedByItsOwnNumber()
    {
        const int Count = 16_777_220;
        var corners = new byte[12];
        foreach (var (at, vertex) in new[] { 0u, 16_777_217u, 16_777_219u }.Index())
            BinaryPrimitives.WriteUInt32LittleEndian(corners.AsSpan(at * 4), vertex);
        // Places that no buffer holds are zeros, and cost the file nothing.
        var path = Write("large.gltf", "{\"asset\":{\"version\":\"2.0\"},\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0},\"indices\":1}]}],"
            + "\"buffers\":[{\"byteLength\":12,\"uri\":\"" + Inline(corners) + "\"}],\"bufferViews\":[{\"buffer\":0,\"byteLength\":12}],"
            + string.Create(CultureInfo.InvariantCulture, $"\"accessors\":[{{\"componentType\":5126,\"count\":{Count},\"type\":\"VEC3\"}},{{\"bufferView\":0,\"componentType\":5125,\"count\":3,\"type\":\"SCALAR\"}}]}}"));
        Assert.Equal([0u, 16_777_217u, 16_777_219u], MeshIO.LoadOfShow(path, new ModelImportRules(10_000_000), Show).Mesh!.Indices);
    }
}
