using System.Text.Json;
using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan;
using PlayMap.Core.Time;
using PlayMap.Engine.Scanning;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Phone;

/// <summary>The outputs as a scan's display: the grey frame each output shows now, every present counted and stamped on the clock the
/// camera's pictures are.</summary>
internal sealed class LitGlass : IScanDisplay
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, byte[]> _frames = new(StringComparer.Ordinal);
    private int _presents;

    /// <summary>What went up, in order: the output and its grey picture.</summary>
    public List<(string OutputId, byte[] Gray)> Shown { get; } = [];

    /// <summary>Called with each picture as it goes up, on the scan's thread.</summary>
    public Action<int>? Showing { get; set; }

    /// <summary>What the outputs' host says of an output it will not show a picture on (null: it shows it).</summary>
    public Func<string, byte[], string?>? Refusing { get; set; }

    public int Releases { get; private set; }

    public int Presents => Volatile.Read(ref _presents);

    /// <summary>What each output shows now, read in one instant, and that instant.</summary>
    public (Dictionary<string, byte[]> Frames, long AtNs) Read()
    {
        lock (_gate)
            return (new Dictionary<string, byte[]>(_frames, StringComparer.Ordinal), MonoClock.Instance.NowNs);
    }

    public Task<long> ShowAsync(string outputId, ReadOnlyMemory<byte> gray8, int width, int height, CancellationToken ct)
    {
        long at;
        var gray = gray8.ToArray();
        if (Refusing?.Invoke(outputId, gray) is { } why)
            return Task.FromException<long>(new InvalidOperationException(why));
        lock (_gate)
        {
            _frames[outputId] = gray;
            Shown.Add((outputId, gray));
            at = MonoClock.Instance.NowNs;
        }
        var n = Interlocked.Increment(ref _presents);
        Showing?.Invoke(n);
        return Task.FromResult(at);
    }

    public void Release()
    {
        Releases++;
        lock (_gate)
            _frames.Clear();
    }
}

/// <summary>A streaming camera that stands at one of the multi-view scene's places and sees the scene lit by what the outputs show now:
/// each pixel the surface the simulator traced for it, lit by each projector's output at that point's place in its raster (bilinear,
/// gamma 2.2) over a little ambient. A picture arrives every 16 ms, stamped when the outputs were read for it.</summary>
internal sealed class LitCamera : IScanCamera
{
    private const double Ambient = 0.03;
    private const double Gain = 0.8;
    private static readonly double[] Lut = Enumerable.Range(0, 256).Select(i => Math.Pow(i / 255.0, 2.2)).ToArray();
    private readonly LitGlass _glass;
    private readonly (string OutputId, SimGeometry Geometry)[] _lit;
    private long _generation;

    /// <summary>The camera's stand is knocked: from now on it sees the scene from where <paramref name="moved"/> leaves it.</summary>
    public void Knock(Func<SimDevice, SimDevice> moved)
    {
        for (var i = 0; i < _lit.Length; i++)
        {
            var scene = _lit[i].Geometry.Scene;
            _lit[i] = (_lit[i].OutputId, new SimGeometry(scene with { Camera = moved(scene.Camera) }));
        }
    }

    public LitCamera(LitGlass glass, int view, IReadOnlyList<(string OutputId, Intrinsics Prior)> projectors)
    {
        _glass = glass;
        var rig = new SimulatedRig(SimulatedRig.ViewsScene, MultiViewScanKit.CameraWidth, MultiViewScanKit.CameraHeight, [.. projectors.Select(p => p.Prior)], view,
            [.. Enumerable.Range(0, projectors.Count)]);
        _lit = [.. projectors.Select((p, j) => (p.OutputId, rig.Simulator(j, ScanPlan.Create(p.Prior.Width, p.Prior.Height, new ScanPlanOptions { Mode = ScanMode.Fast })).Geometry))];
    }

    public string Problem => Silent ? "unplugged" : "";

    /// <summary>The camera sends nothing more.</summary>
    public bool Silent { get; set; }

    /// <summary>Every other picture of the camera's is half as high.</summary>
    public bool Halves { get; set; }

    public Task<bool> OpenAsync(CancellationToken ct) => Task.FromResult(true);

    public async Task<CameraFrame?> NextAsync(long afterGeneration, TimeSpan timeout, CancellationToken ct)
    {
        await Task.Delay(16, ct);
        if (Silent)
            return null;
        var (frames, at) = _glass.Read();
        var first = _lit[0].Geometry;
        var image = new byte[first.Width * first.Height];
        for (var i = 0; i < image.Length; i++)
        {
            if (first.Triangles[i] < 0)
                continue;
            var light = Ambient;
            foreach (var (outputId, g) in _lit)
            {
                if (!frames.TryGetValue(outputId, out var shown) || float.IsNaN(g.RasterX[i]) || g.Occluded[i])
                    continue;
                var k = g.Scene.Projector.Intrinsics;
                light += Gain * g.Cos[i] * Sample(shown, k.Width, k.Height, g.RasterX[i] - 0.5, g.RasterY[i] - 0.5);
            }
            image[i] = (byte)Math.Clamp(Math.Round(255 * first.Albedo[i] * light), 0, 255);
        }
        var generation = Interlocked.Increment(ref _generation);
        var height = Halves && generation % 2 == 0 ? first.Height / 2 : first.Height;
        return new CameraFrame(image[..(first.Width * height)], first.Width, height, at, generation);
    }

    private static double Sample(byte[] gray, int w, int h, double x, double y)
    {
        var x0 = (int)Math.Floor(x);
        var y0 = (int)Math.Floor(y);
        var fx = x - x0;
        var fy = y - y0;
        double At(int px, int py) => Lut[gray[Math.Clamp(py, 0, h - 1) * w + Math.Clamp(px, 0, w - 1)]];
        return (1 - fy) * ((1 - fx) * At(x0, y0) + fx * At(x0 + 1, y0)) + fy * ((1 - fx) * At(x0, y0 + 1) + fx * At(x0 + 1, y0 + 1));
    }

    public void Dispose()
    {
        // Nothing is held: the pictures are made from the glass.
    }
}

/// <summary>
/// Views of a scan through a camera that streams (not one that pairs its pictures by what they show): each view's run measures the
/// camera's latency with its white flashes per projector before its patterns go up on the outputs (through the display the render host
/// marks raw, so LED fixtures and sends darken as for any scan); the view keeps what it measured, the scan answers each projector's from
/// its newest view, STATE and SCAN VIEWS show each view's, and the scan's folder keeps them through a restart.
/// </summary>
public sealed class StreamingViewsTests(ITestOutputHelper output)
{
    private static Output ProjectorOutput(string id, string projectorId) =>
        new(id, id, OutputKind.Virtual, "", MultiViewScanKit.ProjectorWidth, MultiViewScanKit.ProjectorHeight, 60, OutputMode.Projector, projectorId,
            SourceRef.None, new RectD(0, 0, MultiViewScanKit.ProjectorWidth, MultiViewScanKit.ProjectorHeight), OutputWarp.None, BlendSettings.Default,
            ColorTrim.Neutral, [], new RectD(0, 0, 1, 1), 0, true);

    /// <summary>A flash stays on the glass until the camera has sent the pictures that measure it: with no hold at all (a camera far
    /// slower than the node's hold, as on a loaded machine) every projector's latency is still measured from its flashes, never the
    /// fallback.</summary>
    [Fact]
    public async Task AFlashStaysUpUntilTheCameraHasSentThePicturesThatMeasureIt()
    {
        var p = MultiViewScanKit.Project();
        p = p with { Outputs = [ProjectorOutput("op00000001", MultiViewScanKit.Pj1), ProjectorOutput("op00000002", MultiViewScanKit.Pj2)] };
        p = p.WithStage(s => s with { Cameras = s.Cameras.Update(MultiViewScanKit.Camera, c => c with { SourceKind = CameraSourceKind.Device, Source = "lit" }) });
        var priors = p.Stage.Projectors.Select(x => x.Intrinsics).ToList();
        var glass = new LitGlass();
        var rig = new OpsRig(project: p, display: glass, scan: new ScanRunnerOptions
        {
            OpenCamera = _ => new LitCamera(glass, 0, [("op00000001", priors[0]), ("op00000002", priors[1])]),
            LatencyFlashes = 2,
            FlashHold = TimeSpan.Zero,
        });
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} {MultiViewScanKit.Pj2} MODE FAST");
            var view = Assert.Single(rig.Scanner.Find(id)!.Captured);
            Assert.Equal([MultiViewScanKit.Pj1, MultiViewScanKit.Pj2], view.Latencies.Select(l => l.ProjectorId));
            Assert.All(view.Latencies, l =>
            {
                output.WriteLine($"{l.ProjectorId}: {l.Latency.Words}");
                Assert.True(l.Latency.Transitions > 0, l.Latency.Words);
                Assert.InRange(l.Latency.LatencyMs, 0, 500);
            });
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    [Fact]
    public async Task EachViewKeepsTheLatencyItsFlashesMeasuredThroughTheSolveAndARestart()
    {
        var p = MultiViewScanKit.Project();
        p = p with { Outputs = [ProjectorOutput("op00000001", MultiViewScanKit.Pj1), ProjectorOutput("op00000002", MultiViewScanKit.Pj2)] };
        p = p.WithStage(s => s with { Cameras = s.Cameras.Update(MultiViewScanKit.Camera, c => c with { SourceKind = CameraSourceKind.Device, Source = "lit" }) });
        var priors = p.Stage.Projectors.Select(x => x.Intrinsics).ToList();

        // The camera sees a flash: white on one output lifts its picture's mean by more than the estimator's smallest step.
        var probe = new LitGlass();
        using (var look = new LitCamera(probe, 0, [("op00000001", priors[0]), ("op00000002", priors[1])]))
        {
            var dark = LatencyEstimator.MeanBrightness((await look.NextAsync(0, TimeSpan.FromSeconds(1), CancellationToken.None))!.Gray);
            var white = new byte[MultiViewScanKit.ProjectorWidth * MultiViewScanKit.ProjectorHeight];
            Array.Fill(white, (byte)255);
            await probe.ShowAsync("op00000001", white, MultiViewScanKit.ProjectorWidth, MultiViewScanKit.ProjectorHeight, CancellationToken.None);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var lit = LatencyEstimator.MeanBrightness((await look.NextAsync(0, TimeSpan.FromSeconds(1), CancellationToken.None))!.Gray);
            output.WriteLine($"dark {dark:0.0}, lit {lit:0.0}, a picture in {sw.Elapsed.TotalMilliseconds:0} ms");
            Assert.True(lit - dark > 2 * new LatencyEstimator().MinStep, $"dark {dark:0.0}, lit {lit:0.0}");
        }

        var glass = new LitGlass();
        var views = 0;
        var rig = new OpsRig(project: p, display: glass, scan: new ScanRunnerOptions
        {
            // Each run opens the camera afresh, at the scene's next place.
            OpenCamera = _ => new LitCamera(glass, Interlocked.Increment(ref views) - 1, [("op00000001", priors[0]), ("op00000002", priors[1])]),
            // Each flash held as long as a node holds it: a slow machine's pictures still fall several to a flash.
            LatencyFlashes = 2,
        });
        try
        {
            var line = $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} {MultiViewScanKit.Pj2} MODE FAST";
            var id = await MultiViewScanKit.ScanAsync(rig, line);
            var one = rig.Scanner.Find(id)!;
            var first = Assert.Single(one.Captured);
            Assert.Equal([MultiViewScanKit.Pj1, MultiViewScanKit.Pj2], first.Latencies.Select(l => l.ProjectorId));
            Assert.All(first.Latencies, l =>
            {
                output.WriteLine($"v1 {l.ProjectorId}: {l.Latency.Words}");
                Assert.True(l.Latency.Transitions > 0, l.Latency.Words);
                Assert.InRange(l.Latency.LatencyMs, 0, 500);
            });
            Assert.Equal(first.Latencies.Select(l => (l.ProjectorId, l.Latency)), one.Latencies);
            var shownForOne = glass.Presents;
            Assert.Equal(TwoProjectorsPresents, shownForOne);

            // A second view INTO the scan, from another place: its own flashes, its own latencies; the patterns went up on the display.
            Assert.Equal(id, await MultiViewScanKit.ScanAsync(rig, line + " INTO " + id));
            Assert.Equal(2 * TwoProjectorsPresents, glass.Presents);
            var two = rig.Scanner.Find(id)!;
            Assert.NotNull(two.Multi);
            Assert.Equal(["v1", "v2"], two.Captured.Select(v => v.Id));
            Assert.Equal(first.Latencies, two.Captured[0].Latencies);
            var second = two.Captured[1].Latencies;
            Assert.Equal([MultiViewScanKit.Pj1, MultiViewScanKit.Pj2], second.Select(l => l.ProjectorId));
            Assert.All(second, l => Assert.True(l.Latency.Transitions > 0, l.Latency.Words));
            // The scan's latency for each projector is its newest view's.
            Assert.Equal(second.Select(l => (l.ProjectorId, l.Latency)), two.Latencies);

            // STATE and SCAN VIEWS show each view's.
            var state = rig.State().GetProperty("scan").GetProperty("views");
            var reply = JsonDocument.Parse(await rig.Ok("SCAN VIEWS " + id)).RootElement.GetProperty("views");
            foreach (var shown in new[] { state, reply })
            {
                Assert.Equal(2, shown.GetArrayLength());
                foreach (var (row, view) in shown.EnumerateArray().Zip(two.Captured))
                {
                    var latencies = row.GetProperty("latencies").EnumerateArray().ToList();
                    Assert.Equal(view.Latencies.Select(l => l.ProjectorId), latencies.Select(l => l.GetProperty("projector").GetString()));
                    Assert.Equal(view.Latencies.Select(l => Math.Round(l.Latency.LatencyMs, 1)), latencies.Select(l => l.GetProperty("ms").GetDouble()));
                    Assert.All(latencies, l => Assert.True(l.GetProperty("measured").GetBoolean()));
                }
            }

            // Read back from the scan's folder alone, every view keeps what it measured, and the scan answers its newest views'.
            var back = ScanArchive.Load(rig.Folder, ScanArchive.DataPath(id))!;
            Assert.Equal(two.Captured.Select(v => v.Latencies.ToArray()), back.Captured.Select(v => v.Latencies.ToArray()));
            Assert.Equal(two.Latencies, back.Latencies);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    private const int Flashes = 2;

    /// <summary>A black before the first flash, then a white and a black for each.</summary>
    private const int FlashPresents = 1 + 2 * Flashes;

    private static readonly ScanPlan Fast = ScanPlan.Create(MultiViewScanKit.ProjectorWidth, MultiViewScanKit.ProjectorHeight, new ScanPlanOptions { Mode = ScanMode.Fast });

    /// <summary>A scan of one projector shows, besides its flashes and its patterns, one picture before the patterns and the same after them.</summary>
    private static readonly int OneProjectorPresents = FlashPresents + 1 + Fast.Count + 1;

    /// <summary>Of two, each of theirs; and black on the one that waits, on each as its turn ends, and on the first after its last look.</summary>
    private static readonly int TwoProjectorsPresents = 2 * OneProjectorPresents + 1 + 2 + 1;

    /// <summary>A scan of the first one or two projectors through a streaming camera; <paramref name="at"/> hears each present's number, on
    /// the scan's thread, once its picture is up.</summary>
    private static (OpsRig Rig, LitGlass Glass) Streaming(int projectors, Action<OpsRig, LitCamera, int>? at = null)
    {
        var p = MultiViewScanKit.Project();
        p = p with { Outputs = [ProjectorOutput("op00000001", MultiViewScanKit.Pj1), ProjectorOutput("op00000002", MultiViewScanKit.Pj2)] };
        p = p.WithStage(s => s with { Cameras = s.Cameras.Update(MultiViewScanKit.Camera, c => c with { SourceKind = CameraSourceKind.Device, Source = "lit" }) });
        var lit = p.Stage.Projectors.Take(projectors).Select((x, i) => ($"op0000000{i + 1}", x.Intrinsics)).ToList();
        var glass = new LitGlass();
        LitCamera? camera = null;
        var rig = new OpsRig(project: p, display: glass, scan: new ScanRunnerOptions
        {
            OpenCamera = _ => camera = new LitCamera(glass, 0, lit),
            LatencyFlashes = Flashes,
        });
        glass.Showing = n =>
        {
            if (camera is not null)
                at?.Invoke(rig, camera, n);
        };
        return (rig, glass);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStreamingCameraKnockedBetweenTheColumnsAndTheRowsIsSaid(bool knocked)
    {
        var rows = Fast.Frames.First(f => f.Axis == ScanAxis.Rows).Index;
        var (rig, glass) = Streaming(1, (_, camera, n) =>
        {
            if (knocked && n == FlashPresents + 1 + rows)
                camera.Knock(c => MultiViewScanKit.Knocked(c, 3));
        });
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} MODE FAST");
            var row = Assert.Single(Assert.Single(rig.Scanner.Find(id)!.Captured).Stillness);
            output.WriteLine(row.ToString());
            Assert.Equal(knocked ? ScanStillness.Moved : ScanStillness.Still, row.Answer);
            Assert.InRange(row.CameraPx, knocked ? 2 : 0, knocked ? 4 : 0.2);
            Assert.Equal(OneProjectorPresents, glass.Presents);
            Assert.Equal(glass.Shown[FlashPresents].Gray, glass.Shown[^1].Gray);
            Assert.Equal(1, glass.Releases);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>The camera sees every output of the scan: while one shows anything, the others are black, whatever they were playing before.</summary>
    [Fact]
    public async Task AnOutputThatWaitsItsTurnIsBlack()
    {
        var (rig, glass) = Streaming(2);
        try
        {
            var video = new byte[MultiViewScanKit.ProjectorWidth * MultiViewScanKit.ProjectorHeight];
            Array.Fill(video, (byte)180);
            await glass.ShowAsync("op00000002", video, MultiViewScanKit.ProjectorWidth, MultiViewScanKit.ProjectorHeight, CancellationToken.None);
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} {MultiViewScanKit.Pj2} MODE FAST");
            var now = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["op00000002"] = video };
            var lit = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (outputId, gray) in glass.Shown.Skip(1))
            {
                now[outputId] = gray;
                if (gray.Any(v => v > 0))
                {
                    lit.Add(outputId);
                    Assert.All(now.Where(o => o.Key != outputId), o => Assert.DoesNotContain(o.Value, v => v > 0));
                }
            }
            Assert.Equal(2, lit.Count);
            var rows = Assert.Single(rig.Scanner.Find(id)!.Captured).Stillness;
            Assert.Equal([ScanStillness.Still, ScanStillness.Still], rows.Select(r => r.Answer));
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>A scan whose patterns are all taken is not lost for the last look: with a camera that sends nothing more it is done, and says
    /// that nobody checked.</summary>
    [Fact]
    public async Task ACameraThatFallsSilentAfterThePatternsEndsTheScanUnchecked()
    {
        var (rig, _) = Streaming(1, (_, camera, n) => camera.Silent = n == OneProjectorPresents);
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} MODE FAST");
            var row = Assert.Single(Assert.Single(rig.Scanner.Find(id)!.Captured).Stillness);
            Assert.Equal(ScanStillness.Unchecked, row.Answer);
            Assert.StartsWith("whether anything moved was not checked: the camera sent no picture for ", row.Words, StringComparison.Ordinal);
            var told = "standing still: " + row.Words;
            Assert.Contains(told, rig.Scanner.View!.Message, StringComparison.Ordinal);
            // Whoever reads the result and not the scan hears it too: the reply, the ledger, the context and the preflight.
            using var applied = JsonDocument.Parse(await rig.Ok("SCAN APPLY " + id));
            var projector = Assert.Single(applied.RootElement.GetProperty("projectors").EnumerateArray());
            Assert.EndsWith("; " + told, projector.GetProperty("score").GetProperty("words").GetString(), StringComparison.Ordinal);
            Assert.False(projector.TryGetProperty("doubt", out var doubt) && doubt.EnumerateArray().Any(d => d.GetProperty("reason").GetString() == ScanDoubt.Moved));
            foreach (var line in (string[])["CALIBRATION STATUS ALL", "CONTEXT", "PREFLIGHT QUICK WAIT"])
                Assert.Contains(told, await rig.Ok(line), StringComparison.Ordinal);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>The patterns of both projectors are taken when the first is looked at again. If somebody has switched its output off by then, or
    /// given it another size, or blacked the node out, the scan is done and says of what could not be shown again that nobody checked.</summary>
    [Theory]
    [InlineData("op00000001 is off", "op00000001", true)]
    [InlineData("the frame is 512×320 but op00000001's raster is 320×320", "op00000001", true)]
    [InlineData("op00000001 is off", "op00000001", false)]
    [InlineData("the node is blacked out", "", true)]
    public async Task AnOutputGoneByTheLastLookEndsTheScanUnchecked(string words, string gone, bool beforeItsLook)
    {
        var (rig, glass) = Streaming(2);
        glass.Refusing = (id, gray) =>
        {
            var lastTurn = glass.Presents - (TwoProjectorsPresents - 3);
            return (gone.Length == 0 || id == gone) && (beforeItsLook ? lastTurn >= 0 : lastTurn > 0 && !gray.Any(v => v > 0)) ? words : null;
        };
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} {MultiViewScanKit.Pj2} MODE FAST");
            var rows = Assert.Single(rig.Scanner.Find(id)!.Captured).Stillness;
            output.WriteLine(rig.Scanner.View!.Message);
            // An output that would not go dark after its own look would be seen in the next one's.
            string[] answers = !beforeItsLook ? [ScanStillness.Still, ScanStillness.Unchecked] : gone.Length == 0
                ? [ScanStillness.Unchecked, ScanStillness.Unchecked] : [ScanStillness.Unchecked, ScanStillness.Still];
            Assert.Equal(answers, rows.Select(r => r.Answer));
            Assert.All(rows.Where(r => r.Answer == ScanStillness.Unchecked), r => Assert.Equal("whether anything moved was not checked: " + words, r.Words));
            Assert.Contains("standing still: whether anything moved was not checked: " + words, rig.Scanner.View!.Message, StringComparison.Ordinal);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>Before the first pattern nothing is lost by stopping: a camera whose pictures change their size then ends the scan in words that
    /// name it.</summary>
    [Fact]
    public async Task ACameraThatChangesItsPictureSizeAtTheFirstLookEndsTheScanAndIsNamed()
    {
        var (rig, _) = Streaming(1, (_, camera, n) => camera.Halves = n == FlashPresents + 1);
        try
        {
            await rig.Ok($"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} MODE FAST");
            Assert.True(await OpsRig.Eventually(() => rig.Scanner.View is { IsRunning: false }, 120_000), "the scan did not end");
            Assert.Equal("failed", rig.Scanner.View!.State);
            Assert.Contains("the camera changed its picture size", rig.Scanner.View.Message, StringComparison.Ordinal);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    [Fact]
    public async Task ACancelDuringTheLastLookLetsTheOutputsGo()
    {
        var (rig, glass) = Streaming(1, (ops, _, n) =>
        {
            if (n == OneProjectorPresents)
                Assert.True(ops.Scanner.Cancel());
        });
        try
        {
            await rig.Ok($"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} MODE FAST");
            Assert.True(await OpsRig.Eventually(() => rig.Scanner.View is { IsRunning: false }, 120_000), "the scan did not end");
            Assert.Equal("cancelled", rig.Scanner.View!.State);
            Assert.Equal(1, glass.Releases);
            Assert.Empty(rig.Engine.Store.Project.Stage.Scans);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }
}
