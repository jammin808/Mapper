using PlayMap.Core.Calibration;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan.MultiView;
using PlayMap.Engine.Scanning;
using PlayMap.Engine.Tests.Calibration;

namespace PlayMap.Engine.Tests.Phone;

/// <summary>
/// Whether a scan's views measured their camera's zoom takes long to say, and everybody asks: STATE's writers, the context, and SCAN APPLY,
/// which holds the control lane and the store while it does. It is worked out once of a solve, where the views were solved, and every
/// solve has an answer of its own.
/// </summary>
public sealed class ZoomAnswerTests
{
    private const string Scan = ComputedViews.Scan;

    [Fact]
    public async Task WhetherTheViewsMeasuredTheZoomIsWorkedOutOnceOfASolve()
    {
        Vec3d[] places = [new(-1.2, 1.7, 4.6), new(1.2, 2.0, 4.4), new(0.1, 1.3, 4.7)];
        var kit = new ComputedViews(ComputedScan.Curved(3, 2.79), 2, 1.01, 0.05, places);
        var rig = new OpsRig(project: kit.Project);
        try
        {
            rig.Scanner.Remember(kit.Taken());
            await rig.Ok("SCAN SOLVE " + Scan);
            var solved = rig.Scanner.Find(Scan)!;
            var three = solved.Multi!.Result;
            Assert.Equal(3, three.Views.Length);
            // Said already when the solve is handed over, and nobody who reads the scan works it out again.
            Assert.Equal(1, ScanOutcome.Workings(three));
            Assert.Equal("done", rig.State().GetProperty("scan").GetProperty("state").GetString());
            _ = rig.Context();
            await rig.Ok("SCAN VIEWS " + Scan);
            await rig.Ok("SCAN APPLY " + Scan);
            _ = rig.State();
            Assert.Equal(1, ScanOutcome.Workings(three));
            Assert.Equal(!ScanDoubt.ZoomMeasured(three, ComputedViews.Camera), solved.ZoomGuessed);
            Assert.Equal(solved.ZoomGuessed, rig.Engine.Store.Project.Stage.Cameras.Single().OpticsGuessed);
            await rig.Ok("UNDO");

            // The same solve under another name is the same solve; read back from its folder it is another, answered as it was read.
            Assert.Equal(solved.ZoomGuessed, (solved with { Name = "Other", Regions = [] }).ZoomGuessed);
            Assert.Equal(1, ScanOutcome.Workings(three));
            var back = ScanArchive.Load(rig.Folder, ScanArchive.DataPath(Scan))!;
            Assert.NotSame(three, back.Multi!.Result);
            Assert.Equal(1, ScanOutcome.Workings(back.Multi.Result));
            Assert.Equal(solved.ZoomGuessed, back.ZoomGuessed);

            // Told its zoom, the camera is no guess, whatever the views say; another camera of the same solve is asked of itself.
            var camera = solved.Solution.Camera;
            Assert.False((solved with { Solution = solved.Solution with { Camera = camera with { Calibrated = true, OpticsGuessed = false } } }).ZoomGuessed);
            Assert.True((solved with { Solution = solved.Solution with { Camera = camera with { Id = "another" } } }).ZoomGuessed);
            Assert.Equal(2, ScanOutcome.Workings(three));

            // Without one of its views it is another solve.
            await rig.Ok($"SCAN DROP {Scan} v3");
            var two = rig.Scanner.Find(Scan)!.Multi!.Result;
            Assert.NotSame(three, two);
            Assert.Equal(2, two.Views.Length);
            Assert.Equal(1, ScanOutcome.Workings(two));
            await rig.Ok("SCAN APPLY " + Scan);
            Assert.Equal((1, 2), (ScanOutcome.Workings(two), ScanOutcome.Workings(three)));
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>However many ask at the same moment, it is worked out once, and each solve's answer is that solve's.</summary>
    [Fact]
    public async Task ManyWhoAskAtOnceWaitForOneAnswer()
    {
        var camera = new ScanCameraView("cm", "Camera", Intrinsics.FromFieldOfView(480, 360, 56), LensDistortion.None, Pose.Identity, false);
        MultiViewResult Solve(double left) => new([.. new[] { -1.4, 1.6 }.Select((x, v) => new SolvedView("v" + v, "cm", At(x, 1.9, 4.8), left, 400, 400))],
            [.. new[] { -0.7, 0.8 }.Select((x, j) => new SolvedProjector("p" + j, Intrinsics.FromThrowRatio(256, 160, 1.45), LensDistortion.None, At(x, 0.8, 4.4), false, left, 200, 200, 0, ""))],
            [new SolvedRig("cm", camera.Intrinsics, LensDistortion.None, false, 0.001)], Tracks(left), left, false, [], 9, "");
        ScanOutcome Of(MultiViewResult solved) => new("sc", "Scan", "cm", true, "", new ScanSolution(camera, [], null, null, 0, [], 1, false, "multi-view", ""), [], [])
        {
            Multi = new MultiViewOutcome(solved, [], [], [], new MergedMesh(null!, [], [], [], 0), [], []),
        };
        var (sharp, rough) = (Of(Solve(0.02)), Of(Solve(0.2)));
        var answers = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() => (Rough: i % 2 == 1, (i % 2 == 0 ? sharp : rough).ZoomGuessed))));
        Assert.All(answers, a => Assert.Equal(a.Rough, a.ZoomGuessed));
        Assert.Equal((1, 1), (ScanOutcome.Workings(sharp.Multi!.Result), ScanOutcome.Workings(rough.Multi!.Result)));
    }

    private static Pose At(double x, double y, double z) => Pose.LookAt(new Vec3d(x, y, z), new Vec3d(0, 1.4, 0), Vec3d.UnitY);

    /// <summary>What two projectors light of a corner, a little off along its ray as a solved depth is.</summary>
    private static System.Collections.Immutable.ImmutableArray<SolvedTrack> Tracks(double left)
    {
        var noise = new Pcg32(5);
        var tracks = new List<SolvedTrack>();
        foreach (var (id, from) in new[] { ("p0", At(-0.7, 0.8, 4.4)), ("p1", At(0.8, 0.8, 4.4)) })
        {
            var view = new DeviceView(Intrinsics.FromThrowRatio(256, 160, 1.45), LensDistortion.None, from);
            for (var i = 0; i < 240; i++)
            {
                var x = -1 + 2 * noise.NextDouble();
                var at = new Vec3d(x, 0.7 + 1.4 * noise.NextDouble(), Math.Abs(x));
                tracks.Add(new SolvedTrack(id, view.Project(at)!.Value, at + (at - from.Position) * (0.002 * noise.NextGaussian()), left, 2));
            }
        }
        return [.. tracks];
    }
}
