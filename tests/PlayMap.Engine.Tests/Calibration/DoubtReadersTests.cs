using System.Text.Json;
using System.Text.Json.Nodes;
using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>Everybody who reads a scan hears its doubt: SCAN START's end in STATE, scan.json, SCAN APPLY's reply and journal row, the
/// score, preflight, and the next scan through the same camera.</summary>
public sealed class DoubtReadersTests(ITestOutputHelper output)
{
    private const string Words = "the camera is not calibrated: zoom and distance are a guess";

    /// <summary>A room whose camera nobody calibrated: its zoom is typed 5 % too long.</summary>
    private static OpsRig Room()
    {
        var prior = new Projector("pj00000001", "Left", Intrinsics.FromThrowRatio(256, 160, 1.4), LensDistortion.None,
            Pose.LookAt(new Vec3d(0.1, 1.5, 2.3), new Vec3d(0, 0.2, 0), Vec3d.UnitY), 0, "#FF8800", false, [], SolveLocks.None, 0);
        var truth = new Scanning.SimulatedRig("floor-and-box", 320, 240, [prior.Intrinsics]).Camera;
        var guess = truth.Intrinsics with { Fx = truth.Intrinsics.Fx * 1.05, Fy = truth.Intrinsics.Fy * 1.05 };
        var project = Project.CreateDefault("Doubt").WithStage(s => s with
        {
            Projectors = [prior],
            Cameras = [new CameraRig("cm_room", "Room camera", CameraSourceKind.Simulated, "floor-and-box", guess, truth.Lens, truth.Pose, false)],
        });
        return new OpsRig(project: project);
    }

    [Fact]
    public async Task ADoubtedScanIsHeardByEveryReaderAndTheCameraKeepsIt()
    {
        var rig = Room();
        try
        {
            var first = await Scan(rig);
            var message = JsonNode.Parse(rig.Engine.State().Json)!["scan"]!["message"]!.GetValue<string>();
            Assert.Contains("in doubt: Left — " + Words, message, StringComparison.Ordinal);
            var kept = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(rig.Folder, "scans", first, "scan.json")))!["projectors"]![0]!;
            Assert.Equal(ScanDoubt.Camera, kept["doubt"]![0]!["reason"]!.GetValue<string>());

            // Once its surfaces are suggested the message is theirs, and the scan's own words are still in STATE.
            var suggested = await rig.Run("SCAN SUGGEST " + first);
            Assert.True(suggested.Ok, suggested.Payload);
            Assert.Contains("in doubt: Left — " + Words, JsonNode.Parse(rig.Engine.State().Json)!["scan"]!["qualityWords"]!.GetValue<string>(), StringComparison.Ordinal);

            var reply = await rig.Run("SCAN APPLY " + first);
            Assert.True(reply.Ok, reply.Payload);
            using var said = JsonDocument.Parse(reply.Payload!);
            var row = said.RootElement.GetProperty("projectors")[0];
            var last = row.EnumerateObject().Last();
            Assert.Equal("doubt", last.Name);
            Assert.Equal((ScanDoubt.Camera, Words), (last.Value[0].GetProperty("reason").GetString(), last.Value[0].GetProperty("words").GetString()));
            Assert.Contains(Words, said.RootElement.GetProperty("words").GetString(), StringComparison.Ordinal);
            output.WriteLine(row.GetProperty("score").GetProperty("words").GetString());

            // The score: C at best, and no line that solves pins the scan has none of.
            var snap = rig.Engine.Store.Project.FindCalibration(row.GetProperty("snapshot").GetString()!)!;
            Assert.Contains(snap.Score.Grade, new[] { "C", "F" });
            var term = Assert.Single(snap.Score.Terms, t => t.Code == ScoreTermCodes.Conditioning);
            Assert.StartsWith(Words, term.Words, StringComparison.Ordinal);
            Assert.Equal(("", 1.0), (term.Fix, term.Penalty));

            Assert.Contains(rig.Engine.Journal.Recent(200), r => r.Line?.StartsWith("SCAN APPLY", StringComparison.Ordinal) == true && r.Text.Contains(Words, StringComparison.Ordinal));

            // The camera is placed, so a re-solve looks through it; its zoom is still nobody's measure.
            var resolve = await rig.Run("CALIBRATION RESOLVE pj00000001 CAMERA cm_room");
            Assert.DoesNotContain("is not calibrated", resolve.Payload ?? "", StringComparison.Ordinal);
            output.WriteLine("the re-solve said: " + resolve.Payload);
            var camera = rig.Engine.Store.Project.Stage.Cameras.Find("cm_room")!;
            Assert.True(camera is { Calibrated: true, OpticsGuessed: true });

            var second = await Scan(rig);
            Assert.Contains(ScanDoubt.Camera, Doubts(rig, second));

            // A person who has measured it says so, and is believed.
            var clear = await rig.Run("SET cm_room opticsGuessed false");
            Assert.True(clear.Ok, clear.Payload);
            var third = await Scan(rig);
            Assert.DoesNotContain(ScanDoubt.Camera, Doubts(rig, third));
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>A scan kept from before scans were judged names no doubt, and still says that its camera was not calibrated.</summary>
    [Fact]
    public async Task AScanFromBeforeScansWereJudgedLeavesTheZoomGuessed()
    {
        var rig = Room();
        try
        {
            var scan = await Scan(rig);
            var kept = rig.Scanner.Find(scan)!;
            rig.Scanner.Remember(kept with
            {
                Solution = kept.Solution with { Projectors = [.. kept.Solution.Projectors.Select(p => p with { Doubt = null })] },
            });
            var reply = await rig.Run("SCAN APPLY " + scan);
            Assert.True(reply.Ok, reply.Payload);
            Assert.True(rig.Engine.Store.Project.Stage.Cameras.Find("cm_room") is { Calibrated: true, OpticsGuessed: true });
            Assert.Contains(ScanDoubt.Camera, Doubts(rig, await Scan(rig)));
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    private static string[] Doubts(OpsRig rig, string scan) =>
        [.. rig.Scanner.Find(scan)!.Solution.Projectors[0].Doubt!.Select(d => d.Reason)];

    private static async Task<string> Scan(OpsRig rig)
    {
        var before = rig.Engine.Store.Project.Stage.Scans.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var started = await rig.Run("SCAN START cm_room MODE FAST");
        Assert.True(started.Ok, started.Payload);
        Assert.True(await OpsRig.Eventually(() => rig.Engine.Store.Project.Stage.Scans.Any(s => !before.Contains(s.Id))
            && rig.Scanner.Current?.State is "done" or "failed" or "cancelled", 120_000), "the scan never ended");
        Assert.Equal("done", rig.Scanner.Current!.State);
        return rig.Engine.Store.Project.Stage.Scans.Single(s => !before.Contains(s.Id)).Id;
    }

    /// <summary>A project saved before cameras kept this has none of it, and nothing is said.</summary>
    [Fact]
    public void AnOldProjectsCameraIsNotGuessed()
    {
        var text = File.ReadAllText(Path.Combine(Spine.NodeExe.RepoRoot(), "tests", "fixtures", "projects", "round1.playmap.json"));
        Assert.DoesNotContain("opticsGuessed", text, StringComparison.Ordinal);
        var camera = Assert.Single(ProjectJson.Deserialize(text).Stage.Cameras);
        Assert.True(camera is { Calibrated: true, OpticsGuessed: false });
    }
}
