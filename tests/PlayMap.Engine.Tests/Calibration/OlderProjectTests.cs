using System.Text.Json;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Storage;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>
/// A project saved when a solve that came to no number was kept as one: it opens, its projector is not solved, and everybody who reads the
/// node (STATE, the context, preflight, the fleet) is answered at once, with no line of the operator's in between.
/// </summary>
public sealed class OlderProjectTests
{
    private const string Pj = "pj00000001";

    private static Project Saved(Projector projector) => Project.CreateDefault("Older").WithStage(s => s with
    {
        Projectors = [projector],
        Scans = [new ScanRecord("sc0000000a", "Scan 1", ScanKind.StructuredLight, 1, null, [Pj], "scans/sc0000000a", null, 0.4375, 640, "")],
    });

    private static Projector Solved() =>
        new(Pj, "Left", Intrinsics.FromThrowRatio(1920, 1080, 1.5), LensDistortion.None, Pose.LookAt(new Vec3d(0, 1.5, 5), new Vec3d(0, 1, 0), Vec3d.UnitY),
            0, "#FF8800", false, [], SolveLocks.None, 0.4375)
        {
            Uncertainty = new SolveUncertainty(0.8125, 0.3, 1.2, 0.004, 0.003, 90, ""),
        };

    [Theory]
    [InlineData("0.4375", "\"NaN\"", false)]
    [InlineData("0.4375", "\"Infinity\"", false)]
    [InlineData("0.8125", "\"NaN\"", true)]
    public async Task EveryReaderIsAnsweredOfAProjectSavedWithNoNumberInIt(string number, string spelt, bool solved)
    {
        var rig = new OpsRig();
        try
        {
            var json = ProjectJson.Serialize(Saved(Solved()));
            Assert.Contains(number, json, StringComparison.Ordinal);
            var show = Path.Combine(rig.Folder, "older.playmap.json");
            DurableFile.WriteAllText(show, json.Replace(number, spelt, StringComparison.Ordinal));
            await rig.Ok("PROJECT OPEN " + show);

            var row = rig.State().GetProperty("stage").GetProperty("projectors").EnumerateArray().Single();
            Assert.Equal((Pj, solved, solved ? 0.44 : 0), (row.GetProperty("id").GetString(), row.GetProperty("solved").GetBoolean(), row.GetProperty("residualPx").GetDouble()));
            Assert.Equal(solved ? JsonValueKind.Null : JsonValueKind.Object, row.GetProperty("uncertainty").ValueKind);
            var context = rig.Context().GetRawText();
            Assert.Contains(solved ? "calibrated, 0.4 px" : "not calibrated", context, StringComparison.Ordinal);
            foreach (var line in new[] { "STATE", "CONTEXT", "PREFLIGHT QUICK WAIT", "FLEET", "GET " + Pj, "GET sc0000000a", "CALIBRATION STATUS" })
            {
                var reply = await rig.Run(line);
                Assert.True(reply.Ok, line + " -> " + reply.Payload);
                Assert.DoesNotContain("NaN", reply.Payload, StringComparison.Ordinal);
                Assert.DoesNotContain("Infinity", reply.Payload, StringComparison.Ordinal);
            }

            // What it is saved as next holds numbers only.
            var again = Path.Combine(rig.Folder, "again.playmap.json");
            await rig.Ok("PROJECT SAVE " + again);
            Assert.DoesNotContain(spelt, File.ReadAllText(again), StringComparison.Ordinal);
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }
}
