using System.Globalization;
using PlayMap.Core.Mapping;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan.MultiView;

namespace PlayMap.Core.Calibration;

/// <summary>A solve's uncertainty from its own information matrix, Σ = σ̂²(JᵀJ)⁻¹, with J the reprojection's Jacobian at the
/// inlier pins over the parameters the solve was free to move (the pose in the device's own axes, and the focal and the lens
/// shift unless locked) and σ̂² the residuals' variance per coordinate. Propagated to a grid over the raster at the pins'
/// median depth, it says how far the picture could be off on the wall (p95 and worst, px), along the axis and across it (m),
/// in focal (%), how ill-conditioned the solve is, and its weakest direction in words. Lens distortion is held at the solve's.</summary>
public static class SolveUncertaintyAnalysis
{
    /// <summary>The raster samples the wall error is taken over (at most this many).</summary>
    public const int MaxSamples = 2000;

    // Parameter order: rotation (x, y, z, device axes), translation (x, y, z, device axes), focal, cx, cy.
    private const int Rx = 0, Tz = 5, F = 6, Cx = 7, Cy = 8;

    /// <summary>The uncertainty of a solved device whose inlier pairs are given, or null when the pairs cannot carry it (fewer
    /// residuals than parameters, a point behind the device, or numbers so large that no finite answer comes of them).</summary>
    public static SolveUncertainty? Of(Intrinsics k, LensDistortion lens, Pose pose, IReadOnlyList<Correspondence> inliers, SolveLocks locks,
        PosePriors? priors = null)
    {
        return Analyse(k, lens, pose, inliers, locks, priors)?.Uncertainty;
    }

    /// <summary>The uncertainty and every raster sample's predicted error (px), for a confidence share.</summary>
    public static (SolveUncertainty Uncertainty, double[] SamplesPx)? Analyse(Intrinsics k, LensDistortion lens, Pose pose,
        IReadOnlyList<Correspondence> inliers, SolveLocks locks, PosePriors? priors = null)
    {
        ArgumentNullException.ThrowIfNull(k);
        ArgumentNullException.ThrowIfNull(lens);
        ArgumentNullException.ThrowIfNull(pose);
        ArgumentNullException.ThrowIfNull(inliers);
        var free = Free(locks);
        var n = inliers.Count;
        var m = free.Count;
        if (2 * n <= m)
            return null;
        var model = new Model(k, lens, pose);
        var j = new DenseMatrix(2 * n, m);
        var ssr = 0.0;
        Span<double> row = stackalloc double[2 * 9];
        for (var i = 0; i < n; i++)
        {
            if (!model.Derivatives(inliers[i].World, row, out var at))
                return null;
            var d = at - inliers[i].Pixel;
            ssr += d.X * d.X + d.Y * d.Y;
            for (var c = 0; c < m; c++)
            {
                j[2 * i, c] = row[free[c]];
                j[2 * i + 1, c] = row[9 + free[c]];
            }
        }
        var sigma2 = ssr / (2 * n - m);
        var info = j.NormalMatrix();
        AddPriors(info, free, priors);
        if (!double.IsFinite(sigma2) || !IsFinite(info))
            return null;
        var (cov, values, vectors) = Covariance(info, free, sigma2);
        var condition = values[^1] / Math.Max(values[0], 1e-15);

        // The raster at the pins' median depth: where the picture lands if the stage were there.
        var depths = new double[n];
        for (var i = 0; i < n; i++)
            depths[i] = pose.WorldToCamera(inliers[i].World).Z;
        var depth = SolverMath.Median(depths);
        const int Cols = 40, Rows = 24;
        var samples = new double[Cols * Rows];
        Span<double> jx = stackalloc double[2 * 9];
        var count = 0;
        for (var y = 0; y < Rows; y++)
            for (var x = 0; x < Cols; x++)
            {
                var px = new Vec2d((x + 0.5) / Cols * k.Width, (y + 0.5) / Rows * k.Height);
                var dir = Geometry.CameraModel.PixelRayCamera(px, k, lens);
                var world = pose.CameraToWorldPoint(dir * (depth / dir.Z));
                if (!model.Derivatives(world, jx, out _))
                    continue;
                samples[count++] = Farthest(cov, jx);
            }
        if (count == 0)
            return null;
        var used = samples.AsSpan(0, count).ToArray();
        var wall = SolverMath.Quantile(used, 0.95);
        var worst = used.Max();
        var weakest = new double[m];
        for (var r = 0; r < m; r++)
            weakest[r] = vectors[r, 0];
        var focalPct = cov[F, F] > 0 ? Math.Sqrt(cov[F, F]) / k.Fx * 100 : 0;
        var u = new SolveUncertainty(wall, worst, focalPct, Math.Sqrt(cov[Tz, Tz]), Math.Sqrt(cov[3, 3] + cov[4, 4]), condition,
            Weak(free, weakest, condition));
        return double.IsFinite(wall) && double.IsFinite(worst) && double.IsFinite(focalPct) && double.IsFinite(u.AxisM) && double.IsFinite(u.LateralM)
            && double.IsFinite(condition) ? (u, used) : null;
    }

    /// <summary>How far one pixel of an error the pairs share can carry the picture: over every way such an error can lie across the
    /// pairs, the farthest the light moves at each of <paramref name="places"/>, 95 % of them. More pairs do not make it smaller, as they
    /// do the uncertainty of an error each pair has of its own. Null when too few points can be seen, or none of the places.</summary>
    public static double? Reach(DeviceView solved, SolveLocks locks, IReadOnlyList<Vec3d> points, IReadOnlyList<Vec3d> places)
    {
        ArgumentNullException.ThrowIfNull(solved);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(places);
        var free = Free(locks);
        var model = new Model(solved.Intrinsics, solved.Lens, solved.Pose);
        var info = new DenseMatrix(free.Count, free.Count);
        Span<double> row = stackalloc double[2 * 9];
        var seen = 0;
        foreach (var point in points)
        {
            if (!model.Derivatives(point, row, out _))
                continue;
            seen++;
            for (var r = 0; r < free.Count; r++)
                for (var c = 0; c < free.Count; c++)
                    info[r, c] += row[free[r]] * row[free[c]] + row[9 + free[r]] * row[9 + free[c]];
        }
        if (2 * seen <= free.Count || !IsFinite(info))
            return null;
        var (cov, _, _) = Covariance(info, free, seen);
        var moved = new List<double>(places.Count);
        foreach (var place in places)
        {
            if (model.Derivatives(place, row, out _))
                moved.Add(Farthest(cov, row));
        }
        return moved.Count == 0 ? null : SolverMath.Quantile([.. moved], 0.95);
    }

    /// <summary>What the solve left undone: how far one more step of it, over all the pairs given and with the lens as it was found, would
    /// move the light at any point of the stage (null where the projector does not see it). A solve made from some of the pairs, or stopped when its error hardly fell, is that
    /// far from the answer all of them give. Null when too few points can be seen to say.</summary>
    internal static Func<Vec3d, Vec2d?>? LeftUndone(DeviceView solved, SolveLocks locks, IEnumerable<(Vec3d Point, Vec2d Residual)> pairs)
    {
        var free = Free(locks);
        var model = new Model(solved.Intrinsics, solved.Lens, solved.Pose);
        var info = new DenseMatrix(free.Count, free.Count);
        var pull = new double[9];
        Span<double> row = stackalloc double[2 * 9];
        var seen = 0;
        foreach (var (point, residual) in pairs)
        {
            if (!model.Derivatives(point, row, out _))
                continue;
            seen++;
            for (var r = 0; r < free.Count; r++)
            {
                pull[free[r]] += row[free[r]] * residual.X + row[9 + free[r]] * residual.Y;
                for (var c = 0; c < free.Count; c++)
                    info[r, c] += row[free[r]] * row[free[c]] + row[9 + free[r]] * row[9 + free[c]];
            }
        }
        if (2 * seen <= free.Count || !IsFinite(info))
            return null;
        var (inverse, _, _) = Covariance(info, free, 1);
        var step = new double[9];
        for (var r = 0; r < 9; r++)
            for (var c = 0; c < 9; c++)
                step[r] += inverse[r, c] * pull[c];
        return point =>
        {
            Span<double> at = stackalloc double[2 * 9];
            if (!model.Derivatives(point, at, out _))
                return null;
            double x = 0, y = 0;
            for (var i = 0; i < 9; i++)
            {
                x += at[i] * step[i];
                y += at[9 + i] * step[i];
            }
            return new Vec2d(x, y);
        };
    }

    /// <summary>How far one pixel of an error the pairs share can take the zoom, as a share of it, for a projector solved from what a camera
    /// at <paramref name="camera"/> saw of points whose depths the same solve found. Each pair then says one thing, how far off it is across
    /// the line its ray draws in the picture, and how far the projector stands from the camera is not asked, which such a pair cannot tell.
    /// No number when too few points can be seen.</summary>
    internal static double ZoomReach(DeviceView solved, Vec3d camera, IReadOnlyList<Vec3d> points)
    {
        var free = Free(SolveLocks.Shift);
        var model = new Model(solved.Intrinsics, solved.Lens, solved.Pose);
        var info = new DenseMatrix(free.Count, free.Count);
        Span<double> row = stackalloc double[2 * 9];
        var seen = 0;
        var moves = 0.0;
        foreach (var point in points)
        {
            if (AcrossTheRay(solved, camera, point) is not { } across || !model.Derivatives(point, row, out _))
                continue;
            seen++;
            for (var r = 0; r < free.Count; r++)
                for (var c = 0; c < free.Count; c++)
                    info[r, c] += (row[r] * across.X + row[9 + r] * across.Y) * (row[c] * across.X + row[9 + c] * across.Y);
        }
        if (seen <= free.Count || !IsFinite(info))
            return double.NaN;
        // The way to the camera is held by a weight as large as the other ways have together.
        for (var t = 3; t < 6; t++)
            moves += info[t, t];
        var toCamera = solved.Pose.WorldToCamera(camera).Normalized();
        double[] way = [toCamera.X, toCamera.Y, toCamera.Z];
        for (var r = 0; r < 3; r++)
            for (var c = 0; c < 3; c++)
                info[3 + r, 3 + c] += moves * way[r] * way[c];
        return Math.Sqrt(Covariance(info, free, seen).Cov[F, F]) / solved.Intrinsics.Fx;
    }

    /// <summary>How far an error of <paramref name="px"/> pixels that the points share can take a camera's zoom, as a share of it, in views and
    /// projectors solved together. The points were found by the same solve, so each says only how its rays miss one another; every pose, zoom
    /// and lens shift is free but what the solve held, a lens shift within what such a solve expects of it. No number when the points
    /// do not tell it.</summary>
    internal static double ZoomReach(MultiViewResult solved, string rigId, IReadOnlyList<(string ProjectorId, Vec3d Point)> points, double px)
    {
        // Each device's place in the parameters: its pose, and its zoom and lens shift, which a camera's views have together (-1: held).
        var count = 0;
        int Take(int many, bool held)
        {
            var from = held ? -1 : count;
            count += held ? 0 : many;
            return from;
        }
        var held = solved.Projectors.Count(p => p.Held);
        var optics = solved.Rigs.ToDictionary(r => r.Id, r => Take(3, r.Held), StringComparer.Ordinal);
        (Model Model, DeviceView View, int Pose, int Optics)[] cameras = [.. solved.Views.Select((v, i) => (solved.CameraOf(v.Id), v.RigId, First: i == 0))
            .Select(v => (new Model(v.Item1.Intrinsics, v.Item1.Lens, v.Item1.Pose), v.Item1, Take(6, held == 0 && v.First), optics[v.RigId]))];
        var projectors = solved.Projectors.ToDictionary(p => p.Id, p => (new Model(p.Intrinsics, p.Lens, p.Pose), p.View, Take(6, p.Held), Take(3, p.Held)), StringComparer.Ordinal);
        if (optics[rigId] < 0)
            return 0;

        var info = new DenseMatrix(count, count);
        var seen = 0;
        var row = new double[2 * 9];
        foreach (var (projectorId, point) in points)
        {
            var rows = new List<(double[] ByDevice, Vec3d ByPoint)>();
            foreach (var (model, view, pose, own) in cameras.Append(projectors[projectorId]))
            {
                if (view.Project(point) is not { } at || !Geometry.CameraModel.InRaster(at, view.Intrinsics) || !model.Derivatives(point, row, out _))
                    continue;
                for (var axis = 0; axis < 2; axis++)
                {
                    var by = new double[count];
                    var of = row.AsSpan(9 * axis, 9);
                    if (pose >= 0)
                        of[..6].CopyTo(by.AsSpan(pose));
                    if (own >= 0)
                        of[6..].CopyTo(by.AsSpan(own));
                    // The point moved one way looks as the device moved the other.
                    rows.Add((by, view.Pose.CameraToWorld * new Vec3d(-of[3], -of[4], -of[5])));
                }
            }
            // What moving the point takes out of the rows says nothing of the devices.
            var across = new Mat3d(0, 0, 0, 0, 0, 0, 0, 0, 0);
            foreach (var (_, p) in rows)
                across += new Mat3d(p.X * p.X, p.X * p.Y, p.X * p.Z, p.Y * p.X, p.Y * p.Y, p.Y * p.Z, p.Z * p.X, p.Z * p.Y, p.Z * p.Z);
            if (rows.Count < 6 || !across.TryInverse(out var free))
                continue;
            seen++;
            for (var a = 0; a < rows.Count; a++)
                for (var b = 0; b < rows.Count; b++)
                {
                    var left = (a == b ? 1 : 0) - Vec3d.Dot(rows[a].ByPoint, free * rows[b].ByPoint);
                    for (var r = 0; r < count; r++)
                    {
                        if (rows[a].ByDevice[r] == 0)
                            continue;
                        for (var c = 0; c < count; c++)
                            info[r, c] += rows[a].ByDevice[r] * left * rows[b].ByDevice[c];
                    }
                }
        }
        if (seen == 0)
            return double.NaN;
        // Such a solve expects a lens shift within a fiftieth of the picture's width.
        void Expect(int from, double width)
        {
            for (var i = from + 1; from >= 0 && i < from + 3; i++)
                info[i, i] += seen * px * px / Math.Pow(MultiViewOptions.Default.PrincipalPointPrior * width, 2);
        }
        foreach (var r in solved.Rigs)
            Expect(optics[r.Id], r.Intrinsics.Width);
        foreach (var p in solved.Projectors)
            Expect(projectors[p.Id].Item4, p.Intrinsics.Width);
        // Nothing in the points tells how large the whole is, and any hold on one distance settles it.
        if (held < 2)
        {
            var lit = solved.Projector(points[0].ProjectorId);
            var (from, to, pose) = solved.Projectors.FirstOrDefault(p => p.Held) is { } still
                ? (still.Pose, solved.Views[0].Pose, cameras[0].Pose) : (solved.Views[0].Pose, lit.Pose, projectors[lit.Id].Item3);
            var way = to.CameraToWorld.Transposed() * (to.Position - from.Position).Normalized();
            double[] along = [way.X, way.Y, way.Z];
            var hold = info[pose + 3, pose + 3] + info[pose + 4, pose + 4] + info[pose + 5, pose + 5];
            for (var r = 0; r < 3; r++)
                for (var c = 0; c < 3; c++)
                    info[pose + 3 + r, pose + 3 + c] += hold * along[r] * along[c];
        }
        // Scaled to a unit diagonal, so what counts as telling nothing does not hang on the parameters' units; a device none of the points is
        // seen through stands by itself.
        for (var i = 0; i < count; i++)
            info[i, i] = info[i, i] == 0 ? 1 : info[i, i];
        double[] scale = [.. Enumerable.Range(0, count).Select(i => 1 / Math.Sqrt(info[i, i]))];
        for (var r = 0; r < count; r++)
            for (var c = 0; c < count; c++)
                info[r, c] *= scale[r] * scale[c];
        double[] zoom = new double[count], answer = new double[count];
        zoom[optics[rigId]] = 1;
        return LinearSolve.TryCholesky(info, zoom, answer) && answer[optics[rigId]] > 0
            ? Math.Sqrt(seen * answer[optics[rigId]]) * px * scale[optics[rigId]] / solved.Rig(rigId).Intrinsics.Fx : double.NaN;
    }

    /// <summary>The way, in the projector's picture, across the line the ray from <paramref name="camera"/> through a point draws there; null
    /// where the projector does not see the ray.</summary>
    internal static Vec2d? AcrossTheRay(DeviceView projector, Vec3d camera, Vec3d point)
    {
        if (projector.Project(point) is not { } at || projector.Project(point + (point - camera) * 0.01) is not { } beyond)
            return null;
        var along = (beyond - at).Normalized();
        return along with { X = -along.Y, Y = along.X };
    }

    /// <summary>The parameters a solve was free to move.</summary>
    private static List<int> Free(SolveLocks locks)
    {
        var free = new List<int> { 0, 1, 2, 3, 4, 5 };
        if ((locks & SolveLocks.Focal) == 0)
            free.Add(F);
        if ((locks & SolveLocks.Shift) == 0)
        {
            free.Add(Cx);
            free.Add(Cy);
        }
        return free;
    }

    /// <summary>Numbers too large to multiply leave an information that says nothing, and no eigenvalues can be taken of it.</summary>
    private static bool IsFinite(DenseMatrix info)
    {
        for (var r = 0; r < info.Rows; r++)
            for (var c = 0; c < info.Cols; c++)
                if (!double.IsFinite(info[r, c]))
                    return false;
        return true;
    }

    /// <summary>Σ = σ² · (the information)⁻¹ over all nine parameters, a held one's rows zero, with the eigenvalues and vectors of the
    /// information once its columns are scaled to unit norm, so neither depends on the parameters' units.</summary>
    private static (double[,] Cov, double[] Values, DenseMatrix Vectors) Covariance(DenseMatrix info, List<int> free, double sigma2)
    {
        var m = free.Count;
        var scale = new double[m];
        for (var c = 0; c < m; c++)
            scale[c] = info[c, c] > 0 ? 1 / Math.Sqrt(info[c, c]) : 0;
        var normed = new DenseMatrix(m, m);
        for (var r = 0; r < m; r++)
            for (var c = 0; c < m; c++)
                normed[r, c] = info[r, c] * scale[r] * scale[c];
        var (values, vectors) = SymmetricEigen.Decompose(normed);
        // Σ = σ² · S · N⁻¹ · S, with N⁻¹ from the eigen-decomposition.
        var cov = new double[9, 9];
        for (var r = 0; r < m; r++)
            for (var c = 0; c < m; c++)
            {
                var s = 0.0;
                for (var e = 0; e < m; e++)
                    s += vectors[r, e] * vectors[c, e] / Math.Max(values[e], 1e-15);
                cov[free[r], free[c]] = sigma2 * s * scale[r] * scale[c];
            }
        return (cov, values, vectors);
    }

    /// <summary>The larger axis of the 2 × 2 covariance J Σ Jᵀ of a place's pixel (px).</summary>
    private static double Farthest(double[,] cov, ReadOnlySpan<double> jx)
    {
        double a = 0, b = 0, d = 0;
        for (var p = 0; p < 9; p++)
            for (var q = 0; q < 9; q++)
            {
                var s = cov[p, q];
                if (s == 0)
                    continue;
                a += jx[p] * s * jx[q];
                b += jx[p] * s * jx[9 + q];
                d += jx[9 + p] * s * jx[9 + q];
            }
        var half = (a + d) / 2;
        var disc = Math.Sqrt(Math.Max(0, (a - d) * (a - d) / 4 + b * b));
        return Math.Sqrt(Math.Max(0, half + disc));
    }

    /// <summary>The priors' information beside the pins' (wp2-facade): a focal prior adds (σ_px/σ_f)² on the focal, a position prior
    /// (σ_px/σ_C)² on each centre axis (isotropic, so the device's axes serve as well as the stage's).</summary>
    private static void AddPriors(DenseMatrix info, List<int> free, PosePriors? priors)
    {
        if (priors is null || priors.IsNone)
            return;
        var f = free.IndexOf(F);
        if (priors.Focal is not null && f >= 0)
            info[f, f] += priors.FocalWeight * priors.FocalWeight;
        if (priors.Centre is not null)
            for (var t = 3; t < 6; t++)
                info[t, t] += priors.CentreWeight * priors.CentreWeight;
    }

    /// <summary>The weakest direction in words when the solve is ill-conditioned there ("" when it is not).</summary>
    private static string Weak(List<int> free, double[] v, double condition)
    {
        if (condition < 1e4)
            return "";
        double At(int p)
        {
            var i = free.IndexOf(p);
            return i < 0 ? 0 : Math.Abs(v[i]);
        }
        if (At(F) > 0.3 && At(Tz) > 0.3)
            return "zoom↔distance";
        if (At(Cx) > 0.3 && At(Rx + 1) > 0.3)
            return "shift↔pan";
        if (At(Cy) > 0.3 && At(Rx) > 0.3)
            return "shift↔tilt";
        var top = 0;
        for (var i = 1; i < v.Length; i++)
            if (Math.Abs(v[i]) > Math.Abs(v[top]))
                top = i;
        return free[top] switch
        {
            < 3 => "rotation",
            < 6 => "position",
            F => "zoom",
            _ => "lens shift",
        };
    }

    /// <summary>A device at a pose with small moves in its own axes: the pixel of a world point and its derivatives by the nine
    /// parameters (row 0: x, row 1: y), by central differences.</summary>
    private sealed class Model(Intrinsics k, LensDistortion lens, Pose pose)
    {
        private readonly Mat3d _c2w = pose.CameraToWorld;

        private Vec2d? Project(Vec3d world, ReadOnlySpan<double> d)
        {
            var rot = Mat3d.FromRotationVector(new Vec3d(d[0], d[1], d[2]));
            var centre = pose.Position + _c2w * new Vec3d(d[3], d[4], d[5]);
            var cam = rot.Transposed() * (_c2w.Transposed() * (world - centre));
            var fx = k.Fx + d[F];
            var intr = k with { Fx = fx, Fy = k.Fy * fx / k.Fx, Cx = k.Cx + d[Cx], Cy = k.Cy + d[Cy] };
            return Geometry.CameraModel.ProjectCamera(cam, intr, lens);
        }

        public bool Derivatives(Vec3d world, Span<double> rows, out Vec2d at)
        {
            Span<double> d = stackalloc double[9];
            if (Project(world, d) is not { } p0)
            {
                at = default;
                return false;
            }
            at = p0;
            var dist = (world - pose.Position).Length;
            for (var i = 0; i < 9; i++)
            {
                var h = i < 3 ? 1e-6 : i < 6 ? 1e-6 * Math.Max(1, dist) : 1e-3;
                d[i] = h;
                var plus = Project(world, d);
                d[i] = -h;
                var minus = Project(world, d);
                d[i] = 0;
                if (plus is not { } a || minus is not { } b)
                    return false;
                rows[i] = (a.X - b.X) / (2 * h);
                rows[9 + i] = (a.Y - b.Y) / (2 * h);
            }
            return true;
        }
    }

    /// <summary>The uncertainty in words: "could be 1.8 px off at the edges (zoom↔distance)".</summary>
    public static string Words(SolveUncertainty u)
    {
        ArgumentNullException.ThrowIfNull(u);
        return string.Create(CultureInfo.InvariantCulture, $"could be {u.WallPx:0.0} px off (p95), {u.ProudPx:0.0} px at worst")
            + (u.Weak.Length > 0 ? $"; weakest: {u.Weak}" : "");
    }
}
