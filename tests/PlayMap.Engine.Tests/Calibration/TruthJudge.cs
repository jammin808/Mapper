using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Engine.Scanning;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>How far an answer is from the truth: the picture on the wall and half a metre nearer (projector pixels), the shape (a share of
/// the picture's width), the points it was measured on, and the zoom for a person to read.</summary>
internal sealed record TruthVerdict(double PictureP95, double PictureWorst, double NearerP95, double ShapeP95, int Points, double Zoom)
{
    // Half a pixel is where a seam between two pictures begins to show, and what an alignment allows a flat screen. A depth wrong by d
    // moves the light of a device 30 degrees off by d · tan 30°, so the shape's mark is the same half pixel of 256.
    public const double PictureMark = 0.5, WorstMark = 1, NearerMark = 0.5, ShapeMark = 0.0035;

    /// <summary>Fewer points than this say nothing of a shape.</summary>
    public const int LeastPoints = 300;

    public bool Right => PictureP95 <= PictureMark && PictureWorst <= WorstMark && NearerP95 <= NearerMark && ShapeP95 <= ShapeMark && Points >= LeastPoints;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"picture {PictureP95:0.00} px (95 %), {PictureWorst:0.00} worst; half a metre nearer {NearerP95:0.00} px; shape {ShapeP95 * 100:0.000} % of the width over {Points} points; zoom {Zoom * 100:+0.00;-0.00} %");
}

/// <summary>Reads the truth and judges a finished answer against it. The truth is points: which wall point each projector pixel lights and
/// which surface point each camera pixel sees. The projection here is the judge's own, so a fault in PlayMap's cannot excuse itself.
/// An answer found without a model has no frame of its own, so it is first allowed one turn, one shift and one scale, never a mirror
/// image; an answer in the stage's model is allowed nothing.</summary>
internal sealed class TruthJudge
{
    private readonly (Vec2d Pixel, Vec3d Wall, Vec3d Nearer)[] _projector;
    private readonly (int X, int Y, Vec3d Seen)[] _camera;
    private readonly double _zoom;
    private readonly JsonElement _cameraBuilt, _projectorBuilt;

    /// <summary>A truth worked out and not photographed: the wall point and the point half a metre nearer that each projector pixel
    /// lights, the surface point each camera pixel sees, and the projector's own zoom.</summary>
    public TruthJudge((Vec2d Pixel, Vec3d Wall, Vec3d Nearer)[] projector, (int X, int Y, Vec3d Seen)[] camera, double zoom) =>
        (_projector, _camera, _zoom) = (projector, camera, zoom);

    public TruthJudge(string set)
    {
        using var file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TruthFiles.Folder, "truth", set + ".json")));
        var truth = file.RootElement.Clone();
        _projector = [.. truth.GetProperty("projector").EnumerateArray().Select(e => (new Vec2d(e[0].GetDouble(), e[1].GetDouble()), Stage(e, 2), Stage(e, 5)))];
        _camera = [.. truth.GetProperty("camera").EnumerateArray().Select(e => ((int)e[0].GetDouble(), (int)e[1].GetDouble(), Stage(e, 2)))];
        _cameraBuilt = truth.GetProperty("cameraAsBuilt");
        _projectorBuilt = truth.GetProperty("projectorAsBuilt");
        _zoom = Focal(_projectorBuilt);
    }

    /// <summary>The maker's world (millimetres, Z up, Y away from the audience) as the stage's (metres, Y up, Z to the audience): a turn.</summary>
    private static Vec3d Stage(JsonElement e, int at) => new(e[at].GetDouble() / 1000, e[at + 2].GetDouble() / 1000, -e[at + 1].GetDouble() / 1000);

    /// <param name="intoModel">The answer is in the stage's own frame and is allowed no turn, shift or scale.</param>
    /// <param name="which">The projector judged, of the scan's.</param>
    public TruthVerdict Judge(ScanSolution answer, bool intoModel, int which = 0)
    {
        var solved = answer.Projectors[which];
        var cloud = answer.Cloud;
        Assert.True(solved.Solved, solved.Words);
        Assert.NotNull(cloud);
        var found = _camera.Select(c => (c.Seen, Point: cloud.Points[c.Y * cloud.GridWidth + c.X])).Where(c => PointCloud.IsValid(c.Point)).ToArray();
        var toAnswer = intoModel ? Similarity3.Identity : Umeyama.Fit([.. found.Select(f => f.Seen)], [.. found.Select(f => f.Point)]);
        var r = toAnswer.Rotation;
        Assert.InRange(Vec3d.Dot(Vec3d.Cross(r * Vec3d.UnitX, r * Vec3d.UnitY), r * Vec3d.UnitZ), 1 - 1e-6, 1 + 1e-6);
        Vec3d Moved(Vec3d truth) => r * truth * toAnswer.Scale + toAnswer.Translation;

        var width = Vec3d.Distance(_projector.MinBy(p => p.Pixel.X + p.Pixel.Y).Wall, _projector.MaxBy(p => p.Pixel.X - p.Pixel.Y).Wall);
        var shape = found.Select(f => Vec3d.Distance(Moved(f.Seen), f.Point) / toAnswer.Scale / width).ToArray();
        var picture = _projector.Select(p => Vec2d.Distance(See(solved, Moved(p.Wall)), p.Pixel)).ToArray();
        var nearer = _projector.Select(p => Vec2d.Distance(See(solved, Moved(p.Nearer)), p.Pixel)).ToArray();
        return new TruthVerdict(P95(picture), picture.Max(), P95(nearer), P95(shape), found.Length, solved.Intrinsics.Fx / _zoom - 1);
    }

    private static double P95(double[] values)
    {
        if (values.Length == 0 || values.Any(v => !double.IsFinite(v)))
            return double.PositiveInfinity;
        Array.Sort(values);
        return values[(int)Math.Ceiling(values.Length * 0.95) - 1];
    }

    /// <summary>Where a device puts a point, written from its description alone: the rotation vector turns the device's axes (right, down,
    /// forward) into the stage's, so its opposite brings the point to the device; then Brown and Conrady's lens in OpenCV's order; then
    /// the zoom and the centre. A point behind the device is nowhere.</summary>
    private static Vec2d See(ScannedProjector d, Vec3d point)
    {
        double wx = -d.Pose.Rotation.X, wy = -d.Pose.Rotation.Y, wz = -d.Pose.Rotation.Z, angle = Math.Sqrt(wx * wx + wy * wy + wz * wz);
        double px = point.X - d.Pose.Position.X, py = point.Y - d.Pose.Position.Y, pz = point.Z - d.Pose.Position.Z;
        if (angle > 0)
        {
            (wx, wy, wz) = (wx / angle, wy / angle, wz / angle);
            double cos = Math.Cos(angle), sin = Math.Sin(angle), along = (wx * px + wy * py + wz * pz) * (1 - cos);
            (px, py, pz) = (px * cos + (wy * pz - wz * py) * sin + wx * along, py * cos + (wz * px - wx * pz) * sin + wy * along,
                pz * cos + (wx * py - wy * px) * sin + wz * along);
        }
        if (pz <= 0)
            return new Vec2d(double.PositiveInfinity, double.PositiveInfinity);
        double x = px / pz, y = py / pz, r2 = x * x + y * y, g = 1 + r2 * (d.Lens.K1 + r2 * (d.Lens.K2 + r2 * d.Lens.K3));
        return new Vec2d(d.Intrinsics.Fx * (x * g + 2 * d.Lens.P1 * x * y + d.Lens.P2 * (r2 + 2 * x * x)) + d.Intrinsics.Cx,
            d.Intrinsics.Fy * (y * g + d.Lens.P1 * (r2 + 2 * y * y) + 2 * d.Lens.P2 * x * y) + d.Intrinsics.Cy);
    }

    private static double Focal(JsonElement built) =>
        built.GetProperty("width").GetInt32() / 2.0 / Math.Tan(built.GetProperty("horizontalFieldOfViewDegrees").GetDouble() * Math.PI / 360);

    /// <summary>The answer nobody could better: the projector as built and every surface point where it is.</summary>
    public ScanSolution Perfect()
    {
        var cloud = new Vec3d[TruthFiles.CameraWidth * TruthFiles.CameraHeight];
        Array.Fill(cloud, PointCloud.Invalid);
        foreach (var (x, y, seen) in _camera)
            cloud[y * TruthFiles.CameraWidth + x] = seen;
        var (at, aim, up) = (Stage(_projectorBuilt.GetProperty("stands"), 0), Stage(_projectorBuilt.GetProperty("aimsAt"), 0), Stage(_projectorBuilt.GetProperty("up"), 0));
        var forward = (aim - at).Normalized();
        var right = Vec3d.Cross(forward, up).Normalized();
        var pose = new Pose(at, Mat3d.FromColumns(right, Vec3d.Cross(forward, right), forward).ToRotationVector());
        var k = new Intrinsics(Focal(_projectorBuilt), Focal(_projectorBuilt), TruthFiles.ProjectorWidth / 2.0,
            TruthFiles.ProjectorHeight / 2.0 + _projectorBuilt.GetProperty("rasterMovedUpRows").GetInt32(), TruthFiles.ProjectorWidth, TruthFiles.ProjectorHeight);
        var camera = new ScanCameraView("cm_truth", "Camera", Intrinsics.FromFieldOfView(TruthFiles.CameraWidth, TruthFiles.CameraHeight,
            _cameraBuilt.GetProperty("horizontalFieldOfViewDegrees").GetDouble()), LensDistortion.None, Pose.Identity, true);
        return new ScanSolution(camera, [new ScannedProjector("pj_truth", "Projector", true, k, LensDistortion.None, pose, 0, _camera.Length, _camera.Length, 100, "")],
            new PointCloud(cloud, gridWidth: TruthFiles.CameraWidth, gridHeight: TruthFiles.CameraHeight), null, _camera.Length, [], 1, true, "", "");
    }
}
