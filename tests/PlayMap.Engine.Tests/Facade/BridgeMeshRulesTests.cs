using System.Buffers.Binary;
using System.Globalization;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Scanning;

namespace PlayMap.Engine.Tests.Facade;

/// <summary>A scan's bridge reads the mesh files a show names by the rules the stage reads them by: what the stage refuses is not bridged
/// into, and what it takes is, at the same places.</summary>
public sealed class BridgeMeshRulesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "playmap-bridgerules-" + Guid.NewGuid().ToString("N")[..10]);

    private string Show => Path.Combine(_root, "show");

    public BridgeMeshRulesTests() => Directory.CreateDirectory(Path.Combine(Show, "meshes"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A triangle of a glTF whose corners are in the file at <paramref name="uri"/>.</summary>
    private void Gltf(string name, string uri)
    {
        var bytes = new byte[42];
        float[] places = [0, 0, 0, 1, 0, 0, 0, 1, 0];
        for (var i = 0; i < places.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), places[i]);
        for (var i = 0; i < 3; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(36 + i * 2), (ushort)i);
        var at = Path.GetFullPath(Path.Combine(Show, "meshes", uri));
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        File.WriteAllBytes(at, bytes);
        File.WriteAllText(Path.Combine(Show, "meshes", name), $$"""
            {"asset":{"version":"2.0"},"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],"meshes":[{"primitives":[{"attributes":{"POSITION":0},"indices":1}]}],
             "buffers":[{"byteLength":42,"uri":"{{uri}}"}],"bufferViews":[{"buffer":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":6}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"},{"bufferView":1,"componentType":5123,"count":3,"type":"SCALAR"}]}
            """);
    }

    private static Project Stage(params string[] paths)
    {
        var p = Project.CreateDefault("Bridge");
        string Id(string prefix, int i) => string.Create(CultureInfo.InvariantCulture, $"{prefix}_{i}");
        return p with
        {
            Stage = p.Stage with
            {
                Meshes = [.. paths.Select((path, i) => new MeshAsset(Id("ms", i), "Wall", MeshOrigin.Imported, path, "", "", ParamSet.Empty, 3, 1))],
                Surfaces = [.. paths.Select((_, i) => new Surface(Id("sf", i), "Wall", Id("ms", i), Transform3.Identity, [], SurfaceContent.Empty, 1, [], true, false, "#FFFFFF", []))],
            },
        };
    }

    [Fact]
    public void AMeshTheStageRefusesIsNotBridgedInto()
    {
        Gltf("outside.gltf", "../../elsewhere/tri.bin");
        Gltf("wall.gltf", "wall.bin");
        var refused = Stage("meshes/outside.gltf");
        var meshes = new StageMeshes(() => Show);
        Assert.Null(meshes.Get(refused.Stage.Meshes[0]));
        Assert.Contains("outside its folder", meshes.Problem(refused.Stage.Meshes[0]), StringComparison.Ordinal);
        // Whatever the show says of where it came from: a scan's mesh on the stage is held to the same rules.
        var scanned = refused.Stage.Meshes[0] with { Id = "ms_scan", Origin = MeshOrigin.Scanned };
        Assert.Null(meshes.Get(scanned));
        Assert.Contains("outside its folder", meshes.Problem(scanned), StringComparison.Ordinal);
        Assert.Null(BridgeModel.Of(refused, Show));
        // Beside one that is taken it is left out, as a mesh that cannot be read is.
        Assert.Equal(1, BridgeModel.Of(Stage("meshes/outside.gltf", "meshes/wall.gltf", "meshes/missing.ply"), Show)!.Mesh.TriangleCount);
    }

    [Fact]
    public void AMeshTheStageTakesIsBridgedInto()
    {
        // A saved show's glTF may name what lies elsewhere in the show's own folder.
        Gltf("shared.gltf", "../shared/tri.bin");
        Assert.Equal(1, BridgeModel.Of(Stage("meshes/shared.gltf"), Show)!.Mesh.TriangleCount);
        // A path from the root is that file, wherever the show lies.
        Gltf("wall.gltf", "wall.bin");
        Assert.Equal(1, BridgeModel.Of(Stage(Path.Combine(Show, "meshes", "wall.gltf")), Path.Combine(_root, "other"))!.Mesh.TriangleCount);
    }

    /// <summary>A vertex with no finite place covers nothing, on the stage and in the bridge.</summary>
    [Fact]
    public void AVertexWithNoFinitePlaceCoversNothing()
    {
        var mesh = new MeshData([0, 0, 0, 1, 0, 0, 0, 1, 0, float.NaN, 0, 0], [], [], [0, 1, 2, 0, 1, 3]);
        using (var s = File.Create(Path.Combine(Show, "meshes", "nan.ply")))
            MeshIO.WritePly(s, mesh);
        var world = BridgeModel.Of(Stage("meshes/nan.ply"), Show)!.Mesh;
        Assert.All(Enumerable.Range(0, world.VertexCount), i => Assert.True(double.IsFinite(world.Position(i).Length)));
    }
}
