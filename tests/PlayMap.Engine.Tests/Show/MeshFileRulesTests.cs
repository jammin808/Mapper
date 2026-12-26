using System.Globalization;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;

namespace PlayMap.Engine.Tests.Show;

/// <summary>Whichever road names a mesh's file, the file is held to the import's rules: a line is refused with the reason where that is known
/// while it waits, and what is not is found by the load, which leaves the surface saying why it has no mesh.</summary>
public sealed class MeshFileRulesTests
{
    private const string Wall = "v 0 0 0\nv 2 0 0\nv 0 1 0\nf 1 2 3\n";

    /// <summary>A glTF of one triangle whose places are in the file <paramref name="buffer"/>.</summary>
    private static string Gltf(string buffer) =>
        "{\"asset\":{\"version\":\"2.0\"},\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0}}]}],\"buffers\":[{\"byteLength\":36,\"uri\":\""
        + buffer + "\"}],\"bufferViews\":[{\"buffer\":0,\"byteLength\":36}],\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"}]}";

    private static byte[] Corners() => [.. new float[] { 0, 0, 0, 2, 0, 0, 0, 1, 0 }.SelectMany(BitConverter.GetBytes)];

    private static async Task<SiteRig> WithFiles()
    {
        var rig = new SiteRig(services: s => s with { ProjectFolder = Path.Combine(s.ProjectFolder!, "show") });
        Directory.CreateDirectory(rig.File("show/meshes"));
        Directory.CreateDirectory(rig.File("show/shared"));
        await File.WriteAllBytesAsync(rig.File("secret.bin"), Corners());
        await File.WriteAllBytesAsync(rig.File("show/shared/tri.bin"), Corners());
        await File.WriteAllBytesAsync(rig.File("show/meshes/tri.bin"), Corners());
        await File.WriteAllTextAsync(rig.File("show/meshes/wall.obj"), Wall);
        await File.WriteAllTextAsync(rig.File("show/meshes/own.gltf"), Gltf("tri.bin"));
        await File.WriteAllTextAsync(rig.File("show/meshes/beside.gltf"), Gltf("../shared/tri.bin"));
        await File.WriteAllTextAsync(rig.File("show/meshes/reach.gltf"), Gltf("../../secret.bin"));
        await File.WriteAllTextAsync(rig.File("show/meshes/lost.obj"), "v nan 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
        await File.WriteAllTextAsync(rig.File("show/meshes/hall.xyz"), "0 0 0\n1 0 0\n");
        // Three thousand triangles placed four thousand times, in 60 kilobytes: more than any model may bring.
        await File.WriteAllTextAsync(rig.File("show/meshes/many.gltf"), "{\"asset\":{\"version\":\"2.0\"},\"nodes\":[" + string.Join(',', Enumerable.Repeat("{\"mesh\":0}", 4000))
            + "],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0}}]}],\"accessors\":[{\"componentType\":5126,\"count\":9000,\"type\":\"VEC3\"}]}");
        return rig;
    }

    private static string Add(string file) => $"ADD mesh {{\"name\":\"Wall\",\"origin\":\"Imported\",\"path\":\"{file}\"}}";

    public static TheoryData<string, string> Unsafe => new()
    {
        { "meshes/reach.gltf", "Wall's file reach.gltf: the glTF names its buffer outside its folder, '../../secret.bin'" },
        { "meshes/many.gltf", "Wall's file many.gltf: The glTF places more than 10,000,000 triangles" },
        { "meshes/lost.obj", "Wall's file lost.obj: every triangle of the model uses a vertex that has no finite place" },
        { "meshes/hall.xyz", "Wall: hall.xyz holds no triangles" },
    };

    [Theory]
    [MemberData(nameof(Unsafe))]
    public async Task ALineThatNamesAnUnsafeFileIsRefusedWithTheReason(string file, string why)
    {
        await using var rig = await WithFiles();
        var before = rig.Engine.Store.Project;
        Assert.StartsWith(why, await rig.Refused(Add(file)), StringComparison.Ordinal);
        Assert.Same(before, rig.Engine.Store.Project);

        var id = await rig.Ok(Add("meshes/wall.obj"));
        var good = rig.Engine.Store.Project;
        Assert.StartsWith(why, await rig.Refused($"SET {id} path \"{file}\""), StringComparison.Ordinal);
        Assert.StartsWith(why, await rig.Refused($"SET {id} PATH \"{file}\""), StringComparison.Ordinal);
        Assert.Same(good, rig.Engine.Store.Project);

        // A primitive that is told it is a file is one from then on.
        var plane = await rig.Ok($"ADD mesh {{\"name\":\"Wall\",\"path\":\"{file}\"}}");
        Assert.StartsWith(why, await rig.Refused($"SET {plane} origin \"Imported\""), StringComparison.Ordinal);
        Assert.Equal(0, rig.Engine.Meshes.Loads);
    }

    /// <summary>A project's file, an undo and a redo carry what no line was asked of: the load holds it, and the show goes on without it.</summary>
    [Theory]
    [MemberData(nameof(Unsafe))]
    public async Task AProjectThatNamesAnUnsafeFileOpensAndItsSurfaceSaysWhy(string file, string why)
    {
        MeshAsset Named(string id, string path) => new(id, "Wall", MeshOrigin.Imported, path, "", "", ParamSet.Empty, 3, 1);
        await using var rig = await WithFiles();
        await using var saver = new SiteRig(Project.CreateDefault("Show").WithStage(st => st with { Meshes = [Named("ms_bad", file), Named("ms_good", "meshes/wall.obj")] }));
        var show = rig.File("show/show.playmap");
        await saver.Ok($"PROJECT SAVE {WireGrammar.Quote(show)}");
        await rig.Ok($"PROJECT OPEN {WireGrammar.Quote(show)}");

        var stage = rig.Engine.Store.Project.Stage;
        Assert.Null(rig.Engine.Meshes.Get(stage.Meshes[0]));
        Assert.StartsWith(why, rig.Engine.Meshes.Problem(stage.Meshes[0]), StringComparison.Ordinal);
        Assert.Equal(1, rig.Engine.Meshes.Get(stage.Meshes[1])!.TriangleCount);

        // Its other fields are still a person's to change, and the way back to it is held as it was.
        await rig.Ok("SET ms_bad name \"Old wall\"");
        await rig.Ok("SET ms_bad path \"meshes/wall.obj\"");
        Assert.NotNull(rig.Engine.Meshes.Get(rig.Engine.Store.Project.FindMesh("ms_bad")!));
        await rig.Ok("UNDO");
        Assert.Equal(file, rig.Engine.Store.Project.FindMesh("ms_bad")!.Path);
        Assert.Null(rig.Engine.Meshes.Get(rig.Engine.Store.Project.FindMesh("ms_bad")!));
    }

    [Fact]
    public async Task AGltfOfTheShowsReachesTheShowsFolderAndALineNamesOneThatKeepsToItsOwn()
    {
        await using var rig = await WithFiles();
        var own = await rig.Ok(Add("meshes/own.gltf"));
        Assert.Equal([0f, 0, 0, 2, 0, 0, 0, 1, 0], rig.Engine.Meshes.Get(rig.Engine.Store.Project.FindMesh(own)!)!.Positions);
        Assert.Contains("a mesh reads only the files in its own folder", await rig.Refused(Add("meshes/beside.gltf")), StringComparison.Ordinal);
        Assert.NotNull(rig.Engine.Meshes.Get(new MeshAsset("ms_beside", "Wall", MeshOrigin.Imported, "meshes/beside.gltf", "", "", ParamSet.Empty, 3, 1)));
    }

    [Fact]
    public async Task AFileThatIsStillToComeIsTakenAndJudgedWhenItIsThere()
    {
        await using var rig = await WithFiles();
        var id = await rig.Ok(Add("meshes/later.gltf"));
        MeshAsset Asset() => rig.Engine.Store.Project.FindMesh(id)!;
        Assert.Null(rig.Engine.Meshes.Get(Asset()));
        Assert.Equal("Wall's file later.gltf is missing", rig.Engine.Meshes.Problem(Asset()));
        File.Copy(rig.File("show/meshes/reach.gltf"), rig.File("show/meshes/later.gltf"));
        rig.Engine.Meshes.ForgetFailed();
        Assert.Null(rig.Engine.Meshes.Get(Asset()));
        Assert.Contains("outside its folder", rig.Engine.Meshes.Problem(Asset()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileTooLargeToJudgeWhileALineWaitsIsJudgedWhereItIsLoaded()
    {
        await using var rig = await WithFiles();
        // Every triangle uses the vertex with no place, which only the file's end tells.
        await File.WriteAllTextAsync(rig.File("show/meshes/large.obj"), string.Concat(Enumerable.Repeat("v 1 0 0\n", 100_000))
            + "v nan 0 0\n" + string.Concat(Enumerable.Range(1, 1000).Select(i => string.Create(CultureInfo.InvariantCulture, $"f {i} {i + 1} 100001\n"))));
        var id = await rig.Ok(Add("meshes/large.obj"));
        Assert.Equal(0, rig.Engine.Meshes.Loads);
        var asset = rig.Engine.Store.Project.FindMesh(id)!;
        Assert.Null(rig.Engine.Meshes.Get(asset));
        Assert.Equal("Wall's file large.obj: every triangle of the model uses a vertex that has no finite place", rig.Engine.Meshes.Problem(asset));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"buffers\":[{\"uri\":\"tri.bin\"}],\"bufferViews\":7,\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0}}]}],\"accessors\":[{}]}")]
    [InlineData("{\"asset\":")]
    public async Task ADamagedFileIsAReasonAndNeverAFault(string json)
    {
        await using var rig = await WithFiles();
        await File.WriteAllTextAsync(rig.File("show/meshes/bad.gltf"), json);
        Assert.StartsWith("Wall", await rig.Refused(Add("meshes/bad.gltf")), StringComparison.Ordinal);
        var asset = new MeshAsset("ms_bad", "Wall", MeshOrigin.Imported, "meshes/bad.gltf", "", "", ParamSet.Empty, 3, 1);
        Assert.Null(rig.Engine.Meshes.Get(asset));
        Assert.StartsWith("Wall", rig.Engine.Meshes.Problem(asset), StringComparison.Ordinal);
    }
}
