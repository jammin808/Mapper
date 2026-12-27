using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Phone;
using PlayMap.Core.Scan;
using PlayMap.Engine.Scanning;
using PlayMap.Engine.Tests.Phone;
using PlayMap.Media.Stills;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests;

/// <summary>
/// Somebody knocks the camera's stand, or a projector, between the columns and the rows of a scan: the fit is good and the answer is wrong,
/// so the scan says it, in every place a person or a peer reads it, and a scan nobody touched says nothing. Through the engine's own verbs,
/// the simulator knocked in the middle of its patterns.
/// </summary>
public sealed class ScanMovedTests(ITestOutputHelper output)
{
    private const string Room = "cm_room";
    private const string Left = "pj00000001";

    /// <summary>The first pattern after the columns: what was read before it and after it were read from two places.</summary>
    private static int AfterTheColumns(int width, int height, ScanMode mode) =>
        ScanPlan.Create(width, height, new ScanPlanOptions { Mode = mode }).Frames.Where(f => f.Axis == ScanAxis.Columns).Max(f => f.Index) + 1;

    private static SimDevice Shoved(SimDevice device, double mm) => ScanSimulator.Bump(device, Vec3d.Zero, new Vec3d(mm / 1000, 0, 0));

    /// <summary>One calibrated camera and one projector in the floor-and-box room.</summary>
    private static OpsRig OneProjector(Func<string, SimulatedKnock?>? knock)
    {
        var prior = new Projector(Left, "Left", Intrinsics.FromThrowRatio(256, 160, 1.4), LensDistortion.None,
            Pose.LookAt(new Vec3d(0.1, 1.5, 2.3), new Vec3d(0, 0.2, 0), Vec3d.UnitY), 0, "#FF8800", false, [], SolveLocks.None, 0);
        var truth = new SimulatedRig("floor-and-box", 480, 360, [prior.Intrinsics]).Camera;
        var project = Project.CreateDefault("Knocked").WithStage(s => s with
        {
            Projectors = [prior],
            Cameras = [new CameraRig(Room, "Room camera", CameraSourceKind.Simulated, "floor-and-box", truth.Intrinsics, truth.Lens, truth.Pose, true)],
        });
        return new OpsRig(project: project, scan: new ScanRunnerOptions { SimulatedKnock = (view, _) => knock?.Invoke(view) });
    }

    private static SimulatedKnock Knock(string what, int from, double mm = 40) => what == "projector"
        ? new SimulatedKnock(from) { Projector = p => Shoved(p, mm) }
        : new SimulatedKnock(from) { Camera = c => Shoved(c, mm) };

    private static List<JsonElement> Views(OpsRig rig, string id)
    {
        var reply = JsonDocument.Parse(rig.Ok("SCAN VIEWS " + id).GetAwaiter().GetResult()).RootElement;
        return [.. reply.GetProperty("views").EnumerateArray()];
    }

    private static string WordsOf(JsonElement view) => view.GetProperty("words").GetString()!;

    [Theory]
    [InlineData("projector")]
    [InlineData("camera")]
    public async Task AKnockBetweenTheColumnsAndTheRowsIsKeptWithTheViewAndSaid(string what)
    {
        var rig = OneProjector(_ => Knock(what, AfterTheColumns(256, 160, ScanMode.Fast)));
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {Room} {Left} MODE FAST");
            var row = Assert.Single(Assert.Single(rig.Scanner.Find(id)!.Captured).Stillness);
            output.WriteLine(row.ToString());
            output.WriteLine(rig.Scanner.View!.Message);
            Assert.Equal((Left, ScanStillness.Moved), (row.ProjectorId, row.Answer));
            Assert.InRange(row.ProjectorPx, 1.5, 15);
            Assert.StartsWith("the camera or the projector moved about ", row.Words, StringComparison.Ordinal);
            Assert.Equal(row.Words, WordsOf(Assert.Single(Views(rig, id))));
            Assert.Equal(row.Words, WordsOf(Assert.Single(rig.State().GetProperty("scan").GetProperty("views").EnumerateArray())));
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    [Theory]
    [InlineData("FAST")]
    [InlineData("ROBUST")]
    public async Task AScanNobodyTouchedSaysNothing(string mode)
    {
        var rig = OneProjector(null);
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {Room} {Left} MODE {mode}");
            var row = Assert.Single(Assert.Single(rig.Scanner.Find(id)!.Captured).Stillness);
            output.WriteLine(row.ToString());
            Assert.Equal(ScanStillness.Still, row.Answer);
            Assert.InRange(row.ProjectorPx, 0, 0.3);
            Assert.DoesNotContain("moved about", rig.Scanner.View!.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("moved about", WordsOf(Assert.Single(Views(rig, id))), StringComparison.Ordinal);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>The camera knocked while the second projector had its turn, or between the two: both projectors' patterns lie to one side of it,
    /// and each is looked at again only once the last has had its turn.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACameraKnockedAfterTheFirstProjectorsTurnIsSeenOnBoth(bool between)
    {
        var from = between ? 0 : AfterTheColumns(MultiViewScanKit.ProjectorWidth, MultiViewScanKit.ProjectorHeight, ScanMode.Fast);
        var rig = new OpsRig(project: MultiViewScanKit.Project(), scan: new ScanRunnerOptions
        {
            SimulatedKnock = (view, projector) => projector == MultiViewScanKit.Pj2
                ? new SimulatedKnock(from) { Camera = c => MultiViewScanKit.Knocked(c, 4) } : null,
        });
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} {MultiViewScanKit.Pj2} MODE FAST");
            var rows = Assert.Single(rig.Scanner.Find(id)!.Captured).Stillness;
            foreach (var row in rows)
                output.WriteLine(row.ToString());
            Assert.Equal([MultiViewScanKit.Pj1, MultiViewScanKit.Pj2], rows.Select(r => r.ProjectorId));
            Assert.Equal(ScanStillness.Moved, rows[0].Answer);
            Assert.InRange(rows[0].CameraPx, 3, 5);
            // Knocked before its first pattern, the second projector's own pictures were all taken from one place.
            if (!between)
                Assert.InRange(rows[1].CameraPx, 3, 5);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>A move stays with the view it happened in: solved again, given another view, read back from its folder, and gone with the view
    /// that is dropped.</summary>
    [Fact]
    public async Task AMoveStaysWithItsViewUntilTheViewIsDropped()
    {
        var from = AfterTheColumns(MultiViewScanKit.ProjectorWidth, MultiViewScanKit.ProjectorHeight, ScanMode.Fast);
        var rig = new OpsRig(project: MultiViewScanKit.Project(), scan: new ScanRunnerOptions
        {
            SimulatedKnock = (view, projector) => view == "v2" && projector == MultiViewScanKit.Pj1
                ? new SimulatedKnock(from) { Camera = c => MultiViewScanKit.Knocked(c, 4) } : null,
        });
        try
        {
            var line = $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} {MultiViewScanKit.Pj2} MODE FAST";
            var id = await MultiViewScanKit.ScanAsync(rig, line);
            Assert.DoesNotContain("moved about", rig.Scanner.View!.Message, StringComparison.Ordinal);
            await MultiViewScanKit.ScanAsync(rig, line + " INTO " + id);
            var said = rig.Scanner.Find(id)!.Captured.Single(v => v.Id == "v2").StillnessWords;
            output.WriteLine(rig.Scanner.View!.Message);
            Assert.StartsWith("the camera or the projector moved about ", said, StringComparison.Ordinal);
            Assert.Contains($"in view v2 {said} — SCAN DROP it", rig.Scanner.View!.Message, StringComparison.Ordinal);
            var views = Views(rig, id);
            Assert.DoesNotContain("moved about", WordsOf(views[0]), StringComparison.Ordinal);
            Assert.Equal(said, WordsOf(views[1]));

            var back = ScanArchive.Load(rig.Folder, ScanArchive.DataPath(id))!;
            Assert.Equal(rig.Scanner.Find(id)!.Captured.Select(v => v.Stillness.ToArray()), back.Captured.Select(v => v.Stillness.ToArray()));

            var again = JsonDocument.Parse(await rig.Ok($"SCAN SOLVE {id} HOLD {MultiViewScanKit.Pj1}")).RootElement;
            Assert.Contains($"in view v2 {said}", again.GetProperty("words").GetString(), StringComparison.Ordinal);

            var dropped = JsonDocument.Parse(await rig.Ok($"SCAN DROP {id} v2")).RootElement;
            Assert.DoesNotContain("moved about", dropped.GetProperty("words").GetString(), StringComparison.Ordinal);
            Assert.DoesNotContain("moved about", rig.Scanner.Find(id)!.Solution.Words, StringComparison.Ordinal);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>A phone's own check stops the scan for a move of more than a camera pixel; a smaller one passes it, and is said.</summary>
    [Theory]
    [InlineData(0, "still")]
    [InlineData(0.7, "moved")]
    public async Task APhoneMovedLessThanItsCheckStopsForIsSaid(double pixels, string answer)
    {
        await using var rig = await PhoneScanRig.StartAsync();
        await using var phone = await rig.JoinAsync();
        phone.ShiftAfter = CellLocate.Frames + AfterTheColumns(256, 160, ScanMode.Fast);
        phone.MovedTo = rig.CameraMoved(pixels);
        await rig.Ok($"SCAN START {phone.Rig} {Left} MODE FAST");
        var view = await rig.EndedAsync();
        Assert.True(view.State == "done", view.Message);
        output.WriteLine(view.Message);
        var row = Assert.Single(Assert.Single(rig.Runner.Find(view.Id)!.Captured).Stillness);
        output.WriteLine(row.ToString());
        Assert.Equal(answer, row.Answer);
        Assert.InRange(row.CameraPx, pixels - 0.2, pixels + 0.2);
        // The pictures judged are the ones its own check takes: nothing is shown for it that was not shown before.
        Assert.Equal(1 + CellLocate.Frames + ScanPlan.Create(256, 160, new ScanPlanOptions { Mode = ScanMode.Fast }).Count + 1,
            rig.Display.Shown - rig.Display.ShownAgain);
    }

    /// <summary>A photographer whose tripod is moved a little half way through one projector's patterns; and one who shoots two projectors, whose
    /// photos cannot say whether the tripod was moved between them, and who is told so.</summary>
    [Theory]
    [InlineData(1, 0.0)]
    [InlineData(1, 0.7)]
    [InlineData(2, 0.0)]
    public async Task AFolderOfPhotographsIsJudgedToo(int projectors, double pixels)
    {
        var folder = Directory.CreateTempSubdirectory("playmap-knocked-").FullName;
        var pictures = new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
        var from = AfterTheColumns(256, 160, ScanMode.Fast);
        PhoneScanRig? rigRef = null;
        ScanSimulator? moved = null;
        var (shot, patterns) = (0, false);
        void Shoot(PatternCue cue)
        {
            patterns |= cue.Kind == "pattern" && cue.Index >= from;
            var camera = patterns ? moved! : rigRef!.Camera;
            var n = ++shot;
            var path = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"photo-{n:0000}.tif"));
            pictures[path] = camera.RenderRaster(rigRef!.Display.Glass.Now, (ulong)n);
            File.WriteAllBytes(path, [0]);
        }
        try
        {
            await using var rig = await PhoneScanRig.StartAsync(new ScanRunnerOptions
            {
                OpenCamera = r => new FolderCamera(r, new FolderCameraOptions
                {
                    Cued = Shoot,
                    Poll = TimeSpan.FromMilliseconds(20),
                    Read = path => new StillImage(320, 240, pictures[path], null, "test"),
                }),
            }, projectors: projectors);
            rigRef = rig;
            moved = rig.CameraMoved(pixels);
            await FolderCameraTests.AddRigAsync(rig, folder, FolderAdvance.NewFile);
            await rig.Ok($"SCAN START {FolderCameraTests.Rig} {(projectors == 1 ? Left : Left + " pj00000002")} MODE FAST");
            var view = await rig.EndedAsync();
            Assert.True(view.State == "done", view.Message);
            output.WriteLine(view.Message);
            var rows = Assert.Single(rig.Runner.Find(view.Id)!.Captured).Stillness;
            Assert.Equal(projectors, rows.Length);
            Assert.All(rows, row =>
            {
                output.WriteLine(row.ToString());
                Assert.Equal(pixels > 0 ? ScanStillness.Moved : ScanStillness.Still, row.Answer);
            });
            // Said by the message, by what the scan keeps, and as the wizard reads it.
            var beside = projectors > 1 ? "standing still: whether the camera moved between projectors was not checked" : "";
            Assert.Equal(beside, ScanStillness.In(view.Message));
            Assert.Equal(beside, ScanStillness.In(rig.Runner.Find(view.Id)!.Solution.Words));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>A view of an earlier build has no answer: it was never judged, and nobody is told that it stood still or moved. A view another
    /// hand has written is bounded, and what it says that this build does not know was not checked.</summary>
    [Fact]
    public async Task AViewFromBeforeAndAViewAnotherHandWroteSayNothingFalse()
    {
        var rig = OneProjector(null);
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {Room} {Left} MODE FAST");
            var path = Path.Combine(rig.Folder, "scans", id, "views", "v1", "view.json");
            var kept = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
            Assert.NotNull(kept["stillness"]);

            kept.Remove("stillness");
            await File.WriteAllTextAsync(path, kept.ToJsonString());
            var before = Assert.Single(ScanArchive.Load(rig.Folder, ScanArchive.DataPath(id))!.Captured);
            Assert.Empty(before.Stillness);
            Assert.Null(before.Moved);
            Assert.Equal("", before.StillnessWords);

            kept["stillness"] = null;
            await File.WriteAllTextAsync(path, kept.ToJsonString());
            Assert.Empty(Assert.Single(ScanArchive.Load(rig.Folder, ScanArchive.DataPath(id))!.Captured).Stillness);

            var long5000 = new string('x', 5000);
            kept["stillness"] = new System.Text.Json.Nodes.JsonArray([null, .. Enumerable.Range(0, 17).Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
            {
                ["projectorId"] = i == 0 ? null : long5000,
                ["answer"] = "maybe",
                ["cameraPx"] = -3,
                ["projectorPx"] = 1e300,
                ["words"] = long5000,
            })]);
            await File.WriteAllTextAsync(path, kept.ToJsonString());
            var view = Assert.Single(ScanArchive.Load(rig.Folder, ScanArchive.DataPath(id))!.Captured);
            Assert.Equal(ScanViewData.MostStillness, view.Stillness.Length);
            Assert.Null(view.Moved);
            Assert.All(view.Stillness, s =>
            {
                Assert.Equal((ScanStillness.Unchecked, 0.0, 100_000.0), (s.Answer, s.CameraPx, s.ProjectorPx));
                Assert.InRange(s.ProjectorId.Length, 0, 300);
                Assert.Equal(300, s.Words.Length);
            });
            Assert.Equal((0.0, 0.0), (new ViewStillness("p", ScanStillness.Moved, double.NaN, double.PositiveInfinity, "").CameraPx,
                new ViewStillness("p", ScanStillness.Moved, double.NaN, double.PositiveInfinity, "").ProjectorPx));
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }
}
