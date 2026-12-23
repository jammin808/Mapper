using PlayMap.Core.Content;
using PlayMap.Core.Model;
using PlayMap.Render.Engine;
using PlayMap.Render.Generators;
using PlayMap.Render.Tests.Rhi;
using PlayMap.Tests;

namespace PlayMap.Render.Tests.Content;

/// <summary>The frame code as each leg's device draws it: every module of every band exactly black or white at whole pixels, from
/// <see cref="FrameCode"/>'s own strip; the digits between the bands and never on them; words, not a strip, where it does not fit;
/// the leader's frame whatever the generator's origin, at the show's own rate hours into it; each output its own number, the node's tag on a
/// raw picture too; the strip uploaded when the code changes and only then; and nothing allocated once warm.</summary>
[Collection("gpu")]
public sealed class FrameCodeRenderTests(BackendFixture backends)
{
    private const int Node = 0xC0DE;

    private static GeneratorContext For(int output) => new($"Output {output}", output, "#FF8800", true) { Node = Node };

    [Theory]
    [InlineData(320, 180)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(3072, 1024)]
    public void EveryModuleOfEveryBandIsExact(int width, int height)
    {
        // 205.7583 s at 60: frame 12345, its third quarter.
        var frame = GeneratorFrame.At((12345 + 0.5) / 60);
        var fields = new FrameCodeFields(12345, 2, 3, Node);
        var strip = new byte[FrameCode.Modules];
        FrameCode.Strip(fields, strip);
        var layout = FrameCode.Layout(width, height);
        foreach (var leg in backends.Legs)
        {
            var bgra = leg.Run(l =>
            {
                // The leg is every test's: what an earlier one left is taken first, so the checks below read this drawing alone.
                l.TakeErrors();
                var px = Scene.RenderGenerator(l.Device, Scene.Gen(FrameCode.KindId), width, height, frame, For(3));
                Assert.Empty(l.TakeErrors());
                return px;
            });
            for (var b = 0; b < FrameCode.Bands; b++)
            {
                var band = layout.Band(b);
                for (var y = band.Y; y < band.Bottom; y++)
                    for (var x = 0; x < width; x++)
                    {
                        var inside = x >= band.X && x < band.Right;
                        var white = inside && strip[(x - band.X) / layout.Module] != 0 ? 255 : 0;
                        if (Pixels.At(bgra, width, x, y) != (white, white, white))
                            Assert.Fail($"{leg.Name}, band {b}, pixel {x}, {y}: {Pixels.At(bgra, width, x, y)}, not {white}");
                    }
            }
            // The digits: light in both gaps, for people.
            Assert.True(Lit(bgra, width, layout.Top + layout.BandHeight, layout.Middle) > 40, $"{leg.Name}: no digits above");
            Assert.True(Lit(bgra, width, layout.Middle + layout.BandHeight, layout.Bottom) > 40, $"{leg.Name}: no words below");
        }
    }

    [Fact]
    public void ARasterTooSmallSaysSoInWordsAndDrawsNoStrip()
    {
        foreach (var leg in backends.Legs)
        {
            leg.Run(l =>
            {
                l.TakeErrors();
                using var services = new RenderServices(l.Device);
                using var host = new GeneratorHost(services);
                foreach (var (w, h, output, words) in ((int, int, int, string)[])
                    [(200, 120, 1, "too narrow for a frame code: 292 pixels across is the least"),
                     (640, 40, 1, "too short for a frame code: 54 rows is the least"),
                     (640, 360, 64, "output 64 is past the frame code's 63")])
                {
                    host.BeginFrame(1);
                    var bgra = Scene.ReadTexture(l.Device, host.Render(Scene.Gen(FrameCode.KindId), w, h, For(output), GeneratorFrame.At(1)));
                    Assert.Empty(host.Faults());
                    Assert.Equal(words, host.RendererOf("gn_test", w, h)!.Words);
                    Assert.True(Lit(bgra, w, 0, h) > 40, "the words are drawn");
                    // The words, centred: nothing where a strip's bands would lie.
                    Assert.Equal(0, Lit(bgra, w, 0, h / 10));
                }
                Assert.Empty(l.TakeErrors());
            });
        }
    }

    [Fact]
    public void TheLeadersFrameIsDrawnWhateverTheOriginAndEachOutputSaysItsNumber()
    {
        const int w = 640, h = 180;
        foreach (var leg in backends.Legs)
        {
            leg.Run(l =>
            {
                l.TakeErrors();
                using var services = new RenderServices(l.Device);
                using var host = new GeneratorHost(services);
                var g = Scene.Gen(FrameCode.KindId) with { OriginNs = 7_000_000_000 };
                host.BeginFrame(1);
                foreach (var output in (int[])[1, 2])
                {
                    var bgra = Scene.ReadTexture(l.Device, host.Render(g, w, h, For(output), GeneratorFrame.At(20.0)));
                    Assert.Equal(Painted(new FrameCodeFields(1200, 0, output, Node), w, h), TopBand(bgra, w, h));
                }
                // The next frame draws the next code: the strip is uploaded again.
                host.BeginFrame(2);
                var next = Scene.ReadTexture(l.Device, host.Render(g, w, h, For(1), GeneratorFrame.At(20.0 + 1 / 60.0)));
                Assert.Equal(Painted(new FrameCodeFields(1201, 0, 1, Node), w, h), TopBand(next, w, h));
                Assert.Empty(l.TakeErrors());
            });
        }
    }

    [Theory]
    [InlineData("60000/1001", 60000, 1001)]
    [InlineData("24", 24, 1)]
    [InlineData("50", 50, 1)]
    [InlineData("120", 120, 1)]
    public void TheShowsOwnRateNamesTheFrameHoursIntoIt(string rate, int frames, int seconds)
    {
        const int w = 640, h = 180;
        var project = Scene.Project([Scene.Gen(FrameCode.KindId)],
            [Scene.SourceOutput("op1", SourceRef.Generator("gn_test"), w, h), Scene.SourceOutput("op2", SourceRef.Generator("gn_test"), w, h)]);
        project = project with { Settings = project.Settings with { FrameRate = rate } };
        foreach (var leg in backends.Legs)
        {
            leg.Run(l =>
            {
                l.TakeErrors();
                using var engine = new RenderEngine(l.Device, new RenderEngineOptions(GpuTiming: false)) { NodeTag = Node };
                var px = new byte[w * h * 4];
                foreach (var (frame, quarter) in ((long, int)[])[(12345, 2), (3 * 3600L * frames / seconds + 7, 1), (11 * 3600L * frames / seconds + 1, 3)])
                {
                    // Two fifths into the quarter, in whole nanoseconds: no rounding of the test's own near a boundary.
                    var leaderNs = (long)((Int128)((4 * frame + quarter) * 5 + 2) * seconds * 1_000_000_000 / (20L * frames));
                    engine.Render(Scene.Inputs(project) with { LeaderNs = leaderNs });
                    for (var i = 0; i < 2; i++)
                    {
                        Assert.True(engine.ReadOutput(project.Outputs[i].Id, px));
                        Assert.Equal(Painted(new FrameCodeFields((int)(frame & 0xFFFF), quarter, i + 1, Node), w, h), TopBand(px, w, h));
                    }
                }
                Assert.Empty(engine.GeneratorFaults());
                Assert.Empty(l.TakeErrors());
            });
        }
    }

    private sealed class RawOn(string outputId, SourceRef source) : IRawOutputs
    {
        public SourceRef? For(string id) => id == outputId ? source : null;
    }

    [Fact]
    public void ARawPictureSaysTheNodeAndNoOutput()
    {
        const int w = 640, h = 180;
        var code = SourceRef.Generator("gn_test");
        var project = Scene.Project([Scene.Gen(FrameCode.KindId)], [Scene.SourceOutput("op1", SourceRef.Solid("#FF0000"), w, h)]);
        foreach (var leg in backends.Legs)
        {
            leg.Run(l =>
            {
                l.TakeErrors();
                using var engine = new RenderEngine(l.Device, new RenderEngineOptions(GpuTiming: false)) { NodeTag = Node };
                var px = new byte[w * h * 4];
                engine.Render(Scene.Inputs(project, 20) with { Raw = new RawOn("op1", code) });
                Assert.True(engine.ReadOutput("op1", px));
                Assert.Equal(Painted(new FrameCodeFields(1200, 0, 0, Node), w, h), TopBand(px, w, h));
                Assert.Empty(l.TakeErrors());
            });
        }
    }

    [Fact]
    public void TheStripIsUploadedWhenTheCodeChangesAndOnlyThen()
    {
        foreach (var leg in backends.Legs)
        {
            leg.Run(l =>
            {
                l.TakeErrors();
                var device = new RecordingDevice(l.Device);
                using var services = new RenderServices(device) { GpuTiming = false };
                using var host = new GeneratorHost(services);
                var g = Scene.Gen(FrameCode.KindId);
                Core.Gpu.GpuTexture? strip = null;
                // The same quarter of a frame, drawn three times over; the next quarter; and that one again.
                var frame = 0;
                foreach (var (seconds, uploads) in ((double, int)[])[(20.0, 1), (20.0, 1), (20.001, 1), (20.0 + 1.1 / 240, 2), (20.0 + 1.2 / 240, 2)])
                {
                    device.Log.Clear();
                    host.BeginFrame(++frame);
                    host.Render(g, 640, 180, For(1), GeneratorFrame.At(seconds));
                    var sampled = device.Log.SelectMany(e => e.Sampled).Where(t => t.Width == FrameCode.Modules && t.Height == 1).ToList();
                    // Drawn each time, one draw a band, from one texture: only its content is kept.
                    Assert.Equal(FrameCode.Bands, sampled.Count);
                    strip ??= sampled[0];
                    Assert.All(sampled, t => Assert.Same(strip, t));
                    Assert.Equal(uploads, strip.Version);
                }
                Assert.Empty(l.TakeErrors());
            });
        }
    }

    [Fact]
    public void AWarmFrameAllocatesNothing()
    {
        foreach (var leg in backends.Legs)
        {
            leg.Run(l =>
            {
                l.TakeErrors();
                using var services = new RenderServices(l.Device) { GpuTiming = false };
                using var host = new GeneratorHost(services);
                var g = Scene.Gen(FrameCode.KindId);
                var context = For(1);
                for (var i = 1; i <= 5; i++)
                    Draw(host, g, context, i);
                var start = Allocations.Start();
                for (var i = 6; i <= 130; i++)
                    Draw(host, g, context, i);
                Assert.Equal(0, Allocations.Since(start));
                Assert.Empty(host.Faults());
                Assert.Empty(l.TakeErrors());
            });
        }
    }

    private static void Draw(GeneratorHost host, Core.Model.Generator g, GeneratorContext context, int i)
    {
        host.BeginFrame(i);
        host.Render(g, 640, 180, context, GeneratorFrame.At(i / 60.0));
    }

    /// <summary>The pixels lit between two rows.</summary>
    private static int Lit(byte[] bgra, int width, int from, int to)
    {
        var n = 0;
        for (var y = from; y < to; y++)
            for (var x = 0; x < width; x++)
                if (Pixels.At(bgra, width, x, y).G > 100)
                    n++;
        return n;
    }

    private static byte[] Painted(FrameCodeFields fields, int w, int h)
    {
        var grey = new byte[w * h];
        FrameCode.Paint(grey, w, h, fields);
        return grey[(FrameCode.Layout(w, h).Top * w)..((FrameCode.Layout(w, h).Top + 1) * w)];
    }

    private static byte[] TopBand(byte[] bgra, int w, int h) =>
        [.. Enumerable.Range(0, w).Select(x => (byte)Pixels.At(bgra, w, x, FrameCode.Layout(w, h).Top).G)];
}
