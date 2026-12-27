using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Serialization;
using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan;
using PlayMap.Core.Scan.MultiView;
using PlayMap.Core.Site;
using PlayMap.Core.Vision;
using PlayMap.Vision.Surfaces;

namespace PlayMap.Engine.Scanning;

/// <summary>
/// One place a camera stood in a scan: its id within the scan ("v1", "v2", …), the camera rig and the optics it had then, the
/// projectors it decoded (their decodes, kept in memory and in the scan's folder), how its pictures were paired ("tag",
/// "timing", or "stream" for a camera that streams frames) and the exposure path. <see cref="Pose"/> and <see cref="Baseline"/>
/// are where the last solve put the camera in the stage's frame and its mean distance to the projectors it solved there — the
/// anchor a later solve that holds no projector keeps the scan's frame and scale by; <see cref="Site"/> is the site frame that stage
/// frame was. <see cref="Latencies"/> are what the view's own flashes measured of its camera.
/// </summary>
public sealed record ScanViewData(
    string Id,
    string CameraId,
    string CameraName,
    Intrinsics Prior,
    LensDistortion Lens,
    bool Calibrated,
    ImmutableArray<string> ProjectorIds,
    string Pairing,
    string Exposure,
    long CreatedUnixMs)
{
    /// <summary>Each projector's decode from this place (not in view.json: each is its own file).</summary>
    [JsonIgnore]
    public ImmutableDictionary<string, CorrespondenceMap> Maps { get; init; } = ImmutableDictionary<string, CorrespondenceMap>.Empty;

    public Pose? Pose { get; init; }

    /// <summary>The camera's mean distance to the projectors the last solve placed from it (stage units; 0 before a solve).</summary>
    public double Baseline { get; init; }

    /// <summary>The camera residual of this view in the last solve (pixels; 0 before a multi-view solve, and of a view the last one could
    /// not use).</summary>
    public double RmsPx { get; init; }

    /// <summary>The tracks this view observed in the last solve (0 of a view it could not use).</summary>
    public int Tracks { get; init; }

    /// <summary>"done" when the last solve used it; "left out" with <see cref="Words"/> when it could not, or when the view failed in it;
    /// "dropped" once SCAN DROP took it out; "unreadable" with the words why when its decodes did not read back from the scan's
    /// folder.</summary>
    public string State { get; init; } = "done";

    /// <summary>Whether a solve takes the view: not one dropped, nor one whose decodes did not read back (it keeps its folder as it is).</summary>
    [JsonIgnore]
    public bool Solvable => State is not ("dropped" or "unreadable");

    /// <summary>Whether <see cref="RmsPx"/> is this view's error in a solve: 0 is one only of a view whose tracks a solve kept. A dropped
    /// view keeps the error it had, or none.</summary>
    [JsonIgnore]
    public bool HasError => State != "left out" && double.IsFinite(RmsPx) && (RmsPx > 0 || Tracks > 0);

    public string Words { get; init; } = "";

    /// <summary>The site frame the stage was in when the solve that placed this view ran: <see cref="Pose"/> is in it (null for a view
    /// not placed yet, or placed before views kept their frame — taken as the stage's now).</summary>
    public SiteFrame? Site { get; init; }

    /// <summary>Each projector's camera latency as this view's white flashes measured it, in the order they ran; empty for a camera that
    /// pairs its pictures by what they show (a phone, a folder) and for the simulator, which measure none.</summary>
    public ImmutableArray<ViewLatency> Latencies { get; init; } = [];

    /// <summary>Whether the camera and each projector stood still while this view was taken; empty for a view of a scan that did not ask
    /// (a projector with no row was never judged). A folder may hold anything: at most <see cref="MostStillness"/> rows are kept.</summary>
    public ImmutableArray<ViewStillness> Stillness
    {
        get;
        init => field = value.IsDefault ? [] : [.. value.Where(s => s is not null).Take(MostStillness)];
    } = [];

    public const int MostStillness = 16;

    /// <summary>The largest move this view saw, or the picture that changed; null when it saw neither.</summary>
    [JsonIgnore]
    public ViewStillness? Moved => ViewStillness.Worst(Stillness);

    /// <summary>What a person is told of it: the move, or else what was not checked ("" when it was and nothing moved).</summary>
    [JsonIgnore]
    public string StillnessWords => Moved is { } moved ? moved.Words : ViewStillness.Unjudged(Stillness);
}

/// <summary>Whether anything moved while one projector's patterns ran, as a view keeps it (<see cref="StillnessReading"/>): how far, in the
/// camera's pixels and the projector's, and the words. Read from a file somebody else may have written: a number that is none is 0, words
/// are cut to <see cref="ScanDoubt.MostWords"/> characters, and an answer this build does not know was not checked.</summary>
public sealed record ViewStillness(string ProjectorId, string Answer, double CameraPx, double ProjectorPx, string Words)
{
    public string ProjectorId { get; init; } = Cut(ProjectorId);

    public string Answer { get; init; } = Answer is ScanStillness.Still or ScanStillness.Moved or ScanStillness.Changed ? Answer : ScanStillness.Unchecked;

    public double CameraPx { get; init; } = Length(CameraPx);

    public double ProjectorPx { get; init; } = Length(ProjectorPx);

    public string Words { get; init; } = Cut(Words);

    [JsonIgnore]
    public bool InDoubt => Answer is ScanStillness.Moved or ScanStillness.Changed;

    public static ViewStillness Of(string projectorId, StillnessReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        return new ViewStillness(projectorId, reading.Answer, Math.Round(reading.CameraPx, 3), Math.Round(reading.ProjectorPx, 3), reading.Words);
    }

    /// <summary>What moved, or changed, in one view, as a doubt of one of its projectors: what its own picture showed, or else what another's
    /// did, for the camera is the same and they were solved together. Null when nothing did.</summary>
    /// <param name="where">The view, as the words begin ("" where there is only one).</param>
    public static ScanDoubtReason? DoubtOf(string projectorId, IReadOnlyCollection<ViewStillness> view, string where = "")
    {
        ArgumentNullException.ThrowIfNull(view);
        var own = view.FirstOrDefault(s => s.InDoubt && s.ProjectorId == projectorId);
        return (own ?? Worst(view)) is { } said ? ScanDoubt.Knocked(said.Answer, said.ProjectorPx, where, own is not null) : null;
    }

    /// <summary>The largest move of a view, or the picture that changed; null when nothing did.</summary>
    public static ViewStillness? Worst(IReadOnlyCollection<ViewStillness> view) =>
        view.Where(s => s.InDoubt).MaxBy(s => s.Answer == ScanStillness.Moved ? s.ProjectorPx : -1);

    /// <summary>What nobody could judge of a view, in words ("" when all was judged, and when the view has a move to tell of).</summary>
    public static string Unjudged(IReadOnlyCollection<ViewStillness> view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.Any(s => s.InDoubt) ? "" : string.Join("; ", view.Select(s => s.Words).Where(w => w.Length > 0).Distinct(StringComparer.Ordinal));
    }

    private static string Cut(string? text) => text is null ? "" : text.Length <= ScanDoubt.MostWords ? text : text[..ScanDoubt.MostWords];

    private static double Length(double px) => double.IsFinite(px) && px > 0 ? Math.Min(px, MostPx) : 0;

    private const double MostPx = 100_000;
}

/// <summary>One projector's camera latency as a view's flashes measured it.</summary>
public sealed record ViewLatency(string ProjectorId, LatencyEstimate Latency);

/// <summary>A multi-view solve and everything made from it, in the stage's frame: the solve, the projectors held, each
/// projector's dense depth and coverage, the merged stage mesh, the regions across projectors and each view's influence.</summary>
public sealed record MultiViewOutcome(
    MultiViewResult Result,
    ImmutableArray<string> Held,
    IReadOnlyList<ProjectorDepthMap> Depth,
    IReadOnlyList<CoverageMap> Coverage,
    MergedMesh Merged,
    ImmutableArray<MultiProjectorRegion> Regions,
    ImmutableArray<ViewInfluence> Influence)
{
    /// <summary>The views the solve used, in the scan's order.</summary>
    public ImmutableArray<string> ViewIds => [.. Result.Views.Select(v => v.Id)];

    /// <summary>The view whose removal halves the residual or better, when the residual is worth a look (≥ 0.1 px): the one that
    /// disagrees with the rest (the camera moved within it), named by the numbers alone; null when none stands out.</summary>
    public string? Disagreeing =>
        Result.RmsPx >= 0.1 && Influence.Where(i => double.IsFinite(i.RmsWithoutPx)).MaxBy(i => i.Gain) is { } worst && worst.Gain >= 0.5 * worst.RmsWithPx
            ? worst.ViewId
            : null;

    public ProjectorDepthMap? DepthOf(string projectorId) => Depth.FirstOrDefault(d => d.ProjectorId == projectorId);
}

/// <summary>
/// The engine's side of multi-view scanning over Core's solver (<see cref="MultiViewCalibration"/>): a scan's views become the
/// solve's input (projector priors from the model at the raster the patterns were shown at, its locks honoured, a held
/// projector at its stage pose; camera priors from the rig as it was at each view), the result is carried onto the stage —
/// with no projector held, by the anchor view's camera pose and baseline from the scan's last solve, so the frame and scale do
/// not jump as views are added — and from it come each projector's dense depth, coverage, the merged mesh and the regions
/// across projectors, and the <see cref="ScanSolution"/> SCAN APPLY reads.
/// </summary>
public static class MultiViewScan
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A region of fewer depth cells than this is not offered (a stray patch at a depth edge).</summary>
    public const int MinRegionCells = 60;

    /// <summary>A view, or a projector, whose solve kept fewer points than this was not solved: its error is no number, or one of so few
    /// points that any answer has it. A scan from one place asks for as many of a projector.</summary>
    public const int LeastHeld = 8;

    /// <summary>Solves every view together (fresh), or — with <paramref name="drop"/> — drops a view and solves the rest warm from
    /// the previous solve. A view that fails in it is taken out, left out with the reason, and the rest is solved again without it. Views
    /// already dropped take no part and stay dropped. <paramref name="anchorMetric"/> says whether the anchor view's pose and baseline are
    /// metric (the scan's last solve was). Answers the outcome and the views with their places, residuals and states written back.</summary>
    public static (MultiViewOutcome Outcome, ImmutableArray<ScanViewData> Views) Solve(IReadOnlyList<ScanViewData> views, Project project,
        IReadOnlyCollection<string> hold, bool anchorMetric, (MultiViewOutcome Previous, string ViewId)? drop, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(hold);
        // A dropped view stays in the scan's folder (its decodes are kept) but takes no part, nor does one whose decodes did not read.
        var active = views.Where(v => v.Solvable).ToList();
        var (input, inverses) = Input(active, project, hold);
        if (input.Projectors.IsDefaultOrEmpty)
            throw new InvalidOperationException("none of the scan's projectors is in the project any more");
        MultiViewResult result;
        var failed = new List<LeftOutView>();
        var site = project.Stage.Site;
        if (drop is { } d)
        {
            // The warm drop keeps the previous frame and its scale (the root view stays where it was); a previous frame the site has
            // moved from since is carried by that move, as the stage was.
            result = MultiViewCalibration.DropView(input, d.Previous.Result, d.ViewId, null, ct);
            input = input.WithoutView(d.ViewId);
            if (result.Solved && Failing(result, active, hold.Count > 0) is not null)
            {
                result = Standing(ref input, result, active, hold.Count > 0, failed, ct);
                if (result.Solved && hold.Count == 0 && Anchor(active, result, site) is { } again)
                    result = result.Transformed(again, anchorMetric);
            }
            else if (result.Solved && hold.Count == 0 && MoveSince(active.FirstOrDefault(v => v.Site is not null)?.Site, site) is { } move)
                result = result.Transformed(new Similarity3(move.R, move.T, 1), result.Metric);
        }
        else
        {
            result = Standing(ref input, MultiViewCalibration.Solve(input, null, ct), active, hold.Count > 0, failed, ct);
            if (result.Solved && hold.Count == 0 && Anchor(active, result, site) is { } toStage)
                result = result.Transformed(toStage, anchorMetric);
        }
        result = OnlyWhatStands(result);
        if (!result.Solved)
            throw new InvalidOperationException("the views could not be solved together — " + string.Join("; ", failed.Select(f => f.Words).Append(result.Words)));
        result = result with { LeftOut = [.. result.LeftOut, .. failed] };
        ImmutableArray<ViewInfluence> influence = result.Views.Length >= 2
            ? [.. MultiViewCalibration.Influence(input, result, null, ct).Where(i => double.IsFinite(i.RmsWithoutPx))] : [];
        var depth = new List<ProjectorDepthMap>();
        var coverage = new List<CoverageMap>();
        foreach (var p in result.Projectors)
        {
            ct.ThrowIfCancellationRequested();
            var seen = result.Views.Where(v => inverses.ContainsKey((v.Id, p.Id)))
                .Select(v => new DepthView(v.Id, result.CameraOf(v.Id), inverses[(v.Id, p.Id)])).ToList();
            if (seen.Count == 0)
                continue;
            var stride = Math.Max(2, (int)Math.Ceiling(p.Intrinsics.Width / 512.0));
            depth.Add(ProjectorDepth.Build(p, seen, new DepthOptions { Stride = stride }, ct));
            coverage.Add(CoverageMap.Build(p.Id, [.. seen.Select(s => s.Inverse.Map)]));
        }
        var merged = ScanMerge.Merge(depth);
        var regions = ProjectorRegions.Build(depth);
        var outcome = new MultiViewOutcome(result, [.. hold.Order(StringComparer.Ordinal)], depth, coverage, merged, regions, influence);
        return (outcome, WriteBack(views, result, drop?.ViewId, site));
    }

    private static bool Stands(SolvedView v) => v.Inliers >= LeastHeld && double.IsFinite(v.RmsPx) && IsFinite(v.Pose);

    private static bool Stands(SolvedProjector p) => p.Inliers >= LeastHeld && double.IsFinite(p.RmsPx) && IsFinite(p.Intrinsics, p.Lens) && IsFinite(p.Pose);

    private static bool IsFinite(Vec3d v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);

    internal static bool IsFinite(Pose pose) => IsFinite(pose.Position) && IsFinite(pose.Rotation);

    internal static bool IsFinite(Intrinsics k, LensDistortion lens) =>
        double.IsFinite(k.Fx) && double.IsFinite(k.Fy) && double.IsFinite(k.Cx) && double.IsFinite(k.Cy)
        && double.IsFinite(lens.K1) && double.IsFinite(lens.K2) && double.IsFinite(lens.P1) && double.IsFinite(lens.P2) && double.IsFinite(lens.K3);

    /// <summary>The solve without the views that fail in it: one is taken out and the rest solved afresh, until all that are left stand. Not
    /// solved, with the reason, when none are.</summary>
    private static MultiViewResult Standing(ref MultiViewInput input, MultiViewResult result, List<ScanViewData> active, bool held, List<LeftOutView> failed,
        CancellationToken ct)
    {
        while (result.Solved && Failing(result, active, held) is { } worst)
        {
            ct.ThrowIfCancellationRequested();
            var by = result.Views.Where(v => !Stands(v)).MinBy(v => v.Inliers)!;
            var few = string.Create(Inv, $"{by.Inliers:N0} of the {by.Observations:N0} points {(by.Id == worst.Id ? "it" : by.Id)} saw fit the rest");
            failed.Add(new LeftOutView(worst.Id, $"view {worst.Id} failed: {(by.Id == worst.Id ? "only" : "with it only")} {few} — the camera moved there, read it badly, or its zoom is told far from right; scan it again"));
            if (result.Views.Length == 1)
                return result with { Views = [], Words = "no view stands" };
            input = input.WithoutView(worst.Id);
            result = MultiViewCalibration.Solve(input, null, ct);
        }
        return result;
    }

    /// <summary>The view to take out of a solve in which some view fails; null when every view stands. A solve does not say which of its
    /// views is the wrong one, so one the scan has no place of goes before one it has, and the last one that says where the scan stands on
    /// the stage goes last of all, unless a held projector says it. Of those the one that kept the fewest points, and then the newest.</summary>
    private static SolvedView? Failing(MultiViewResult result, List<ScanViewData> active, bool held)
    {
        bool Placed(SolvedView v) => active.Any(a => a.Id == v.Id && a.Pose is not null && a.Baseline > 0);
        var failing = result.Views.Where(v => !Stands(v)).ToList();
        if (failing.Count == 0)
            return null;
        var among = failing.Where(v => !Placed(v)).ToList();
        if (among.Count == 0 && !held && result.Views.Count(Placed) == 1)
            among = [.. result.Views.Where(v => !Placed(v))];
        return (among.Count > 0 ? among : failing).Reverse<SolvedView>().MinBy(v => v.Inliers);
    }

    /// <summary>The solve with nothing in it that has no number: a projector too few of whose points were kept is not solved, a track no view
    /// keeps is none, and a spread nobody worked out is 0, as a held device's is.</summary>
    private static MultiViewResult OnlyWhatStands(MultiViewResult r)
    {
        if (!r.Solved)
            return r;
        var projectors = r.Projectors.Where(Stands).ToImmutableArray();
        var lost = r.Projectors.Where(p => !Stands(p)).Select(p =>
            string.Create(Inv, $"projector {p.Id} failed: only {p.Inliers:N0} of its {p.Tracks:N0} points fit")).ToList();
        var words = string.Join("; ", lost.Prepend(r.Words));
        if (projectors.IsEmpty || !double.IsFinite(r.RmsPx))
            return r with { Projectors = [], Words = words };
        return r with
        {
            Projectors = [.. projectors.Select(p => p with { AxialSigma = double.IsFinite(p.AxialSigma) ? p.AxialSigma : 0 })],
            Rigs = [.. r.Rigs.Select(x => x with { FocalSigma = double.IsFinite(x.FocalSigma) ? x.FocalSigma : 0 })],
            Tracks = [.. r.Tracks.Where(t => t.Views > 0 && double.IsFinite(t.RmsPx) && IsFinite(t.Point) && projectors.Any(p => p.Id == t.ProjectorId))],
            Words = words,
        };
    }

    /// <summary>
    /// A kept scan as it may be read: what its file holds of a solve that failed is not solved, and no number that is none gets past here. A
    /// solve of many views in which one failed is let go whole, for the mesh was made from all of them: its views are left out with the
    /// reason, its projectors are not solved, and SCAN SOLVE solves it again.
    /// </summary>
    public static ScanOutcome Kept(ScanOutcome scan)
    {
        ArgumentNullException.ThrowIfNull(scan);
        const string Again = "SCAN SOLVE solves it again";
        var multi = scan.Multi;
        List<string> bad = [];
        if (multi is { Result: { } r })
        {
            if (r.Views.IsDefault || r.Projectors.IsDefault || r.Rigs.IsDefault || r.Tracks.IsDefault)
                r = r with { Views = [], Projectors = [], Rigs = [], Tracks = [] };
            if (r.LeftOut.IsDefault)
                r = r with { LeftOut = [] };
            bad = [.. r.Views.Where(v => !Stands(v)).Select(v => v.Id)];
            multi = bad.Count > 0 || r.Projectors.Any(p => !Stands(p)) || r.Rigs.Any(x => !IsFinite(x.Intrinsics, x.Lens)) ? null
                : multi with { Result = OnlyWhatStands(r), Influence = [.. multi.Influence.Where(i => double.IsFinite(i.RmsWithPx) && double.IsFinite(i.RmsWithoutPx))] };
            multi = multi is { Result.Solved: true } ? multi : null;
        }
        var let = scan.Multi is not null && multi is null;
        ScanViewData View(ScanViewData v)
        {
            var gone = v.State == "done" && (bad.Contains(v.Id) || !double.IsFinite(v.RmsPx));
            // Whatever became of the view since, an error that is no number was none, and the points it was of fit nothing.
            var none = gone || !double.IsFinite(v.RmsPx);
            return v with
            {
                RmsPx = none ? 0 : v.RmsPx,
                Tracks = none ? 0 : v.Tracks,
                // Where a view that failed was put is no place to solve from again; where the scan's first stood is what the stage was put by.
                Baseline = double.IsFinite(v.Baseline) && (!gone || v.Id == scan.Captured[0].Id) ? v.Baseline : 0,
                Pose = v.Pose is { } at && IsFinite(at) ? at : null,
                State = gone ? "left out" : v.State,
                Words = gone ? $"view {v.Id} failed when the scan was solved: none, or next to none, of its points fit the rest — {Again}" : v.Words,
                Latencies = v.Latencies.IsDefaultOrEmpty ? [] : [.. v.Latencies.Where(l => double.IsFinite(l.Latency.LatencyMs))],
            };
        }
        var s = scan.Solution;
        var camera = IsFinite(s.Camera.Intrinsics, s.Camera.Lens) && IsFinite(s.Camera.Pose);
        ScannedProjector Lit(ScannedProjector p)
        {
            var numbers = IsFinite(p.Intrinsics, p.Lens) && IsFinite(p.Pose);
            if (camera && numbers && double.IsFinite(p.RmsPx) && !(let && p.Solved))
                return p;
            return p with
            {
                Solved = false,
                RmsPx = 0,
                Doubt = null,
                Intrinsics = numbers ? p.Intrinsics : Intrinsics.FromThrowRatio(1920, 1080, 1.5),
                Lens = numbers ? p.Lens : LensDistortion.None,
                Pose = numbers ? p.Pose : Pose.Identity,
                Words = p.Solved ? $"not solved: the scan holds a solve that failed — {Again}" : p.Words,
            };
        }
        return scan with
        {
            Multi = multi,
            Captured = scan.Captured.IsDefaultOrEmpty ? scan.Captured : [.. scan.Captured.Select(View)],
            Regions = let ? [] : scan.Regions,
            Solution = s with
            {
                Camera = camera ? s.Camera : s.Camera with { Intrinsics = Intrinsics.FromFieldOfView(1920, 1080, 60), Lens = LensDistortion.None, Pose = Pose.Identity, Calibrated = false },
                Projectors = [.. s.Projectors.Select(Lit)],
                Planes = let ? [] : [.. s.Planes.Where(p => IsFinite(p.Normal) && IsFinite(p.Centroid) && double.IsFinite(p.RmsDistance))],
                Mesh = let ? null : s.Mesh,
                VertexCells = let ? null : s.VertexCells,
                Points = let ? 0 : s.Points,
                Scale = double.IsFinite(s.Scale) ? s.Scale : 1,
                Words = let ? $"not solved: a view or a projector failed when its views were solved together — {Again}" : s.Words,
            },
        };
    }

    /// <summary>The stage move from the site frame a view was placed in to the stage's now; null when there is none to make (either
    /// frame unset — the first origin moves nothing — or the same frame).</summary>
    public static StageMove? MoveSince(SiteFrame? then, SiteFrame now)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (then is not { IsSet: true } || !now.IsSet
            || (then.Origin == now.Origin && then.RotationDeg.Equals(now.RotationDeg) && then.GridScale.Equals(now.GridScale)))
            return null;
        return StageMove.Between(then, now);
    }

    /// <summary>True when a view the scan solves from was placed in a site frame the stage has moved from since (SITE ORIGIN): solving
    /// again carries the scan into the stage's frame now.</summary>
    public static bool FrameMoved(IReadOnlyList<ScanViewData> views, Project project)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(project);
        return views.Any(v => v.Solvable && MoveSince(v.Site, project.Stage.Site) is not null);
    }

    /// <summary>What a re-solve that carried its views into the stage's frame now says.</summary>
    public const string CarriedWords = "its views were carried into the site frame SITE ORIGIN set since they were taken";

    /// <summary>What a solve says of the views whose decodes did not read back from the scan's folder (they took no part); null when
    /// every view read.</summary>
    public static string? UnreadWords(IReadOnlyList<ScanViewData> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        var unread = views.Where(v => v.State == "unreadable").Select(v => v.Id).ToList();
        return unread.Count == 0 ? null : $"{string.Join(", ", unread)} did not read from the scan's folder and took no part (SCAN VIEWS says why)";
    }

    /// <summary>The scan's camera latencies: each projector's from the newest view still in the scan that measured it.</summary>
    public static IReadOnlyList<(string ProjectorId, LatencyEstimate Latency)> Latencies(IReadOnlyList<ScanViewData> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        var newest = new Dictionary<string, LatencyEstimate>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var v in views.Where(v => v.State != "dropped"))
        {
            foreach (var l in v.Latencies)
            {
                if (!newest.ContainsKey(l.ProjectorId))
                    order.Add(l.ProjectorId);
                newest[l.ProjectorId] = l.Latency;
            }
        }
        return [.. order.Select(id => (id, newest[id]))];
    }

    /// <summary>The solve's input from a scan's views: the projectors every view decoded that the project still has (prior optics at
    /// the decoded raster, lens, locks, stage pose, held or not), one rig per camera (its prior from the first view that used it),
    /// each view's dense pairs to start from, and the tracks; with each (view, projector) decode inverted.</summary>
    public static (MultiViewInput Input, Dictionary<(string View, string Projector), InverseCorrespondence> Inverses) Input(
        IReadOnlyList<ScanViewData> views, Project project, IReadOnlyCollection<string> hold)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(hold);
        var rasters = new Dictionary<string, (int W, int H)>(StringComparer.Ordinal);
        foreach (var v in views)
        {
            foreach (var pj in v.ProjectorIds)
            {
                if (v.Maps.TryGetValue(pj, out var map) && !rasters.ContainsKey(pj))
                    rasters[pj] = (map.ProjectorWidth, map.ProjectorHeight);
            }
        }
        var projectors = ImmutableArray.CreateBuilder<MultiViewProjector>();
        foreach (var (id, raster) in rasters.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (project.FindProjector(id) is not { } pj)
                continue;
            var prior = pj.Intrinsics.Width == raster.W && pj.Intrinsics.Height == raster.H ? pj.Intrinsics : pj.Intrinsics.Scaled(raster.W, raster.H);
            projectors.Add(new MultiViewProjector(id, prior, pj.Lens, pj.Locks) { Stage = pj.Pose, Held = hold.Contains(id, StringComparer.Ordinal) });
        }
        var usable = projectors.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var rigs = new Dictionary<string, MultiViewRig>(StringComparer.Ordinal);
        var inverses = new Dictionary<(string, string), InverseCorrespondence>();
        var mvViews = ImmutableArray.CreateBuilder<MultiViewView>();
        var decodes = new List<ViewDecode>();
        foreach (var v in views)
        {
            if (!rigs.ContainsKey(v.CameraId))
                rigs[v.CameraId] = new MultiViewRig(v.CameraId, v.Prior, v.Lens, v.Calibrated);
            var pairs = ImmutableDictionary.CreateBuilder<string, IReadOnlyList<CameraProjectorPair>>(StringComparer.Ordinal);
            foreach (var (pj, map) in v.Maps.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (!usable.Contains(pj) || map.ProjectorWidth != rasters[pj].W || map.ProjectorHeight != rasters[pj].H)
                    continue;
                var inverse = new InverseCorrespondence(map);
                inverses[(v.Id, pj)] = inverse;
                decodes.Add(new ViewDecode(v.Id, pj, inverse));
                // About forty thousand pairs per decode start a view well; a bigger camera takes every n-th pixel.
                var stride = Math.Max(2, (int)Math.Ceiling(Math.Sqrt(Math.Max(1, map.Stats.Valid) / 40_000.0)));
                pairs[pj] = map.Pairs(minConfidence: 0.3f, stride: stride);
            }
            mvViews.Add(new MultiViewView(v.Id, v.CameraId) { Pairs = pairs.ToImmutable() });
        }
        var input = new MultiViewInput([.. rigs.Values.OrderBy(r => r.Id, StringComparer.Ordinal)], projectors.ToImmutable(), mvViews.ToImmutable(),
            TrackSet.Build(decodes));
        return (input, inverses);
    }

    /// <summary>The similarity that carries a fresh solve onto the stage: the first view of the scan the solve used that has a place
    /// from the scan's last solve keeps that place (its camera's orientation and centre) and its baseline (the mean distance to the
    /// projectors it solved). A place taken in a site frame the stage has moved from since (<paramref name="site"/> is the stage's now)
    /// is carried by that move first, as everything placed on the stage was. Null when no view has one.</summary>
    public static Similarity3? Anchor(IReadOnlyList<ScanViewData> views, MultiViewResult result, SiteFrame? site = null)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(result);
        foreach (var v in views)
        {
            if (v.Pose is not { } placed || !(v.Baseline > 0) || result.Views.FirstOrDefault(x => x.Id == v.Id) is not { } solved)
                continue;
            var stage = site is not null && MoveSince(v.Site, site) is { } move ? move.Apply(placed) : placed;
            var near = result.Projectors.Where(p => v.ProjectorIds.Contains(p.Id, StringComparer.Ordinal)).ToList();
            if (near.Count == 0)
                continue;
            var baseline = near.Average(p => (p.Pose.Position - solved.Pose.Position).Length);
            if (!(baseline > 0))
                continue;
            var rotation = (stage.CameraToWorld * solved.Pose.CameraToWorld.Transposed()).NearestRotation();
            var scale = v.Baseline / baseline;
            var translation = stage.Position - rotation * solved.Pose.Position * scale;
            return new Similarity3(rotation, translation, scale);
        }
        return null;
    }

    /// <summary>The views with what the solve says of each written back: its place (in the stage's site frame now) and baseline,
    /// residual and tracks, or "left out" and why; a dropped view is "dropped", and an unreadable one stays as it read.</summary>
    private static ImmutableArray<ScanViewData> WriteBack(IReadOnlyList<ScanViewData> views, MultiViewResult result, string? dropped, SiteFrame site)
    {
        var list = ImmutableArray.CreateBuilder<ScanViewData>();
        foreach (var v in views)
        {
            if (v.Id == dropped)
            {
                list.Add(v with { State = "dropped", Words = "dropped by SCAN DROP" });
                continue;
            }
            if (result.Views.FirstOrDefault(x => x.Id == v.Id) is { } s)
            {
                var near = result.Projectors.Where(p => v.ProjectorIds.Contains(p.Id, StringComparer.Ordinal)).ToList();
                var baseline = near.Count > 0 ? near.Average(p => (p.Pose.Position - s.Pose.Position).Length) : 0;
                list.Add(v with { Pose = s.Pose, Baseline = baseline, RmsPx = Math.Round(s.RmsPx, 4), Tracks = s.Observations, State = "done", Words = "", Site = site });
                continue;
            }
            if (!v.Solvable)
            {
                list.Add(v);
                continue;
            }
            var why = result.LeftOut.FirstOrDefault(l => l.ViewId == v.Id)?.Words ?? "the solve did not use it";
            list.Add(v with { State = "left out", Words = why, RmsPx = 0, Tracks = 0 });
        }
        return list.ToImmutable();
    }

    /// <summary>The solution SCAN APPLY reads: the anchor view's camera (the rig's solved optics at that view), every projector of
    /// the scan (solved at the model's raster, or not and why), the merged mesh, the planar regions as plane suggestions.</summary>
    public static ScanSolution ToSolution(MultiViewOutcome outcome, IReadOnlyList<ScanViewData> views, Project project, bool metric)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(project);
        var r = outcome.Result;
        var root = r.Views[0];
        var rig = r.Rig(root.RigId);
        var rootView = views.First(v => v.Id == root.Id);
        var camera = new ScanCameraView(rig.Id, rootView.CameraName, rig.Intrinsics, rig.Lens, root.Pose, rootView.Calibrated);
        var projectorIds = views.Where(v => v.Solvable).SelectMany(v => v.ProjectorIds).Distinct(StringComparer.Ordinal).ToList();
        var scanned = new List<ScannedProjector>();
        foreach (var id in projectorIds)
        {
            var model = project.FindProjector(id);
            var name = model?.Name ?? id;
            if (model is null || r.Projectors.FirstOrDefault(p => p.Id == id) is not { } solved)
            {
                scanned.Add(new ScannedProjector(id, name, false, model?.Intrinsics ?? Intrinsics.FromThrowRatio(1920, 1080, 1.5), model?.Lens ?? LensDistortion.None,
                    model?.Pose ?? Pose.Identity, 0, 0, 0, 0, model is null ? "no longer in the project" : "no view placed it with another — " + r.Words));
                continue;
            }
            var k = solved.Intrinsics.Width == model.Intrinsics.Width && solved.Intrinsics.Height == model.Intrinsics.Height
                ? solved.Intrinsics : solved.Intrinsics.Scaled(model.Intrinsics.Width, model.Intrinsics.Height);
            var decoded = DecodedShare(views, id);
            scanned.Add(new ScannedProjector(id, name, true, k, solved.Lens, solved.Pose, solved.RmsPx, solved.Tracks, solved.Inliers,
                (int)Math.Round(decoded * 100), string.Create(Inv,
                    $"{(solved.Held ? "held at its stage pose" : "solved")} from {r.Views.Count(v => v.RmsByProjector.ContainsKey(id))} view(s): {solved.RmsPx:0.00} px over {solved.Inliers:N0} of {solved.Tracks:N0} tracks")));
        }
        var planes = Planes(outcome);
        var points = outcome.Depth.Sum(d => d.Valid);
        return new ScanSolution(camera, scanned, null, outcome.Merged.Mesh, points, planes, 1, metric, "multi-view", Words(outcome, views))
        {
            VertexCells = outcome.Merged.VertexCells,
        };
    }

    /// <summary>The share of the scanned raster the views decoded, averaged over the views that saw the projector (0–1).</summary>
    public static double DecodedShare(IReadOnlyList<ScanViewData> views, string projectorId)
    {
        ArgumentNullException.ThrowIfNull(views);
        var shares = views.Where(v => v.State == "done" && v.Maps.ContainsKey(projectorId)).Select(v => v.Maps[projectorId].Stats.DecodedFraction).ToList();
        return shares.Count > 0 ? shares.Average() : 0;
    }

    /// <summary>Whether a view something moved in can go: every projector it saw is seen by another of the solve's views, one in which nothing
    /// moved. Without it a projector would be left with no view, or with none to be trusted: such a view is scanned again.</summary>
    /// <param name="solved">The views the solve was made from.</param>
    public static bool CanGo(ScanViewData moved, IReadOnlyCollection<ScanViewData> solved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(solved);
        return moved.ProjectorIds.All(id => solved.Any(v => v.Id != moved.Id && v.Moved is null && v.ProjectorIds.Contains(id, StringComparer.Ordinal)));
    }

    /// <summary>What nobody could judge of a solve's views: each view's own, and, where a projector was seen from more than one, whether it
    /// stood still from one to the next. The views are solved as if it had, and take up the difference if it had not.</summary>
    private static IEnumerable<string> Unjudged(IReadOnlyCollection<ScanViewData> solved)
    {
        foreach (var v in solved)
        {
            if (ViewStillness.Unjudged(v.Stillness) is { Length: > 0 } words)
                yield return $"in view {v.Id} {words}";
        }
        if (solved.SelectMany(v => v.ProjectorIds).GroupBy(id => id, StringComparer.Ordinal).Any(seen => seen.Count() > 1))
            yield return "whether a projector moved between the views was not checked";
    }

    /// <summary>The solve in words: views, residual, coverage per projector, what was left out, the views something moved in and what nobody
    /// could judge of the others, the view to drop.</summary>
    public static string Words(MultiViewOutcome outcome, IReadOnlyList<ScanViewData> views)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(views);
        var r = outcome.Result;
        var parts = new List<string>
        {
            string.Create(Inv, $"{r.Views.Length} view{(r.Views.Length == 1 ? "" : "s")} solved together: {r.RmsPx:0.00} px RMS over {r.Tracks.Length:N0} tracks"),
        };
        if (outcome.Coverage.Count > 0)
            parts.Add("seen " + string.Join(", ", outcome.Coverage.Select(c => string.Create(Inv, $"{c.ProjectorId} {c.Seen * 100:0} % ({c.Twice * 100:0} % twice)"))));
        if (!outcome.Held.IsDefaultOrEmpty)
            parts.Add("held at their stage poses: " + string.Join(", ", outcome.Held));
        if (!r.LeftOut.IsDefaultOrEmpty)
            parts.Add(string.Join("; ", r.LeftOut.Select(l => l.Words)));
        List<ScanViewData> solved = [.. views.Where(v => outcome.ViewIds.Contains(v.Id))];
        foreach (var v in solved.Where(v => v.Moved is not null))
            parts.Add($"in view {v.Id} {v.Moved!.Words}{(r.Views.Length < 2 ? "" : CanGo(v, solved) ? " — SCAN DROP it" : " — scan that view again")}");
        if (string.Join("; ", Unjudged(solved)) is { Length: > 0 } unjudged)
            parts.Add(ScanStillness.Told(unjudged));
        if (outcome.Disagreeing is { } bad)
            parts.Add($"view {bad} disagrees with the others — SCAN DROP it");
        return string.Join(". ", parts) + ".";
    }

    /// <summary>A planar region as a plane suggestion: its normal, centroid and the merged mesh's triangles on it.</summary>
    private static List<PlaneSuggestion> Planes(MultiViewOutcome outcome)
    {
        var planes = new List<PlaneSuggestion>();
        foreach (var region in outcome.Regions.Where(r => r.Planar && Cells(r) >= MinRegionCells))
        {
            var faces = Faces(outcome, region, null);
            if (faces.Length == 0)
                continue;
            var kind = Kind(region.Normal);
            planes.Add(new PlaneSuggestion(char.ToUpperInvariant(kind[0]) + kind[1..] + " " + region.Id, kind, region.Normal, region.Centroid, Cells(region),
                region.RmsDistance, faces));
        }
        return planes;
    }

    /// <summary>The region's depth cells over every projector.</summary>
    public static int Cells(MultiProjectorRegion region)
    {
        ArgumentNullException.ThrowIfNull(region);
        return region.Parts.Sum(p => p.Cells.Length);
    }

    /// <summary>What a plane is by its normal in a +Y-up world: floor, ceiling, wall, or slope.</summary>
    public static string Kind(Vec3d normal)
    {
        var up = Math.Abs(normal.Normalized().Y);
        return up > 0.9 ? (normal.Y > 0 ? "floor" : "ceiling") : up < 0.3 ? "wall" : "slope";
    }

    /// <summary>The merged mesh's triangles on a region: those whose three vertices came from the region's cells. With
    /// <paramref name="on"/>, only what that projector lights of it: the triangles whose centre that projector sees on a cell of its
    /// own part of the region (from its own grid or another projector's, whichever the merge kept there).</summary>
    public static int[] Faces(MultiViewOutcome outcome, MultiProjectorRegion region, string? on)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(region);
        var merged = outcome.Merged;
        var mesh = merged.Mesh;
        var cellsByProjector = region.Parts.ToDictionary(p => p.ProjectorId, p => p.Cells.ToHashSet(), StringComparer.Ordinal);
        bool InRegion(int vertex)
        {
            var pj = merged.ProjectorIds[merged.VertexProjector[vertex]];
            return cellsByProjector.TryGetValue(pj, out var cells) && cells.Contains(merged.VertexCells[vertex]);
        }
        ProjectorDepthMap? onMap = null;
        HashSet<int>? onCells = null;
        DeviceView? onDevice = null;
        if (on is not null)
        {
            onMap = outcome.DepthOf(on);
            onCells = cellsByProjector.GetValueOrDefault(on);
            onDevice = outcome.Result.Projectors.FirstOrDefault(p => p.Id == on)?.View;
            if (onMap is null || onCells is null || onDevice is null)
                return [];
        }
        var faces = new List<int>();
        for (var t = 0; t < mesh.TriangleCount; t++)
        {
            var (a, b, c) = mesh.Triangle(t);
            if (!InRegion(a) || !InRegion(b) || !InRegion(c))
                continue;
            if (onMap is not null && !LitBy(onMap, onCells!, onDevice!, (mesh.Position(a) + mesh.Position(b) + mesh.Position(c)) / 3))
                continue;
            faces.Add(t);
        }
        return [.. faces];
    }

    /// <summary>Whether a projector lights a point on its part of a region: the point projects into its raster onto a cell of the part
    /// whose own depth agrees (within 3 σ, or 2 % of the depth), so a surface behind the lit one is not counted.</summary>
    private static bool LitBy(ProjectorDepthMap map, HashSet<int> cells, DeviceView device, Vec3d point)
    {
        if (device.Project(point) is not { } q)
            return false;
        var i = (int)Math.Floor(q.X / map.Stride);
        var j = (int)Math.Floor(q.Y / map.Stride);
        if (i < 0 || j < 0 || i >= map.Width || j >= map.Height)
            return false;
        var cell = j * map.Width + i;
        if (!cells.Contains(cell) || !PointCloud.IsValid(map.Cloud.Points[cell]))
            return false;
        var there = (map.Cloud.Points[cell] - map.Origin).Length;
        var here = (point - map.Origin).Length;
        var tolerance = Math.Max(3 * (float.IsFinite(map.Sigma[cell]) ? map.Sigma[cell] : 0), 0.02 * there);
        return Math.Abs(there - here) <= tolerance;
    }

    /// <summary>The region at a point of a projector's smart scan (0–1 across and down its raster): the region whose part on that
    /// projector holds the depth cell there; null where it lights nothing the regions hold.</summary>
    public static MultiProjectorRegion? RegionAt(MultiViewOutcome outcome, string projectorId, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.DepthOf(projectorId) is not { } map)
            return null;
        var k = outcome.Result.Projectors.First(p => p.Id == projectorId).Intrinsics;
        var i = Math.Clamp((int)Math.Floor(x * k.Width / map.Stride), 0, map.Width - 1);
        var j = Math.Clamp((int)Math.Floor(y * k.Height / map.Stride), 0, map.Height - 1);
        var cell = j * map.Width + i;
        return outcome.Regions.FirstOrDefault(r => r.On(projectorId) is { } part && Array.BinarySearch(part.Cells, cell) >= 0);
    }

    /// <summary>The regions worth offering, as STATE shows them: each placed on the smart scan of its first projector (0–1, the 2nd to
    /// the 98th percentile of its cells each way), named from its own geometry (floor, wall, box face, curved surface…), with every
    /// projector that lights it.</summary>
    public static IReadOnlyList<ScanRegion> Regions(MultiViewOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var named = Proposals(outcome);
        var list = new List<ScanRegion>();
        foreach (var region in outcome.Regions.Where(r => Cells(r) >= MinRegionCells))
        {
            var part = region.Parts.MaxBy(p => p.Cells.Length)!;
            if (outcome.DepthOf(part.ProjectorId) is not { } map)
                continue;
            var xs = part.Cells.Select(c => (c % map.Width + 0.5) / map.Width).Order().ToList();
            var ys = part.Cells.Select(c => (c / map.Width + 0.5) / map.Height).Order().ToList();
            double At(List<double> v, double f) => v[(int)Math.Clamp(Math.Round(f * (v.Count - 1)), 0, v.Count - 1)];
            var (x0, x1, y0, y1) = (At(xs, 0.02), At(xs, 0.98), At(ys, 0.02), At(ys, 0.98));
            var proposal = named.GetValueOrDefault(region.Id);
            var label = proposal?.Name is { Length: > 0 } n ? n : region.Planar ? Kind(region.Normal) : "curved surface";
            var tags = proposal?.Tags ?? [region.Planar ? "plane" : "curved"];
            var mask = Mask(map, part.Cells, label);
            list.Add(new ScanRegion(region.Id, label, tags, Math.Round(x0, 4), Math.Round(y0, 4), Math.Round(Math.Max(x1 - x0, 1e-4), 4),
                Math.Round(Math.Max(y1 - y0, 1e-4), 4), Math.Round(Math.Clamp(proposal?.Confidence ?? 0.5, 0, 1), 3), mask)
            {
                Projector = part.ProjectorId,
                Projectors = region.Projectors,
            });
        }
        return list;
    }

    /// <summary>Each region named and judged from its largest part's own cloud (the projector's depth grid): the same judgement a
    /// single-view scan's regions get.</summary>
    public static Dictionary<string, SurfaceProposal> Proposals(MultiViewOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var named = new Dictionary<string, SurfaceProposal>(StringComparer.Ordinal);
        var regions = outcome.Regions.Where(r => Cells(r) >= MinRegionCells).ToList();
        foreach (var group in regions.GroupBy(r => r.Parts.MaxBy(p => p.Cells.Length)!.ProjectorId))
        {
            if (outcome.DepthOf(group.Key) is not { } map)
                continue;
            var list = group.ToList();
            var masks = list.Select(r => Mask(map, r.On(group.Key)!.Cells, "")).ToList();
            var proposals = SurfaceSuggestion.Propose(masks, map.Cloud);
            foreach (var p in proposals)
            {
                var at = masks.IndexOf(p.Mask);
                if (at >= 0)
                    named[list[at].Id] = p;
            }
        }
        return named;
    }

    private static SegmentationMask Mask(ProjectorDepthMap map, int[] cells, string label)
    {
        var coverage = new byte[map.Width * map.Height];
        foreach (var c in cells)
            coverage[c] = 255;
        return new SegmentationMask(map.Width, map.Height, coverage, 1, label);
    }
}
