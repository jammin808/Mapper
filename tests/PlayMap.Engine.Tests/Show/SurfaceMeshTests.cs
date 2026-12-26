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
            folder.DeleteClosed();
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

    /// <summary>A mesh named by a path beside a show with no folder of its own yet: saving the show gives it one, and the mesh is read from
    /// there. Until then no word asks for a file that may be where it should.</summary>
    [Fact]
    public async Task AMeshBesideAShowIsReadOnceTheShowIsSaved()
    {
        var folder = Directory.CreateTempSubdirectory("playmap-meshes-");
        try
        {
            PlayMap.Core.Storage.DurableFile.WriteAllText(Path.Combine(folder.FullName, "statue.obj"), "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
            await using var rig = new ShowRig(WithSurfaces("statue.obj"));
            Assert.Equal("Statue's file statue.obj is relative and the project has no folder yet — save the project first, or give the surface another mesh",
                Assert.Single(await Rows(rig), r => r.Item == "The statue").Note);
            await rig.Ok("PROJECT SAVE " + Path.Combine(folder.FullName, "show.playmap.json"));
            Assert.Empty(Unloaded(rig));
            Assert.DoesNotContain(await Rows(rig), r => r.Section == "surfaces" && r.Light != Light.Green);
            Assert.Empty(Unloaded(rig));
        }
        finally
        {
            folder.DeleteClosed();
        }
    }

    /// <summary>A save that leaves the show in its folder says nothing new of a file that was not there: a mesh that could not be loaded is not
    /// read again at every save, whatever name the show is saved by.</summary>
    [Fact]
    public async Task ASaveInTheSameFolderReadsNoMeshAgain()
    {
        var folder = Directory.CreateTempSubdirectory("playmap-meshes-");
        try
        {
            await using var rig = new ShowRig(WithSurfaces("statue.obj"));
            await rig.Ok("PROJECT SAVE " + Path.Combine(folder.FullName, "show.playmap.json"));
            Assert.Contains(await Rows(rig), r => r is { Item: "The statue", Light: Light.Red });
            var loads = rig.Engine.Meshes.Loads;
            foreach (var name in new[] { "show.playmap.json", "another.playmap.json" })
            {
                await rig.Ok("PROJECT SAVE " + Path.Combine(folder.FullName, name));
                Assert.Single(Unloaded(rig));
                await Rows(rig);
                Assert.Equal(loads, rig.Engine.Meshes.Loads);
            }
            // Another folder is another place to look.
            await rig.Ok("PROJECT SAVE " + Path.Combine(folder.FullName, "away", "show.playmap.json"));
            await Rows(rig);
            Assert.Equal(loads + 1, rig.Engine.Meshes.Loads);
        }
        finally
        {
            folder.DeleteClosed();
        }
    }

    internal static (string, string, string)[] Unloaded(ShowRig rig) => Unloaded(rig.State());

    internal static (string, string, string)[] Unloaded(System.Text.Json.JsonElement state)
    {
        var stage = state.GetProperty("stage");
        return [.. stage.GetProperty("unloaded").EnumerateArray()
            .Select(m => (m.GetProperty("mesh").GetString()!, m.GetProperty("name").GetString()!, m.GetProperty("words").GetString()!))];
    }
}

/// <summary>A mesh that did not load is drawn as soon as its file can be read, by what a person does about it, with no preflight run.</summary>
[Collection("render host")]
public sealed class SurfaceMeshOnTheAirTests
{
    private const string Obj = "v -1 -1 0.5\nv 1 -1 0.5\nv 1 1 0.5\nv -1 1 0.5\nf 1 2 3\nf 1 3 4\n";

    [Theory]
    [InlineData("SET path")]
    [InlineData("PROJECT SAVE")]
    [InlineData("PROJECT OPEN")]
    public async Task AMeshThatDidNotLoadIsDrawnOnceItsFileIsThere(string by)
    {
        var folder = Directory.CreateTempSubdirectory("playmap-meshes-");
        try
        {
            var show = Path.Combine(folder.FullName, "show.playmap.json");
            var statue = Path.Combine(folder.FullName, "statue.obj");
            PlayMap.Core.Storage.DurableFile.WriteAllText(statue, Obj);
            var named = by == "PROJECT SAVE" ? "statue.obj" : Path.Combine(folder.FullName, "gone.obj");
            await using var rig = Rendering.HostRig.Start(SurfaceMeshTests.WithSurfaces(named));
            async Task<bool> DrawnAsync()
            {
                await rig.Host.Stage!.WhenSettledAsync(rig.Engine.Store.Current.Revision).WaitAsync(Rendering.HostRig.Patience);
                await rig.Read("op_1");
                return rig.Host.Stage.Mesh("ms_statue") is not null;
            }
            (string, string, string)[] Told() =>
                SurfaceMeshTests.Unloaded(System.Text.Json.JsonDocument.Parse(rig.Engine.State().Json).RootElement);

            await rig.Read("op_1");
            Assert.False(await DrawnAsync());
            Assert.Equal("ms_statue", Assert.Single(Told()).Item1);
            switch (by)
            {
                case "SET path":
                    await rig.Ok("SET ms_statue path " + System.Text.Json.JsonSerializer.Serialize(statue));
                    break;
                case "PROJECT SAVE":
                    await rig.Ok("PROJECT SAVE " + show);
                    break;
                default:
                    var loads = rig.Engine.Meshes.Loads;
                    await rig.Ok("PROJECT SAVE " + show);
                    // The save reads the missing file again on the builder's thread: only once that has failed is it the open that finds it.
                    Assert.True(await Host.Eventually.TrueAsync(() => Task.FromResult(rig.Engine.Meshes.Loads > loads
                        && rig.Engine.Meshes.Problem(rig.Engine.Store.Project.FindMesh("ms_statue")!) is not null)), "the save never read the file again");
                    PlayMap.Core.Storage.DurableFile.WriteAllText(named, Obj);
                    await rig.Ok("PROJECT OPEN " + show);
                    break;
            }
            Assert.True(await Host.Eventually.TrueAsync(DrawnAsync), "the mesh was never drawn");
            Assert.Empty(Told());
        }
        finally
        {
            folder.DeleteClosed();
        }
    }

    /// <summary>A show opened from another folder has its files beside it: whoever is first to hear of the show reads a mesh there, and not
    /// where the show before it lay, also when it was not to be found in that show.</summary>
    [Fact]
    public async Task AShowOpenedFromAnotherFolderReadsItsMeshesThere()
    {
        var folder = Directory.CreateTempSubdirectory("playmap-meshes-");
        try
        {
            var shows = new[] { "first", "second" }.Select(name => Path.Combine(folder.CreateSubdirectory(name).FullName, "show.playmap.json")).ToArray();
            PlayMap.Core.Storage.DurableFile.WriteAllText(Path.Combine(folder.FullName, "second", "statue.obj"), Obj);
            await using (var maker = new ShowRig(SurfaceMeshTests.WithSurfaces("statue.obj")))
                await maker.Ok("PROJECT SAVE " + shows[1]);
            await using var rig = Rendering.HostRig.Start(SurfaceMeshTests.WithSurfaces("statue.obj"));
            await rig.Ok("PROJECT SAVE " + shows[0]);
            Assert.Null(rig.Engine.Meshes.Get(rig.Engine.Store.Project.FindMesh("ms_statue")!));
            var first = new List<bool>();
            rig.Engine.Store.Changed += now => first.Add(rig.Engine.Meshes.Get(now.Project.FindMesh("ms_statue")!) is not null);
            await rig.Ok("PROJECT OPEN " + shows[1]);
            Assert.Equal([true], first);
            await rig.Host.Stage!.WhenSettledAsync(rig.Engine.Store.Current.Revision).WaitAsync(Rendering.HostRig.Patience);
            Assert.True(await Host.Eventually.TrueAsync(async () =>
            {
                await rig.Read("op_1");
                return rig.Host.Stage.Mesh("ms_statue") is not null;
            }), "the mesh was never drawn");
        }
        finally
        {
            folder.DeleteClosed();
        }
    }

    /// <summary>A reading that began before the show had a folder and ends after its save is read again: it looked where the file was not yet to
    /// be found.</summary>
    [Fact]
    public async Task AMeshBeingReadWhileTheShowIsSavedIsReadAgainWhenItFails()
    {
        var folder = Directory.CreateTempSubdirectory("playmap-meshes-");
        using var began = new SemaphoreSlim(0);
        using var goOn = new SemaphoreSlim(0);
        try
        {
            PlayMap.Core.Storage.DurableFile.WriteAllText(Path.Combine(folder.FullName, "statue.obj"), Obj);
            string? saved = null;
            var meshes = new PlayMap.Engine.Rendering.StageMeshes(() =>
            {
                var now = Volatile.Read(ref saved);
                if (now is null)
                {
                    began.Release();
                    goOn.Wait(Rendering.HostRig.Patience);
                }
                return now;
            });
            var store = new ProjectStore(SurfaceMeshTests.WithSurfaces("statue.obj"));
            await using var stage = new PlayMap.Engine.Rendering.StageResources(meshes);
            stage.Observe(store.Current);
            Assert.True(await began.WaitAsync(Rendering.HostRig.Patience), "the mesh was never read");
            Volatile.Write(ref saved, folder.FullName);
            meshes.ForgetFailed();
            stage.Rebuild();
            goOn.Release();
            Assert.True(await Host.Eventually.TrueAsync(() =>
            {
                stage.Observe(store.Current);
                return stage.Mesh("ms_statue") is not null;
            }), "the mesh was never on the stage");
        }
        finally
        {
            folder.DeleteClosed();
        }
    }
}
