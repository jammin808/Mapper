using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PlayMap.Core.Control;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Wire;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Tests.Facade;
using PlayMap.Engine.Tests.Host;
using PlayMap.Render.Projection;

namespace PlayMap.Engine.Tests.Stills;

/// <summary>STAGE STILL as a line: accepted before a picture is drawn, so nothing anybody says next waits for it; ended once, with the
/// names of the files that are there; refused by name before it begins; and whatever stops it half way, no file left and the project not
/// touched.</summary>
public sealed partial class StageStillVerbTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(30);

    private static readonly Vec3d Unit = new(1, 1, 1);

    private static readonly MeshAsset Plane = new("ms_plane", "Plane", MeshOrigin.Primitive, "", "", "plane", ParamSet.Empty.With("width", 1.0).With("height", 1.0), 0, 0);

    private static Surface Piece(string id, string name, Vec3d at, Vec3d size, SourceRef? content = null, bool visible = true, string mesh = "ms_plane") =>
        new(id, name, mesh, new Transform3(at, Vec3d.Zero, size), [], content is null ? SurfaceContent.Empty : SurfaceContent.Empty with { Source = content },
            1, [], visible, false, "#C04020", []);

    /// <summary>A screen 6 m wide showing a colour, 1 m off the floor.</summary>
    private static Surface Screen(string id = "sf_screen", string name = "Main screen") =>
        Piece(id, name, new Vec3d(0, 2.5, 0), new Vec3d(6, 3, 1), SourceRef.Solid("#00FF00"));

    private static Project Of(params Surface[] surfaces) =>
        Project.CreateDefault("Stills") with { Stage = Stage.Empty with { Meshes = [Plane], Surfaces = [.. surfaces] } };

    private static Viewpoint Seat(string id, string name, double x = 0) =>
        new(id, name, Intrinsics.FromFieldOfView(1920, 1080, 50), Pose.LookAt(new Vec3d(x, 1.2, 12), new Vec3d(0, 2, 0), Vec3d.UnitY));

    private static (SiteRig Rig, StillsRenderer Renderer) Node(Project project)
    {
        var renderer = new StillsRenderer();
        var rig = new SiteRig(project, s => s with { Outputs = renderer });
        // A test that holds a step holds it for as long as a loaded machine needs; those of the limits set their own.
        rig.Engine.StillsWithin = new StillLimits { Wait = Soon * 2 };
        return (rig, renderer);
    }

    /// <summary>A disk that takes one of a set's steps and does not answer it until it is let.</summary>
    private sealed class SilentDisk : IDisposable
    {
        private readonly ManualResetEventSlim _reached = new();
        private readonly ManualResetEventSlim _let = new();
        private readonly EngineCore _engine;
        private int _holding = 1;

        public SilentDisk(EngineCore engine, string at)
        {
            _engine = engine;
            engine.StillStepForTests = step =>
            {
                if (step != at || Interlocked.Exchange(ref _holding, 0) == 0)
                    return;
                _reached.Set();
                _let.Wait(Soon * 4);
            };
        }

        public Task Reached => Task.Run(() => Assert.True(_reached.Wait(Soon), "the step was never begun"));

        public void Let() => _let.Set();

        public void Dispose()
        {
            _engine.StillStepForTests = null;
            _let.Set();
        }
    }

    private static string Stills(SiteRig rig) => Path.Combine(rig.Folder, "stills");

    private static string[] FilesIn(string folder) =>
        Directory.Exists(folder) ? [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)] : [];

    private static async Task<StillsView> Made(SiteRig rig, string line)
    {
        await rig.Ok(line);
        await rig.Engine.WhenStilled.WaitAsync(Soon);
        return rig.Engine.Stills!;
    }

    private static string Stamp(SiteRig rig) =>
        DateTimeOffset.FromUnixTimeMilliseconds(rig.Engine.Services.Wall.UnixMs).ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\d{8}-\d{6}", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StampIn();

    // ---- the line and its end --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task TheLineIsAcceptedBeforeAnyPictureIsMadeAndItsEndIsSaidOnce()
    {
        var (rig, renderer) = Node(Of(Screen()));
        await using var _ = rig;
        renderer.Hold();
        Assert.False(rig.State().GetProperty("stage").TryGetProperty("stills", out var none), none.ToString());
        var revision = rig.Engine.Store.Current.Revision;

        var reply = await rig.Run("STAGE STILL ALL").WaitAsync(Soon);

        Assert.True(reply.Ok, reply.Payload);
        Assert.False(reply.Applied);
        // The whole answer, so whoever asked, the assistant among them, is told an id and never a picture.
        Assert.Equal("""{"stage":"accepted","still":"st1","effect":"making 3 pictures of the stage"}""", reply.Payload);
        await renderer.Reached.WaitAsync(Soon);
        Assert.False(rig.Engine.WhenStilled.IsCompleted);
        Assert.Empty(FilesIn(Stills(rig)));
        Assert.Equal("""{"id":"st1","state":"making","words":"making 3 pictures of the stage","files":[]}""", rig.State().GetProperty("stage").GetProperty("stills").GetRawText());

        renderer.Let();
        await rig.Engine.WhenStilled.WaitAsync(Soon);

        var stamp = Stamp(rig);
        string[] names = [$"stage-{stamp}-front.png", $"stage-{stamp}-oblique.png", $"stage-{stamp}-audience.png"];
        Assert.Equal(names.Order(StringComparer.Ordinal), FilesIn(Stills(rig)));
        var end = rig.State().GetProperty("stage").GetProperty("stills");
        Assert.Equal("done", end.GetProperty("state").GetString());
        Assert.Equal(names.Select(n => "stills/" + n), end.GetProperty("files").EnumerateArray().Select(f => f.GetString()));
        Assert.Equal($"3 pictures in stills/: {string.Join(", ", names)} · front is +Z · audience from the front: no viewpoint is set", end.GetProperty("words").GetString());
        var rows = rig.Engine.Journal.Recent(50).Where(r => r.Line == "STAGE STILL ALL").ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal((true, end.GetProperty("words").GetString()), (rows[1].Ok, rows[1].Text));
        Assert.Equal(revision, rig.Engine.Store.Current.Revision);
        Assert.Equal((1920, 1080), renderer.Size);
    }

    [Fact]
    public async Task PanicAndBlackoutOnTheSameConnectionAreAnsweredAndAppliedWhileASetIsHeldHalfMade()
    {
        var renderer = new StillsRenderer().Hold();
        await using var rig = await HostRig.StartAsync(parts: new() { RenderHost = _ => renderer });
        var r = await rig.Engine.EditAsync(SessionInfo.Desk("test"), "a stage", p => p.WithStage(st => st with { Meshes = [Plane], Surfaces = [Screen()] }));
        Assert.True(r.Changed, r.Effect);
        await rig.OkAsync("PROJECT SAVE " + WireGrammar.Quote(Path.Combine(rig.Dir.FullName, "show.playmap")));
        await using var wire = await rig.WireAsync();

        Assert.StartsWith("OK {\"stage\":\"accepted\"", await wire.AskAsync("STAGE STILL FRONT"), StringComparison.Ordinal);
        await renderer.Reached.WaitAsync(Soon);

        Assert.StartsWith("OK", await wire.AskAsync("PANIC"), StringComparison.Ordinal);
        Assert.NotEqual(JsonValueKind.Null, rig.State().GetProperty("show").GetProperty("panic").ValueKind);
        Assert.StartsWith("OK", await wire.AskAsync("BLACKOUT ON"), StringComparison.Ordinal);
        Assert.True(rig.State().GetProperty("air").GetProperty("blackout").GetBoolean());
        Assert.False(rig.Engine.WhenStilled.IsCompleted);
        Assert.Equal("making", rig.Engine.Stills!.State);

        renderer.Let();
        await rig.Engine.WhenStilled.WaitAsync(Soon);
        Assert.Equal("done", rig.Engine.Stills!.State);
        Assert.Equal(rig.Engine.Stills.Files.Select(f => f["stills/".Length..]), FilesIn(Path.Combine(rig.Dir.FullName, "stills")));
    }

    /// <summary>The stage in a node with a wire and a folder of its own, and a control bound to STAGE STILL beside one bound to PANIC.</summary>
    private static async Task<HostRig> Bound(StillsRenderer renderer)
    {
        var rig = await HostRig.StartAsync(parts: new() { RenderHost = _ => renderer });
        var r = await rig.Engine.EditAsync(SessionInfo.Desk("test"), "a stage", p => p.WithStage(st => st with { Meshes = [Plane], Surfaces = [Screen()] }));
        Assert.True(r.Changed, r.Effect);
        await rig.OkAsync("PROJECT SAVE " + WireGrammar.Quote(Path.Combine(rig.Dir.FullName, "show.playmap")));
        await rig.OkAsync("BIND ADD OSC /still TO STAGE STILL FRONT");
        await rig.OkAsync("BIND ADD OSC /panic TO PANIC");
        return rig;
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("write front")]
    [InlineData("land front")]
    public async Task ADiskThatDoesNotAnswerHoldsNoLineBehindTheStillOnItsConnection(string at)
    {
        await using var rig = await Bound(new StillsRenderer());
        using var disk = new SilentDisk(rig.Engine, at);
        await using var wire = await rig.WireAsync();

        Assert.StartsWith("OK {\"stage\":\"accepted\"", await wire.AskAsync("STAGE STILL FRONT").WaitAsync(Soon), StringComparison.Ordinal);
        await disk.Reached;
        Assert.StartsWith("OK", await wire.AskAsync("PANIC").WaitAsync(Soon), StringComparison.Ordinal);
        Assert.NotEqual(JsonValueKind.Null, rig.State().GetProperty("show").GetProperty("panic").ValueKind);
    }

    [Fact]
    public async Task ADiskThatDoesNotAnswerHoldsNoControlPressedAfterTheStills()
    {
        await using var rig = await Bound(new StillsRenderer());
        using var disk = new SilentDisk(rig.Engine, "folder");

        // One control's event after another, as every surface's are taken.
        foreach (var address in new[] { "/still", "/panic" })
            await rig.Engine.ControlInput.ProcessAsync(new InputEvent(InputAddress.Osc(address, 0, ""), InputKind.Trigger, 1, 1, 0, rig.Engine.Services.Clock.NowNs), CancellationToken.None).WaitAsync(Soon);

        await disk.Reached;
        Assert.NotEqual(JsonValueKind.Null, rig.State().GetProperty("show").GetProperty("panic").ValueKind);
        Assert.Equal("making", rig.Engine.Stills!.State);
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("write oblique")]
    [InlineData("land oblique")]
    public async Task ADiskThatDoesNotAnswerEndsTheSetAtItsLimitAndTheNextOneWaitsForNothing(string at)
    {
        var (rig, _) = Node(Of(Screen()));
        await using var __ = rig;
        rig.Engine.StillsWithin = new StillLimits { Wait = TimeSpan.FromMilliseconds(700) };
        using var disk = new SilentDisk(rig.Engine, at);

        var end = await Made(rig, "STAGE STILL ALL");

        Assert.Equal(("failed", "no pictures were made — the show's disk did not answer within 0.7 s; what was written is removed when it does"), (end.State, end.Words));
        Assert.Empty(end.Files);
        Assert.Equal("the show's disk has not answered since st1 — no pictures are made until it does", await rig.Refused("STAGE STILL ALL"));
        Assert.Equal("st1", rig.Engine.Stills!.Id);

        // It answers after all: what the set wrote goes, what it had not begun is not begun, and the next one is made.
        rig.Engine.StillsWithin = new StillLimits { Wait = Soon };
        disk.Let();
        Assert.True(await Eventually.TrueAsync(async () => (await rig.Run("STAGE STILL FRONT")).Ok, (int)Soon.TotalMilliseconds), "the disk answered and no set was taken");
        await rig.Engine.WhenStilled.WaitAsync(Soon);
        Assert.Equal(("st2", "done"), (rig.Engine.Stills!.Id, rig.Engine.Stills.State));
        Assert.Equal(rig.Engine.Stills.Files.Select(f => f["stills/".Length..]), FilesIn(Stills(rig)));
    }

    [Fact]
    public async Task TheLinesWordsSayWhichPicturesAndFromWhere()
    {
        var project = Of(Screen(), Piece("sf_deck", "Deck", new Vec3d(0, 0.5, 1), new Vec3d(8, 1, 1)),
            Piece("sf_h1", "Truss", new Vec3d(0, 6, 0), new Vec3d(8, 1, 1), visible: false), Piece("sf_h2", "Drape", new Vec3d(0, 3, -4), new Vec3d(8, 6, 1), visible: false));
        project = project with { Stage = project.Stage with { Viewpoints = [Seat("vp_f", "Row F"), Seat("vp_side", "Side", 9)] } };
        var (rig, renderer) = Node(project);
        await using var _ = rig;

        async Task<(StillsView End, ImmutableArray<StillShot> Shots)> Ask(string line)
        {
            var end = await Made(rig, line);
            Assert.Equal("done", end.State);
            return (end, renderer.Asked.Last());
        }

        var (all, shots) = await Ask("STAGE STILL ALL");
        Assert.Equal(["front", "oblique", "audience"], shots.Select(s => s.Name));
        Assert.All(shots, s => Assert.Equal((true, false, false, true, false, true), (s.Camera.ShowContent, s.Camera.ShowFrusta, s.Camera.ShowFloor, s.Camera.EmptyInColour, s.Camera.ShowHidden, s.Smooth)));
        Assert.Equal(new Vec3d(0, 1.2, 12), shots[2].Camera.Pose.Position);
        Assert.EndsWith(" · front is +Z · audience from \"Row F\" · 2 hidden pieces left out", all.Words, StringComparison.Ordinal);

        var (from, side) = await Ask("stage still audience hidden from vp_side");
        Assert.Equal(new Vec3d(9, 1.2, 12), Assert.Single(side).Camera.Pose.Position);
        Assert.True(side[0].Camera.ShowHidden);
        Assert.StartsWith("1 picture in stills/: stage-", from.Words, StringComparison.Ordinal);
        Assert.EndsWith("-audience.png · front is +Z · audience from \"Side\"", from.Words, StringComparison.Ordinal);

        var (crew, colours) = await Ask("STAGE STILL FRONT CREW");
        var shot = Assert.Single(colours);
        Assert.Equal((false, true, true, false, false), (shot.Camera.ShowContent, shot.Camera.ShowFrusta, shot.Camera.ShowFloor, shot.Camera.EmptyInColour, shot.Smooth));
        Assert.EndsWith("-front-crew.png · front is +Z · 2 hidden pieces left out", crew.Words, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForTheCrewTheProjectorsLinesGoToTheirScreenAndAreInThePicture()
    {
        // The screen is turned 40°, its projector square on 8 m away and as wide as it: the mark over the light stands 0.64 m over the frame.
        var (centre, turn) = (new Vec3d(0, 2.5, 0), 40 * Math.PI / 180);
        var normal = new Vec3d(Math.Sin(turn), 0, Math.Cos(turn));
        var screen = Screen();
        var project = Of(screen with { Transform = screen.Transform with { Rotation = new Vec3d(0, turn, 0), Scale = new Vec3d(6, 3.375, 1) } });
        project = project with
        {
            Stage = project.Stage with
            {
                Projectors = [new Projector("pj_1", "Lamp", Intrinsics.FromThrowRatio(1920, 1080, 8.0 / 6), LensDistortion.None, Pose.LookAt(centre + normal * 8, centre, Vec3d.UnitY), 0, "#FF0000", false, [], SolveLocks.None, 0)],
            },
        };
        var (rig, renderer) = Node(project);
        await using var _ = rig;

        Assert.Equal("done", (await Made(rig, "STAGE STILL ALL CREW")).State);

        var shots = renderer.Asked.Last();
        var light = Assert.Single(shots[0].Camera.Look!.Lights);
        var corner = light.Lines[0].To - (centre + new Vec3d(-3 * Math.Cos(turn), 1.6875, 3 * Math.Sin(turn)));
        Assert.True(corner.Length < 1e-3, $"{corner} off the screen's corner");
        foreach (var shot in shots.Take(2))
            foreach (var end in light.Lines.SelectMany(l => new[] { l.From, l.To }))
            {
                var pixel = CameraModel.Project(end, shot.Camera.Intrinsics, LensDistortion.None, shot.Camera.Pose)!.Value;
                Assert.True(pixel is { X: > 0 and < 1920, Y: > 0 and < 1080 }, $"{shot.Name}: {end} is out of the picture");
            }

        Assert.Equal("done", (await Made(rig, "STAGE STILL FRONT")).State);
        Assert.Empty(renderer.Asked.Last()[0].Camera.Look!.Lights);
    }

    [Fact]
    public async Task WhatIsMissingFromAPictureIsNamedAsAPersonKnowsIt()
    {
        var item = new PlaylistItem("it_1", SourceRef.Media("md_side"), "", 0, 0, 0, default, null, default, 0, 1, 1);
        var project = Of(Screen(), Piece("sf_lost", "Lectern", new Vec3d(2, 0.5, 2), new Vec3d(1, 1, 1), mesh: "ms_none"),
            Piece("sf_broken", "Statue", new Vec3d(-2, 0.5, 2), new Vec3d(1, 1, 1), mesh: "ms_file")) with
        {
            Media = [new MediaItem("md_side", "Side.mov", MediaKind.Video, "/clips/side.mov", "", 0, MediaInfo.Unknown, []),
                new MediaItem("md_walk", "Walk in.mp4", MediaKind.Video, "/clips/walk.mp4", "", 0, MediaInfo.Unknown, [])],
            Playlists = [new Playlist("pl_1", "Show", [item], false, null)],
        };
        project = project with { Stage = project.Stage with { Meshes = [Plane, new MeshAsset("ms_file", "Statue", MeshOrigin.Imported, "statue.obj", "", "", ParamSet.Empty, 0, 0)] } };
        var (rig, renderer) = Node(project);
        await using var _ = rig;
        renderer.Missing = [SourceRef.Media("md_walk"), SourceRef.Playlist("pl_1/it_1"), SourceRef.Playlist("pl_1/it_gone")];

        var end = await Made(rig, "STAGE STILL FRONT");

        Assert.Equal("done", end.State);
        Assert.EndsWith(" · front is +Z · no picture yet, drawn black: Walk in.mp4, Side.mov, Show · model not loaded, left out: Lectern, Statue", end.Words, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AModelTooLargeToLoadNowIsNamedAndNoPartOfWhatIsFramed()
    {
        var (rig, renderer) = Node(Of(Screen(), Piece("sf_scan", "Hall scan", new Vec3d(0, 1, 2), new Vec3d(12, 2, 1)),
            Piece("sf_truss", "Truss", new Vec3d(0, 3, 0), new Vec3d(3, 0.4, 0.4), visible: false)));
        await using var _ = rig;

        await Made(rig, "STAGE STILL FRONT");
        var whole = Assert.Single(renderer.Asked.Last()).Camera.Pose.Position;
        Assert.False(renderer.Hidden);
        renderer.LeftOut = ["sf_scan"];
        var end = await Made(rig, "STAGE STILL FRONT HIDDEN");

        Assert.True(renderer.Hidden);
        Assert.Equal("done", end.State);
        Assert.EndsWith(" · front is +Z · too large to load while a picture leaves this node, left out: Hall scan", end.Words, StringComparison.Ordinal);
        // The screen's own picture, and not that of 12 m of scan.
        Assert.True(Assert.Single(renderer.Asked.Last()).Camera.Pose.Position.Z < whole.Z * 0.8, $"{whole}");

        renderer.LeftOut = ["sf_scan", "sf_screen", "sf_truss"];
        end = await Made(rig, "STAGE STILL ALL");
        Assert.Equal(("failed", "no pictures were made — what there is to draw is too large to load while a picture leaves this node: Main screen, Hall scan"), (end.State, end.Words));
    }

    [Fact]
    public async Task ACrewPictureHoldsTheProjectorsAndNoOtherDoes()
    {
        var lamp = new Projector("pj_1", "Lamp", Intrinsics.FromThrowRatio(1920, 1080, 1.5), LensDistortion.None,
            Pose.LookAt(new Vec3d(0, 5, 14), new Vec3d(0, 2, 0), Vec3d.UnitY), 0, "#FF2020", false, [], SolveLocks.None, 0);
        var project = Of(Screen());
        var (rig, renderer) = Node(project with { Stage = project.Stage with { Projectors = [lamp] } });
        await using var _ = rig;

        foreach (var view in new[] { "FRONT", "OBLIQUE" })
        {
            bool Holds(EditorCamera camera) => CameraModel.Project(lamp.Pose.Position, camera.Intrinsics, LensDistortion.None, camera.Pose) is { X: > 0 and < 1920, Y: > 0 and < 1080 };
            await Made(rig, $"STAGE STILL {view}");
            Assert.False(Holds(Assert.Single(renderer.Asked.Last()).Camera), view);
            await Made(rig, $"STAGE STILL {view} CREW");
            Assert.True(Holds(Assert.Single(renderer.Asked.Last()).Camera), view);
        }
    }

    [Fact]
    public async Task AFloorFarOverZeroIsSaid()
    {
        var (rig, _) = Node(Of(Piece("sf_screen", "Main screen", new Vec3d(0, 14.5, 0), new Vec3d(6, 3, 1), SourceRef.Solid("#00FF00")),
            Piece("sf_deck", "Deck", new Vec3d(0, 12.4, 1), new Vec3d(8, 0.8, 1))));
        await using var __ = rig;

        var end = await Made(rig, "STAGE STILL FRONT");

        Assert.EndsWith("-front.png · front is +Z · the floor is taken at 12 m, the lowest of what is framed", end.Words, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASecondSetInTheSameSecondIsNumberedAndReplacesNothing()
    {
        var (rig, _) = Node(Of(Screen()));
        await using var __ = rig;
        var stamp = Stamp(rig);

        await Made(rig, "STAGE STILL FRONT");
        var first = await File.ReadAllBytesAsync(Path.Combine(Stills(rig), $"stage-{stamp}-front.png"));
        await Made(rig, "STAGE STILL FRONT CREW");
        var third = await Made(rig, "STAGE STILL ALL");

        Assert.Equal<string>([$"stills/stage-{stamp}-2-front.png", $"stills/stage-{stamp}-2-oblique.png", $"stills/stage-{stamp}-2-audience.png"], third.Files);
        Assert.Equal("st3", third.Id);
        Assert.Equal(5, FilesIn(Stills(rig)).Length);
        Assert.Equal(first, await File.ReadAllBytesAsync(Path.Combine(Stills(rig), $"stage-{stamp}-front.png")));
    }

    // ---- refused before it begins ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("STAGE STILL")]
    [InlineData("STAGE STILL BACK")]
    [InlineData("STAGE STILL ALL ALL")]
    [InlineData("STAGE STILL ALL CREW CREW")]
    [InlineData("STAGE STILL ALL HIDDEN HIDDEN")]
    [InlineData("STAGE STILL ALL FROM")]
    [InlineData("STAGE STILL ALL FROM vp_f FROM vp_f")]
    [InlineData("STAGE STILL FRONT FROM vp_f")]
    [InlineData("STAGE STILL OBLIQUE CREW FROM vp_f")]
    [InlineData("STAGE STILL ALL 4K")]
    public async Task AWordThatIsNotOneOfItsOwnIsRefusedWithTheUsage(string line)
    {
        var project = Of(Screen());
        var (rig, renderer) = Node(project with { Stage = project.Stage with { Viewpoints = [Seat("vp_f", "Row F")] } });
        await using var _ = rig;

        Assert.Equal("STAGE STILL FRONT|OBLIQUE|AUDIENCE|ALL [FROM <viewpoint>] [CREW] [HIDDEN]", await rig.Refused(line));
        Assert.Empty(renderer.Asked);
        Assert.Null(rig.Engine.Stills);
    }

    [Fact]
    public async Task WhatStandsInTheWayIsSaidBeforeAnythingIsMade()
    {
        async Task Refused(string words, Project project, Func<SiteRig, Task>? before = null, string line = "STAGE STILL ALL", bool renderer = true)
        {
            var (rig, stills) = Node(project);
            await using var _ = rig;
            if (!renderer)
            {
                await using var bare = new SiteRig(project);
                Assert.Equal(words, await bare.Refused(line));
                return;
            }
            if (before is not null)
                await before(rig);
            Assert.Equal(words, await rig.Refused(line));
            Assert.Empty(stills.Asked);
            Assert.Null(rig.Engine.Stills);
        }

        var hidden = Piece("sf_h", "Truss", Vec3d.Zero, Unit, visible: false);
        await Refused("the stage has no surface to draw", Of());
        await Refused("every surface of the stage is hidden — HIDDEN draws the hidden ones too", Of(hidden));
        await Refused("no viewpoint vp_none", Of(Screen()), line: "STAGE STILL AUDIENCE FROM vp_none");
        await Refused("this node has no renderer: nothing here can draw the stage", Of(Screen()), renderer: false);
        await Refused("a picture of the stage is heavy work and shows the live stage, not a blind draft — BLIND COMMIT or BLIND DISCARD first", Of(Screen()),
            rig => rig.Ok("BLIND ON"));
        var (armed, untouched) = Node(Of(Screen()));
        await using var __ = armed;
        await armed.Ok("SHOW ARM");
        Assert.StartsWith("Not while armed: STAGE STILL", await armed.Refused("STAGE STILL ALL"), StringComparison.Ordinal);
        Assert.Empty(untouched.Asked);

        await using var homeless = new SiteRig(Of(Screen()), s => s with { Outputs = new StillsRenderer(), ProjectFolder = null });
        Assert.Equal("the project has no folder yet — PROJECT SAVE it first: the pictures are written beside it", await homeless.Refused("STAGE STILL ALL"));
    }

    [Fact]
    public async Task AFullFolderEndsTheSetBeforeAnythingIsDrawn()
    {
        var (rig, renderer) = Node(Of(Screen()));
        await using var _ = rig;
        Directory.CreateDirectory(Stills(rig));
        for (var i = 0; i < 300; i++)
            await File.WriteAllBytesAsync(Path.Combine(Stills(rig), $"a{i}.png"), []);

        var end = await Made(rig, "STAGE STILL ALL");
        Assert.Equal(("failed", "no pictures were made — stills/ holds 300 files: move some away first"), (end.State, end.Words));
        Assert.Empty(renderer.Asked);

        File.Delete(Path.Combine(Stills(rig), "a0.png"));
        Assert.Equal("done", (await Made(rig, "STAGE STILL ALL")).State);
    }

    [Fact]
    public async Task WhatAKilledNodeLeftHalfWrittenIsNoPictureAndGoesOnceItIsOld()
    {
        var (rig, _) = Node(Of(Screen()));
        await using var __ = rig;
        Directory.CreateDirectory(Stills(rig));
        var now = DateTimeOffset.FromUnixTimeMilliseconds(rig.Engine.Services.Wall.UnixMs).UtcDateTime;
        async Task Leave(string name, int minutes)
        {
            var path = Path.Combine(Stills(rig), name);
            await File.WriteAllBytesAsync(path, [1]);
            File.SetLastWriteTimeUtc(path, now.AddMinutes(-minutes));
        }

        // Another node may be writing the young one into the same folder now; the last three are nobody's this node knows.
        string[] kept = ["stage-20250101-101010-front.png.part", "stage-20250101-101010-back.png.part", "my-stage-20250101-101010-front.png.part", "stage-20250101-101010-front.png.part.txt"];
        await Leave(kept[0], 10);
        foreach (var name in kept[1..])
            await Leave(name, 90);
        await Leave("stage-20250101-091010-front.png.part", 90);
        await Leave("stage-20250101-091010-3-audience-crew.png.part", 90);
        for (var i = 0; i < 296; i++)
            await Leave($"a{i}.png", 90);

        // 299 files that count, and one half written that does not.
        var end = await Made(rig, "STAGE STILL FRONT");

        Assert.Equal(("done", 1), (end.State, end.Files.Length));
        Assert.Equal(kept.Order(StringComparer.Ordinal), FilesIn(Stills(rig)).Where(f => f.Contains(".part", StringComparison.Ordinal)));
        Assert.Equal(300 + 1, FilesIn(Stills(rig)).Length);
    }

    [Fact]
    public async Task HiddenPiecesAloneAreDrawnWhenTheyAreAskedFor()
    {
        var (rig, renderer) = Node(Of(Piece("sf_h", "Truss", Vec3d.Zero, Unit, visible: false)));
        await using var _ = rig;

        Assert.Equal("done", (await Made(rig, "STAGE STILL FRONT HIDDEN")).State);
        Assert.True(Assert.Single(Assert.Single(renderer.Asked)).Camera.ShowHidden);
        Assert.False(rig.Engine.Store.Project.FindSurface("sf_h")!.Visible);
    }

    [Fact]
    public async Task ASecondSetIsRefusedWhileOneIsMadeAndMadeAfterIt()
    {
        var (rig, renderer) = Node(Of(Screen()));
        await using var _ = rig;
        renderer.Hold();
        await rig.Ok("STAGE STILL FRONT");

        Assert.Equal("st1 is being made — one set at a time; STATE.stage.stills says when it has ended", await rig.Refused("STAGE STILL ALL"));
        Assert.Equal("st1", rig.Engine.Stills!.Id);

        renderer.Let();
        await rig.Engine.WhenStilled.WaitAsync(Soon);
        var next = await Made(rig, "STAGE STILL ALL");
        Assert.Equal(("st2", "done"), (next.Id, next.State));
    }

    // ---- stopped half way ------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("SHOW ARM", "no pictures were made — stopped: the show armed")]
    [InlineData("PROJECT NEW Another", "no pictures were made — stopped: another project was opened")]
    public async Task WhatHappensBetweenTheDrawingAndTheLastFileLeavesNone(string line, string words)
    {
        var (rig, _) = Node(Of(Screen()));
        await using var __ = rig;
        using var reached = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        string[] half = [];
        rig.Engine.StillStepForTests = step =>
        {
            if (step != "land oblique")
                return;
            half = FilesIn(Stills(rig));
            reached.Set();
            let.Wait(Soon);
        };
        await rig.Ok("STAGE STILL ALL");
        Assert.True(reached.Wait(Soon));
        // One is in place, and the others are whole under names that say they are not.
        var stamp = StampIn().Match(half[0]).Value;
        Assert.Equal([$"stage-{stamp}-audience.png.part", $"stage-{stamp}-front.png", $"stage-{stamp}-oblique.png.part"], half);

        await rig.Ok(line);
        let.Set();
        await rig.Engine.WhenStilled.WaitAsync(Soon);

        Assert.Equal(("failed", words), (rig.Engine.Stills!.State, rig.Engine.Stills.Words));
        Assert.Empty(rig.Engine.Stills.Files);
        Assert.Empty(FilesIn(Stills(rig)));
        var row = Assert.Single(rig.Engine.Journal.Recent(50), r => r.Text == words);
        Assert.Equal(("refused", false), (row.Kind, row.Ok));
    }

    [Fact]
    public async Task ASetDoesNoMoreWorkOnceTheShowHasArmed()
    {
        var (rig, _) = Node(Of(Screen()));
        await using var __ = rig;
        using var disk = new SilentDisk(rig.Engine, "write front");
        await rig.Ok("STAGE STILL ALL");
        await disk.Reached;
        await rig.Ok("SHOW ARM");
        var after = new ConcurrentQueue<string>();
        rig.Engine.StillStepForTests = after.Enqueue;
        disk.Let();
        await rig.Engine.WhenStilled.WaitAsync(Soon);
        Assert.Equal("no pictures were made — stopped: the show armed", rig.Engine.Stills!.Words);
        Assert.Empty(after);
        Assert.Empty(FilesIn(Stills(rig)));
    }

    [Fact]
    public async Task ShowModeArmedWhileTheSetIsDrawnIsWhatItsEndSays()
    {
        var (rig, renderer) = Node(Of(Screen()));
        await using var _ = rig;
        renderer.Hold();
        await rig.Ok("STAGE STILL ALL");
        await renderer.Reached.WaitAsync(Soon);
        await rig.Ok("SHOW ARM");
        renderer.Failed = "the renderer drew no frame within 5 s";
        renderer.Let();
        await rig.Engine.WhenStilled.WaitAsync(Soon);
        Assert.Equal("no pictures were made — stopped: the show armed", rig.Engine.Stills!.Words);
        Assert.Empty(FilesIn(Stills(rig)));
    }

    [Fact]
    public async Task TheRenderersReasonAndAStageWithNoModelThatLoadsAreTheSetsEnd()
    {
        var (rig, renderer) = Node(Of(Screen()));
        await using var _ = rig;
        renderer.Unready = "the stage's models did not load within 5 s";
        Assert.Equal("no pictures were made — the stage's models did not load within 5 s", (await Made(rig, "STAGE STILL ALL")).Words);
        renderer.Unready = null;
        renderer.Failed = "side: the draw broke";
        Assert.Equal("no pictures were made — side: the draw broke", (await Made(rig, "STAGE STILL ALL")).Words);

        var (empty, unasked) = Node(Of(Piece("sf_lost", "Lectern", Vec3d.Zero, Unit, mesh: "ms_none")));
        await using var __ = empty;
        var end = await Made(empty, "STAGE STILL ALL");
        Assert.Equal(("failed", "no pictures were made — no model of the stage loads: Lectern: its model is not in the project"), (end.State, end.Words));
        Assert.Empty(unasked.Asked);
    }

    [Fact]
    public async Task ADiskThatTakesNoFileEndsTheSetWithItsReasonAndNoFileLeft()
    {
        var (rig, _) = Node(Of(Screen()));
        await using var __ = rig;
        // Nothing can be written in a folder that is a file.
        await File.WriteAllTextAsync(Stills(rig), "a file");
        var none = await Made(rig, "STAGE STILL ALL");
        Assert.Equal("failed", none.State);
        Assert.StartsWith("no pictures were made — ", none.Words, StringComparison.Ordinal);
        Assert.Contains("stills", none.Words, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.Folder, none.Words, StringComparison.Ordinal);
        File.Delete(Stills(rig));

        // The second picture's place is taken as it is about to land: the first one, in place by then, goes too, and what stands there stays.
        var taken = "";
        rig.Engine.StillStepForTests = step =>
        {
            if (step != "land oblique")
                return;
            taken = Path.Combine(Stills(rig), FilesIn(Stills(rig)).Single(f => f.Contains("-oblique", StringComparison.Ordinal)).Replace(".part", "", StringComparison.Ordinal));
            File.WriteAllText(taken, "somebody's");
        };
        var end = await Made(rig, "STAGE STILL ALL");
        Assert.Equal("failed", end.State);
        Assert.DoesNotContain(rig.Folder, end.Words, StringComparison.Ordinal);
        Assert.Equal([Path.GetFileName(taken)], FilesIn(Stills(rig)));
        Assert.Equal("somebody's", await File.ReadAllTextAsync(taken));
    }

    [Fact]
    public async Task ANodeThatStopsEndsTheSetBeforeItsJournalClosesAndLeavesNoFile()
    {
        var folder = Directory.CreateTempSubdirectory("playmap-stills-");
        try
        {
            // Held in the drawing: the stop is heard there.
            var renderer = new StillsRenderer().Hold();
            var drawing = new SiteRig(Of(Screen()), s => s with { Outputs = renderer, ProjectFolder = folder.FullName });
            await drawing.Ok("STAGE STILL ALL");
            await renderer.Reached.WaitAsync(Soon);
            await drawing.DisposeAsync();
            Assert.True(drawing.Engine.WhenStilled.IsCompleted);
            Assert.Equal("no pictures were made — stopped: the node is stopping", drawing.Engine.Stills!.Words);

            // Held with one file in place and two half written: the disposal waits for the set to have removed them.
            var landing = new SiteRig(Of(Screen()), s => s with { Outputs = new StillsRenderer(), ProjectFolder = folder.FullName });
            using var reached = new ManualResetEventSlim();
            using var let = new ManualResetEventSlim();
            landing.Engine.StillStepForTests = step =>
            {
                if (step != "land oblique")
                    return;
                reached.Set();
                let.Wait(Soon);
            };
            await landing.Ok("STAGE STILL ALL");
            Assert.True(reached.Wait(Soon));
            Assert.Equal(3, FilesIn(Path.Combine(folder.FullName, "stills")).Length);
            var closing = landing.DisposeAsync().AsTask();
            Assert.NotSame(closing, await Task.WhenAny(closing, Task.Delay(200)));
            let.Set();
            await closing.WaitAsync(Soon);
            Assert.Equal("failed", landing.Engine.Stills!.State);
            Assert.Empty(FilesIn(Path.Combine(folder.FullName, "stills")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // ---- the files and the desk's shape ----------------------------------------------------------------------------------------------

    /// <summary>A PNG's chunk types in order, and its size.</summary>
    internal static (string[] Chunks, int Width, int Height) PngOf(byte[] png)
    {
        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], png[..8]);
        var chunks = new List<string>();
        var at = 8;
        while (at < png.Length)
        {
            chunks.Add(Encoding.ASCII.GetString(png, at + 4, 4));
            at += 12 + BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
        }
        Assert.Equal(png.Length, at);
        return ([.. chunks], BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
    }

    [Fact]
    public async Task NoNameOfTheProjectsIsInAFileNameAndAFileHoldsAPictureAlone()
    {
        const string Canary = "ZANZIBAR";
        var project = Of(Screen(name: Canary)) with { Name = Canary };
        project = project with
        {
            Stage = project.Stage with
            {
                Viewpoints = [Seat("vp_f", Canary)],
                Projectors = [new Projector("pj_1", Canary, Intrinsics.FromThrowRatio(1920, 1080, 1.4), LensDistortion.None, Pose.LookAt(new Vec3d(0, 4, 9), Vec3d.Zero, Vec3d.UnitY), 0, "#4FC3F7", false, [], SolveLocks.None, 0)],
            },
        };
        var (rig, _) = Node(project);
        await using var __ = rig;

        await Made(rig, "STAGE STILL ALL");
        await Made(rig, "STAGE STILL ALL CREW");

        var files = FilesIn(Stills(rig));
        Assert.Equal(6, files.Length);
        Assert.All(files, f => Assert.Matches(@"^stage-\d{8}-\d{6}-(front|oblique|audience)(-crew)?\.png$", f));
        foreach (var file in files)
        {
            var (chunks, width, height) = PngOf(await File.ReadAllBytesAsync(Path.Combine(Stills(rig), file)));
            Assert.Equal(["IHDR", "sBIT", "IDAT", "IEND"], chunks.Distinct());
            Assert.Equal((16, 9), (width, height));
        }
    }
}
