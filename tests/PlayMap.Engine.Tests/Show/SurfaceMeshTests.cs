using System.Text.Json.Nodes;
using PlayMap.Core.Bus;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Preflight;
using PlayMap.Engine.Show;

namespace PlayMap.Engine.Tests.Show;

/// <summary>A surface whose mesh did not load is not drawn: preflight says so by its name, STATE says why, and neither names a folder of the
/// machine.</summary>
public sealed class SurfaceMeshTests
{
    internal static Project WithSurfaces(string path)
    {
        var p = Project.CreateDefault("Meshes");
        var projector = new Projector("pj_1", "Left", Intrinsics.FromThrowRatio(1920, 1080, 1.5, 0, 0.5), LensDistortion.None,
            Pose.LookAt(new Vec3d(0, 1.5, -6), new Vec3d(0, 1.5, 0), Vec3d.UnitY), 12000, "#FF8800", false, [], SolveLocks.None, 0.8);
        MeshAsset Mesh(string id, string name, MeshOrigin origin, string file, string primitive) =>
            new(id, name, origin, file, "", primitive, ParamSet.Empty, 0, 0);
        Surface On(string id, string name, string mesh) => new(id, name, mesh, Transform3.Identity, [],
            new SurfaceContent(SurfaceMapping.Uv, SourceRef.Generator("gn_testcard"), new RectD(0, 0, 1, 1), null), 1, [], true, false, "#808080", []);
        return p with
        {
            Stage = p.Stage with
            {
                Projectors = [projector],
                Meshes = [Mesh("ms_wall", "Wall", MeshOrigin.Primitive, "", "plane"), Mesh("ms_statue", "Statue", MeshOrigin.Imported, path, "")],
                Surfaces = [On("sf_wall", "Back wall", "ms_wall"), On("sf_statue", "The statue", "ms_statue")],
            },
            Outputs = [p.Outputs[0] with { Mode = OutputMode.Projector, ProjectorId = projector.Id }],
        };
    }

    private static async Task<List<PreflightRow>> Rows(ShowRig rig)
    {
        var rows = new List<PreflightRow>();
        foreach (var check in rig.Engine.PreflightChecks)
            rows.AddRange(await check.RunAsync(new PreflightContext(rig.Engine, PreflightDepth.Quick, false), CancellationToken.None));
        return rows;
    }

    [Fact]
    public async Task ASurfaceWhoseMeshDidNotLoadIsRedInPreflight()
    {
        await using var rig = new ShowRig(WithSurfaces("/nowhere/models/statue.obj"));
        var rows = await Rows(rig);
        var row = Assert.Single(rows, r => r.Item == "The statue");
        Assert.Equal(Light.Red, row.Light);
        Assert.DoesNotContain(rows, r => r.Item == "Back wall" && r.Light == Light.Red);
    }

    /// <summary>What the desk and other programs read: STATE names the mesh and the file, the folder is in no word of it, and a file put back is
    /// read when the show is opened again.</summary>
    [Fact]
    public async Task StateSaysWhyAndAFilePutBackIsReadWithTheShow()
    {
        var folder = Directory.CreateTempSubdirectory("playmap-meshes-");
        try
        {
            var file = Path.Combine(folder.FullName, "models", "statue.obj");
            await using var rig = new ShowRig(WithSurfaces(file));
            var told = 0;
            rig.Engine.StateChanged += _ => told++;
            Assert.Contains(await Rows(rig), r => r is { Item: "The statue", Light: Light.Red } && r.Note.Contains("statue.obj is missing", StringComparison.Ordinal)
                && !r.Note.Contains(folder.FullName, StringComparison.Ordinal));
            Assert.Equal(1, told);
            Assert.Equal([("ms_statue", "Statue", "Statue's file statue.obj is missing")], Unloaded(rig));

            var show = Path.Combine(folder.FullName, "show.playmap.json");
            await rig.Ok("PROJECT SAVE " + show);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            PlayMap.Core.Storage.DurableFile.WriteAllText(file, "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
            await rig.Ok("PROJECT OPEN " + show);
            Assert.DoesNotContain(await Rows(rig), r => r.Section == "surfaces" && r.Light != Light.Green);
            Assert.Empty(Unloaded(rig));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>tests/fixtures/state/surfaces.json is STATE's word on a mesh that could not be loaded, as the desk's tests and its card read it.</summary>
    [Fact]
    public async Task TheUnloadedMeshIsTheCommittedFixture()
    {
        await using var rig = new ShowRig(WithSurfaces("/nowhere/models/statue.obj"));
        await Rows(rig);
        var fixture = new JsonObject
        {
            ["stage"] = new JsonObject { ["unloaded"] = JsonNode.Parse(rig.State().GetProperty("stage").GetProperty("unloaded").GetRawText()) },
        }.ToJsonString(FixtureJson.Indented) + "\n";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(dir!.FullName, "tests", "fixtures", "state")))
            dir = dir.Parent;
        var path = Path.Combine(dir.FullName, "tests", "fixtures", "state", "surfaces.json");
        if (Environment.GetEnvironmentVariable("PLAYMAP_WRITE_FIXTURES") == "1")
            PlayMap.Core.Storage.DurableFile.WriteAllText(path, fixture);
        Assert.Equal(PlayMap.Core.Storage.DurableFile.ReadAllText(path).ReplaceLineEndings("\n"), fixture);
    }

    private static (string, string, string)[] Unloaded(ShowRig rig)
    {
        var stage = rig.State().GetProperty("stage");
        return [.. stage.GetProperty("unloaded").EnumerateArray()
            .Select(m => (m.GetProperty("mesh").GetString()!, m.GetProperty("name").GetString()!, m.GetProperty("words").GetString()!))];
    }
}
