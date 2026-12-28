using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Calibration;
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
            // Two views are solved as if the projectors had stood still from one to the other, and no picture says whether they did.
            Assert.Equal("standing still: whether a projector moved between the views was not checked", ScanStillness.In(rig.Scanner.View!.Message));
            using (var applied = JsonDocument.Parse(await rig.Ok("SCAN APPLY " + id)))
            {
                foreach (var row in applied.RootElement.GetProperty("projectors").EnumerateArray())
                {
                    Assert.Equal("in view v2 " + said, Doubts(row).First(d => d.Reason == ScanDoubt.Moved).Words.Replace("another projector", "the projector", StringComparison.Ordinal));
                    var score = rig.Engine.Store.Project.FindCalibration(row.GetProperty("snapshot").GetString()!)!.Score;
                    Assert.Contains(score.Grade, new[] { "C", "F" });
                    Assert.Equal($"SCAN DROP {id} v2", score.Terms.Single(t => t.Code == ScoreTermCodes.DenseRms).Fix);
                }
            }
            await rig.Ok("UNDO");
            var views = Views(rig, id);
            Assert.DoesNotContain("moved about", WordsOf(views[0]), StringComparison.Ordinal);
            Assert.Equal(said, WordsOf(views[1]));

            var back = ScanArchive.Load(rig.Folder, ScanArchive.DataPath(id))!;
            Assert.Equal(rig.Scanner.Find(id)!.Captured.Select(v => v.Stillness.ToArray()), back.Captured.Select(v => v.Stillness.ToArray()));

            var again = JsonDocument.Parse(await rig.Ok($"SCAN SOLVE {id} HOLD {MultiViewScanKit.Pj1}")).RootElement;
            Assert.Contains($"in view v2 {said}", again.GetProperty("words").GetString(), StringComparison.Ordinal);

            var dropped = JsonDocument.Parse(await rig.Ok($"SCAN DROP {id} v2")).RootElement;
            Assert.DoesNotContain("moved about", dropped.GetProperty("words").GetString(), StringComparison.Ordinal);
            var left = rig.Scanner.Find(id)!;
            Assert.DoesNotContain("moved about", left.Solution.Words, StringComparison.Ordinal);
            Assert.All(left.Solution.Projectors, p => Assert.DoesNotContain(left.DoubtOf(p) ?? [], d => d.Reason == ScanDoubt.Moved));
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>A view is offered up to be dropped only when that leaves every projector it saw with a view in which nothing moved: with both
    /// views knocked there is none to fall back on, and the words and the score say to scan again.</summary>
    [Fact]
    public async Task AViewNobodyCanDoWithoutIsScannedAgainAndNotDropped()
    {
        var from = AfterTheColumns(MultiViewScanKit.ProjectorWidth, MultiViewScanKit.ProjectorHeight, ScanMode.Fast);
        var rig = new OpsRig(project: MultiViewScanKit.Project(), scan: new ScanRunnerOptions
        {
            SimulatedKnock = (_, projector) => projector == MultiViewScanKit.Pj1 ? new SimulatedKnock(from) { Camera = c => MultiViewScanKit.Knocked(c, 4) } : null,
        });
        try
        {
            var line = $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} {MultiViewScanKit.Pj2} MODE FAST";
            var id = await MultiViewScanKit.ScanAsync(rig, line);
            await MultiViewScanKit.ScanAsync(rig, line + " INTO " + id);
            var message = rig.Scanner.View!.Message;
            output.WriteLine(message);
            var outcome = rig.Scanner.Find(id)!;
            Assert.All(outcome.Captured, v => Assert.Contains($"in view {v.Id} {v.StillnessWords} — scan that view again", message, StringComparison.Ordinal));
            Assert.All(outcome.Solution.Projectors, p => Assert.False(outcome.ScoreInputs(p.ProjectorId)!.DropMoved));

            // Of three views, one knocked, and the only one to see a projector: it goes only where each of its projectors has another.
            ScanViewData View(string name, bool moved, params string[] projectors) => outcome.Captured[0] with
            {
                Id = name, ProjectorIds = [.. projectors], Stillness = moved ? outcome.Captured[0].Stillness : [],
            };
            var (knocked, one, both) = (View("k", true, "a", "b"), View("1", false, "a"), View("2", false, "b", "a"));
            Assert.False(MultiViewScan.CanGo(knocked, [knocked, one]));
            Assert.True(MultiViewScan.CanGo(knocked, [knocked, one, both]));
            Assert.False(MultiViewScan.CanGo(knocked, [knocked, one, both with { Stillness = knocked.Stillness }]));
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

    /// <summary>A phone that shares no motion with its page, moved between the first projector's turn and the second's: every picture of each turn
    /// was taken from one place, and only the first projector looked at once more shows it. More than a camera pixel ends the scan, as in a
    /// turn; less is said.</summary>
    [Theory]
    [InlineData(0, ScanStillness.Still)]
    [InlineData(0.7, ScanStillness.Moved)]
    [InlineData(4, "")]
    public async Task APhoneMovedBetweenTwoProjectorsIsSeen(double pixels, string answer)
    {
        await using var rig = await PhoneScanRig.StartAsync(projectors: 2);
        await using var phone = await rig.JoinAsync();
        phone.ShiftAfter = OnePhoneTurn;
        phone.MovedTo = rig.CameraMoved(pixels);
        await rig.Ok($"SCAN START {phone.Rig} {Left} pj00000002 MODE FAST");
        var view = await rig.EndedAsync();
        output.WriteLine(view.Message);
        if (answer.Length == 0)
        {
            Assert.Equal("failed", view.State);
            Assert.Contains("moved during the view: its tag places ", view.Message, StringComparison.Ordinal);
            Assert.Empty(rig.Engine.Store.Project.Stage.Scans);
            return;
        }
        Assert.True(view.State == "done", view.Message);
        var outcome = rig.Runner.Find(view.Id)!;
        var rows = Assert.Single(outcome.Captured).Stillness;
        foreach (var row in rows)
            output.WriteLine(row.ToString());
        Assert.Equal([answer, ScanStillness.Still], rows.Select(r => r.Answer));
        Assert.InRange(rows[0].CameraPx, pixels - 0.2, pixels + 0.2);
        Assert.All(outcome.Solution.Projectors.Where(p => p.Solved), p => Assert.Equal(pixels > 0, outcome.DoubtOf(p)?.Any(d => d.Reason == ScanDoubt.Moved) == true));
        Assert.DoesNotContain("not checked", view.Message, StringComparison.Ordinal);
        Assert.Equal(0, phone.Stucks);
        // Two turns, and two pictures more for the one that waited.
        Assert.Equal(2 * OnePhoneTurn + 2, phone.Cues);
    }

    /// <summary>What a phone is asked in one projector's turn: the marks, the patterns, and the first marks again.</summary>
    private static readonly int OnePhoneTurn = CellLocate.Frames + ScanPlan.Create(256, 160, new ScanPlanOptions { Mode = ScanMode.Fast }).Count + 1;

    /// <summary>A phone that answers no more once its patterns are taken costs the scan nothing but that look, and the scan says so.</summary>
    [Fact]
    public async Task APhoneThatDoesNotLookAgainIsSaidNotToHave()
    {
        await using var rig = await PhoneScanRig.StartAsync(new ScanRunnerOptions { PatternTimeout = TimeSpan.FromSeconds(1) }, projectors: 2);
        await using var phone = await rig.JoinAsync();
        phone.SilentAfter = 2 * OnePhoneTurn;
        await rig.Ok($"SCAN START {phone.Rig} {Left} pj00000002 MODE FAST");
        var view = await rig.EndedAsync();
        Assert.True(view.State == "done", view.Message);
        output.WriteLine(view.Message);
        Assert.Equal([ScanStillness.Still, ScanStillness.Still], Assert.Single(rig.Runner.Find(view.Id)!.Captured).Stillness.Select(r => r.Answer));
        Assert.StartsWith("standing still: whether the camera moved between projectors was not checked: Pixel 8 could not take the last look: it said nothing for 1 s",
            ScanStillness.In(view.Message), StringComparison.Ordinal);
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

    private static List<(string Reason, string Words)> Doubts(JsonElement projector) => projector.TryGetProperty("doubt", out var doubt)
        ? [.. doubt.EnumerateArray().Select(d => (d.GetProperty("reason").GetString()!, d.GetProperty("words").GetString()!))] : [];

    /// <summary>The fit of a knocked scan is no worse than a still one's, so nothing but this check knows: the scan is done and may be applied,
    /// says so to everybody who reads it, and is never better than C.</summary>
    [Theory]
    [InlineData("projector")]
    [InlineData("camera")]
    [InlineData("")]
    public async Task AKnockedScanIsInDoubtForEveryReaderAndNeverBetterThanC(string what)
    {
        var rig = OneProjector(_ => what.Length == 0 ? null : Knock(what, AfterTheColumns(256, 160, ScanMode.Robust)));
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {Room} {Left} MODE ROBUST");
            var outcome = rig.Scanner.Find(id)!;
            var solved = Assert.Single(outcome.Solution.Projectors);
            var (off, degrees) = ScanRunner.PoseError(solved.Pose, outcome.Truth.Single(t => t.Id == Left).Pose);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{off * 1000:0.0} mm, {degrees:0.000}°, {solved.RmsPx:0.000} px"));
            var message = rig.State().GetProperty("scan").GetProperty("message").GetString()!;
            output.WriteLine(message);
            using var applied = JsonDocument.Parse(await rig.Ok("SCAN APPLY " + id));
            var row = applied.RootElement.GetProperty("projectors")[0];
            var score = row.GetProperty("score");
            output.WriteLine(score.GetProperty("words").GetString());
            var words = "the camera or the projector moved about ";
            if (what.Length == 0)
            {
                Assert.DoesNotContain(words, message, StringComparison.Ordinal);
                Assert.Empty(Doubts(row));
                Assert.Contains(score.GetProperty("grade").GetString(), new[] { "A", "B" });
                return;
            }
            Assert.Contains("in doubt: Left — " + words, message, StringComparison.Ordinal);
            var first = Doubts(row)[0];
            Assert.Equal(ScanDoubt.Moved, first.Reason);
            Assert.StartsWith(words, first.Words, StringComparison.Ordinal);
            Assert.Contains(first.Words, applied.RootElement.GetProperty("words").GetString(), StringComparison.Ordinal);
            Assert.Contains(score.GetProperty("grade").GetString(), new[] { "C", "F" });
            Assert.Contains(first.Words, score.GetProperty("words").GetString(), StringComparison.Ordinal);
            Assert.Contains(rig.Engine.Journal.Recent(200), r => r.Line?.StartsWith("SCAN APPLY", StringComparison.Ordinal) == true && r.Text.Contains(first.Words, StringComparison.Ordinal));

            // The scan read back from its folder alone says the same, and in no other words.
            var back = ScanArchive.Load(rig.Folder, ScanArchive.DataPath(id))!;
            Assert.Equal(outcome.DoubtOf(solved), back.DoubtOf(back.Solution.Projectors[0]));
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>One projector of two is knocked: the two were solved together, so both are in doubt, each in words that fit it.</summary>
    [Fact]
    public async Task AProjectorKnockedInItsTurnLeavesBothInDoubt()
    {
        var from = AfterTheColumns(MultiViewScanKit.ProjectorWidth, MultiViewScanKit.ProjectorHeight, ScanMode.Fast);
        var rig = new OpsRig(project: MultiViewScanKit.Project(), scan: new ScanRunnerOptions
        {
            SimulatedKnock = (_, projector) => projector == MultiViewScanKit.Pj2 ? new SimulatedKnock(from) { Projector = p => Shoved(p, 30) } : null,
        });
        try
        {
            var id = await MultiViewScanKit.ScanAsync(rig, $"SCAN START {MultiViewScanKit.Camera} {MultiViewScanKit.Pj1} {MultiViewScanKit.Pj2} MODE FAST");
            var outcome = rig.Scanner.Find(id)!;
            Assert.Equal([ScanStillness.Still, ScanStillness.Moved], Assert.Single(outcome.Captured).Stillness.Select(s => s.Answer));
            using var applied = JsonDocument.Parse(await rig.Ok("SCAN APPLY " + id));
            var said = applied.RootElement.GetProperty("projectors").EnumerateArray().Select(p => Doubts(p).Single(d => d.Reason == ScanDoubt.Moved).Words).ToList();
            output.WriteLine(string.Join("\n", said));
            Assert.StartsWith("the camera or another projector moved about ", said[0], StringComparison.Ordinal);
            Assert.StartsWith("the camera or the projector moved about ", said[1], StringComparison.Ordinal);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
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
            var whole = ScanArchive.Load(rig.Folder, ScanArchive.DataPath(id))!;
            Assert.Empty(whole.DoubtOf(whole.Solution.Projectors[0]) ?? []);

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
