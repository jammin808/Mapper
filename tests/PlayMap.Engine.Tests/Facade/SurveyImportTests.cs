using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Text;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Tests.Facade;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Site;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Facade;

/// <summary>A facade survey for the import's tests: a 40 × 20 m front sampled on a cols × rows grid (Z-up: x east, y the depth toward
/// the viewer, z up) with pilasters every 8 m (1 m proud, 0.24 m chamfers) and a 0.5 m cornice from 17 m, every crease on a grid line,
/// written as a binary PLY. The depth is piecewise linear, so the grid's triangles are the surface exactly.</summary>
internal static class SurveyFacade
{
    public static double Depth(double x, double z)
    {
        var xm = x % 8;
        var pilaster = xm < 0.24 ? xm / 0.24 : xm < 1.24 ? 1 : xm < 1.48 ? (1.48 - xm) / 0.24 : 0;
        var cornice = z < 17 ? 0 : z < 17.2 ? (z - 17) / 0.2 * 0.5 : 0.5;
        return pilaster + cornice;
    }

    public static MeshData Mesh(int cols, int rows)
    {
        var pos = new float[cols * rows * 3];
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                double x = c * 40.0 / (cols - 1), z = r * 20.0 / (rows - 1);
                var i = (r * cols + c) * 3;
                pos[i] = (float)x;
                pos[i + 1] = (float)Depth(x, z);
                pos[i + 2] = (float)z;
            }
        var idx = new uint[(cols - 1) * (rows - 1) * 6];
        var k = 0;
        for (var r = 0; r + 1 < rows; r++)
            for (var c = 0; c + 1 < cols; c++)
            {
                uint a = (uint)(r * cols + c), b = a + 1, d = a + (uint)cols, e = d + 1;
                idx[k++] = a;
                idx[k++] = b;
                idx[k++] = e;
                idx[k++] = a;
                idx[k++] = e;
                idx[k++] = d;
            }
        return new MeshData(pos, [], [], idx);
    }

    public static string WritePly(string path, int cols, int rows)
    {
        using var stream = File.Create(path);
        MeshIO.WritePly(stream, Mesh(cols, rows));
        return path;
    }
}

/// <summary>SURVEY IMPORT end to end on one engine: a 2 M-triangle PLY comes in as ≤ 300 k triangles whose deviation from the survey,
/// measured here independently (brute force one way, exact local windows the other), is within the bound the reply reports; the
/// whole import is one undo step; the lane is never held by it (its own slices, from the import's instrumentation, within 4 × 10 ms
/// here and 10 ms in the Perf twin, by the lesser of each slice's readings: proven where the thread's time is precise or the
/// stopwatch reads it, and shown, not proven, by Windows' ticks) and answers SITE throughout; the times are recorded with 4×
/// ceilings (the 15 s and 50 ms budgets are the Perf twin's). LAS, OBJ and E57 come in with their coordinate systems and stations;
/// a failure leaves the project as it was and says why; one import at a time; a stopping node starts none.</summary>
[Collection(SurveyPerfCollection.Name)]
public sealed class SurveyImportTests(ITestOutputHelper log)
{
    private const int Cols = 1001, Rows = 1001; // 2 000 000 triangles

    /// <summary>The longest the import may hold the control lane in one slice (ms).</summary>
    internal const double LaneSliceBudgetMs = 10;

    /// <summary>Every lane slice of the import held the lane for no more work than <paramref name="budgetMs"/> by the lesser of its
    /// readings (<see cref="SurveyJobView.LaneMaxBoundMs"/>: its thread time plus the step that clock moves in, or its stopwatch
    /// time); where one is over, it fails with every reading, the step, the collections' pause and what the thread's measure is.
    /// It proves the budget where the thread's time is precise (the CPU clock: both readings bound a slice's work, as they do where
    /// the thread's time is the stopwatch's) or where every slice's stopwatch time is within it. In Windows' ticks a slice the stopwatch reads over the budget passes on its ticks plus a
    /// tick, which bounds only a slice the lane thread ran in one stretch with no tick charged to an interrupt or a DPC: that is
    /// shown, not proven (<see cref="Proof"/> says which).</summary>
    internal static void AssertTheSlicesAreWithin(SurveyJobView job, double budgetMs) =>
        Assert.True(job.LaneMaxBoundMs <= budgetMs, string.Create(CultureInfo.InvariantCulture,
            $"the import's lane slices are not within {budgetMs} ms: the longest by the lesser of its readings {job.LaneMaxBoundMs:0.00} ms; the longest by the lane thread's time {job.LaneMaxMs:0.00} ms in steps of {job.LaneResolutionMs:0.######} ms; the longest by the stopwatch {job.LaneMaxWallMs:0.00} ms; the collections paused the process {job.LaneMaxPauseMs:0.00} ms in a slice at most; over {job.LaneSlices} slices ({ThreadTime.Basis})"));

    /// <summary>The import ended ready. Where it did not, the failure carries the import's own words and the test host's managed heap
    /// against the limit it runs under (what is allocated at the check, and the heap and its commit as the last collection left them),
    /// so an import refused for memory is told apart from one refused for any other reason.</summary>
    internal static void AssertReady(SurveyJobView job)
    {
        var last = GC.GetGCMemoryInfo();
        Assert.True(job.State == "ready", string.Create(CultureInfo.InvariantCulture,
            $"the import {job.Id} is {job.State}, not ready: {job.Words}; the managed heap {GC.GetTotalMemory(false) >> 20} MB allocated now, {last.HeapSizeBytes >> 20} MB and {last.TotalCommittedBytes >> 20} MB committed at its last collection, of the {last.TotalAvailableMemoryBytes >> 20} MB this process may use; the collector in {GCSettings.LatencyMode}"));
    }

    /// <summary>What a pass of <see cref="AssertTheSlicesAreWithin"/> stands on, for the log.</summary>
    internal static string Proof(SurveyJobView job, double budgetMs) =>
        ThreadTime.Clock != ThreadClock.Ticks ? "proven: each of a slice's readings bounds its work (" + ThreadTime.Basis + ")"
        : job.LaneMaxWallMs <= budgetMs ? "proven by the stopwatch: every slice's span is within the budget"
        : "shown, not proven: a slice the stopwatch reads over the budget is within it by its ticks plus a tick, which bound only a slice the lane thread ran in one stretch with no tick charged to an interrupt or a DPC";

    /// <summary>The import's lane slices by every measure, for the log.</summary>
    internal static string Slices(SurveyJobView job) => string.Create(CultureInfo.InvariantCulture,
        $"lane max slice {job.LaneMaxBoundMs:0.00} ms by the lesser of its readings; {job.LaneMaxMs:0.00} ms of the lane thread's time in steps of {job.LaneResolutionMs:0.######} ms, {job.LaneMaxWallMs:0.00} ms by the stopwatch, collections' pauses {job.LaneMaxPauseMs:0.00} ms, over {job.LaneSlices} slices ({ThreadTime.Basis})");

    internal static double ToSurvey(Vec3d stage, SiteFrame site, MeshData original, int cols, int rows)
    {
        // The stage point back on the survey's own grid (Z-up file coordinates are the grid's E, N, H here: LOCAL, scale 1).
        var g = site.ToGrid(stage);
        var dx = 40.0 / (cols - 1);
        var dz = 20.0 / (rows - 1);
        var vertical = Math.Abs(g.Y - SurveyFacade.Depth(Math.Clamp(g.X, 0, 40), Math.Clamp(g.Z, 0, 20)));
        var reach = vertical + Math.Max(dx, dz);
        int c0 = Math.Max(0, (int)((g.X - reach) / dx) - 1), c1 = Math.Min(cols - 2, (int)((g.X + reach) / dx) + 1);
        int r0 = Math.Max(0, (int)((g.Z - reach) / dz) - 1), r1 = Math.Min(rows - 2, (int)((g.Z + reach) / dz) + 1);
        var best = double.PositiveInfinity;
        for (var r = r0; r <= r1; r++)
            for (var c = c0; c <= c1; c++)
                for (var t = 0; t < 2; t++)
                {
                    var tri = ((r * (cols - 1)) + c) * 2 + t;
                    var (a, b, e) = original.Triangle(tri);
                    best = Math.Min(best, (MeshDistance.ClosestOnTriangle(g, original.Position(a), original.Position(b), original.Position(e)) - g).Length);
                }
        return best;
    }

    private static double Brute(Vec3d p, MeshData m)
    {
        var best = double.PositiveInfinity;
        for (var t = 0; t < m.TriangleCount; t++)
        {
            var (a, b, c) = m.Triangle(t);
            best = Math.Min(best, (MeshDistance.ClosestOnTriangle(p, m.Position(a), m.Position(b), m.Position(c)) - p).Length);
        }
        return best;
    }

    internal static async Task<(SurveyJobView Job, double Seconds)> ImportBig(SiteRig rig, string file)
    {
        var watch = Stopwatch.StartNew();
        var job = await rig.Import(file, "CRS LOCAL UP Z DECIMATE 300000 NAME North front");
        return (job, watch.Elapsed.TotalSeconds);
    }

    /// <summary>The longest the control lane may be held from answering a query (SITE) while an import runs (ms).</summary>
    internal const double LaneAnswerBudgetMs = 50;

    /// <summary>Whether the solvers run optimised (a Release build): a Debug build's times are held to the 4× ceiling only.</summary>
    internal static bool Optimised => typeof(MeshDecimator).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false)
        .OfType<DebuggableAttribute>().All(a => !a.IsJITOptimizerDisabled);

    /// <summary>Imports the 2 M-triangle front while the lane is asked SITE every 20 ms: the job, the import's time, the worst answer,
    /// how many were asked and the most the collections paused the process from one answer to the next (ms). An answer's time is the
    /// lane's, read on the lane (<see cref="LaneProbe.AnsweredAsync"/>): how long the lane was held while SITE waited for it and through
    /// SITE's own turn on it, never the test's own pace or continuation, nor a collection's pause the lane was all but idle through
    /// (<see cref="LaneAnswer.HeldMs"/>, which says the one hold it misses: under pauses for all of it but 40 ms). A pause stops the
    /// asking test too, so an answer meets one by chance only: the pauses are said as their own figure. Each SITE must be
    /// answered.</summary>
    internal static async Task<(SurveyJobView Job, double Seconds, LaneAnswer Worst, int Asked, double PausedMs)> ImportWhileAsking(SiteRig rig, string file)
    {
        var probe = new LaneProbe(rig.Engine.Lane);
        // The probe's first answer, before the import: it leaves the lane thread's processor time the next is read from.
        await probe.AnsweredAsync(() => rig.Ok("SITE"));
        var watch = Stopwatch.StartNew();
        var accepted = SiteRig.Json(await rig.Ok($"SURVEY IMPORT {WireGrammar.Quote(file)} CRS LOCAL UP Z DECIMATE 300000 NAME North front"));
        Assert.Equal("accepted", accepted.GetProperty("stage").GetString());
        var worst = default(LaneAnswer);
        var asked = 0;
        var pausedMs = 0.0;
        var paused = GC.GetTotalPauseDuration();
        while (!rig.Engine.WhenSurveyed.IsCompleted)
        {
            var answer = await probe.AnsweredAsync(() => rig.Ok("SITE"));
            if (answer.HeldMs > worst.HeldMs)
                worst = answer;
            asked++;
            var until = GC.GetTotalPauseDuration();
            pausedMs = Math.Max(pausedMs, (until - paused).TotalMilliseconds);
            paused = until;
            await Task.Delay(20);
        }
        await rig.Engine.WhenSurveyed;
        return (rig.Engine.SurveyJob!, watch.Elapsed.TotalSeconds, worst, asked, pausedMs);
    }

    [Fact]
    public async Task ATwoMillionTrianglePlyComesInAsOneEditWithinItsDeviationAndNeverHoldsTheLane()
    {
        await using var rig = new SiteRig();
        var file = SurveyFacade.WritePly(rig.File("north-front.ply"), Cols, Rows);
        var original = SurveyFacade.Mesh(Cols, Rows);
        Assert.Equal(2_000_000, original.TriangleCount);
        var revision = rig.Engine.Store.Current.Revision;

        var (job, seconds, answer, asked, pausedMs) = await ImportWhileAsking(rig, file);
        log.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"2 M triangles imported in {seconds:0.0} s; {Slices(job)}; {asked} lane queries, the lane held {answer} at most; collections paused the process {pausedMs:0.0} ms at most from one answer to the next; {job.Words}"));
        AssertReady(job);
        Assert.True(seconds <= 15 * 4, $"{seconds:0.0} s");
        // The lane answers SITE throughout, SITE's wait for the lane and its own turn read on the lane: held here to the 4× ceiling of
        // its 50 ms budget (the Perf twin holds an optimised build to the budget), less a collection's pause where the lane was
        // all but idle through it.
        Assert.True(asked >= 2, $"{asked}");
        Assert.True(answer.HeldMs <= 4 * LaneAnswerBudgetMs, $"the lane was held {answer}");
        Assert.Equal(2, job.LaneSlices);
        // The 10 ms slice is a budget on real work: here it is held to its 4× ceiling, beside SITE asked every 20 ms and the
        // 2 M-triangle original held in memory; the Perf twin holds it to 10 ms. On Linux and macOS the CPU clock reads a slice's
        // work to its step (1 ns on Linux), so the thread's time proves it whatever the machine's load stretched the slice's
        // stopwatch time to. On Windows a slice the stopwatch reads within 40 ms is proven; one it reads over passes where its ticks
        // plus a tick (31.25 ms for a slice read as one tick at the default 15.625 ms) are within 40 ms, which shows, not proves,
        // it: a tick read bounds a slice the lane thread ran in one stretch with no tick charged to an interrupt or a DPC, and one
        // broken into k stretches reads within k ticks of its work.
        AssertTheSlicesAreWithin(job, 4 * LaneSliceBudgetMs);
        log.WriteLine(Proof(job, 4 * LaneSliceBudgetMs));
        // One edit: the revision moved once.
        Assert.Equal(revision + 1, rig.Engine.Store.Current.Revision);

        var p = rig.Engine.Store.Project;
        var survey = Assert.Single(p.Stage.Surveys);
        Assert.Equal(job.Id, survey.Id);
        Assert.Equal(SurveyFormat.Ply, survey.Format);
        Assert.Equal(SurveyState.Ready, survey.State);
        Assert.Equal(2_000_000, survey.SourceTriangles);
        Assert.StartsWith("sha256:", survey.SourceHash, StringComparison.Ordinal);
        Assert.Equal("LOCAL", p.Stage.Site.Crs);
        Assert.Equal(new Vec3d(20, 0, 10), p.Stage.Site.Origin);
        var asset = p.FindMesh(survey.MeshId!)!;
        Assert.Equal(MeshOrigin.Imported, asset.Origin);
        Assert.True(asset.Triangles <= 300_000, $"{asset.Triangles}");
        var surface = Assert.Single(p.Stage.Surfaces);
        Assert.Equal(asset.Id, surface.MeshId);
        Assert.True(File.Exists(rig.File(survey.CloudPath)));

        // The deviation, measured here: original vertices to the result (brute force), result vertices to the survey (exact).
        var result = MeshIO.Load(rig.File(asset.Path)).Mesh!;
        Assert.Equal(asset.Triangles, result.TriangleCount);
        var site = p.Stage.Site;
        var rng = new Pcg32(2, 2);
        var worst = 0.0;
        for (var k = 0; k < 120; k++)
        {
            var v = original.Position(rng.NextInt(original.VertexCount));
            worst = Math.Max(worst, Brute(site.ToStage(v), result));
        }
        for (var k = 0; k < 2000; k++)
            worst = Math.Max(worst, ToSurvey(result.Position(rng.NextInt(result.VertexCount)), site, original, Cols, Rows));
        log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"deviation measured here {worst * 1000:0.000} mm, reported {survey.DecimationErrorM * 1000:0.000} mm"));
        Assert.True(worst <= survey.DecimationErrorM + 1e-6, $"measured {worst} m against the reported {survey.DecimationErrorM} m");
        Assert.True(survey.DecimationErrorM <= 0.005 * 2, $"{survey.DecimationErrorM}");

        // STATE shows it ready with its mesh; SURVEY LIST gives the provenance.
        var row = rig.State().GetProperty("stage").GetProperty("surveys")[0];
        Assert.Equal("ready", row.GetProperty("state").GetString());
        Assert.Equal(asset.Id, row.GetProperty("mesh").GetString());
        var listed = SiteRig.Json(await rig.Ok("SURVEY LIST")).GetProperty("surveys")[0];
        Assert.Equal(file, listed.GetProperty("path").GetString());
        Assert.Equal(survey.SourceHash, listed.GetProperty("hash").GetString());

        // One undo step takes the whole import back, site included.
        await rig.Ok("UNDO");
        var back = rig.Engine.Store.Project;
        Assert.Empty(back.Stage.Surveys);
        Assert.Empty(back.Stage.Surfaces);
        Assert.Empty(back.Stage.Meshes);
        Assert.False(back.Stage.Site.IsSet);
    }

    [Fact]
    public async Task AGeoreferencedLasComesInAsAThinnedCloudInItsOwnSystem()
    {
        await using var rig = new SiteRig();
        var rng = new Pcg32(5, 5);
        var pts = Enumerable.Range(0, 60_000).Select(_ => new Vec3d(512_300 + rng.Range(0.0, 40.0), 5_401_200 + rng.Range(0.0, 0.5), 100 + rng.Range(0.0, 20.0))).ToList();
        var wkt = "PROJCS[\"ETRS89 / UTM zone 32N\",UNIT[\"metre\",1],AUTHORITY[\"EPSG\",\"25832\"]]";
        var path = rig.File("scan.las");
        await File.WriteAllBytesAsync(path, LasTestWriter.Write(pts, null, new Vec3d(0.001, 0.001, 0.001), new Vec3d(512_000, 5_401_000, 0), wkt));
        var job = await rig.Import(path, "VOXEL 0.5");
        Assert.Equal("ready", job.State);
        var p = rig.Engine.Store.Project;
        var survey = Assert.Single(p.Stage.Surveys);
        Assert.Equal(SurveyFormat.Las, survey.Format);
        Assert.Equal("EPSG:25832", survey.Crs);
        Assert.Equal(("EPSG:25832", "ETRS89 / UTM zone 32N"), (p.Stage.Site.Crs, p.Stage.Site.CrsName));
        Assert.Equal("ETRS89 / UTM zone 32N", rig.State().GetProperty("stage").GetProperty("site").GetProperty("name").GetString());
        Assert.Equal(new Vec3d(512_320, 5_401_200, 110), p.Stage.Site.Origin);
        Assert.Equal(60_000, survey.SourcePoints);
        Assert.Null(survey.MeshId);
        Assert.Equal(0.5, survey.VoxelM);
        var cloud = MeshIO.ReadPly(File.OpenRead(rig.File(survey.CloudPath)), new GeometryReadOptions(1, true, p.Stage.Site)).Cloud!;
        Assert.InRange(cloud.Count, 1000, 60_000 / 4);
        // The thinned cloud keeps its grid coordinates exactly: back on the stage it sits where the points were.
        var (min, max) = cloud.Bounds();
        Assert.True(min.X >= -20.3 && max.X <= 20.3, $"{min} {max}");

        // A second file in another system is refused before anything starts.
        Assert.Contains("reproject", await rig.Refused($"SURVEY IMPORT {WireGrammar.Quote(path)} CRS EPSG:32632"), StringComparison.Ordinal);
    }

    /// <summary>A LAS with only a GeoKey directory (no WKT) names the site by its EPSG system too; SITE ORIGIN keeps the system and its
    /// name when it moves the site, and refuses to call the site's numbers another EPSG system's — that is a reprojection — with
    /// nothing changed.</summary>
    [Fact]
    public async Task AGeoKeyNamesTheSiteAndSiteOriginNeverRelabelsOneSystemAsAnother()
    {
        await using var rig = new SiteRig();
        var rng = new Pcg32(9, 9);
        var pts = Enumerable.Range(0, 4000).Select(_ => new Vec3d(512_300 + rng.Range(0.0, 40.0), 5_401_200 + rng.Range(0.0, 0.5), 100 + rng.Range(0.0, 20.0))).ToList();
        var path = rig.File("keys.las");
        await File.WriteAllBytesAsync(path, LasTestWriter.Write(pts, null, new Vec3d(0.001, 0.001, 0.001), new Vec3d(512_000, 5_401_000, 0), null, 32633));
        Assert.Equal("ready", (await rig.Import(path, "VOXEL 0.5")).State);
        var site = rig.State().GetProperty("stage").GetProperty("site");
        Assert.Equal(("EPSG:32633", "WGS 84 / UTM zone 33N"), (site.GetProperty("crs").GetString(), site.GetProperty("name").GetString()));

        var revision = rig.Engine.Store.Current.Revision;
        foreach (var other in new[] { "EPSG:25833", "EPSG:32632" })
            Assert.Contains("is a reprojection", await rig.Refused($"SITE ORIGIN 512320 5401200 110 CRS {other}"), StringComparison.Ordinal);
        Assert.Equal(revision, rig.Engine.Store.Current.Revision);
        Assert.Equal("EPSG:32633", rig.Engine.Store.Project.Stage.Site.Crs);

        await rig.Ok("SITE ORIGIN 512330 5401210 111 CRS EPSG:32633");
        Assert.Equal(("EPSG:32633", "WGS 84 / UTM zone 33N"), (rig.Engine.Store.Project.Stage.Site.Crs, rig.Engine.Store.Project.Stage.Site.CrsName));
    }

    [Fact]
    public async Task AGeoreferencedObjLandsInTheSiteToATenthOfAMillimetre()
    {
        await using var rig = new SiteRig();
        await rig.Ok("SITE ORIGIN 512345.123 5401234.567 112.4 CRS EPSG:25832");
        var sb = new StringBuilder();
        var grid = new List<Vec3d>();
        for (var r = 0; r < 6; r++)
            for (var c = 0; c < 6; c++)
            {
                var g = new Vec3d(512_345.123 + c * 3.001, 5_401_234.567 + 0.1 * c, 112.4 + r * 2.5);
                grid.Add(g);
                sb.Append(CultureInfo.InvariantCulture, $"v {g.X:0.000} {g.Y:0.000} {g.Z:0.000}\n");
            }
        for (var r = 0; r < 5; r++)
            for (var c = 0; c < 5; c++)
            {
                var a = r * 6 + c + 1;
                sb.Append(CultureInfo.InvariantCulture, $"f {a} {a + 1} {a + 7}\nf {a} {a + 7} {a + 6}\n");
            }
        var path = rig.File("front.obj");
        await File.WriteAllTextAsync(path, sb.ToString());
        var job = await rig.Import(path, "CRS EPSG:25832");
        Assert.Equal("ready", job.State);
        var p = rig.Engine.Store.Project;
        var mesh = MeshIO.Load(rig.File(p.Stage.Meshes[0].Path)).Mesh!;
        Assert.Equal(36, mesh.VertexCount);
        for (var v = 0; v < mesh.VertexCount; v++)
        {
            var back = p.Stage.Site.ToGrid(mesh.Position(v));
            Assert.True(grid.Min(g => (g - back).Length) <= 1e-4, $"{back}");
        }
        Assert.Contains("triangles kept as read", p.Stage.Surveys[0].Notes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnE57MeshesEachStructuredStation()
    {
        await using var rig = new SiteRig();
        const int C = 30, R = 20;
        var pts = new Vec3d[C * R];
        var cells = new (int, int)[C * R];
        for (var r = 0; r < R; r++)
            for (var c = 0; c < C; c++)
            {
                pts[r * C + c] = new Vec3d(c * 0.2, 10, r * 0.2);
                cells[r * C + c] = (r, c);
            }
        var station1 = new E57TestScan("Station 1", pts) { Cells = cells, Translation = new Vec3d(512_300, 5_401_200, 100) };
        var station2 = new E57TestScan("Station 2", pts) { Cells = cells, Translation = new Vec3d(512_306, 5_401_200, 100), Storage = "double" };
        var path = rig.File("site.e57");
        await File.WriteAllBytesAsync(path, E57TestWriter.Write([station1, station2], "AUTHORITY[\"EPSG\",\"25832\"]"));
        var job = await rig.Import(path, "VOXEL 0.05");
        Assert.Equal("ready", job.State);
        var p = rig.Engine.Store.Project;
        var survey = Assert.Single(p.Stage.Surveys);
        Assert.Equal(SurveyFormat.E57, survey.Format);
        Assert.Equal("EPSG:25832", survey.Crs);
        Assert.Equal(2L * C * R, survey.SourcePoints);
        var asset = p.FindMesh(survey.MeshId!)!;
        // Each station's grid makes (C − 1)(R − 1) × 2 triangles.
        Assert.Equal(2 * (C - 1) * (R - 1) * 2, asset.Triangles);
    }

    [Fact]
    public async Task AnE57sPointNoFloatHoldsTakesNoOtherWithIt()
    {
        await using var rig = new SiteRig();
        var pts = Enumerable.Range(0, 100).Select(i => new Vec3d(300 + i % 10 * 0.1, 200, 100 + i / 10 * 0.1)).ToArray();
        pts[99] = new Vec3d(300, 200, 1e39);
        var path = rig.File("site.e57");
        await File.WriteAllBytesAsync(path, E57TestWriter.Write([new E57TestScan("Station 1", pts) { Cells = [.. Enumerable.Range(0, 100).Select(i => (i / 10, i % 10))], Storage = "double" }]));
        AssertReady(await rig.Import(path, "VOXEL 0.05"));
        Assert.Equal(new Vec3d(300, 200, 100), rig.Engine.Store.Project.Stage.Site.Origin);
        // The corner's one cell loses the one triangle of its two that uses it.
        Assert.Equal(2 * 81 - 1, Assert.Single(rig.Engine.Store.Project.Stage.Meshes).Triangles);
    }

    [Fact]
    public async Task AFailedImportLeavesTheProjectAsItWasAndSaysWhy()
    {
        await using var rig = new SiteRig();
        var path = rig.File("broken.ply");
        await File.WriteAllTextAsync(path, "ply\nformat binary_little_endian 1.0\nelement vertex 1000\nproperty float x\nend_header\n");
        var revision = rig.Engine.Store.Current.Revision;
        var job = await rig.Import(path);
        Assert.Equal("failed", job.State);
        Assert.Contains("was not imported", job.Words, StringComparison.Ordinal);
        Assert.Equal(revision, rig.Engine.Store.Current.Revision);
        var row = rig.State().GetProperty("stage").GetProperty("surveys")[0];
        Assert.StartsWith("failed: ", row.GetProperty("state").GetString(), StringComparison.Ordinal);
        Assert.Equal("all was not imported: no file all.ply on this machine", (await rig.Import("/nowhere/at/all.ply")).Words);
        Assert.Contains("LAZ", await rig.Refused($"SURVEY IMPORT {WireGrammar.Quote(rig.File("a.laz"))}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileInAnotherSystemOrFarFromTheSiteIsRefusedAndLeavesNothingBehind()
    {
        await using var rig = new SiteRig();
        await rig.Ok("SITE ORIGIN 512340 5401230 110 CRS EPSG:25832");
        var rng = new Pcg32(8, 8);
        var pts = Enumerable.Range(0, 2000).Select(_ => new Vec3d(512_300 + rng.Range(0.0, 40.0), 5_401_200 + rng.Range(0.0, 0.5), 100 + rng.Range(0.0, 20.0))).ToList();
        var other = rig.File("other.las");
        await File.WriteAllBytesAsync(other, LasTestWriter.Write(pts, null, new Vec3d(0.001, 0.001, 0.001), new Vec3d(512_000, 5_401_000, 0),
            "PROJCS[\"WGS 84 / UTM zone 32N\",AUTHORITY[\"EPSG\",\"32632\"]]"));
        var revision = rig.Engine.Store.Current.Revision;
        var job = await rig.Import(other);
        Assert.Equal("failed", job.State);
        Assert.Contains("says it is in EPSG:32632 but the site is in EPSG:25832", job.Words, StringComparison.Ordinal);

        // A model in local coordinates near 0 would land 5 400 km away with a float's precision there.
        var local = rig.File("local.obj");
        await File.WriteAllTextAsync(local, "v 0 0 0\nv 10 0 0\nv 10 0 10\nf 1 2 3\n");
        job = await rig.Import(local);
        Assert.Equal("failed", job.State);
        Assert.Contains("km from the site's origin", job.Words, StringComparison.Ordinal);

        Assert.Equal(revision, rig.Engine.Store.Current.Revision);
        foreach (var folder in new[] { "meshes", "clouds" })
            Assert.False(Directory.Exists(rig.File(folder)) && Directory.EnumerateFiles(rig.File(folder)).Any(), folder);
    }

    /// <summary>A glTF of one triangle, 2 m wide and 1 m high, with a primitive of lines beside it, whose buffer is the file it
    /// names: (0,0,0) (2,0,0) (0,1,0), then the indices 0 1 2.</summary>
    private static string OneTriangleGltf(string buffer, string extra = "") =>
        "{\"asset\":{\"version\":\"2.0\"},\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":["
        + "{\"attributes\":{\"POSITION\":0},\"indices\":1},{\"attributes\":{\"POSITION\":0},\"mode\":1}]}],"
        + $"\"buffers\":[{{\"byteLength\":42,\"uri\":\"{buffer}\"}}],"
        + "\"bufferViews\":[{\"buffer\":0,\"byteOffset\":0,\"byteLength\":36},{\"buffer\":0,\"byteOffset\":36,\"byteLength\":6}],"
        + "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"},{\"bufferView\":1,\"componentType\":5123,\"count\":3,\"type\":\"SCALAR\"}]"
        + extra + "}";

    private static byte[] OneTriangleBuffer()
    {
        using var bytes = new MemoryStream();
        using (var w = new BinaryWriter(bytes))
        {
            foreach (var f in new float[] { 0, 0, 0, 2, 0, 0, 0, 1, 0 })
                w.Write(f);
            foreach (var i in new ushort[] { 0, 1, 2 })
                w.Write(i);
        }
        return bytes.ToArray();
    }

    [Fact]
    public async Task AGltfReadsItsBufferFromItsOwnFolderAndNoOther()
    {
        await using var rig = new SiteRig();
        Directory.CreateDirectory(rig.File("model/buffers"));
        await File.WriteAllBytesAsync(rig.File("secret.bin"), OneTriangleBuffer());
        await File.WriteAllBytesAsync(rig.File("model/buffers/tri.bin"), OneTriangleBuffer());
        var path = rig.File("model/stage.gltf");
        var revision = rig.Engine.Store.Current.Revision;

        await File.WriteAllTextAsync(path, OneTriangleGltf("../secret.bin"));
        var job = await rig.Import(path);
        Assert.Equal("failed", job.State);
        Assert.Contains("outside its folder, '../secret.bin'", job.Words, StringComparison.Ordinal);
        Assert.Contains("outside its folder", rig.State().GetProperty("stage").GetProperty("surveys")[0].GetProperty("state").GetString(), StringComparison.Ordinal);

        await File.WriteAllTextAsync(path, OneTriangleGltf("buffers/tri.bin", ",\"extensionsRequired\":[\"KHR_draco_mesh_compression\"]"));
        job = await rig.Import(path);
        Assert.Equal("failed", job.State);
        Assert.Contains("KHR_draco_mesh_compression", job.Words, StringComparison.Ordinal);
        Assert.Equal(revision, rig.Engine.Store.Current.Revision);
        Assert.False(Directory.Exists(rig.File("meshes")));

        await File.WriteAllTextAsync(path, OneTriangleGltf("buffers/tri.bin"));
        job = await rig.Import(path);
        AssertReady(job);
        Assert.Contains("; left out, as only separate triangles are read: 1 × lines", job.Words, StringComparison.Ordinal);
        var survey = Assert.Single(rig.Engine.Store.Project.Stage.Surveys);
        Assert.Equal(1, survey.SourceTriangles);
        Assert.Contains("1 × lines", survey.Notes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhyAnImportFailedIsSaidShortlyAndWithoutThisMachinesFolders()
    {
        await using var rig = new SiteRig();
        Directory.CreateDirectory(rig.File("model/sub"));
        await File.WriteAllTextAsync(rig.File("model/long.obj"), "v " + new string('x', 5_000_000) + " 0 0\n");
        await File.WriteAllTextAsync(rig.File("model/bell.obj"), "v \u0007\u0007 0 0\n");
        var written = new List<string> { "model/long.obj", "model/bell.obj" };
        foreach (var uri in new[] { "missing.bin", "sub/", "a%0AFAKE%20ROW.bin", new string('a', 3_000_000) + ".bin", string.Concat(Enumerable.Repeat("a/", 1_000_000)) + "x.bin" })
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"model/stage{written.Count}.gltf");
            await File.WriteAllTextAsync(rig.File(name), OneTriangleGltf(uri));
            written.Add(name);
        }
        foreach (var name in written)
        {
            var job = await rig.Import(rig.File(name));
            Assert.Equal("failed", job.State);
            var state = rig.State().GetProperty("stage").GetProperty("surveys")[0].GetProperty("state").GetString()!;
            foreach (var words in new[] { job.Words, state })
            {
                Assert.True(words.Length < 500, string.Create(CultureInfo.InvariantCulture, $"{name}: {words.Length} characters"));
                Assert.False(words.Any(char.IsControl), words);
                Assert.DoesNotContain(rig.Folder, words, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task AFileTheSystemWillNotOpenIsSaidWithoutItsFolder()
    {
        await using var rig = new SiteRig();
        var path = rig.File("front.ply");
        await File.WriteAllTextAsync(path, "ply\n");
        SurveyJobView job;
        await using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            job = await rig.Import(path);
        Assert.Equal("failed", job.State);
        Assert.Contains("'front.ply'", job.Words, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.Folder, job.Words, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASavedProjectWhoseMeshNamesABufferBesideItsFolderStillLoads()
    {
        // A show's own glTF, placed on its stage by hand: its buffer lies beside its folder and it requires an extension of its look.
        var project = Project.CreateDefault("Show").WithStage(st => st with
        {
            Meshes = st.Meshes.Add(new MeshAsset("ms00000001", "Wall", MeshOrigin.Imported, "meshes/wall.gltf", "", "", ParamSet.Empty, 3, 1)),
            Surfaces = st.Surfaces.Add(new Surface("sf00000001", "Wall", "ms00000001", Transform3.Identity, [], SurfaceContent.Empty, 1, [], true, false, "#9AA5B1", [])),
        });
        await using var saver = new SiteRig(project);
        Directory.CreateDirectory(saver.File("meshes"));
        Directory.CreateDirectory(saver.File("shared"));
        await File.WriteAllBytesAsync(saver.File("shared/wall.bin"), OneTriangleBuffer());
        await File.WriteAllTextAsync(saver.File("meshes/wall.gltf"), OneTriangleGltf("../shared/wall.bin", ",\"extensionsRequired\":[\"KHR_texture_transform\"]"));
        await saver.Ok($"PROJECT SAVE {WireGrammar.Quote(saver.File("show.playmap"))}");

        await using var rig = new SiteRig();
        await rig.Ok($"PROJECT OPEN {WireGrammar.Quote(saver.File("show.playmap"))}");
        var asset = Assert.Single(rig.Engine.Store.Project.Stage.Meshes);
        var mesh = rig.Engine.Meshes.Get(asset);
        Assert.Null(rig.Engine.Meshes.Problem(asset));
        Assert.Equal([0f, 0, 0, 2, 0, 0, 0, 1, 0], mesh!.Positions);
    }

    [Theory]
    [InlineData("{\"POSITION\":7,\"NORMAL\":\"0\"}")]
    [InlineData("{\"POSITION\":0,\"TEXCOORD_0\":null}")]
    public async Task ASavedMeshWhoseAttributesNameNoAccessorKeepsNoOtherOffTheStage(string attributes)
    {
        MeshAsset Named(string id, string file) => new(id, file, MeshOrigin.Imported, "meshes/" + file, "", "", ParamSet.Empty, 3, 1);
        Surface Of(string id, string mesh) => new(id, id, mesh, Transform3.Identity, [], SurfaceContent.Empty, 1, [], true, false, "#9AA5B1", []);
        var project = Project.CreateDefault("Show").WithStage(st => st with
        {
            Meshes = st.Meshes.Add(Named("ms00000001", "bad.gltf")).Add(Named("ms00000002", "wall.gltf")),
            Surfaces = st.Surfaces.Add(Of("sf00000001", "ms00000001")).Add(Of("sf00000002", "ms00000002")),
        });
        await using var saver = new SiteRig(project);
        Directory.CreateDirectory(saver.File("meshes"));
        var good = OneTriangleGltf("wall.bin");
        await File.WriteAllBytesAsync(saver.File("meshes/wall.bin"), OneTriangleBuffer());
        await File.WriteAllTextAsync(saver.File("meshes/wall.gltf"), good);
        // Four points declared where three are held, so the attribute that comes first is itself at fault.
        var bad = good.Replace("{\"POSITION\":0}", attributes, StringComparison.Ordinal).Replace("\"count\":3,\"type\":\"VEC3\"", "\"count\":99,\"type\":\"VEC3\"", StringComparison.Ordinal);
        Assert.Contains("\"count\":99", bad, StringComparison.Ordinal);
        await File.WriteAllTextAsync(saver.File("meshes/bad.gltf"), bad);
        await saver.Ok($"PROJECT SAVE {WireGrammar.Quote(saver.File("show.playmap"))}");

        await using var rig = new SiteRig();
        await rig.Ok($"PROJECT OPEN {WireGrammar.Quote(saver.File("show.playmap"))}");
        Assert.Null(rig.Engine.Meshes.Get(rig.Engine.Store.Project.FindMesh("ms00000001")!));
        Assert.NotNull(rig.Engine.Meshes.Problem(rig.Engine.Store.Project.FindMesh("ms00000001")!));
        Assert.Equal([0f, 0, 0, 2, 0, 0, 0, 1, 0], rig.Engine.Meshes.Get(rig.Engine.Store.Project.FindMesh("ms00000002")!)!.Positions);
    }

    [Fact]
    public async Task AFileThatHoldsNoSurveyIsRefusedAndTheSiteIsLeftAsItWas()
    {
        await using var rig = new SiteRig();
        await File.WriteAllTextAsync(rig.File("notes.txt"), string.Concat(Enumerable.Repeat("this is no survey\n", 10)));
        await File.WriteAllTextAsync(rig.File("empty.ply"), "ply\nformat ascii 1.0\nelement vertex 0\nproperty float x\nproperty float y\nproperty float z\nend_header\n");
        foreach (var file in new[] { "notes.txt", "empty.ply" })
        {
            var job = await rig.Import(rig.File(file));
            Assert.Equal("failed", job.State);
            Assert.Contains("the file holds no points", job.Words, StringComparison.Ordinal);
            Assert.False(rig.Engine.Store.Project.Stage.Site.IsSet);
            Assert.Empty(rig.Engine.Store.Project.Stage.Surveys);
        }
    }

    [Fact]
    public async Task ATextCloudBeingReadHearsTheStop()
    {
        await using var rig = new SiteRig();
        await File.WriteAllTextAsync(rig.File("cloud.xyz"), "1 2 3\n4 5 6\n");
        using var stop = new CancellationTokenSource();
        var reported = new List<double>();
        var progress = new Told(v =>
        {
            reported.Add(v);
            stop.Cancel();
        });
        Assert.Throws<OperationCanceledException>(() => SurveyImporter.Run(new SurveyRequest("sv1", "Cloud", rig.File("cloud.xyz"), SurveyFormat.Xyz, 1, true, "LOCAL",
            0.02, 1000, 0.005, SiteFrame.None, rig.Folder, "p"), progress, stop.Token));
        // Stopped as the file is read (the first word is its hash's), not once it has been.
        Assert.Equal([0.05], reported);
    }

    private sealed class Told(Action<double> hear) : IProgress<double>
    {
        public void Report(double value) => hear(value);
    }

    [Fact]
    public async Task OneImportAtATimeAndAStoppingNodeStartsNone()
    {
        await using var rig = new SiteRig();
        var file = SurveyFacade.WritePly(rig.File("front.ply"), 401, 401);
        await rig.Ok($"SURVEY IMPORT {WireGrammar.Quote(file)} CRS LOCAL DECIMATE 20000");
        Assert.Contains("one survey at a time", await rig.Refused($"SURVEY IMPORT {WireGrammar.Quote(file)}"), StringComparison.Ordinal);
        var importing = rig.State().GetProperty("stage").GetProperty("surveys")[0].GetProperty("state").GetString();
        Assert.StartsWith("importing", importing, StringComparison.Ordinal);
        await rig.Engine.WhenSurveyed.WaitAsync(TimeSpan.FromMinutes(2));

        rig.Engine.BeginStop();
        var stopped = await rig.Engine.HandleAsync(WireGrammar.TryParse($"SURVEY IMPORT {WireGrammar.Quote(file)}", out var line, out _) ? line! : throw new InvalidOperationException(),
            EngineCore.SystemSession, CancellationToken.None);
        Assert.False(stopped.Ok);
        Assert.Contains("stopping", stopped.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnImportRunningWhenTheNodeBeginsToStopEndsUnapplied()
    {
        await using var rig = new SiteRig();
        var file = SurveyFacade.WritePly(rig.File("front.ply"), 601, 601);
        var revision = rig.Engine.Store.Current.Revision;
        await rig.Ok($"SURVEY IMPORT {WireGrammar.Quote(file)} CRS LOCAL DECIMATE 20000");
        rig.Engine.BeginStop();
        await rig.Engine.WhenSurveyed.WaitAsync(TimeSpan.FromMinutes(2));
        Assert.Equal("failed", rig.Engine.SurveyJob!.State);
        Assert.Contains("stopped", rig.Engine.SurveyJob.Words, StringComparison.Ordinal);
        Assert.Equal(revision, rig.Engine.Store.Current.Revision);
    }
}

/// <summary>The import's budgets, measured on this machine and run serially at integration: 2 M triangles in 15 s, and the control lane
/// answering within 50 ms throughout (PING is the transport's own word, so the lane is asked SITE, a query it answers, and how long the
/// lane is held from answering is read on the lane, <see cref="LaneProbe"/>). Both are
/// budgets for optimised code: a Debug build of the solvers (the JIT's optimiser off) records its times against their 4× ceilings.
/// The import never holds the lane for more than 10 ms of work in a slice once the lane has compiled the import's path (a small
/// import first compiles it here; a node's first import compiles it in its slices, which this budget does not cover), by the lesser
/// of each slice's readings: on Linux and macOS proven by the lane thread's CPU clock, read to its step; on Windows, whose clock tick
/// (15.625 ms by default) is longer than the budget, so no tick read shows it, proven by the slice's stopwatch time alone, which
/// holds its work and whatever else the process and the machine did meanwhile. The twin runs in the serial collection, as the
/// regular test does, and differs from it in asking no SITE and holding no 2 M-triangle original; on Windows a stall inside a slice
/// (a collection, a page brought in, another thread's turn) fails it, with every reading and the collections' pause in the
/// slice.</summary>
[Trait("Category", "Perf")]
[Collection(SurveyPerfCollection.Name)]
public sealed class SurveyImportPerfTests(ITestOutputHelper log)
{
    [Fact]
    public async Task TwoMillionTrianglesInFifteenSecondsWithPingUnderFiftyMilliseconds()
    {
        await using var rig = new SiteRig();
        var file = SurveyFacade.WritePly(rig.File("north-front.ply"), 1001, 1001);
        var (_, seconds, worst, asked, pausedMs) = await SurveyImportTests.ImportWhileAsking(rig, file);
        log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"2 M triangles in {seconds:0.0} s; {asked} lane queries, the lane held {worst} at most; collections paused the process {pausedMs:0.0} ms at most from one answer to the next"));
        SurveyImportTests.AssertReady(rig.Engine.SurveyJob!);
        // Both budgets are for optimised code: a Debug build (the JIT's optimiser off) records its times against their 4× ceilings.
        var scale = SurveyImportTests.Optimised ? 1 : 4;
        log.WriteLine(SurveyImportTests.Optimised ? "optimised build: the 15 s and 50 ms budgets hold" : "Debug build: recorded against the 4× ceilings (60 s, 200 ms)");
        Assert.True(seconds <= 15 * scale, string.Create(CultureInfo.InvariantCulture, $"{seconds:0.0} s"));
        Assert.True(worst.HeldMs <= SurveyImportTests.LaneAnswerBudgetMs * scale, $"the lane was held {worst}");
    }

    [Fact]
    public async Task TheImportNeverHoldsTheLaneMoreThanTenMillisecondsInASlice()
    {
        await using var rig = new SiteRig();
        // The lane's import path compiled first, by a small import into the same project.
        var first = await rig.Import(SurveyFacade.WritePly(rig.File("warm.ply"), 101, 101), "CRS LOCAL UP Z DECIMATE 10000 NAME Warm");
        SurveyImportTests.AssertReady(first);
        log.WriteLine($"the import that compiles the lane's path where nothing in this process has: {SurveyImportTests.Slices(first)}");
        var file = SurveyFacade.WritePly(rig.File("north-front.ply"), 1001, 1001);
        var (job, seconds) = await SurveyImportTests.ImportBig(rig, file);
        log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"2 M triangles imported in {seconds:0.0} s; {SurveyImportTests.Slices(job)}"));
        SurveyImportTests.AssertReady(job);
        Assert.NotEqual(first.Id, job.Id);
        Assert.Equal(2, job.LaneSlices);
        SurveyImportTests.AssertTheSlicesAreWithin(job, SurveyImportTests.LaneSliceBudgetMs);
        log.WriteLine(SurveyImportTests.Proof(job, SurveyImportTests.LaneSliceBudgetMs));
    }
}

/// <summary>What an answer of <see cref="LaneProbe"/>'s reads: a line that holds the lane a little longer than the import's ceiling reads
/// over it by its whole span, whether it works, sleeps, waits for a lock, allocates or collects, and where it sleeps while another thread
/// collects; a pause an all but idle lane met does not.</summary>
[Collection(SurveyPerfCollection.Name)]
public sealed class LaneProbeTests
{
    private const double CeilingMs = 4 * SurveyImportTests.LaneAnswerBudgetMs;

    /// <summary>How long a line holds the lane by the stopwatch (ms): a quarter over the ceiling.</summary>
    private const double HoldMs = 1.25 * CeilingMs;

    public static TheoryData<string> Holds => ["works", "sleeps", "waits for a lock", "allocates", "collects", "sleeps while another thread collects"];

    [Theory]
    [MemberData(nameof(Holds))]
    public async Task ALineThatHoldsTheLaneReadsAsHoldingIt(string how)
    {
        using var lane = new ControlLane("lane probe test");
        var probe = new LaneProbe(lane);
        Assert.InRange((await probe.AnsweredAsync(() => lane.RunAsync(() => { }))).HeldMs, 0, CeilingMs);

        // Ahead of the question: the line holds from the instant the question behind it is posted, so the whole hold is in its wait.
        using var asked = new ManualResetEventSlim();
        var ahead = lane.RunAsync(() =>
        {
            asked.Wait();
            return Hold(how);
        });
        var question = probe.AnsweredAsync(() => lane.RunAsync(() => { }));
        asked.Set();
        AssertHeld(await question, await ahead, $"a line that {how}, ahead");

        // The question's own line.
        var held = 0.0;
        AssertHeld(await probe.AnsweredAsync(() => lane.RunAsync(() => { held = Hold(how); })), held, $"a line that {how}");
    }

    /// <summary>The answer reads the hold's whole span, over the ceiling.</summary>
    private static void AssertHeld(LaneAnswer answer, double heldMs, string line)
    {
        Assert.True(answer.HeldMs >= heldMs, string.Create(CultureInfo.InvariantCulture, $"{line}, held the lane {heldMs:0.0} ms: {answer}"));
        Assert.True(answer.HeldMs > CeilingMs, $"{line}: {answer}");
    }

    [Theory]
    // Another thread's collection while the lane is idle, as an import's on a loaded machine.
    [InlineData(388.1, 382, 0.01, 6.1)]
    [InlineData(230, 215.1, 1.2, 14.9)]
    // The pause counted from before the span began.
    [InlineData(208.1, 214.8, 0.1, 0.1)]
    // A blocked line, and ones a pause covers in part: the whole of it.
    [InlineData(400, 0, 0.1, 400)]
    [InlineData(259.7, 180.8, 0.1, 259.7)]
    // A line that allocates, and one that collects, on a loaded machine: its collections waited for a processor.
    [InlineData(257.5, 136.6, 95.6, 257.5)]
    [InlineData(257.4, 256, 71, 257.4)]
    // The most a pause is told apart from, by either reading, and the least it is not.
    [InlineData(250, 210, 40, 40)]
    [InlineData(250, 209, 0.1, 250)]
    [InlineData(250, 250, 41, 250)]
    // Work read from before the span began is no more than the span.
    [InlineData(5, 0, 20, 5)]
    public void APauseIsToldApartOnlyWhereTheLaneWasAllButIdle(double wallMs, double pauseMs, double workMs, double heldMs) =>
        Assert.Equal(heldMs, new LaneAnswer(new LaneSpan(wallMs, pauseMs, workMs).OwnMs, wallMs).HeldMs, 1e-9);

    /// <summary>Holds the lane for <see cref="HoldMs"/> by the stopwatch and answers how long it did (ms). A machine that keeps the
    /// process waiting may put almost all of that under collections' pauses, which an answer cannot tell from an idle lane
    /// (<see cref="LaneAnswer.HeldMs"/>), so the line goes on until more than <see cref="LaneAnswer.IdleMs"/> of it is outside them or
    /// is the lane thread's work.</summary>
    private static double Hold(string how)
    {
        var (started, paused, worked) = (Stopwatch.GetTimestamp(), GC.GetTotalPauseDuration(), ThreadTime.NowNs());
        double Wall() => Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        // Read as an answer reads it: the pauses after the span, the work inside it.
        bool Over() => Wall() is var wall && wall >= HoldMs
            && new LaneSpan(wall, (GC.GetTotalPauseDuration() - paused).TotalMilliseconds, (ThreadTime.NowNs() - worked) / 1e6).OwnMs > 1.25 * LaneAnswer.IdleMs;
        void Until(Action some)
        {
            while (!Over())
                some();
        }
        switch (how)
        {
            case "works":
                Until(() => Thread.SpinWait(100));
                break;
            case "sleeps":
                Until(() => Thread.Sleep((int)HoldMs));
                break;
            case "waits for a lock":
                Until(WaitForALock);
                break;
            case "allocates":
                var kept = new byte[256][];
                var k = 0;
                Until(() => kept[k++ % kept.Length] = new byte[4000]);
                GC.KeepAlive(kept);
                break;
            case "collects":
                Until(GC.Collect);
                break;
            case "sleeps while another thread collects":
                using (var stop = new ManualResetEventSlim())
                {
                    // Under pauses for half the time at most: each collection is followed by a wait as long.
                    var collector = new Thread(() =>
                    {
                        var took = 0.0;
                        while (!stop.Wait((int)Math.Ceiling(took)))
                        {
                            var from = Stopwatch.GetTimestamp();
                            GC.Collect();
                            took = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
                        }
                    });
                    collector.Start();
                    Until(() => Thread.Sleep((int)HoldMs));
                    stop.Set();
                    collector.Join();
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(how), how, "no such hold");
        }
        return Wall();
    }

    /// <summary>Waits for a lock another thread holds for <see cref="HoldMs"/>.</summary>
    private static void WaitForALock()
    {
        var gate = new object();
        using var taken = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            lock (gate)
            {
                taken.Set();
                Thread.Sleep((int)HoldMs);
            }
        });
        holder.Start();
        taken.Wait();
        lock (gate)
            holder.Join();
    }
}

/// <summary>The import's view takes each lane slice by the lesser of its readings, its thread time plus the step or its stopwatch time,
/// so slices each within a budget by one measure are within it though the longest by each measure is over it, and a slice over it
/// by both fails it with its readings; an import that did not end ready fails the ready check with its words and the heap.</summary>
public sealed class SurveyJobViewTests
{
    [Fact]
    public void EachSliceIsTakenByTheLesserOfItsReadings()
    {
        // Windows' default tick as the step: a slice read as no tick with 41 ms by the stopwatch, then one read as two ticks with 22.
        var view = new SurveyJobView("survey-1", "North front", SurveyFormat.Ply, "north-front.ply", "importing", 0, "", 0, 15.625, 0, 0, 0, 0);
        var job = view.WithSlice(0, 41, 0).WithSlice(31.25, 22, 1.5);
        Assert.Equal(31.25, job.LaneMaxMs);
        Assert.Equal(41, job.LaneMaxWallMs);
        Assert.Equal(22, job.LaneMaxBoundMs);
        Assert.Equal(1.5, job.LaneMaxPauseMs);
        Assert.Equal(2, job.LaneSlices);
        Assert.True(job.LaneMaxMs + job.LaneResolutionMs > 40 && job.LaneMaxWallMs > 40);
        SurveyImportTests.AssertTheSlicesAreWithin(job, 40);

        var over = job.WithSlice(31.25, 47, 0);
        Assert.Equal(46.875, over.LaneMaxBoundMs);
        Assert.Equal(3, over.LaneSlices);
        var refused = Assert.Throws<Xunit.Sdk.TrueException>(() => SurveyImportTests.AssertTheSlicesAreWithin(over, 40));
        Assert.Contains("the longest by the stopwatch 47.00 ms", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>An import that did not end ready fails the ready check with its own words and the test host's heap against its limit,
    /// and one that did passes it.</summary>
    [Fact]
    public void AnImportThatIsNotReadyFailsWithItsWordsAndTheHeap()
    {
        var failed = new SurveyJobView("survey-1", "North front", SurveyFormat.Ply, "north-front.ply", "failed", 0.3,
            "North front was not imported: the file is too large for this machine's memory — thin or split it first", 0, 0.000001, 0, 0, 0, 1);
        var refused = Assert.Throws<Xunit.Sdk.TrueException>(() => SurveyImportTests.AssertReady(failed));
        Assert.Contains("survey-1 is failed, not ready: North front was not imported: the file is too large for this machine's memory", refused.Message, StringComparison.Ordinal);
        Assert.Contains("MB allocated now", refused.Message, StringComparison.Ordinal);
        Assert.Contains("MB committed at its last collection, of the", refused.Message, StringComparison.Ordinal);
        Assert.Contains("MB this process may use", refused.Message, StringComparison.Ordinal);
        SurveyImportTests.AssertReady(failed with { State = "ready" });
    }
}

/// <summary>The import's timings (its lane slices, its time, its budgets) run alone, after every parallel test: a time measured beside
/// the whole suite measures the suite.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SurveyPerfCollection
{
    public const string Name = "Survey import budgets";
}
