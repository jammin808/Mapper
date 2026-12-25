using PlayMap.Core.Geometry;
using PlayMap.Core.Mapping;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;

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
/// projector's picture is cut into tiles, each gives the middle of its pairs' residuals, and the root mean square of those is the error the
/// pairs share. The solve's own Jacobian says how far an error of that size can carry the picture, on the surface and half a metre nearer.
/// Past half a pixel, where a seam between two pictures begins to show, the answer is in doubt, and there is no other threshold.
///
/// What no scan can see from its own pairs is not caught: an error that looks just like another depth or another place of the projector.
/// The projector knocked sideways between two pictures, or the camera, most ways; a lens shift nobody typed that runs along the line from
/// the camera to the projector; a calibrated camera whose zoom or whose place on the stage is not as told. The scan names what it took as
/// given (<see cref="Given"/>), since nothing in it checks that.
/// </summary>
public static class ScanDoubt
{
    /// <summary>The camera's optics were never measured.</summary>
    public const string Camera = "camera";

    /// <summary>Some of the picture disagrees with the rest, already on the surface.</summary>
    public const string Disagrees = "disagrees";

    /// <summary>The picture fits the surface, and zoom cannot be told from distance.</summary>
    public const string Zoom = "zoom";

    /// <summary>The projector's distance was not tied to the first projector's.</summary>
    public const string Distance = "distance";

    /// <summary>Too little of the picture was read to judge the answer by.</summary>
    public const string Little = "little";

    /// <summary>Half a projector pixel: where a seam between two pictures begins to show.</summary>
    public const double LimitPx = 0.5;

    /// <summary>A tile says something with this many pairs, and a picture with this many tiles.</summary>
    public const int PairsPerTile = 50, LeastTiles = 6;

    /// <summary>What a project folder may hold: this many reasons, each this long.</summary>
    public const int MostReasons = 8, MostWords = 300;

    private const string Marker = "in doubt: ", GivenMarker = "taken as given: ";
    private const int TilesAcross = 6, MostSolved = 2000, MostPlaces = 400;
    private const double NearerMetres = 0.5;

    private static readonly ScanDoubtReason CameraGuessed = new(Camera, "the camera is not calibrated: zoom and distance are a guess");

    private static readonly ScanDoubtReason NotTied = new(Distance,
        "its distance is not tied to the first projector's: their pictures share too little of what the camera sees. Give the stage's model, or let the pictures overlap");

    private static readonly ScanDoubtReason TooLittle = new(Little,
        "too little of the picture was read to judge the answer by: let the projector's picture fill more of what the camera sees");

    private static readonly ScanDoubtReason PartDisagrees = new(Disagrees,
        "part of the picture disagrees with the rest: the camera or projector moved, or the lens or lens shift is not as typed");

    private static readonly ScanDoubtReason FlatWall = new(Zoom,
        "the wall is flat, or nearly: the picture fits it, but zoom and distance are not known. Give the stage's model, with the camera where it really stands, or scan something that stands out from the wall");

    private static readonly ScanDoubtReason SquareWall = new(Zoom,
        "the wall is flat, or nearly: the picture fits it, but zoom and distance are not known. The projector meets the wall too squarely: measure its distance or its zoom");

    /// <summary>Judges a projector solved from a camera and its own pairs alone.</summary>
    /// <param name="cameraGuessed">Nobody measured the camera's optics.</param>
    /// <param name="solved">The projector in the camera's frame.</param>
    /// <param name="pairsUsed">How many pairs the solve moved the zoom by.</param>
    /// <param name="metres">The scan is in metres, or as near as the project says; else its unit is whatever the solve chose.</param>
    public static ScanJudgement Alone(bool cameraGuessed, ProjectorCalibration solved, int pairsUsed, bool metres)
    {
        ArgumentNullException.ThrowIfNull(solved);
        var pairs = new List<ScanPair>(solved.Points.Length);
        for (var i = 0; i < solved.Points.Length; i++)
        {
            // The point lies on the camera's ray, so the pair's one free error is across the line the ray draws in the projector's picture.
            var point = solved.Points[i];
            if (!PointCloud.IsValid(point) || solved.View.Project(point) is not { } at || solved.View.Project(point * 1.01) is not { } beyond)
                continue;
            var along = (beyond - at).Normalized();
            var across = along with { X = -along.Y, Y = along.X };
            pairs.Add(new ScanPair(solved.CameraPixels[i], point, new Vec2d(Vec2d.Dot(solved.ProjectorPixels[i] - at, across), 0), solved.Inliers[i]));
        }
        var locks = SolveLocks.Shift | (double.IsNaN(solved.FocalUncertainty) ? SolveLocks.Focal : SolveLocks.None);
        var perPixel = double.IsNaN(solved.FocalUncertainty) ? 0 : solved.FocalUncertainty * Math.Sqrt(pairsUsed) / Math.Max(solved.RmsPx, 1e-9);
        return Judge(cameraGuessed, solved.ScaleLinked, solved.View, locks, pairs, perPixel, metres, FlatWall);
    }

    /// <summary>Judges a projector solved into the stage's model through a camera that stands in it.</summary>
    /// <param name="held">What the solve kept as it was given: a wall's lens shift, say, which one plane cannot tell.</param>
    public static ScanJudgement IntoModel(bool cameraGuessed, DeviceView camera, DeviceView solved, SolveLocks held, IReadOnlyList<Correspondence> pairs)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(solved);
        ArgumentNullException.ThrowIfNull(pairs);
        var read = new List<ScanPair>(pairs.Count);
        foreach (var pair in pairs)
        {
            if (camera.Project(pair.World) is { } seen && solved.Project(pair.World) is { } at)
                read.Add(new ScanPair(seen, pair.World, pair.Pixel - at, true));
        }
        return Judge(cameraGuessed, true, solved, held, read, 0, true, SquareWall);
    }

    private static ScanJudgement Judge(bool cameraGuessed, bool tied, DeviceView solved, SolveLocks held, List<ScanPair> pairs, double zoomPerPixel, bool metres,
        ScanDoubtReason flat)
    {
        var reasons = new List<ScanDoubtReason>();
        if (cameraGuessed)
            reasons.Add(CameraGuessed);
        if (!tied)
            reasons.Add(NotTied);
        ScanJudgement Unknown(int tiles) => new([.. reasons, TooLittle], double.NaN, double.NaN, double.NaN, double.NaN, tiles);

        var middles = Tiles(pairs);
        if (middles.Count < LeastTiles)
            return Unknown(middles.Count);
        var shared = Math.Sqrt(middles.Sum(m => m.LengthSquared) / middles.Count);

        var stage = pairs.Where(p => p.Fits).Select(p => p.Point).ToList();
        if (stage.Count == 0)
            return Unknown(middles.Count);
        var forward = solved.Pose.CameraToWorld * Vec3d.UnitZ;
        var depth = SolverMath.Median([.. stage.Select(p => solved.Pose.WorldToCamera(p).Z)]);
        // Half a metre, and never past a quarter of the way; without a scale, an eighth of the way: the half metre at four.
        var step = metres ? Math.Min(NearerMetres, depth / 4) : depth / 8;
        var solvedBy = Every(stage, MostSolved);
        var places = Every(stage, MostPlaces);
        if (SolveUncertaintyAnalysis.Reach(solved, held, solvedBy, places) is not { } wall
            || SolveUncertaintyAnalysis.Reach(solved, held, solvedBy, [.. places.Select(p => p - forward * step)]) is not { } nearer)
            return Unknown(middles.Count);
        var wallPx = wall * shared;
        var nearerPx = nearer * shared;
        // A zoom wrong by a share, met by the distance that hides it, spreads the picture by that share of its half width a step nearer.
        var k = solved.Intrinsics;
        var spread = SolverMath.Quantile([.. places.Select(p => solved.Project(p) is { } at ? Vec2d.Distance(at, new Vec2d(k.Cx, k.Cy)) : 0)], 0.95);
        var zoomPx = zoomPerPixel == 0 ? 0 : spread * zoomPerPixel * shared * step / (depth - step);

        if (!(wallPx <= LimitPx))
            reasons.Add(PartDisagrees);
        else if (!(Math.Max(nearerPx, zoomPx) <= LimitPx) && (!cameraGuessed || IsFlat(stage, depth)))
            reasons.Add(flat);
        return new ScanJudgement(reasons, shared, wallPx, nearerPx, zoomPx, middles.Count);
    }

    /// <summary>Whether the surface is a flat wall, or nearly: 95 % of it within a hundredth of the projector's distance of one plane. It
    /// raises no doubt and hides none. Behind a guessed camera the zoom is loose on any surface, which that reason says already, and a
    /// box is not to be called a wall.</summary>
    private static bool IsFlat(List<Vec3d> stage, double depth)
    {
        var points = Every(stage, MostSolved);
        var (centre, normal, _, _, _) = SolverMath.FitPlane([.. points]);
        return SolverMath.Quantile([.. points.Select(p => Math.Abs(Vec3d.Dot(p - centre, normal)))], 0.95) <= depth / 100;
    }

    /// <summary>The middle residual of each tile that has pairs enough to have one. A tile is a sixth of the picture as the camera sees
    /// it, or as much more as it takes to hold twice the pairs it needs, so a small picture is judged as a large one is. The picture's size
    /// leaves out the outermost hundredth of the pairs each way, which may be strays.</summary>
    private static List<Vec2d> Tiles(List<ScanPair> pairs)
    {
        if (pairs.Count == 0)
            return [];
        double Across(double[] at) => SolverMath.Quantile(at, 0.99) - SolverMath.Quantile(at, 0.01);
        double wide = Across([.. pairs.Select(p => p.Camera.X)]), high = Across([.. pairs.Select(p => p.Camera.Y)]);
        var side = Math.Max(1, Math.Max(Math.Max(wide, high) / TilesAcross, Math.Sqrt(2.0 * PairsPerTile * wide * high / pairs.Count)));
        var tiles = new Dictionary<(int X, int Y), List<Vec2d>>();
        foreach (var p in pairs)
        {
            var key = ((int)Math.Floor(p.Camera.X / side), (int)Math.Floor(p.Camera.Y / side));
            if (!tiles.TryGetValue(key, out var tile))
                tiles[key] = tile = [];
            tile.Add(p.Residual);
        }
        return [.. tiles.Values.Where(t => t.Count >= PairsPerTile)
            .Select(t => new Vec2d(SolverMath.Median([.. t.Select(r => r.X)]), SolverMath.Median([.. t.Select(r => r.Y)])))];
    }

    /// <summary>At most so many of the points, evenly through them.</summary>
    private static List<Vec3d> Every(List<Vec3d> points, int most)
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
    /// <param name="noShift">The projectors with no lens shift typed.</param>
    public static string Given(bool intoModel, bool cameraGuessed, IReadOnlyList<string> noShift)
    {
        ArgumentNullException.ThrowIfNull(noShift);
        var optics = cameraGuessed ? "" : "the camera's zoom and lens, ";
        return GivenMarker + (intoModel ? $"the model, {optics}and where the camera stands and aims"
            : optics + (noShift.Count == 0 ? "the lens shift as typed" : "no lens shift for " + string.Join(", ", noShift) + ", as none is typed"))
            + " — a mistake there may not show";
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
