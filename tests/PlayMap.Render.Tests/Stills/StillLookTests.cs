using System.Collections.Immutable;
using PlayMap.Core.Geometry;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;
using PlayMap.Render.Engine;
using PlayMap.Render.Projection;

namespace PlayMap.Render.Tests.Stills;

/// <summary>What <see cref="StillLook"/> brings to a view of the stage: light by the way a face itself looks, by how far behind the front
/// it is, a line where a piece stands beside one in front of it, a floor under everything, content at the shape of its
/// surface, screens told from the rest, and a projector's lines whole. MAP's own view on the same engine is what it was.</summary>
[Collection("gpu")]
public class StillLookTests(BackendFixture backends)
{
    private const int W = 320;
    private const int H = 180;

    private static readonly TestStage Meshes = With();

    private static TestStage With()
    {
        var stage = new TestStage();
        stage.Meshes["flat"] = Primitives.Plane(1, 1);
        stage.Meshes["box"] = Corners();
        return stage;
    }

    /// <summary>A one-metre box whose six sides share its eight corners, each corner's normal the mean of its sides'.</summary>
    private static MeshData Corners() => new([-.5f, -.5f, .5f, .5f, -.5f, .5f, .5f, .5f, .5f, -.5f, .5f, .5f, -.5f, -.5f, -.5f, .5f, -.5f, -.5f, .5f, .5f, -.5f, -.5f, .5f, -.5f], [], [],
        [0, 1, 2, 0, 2, 3, 5, 4, 7, 5, 7, 6, 1, 5, 6, 1, 6, 2, 4, 0, 3, 4, 3, 7, 3, 2, 6, 3, 6, 7, 4, 5, 1, 4, 1, 0]);

    private static Surface Piece(string id, string mesh, Vec3d at, Vec3d size, SourceRef? source = null, string colour = "#C8C8C8", params string[] tags) =>
        new(id, id, mesh, new Transform3(at, Vec3d.Zero, size), [], source is null ? SurfaceContent.Empty : SurfaceContent.Empty with { Source = source },
            1, [], true, false, colour, [.. tags]);

    private static Project Of(params Surface[] surfaces) => Scene.Project([], [], stage: Stage.Empty with { Surfaces = [.. surfaces] });

    /// <summary>A still of what stands between −8 and 8 m across, 0 and 9 m up, its front at z = 2 and its back at −6; as people are shown it.</summary>
    private static EditorCamera Eye(Vec3d from, Vec3d to, double degrees = 50) =>
        new(Intrinsics.FromFieldOfView(W, H, degrees), Pose.LookAt(from, to, Vec3d.UnitY), ShowContent: true, ShowFrusta: false, ShowFloor: false)
        {
            EmptyInColour = true,
            Look = new StillLook(new Vec3d(-8, 0, -6), new Vec3d(8, 9, 2), Vec3d.UnitZ),
        };

    private static ImmutableDictionary<string, double> Shapes(Project project) =>
        project.Stage.Surfaces.ToImmutableDictionary(s => s.Id, s => StageViews.ShapeOf(s, project.Stage, Meshes.Meshes[s.MeshId]));

    private static readonly EditorCamera Straight = Eye(new Vec3d(0, 4.5, 20), new Vec3d(0, 4.5, 0));

    private byte[][] Draw(Project project, bool smooth, ISourceProvider? sources, params EditorCamera[] cameras) => backends.Run(leg =>
    {
        using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(GpuTiming: false));
        var path = PreviewRing.PathFor("look", Guid.NewGuid().ToString("N"));
        using var writer = new PreviewRingWriter(path, W, H);
        using var reader = new PreviewRingReader(path);
        engine.Render(Scene.Inputs(project, 1, sources, Meshes));
        var have = 0L;
        var pictures = cameras.Select(camera => Take(engine, reader, ref have, project, sources,
            new PreviewRequest("~still", writer, W, H, Editor: camera, Smooth: smooth && camera.Look is not null))).ToArray();
        Assert.Empty(leg.TakeErrors());
        Assert.Empty(engine.GeneratorFaults());
        return pictures;
    });

    private static byte[] Take(RenderEngine engine, PreviewRingReader reader, ref long have, Project project, ISourceProvider? sources, PreviewRequest request)
    {
        engine.Preview(request);
        var bytes = new byte[W * H * 4];
        for (var f = 0; f < 30; f++)
        {
            if (reader.TryRead(bytes, have, out var info))
            {
                have = info.Sequence;
                return bytes;
            }
            engine.Render(Scene.Inputs(project, 1, sources, Meshes));
            engine.CollectPreviews();
        }
        throw new InvalidOperationException("the picture did not reach the ring");
    }

    private byte[] Draw(Project project, EditorCamera camera, bool smooth = true) => Draw(project, smooth, null, camera)[0];

    private static (int X, int Y) At(EditorCamera camera, Vec3d world)
    {
        var p = CameraModel.Project(world, camera.Intrinsics, LensDistortion.None, camera.Pose)!.Value;
        return ((int)Math.Floor(p.X), (int)Math.Floor(p.Y));
    }

    private static int Light(byte[] picture, EditorCamera camera, Vec3d world)
    {
        var (x, y) = At(camera, world);
        return Pixels.At(picture, W, x, y).G;
    }

    [Fact]
    public void ASideIsLitByTheWayItLooksAndNotByItsCorners()
    {
        var camera = Eye(new Vec3d(9, 8, 14), new Vec3d(0, 2, 0));
        var picture = Draw(Of(Piece("sf_box", "box", new Vec3d(0, 2, 0), new Vec3d(6, 4, 4))), camera);
        foreach (var smaller in new[] { -1.5, 0, 1.5 })
            Assert.InRange(Light(picture, camera, new Vec3d(smaller, 2, 2)), Light(picture, camera, new Vec3d(-2.5, 2, 2)) - 2, Light(picture, camera, new Vec3d(-2.5, 2, 2)) + 2);
        var (front, top, side) = (Light(picture, camera, new Vec3d(0, 3.6, 2)), Light(picture, camera, new Vec3d(0, 4, 1.6)), Light(picture, camera, new Vec3d(3, 3.6, 1.6)));
        Assert.True(top > front + 10 && front > side + 30, $"top {top}, front {front}, side {side}");
    }

    [Fact]
    public void AWhitePieceKeepsItsSidesApart()
    {
        var camera = Eye(new Vec3d(9, 8, 14), new Vec3d(0, 2, 0));
        var picture = Draw(Of(Piece("sf_box", "box", new Vec3d(0, 2, 0), new Vec3d(6, 4, 4), colour: "#FFFFFF")), camera);
        var (front, top, side) = (Light(picture, camera, new Vec3d(0, 3.6, 2)), Light(picture, camera, new Vec3d(0, 4, 1.6)), Light(picture, camera, new Vec3d(3, 3.6, 1.6)));
        Assert.True(top < 255 && top >= front + 8 && front >= side + 8, $"top {top}, front {front}, side {side}");
    }

    [Fact]
    public void WhatStandsFartherBackIsDarkerAndWhatStandsBehindTheStageMostOfAll()
    {
        var picture = Draw(Of(
            Piece("sf_near", "flat", new Vec3d(-5, 6, 1), new Vec3d(3, 3, 1)),
            Piece("sf_far", "flat", new Vec3d(0, 6, -5), new Vec3d(3, 3, 1)),
            Piece("sf_behind", "flat", new Vec3d(5, 6, -7.5), new Vec3d(3, 3, 1))), Straight);
        var (near, far, behind) = (Light(picture, Straight, new Vec3d(-5, 6, 1)), Light(picture, Straight, new Vec3d(0, 6, -5)), Light(picture, Straight, new Vec3d(5, 6, -7.5)));
        Assert.True(near > far * 1.5, $"near {near}, far {far}");
        Assert.True(far > behind * 1.4, $"far {far}, behind the stage {behind}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APieceIsLinedBesideTheOneInFrontOfIt(bool smooth)
    {
        // The nearer one's lower half is before the farther one, its upper half before nothing.
        var project = Of(
            Piece("sf_far", "flat", new Vec3d(0, 2, 0), new Vec3d(12, 4, 1)),
            Piece("sf_near", "flat", new Vec3d(0, 4, 0.5), new Vec3d(4, 5, 1)),
            Piece("sf_screen", "flat", new Vec3d(4.5, 2, 0.5), new Vec3d(2, 2, 1), SourceRef.Solid("#FFFFFF")));
        var picture = Draw(project, Straight, smooth);
        var (x, y) = At(Straight, new Vec3d(-2, 2.2, 0.5));
        int Beside(int dx) => Pixels.At(picture, W, x + dx, y).G;
        var (far, near) = (Beside(-6), Beside(6));
        var darkest = Enumerable.Range(-2, 5).Min(Beside);
        Assert.True(darkest < Math.Min(far, near) * 0.75, $"far {far}, near {near}, the line {darkest}");
        Assert.True(Enumerable.Range(-3, 7).Count(dx => Beside(dx) < Math.Min(far, near) * 0.9) <= 2, "the line is wide");
        Assert.InRange(Beside(2), near - 2, near + 2);
        // Beside what shows something there is no line: the picture on it is the show's alone, and so is what it stands before.
        var (sx, sy) = At(Straight, new Vec3d(3.5, 2, 0.5));
        Assert.True(Enumerable.Range(-3, 3).All(dx => Pixels.At(picture, W, sx + dx, sy).G >= far - 6), "a line beside the screen");
        Assert.Equal((255, 255, 255), Pixels.At(picture, W, sx + 2, sy));
    }

    [Fact]
    public void AFloorLiesUnderTheStageHidesNothingAndEndsInTheBackground()
    {
        var camera = Eye(new Vec3d(0, 6, 24), new Vec3d(0, 1, 0), 70);
        // One piece stands on the floor and one hangs in a pit under it.
        var picture = Draw(Of(Piece("sf_deck", "box", new Vec3d(0, 0.5, 0), new Vec3d(8, 1, 4)),
            Piece("sf_pit", "flat", new Vec3d(6, -2, 2), new Vec3d(2, 2, 1), SourceRef.Solid("#FFFFFF"))), camera);
        var background = Light(picture, camera, new Vec3d(0, 8, 0));
        var before = Light(picture, camera, new Vec3d(-6, 0, 4));
        Assert.True(before >= background + 8, $"floor {before}, background {background}");
        Assert.Equal(255, Light(picture, camera, new Vec3d(6, -2, 2)));
        for (var x = 0; x < W; x++)
            Assert.InRange(Pixels.At(picture, W, x, H - 1).G, background - 2, background + 6);
        // From under it there is none.
        var under = Eye(new Vec3d(0, -3, 24), new Vec3d(0, 1, 0), 70);
        Assert.Equal((18, 19, 23), Pixels.At(Draw(Of(Piece("sf_deck", "box", new Vec3d(0, 0.5, 0), new Vec3d(8, 1, 4))), under), W, W / 2, 170));
    }

    [Fact]
    public void AGeneratorFillsASurfaceAtTheSurfacesOwnShapeUnderItsName()
    {
        // The surface, 1 wide and 2 high, fills the picture's height exactly; an output of its shape and name shows what it ought to.
        var card = Scene.Gen("pattern.testcard");
        var surface = Piece("sf_tall", "flat", Vec3d.Zero, new Vec3d(1, 2, 1), SourceRef.Generator("gn_test")) with { Name = "Tall screen" };
        var project = Scene.Project([card], [Scene.SourceOutput("op1", SourceRef.Generator("gn_test"), H / 2, H) with { Name = "Tall screen" }],
            stage: Stage.Empty with { Surfaces = [surface] });
        var camera = new EditorCamera(new Intrinsics(H, H, W / 2.0, H / 2.0, W, H), Pose.LookAt(new Vec3d(0, 0, 2), Vec3d.Zero, Vec3d.UnitY), true, null, false, false)
        {
            Look = new StillLook(new Vec3d(-1, -1, 0), new Vec3d(1, 1, 0), Vec3d.UnitZ) { Shapes = Shapes(project) },
        };
        double Off(EditorCamera from) => backends.Run(leg =>
        {
            using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(GpuTiming: false));
            var path = PreviewRing.PathFor("look", Guid.NewGuid().ToString("N"));
            using var writer = new PreviewRingWriter(path, W, H);
            using var reader = new PreviewRingReader(path);
            engine.Render(Scene.Inputs(project, 1, null, Meshes));
            var have = 0L;
            var still = Take(engine, reader, ref have, project, null, new PreviewRequest("~still", writer, W, H, Editor: from));
            // The output's own picture, at the size it has on the surface.
            var shown = new byte[H / 2 * H * 4];
            var plain = PreviewRing.PathFor("look", Guid.NewGuid().ToString("N"));
            using var into = new PreviewRingWriter(plain, H / 2, H);
            using var back = new PreviewRingReader(plain);
            engine.Preview(new PreviewRequest("out", into, H / 2, H, OutputId: "op1"));
            for (var f = 0; f < 30 && !back.TryRead(shown, 0, out _); f++)
            {
                engine.Render(Scene.Inputs(project, 1, null, Meshes));
                engine.CollectPreviews();
            }
            var sum = 0L;
            for (var y = 0; y < H; y++)
                for (var x = 0; x < H / 2 * 4; x++)
                    sum += Math.Abs(shown[y * H / 2 * 4 + x] - still[(y * W + (W - H / 2) / 2) * 4 + x]);
            return sum / (double)(H * H / 2 * 4);
        });
        Assert.InRange(Off(camera), 0, 1);
        Assert.True(Off(camera with { Look = null }) > 5, "the card is the same without the surface's shape");
    }

    /// <summary>A playlist that plays the one item.</summary>
    private sealed class Plays(SourceRef item) : ISourceProvider
    {
        public VideoFrameLease? Acquire(SourceRef source, long leaderNs) => null;

        public SourceRef? Route(SourceRef source, long leaderNs) => source.Kind == SourceKind.Playlist ? item : null;
    }

    [Fact]
    public void ACardAPlaylistPlaysIsMadeAtTheShapeOfItsSurfaceToo()
    {
        Project On(SourceRef source) => Scene.Project([Scene.Gen("pattern.testcard")], [],
            stage: Stage.Empty with { Surfaces = [Piece("sf_tall", "flat", new Vec3d(0, 4.5, 0), new Vec3d(4, 8, 1), source)] });
        var card = SourceRef.Generator("gn_test");
        var camera = Straight with { Look = Straight.Look! with { Shapes = Shapes(On(card)) } };
        Assert.Equal(Draw(On(card), smooth: false, null, camera)[0], Draw(On(SourceRef.Playlist("pl_1")), smooth: false, new Plays(card), camera)[0]);
    }

    /// <summary>A card is painted whole as it is made, so a stage of them is made one a call, at the pictures' own size, and then no draw of
    /// the stage makes any: neither the small one its clips open in nor a picture.</summary>
    [Fact]
    public void TheCardsOfAStageAreMadeOneACallAndNoDrawMakesAny()
    {
        var project = Scene.Project([Scene.Gen("pattern.testcard")], [],
            stage: Stage.Empty with { Surfaces = [.. Enumerable.Range(0, 5).Select(i => Piece($"sf_{i}", "flat", new Vec3d(i * 3 - 6, 4, 0), new Vec3d(2, 1 + i, 1), SourceRef.Generator("gn_test")))] });
        var camera = Straight with { Look = Straight.Look! with { Shapes = Shapes(project) } };
        backends.Run(leg =>
        {
            using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(GpuTiming: false));
            using var writer = new PreviewRingWriter(PreviewRing.PathFor("look", Guid.NewGuid().ToString("N")), W, H);
            var made = new List<int>();
            bool all;
            do
            {
                engine.Render(Scene.Inputs(project, 1, null, Meshes));
                var had = engine.Generators;
                all = engine.BringInContent(camera, W, H);
                made.Add(engine.Generators - had);
            }
            while (!all && made.Count < 20);
            Assert.Equal([1, 1, 1, 1, 1, 0], made);
            engine.Preview(new PreviewRequest("~still", writer, W / 4, H / 4, Editor: camera, Content: (W, H)));
            engine.Preview(new PreviewRequest("~still", writer, W, H, Editor: camera, Smooth: true));
            Assert.Equal(5, engine.Generators);
            Assert.Empty(leg.TakeErrors());
            return true;
        });
    }

    [Fact]
    public void WhatTheShowMapsIsDrawnAsTheShowMapsIt()
    {
        var clip = Enumerable.Range(0, 64 * 36 * 4).Select(i => (byte)(i % 4 == 3 ? 255 : i * 7)).ToArray();
        var sources = new FuncSources((_, _) => new ArrayLease(PixelLayout.Bgra8, 64, 36, 1, ColorMatrix.Bt709, ColorRange.Full, (clip, 256, 64, 36)));
        var project = Of(Piece("sf_tall", "flat", new Vec3d(0, 4.5, 0), new Vec3d(4, 8, 1), SourceRef.Media("md_1")));
        var pictures = Draw(project, smooth: false, sources, Straight, Straight with { Look = null });
        var (a, b) = (At(Straight, new Vec3d(-1.9, 8.4, 0)), At(Straight, new Vec3d(1.9, 0.6, 0)));
        for (var y = a.Y; y <= b.Y; y++)
            Assert.True(pictures[0].AsSpan((y * W + a.X) * 4, (b.X - a.X) * 4).SequenceEqual(pictures[1].AsSpan((y * W + a.X) * 4, (b.X - a.X) * 4)), $"row {y}");
    }

    private static Project Lit(Vec3d at, Vec3d to, params Surface[] surfaces) => Scene.Project([], [], stage: Stage.Empty with
    {
        Surfaces = [.. surfaces],
        Projectors = [new Projector("pj1", "Lamp", Intrinsics.FromThrowRatio(1920, 1080, 2), LensDistortion.None, Pose.LookAt(at, to, Vec3d.UnitY), 0, "#FF0000", false, [], SolveLocks.None, 0)],
    });

    /// <summary>The view with the lines of the project's projectors.</summary>
    private static EditorCamera Lined(EditorCamera view, Project project) => view with
    {
        ShowFrusta = true,
        Look = view.Look! with
        {
            Lights = [.. project.Stage.Projectors.Select(p => StageLight.Of(p, project.Stage.Surfaces.Where(StageViews.IsScreen).Select(s => (s, Meshes.Meshes[s.MeshId])), Vec3d.Zero))],
        },
    };

    private static bool IsRed(byte[] picture, int x, int y) => Pixels.At(picture, W, x, y) is { Item1: > 200, Item2: < 60 };

    [Fact]
    public void AProjectorsLinesAreWholeAndEndOnTheScreenItIsAimedAt()
    {
        var crew = Eye(new Vec3d(12, 9, 16), new Vec3d(0, 4, 0)) with { ShowContent = false, EmptyInColour = false };
        // A block stands in the light's way, and the light falls down on the screen: its corners are on the screen's plane all the same.
        var project = Lit(new Vec3d(0, 8, 8), new Vec3d(0, 4, -2),
            Piece("sf_screen", "box", new Vec3d(0, 4, -2.05), new Vec3d(8, 6, 0.1), null, "#C8C8C8", "screen"), Piece("sf_block", "box", new Vec3d(1, 5, 3), new Vec3d(3, 8, 1)));
        var picture = Draw(project, Lined(crew, project), smooth: false);
        var lamp = project.Stage.Projectors[0];
        foreach (var corner in new[] { new Vec2d(0, 0), new Vec2d(1920, 0), new Vec2d(1920, 1080), new Vec2d(0, 1080) })
        {
            var ray = lamp.Pose.CameraToWorld * CameraModel.PixelRayCamera(corner, lamp.Intrinsics, lamp.Lens);
            var end = lamp.Pose.Position + ray * ((-2 - lamp.Pose.Position.Z) / ray.Z);
            for (var part = 0.05; part <= 0.99; part += 0.05)
            {
                var (x, y) = At(crew, lamp.Pose.Position + (end - lamp.Pose.Position) * part);
                Assert.True(Enumerable.Range(-1, 3).Any(dy => Enumerable.Range(-1, 3).Any(dx => IsRed(picture, x + dx, y + dy))), $"{corner}: broken at {part:0.00} of the way");
            }
        }
    }

    /// <summary>A projector whose light fills a flat screen edge to edge, on a screen turned to the side and through a lens shifted down
    /// on to it: its lines lie on the screen's four edges.</summary>
    [Theory]
    [InlineData(45, 0)]
    [InlineData(-35, 0)]
    [InlineData(0, 3.5)]
    [InlineData(30, 2)]
    public void WhatAProjectorFillsIsLinedOnTheScreensOwnEdges(double turned, double above)
    {
        var (centre, turn, away, width) = (new Vec3d(0, 4, -1), turned * Math.PI / 180, 7.0, 4.0);
        var (across, normal) = (new Vec3d(Math.Cos(turn), 0, -Math.Sin(turn)), new Vec3d(Math.Sin(turn), 0, Math.Cos(turn)));
        var straight = Intrinsics.FromThrowRatio(1920, 1080, away / width);
        var lamp = new Projector("pj1", "Lamp", straight with { Cy = straight.Cy - straight.Fy * above / away }, LensDistortion.None,
            Pose.LookAt(centre + Vec3d.UnitY * above + normal * away, centre + Vec3d.UnitY * above, Vec3d.UnitY), 0, "#FF0000", false, [], SolveLocks.None, 0);
        var screen = Piece("sf_screen", "flat", centre, new Vec3d(width, width * 9 / 16, 1), null, "#C8C8C8", "screen");
        screen = screen with { Transform = screen.Transform with { Rotation = new Vec3d(0, turn, 0) } };
        var project = Scene.Project([], [], stage: Stage.Empty with { Surfaces = [screen], Projectors = [lamp] });
        var crew = Eye(new Vec3d(6, 7, 13), new Vec3d(0, 4, 0), 40) with { ShowContent = false, EmptyInColour = false };
        var picture = Draw(project, Lined(crew, project), smooth: false);
        Vec3d On(double u, double v) => centre + across * (u * width / 2) + Vec3d.UnitY * (v * width * 9 / 32);
        for (var part = -0.95; part <= 0.95; part += 0.1)
            foreach (var on in new[] { On(part, 1), On(part, -1), On(1, part), On(-1, part) })
            {
                var (x, y) = At(crew, on);
                Assert.True(Enumerable.Range(-1, 3).Any(dy => Enumerable.Range(-1, 3).Any(dx => IsRed(picture, x + dx, y + dy))), $"no line at {on}");
            }
    }

    [Fact]
    public void ForTheCrewAScreenIsToldFromAWallOfItsColour()
    {
        var crew = Straight with { ShowContent = false, EmptyInColour = false };
        var project = Of(Piece("sf_wall", "flat", new Vec3d(-4, 4.5, 0), new Vec3d(5, 5, 1)), Piece("sf_screen", "flat", new Vec3d(4, 4.5, 0), new Vec3d(5, 5, 1), null, "#C8C8C8", "screen"));
        var picture = Draw(project, crew, smooth: false);
        var (x, y) = At(crew, new Vec3d(-4, 4.5, 0));
        var wall = Pixels.At(picture, W, x, y);
        (x, y) = At(crew, new Vec3d(4, 4.5, 0));
        var screen = Pixels.At(picture, W, x, y);
        Assert.InRange(Math.Abs(wall.B - wall.R), 0, 3);
        Assert.True(screen.B > screen.R + 40, $"wall {wall}, screen {screen}");
        // As people are shown it, an empty screen is a grey of its own.
        var shown = Draw(project, Straight);
        Assert.True(Pixels.At(shown, W, x, y).G < Pixels.At(shown, W, W - x, y).G / 2, $"{Pixels.At(shown, W, x, y)}");
    }

    /// <summary>A projector's lines in the desk's own first colour for one are seen on the screen they lie on.</summary>
    [Fact]
    public void ALineInTheDesksBlueIsSeenOnAScreen()
    {
        var project = Lit(new Vec3d(0, 4, 14), new Vec3d(0, 4, 0), Piece("sf_screen", "flat", new Vec3d(0, 4, 0), new Vec3d(10, 6, 1), null, "#C8C8C8", "screen"));
        project = project with { Stage = project.Stage with { Projectors = [project.Stage.Projectors[0] with { Color = "#3EC1F3" }] } };
        var crew = Straight with { ShowContent = false, EmptyInColour = false };
        var picture = Draw(project, Lined(crew, project), smooth: false);
        // The light's lower edge, 7 m wide and as far under its middle as 16:9 has it.
        var (x, y) = At(crew, new Vec3d(1, 4 - 7 * 9 / 32.0, 0));
        var line = Enumerable.Range(-1, 3).Select(dy => Pixels.At(picture, W, x, y + dy)).MaxBy(p => p.Item2);
        var screen = Pixels.At(picture, W, x, y + 6);
        Assert.True(Contrast(line, screen) >= 2, $"line {line}, screen {screen}");
    }

    /// <summary>How much lighter one colour is than another, as WCAG counts it.</summary>
    private static double Contrast((int R, int G, int B) light, (int R, int G, int B) dark)
    {
        static double One(int c) => c / 255.0 <= 0.04045 ? c / 255.0 / 12.92 : Math.Pow((c / 255.0 + 0.055) / 1.055, 2.4);
        static double Of((int R, int G, int B) c) => 0.2126 * One(c.R) + 0.7152 * One(c.G) + 0.0722 * One(c.B);
        return (Of(light) + 0.05) / (Of(dark) + 0.05);
    }

    /// <summary>An empty screen is seen on the background, at the front of the stage and at its back, and it is the same grey there.</summary>
    [Fact]
    public void AnEmptyScreenIsSeenWithNothingBehindIt()
    {
        var picture = Draw(Of(Piece("sf_front", "flat", new Vec3d(-4, 4.5, 2), new Vec3d(5, 5, 1), null, "#C8C8C8", "screen"),
            Piece("sf_back", "flat", new Vec3d(4, 4.5, -6), new Vec3d(5, 5, 1), null, "#C8C8C8", "screen")), Straight);
        var background = Pixels.At(picture, W, 2, 2);
        Assert.Equal((18, 19, 23), background);
        var shown = new[] { new Vec3d(-4, 4.5, 2), new Vec3d(4, 4.5, -6) }.Select(at => At(Straight, at)).Select(p => Pixels.At(picture, W, p.X, p.Y)).ToArray();
        Assert.All(shown, screen => Assert.True(Contrast(screen, background) >= 1.5, $"{screen}"));
        Assert.Equal(shown[0], shown[1]);
        // The show's black is not this grey.
        Assert.True(Contrast(shown[0], (0, 0, 0)) >= 1.5);
    }

    [Fact]
    public void MapsOwnViewIsTheSameBeforeAndAfterAStillOfTheStage()
    {
        var project = Lit(new Vec3d(0, 8, 8), new Vec3d(0, 4, -2),
            Piece("sf_screen", "flat", new Vec3d(0, 4, -2), new Vec3d(8, 5, 1), SourceRef.Solid("#2060FF")), Piece("sf_block", "box", new Vec3d(1, 1, 3), new Vec3d(3, 2, 1)));
        var map = new EditorCamera(Straight.Intrinsics, Straight.Pose, ShowContent: true, Selected: new HashSet<string> { "sf_block" });
        foreach (var content in new[] { true, false })
        {
            var pictures = Draw(project, smooth: true, null, map with { ShowContent = content }, Lined(Straight with { ShowFloor = true }, project), map with { ShowContent = content });
            Assert.Equal(pictures[0], pictures[2]);
            Assert.NotEqual(pictures[0], pictures[1]);
        }
    }
}
