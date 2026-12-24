using PlayMap.Core.Calibration;
using PlayMap.Core.Content;
using PlayMap.Core.Geometry;
using PlayMap.Core.Mapping;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Render.Engine;
using Xunit.Abstractions;

namespace PlayMap.Render.Tests.Content;

/// <summary>The frame code through the real output stage and into its reader: a corner pin, a curve, a blend, a mask and a trim. Each
/// band is read right or refused, never read wrong, and a curve is read up to the bow at which no three level lines stay inside a
/// band. A projector's picture and its preview on the desk say the projector's own output and the node.</summary>
[Collection("gpu")]
public sealed class FrameCodeWarpTests(BackendFixture backends, ITestOutputHelper log)
{
    private const int W = 1280;
    private const int H = 720;

    /// <summary>The leader's second 20 at 60, on the project's first output.</summary>
    private static readonly FrameCodeFields Shown = new(1200, 0, 1, 0xC0DE);

    private static readonly FrameCodeLayout Layout = FrameCode.Layout(W, H);

    [Fact]
    public void UnwarpedEveryBandReads() => Assert.Equal(3, Reads("flat", new TestStage()));

    [Fact]
    public void AKeystoneIsReadThroughItsSlopeAndItsScale()
    {
        // The right edge 0.72 as tall as the left, as a projector off to one side has it: the outer bands slope, the middle one hardly.
        Assert.Equal(3, Reads("keystone", Pinned(new Vec2d(0.02, 0.02), new Vec2d(-0.03, 0.16), new Vec2d(-0.03, -0.12), new Vec2d(0.02, -0.02))));
        Assert.Equal(3, Reads("slight keystone", Pinned(new Vec2d(0.01, 0.01), new Vec2d(-0.02, 0.03), new Vec2d(-0.01, -0.02), new Vec2d(0.02, -0.01))));
    }

    private static TestStage Pinned(Vec2d topLeft, Vec2d topRight, Vec2d bottomRight, Vec2d bottomLeft)
    {
        var stage = new TestStage();
        stage.Warps["op1"] = WarpMeshBuilder.Build(new OutputWarp(true, new CornerPin(topLeft, topRight, bottomRight, bottomLeft), null));
        return stage;
    }

    [Fact]
    public void ACurveIsReadUntilNoThreeLevelLinesStayInsideABand()
    {
        // The bow is how far the middle of a strip lies under its ends, in rows of the output.
        var least = int.MaxValue;
        for (var bow = 0; bow <= Layout.BandHeight + 16; bow += 4)
        {
            var stage = new TestStage();
            stage.Warps["op1"] = Bowed(bow);
            var bands = Reads($"bow {bow} rows", stage);
            if (bow <= Layout.BandHeight - 8)
                Assert.Equal(3, bands);
            if (bands < 3)
                least = Math.Min(least, bow);
        }
        log.WriteLine($"bands {Layout.BandHeight} rows high: the first bow a band is not read at is {least} rows, {100.0 * least / H:0.0} % of the height");
        Assert.InRange(least, Layout.BandHeight - 7, Layout.BandHeight + 16);
    }

    [Fact]
    public void ABlendIsReadWhereItLeavesLightAndRefusedWhereItLeavesNone()
    {
        Assert.Equal(3, Reads("blend to 0.25", Blended(0.25f)));
        Assert.Equal(0, Reads("blend to 0", Blended(0)));
        // A pedestal lifts the black and the code stays: only differences are read.
        Assert.Equal(3, Reads("blend with a pedestal", Blended(0.4f, 0.08f)));
    }

    [Fact]
    public void AMaskTakesTheBandsItCoversAndLeavesTheRest()
    {
        // The bottom right quarter dark: the lower band ends in it, the middle one's lower rows do.
        var values = new float[64 * 36];
        for (var y = 0; y < 36; y++)
            for (var x = 0; x < 64; x++)
                values[y * 64 + x] = x >= 36 && y >= 22 ? 0 : 1;
        var stage = new TestStage();
        stage.Masks["op1"] = new CoverageMap(64, 36, values);
        var reading = Read(stage);
        Assert.Equal(2, reading.Sightings.Length);
        Assert.All(reading.Sightings, s => Assert.Equal(Shown, s.Fields));
        Assert.Contains(reading.Refusals, r => r.Reason == FrameCodeRefusal.CutOff && r.FirstRow >= Layout.Bottom - 2);
    }

    [Fact]
    public void ATrimMovesLevelsNotTheCode()
    {
        var trim = ColorTrim.Neutral with { Brightness = 0.8, Contrast = 0.6, Gamma = 1.6, Lift = 0.05 };
        Assert.Equal(3, Reads("trim", new TestStage(), o => o with { Color = trim }));
    }

    [Fact]
    public void AProjectorsPictureAndItsPreviewSayItsOutputAndTheNode()
    {
        const int w = 640, h = 360;
        // A wall square to the lamp, its content the code: the lamp drives the second output.
        var mesh = new MeshData([-0.6f, -0.34f, 0, 0.6f, -0.34f, 0, 0.6f, 0.34f, 0, -0.6f, 0.34f, 0], [], [0, 1, 1, 1, 1, 0, 0, 0], [0, 1, 2, 0, 2, 3]);
        var stage = new TestStage();
        stage.Meshes["ms1"] = mesh;
        var code = SourceRef.Generator("gn_test");
        var wall = new Surface("sf1", "Wall", "ms1", Transform3.Identity, [], new SurfaceContent(SurfaceMapping.Uv, code, new RectD(0, 0, 1, 1), null), 1, [], true, false, "#20C060", []);
        var pose = Pose.LookAt(new Vec3d(0, 0, 2), Vec3d.Zero, new Vec3d(0, 1, 0));
        var lamp = new Projector("pj1", "Lamp", Intrinsics.FromThrowRatio(w, h, 1.5), LensDistortion.None, pose, 0, "#FF2020", false, [], SolveLocks.None, 0);
        var project = Scene.Project([Scene.Gen(FrameCode.KindId)],
            [Scene.SourceOutput("op1", SourceRef.Solid("#000000"), w, h), Scene.SourceOutput("op2", SourceRef.None, w, h) with { Mode = OutputMode.Projector, ProjectorId = "pj1" }],
            stage: Stage.Empty with { Surfaces = [wall], Projectors = [lamp] });
        var path = PreviewRing.PathFor("test", Guid.NewGuid().ToString("N"));
        using var writer = new PreviewRingWriter(path, w, h);
        using var reader = new PreviewRingReader(path);
        var (air, preview) = backends.Run(leg =>
        {
            leg.TakeErrors();
            using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(GpuTiming: false)) { NodeTag = Shown.Node };
            var (px, view, got) = (new byte[w * h * 4], new byte[w * h * 4], false);
            for (var f = 0; f < 30 && !got; f++)
            {
                engine.Render(Scene.Inputs(project, 20, stage: stage));
                engine.Preview(new PreviewRequest("v_lamp", writer, w, h, ProjectorId: "pj1"));
                got = reader.TryRead(view, 0, out _);
            }
            Assert.True(got, "the preview reached the ring");
            Assert.True(engine.ReadOutput("op2", px));
            Assert.Empty(leg.TakeErrors());
            return (px, view);
        });
        foreach (var picture in (byte[][])[air, preview])
        {
            var reading = new FrameCodeReader().Read(Grey(picture), w, h);
            Assert.Equal(FrameCode.Bands, reading.Sightings.Length);
            Assert.All(reading.Sightings, s => Assert.Equal(Shown with { Output = 2 }, s.Fields));
        }
    }

    private static TestStage Blended(float edge, float pedestal = 0)
    {
        // From the middle to 0.7 of the width the light falls to the edge's weight: the strips end at 0.78.
        const int w = 64, h = 36;
        var (weights, lift) = (new float[w * h], new float[w * h]);
        for (var i = 0; i < w * h; i++)
        {
            var into = Math.Clamp((i % w / (float)w - 0.5f) / 0.2f, 0, 1);
            weights[i] = 1 + (edge - 1) * into;
            lift[i] = pedestal;
        }
        var stage = new TestStage();
        stage.Blends["op1"] = new BlendMap("op1", w, h, weights, lift);
        return stage;
    }

    /// <summary>The picture hung on a curve: every column as tall as it was, a strip's middle lower than its two ends by the bow.</summary>
    private static WarpMeshGeometry Bowed(double rows)
    {
        const int cols = 65, lines = 2;
        var (positions, coords) = (new float[cols * lines * 2], new float[cols * lines * 2]);
        var indices = new List<uint>();
        for (var r = 0; r < lines; r++)
            for (var c = 0; c < cols; c++)
            {
                var (u, v, i) = (c / (cols - 1.0), r / (lines - 1.0), (r * cols + c) * 2);
                var side = (u - 0.5) * W / (Layout.BandWidth / 2.0);
                (positions[i], positions[i + 1]) = ((float)u, (float)(v + rows / H * (0.5 - side * side)));
                (coords[i], coords[i + 1]) = ((float)u, (float)v);
                if (r + 1 < lines && c + 1 < cols)
                {
                    var at = (uint)(r * cols + c);
                    indices.AddRange([at, at + 1, at + cols + 1, at, at + cols + 1, at + cols]);
                }
            }
        return new WarpMeshGeometry(positions, coords, [.. indices], cols, lines);
    }

    /// <summary>How many bands say the code; a sighting that says anything else fails here.</summary>
    private int Reads(string what, TestStage stage, Func<Output, Output>? change = null)
    {
        var reading = Read(stage, change);
        Assert.All(reading.Sightings, s => Assert.Equal(Shown, s.Fields));
        log.WriteLine($"{what}: {reading.Sightings.Length} read, refused: {string.Join(", ", reading.Refusals.Select(r => $"{FrameCodeReading.Words(r.Reason)} ({r.FirstRow}-{r.LastRow})"))}");
        return reading.Sightings.Length;
    }

    private FrameCodeReading Read(TestStage stage, Func<Output, Output>? change = null)
    {
        var output = Scene.SourceOutput("op1", SourceRef.Generator("gn_test"), W, H);
        var project = Scene.Project([Scene.Gen(FrameCode.KindId)], [change is null ? output : change(output)]);
        var bgra = backends.Run(leg =>
        {
            // The leg is every test's: what an earlier one left is taken first, so the check below reads this drawing alone.
            leg.TakeErrors();
            using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(GpuTiming: false)) { NodeTag = Shown.Node };
            engine.Render(Scene.Inputs(project, 20, stage: stage));
            var px = new byte[W * H * 4];
            Assert.True(engine.ReadOutput("op1", px));
            Assert.Empty(engine.GeneratorFaults());
            Assert.Empty(leg.TakeErrors());
            return px;
        });
        return new FrameCodeReader().Read(Grey(bgra), W, H);
    }

    private static byte[] Grey(byte[] bgra)
    {
        var grey = new byte[bgra.Length / 4];
        for (var i = 0; i < grey.Length; i++)
            grey[i] = bgra[i * 4 + 1];
        return grey;
    }
}
