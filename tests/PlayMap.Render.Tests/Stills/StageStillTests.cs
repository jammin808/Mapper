using PlayMap.Core.Geometry;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Render.Engine;
using PlayMap.Render.Projection;

namespace PlayMap.Render.Tests.Stills;

/// <summary>What a picture of the stage shows that MAP's view does not: a surface without content in its own shaded colour, a hidden
/// piece when it is asked for, nothing nearer than the cut, edges averaged from a picture of twice the size with the content still
/// made at the picture's own, and the sources that had no picture named. With none of it asked for, MAP's view is as it was.</summary>
[Collection("gpu")]
public class StageStillTests(BackendFixture backends)
{
    private const int W = 64;
    private const int H = 36;

    /// <summary>The editor's background, 0.07, 0.075 and 0.09, in codes.</summary>
    private static readonly (int R, int G, int B) Background = (18, 19, 23);

    /// <summary>A one-metre square facing +Z.</summary>
    private static readonly MeshData Square = new([-0.5f, -0.5f, 0, 0.5f, -0.5f, 0, 0.5f, 0.5f, 0, -0.5f, 0.5f, 0], [], [0, 1, 1, 1, 1, 0, 0, 0], [0, 1, 2, 0, 2, 3]);

    private static readonly TestStage Meshes = WithSquare();

    private static TestStage WithSquare()
    {
        var stage = new TestStage();
        stage.Meshes["ms1"] = Square;
        return stage;
    }

    private static Surface Wall(string id, Vec3d at, Vec3d size, string colour, SourceRef? source = null, bool visible = true, double roll = 0) =>
        new(id, id, "ms1", new Transform3(at, new Vec3d(0, 0, roll), size), [], source is null ? SurfaceContent.Empty : SurfaceContent.Empty with { Source = source },
            1, [], visible, false, colour, []);

    /// <summary>An eye on the +Z axis looking straight at the origin, seeing 16 × 9 m there from 8 m away; nothing but surfaces is drawn.</summary>
    private static EditorCamera Eye() => new(new Intrinsics(W / 2.0, W / 2.0, W / 2.0, H / 2.0, W, H),
        Pose.LookAt(new Vec3d(0, 0, 8), Vec3d.Zero, new Vec3d(0, 1, 0)), ShowContent: true, ShowFrusta: false, ShowFloor: false);

    private static Project Of(params Surface[] surfaces) => Scene.Project([], [], stage: Stage.Empty with { Surfaces = [.. surfaces] });

    /// <summary>One picture of a stage, drawn by an engine of its own.</summary>
    private byte[] Draw(Project project, EditorCamera camera, bool smooth = false, ISet<SourceRef>? missing = null, ISourceProvider? sources = null) =>
        backends.Run(leg =>
        {
            using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(GpuTiming: false));
            using var views = new Views();
            engine.Render(Scene.Inputs(project, 1, sources, Meshes));
            var picture = views.Take(engine, project, camera, smooth, missing, sources);
            Assert.Empty(leg.TakeErrors());
            Assert.Empty(engine.GeneratorFaults());
            return picture;
        });

    /// <summary>One view's ring and its reader.</summary>
    private sealed class Views : IDisposable
    {
        private readonly PreviewRingWriter _writer;
        private readonly PreviewRingReader _reader;

        public Views()
        {
            var path = PreviewRing.PathFor("stills", Guid.NewGuid().ToString("N"));
            _writer = new PreviewRingWriter(path, W, H);
            _reader = new PreviewRingReader(path);
        }

        public PreviewRequest Ask(EditorCamera camera, bool smooth, ISet<SourceRef>? missing = null) =>
            new("~still", _writer, W, H, Editor: camera, Smooth: smooth, Missing: missing);

        /// <summary>One draw, read back; frames without a view follow until the read lands.</summary>
        public byte[] Take(RenderEngine engine, Project project, EditorCamera camera, bool smooth, ISet<SourceRef>? missing = null, ISourceProvider? sources = null)
        {
            var bytes = new byte[W * H * 4];
            engine.Preview(Ask(camera, smooth, missing));
            for (var f = 0; f < 30; f++)
            {
                if (_reader.TryRead(bytes, 0, out _))
                    return bytes;
                engine.Render(Scene.Inputs(project, 1, sources, Meshes));
                engine.CollectPreviews();
            }
            throw new InvalidOperationException("the picture did not reach the ring");
        }

        public void Dispose()
        {
            _reader.Dispose();
            _writer.Dispose();
        }
    }

    [Fact]
    public void ASurfaceWithoutContentShowsItsShadedColourAndTheContentBesideItIsAsItWas()
    {
        var project = Of(
            Wall("sf_left", new Vec3d(-4, 0, 0), new Vec3d(6, 6, 1), "#20C060"),
            Wall("sf_right", new Vec3d(4, 0, 0), new Vec3d(6, 6, 1), "#20C060", SourceRef.Solid("#FF8000")));

        var map = Draw(project, Eye());
        var still = Draw(project, Eye() with { EmptyInColour = true });

        Assert.Equal((0, 0, 0), Pixels.At(map, W, 16, 18));
        // 0.35 + 0.65 × the cosine at the square's middle: 4 m across, 8 m away.
        var shade = 0.35 + 0.65 * 8 / Math.Sqrt(80);
        Pixels.Near(((int)Math.Round(0x20 * shade), (int)Math.Round(0xC0 * shade), (int)Math.Round(0x60 * shade)), Pixels.At(still, W, 16, 18), 2, "the empty surface");
        Assert.Equal((255, 128, 0), Pixels.At(still, W, 48, 18));
        for (var y = 0; y < H; y++)
            Assert.True(map.AsSpan((y * W + W / 2) * 4, W / 2 * 4).SequenceEqual(still.AsSpan((y * W + W / 2) * 4, W / 2 * 4)), $"row {y} of the side with content");
    }

    [Fact]
    public void AHiddenPieceIsDrawnOnlyWhenItIsAskedFor()
    {
        // The hidden one stands far behind everything visible: the view's depth holds it too.
        var project = Of(
            Wall("sf_near", new Vec3d(-6, 0, 4), new Vec3d(1, 1, 1), "#FFFFFF", SourceRef.Solid("#0000FF")),
            Wall("sf_hidden", new Vec3d(0, 0, -400), new Vec3d(300, 300, 1), "#FFFFFF", SourceRef.Solid("#FF0000"), visible: false));

        Assert.Equal(Background, Pixels.At(Draw(project, Eye()), W, 32, 18));
        Assert.Equal((255, 0, 0), Pixels.At(Draw(project, Eye() with { ShowHidden = true }), W, 32, 18));
        Assert.False(project.Stage.Surfaces[1].Visible);
    }

    [Fact]
    public void NothingNearerThanTheCutIsDrawn()
    {
        var project = Of(
            Wall("sf_screen", Vec3d.Zero, new Vec3d(16, 9, 1), "#FFFFFF", SourceRef.Solid("#00FF00")),
            Wall("sf_wall", new Vec3d(0, 0, 4), new Vec3d(16, 9, 1), "#FFFFFF", SourceRef.Solid("#FF0000")));

        Assert.Equal((255, 0, 0), Pixels.At(Draw(project, Eye()), W, 32, 18));
        Assert.Equal((0, 255, 0), Pixels.At(Draw(project, Eye() with { NearM = 4.5 }), W, 32, 18));
        // A cut past the whole stage is still a picture: of nothing.
        Assert.Equal(Background, Pixels.At(Draw(project, Eye() with { NearM = 5000 }), W, 32, 18));
    }

    [Fact]
    public void ASmoothPicturesSlopingEdgeIsTheAverageOfFour()
    {
        var project = Of(Wall("sf_sloping", Vec3d.Zero, new Vec3d(6, 6, 1), "#FFFFFF", SourceRef.Solid("#FFFFFF"), roll: 0.35));

        int Between(byte[] picture, List<int> levels)
        {
            for (var i = 0; i < W * H; i++)
                if (picture[i * 4 + 2] != Background.R && picture[i * 4 + 2] != 255)
                    levels.Add(picture[i * 4 + 2]);
            return levels.Count;
        }

        Assert.Equal(0, Between(Draw(project, Eye()), []));
        var levels = new List<int>();
        Assert.True(Between(Draw(project, Eye(), smooth: true), levels) > 20, $"{levels.Count} pixels lie between the wall and what is behind it");
        foreach (var level in levels)
        {
            var quarters = (level - Background.R) * 4 / (255.0 - Background.R);
            Assert.True(Math.Abs(quarters - Math.Round(quarters)) < 0.04, $"{level} is {quarters:0.00} quarters of the way");
        }
        Assert.Equal(3, levels.Select(l => (int)Math.Round((l - Background.R) * 4 / (255.0 - Background.R))).Distinct().Count());
    }

    [Fact]
    public void AGeneratorIsMadeAtThePicturesSizeAndNotAtTwiceIt()
    {
        // The wall fills the view, so a checker of 8-pixel squares made at the picture's size shows them 8 pixels wide.
        var project = Scene.Project([Scene.Gen("pattern.checker", ParamSet.Empty.With("cell", 8))], [],
            stage: Stage.Empty with { Surfaces = [Wall("sf_wall", Vec3d.Zero, new Vec3d(16, 9, 1), "#FFFFFF", SourceRef.Generator("gn_test"))] });

        int Squares(byte[] picture)
        {
            var changes = 1;
            for (var x = 3; x < W; x += 2)
                if (Pixels.At(picture, W, x, 2).R > 127 != Pixels.At(picture, W, x - 2, 2).R > 127)
                    changes++;
            return changes;
        }

        Assert.Equal(W / 8, Squares(Draw(project, Eye())));
        Assert.Equal(W / 8, Squares(Draw(project, Eye(), smooth: true)));
    }

    [Fact]
    public void ASourceWithNoFrameYetIsNamedAndOneWithAFrameIsNot()
    {
        SourceRef late = SourceRef.Media("md_late"), ready = SourceRef.Media("md_ready"), unseen = SourceRef.Media("md_unseen");
        var picture = Enumerable.Repeat((byte)200, 8 * 8 * 4).ToArray();
        var sources = new FuncSources((source, _) => source == ready
            ? new ArrayLease(PixelLayout.Bgra8, 8, 8, 1, ColorMatrix.Bt709, ColorRange.Full, (picture, 32, 8, 8))
            : null);
        var project = Of(
            Wall("sf_late", new Vec3d(-4, 0, 0), new Vec3d(6, 6, 1), "#FFFFFF", late),
            Wall("sf_ready", new Vec3d(4, 0, 0), new Vec3d(6, 6, 1), "#FFFFFF", ready),
            Wall("sf_unseen", new Vec3d(0, 0, 0), new Vec3d(1, 1, 1), "#FFFFFF", unseen, visible: false));
        var missing = new HashSet<SourceRef>();

        var still = Draw(project, Eye(), smooth: true, missing, sources);

        Assert.Equal([late], missing);
        Assert.Equal((0, 0, 0), Pixels.At(still, W, 16, 18));
        Assert.Equal((200, 200, 200), Pixels.At(still, W, 48, 18));
    }

    [Fact]
    public void OnlyTheViewThatAsksIsToldWhatIsMissing()
    {
        var late = SourceRef.Media("md_late");
        var project = Of(Wall("sf_late", Vec3d.Zero, new Vec3d(6, 6, 1), "#FFFFFF", late));
        var missing = backends.Run(leg =>
        {
            using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(GpuTiming: false));
            using var views = new Views();
            var told = new HashSet<SourceRef>();
            engine.Render(Scene.Inputs(project, 1, null, Meshes));
            engine.Preview(views.Ask(Eye(), smooth: false, told));
            var asked = told.Count;
            told.Clear();
            // An output asks for the same source in the next frame, then a view that wants no names does.
            engine.Render(Scene.Inputs(project with { Outputs = [Scene.SourceOutput("op1", late, W, H)] }, 1, null, Meshes));
            engine.Preview(views.Ask(Eye(), smooth: false));
            return (asked, told.Count);
        });
        Assert.Equal((1, 0), missing);
    }

    [Fact]
    public void WithNothingAskedForMapsPictureIsTheSame()
    {
        // A stage with a selection, a floor, a projector's cone, content and a tint; nothing hidden and nothing empty, so the still's
        // two looks have nothing to change, and the defaults are the fields left out.
        var lamp = new Projector("pj1", "Lamp", Intrinsics.FromThrowRatio(1920, 1080, 1.5), LensDistortion.None,
            Pose.LookAt(new Vec3d(0, 1, 6), Vec3d.Zero, new Vec3d(0, 1, 0)), 0, "#FF2020", false, [], SolveLocks.None, 0);
        var project = Scene.Project([Scene.Gen("effect.sweep")], [], stage: Stage.Empty with
        {
            Surfaces =
            [
                Wall("sf_1", new Vec3d(-4, 0, 0), new Vec3d(6, 6, 1), "#20C060", SourceRef.Solid("#FF8000"), roll: 0.2),
                Wall("sf_2", new Vec3d(4, 0, -1), new Vec3d(6, 6, 1), "#4060C0", SourceRef.Generator("gn_test")),
            ],
            Projectors = [lamp],
        });
        foreach (var content in (ReadOnlySpan<bool>)[true, false])
        {
            var camera = Eye() with { ShowContent = content, ShowFloor = true, ShowFrusta = true, Selected = new HashSet<string> { "sf_1" } };
            var map = Draw(project, camera);
            Assert.Equal(map, Draw(project, camera with { EmptyInColour = false, ShowHidden = false, NearM = 0 }));
            Assert.Equal(map, Draw(project, camera with { EmptyInColour = true, ShowHidden = true }));
        }
    }

    [Fact]
    public void ThePictureOfTwiceTheSizeGoesWhenTheViewDoes()
    {
        var project = Of(Wall("sf_wall", Vec3d.Zero, new Vec3d(6, 6, 1), "#FFFFFF", SourceRef.Solid("#FFFFFF")));
        var (before, straight, smooth, after) = backends.Run(leg =>
        {
            using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(GpuTiming: false));
            using var views = new Views();
            void Idle()
            {
                for (var f = 0; f < 130; f++)
                {
                    engine.Render(Scene.Inputs(project, 1, null, Meshes));
                    engine.CollectPreviews();
                }
            }

            _ = views.Take(engine, project, Eye(), smooth: false);
            Idle();
            var none = leg.Census().Targets;
            _ = views.Take(engine, project, Eye(), smooth: false);
            var one = leg.Census().Targets;
            _ = views.Take(engine, project, Eye(), smooth: true);
            var two = leg.Census().Targets;
            Idle();
            return (none, one, two, leg.Census().Targets);
        });
        Assert.Equal((before + 1, before + 2, before), (straight, smooth, after));
    }
}
