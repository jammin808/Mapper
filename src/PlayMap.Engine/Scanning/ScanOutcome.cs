using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Scan;
using PlayMap.Core.Vision;
using PlayMap.Core.Storage;

namespace PlayMap.Engine.Scanning;

/// <summary>Where a simulated device really was (the scan simulator's truth), so a demo scan can say how close its
/// solve came. "camera" for the camera.</summary>
public sealed record SimulatedDevice(string Id, Intrinsics Intrinsics, Pose Pose);

/// <summary>A finished scan as the node keeps it until it is applied: the solve (camera, projectors, cloud, mesh,
/// plane suggestions), each projector's smart scan, and — for a simulated scan — the truth it was made from.
/// The project keeps only the <see cref="ScanRecord"/>; the rest is in memory and in the scan's folder.</summary>
public sealed record ScanOutcome(
    string Id,
    string Name,
    string CameraId,
    bool Simulated,
    string Scene,
    ScanSolution Solution,
    IReadOnlyList<(string ProjectorId, ProjectorView View)> Views,
    IReadOnlyList<SimulatedDevice> Truth)
{
    /// <summary>What click-to-surface works from (null when nothing was triangulated).</summary>
    public ScanGeometry? Geometry { get; init; }

    /// <summary>The surfaces the scan suggests, placed on the smart scan.</summary>
    public IReadOnlyList<ScanRegion> Regions { get; init; } = [];

    /// <summary>Each projector's camera latency as the flashes measured it — of a scan of many views, from the newest view that measured
    /// it (each view keeps its own in <see cref="ScanViewData.Latencies"/>); empty for a simulated scan, which has no camera, and for a
    /// camera that pairs its pictures by what they show (a phone, a folder).</summary>
    public IReadOnlyList<(string ProjectorId, LatencyEstimate Latency)> Latencies { get; init; } = [];

    /// <summary>Where the camera stood for this scan, each place a view with its decodes (wp2-multiscan); empty for a scan made
    /// before views were kept.</summary>
    public ImmutableArray<ScanViewData> Captured { get; init; } = [];

    /// <summary>The views solved together, when the scan has more than one (wp2-multiscan).</summary>
    public MultiViewOutcome? Multi { get; init; }

    /// <summary>The camera's zoom is still a guess: nobody had measured it, and no views solved together did (<see cref="ScanDoubt.ZoomMeasured"/>).</summary>
    /// <remarks>What the views measured takes a good part of a second to say, and readers ask on the control lane and in the middle of an edit.
    /// It rests on the solve alone, so it is said once of a solve and kept with it; a solve made again, or read back, is another.</remarks>
    public bool ZoomGuessed => (!Solution.Camera.Calibrated || Solution.Camera.OpticsGuessed)
        && !(Multi is { ViewIds.Length: > 1 } m && Measured.GetOrCreateValue(m.Result).Of(m.Result, Solution.Camera.Id));

    /// <summary>The scan with what its readers ask of it worked out, for whoever made it off the control lane to hand over.</summary>
    internal ScanOutcome Answered()
    {
        _ = ZoomGuessed;
        return this;
    }

    /// <summary>How many times it was worked out whether this solve measured its cameras' zooms.</summary>
    internal static int Workings(Core.Scan.MultiView.MultiViewResult solved) => Measured.TryGetValue(solved, out var kept) ? kept.Workings : 0;

    private static readonly ConditionalWeakTable<Core.Scan.MultiView.MultiViewResult, ZoomsMeasured> Measured = [];

    /// <summary>Which cameras' zooms one solve measured, each worked out once however many ask at the same time.</summary>
    private sealed class ZoomsMeasured
    {
        private readonly ConcurrentDictionary<string, Lazy<bool>> _byCamera = new(StringComparer.Ordinal);
        private int _workings;

        public int Workings => Volatile.Read(ref _workings);

        public bool Of(Core.Scan.MultiView.MultiViewResult solved, string cameraId) => _byCamera.GetOrAdd(cameraId, id => new Lazy<bool>(() =>
        {
            Interlocked.Increment(ref _workings);
            return ScanDoubt.ZoomMeasured(solved, id);
        })).Value;
    }

    /// <summary>Why a projector's answer is in doubt, as everybody who reads the scan hears it: what moved in the views it was solved from, and
    /// what its solve was judged to be, or, where nothing judged it, that it rests on a guessed zoom. Null when nobody has anything to say.</summary>
    public IReadOnlyList<ScanDoubtReason>? DoubtOf(ScannedProjector projector)
    {
        ArgumentNullException.ThrowIfNull(projector);
        var judged = projector.Doubt ?? (projector.Solved && ZoomGuessed ? [ScanDoubt.CameraGuessed] : null);
        if (!projector.Solved)
            return judged;
        var views = ViewsOf(projector.ProjectorId);
        // A scan of one place, and one read back, holds what moved in it already.
        var knocked = views.OrderByDescending(v => v.Moved?.ProjectorPx ?? 0)
            .Select(v => ViewStillness.DoubtOf(projector.ProjectorId, v.Stillness, Multi is { ViewIds.Length: > 1 } ? $"in view {v.Id} " : ""))
            .OfType<ScanDoubtReason>().DistinctBy(r => r.Reason).Where(r => judged?.Any(j => j.Reason == r.Reason) != true).ToList();
        return knocked.Count > 0 ? [.. knocked, .. judged ?? []] : judged;
    }

    /// <summary>The views the scan was solved from.</summary>
    private List<ScanViewData> SolvedViews => Captured.IsDefault ? [] : [.. Captured.Where(v => v.State == "done" && Multi?.ViewIds.Contains(v.Id) != false)];

    /// <summary>The views a projector was solved from.</summary>
    private List<ScanViewData> ViewsOf(string projectorId) => [.. SolvedViews.Where(v => v.ProjectorIds.Contains(projectorId, StringComparer.Ordinal))];

    /// <summary>The view of a projector's to drop: the one something moved furthest in of those that can go (<see cref="MultiViewScan.CanGo"/>),
    /// or else the one that disagrees with the rest; "" when there is none.</summary>
    private (string View, bool Moved) DropOf(string projectorId)
    {
        var solved = SolvedViews;
        if (ViewsOf(projectorId).Where(v => v.Moved is not null && MultiViewScan.CanGo(v, solved)).MaxBy(v => v.Moved!.ProjectorPx) is { } moved)
            return (moved.Id, true);
        // Only the projectors the disagreeing view saw are owed its drop.
        return Multi?.Disagreeing is { } bad && Captured.Any(v => v.Id == bad && v.ProjectorIds.Contains(projectorId, StringComparer.Ordinal)) ? (bad, false) : ("", false);
    }

    /// <summary>The worst solved projector's reprojection RMS (pixels), 0 when none solved. A number, whatever the scan holds.</summary>
    public double WorstResidualPx => Solution.Projectors.Where(p => p.Solved && double.IsFinite(p.RmsPx)).Select(p => p.RmsPx).DefaultIfEmpty(0).Max();

    /// <summary>What the calibration ledger scores a solved projector of this scan by (wp2-wall): its dense fit over its inlier
    /// pairs, the share of its picture the decode judged good (the quality report's 0–100), and one camera view; null when the
    /// scan did not solve that projector.</summary>
    /// <remarks>A multi-view scan scores by its joint solve (wp2-multiscan): the projector's dense fit over its tracks, the share its
    /// views decoded, the views that saw it, and the view something moved in, or that disagrees with the rest, when there is one (its fix drops
    /// it).</remarks>
    public Core.Calibration.Scoring.ScanScoreInputs? ScoreInputs(string projectorId) =>
        Solution.Projectors.FirstOrDefault(p => p.Solved && string.Equals(p.ProjectorId, projectorId, StringComparison.Ordinal)) is { } x
            ? new Core.Calibration.Scoring.ScanScoreInputs(projectorId, x.RmsPx, x.Inliers, Math.Clamp(x.Quality / 100.0, 0, 1),
                Multi is { } m ? Math.Max(1, m.Result.Views.Count(v => v.RmsByProjector.ContainsKey(projectorId))) : 1)
            {
                CameraId = CameraId,
                ScanId = Id,
                Doubt = DoubtOf(x) ?? [],
                DropView = DropOf(projectorId).View,
                DropMoved = DropOf(projectorId).Moved,
            }
            : null;
}

/// <summary>The stage's model a bridged scan registers into: every visible surface on an imported mesh, through its placement
/// (<see cref="Core.Mapping.StageScene"/>, world coordinates) — never a mesh file's raw coordinates, so a surface moved on the stage
/// bridges where it stands. Null when no such surface's mesh loads from the project folder.</summary>
public static class BridgeModel
{
    public static MeshRaycaster? Of(Project project, string folder)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(folder);
        var imported = project.Stage.Meshes.Where(m => m.Path.Length > 0 && m.Origin == MeshOrigin.Imported).ToDictionary(m => m.Id, StringComparer.Ordinal);
        var loaded = new Dictionary<string, MeshData?>(StringComparer.Ordinal);
        MeshData? Mesh(string id)
        {
            if (loaded.TryGetValue(id, out var have))
                return have;
            MeshData? mesh = null;
            if (imported.TryGetValue(id, out var asset))
            {
                try
                {
                    mesh = MeshIO.Load(Path.Combine(folder, asset.Path)).Mesh;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or NotSupportedException or InvalidDataException)
                {
                    // A model that does not load is not bridged into; the scan self-calibrates when none does.
                    mesh = null;
                }
            }
            loaded[id] = mesh;
            return mesh;
        }
        var surfaces = project.Stage.Surfaces.Where(s => s.Pixel is null && imported.ContainsKey(s.MeshId)).ToList();
        if (surfaces.Count == 0)
            return null;
        var scene = Core.Mapping.StageScene.Build(project.Stage with { Surfaces = [.. surfaces] }, Mesh);
        return scene.World.TriangleCount > 0 ? scene.Raycaster : null;
    }
}

/// <summary>A scan's folder beside the project ("scans/&lt;id&gt;"): scan.json (the solve without its geometry),
/// mesh.ply and points.ply (binary PLY; UVs top-left with v down inside PlayMap, flipped at the file as MeshIO
/// does), one smart-&lt;projector&gt;.pgm per projector, and what click-to-surface needs on the camera's grid —
/// grid.bin (the organised points), cells.bin (each mesh vertex's cell) and camera.ppm (the camera's picture).
/// Reading it back gives everything SCAN APPLY and SCAN SURFACE need after a restart.</summary>
public static class ScanArchive
{
    public const string Folder = "scans";

    private sealed record ArchiveFile(
        int Version,
        string Id,
        string Name,
        string CameraId,
        bool Simulated,
        string Scene,
        ScanCameraView Camera,
        IReadOnlyList<ScannedProjector> Projectors,
        IReadOnlyList<PlaneSuggestion> Planes,
        int Points,
        double Scale,
        bool Metric,
        string Method,
        string Words,
        IReadOnlyList<SimulatedDevice> Truth);

    /// <summary>The scan's folder relative to the project ("scans/sc1a2b3c4d").</summary>
    public static string DataPath(string scanId) => Folder + "/" + scanId;

    /// <summary>Writes the scan's folder under <paramref name="projectFolder"/>; answers its path relative to the
    /// project.</summary>
    public static string Save(string projectFolder, ScanOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(projectFolder);
        ArgumentNullException.ThrowIfNull(outcome);
        var relative = DataPath(outcome.Id);
        var folder = Path.Combine(projectFolder, Folder, outcome.Id);
        Directory.CreateDirectory(folder);
        var s = outcome.Solution;
        var file = new ArchiveFile(1, outcome.Id, outcome.Name, outcome.CameraId, outcome.Simulated, outcome.Scene, s.Camera,
            [.. s.Projectors.Select(p => p with { Doubt = outcome.DoubtOf(p) })], s.Planes,
            s.Points, s.Scale, s.Metric, s.Method, s.Words, outcome.Truth);
        WriteAtomically(Path.Combine(folder, "scan.json"), stream => JsonSerializer.Serialize(stream, file, ProjectJson.Options));
        if (s.Mesh is { } mesh)
            WriteAtomically(Path.Combine(folder, "mesh.ply"), stream => MeshIO.WritePly(stream, mesh));
        if (s.Cloud is { } cloud)
            WriteAtomically(Path.Combine(folder, "points.ply"), stream => MeshIO.WritePly(stream, cloud));
        else
            File.Delete(Path.Combine(folder, "points.ply"));
        foreach (var (projectorId, view) in outcome.Views)
            WriteAtomically(Path.Combine(folder, "smart-" + projectorId + ".pgm"), stream => WritePgm(stream, view.Width, view.Height, view.SmartScan));
        if (outcome.Geometry is { } g)
        {
            WriteAtomically(Path.Combine(folder, "grid.bin"), stream => WriteGrid(stream, g.Cloud));
            WriteAtomically(Path.Combine(folder, "cells.bin"), stream => WriteInts(stream, g.VertexCells));
            WriteAtomically(Path.Combine(folder, "camera.ppm"), stream => WritePpm(stream, g.Image));
        }
        else
        {
            // What click-to-surface read from an earlier single-view solve belongs to that solve only.
            foreach (var stale in new[] { "grid.bin", "cells.bin", "camera.ppm" })
                File.Delete(Path.Combine(folder, stale));
        }
        ScanViewArchive.Save(folder, outcome);
        return relative;
    }

    /// <summary>A scan read back from its folder (no smart scans: the mesh is what applying needs), its regions made again from its
    /// geometry and its views and multi-view solve read back; null when the folder or its scan.json is missing or unreadable.</summary>
    public static ScanOutcome? Load(string projectFolder, string dataPath)
    {
        if (string.IsNullOrEmpty(projectFolder) || string.IsNullOrEmpty(dataPath))
            return null;
        var folder = Path.Combine(projectFolder, dataPath);
        var json = Path.Combine(folder, "scan.json");
        if (!File.Exists(json))
            return null;
        try
        {
            ArchiveFile? file;
            using (var stream = DurableFile.OpenRead(json))
                file = JsonSerializer.Deserialize<ArchiveFile>(stream, ProjectJson.Options);
            if (file is null)
                return null;
            var meshPath = Path.Combine(folder, "mesh.ply");
            var mesh = File.Exists(meshPath) ? MeshIO.Load(meshPath).Mesh : null;
            var cloud = ReadGrid(Path.Combine(folder, "grid.bin"));
            var cells = ReadInts(Path.Combine(folder, "cells.bin"));
            var image = ReadPpm(Path.Combine(folder, "camera.ppm"));
            var solution = new ScanSolution(file.Camera, [.. (file.Projectors ?? []).Select(p => p with { Doubt = ScanDoubt.Read(p.Doubt) })], cloud, mesh, file.Points, file.Planes ?? [], file.Scale, file.Metric, file.Method, file.Words)
            {
                VertexCells = cells,
            };
            // A file may hold a solve that has no numbers: what is read is what may be shown, and what is made of it is made of that.
            var outcome = MultiViewScan.Kept(new ScanOutcome(file.Id, file.Name, file.CameraId, file.Simulated, file.Scene, solution, [], file.Truth ?? []));
            var geometry = GeometryOf(outcome, image);
            // The regions are made again from the geometry (deterministic: the same ids as when the scan was made).
            var regions = geometry is null ? [] : ScanSurfaces.LitBy(ScanSurfaces.Regions(geometry), geometry, outcome.Solution);
            return MultiViewScan.Kept(ScanViewArchive.Load(folder, outcome with { Geometry = geometry, Regions = regions })).Answered();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Written beside, then moved over: a crash mid-write never leaves half a file.</summary>
    private static void WriteAtomically(string path, Action<Stream> write)
    {
        var temp = path + ".saving";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            write(stream);
        DurableFile.MoveIntoPlace(temp, path);
    }

    /// <summary>Click-to-surface's inputs from a solved scan and the camera's picture; null without a cloud, a mesh,
    /// its cells, a picture on the cloud's grid or a solved first projector.</summary>
    public static ScanGeometry? GeometryOf(ScanOutcome outcome, ImageRgb8? image)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var s = outcome.Solution;
        if (s.Cloud is not { IsOrganised: true } cloud || s.Mesh is not { } mesh || s.VertexCells is not { } cells || cells.Length != mesh.VertexCount
            || image is null || image.Width != cloud.GridWidth || image.Height != cloud.GridHeight
            || s.Projectors.FirstOrDefault(p => p.Solved) is not { } first)
            return null;
        var withNormals = cloud.HasNormals ? cloud : PointCloudOps.EstimateNormals(cloud, s.Camera.Pose.Position);
        return new ScanGeometry(withNormals, image, mesh, cells, s.Camera.View, new Core.Calibration.DeviceView(first.Intrinsics, first.Lens, first.Pose));
    }

    private static void WriteGrid(Stream stream, PointCloud cloud)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(cloud.GridWidth);
        w.Write(cloud.GridHeight);
        foreach (var p in cloud.Points)
        {
            w.Write(p.X);
            w.Write(p.Y);
            w.Write(p.Z);
        }
    }

    private static PointCloud? ReadGrid(string path)
    {
        if (!File.Exists(path))
            return null;
        using var r = new BinaryReader(DurableFile.OpenRead(path));
        var w = r.ReadInt32();
        var h = r.ReadInt32();
        if (w < 1 || h < 1 || (long)w * h * 24 + 8 != r.BaseStream.Length)
            return null;
        var points = new Core.Numerics.Vec3d[w * h];
        for (var i = 0; i < points.Length; i++)
            points[i] = new Core.Numerics.Vec3d(r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
        return new PointCloud(points, gridWidth: w, gridHeight: h);
    }

    private static void WriteInts(Stream stream, int[] values)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(values.Length);
        foreach (var v in values)
            w.Write(v);
    }

    private static int[]? ReadInts(string path)
    {
        if (!File.Exists(path))
            return null;
        using var r = new BinaryReader(DurableFile.OpenRead(path));
        var n = r.ReadInt32();
        if (n < 0 || (long)n * 4 + 4 != r.BaseStream.Length)
            return null;
        var values = new int[n];
        for (var i = 0; i < n; i++)
            values[i] = r.ReadInt32();
        return values;
    }

    /// <summary>A binary pixmap (P6): the camera's picture, as the segmenter reads it.</summary>
    private static void WritePpm(Stream stream, ImageRgb8 image)
    {
        stream.Write(Encoding.ASCII.GetBytes(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"P6\n{image.Width} {image.Height}\n255\n")));
        for (var y = 0; y < image.Height; y++)
            stream.Write(image.Row(y));
    }

    private static ImageRgb8? ReadPpm(string path)
    {
        if (!File.Exists(path))
            return null;
        var bytes = DurableFile.ReadAllBytes(path);
        var fields = new List<string>();
        var at = 0;
        while (fields.Count < 4 && at < bytes.Length)
        {
            while (at < bytes.Length && char.IsWhiteSpace((char)bytes[at]))
                at++;
            var start = at;
            while (at < bytes.Length && !char.IsWhiteSpace((char)bytes[at]))
                at++;
            fields.Add(Encoding.ASCII.GetString(bytes, start, at - start));
        }
        at++;
        if (fields.Count < 4 || fields[0] != "P6"
            || !int.TryParse(fields[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var w)
            || !int.TryParse(fields[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var h)
            || w < 1 || h < 1 || bytes.Length - at < w * h * 3)
            return null;
        var image = ImageRgb8.Create(w, h);
        bytes.AsSpan(at, w * h * 3).CopyTo(image.Data);
        return image;
    }

    /// <summary>A binary greymap (P5): the smart scan opens in any image viewer.</summary>
    private static void WritePgm(Stream stream, int width, int height, byte[] pixels)
    {
        stream.Write(Encoding.ASCII.GetBytes(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"P5\n{width} {height}\n255\n")));
        stream.Write(pixels.AsSpan(0, Math.Min(pixels.Length, width * height)));
    }
}
