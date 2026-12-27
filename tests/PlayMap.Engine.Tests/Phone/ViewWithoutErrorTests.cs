using System.Collections.Immutable;
using System.Text.Json;
using PlayMap.Core.Mapping;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Wire;
using PlayMap.Engine.Scanning;
using PlayMap.Engine.Tests.Calibration;

namespace PlayMap.Engine.Tests.Phone;

/// <summary>
/// Views solved together can come to an answer that none of a view's points fit, or none of a projector's, whose error is then no number.
/// Such a view failed: it is left out with the reason, the scan is what the rest say, and nobody who reads the scan (STATE, SCAN VIEWS,
/// the context, a receipt, its folder) meets a number that is none — also where the folder was written by a node that kept one.
/// </summary>
public sealed class ViewWithoutErrorTests
{
    private const string Scan = ComputedViews.Scan;

    private static ComputedViews TwoPlaces(string surface, double noise)
    {
        var first = new Vec3d(-1.1, 1.1, 3.7);
        return new ComputedViews(surface == "flat" ? ComputedViews.Flat : ComputedScan.Curved(3, 2.79), 2, 1.08, noise, first, first + new Vec3d(2, 0, 0));
    }

    /// <summary>Everything the wire says of the scan reads, and says of <paramref name="failed"/> that it failed.</summary>
    private static async Task ReadsAsync(OpsRig rig, string failed)
    {
        foreach (var views in new[] { rig.State().GetProperty("scan").GetProperty("views"), JsonDocument.Parse(await rig.Ok("SCAN VIEWS " + Scan)).RootElement.GetProperty("views") })
        {
            var row = views.EnumerateArray().Single(v => v.GetProperty("id").GetString() == failed);
            Assert.Equal("left out", row.GetProperty("state").GetString());
            Assert.StartsWith($"view {failed} failed", row.GetProperty("words").GetString(), StringComparison.Ordinal);
            // No error is not an error of none.
            Assert.False(row.TryGetProperty("rmsPx", out _));
        }
        Assert.Equal(JsonValueKind.Object, rig.Context().ValueKind);
    }

    /// <summary>The reader of a scan's folder finds no word in the place of a number.</summary>
    private static void KeptIsNumbers(string folder)
    {
        var files = Directory.EnumerateFiles(Path.Combine(folder, "scans", Scan), "*.json", SearchOption.AllDirectories).ToList();
        Assert.True(files.Count >= 4, string.Join(", ", files));
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("\"NaN\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Infinity\"", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("curve", 0.0)]
    [InlineData("flat", 0.05)]
    public async Task AViewWhoseSolveHasNoErrorFailedAndTheRestIsTheScan(string surface, double noise)
    {
        var kit = TwoPlaces(surface, noise);
        var rig = new OpsRig(project: kit.Project);
        try
        {
            rig.Scanner.Remember(kit.Taken());
            await rig.Ok("SCAN SOLVE " + Scan);
            var solved = rig.Scanner.Find(Scan)!;
            Assert.Equal(["v1"], solved.Multi!.ViewIds.ToArray());
            Assert.Contains(solved.Multi.Result.LeftOut, l => l.ViewId == "v2" && l.Words.StartsWith("view v2 failed", StringComparison.Ordinal));
            Assert.Contains("view v2 failed", solved.Solution.Words, StringComparison.Ordinal);
            var v2 = solved.Captured.Single(v => v.Id == "v2");
            Assert.Equal(("left out", 0, 0.0), (v2.State, v2.Tracks, v2.RmsPx));
            Assert.All(solved.Multi.Result.Tracks, t => Assert.True(double.IsFinite(t.RmsPx) && double.IsFinite(t.Point.X)));
            Assert.All(solved.Solution.Projectors, p => Assert.True(p.Solved && p.RmsPx is > 0 and < 2 && p.Inliers > 100, p.ToString()));
            // What it rests on is one view through a guessed zoom, which nobody measured: that is said.
            Assert.All(solved.Solution.Projectors, p => Assert.NotEmpty(solved.DoubtOf(p)!));
            await ReadsAsync(rig, "v2");
            KeptIsNumbers(rig.Folder);

            // The same solve comes to the same end.
            var again = await rig.Run("SCAN SOLVE " + Scan);
            Assert.False(again.Ok);
            Assert.StartsWith("nothing would change", again.Payload, StringComparison.Ordinal);

            var applied = JsonDocument.Parse(await rig.Ok("SCAN APPLY " + Scan)).RootElement;
            Assert.All(applied.GetProperty("projectors").EnumerateArray(), p => Assert.True(p.GetProperty("applied").GetBoolean() && p.GetProperty("rmsPx").GetDouble() < 2));
            Assert.Equal(JsonValueKind.Object, rig.State().ValueKind);
            var camera = rig.Engine.Store.Project.Stage.Cameras.Single();
            Assert.True(camera.OpticsGuessed);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>A scan kept with a view that failed in it (<paramref name="bad"/> its error, or its projector's): after a restart its solve is
    /// not taken for one, and SCAN SOLVE makes a good one of its views.</summary>
    [Theory]
    [InlineData("curve", "view", double.NaN)]
    [InlineData("flat", "projector", double.NaN)]
    [InlineData("flat", "view", double.PositiveInfinity)]
    public async Task AKeptScanWithNoErrorIsNotSolvedAfterARestart(string surface, string which, double bad)
    {
        var kit = TwoPlaces(surface, surface == "flat" ? 0.15 : 0);
        var taken = kit.Taken();
        var rig = new OpsRig(project: kit.Project);
        try
        {
            ScanArchive.Save(rig.Folder, Spoilt(taken, which, bad));
            var before = rig.Engine.Store.Project.Stage.Projectors.ToArray();

            var views = JsonDocument.Parse(await rig.Ok("SCAN VIEWS " + Scan)).RootElement;
            Assert.All(views.GetProperty("views").EnumerateArray().Where(v => v.GetProperty("id").GetString() == "v2"),
                v => Assert.Equal(which == "view" ? "left out" : "done", v.GetProperty("state").GetString()));
            var loaded = rig.Scanner.Find(Scan)!;
            Assert.Null(loaded.Multi);
            Assert.All(loaded.Solution.Projectors, p => Assert.True(!p.Solved && p.RmsPx == 0, p.ToString()));
            Assert.All(loaded.Captured, v => Assert.True(double.IsFinite(v.RmsPx) && double.IsFinite(v.Baseline)));
            Assert.Equal(0, loaded.WorstResidualPx);
            // Not solved, the scan as a whole has no error either.
            Assert.False(views.TryGetProperty("rmsPx", out _));
            rig.Scanner.Show(loaded, "read");
            if (which == "view")
                await ReadsAsync(rig, "v2");
            Assert.Equal(JsonValueKind.Object, rig.State().ValueKind);

            // Nothing of it reaches the stage: it is refused with the line that solves it again.
            var applied = await rig.Run("SCAN APPLY " + Scan);
            Assert.False(applied.Ok);
            Assert.Contains("SCAN SOLVE", applied.Payload, StringComparison.Ordinal);
            Assert.Equal(before, rig.Engine.Store.Project.Stage.Projectors.ToArray());
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>The scan's rows as STATE and SCAN VIEWS give them.</summary>
    private static async Task<JsonElement[][]> RowsAsync(OpsRig rig) =>
    [
        [.. rig.State().GetProperty("scan").GetProperty("views").EnumerateArray()],
        [.. JsonDocument.Parse(await rig.Ok("SCAN VIEWS " + Scan)).RootElement.GetProperty("views").EnumerateArray()],
    ];

    /// <summary>A view with no error of its own has none once it is dropped, and one that had an error keeps it.</summary>
    [Fact]
    public async Task AFailedViewHasNoErrorOnceItIsDropped()
    {
        var kit = TwoPlaces("flat", 0.05);
        var rig = new OpsRig(project: kit.Project);
        try
        {
            rig.Scanner.Remember(kit.Taken());
            await rig.Ok("SCAN SOLVE " + Scan);
            var dropped = JsonDocument.Parse(await rig.Ok($"SCAN DROP {Scan} v2")).RootElement;
            Assert.True(dropped.TryGetProperty("rmsPx", out _));
            foreach (var rows in await RowsAsync(rig))
            {
                Assert.Equal([("v1", "done", true), ("v2", "dropped", false)],
                    rows.Select(v => (v.GetProperty("id").GetString()!, v.GetProperty("state").GetString()!, v.TryGetProperty("rmsPx", out _))));
            }
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>The same of a scan whose folder kept the error of the dropped view as no number.</summary>
    [Theory]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(0.3, true)]
    public async Task ADroppedViewIsReadBackWithTheErrorItHadOrNone(double error, bool had)
    {
        var kit = TwoPlaces("flat", 0.15);
        var spoilt = Spoilt(kit.Taken(), "view", error);
        var rig = new OpsRig(project: kit.Project);
        try
        {
            ScanArchive.Save(rig.Folder, spoilt with
            {
                Multi = null,
                Captured = [.. spoilt.Captured.Select(v => v.Id == "v2" ? v with { State = "dropped", Words = "dropped by SCAN DROP" } : v)],
            });
            await rig.Ok("SCAN VIEWS " + Scan);
            rig.Scanner.Show(rig.Scanner.Find(Scan)!, "read");
            foreach (var rows in await RowsAsync(rig))
            {
                var v2 = rows.Single(v => v.GetProperty("id").GetString() == "v2");
                Assert.Equal(("dropped", had), (v2.GetProperty("state").GetString(), v2.TryGetProperty("rmsPx", out _)));
                Assert.True(rows.Single(v => v.GetProperty("id").GetString() == "v1").TryGetProperty("rmsPx", out _));
            }
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>A scan that solved no projector has no error, nor has any view of it: 0 is the error of a scan that fits.</summary>
    [Fact]
    public async Task AScanThatNeverSolvedHasNoError()
    {
        var kit = TwoPlaces("flat", 0.15);
        var taken = kit.Taken();
        var rig = new OpsRig(project: kit.Project);
        try
        {
            var never = taken with
            {
                Solution = taken.Solution with { Projectors = [.. taken.Solution.Projectors.Select(p => p with { Solved = false, RmsPx = 0 })] },
                Captured = [.. taken.Captured.Select(v => v with { Baseline = 0, RmsPx = 0, Tracks = 0 })],
            };
            rig.Scanner.Remember(never);
            rig.Scanner.Show(never, "read");
            Assert.False(JsonDocument.Parse(await rig.Ok("SCAN VIEWS " + Scan)).RootElement.TryGetProperty("rmsPx", out _));
            foreach (var rows in await RowsAsync(rig))
            {
                Assert.Equal(2, rows.Length);
                Assert.All(rows, v => Assert.False(v.TryGetProperty("rmsPx", out _)));
            }

            rig.Scanner.Remember(taken);
            Assert.True(JsonDocument.Parse(await rig.Ok("SCAN VIEWS " + Scan)).RootElement.GetProperty("rmsPx").GetDouble() >= 0);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>The scan as a node that took a failed view for a solved one kept it.</summary>
    private static ScanOutcome Spoilt(ScanOutcome taken, string which, double bad)
    {
        var solution = taken.Solution;
        var camera = solution.Camera;
        Core.Scan.MultiView.SolvedView View(string id, double rms, int kept) => new(id, camera.Id, camera.Pose, rms, 640, kept)
        {
            RmsByProjector = solution.Projectors.ToImmutableDictionary(p => p.ProjectorId, _ => rms, StringComparer.Ordinal),
        };
        var projectors = solution.Projectors.Select((p, j) => new Core.Scan.MultiView.SolvedProjector(p.ProjectorId, p.Intrinsics, p.Lens, p.Pose, false,
            which == "projector" && j == 1 ? bad : 0.3, 320, which == "projector" && j == 1 ? 0 : 320, bad, "")).ToImmutableArray();
        var result = new Core.Scan.MultiView.MultiViewResult([View("v1", 0.3, 640), View("v2", which == "view" ? bad : 0.3, which == "view" ? 0 : 640)], projectors,
            [new Core.Scan.MultiView.SolvedRig(camera.Id, camera.Intrinsics, camera.Lens, false, bad)],
            [new Core.Scan.MultiView.SolvedTrack(projectors[0].Id, new Vec2d(10, 10), Vec3d.Zero, bad, 0)], 0.3, false, [], 12, "");
        return taken with
        {
            Multi = new MultiViewOutcome(result, [], [], [], new Core.Scan.MultiView.MergedMesh(solution.Mesh!, [.. projectors.Select(p => p.Id)], new int[solution.VertexCells!.Length], solution.VertexCells, 0), [],
                [new Core.Scan.MultiView.ViewInfluence("v2", bad, bad)]),
            Captured = [.. taken.Captured.Select(v => v with { State = "done", RmsPx = v.Id == "v2" && which == "view" ? bad : 0.3, Baseline = v.Id == "v2" ? bad : v.Baseline, Tracks = 640 })],
            Solution = solution with { Projectors = [.. solution.Projectors.Select((p, j) => p with { RmsPx = projectors[j].RmsPx })] },
        };
    }

    /// <summary>A projector that did not solve has no error, whatever its solve came back with, and the receipt of an apply says none.</summary>
    [Fact]
    public async Task AProjectorThatDidNotSolveHasNoErrorInTheReceipt()
    {
        var kit = TwoPlaces("curve", 0.15);
        var taken = kit.Taken();
        var rig = new OpsRig(project: kit.Project);
        try
        {
            rig.Scanner.Remember(taken with
            {
                Solution = taken.Solution with { Projectors = [taken.Solution.Projectors[0], taken.Solution.Projectors[1] with { Solved = false, RmsPx = double.NaN }] },
            });
            var applied = JsonDocument.Parse(await rig.Ok("SCAN APPLY " + Scan)).RootElement.GetProperty("projectors").EnumerateArray().ToArray();
            Assert.True(applied[0].GetProperty("applied").GetBoolean() && applied[0].TryGetProperty("rmsPx", out _));
            Assert.False(applied[1].GetProperty("solved").GetBoolean() || applied[1].TryGetProperty("rmsPx", out _));
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }
}
