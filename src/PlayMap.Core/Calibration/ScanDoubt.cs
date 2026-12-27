using PlayMap.Core.Geometry;
using PlayMap.Core.Mapping;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan;
using PlayMap.Core.Scan.MultiView;

namespace PlayMap.Core.Calibration;

/// <summary>One reason a scan's answer is in doubt: its short name for a machine, and the words a person reads.</summary>
public sealed record ScanDoubtReason(string Reason, string Words);

/// <summary>What a projector's solve was asked: the reasons it is in doubt (empty: none), and the figures they rest on, not a number when
/// there was too little to work them out from. <paramref name="SharedPx"/> is the error neighbouring pairs share, <paramref name="WallPx"/> and
/// <paramref name="NearerPx"/> how far an error of that size can carry the picture on the surface and in front of it, and
/// <paramref name="ZoomPx"/> how far the zoom alone can, when it was found from the pairs.</summary>
public sealed record ScanJudgement(IReadOnlyList<ScanDoubtReason> Doubt, double SharedPx, double WallPx, double NearerPx, double ZoomPx, int Tiles);

/// <summary>One pair of a solved scan as the doubt reads it: where the camera saw it, the point of the stage it is, and how far the
/// projector's light lands from it (projector pixels). A pair the solve threw out still speaks for its part of the picture, but its
/// point is no place on the stage.</summary>
internal readonly record struct ScanPair(Vec2d Camera, Vec3d Point, Vec2d Residual, bool Fits);

/// <summary>
/// Whether a solved scan can be trusted, from the scan itself. A fit's RMS cannot say: it averages thousands of pairs, and a wall that
/// tells zoom from distance no better than chance is fitted as well as any other.
///
/// Noise differs from one pair to the next and averages away; an error that neighbours share does not. So what the camera sees of the
/// projector's picture is cut into tiles, each gives the middle of its pairs' residuals, and the root mean square of those, less what the
/// noise leaves in them, is the error the pairs share. The solve's own Jacobian says how far an error of that size can carry the picture, on
/// the surface and half a metre nearer. Past half a pixel, where a seam between two pictures begins to show, the answer is in doubt; with no
/// model, on the surface, at half that, for a right answer leaves far less there.
///
/// Into the stage's model a solve moves the projector to hide what it was told wrong, and hides most of it. What it cannot hide runs smoothly
/// across the picture, neighbour like neighbour, as noise does not, and then stands for more than its own size: half the limit is enough
/// (<see cref="RunsOn"/>).
///
/// What no scan can see from its own pairs is not caught: an error that looks just like another depth or another place of the projector.
/// The projector knocked sideways between two pictures, or the camera, most ways, which is why the scan looks at one picture twice, before
/// the patterns and after them (<see cref="Moved"/>, <see cref="Changed"/>); a lens shift nobody typed that runs along the line from
/// the camera to the projector; a calibrated camera whose zoom or whose place on the stage is not as told. The scan names what it took as
/// given (<see cref="Given"/>), since nothing in it checks that.
/// </summary>
public static class ScanDoubt
{
    /// <summary>The camera's optics were never measured.</summary>
    public const string Camera = "camera";

    /// <summary>Some of the picture disagrees with the rest, already on the surface.</summary>
    public const string Disagrees = "disagrees";

    /// <summary>Zoom cannot be told from distance well enough.</summary>
    public const string Zoom = "zoom";

    /// <summary>The projector's distance was not tied to the first projector's.</summary>
    public const string Distance = "distance";

    /// <summary>Too little of the picture was read to judge the answer by.</summary>
    public const string Little = "little";

    /// <summary>The camera or a projector moved while the patterns ran (<see cref="ScanStillness"/>).</summary>
    public const string Moved = ScanStillness.Moved;

    /// <summary>What the camera saw after the patterns is not what it saw before them.</summary>
    public const string Changed = ScanStillness.Changed;

    /// <summary>Half a projector pixel: where a seam between two pictures begins to show.</summary>
    public const double LimitPx = 0.5;

    /// <summary>A tile says something with this many pairs, and a picture with this many tiles.</summary>
    public const int PairsPerTile = 50, LeastTiles = 6;

    /// <summary>What a project folder may hold: this many reasons, each this long.</summary>
    public const int MostReasons = 8, MostWords = 300;

    /// <summary>Leftovers run smoothly across the picture when neighbouring tiles agree by this many times what chance would give, and by this
    /// many projector pixels: pictures read well leave about a hundredth of a pixel that does.</summary>
    private const double LeastAgreement = 2, LeastSmoothPx = 0.015;

    /// <summary>As shares of the projector's distance: what noise leaves of a flat wall once its points are smoothed, and a wall flat enough that
    /// a loose zoom is told in a flat wall's words.</summary>
    private const double OnePlane = 0.003, NearlyOnePlane = 0.01;

    /// <summary>One plane explains the pairs when it leaves of them no more than this many times what their own noise would, and no more than
    /// chance has it so many deviations over; and no pair is read finer than this many projector pixels.</summary>
    private const double PlaneTimes = 2, PlaneDeviations = 4, FinestPx = 0.01;

    /// <summary>Views measured their camera's zoom when they stand this share of the distance apart and it is known to this share of itself, for
    /// an error of what their solve left, and of no less than a camera reads a point to.</summary>
    private const double LeastApart = 0.2, ZoomKnown = 0.015, LeastLeftPx = 0.02;

    private const int TracksPerTile = 5;

    /// <summary>No distance, pixel or zoom of a stage is as large as this. A number past it is as good as none: multiplied by its like it
    /// ends as no number at all.</summary>
    private const double Most = 1e6;

    private const string Marker = "in doubt: ", GivenMarker = "taken as given: ";
    private const int TilesAcross = 6, MostSolved = 2000, MostPlaces = 400;
    private const double NearerMetres = 0.5;

    /// <summary>What the middle of the deviations is short of the standard deviation of pure noise.</summary>
    private const double GaussianSpread = 1.4826;

    /// <summary>Of a scan nothing judged, too: its camera's zoom is still a guess.</summary>
    public static readonly ScanDoubtReason CameraGuessed = new(Camera, "the camera is not calibrated: zoom and distance are a guess");

    /// <summary>The camera or a projector moved while the patterns ran, or the picture changed.</summary>
    /// <param name="answer"><see cref="Moved"/> or <see cref="Changed"/>.</param>
    /// <param name="where">The view it happened in, as the words begin ("" with one view).</param>
    /// <param name="own">It was seen on this projector's own picture, and not only on another of the same view.</param>
    public static ScanDoubtReason Knocked(string answer, double projectorPx, string where, bool own) =>
        new(answer == Moved ? Moved : Changed, where + ScanStillness.WordsOf(answer, projectorPx, own ? "the projector" : "another projector"));

    private static readonly ScanDoubtReason NotTied = new(Distance,
        "its distance is not tied to the first projector's: their pictures share too little of what the camera sees. Give the stage's model, or let its picture overlap the first one's");

    private static readonly ScanDoubtReason TooLittle = new(Little,
        "too little of the picture was read to judge the answer by: let the projector's picture fill more of what the camera sees");

    private static readonly ScanDoubtReason PartDisagrees = new(Disagrees,
        "part of the picture disagrees with the rest: the camera or projector moved, or the lens or lens shift is not as typed");

    private static readonly ScanDoubtReason PartDisagreesWithTheModel = new(Disagrees,
        "part of the picture disagrees with the rest: the camera or projector moved, the lens or lens shift is not as typed, or something is not as the stage's model has it");

    private static readonly ScanDoubtReason NotAsTold = new(Disagrees,
        "what the answer does not fit runs smoothly across the picture, as noise does not: the camera's zoom, lens or place or the lens shift is not as typed, the camera or projector moved, or something is not as the stage's model has it");

    /// <summary>The solve threw one part of the picture out, and the rest agrees with the model.</summary>
    private static ScanDoubtReason PartIsStrange(string where) => new(Disagrees,
        $"the picture's {where}, as the camera sees it, disagrees with the rest: something there is not in the stage's model, or else the camera or projector moved, or the lens or lens shift is not as typed");

    private static readonly ScanDoubtReason FlatWall = new(Zoom,
        "the wall is flat, or nearly: zoom and distance are not known, however well the picture fits it. Give the stage's model, with the camera where it really stands, or scan something that stands out from the wall");

    private static readonly ScanDoubtReason ZoomLoose = new(Zoom,
        "zoom and distance are not known well enough: the picture is small in the camera or read too roughly, or a lens shift, the camera's zoom or its place is not as typed. Measure the projector's distance or its zoom");

    private static readonly ScanDoubtReason SquareWall = new(Zoom,
        "the wall is flat, or nearly: the picture fits it, but zoom and distance are not known. The projector meets the wall too squarely: measure its distance or its zoom");

    /// <summary>Judges a projector solved from a camera and its own pairs alone.</summary>
    /// <param name="cameraGuessed">Nobody measured the camera's optics.</param>
    /// <param name="solved">The projector in the camera's frame.</param>
    /// <param name="pairsUsed">How many pairs the solve was made from.</param>
    /// <param name="metres">The scan is in metres, or as near as the project says; else its unit is whatever the solve chose.</param>
    public static ScanJudgement Alone(bool cameraGuessed, ProjectorCalibration solved, int pairsUsed, bool metres)
    {
        ArgumentNullException.ThrowIfNull(solved);
        var pairs = new List<ScanPair>(solved.Points.Length);
        for (var i = 0; i < solved.Points.Length; i++)
        {
            // The point lies on the camera's ray, so the pair's one free error is across the line the ray draws in the projector's picture.
            var point = solved.Points[i];
            if (IsSane(point) && IsSane(solved.CameraPixels[i]) && solved.View.Project(point) is { } at
                && SolveUncertaintyAnalysis.AcrossTheRay(solved.View, Vec3d.Zero, point) is { } across && IsSane(solved.ProjectorPixels[i] - at) && IsSane(across))
                pairs.Add(new ScanPair(solved.CameraPixels[i], point, new Vec2d(Vec2d.Dot(solved.ProjectorPixels[i] - at, across), 0), solved.Inliers[i]));
        }
        var tiles = Tiles(pairs);
        var stage = Smoothed(tiles);
        var locked = double.IsNaN(solved.FocalUncertainty);
        return Judge(cameraGuessed, solved.ScaleLinked, solved.View, locked ? SolveLocks.Shift | SolveLocks.Focal : SolveLocks.Shift, tiles, stage, pairsUsed,
            locked || !IsSane(solved.View) ? 0 : SolveUncertaintyAnalysis.ZoomReach(solved.View, Vec3d.Zero, Every(stage, MostSolved)), metres, intoModel: false,
            onePlane: !locked && OnePlaneExplains(solved));
    }

    /// <summary>Judges a projector solved into the stage's model through a camera that stands in it.</summary>
    /// <param name="held">What the solve kept as it was given: a wall's lens shift, say, which one plane cannot tell.</param>
    /// <param name="fits">Which of the pairs the solve kept.</param>
    public static ScanJudgement IntoModel(bool cameraGuessed, DeviceView camera, DeviceView solved, SolveLocks held, IReadOnlyList<Correspondence> pairs,
        IReadOnlyList<bool> fits)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(solved);
        ArgumentNullException.ThrowIfNull(pairs);
        ArgumentNullException.ThrowIfNull(fits);
        var read = new List<ScanPair>(pairs.Count);
        for (var i = 0; i < pairs.Count; i++)
        {
            if (IsSane(pairs[i].World) && camera.Project(pairs[i].World) is { } seen && solved.Project(pairs[i].World) is { } at && IsSane(seen) && IsSane(pairs[i].Pixel - at))
                read.Add(new ScanPair(seen, pairs[i].World, pairs[i].Pixel - at, fits[i]));
        }
        // The solve was made from some of the pairs. How far that left it from what all of them say is known, so it is counted as it is, and
        // only what no step of the solve would take out is an error that may lie any way.
        var left = SolveUncertaintyAnalysis.LeftUndone(solved, held, read.Where(p => p.Fits).Select(p => (p.Point, p.Residual)));
        if (left is not null)
            read = [.. read.Select(p => p with { Residual = p.Residual - (left(p.Point) ?? Vec2d.Zero) })];
        var tiles = Tiles(read);
        return Judge(cameraGuessed, true, solved, held, tiles, [.. read.Where(p => p.Fits).Select(p => p.Point)], read.Count(p => p.Fits), 0,
            metres: true, intoModel: true, left, RunsOn(tiles, TileSide(read)));
    }

    private static bool IsSane(double v) => Math.Abs(v) <= Most;

    private static bool IsSane(Vec2d v) => IsSane(v.X) && IsSane(v.Y);

    private static bool IsSane(Vec3d v) => PointCloud.IsValid(v) && IsSane(v.X) && IsSane(v.Y) && IsSane(v.Z);

    /// <summary>A device a scan could have: it has a zoom, and none of its numbers is past what a stage has.</summary>
    private static bool IsSane(DeviceView device)
    {
        var (k, lens) = (device.Intrinsics, device.Lens);
        return k.Fx >= 1 / Most && k.Fy >= 1 / Most && IsSane(k.Fx) && IsSane(k.Fy) && IsSane(new Vec2d(k.Cx, k.Cy))
            && IsSane(lens.K1) && IsSane(lens.K2) && IsSane(lens.P1) && IsSane(lens.P2) && IsSane(lens.K3)
            && IsSane(device.Pose.Position) && device.Pose.CameraToWorld * Vec3d.UnitZ is { Length: > 0.5 and < 2 };
    }

    private static ScanJudgement Judge(bool cameraGuessed, bool tied, DeviceView solved, SolveLocks held, List<List<ScanPair>> tiles, List<Vec3d> stage,
        int pairsUsed, double zoomReach, bool metres, bool intoModel, Func<Vec3d, Vec2d?>? left = null, bool runsOn = false,
        bool onePlane = false)
    {
        var reasons = new List<ScanDoubtReason>();
        if (cameraGuessed)
            reasons.Add(CameraGuessed);
        if (!tied)
            reasons.Add(NotTied);
        ScanJudgement Unknown() => new([.. reasons, TooLittle], double.NaN, double.NaN, double.NaN, double.NaN, tiles.Count);

        if (tiles.Count < LeastTiles || stage.Count == 0 || !IsSane(solved))
            return Unknown();
        var shared = Shared(tiles, pairsUsed);
        var forward = solved.Pose.CameraToWorld * Vec3d.UnitZ;
        var depth = SolverMath.Median([.. stage.Select(p => solved.Pose.WorldToCamera(p).Z)]);
        // Half a metre, and never past a quarter of the way; without a scale, an eighth of the way: the half metre at four.
        var step = metres ? Math.Min(NearerMetres, depth / 4) : depth / 8;
        var solvedBy = Every(stage, MostSolved);
        var places = Every(stage, MostPlaces);
        List<Vec3d> before = [.. places.Select(p => p - forward * step)];
        if (SolveUncertaintyAnalysis.Reach(solved, held, solvedBy, places) is not { } wall
            || SolveUncertaintyAnalysis.Reach(solved, held, solvedBy, before) is not { } nearer)
            return Unknown();
        double Left(List<Vec3d> at) => left is null ? 0 : SolverMath.Quantile([.. at.Select(p => left(p)?.Length ?? 0)], 0.95);
        var wallPx = Math.Sqrt(Math.Pow(wall * shared, 2) + Math.Pow(Left(places), 2));
        var nearerPx = Math.Sqrt(Math.Pow(nearer * shared, 2) + Math.Pow(Left(before), 2));
        // A zoom wrong by a share, met by the distance that hides it, spreads the picture by that share of its half width a step nearer.
        var k = solved.Intrinsics;
        var spread = SolverMath.Quantile([.. places.Select(p => solved.Project(p) is { } at ? Vec2d.Distance(at, new Vec2d(k.Cx, k.Cy)) : 0)], 0.95);
        var zoomPx = zoomReach == 0 ? 0 : spread * zoomReach * shared * step / (depth - step);

        // With no model a solve has more to bend, and a right answer leaves the tiles far less than this to share, however roughly it was read.
        var disagrees = !(wallPx <= (intoModel ? LimitPx : LimitPx / 2));
        if (disagrees)
            reasons.Add(!intoModel ? PartDisagrees : Stranger(tiles, pairsUsed, wall) is { } where ? PartIsStrange(where) : PartDisagreesWithTheModel);
        if (!intoModel && (held & SolveLocks.Focal) == 0 && (onePlane || IsFlat(solvedBy, depth * OnePlane)))
        {
            // A plane has two answers that fit it as well as each other. The reach is how far the zoom can go about the one that was found, and
            // says nothing of the other. The surface a wrong answer finds is bent, so the pairs are asked too.
            reasons.Add(FlatWall);
        }
        else if (!disagrees && !(Math.Max(nearerPx, zoomPx) <= LimitPx))
        {
            // Behind a guessed camera the zoom is loose on any surface, which that reason says already.
            if (IsFlat(solvedBy, depth * NearlyOnePlane))
                reasons.Add(intoModel ? SquareWall : FlatWall);
            else if (!cameraGuessed)
                reasons.Add(ZoomLoose);
        }
        else if (!disagrees && runsOn && nearerPx > LimitPx / 2)
        {
            reasons.Add(NotAsTold);
        }
        return new ScanJudgement(reasons, shared, wallPx, nearerPx, zoomPx, tiles.Count);
    }

    /// <summary>
    /// Whether views solved together measured their camera's zoom. They did when they stand apart by a share of the distance, see the light of
    /// two projectors on more than one plane, and an error as large as what their solve left could not take the zoom far: from one place, or
    /// of a wall that is one plane, any zoom fits as well as any other, and the solve gives back the guess it began with; and by one
    /// projector's light alone that projector's own zoom stays loose, and its answer with it. The points are smoothed first, for noise in
    /// their depths is no relief.
    /// </summary>
    public static bool ZoomMeasured(MultiViewResult solved, string cameraId)
    {
        ArgumentNullException.ThrowIfNull(solved);
        // A kept scan's file may lack what a solve always has.
        if (solved.Tracks.IsDefaultOrEmpty || solved.Rigs.IsDefaultOrEmpty || solved.Views.IsDefaultOrEmpty || solved.Projectors.IsDefaultOrEmpty
            || solved.Rigs.All(r => r.Id != cameraId) || solved.Views.Any(v => solved.Rigs.All(r => r.Id != v.RigId)))
            return false;
        if (!IsSane(solved.RmsPx) || !solved.Views.All(v => IsSane(solved.CameraOf(v.Id))) || !solved.Projectors.All(p => IsSane(p.View)))
            return false;
        var points = new List<(string ProjectorId, Vec3d Point)>();
        var lights = 0;
        foreach (var p in solved.Projectors)
        {
            // A point lies on its projector pixel's ray, as a single scan's lies on the camera's.
            var lit = solved.Tracks.Where(t => t.Views > 1 && string.Equals(t.ProjectorId, p.Id, StringComparison.Ordinal))
                .Where(t => IsSane(t.Projector) && IsSane(t.Point))
                .Select(t => new ScanPair(t.Projector, p.Pose.WorldToCamera(t.Point), Vec2d.Zero, true)).Where(t => t.Point.Z > 0).ToList();
            var smoothed = Smoothed(Tiles(lit, TracksPerTile));
            points.AddRange(smoothed.Select(at => (p.Id, p.Pose.CameraToWorldPoint(at))));
            lights += smoothed.Count > 0 ? 1 : 0;
        }
        Vec3d[] places = [.. solved.Views.Where(v => string.Equals(v.RigId, cameraId, StringComparison.Ordinal)).Select(v => v.Pose.Position)];
        if (points.Count < PairsPerTile || places.Length < 2 || lights < 2)
            return false;
        var middle = points.Aggregate(Vec3d.Zero, (sum, p) => sum + p.Point) / points.Count;
        var away = places.Average(a => Vec3d.Distance(a, middle));
        return places.Max(a => places.Max(b => Vec3d.Distance(a, b))) >= LeastApart * away
            && !IsFlat([.. points.Select(p => p.Point)], away * NearlyOnePlane)
            && SolveUncertaintyAnalysis.ZoomReach(solved, cameraId, Every(points, MostPlaces), Math.Max(solved.RmsPx, LeastLeftPx)) <= ZoomKnown;
    }

    /// <summary>Whether what the solve left over runs smoothly across the picture: the middles of tiles that touch, multiplied together, average
    /// to nothing when they are noise, whatever its size, and to the square of what they share when they are not.</summary>
    private static bool RunsOn(IReadOnlyCollection<List<ScanPair>> tiles, double side)
    {
        if (tiles.Count == 0)
            return false;
        var middles = tiles.ToDictionary(t => TileOf(t[0], side), t => new Vec2d(SolverMath.Median([.. t.Select(p => p.Residual.X)]), SolverMath.Median([.. t.Select(p => p.Residual.Y)])));
        double together = 0;
        var touching = 0;
        foreach (var (at, middle) in middles)
        {
            foreach (var (x, y) in (ReadOnlySpan<(int, int)>)[(1, 0), (0, 1), (1, 1), (1, -1)])
            {
                if (!middles.TryGetValue((at.X + x, at.Y + y), out var next))
                    continue;
                together += Vec2d.Dot(middle, next);
                touching++;
            }
        }
        if (touching == 0 || together <= 0)
            return false;
        var alike = together / touching;
        var all = middles.Values.Average(m => m.LengthSquared);
        return alike >= LeastSmoothPx * LeastSmoothPx && alike * Math.Sqrt(touching) >= LeastAgreement * all;
    }

    /// <summary>
    /// The error the pairs share: the root mean square of the tiles' middle residuals, each tile counted by its pairs as the solve counts
    /// them, less what each pair's own noise leaves in a middle, π/2 of its variance over the tile's pairs. What the same noise leaves in the whole answer is no error of a tile, and is put back:
    /// twice its deviation over the root of the pairs the answer rests on. On a flat wall that alone can carry the zoom far.
    /// </summary>
    private static double Shared(IReadOnlyCollection<List<ScanPair>> tiles, int pairsUsed)
    {
        double middles = 0, left = 0, own = 0, pairs = 0;
        foreach (var tile in tiles)
        {
            foreach (var axis in (ReadOnlySpan<Func<ScanPair, double>>)[p => p.Residual.X, p => p.Residual.Y])
            {
                double[] residuals = [.. tile.Select(axis)];
                var middle = SolverMath.Median(residuals);
                var spread = GaussianSpread * SolverMath.Median([.. residuals.Select(r => Math.Abs(r - middle))]);
                middles += tile.Count * middle * middle;
                left += Math.PI / 2 * spread * spread;
                own += tile.Count * spread * spread;
            }
            pairs += tile.Count;
        }
        return Math.Sqrt((Math.Max(0, middles - left) + 4 * own / Math.Max(1, pairsUsed)) / pairs);
    }

    /// <summary>Where in the picture something disagrees that the rest knows nothing of: the solve threw out most of every tile there, they
    /// are no more than a third of the tiles, and without them the rest agrees. Null when it is not so.</summary>
    private static string? Stranger(List<List<ScanPair>> tiles, int pairsUsed, double wall)
    {
        var rest = tiles.Where(t => 2 * t.Count(p => p.Fits) > t.Count).ToList();
        var strange = tiles.Except(rest).SelectMany(t => t).ToList();
        if (strange.Count == 0 || rest.Count < LeastTiles || 3 * (tiles.Count - rest.Count) > tiles.Count || !(wall * Shared(rest, pairsUsed) <= LimitPx))
            return null;
        var all = tiles.SelectMany(t => t).ToList();
        string Third(Func<ScanPair, double> axis, string low, string high)
        {
            double from = all.Min(axis), across = (strange.Average(axis) - from) / Math.Max(1e-9, all.Max(axis) - from);
            return across < 1 / 3.0 ? low : across > 2 / 3.0 ? high : "";
        }
        var place = (Third(p => p.Camera.Y, "top", "bottom") + " " + Third(p => p.Camera.X, "left", "right")).Trim();
        return place.Length > 0 ? place : "middle";
    }

    /// <summary>Whether 95 % of the surface is within so many metres of one plane.</summary>
    private static bool IsFlat(List<Vec3d> points, double within)
    {
        var (centre, normal, _, _, _) = SolverMath.FitPlane([.. points]);
        return SolverMath.Quantile([.. points.Select(p => Math.Abs(Vec3d.Dot(p - centre, normal)))], 0.95) <= within;
    }

    /// <summary>
    /// Whether one plane explains what was read, before anything is made of it. One homography takes the camera's picture of a plane to the
    /// projector's, whatever zoom, distance and surface the solve came to, and leaves each tile's middle no more than its pairs' own noise
    /// does. That the surface found is bent says nothing: a wrong zoom bends a flat wall.
    /// </summary>
    private static bool OnePlaneExplains(ProjectorCalibration solved)
    {
        if (!IsSane(solved.View))
            return false;
        var k = solved.Intrinsics;
        var read = new List<(Vec2d Camera, Vec3d Seen, Vec2d Lit)>(solved.Points.Length);
        for (var i = 0; i < solved.Points.Length; i++)
        {
            // A point lies on its camera pixel's ray, which is where the camera sees it without its lens; the projector's lens is taken off too.
            var point = solved.Points[i];
            if (!IsSane(point) || !(point.Z > 0) || !IsSane(solved.CameraPixels[i]) || !IsSane(solved.ProjectorPixels[i]))
                continue;
            var ray = CameraModel.PixelRayCamera(solved.ProjectorPixels[i], k, solved.Lens);
            var (seen, lit) = (point * (1 / point.Z), new Vec2d(ray.X / ray.Z * k.Fx, ray.Y / ray.Z * k.Fy));
            if (IsSane(seen) && IsSane(lit))
                read.Add((solved.CameraPixels[i], seen, lit));
        }
        var some = Every(read, MostSolved);
        var fit = Homography.FitRobust([.. some.Select(p => new Vec2d(p.Seen.X, p.Seen.Y))], [.. some.Select(p => p.Lit)]);
        if (!fit.Succeeded)
            return false;
        Vec2d Plane(Vec3d seen) => fit.H.TransformPoint(new Vec2d(seen.X, seen.Y));
        var tiles = Tiles([.. read.Select(p => new ScanPair(p.Camera, p.Seen, p.Lit - Plane(p.Seen), true)).Where(p => IsSane(p.Residual))]);
        if (tiles.Count < LeastTiles)
            return false;
        // The homography was fitted to some of the pairs, and its own error runs across the picture as a bend would: what one more step
        // of it takes out of all the tiles is no bend.
        const int Free = 8;
        var steps = new DenseMatrix(2 * tiles.Count, Free);
        var middles = new double[2 * tiles.Count];
        double own = 0;
        for (var t = 0; t < tiles.Count; t++)
        {
            var tile = tiles[t];
            var by = Math.Sqrt(tile.Count);
            var (x, y) = (tile.Average(p => p.Point.X), tile.Average(p => p.Point.Y));
            var w = fit.H.M20 * x + fit.H.M21 * y + fit.H.M22;
            var at = Plane(new Vec3d(x, y, 1));
            foreach (var (row, axis, along) in (ReadOnlySpan<(int, Func<ScanPair, double>, double)>)[(0, p => p.Residual.X, at.X), (1, p => p.Residual.Y, at.Y)])
            {
                double[] residuals = [.. tile.Select(axis)];
                var middle = SolverMath.Median(residuals);
                var spread = Math.Max(FinestPx, GaussianSpread * SolverMath.Median([.. residuals.Select(v => Math.Abs(v - middle))]));
                own += Math.PI / 2 * spread * spread;
                var r = 2 * t + row;
                middles[r] = by * middle;
                (steps[r, 3 * row], steps[r, 3 * row + 1], steps[r, 3 * row + 2]) = (by * x / w, by * y / w, by / w);
                (steps[r, 6], steps[r, 7]) = (-by * along * x / w, -by * along * y / w);
            }
        }
        var step = LinearSolve.LeastSquares(steps, middles);
        double left = 0;
        for (var r = 0; r < middles.Length; r++)
        {
            for (var j = 0; j < Free; j++)
                middles[r] -= steps[r, j] * step[j];
            left += middles[r] * middles[r];
        }
        var over = middles.Length - Free;
        return left <= Math.Max(PlaneTimes, 1 + PlaneDeviations * Math.Sqrt(2.0 / over)) * own * over / middles.Length;
    }

    /// <summary>
    /// The points the solve kept, each moved along its ray onto the plane its tile lies nearest. A solved depth carries its pair's noise, and
    /// a flat wall roughened by noise looks like one with relief to tell the zoom by, which it has not. One over the depth of a plane is
    /// linear across the camera's picture, so a plane comes back exact, and a surface with relief from tile to tile keeps it.
    /// </summary>
    private static List<Vec3d> Smoothed(List<List<ScanPair>> tiles)
    {
        var smooth = new List<Vec3d>();
        foreach (var tile in tiles)
        {
            var kept = tile.Where(p => p.Fits).ToList();
            if (kept.Count < 3)
                continue;
            double x0 = kept.Average(p => p.Camera.X), y0 = kept.Average(p => p.Camera.Y), near0 = kept.Average(p => 1 / p.Point.Z);
            double xx = 0, xy = 0, yy = 0, xn = 0, yn = 0;
            foreach (var p in kept)
            {
                double x = p.Camera.X - x0, y = p.Camera.Y - y0, near = 1 / p.Point.Z - near0;
                xx += x * x;
                xy += x * y;
                yy += y * y;
                xn += x * near;
                yn += y * near;
            }
            var det = xx * yy - xy * xy;
            var (byX, byY) = det > 1e-6 * xx * yy ? ((yy * xn - xy * yn) / det, (xx * yn - xy * xn) / det) : (0, 0);
            foreach (var p in kept)
            {
                var near = near0 + byX * (p.Camera.X - x0) + byY * (p.Camera.Y - y0);
                if (near > 0)
                    smooth.Add(p.Point * (1 / (near * p.Point.Z)));
            }
        }
        return smooth;
    }

    /// <summary>The pairs in tiles across the picture, those with pairs enough to have a middle. A tile is a sixth of the picture as the
    /// camera sees it, or as much more as it takes to hold twice the pairs it needs, so a small picture is judged as a large one is. The
    /// picture's size leaves out the outermost hundredth of the pairs each way, which may be strays.</summary>
    private static List<List<ScanPair>> Tiles(List<ScanPair> pairs, int least = PairsPerTile)
    {
        if (pairs.Count == 0)
            return [];
        var side = TileSide(pairs, least);
        var tiles = new Dictionary<(int X, int Y), List<ScanPair>>();
        foreach (var p in pairs)
        {
            var key = TileOf(p, side);
            if (!tiles.TryGetValue(key, out var tile))
                tiles[key] = tile = [];
            tile.Add(p);
        }
        return [.. tiles.Values.Where(t => t.Count >= least)];
    }

    private static (int X, int Y) TileOf(ScanPair pair, double side) => ((int)Math.Floor(pair.Camera.X / side), (int)Math.Floor(pair.Camera.Y / side));

    /// <summary>How wide a tile of these pairs is, in the camera's pixels.</summary>
    private static double TileSide(List<ScanPair> pairs, int least = PairsPerTile)
    {
        if (pairs.Count == 0)
            return 1;
        double Across(double[] at) => SolverMath.Quantile(at, 0.99) - SolverMath.Quantile(at, 0.01);
        double wide = Across([.. pairs.Select(p => p.Camera.X)]), high = Across([.. pairs.Select(p => p.Camera.Y)]);
        return Math.Max(1, Math.Max(Math.Max(wide, high) / TilesAcross, Math.Sqrt(2.0 * least * wide * high / pairs.Count)));
    }

    /// <summary>At most so many of the points, evenly through them.</summary>
    private static List<T> Every<T>(List<T> points, int most)
    {
        var stride = Math.Max(1, (points.Count + most - 1) / most);
        return [.. points.Where((_, i) => i % stride == 0)];
    }

    /// <summary>The doubt as words to put after what a solve said ("" with none).</summary>
    public static string Words(IReadOnlyList<ScanDoubtReason>? doubt) =>
        doubt is { Count: > 0 } ? Marker + string.Join("; ", doubt.Select(d => d.Words)) : "";

    /// <summary>A whole scan's doubt as words, each projector by its name ("" when none is in doubt).</summary>
    public static string WordsOfEach(IEnumerable<(string Name, IReadOnlyList<ScanDoubtReason>? Doubt)> projectors)
    {
        ArgumentNullException.ThrowIfNull(projectors);
        var said = string.Join("; ", projectors.Where(p => p.Doubt is { Count: > 0 }).Select(p => p.Name + " — " + string.Join("; ", p.Doubt!.Select(d => d.Words))));
        return said.Length > 0 ? Marker + said : "";
    }

    /// <summary>What a solve took as it was told, for a person to check: a mistake there can fit the pictures as well as the truth does, so
    /// it is no doubt the scan can raise.</summary>
    /// <param name="cameraGuessed">The camera's optics are a guess, which is a doubt of its own.</param>
    /// <param name="shiftHeld">Some projector's lens shift was kept as the project holds it, and not found from the pictures.</param>
    /// <param name="noShift">Those of them the project holds no lens shift for.</param>
    public static string Given(bool intoModel, bool cameraGuessed, bool shiftHeld, IReadOnlyList<string> noShift)
    {
        ArgumentNullException.ThrowIfNull(noShift);
        var given = new List<string>();
        if (intoModel)
            given.Add("the model");
        if (!cameraGuessed)
            given.Add("the camera's zoom and lens");
        if (intoModel)
            given.Add("where the camera stands and aims");
        if (shiftHeld)
            given.Add(noShift.Count == 0 ? "the lens shift as the project holds it" : "no lens shift for " + string.Join(", ", noShift) + ", as none is typed");
        return GivenMarker + string.Join(", ", given) + " — a mistake there may not show";
    }

    /// <summary>The doubt in a finished scan's words, from its first word to the end ("" when they have none).</summary>
    public static string In(string words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var at = words.IndexOf(Marker, StringComparison.Ordinal);
        return at < 0 ? "" : words[at..];
    }

    /// <summary>What a finished scan's words say it took as given ("" when they say nothing of it).</summary>
    public static string GivenIn(string words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var at = words.IndexOf(GivenMarker, StringComparison.Ordinal);
        if (at < 0)
            return "";
        var end = words.IndexOf("; " + Marker, at, StringComparison.Ordinal);
        return end < 0 ? words[at..] : words[at..end];
    }

    /// <summary>A doubt read from a file somebody else may have written: at most <see cref="MostReasons"/> reasons, each cut to
    /// <see cref="MostWords"/> characters. A reason this build does not know is kept as it is written.</summary>
    public static IReadOnlyList<ScanDoubtReason>? Read(IReadOnlyList<ScanDoubtReason?>? doubt)
    {
        static string Cut(string text) => text.Length <= MostWords ? text : text[..MostWords];
        return doubt is null ? null
            : [.. doubt.OfType<ScanDoubtReason>().Where(d => d.Reason is { Length: > 0 }).Take(MostReasons).Select(d => new ScanDoubtReason(Cut(d.Reason), Cut(d.Words ?? "")))];
    }
}
