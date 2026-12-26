using System.Collections.Immutable;
using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan;
using PlayMap.Engine.Scanning;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>
/// One uncalibrated camera, carried from place to place before a surface that up to four projectors light: each place's decodes worked out as
/// <see cref="ComputedScan"/> works them out, and the project and the scan of the first place that a node would hold of them. What its
/// views are solved to together goes through the engine's own lines.
/// </summary>
internal sealed class ComputedViews
{
    public const string Camera = "cm0000000a";
    public const string Scan = "sc0000000a";

    private static readonly Vec3d Aim = new(0, 1.4, 0);
    private static readonly LensDistortion Lens = new(0.02, -0.005, 0, 0, 0);

    private readonly DeviceView[] _projectors;

    /// <param name="zoom">How far the camera's zoom is told wrong (1: right).</param>
    /// <param name="places">Where the camera stood, one view each.</param>
    public ComputedViews(MeshData surface, int projectors, double zoom, double noise, params Vec3d[] places)
    {
        const int Width = 512, Height = 320;
        DeviceView Lit(double throwRatio, Vec3d at, Vec3d to) => new(Intrinsics.FromThrowRatio(Width, Height, throwRatio), LensDistortion.None, Pose.LookAt(at, Aim + to, Vec3d.UnitY));
        DeviceView[] all =
        [
            Lit(1.35, new Vec3d(-0.8, 1.9, 4.2), new Vec3d(-0.15, 0, 0)), Lit(1.2, new Vec3d(0.9, 0.9, 3.9), new Vec3d(0.2, 0.05, 0)),
            Lit(1.4, new Vec3d(-0.3, 0.8, 4.4), new Vec3d(0.1, -0.05, 0)), Lit(1.3, new Vec3d(0.4, 2.1, 4.1), new Vec3d(-0.05, 0.1, 0)),
        ];
        _projectors = all[..projectors];
        var optics = Intrinsics.FromFieldOfView(480, 360, 56);
        var told = optics with { Fx = optics.Fx * zoom, Fy = optics.Fy * zoom };
        var caster = new MeshRaycaster(surface);
        var draw = new Pcg32(7);
        Views =
        [
            .. places.Select((at, v) =>
            {
                var camera = new DeviceView(optics, Lens, Pose.LookAt(at, Aim, Vec3d.UnitY));
                var scan = new ComputedScan(surface, new ComputedDevice(camera, camera)) { Noise = noise };
                return new ScanViewData("v" + (v + 1), Camera, "Phone", told, Lens, false, [.. _projectors.Select((_, j) => Id(j))], "simulated", "simulated", 1)
                {
                    Maps = _projectors.Select((p, j) => (Id: Id(j), Map: Counted(scan.Pairs(caster, new ComputedDevice(p, p), draw)))).ToImmutableDictionary(x => x.Id, x => x.Map, StringComparer.Ordinal),
                };
            }),
        ];
        Project = Core.Model.Project.CreateDefault("Views").WithStage(s => s with
        {
            Projectors =
            [
                .. _projectors.Select((p, j) =>
                {
                    var by = j % 2 == 0 ? 1.05 : 0.95;
                    return new Projector(Id(j), "P" + (j + 1), p.Intrinsics with { Fx = p.Intrinsics.Fx * by, Fy = p.Intrinsics.Fy * by }, LensDistortion.None,
                        p.Pose with { Position = p.Pose.Position + new Vec3d(0.05, -0.04, 0.06) }, 0, "#FF8800", false, [], SolveLocks.None, 0);
                }),
            ],
            Cameras = [new CameraRig(Camera, "Phone", CameraSourceKind.Simulated, SimulatedRig.ViewsScene, told, Lens, Pose.LookAt(places[0], Aim, Vec3d.UnitY), false)],
            Scans = [new ScanRecord(Scan, "Scan 1", ScanKind.StructuredLight, 1, Camera, [.. _projectors.Select((_, j) => Id(j))], ScanArchive.DataPath(Scan), null, 0, 0, "")],
        });
    }

    /// <summary>The map as a scan's folder gives it back: with its count of what it decoded.</summary>
    private static CorrespondenceMap Counted(CorrespondenceMap map)
    {
        using var kept = new MemoryStream();
        CorrespondenceArchive.Write(kept, map);
        kept.Position = 0;
        return CorrespondenceArchive.Read(kept);
    }

    public ImmutableArray<ScanViewData> Views { get; }

    public Project Project { get; }

    public static string Id(int j) => "pj0000000" + (j + 1);

    /// <summary>The scan as its first place alone solved it, with every place's decodes: what SCAN SOLVE takes.</summary>
    public ScanOutcome Taken()
    {
        var first = Views[0];
        var rig = Project.Stage.Cameras[0];
        var solution = ScanSolver.Solve(new ScanCameraView(rig.Id, rig.Name, rig.Intrinsics, rig.Lens, rig.Pose, false),
            [.. Project.Stage.Projectors.Select(p => new ProjectorCapture(p, p.Intrinsics.Width, p.Intrinsics.Height, first.Maps[p.Id], ScanQuality.Assess(first.Maps[p.Id])))],
            new ScanSolveOptions(), CancellationToken.None);
        var solved = solution.Projectors.Where(p => p.Solved).ToArray();
        return new ScanOutcome(Scan, "Scan 1", Camera, true, SimulatedRig.ViewsScene, solution, [], [])
        {
            Captured = Views.SetItem(0, first with
            {
                Pose = solution.Camera.Pose,
                Baseline = solved.Average(p => (p.Pose.Position - solution.Camera.Pose.Position).Length),
                RmsPx = solved.Max(p => p.RmsPx),
            }),
        };
    }

    /// <summary>A flat wall at z = 0, wider and higher than any picture on it.</summary>
    public static MeshData Flat => new([-7, -4, 0, 7, -4, 0, 7, 7, 0, -7, 7, 0], [], [], [0, 1, 2, 0, 2, 3]);
}
