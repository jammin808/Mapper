using System.Collections.Immutable;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Model;

/// <summary>
/// An error no solve could work out is no error: the model holds 0 for it (never solved), however it arrives — made, changed, read from a
/// project file that spells it in words, or set by its path — so nobody who reads the model meets one.
/// </summary>
public class SolveErrorNumberTests
{
    public static TheoryData<double> NotAnError => [double.NaN, double.PositiveInfinity, double.NegativeInfinity, -0.4];

    private static Projector Lamp(double residual) =>
        new("pj1", "Left", Intrinsics.FromThrowRatio(1920, 1080, 1.5), LensDistortion.None, Pose.LookAt(new Vec3d(0, 1, -5), Vec3d.Zero, Vec3d.UnitY),
            0, "#FF8800", false, [], SolveLocks.None, residual);

    private static ScanRecord Kept(double residual) =>
        new("sc1", "Scan 1", ScanKind.StructuredLight, 1, "cm1", ["pj1"], "scans/sc1", null, residual, 640, "");

    private static Project Of(Projector projector, ScanRecord scan) =>
        Project.CreateDefault("Show") with { Stage = Stage.Empty with { Projectors = [projector], Scans = [scan] } };

    [Theory]
    [MemberData(nameof(NotAnError))]
    public void AnErrorThatIsNoneIsHeldAsNotSolved(double none)
    {
        Assert.Equal(0, Lamp(none).SolveResidualPx);
        Assert.Equal(0, (Lamp(0.4) with { SolveResidualPx = none }).SolveResidualPx);
        Assert.Equal(Lamp(0), Lamp(none));
        Assert.Equal(0, Kept(none).Residual);
        Assert.Equal(0, (Kept(0.4) with { Residual = none }).Residual);
        Assert.Equal(Kept(0) with { ProjectorIds = [] }, Kept(none) with { ProjectorIds = [] });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1e-6)]
    [InlineData(0.4)]
    [InlineData(37.5)]
    public void AnErrorIsHeldAsItIs(double error)
    {
        Assert.Equal(error, Lamp(error).SolveResidualPx);
        Assert.Equal(error, (Lamp(2) with { SolveResidualPx = error }).SolveResidualPx);
        Assert.Equal(error, (Lamp(error) with { Name = "Right" }).SolveResidualPx);
        Assert.Equal(error, Kept(error).Residual);
        Assert.Equal(error, (Kept(2) with { Residual = error }).Residual);
        var back = ProjectJson.Deserialize(ProjectJson.Serialize(Of(Lamp(error), Kept(error))));
        Assert.Equal((error, error), (back.Stage.Projectors[0].SolveResidualPx, back.Stage.Scans[0].Residual));
        Assert.NotEqual(Lamp(error), Lamp(error + 1));
    }

    [Theory]
    [InlineData("\"NaN\"")]
    [InlineData("\"Infinity\"")]
    [InlineData("\"-Infinity\"")]
    [InlineData("-0.4")]
    public void AFileThatSpellsNoneOpensAndIsKeptAsANumber(string spelt)
    {
        var good = Of(Lamp(0.4375), Kept(0.4375));
        var json = ProjectJson.Serialize(good);
        var file = json.Replace("0.4375", spelt, StringComparison.Ordinal);
        Assert.Contains("\"solveResidualPx\": " + spelt, file, StringComparison.Ordinal);
        Assert.Contains("\"residual\": " + spelt, file, StringComparison.Ordinal);
        var back = ProjectJson.Deserialize(file);
        Assert.Equal((0.0, 0.0), (back.Stage.Projectors[0].SolveResidualPx, back.Stage.Scans[0].Residual));
        // All else is as it was, and the file it is saved to next says 0.
        Assert.Equal(json.Replace("0.4375", "0", StringComparison.Ordinal), ProjectJson.Serialize(back));
        Assert.Equal(0, ProjectJson.SetPath(Lamp(0.4), "solveResidualPx", spelt).SolveResidualPx);
    }

    /// <summary>An uncertainty with a number missing says nothing of the solve: there is none, as before a solve.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void AnUncertaintyWithNoNumberIsNone(int which)
    {
        double[] at = [0.8125, 0.3, 1.2, 0.004, 0.003, 90];
        SolveUncertainty Of6(double[] n) => new(n[0], n[1], n[2], n[3], n[4], n[5], "zoom↔distance");
        var whole = Lamp(0.4) with { Uncertainty = Of6(at) };
        Assert.Equal(Of6(at), whole.Uncertainty);
        Assert.Equal(Of6(at), ProjectJson.Deserialize(ProjectJson.Serialize(Of(whole, Kept(0)))).Stage.Projectors[0].Uncertainty);
        foreach (var none in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var spoilt = at.ToArray();
            spoilt[which] = none;
            Assert.Null((Lamp(0.4) with { Uncertainty = Of6(spoilt) }).Uncertainty);
        }
        if (which == 0)
        {
            var file = ProjectJson.Serialize(Of(whole, Kept(0))).Replace("0.8125", "\"NaN\"", StringComparison.Ordinal);
            Assert.Contains("\"NaN\"", file, StringComparison.Ordinal);
            Assert.Null(ProjectJson.Deserialize(file).Stage.Projectors[0].Uncertainty);
        }
    }

    [Fact]
    public void AScanIsSavedInTheOrderItsReadersKnow()
    {
        using var saved = System.Text.Json.JsonDocument.Parse(ProjectJson.Serialize(Of(Lamp(0.4), Kept(0.4) with { MeshId = "ms1", Notes = "first light" })));
        var scan = saved.RootElement.GetProperty("stage").GetProperty("scans")[0];
        Assert.Equal(["id", "name", "kind", "createdUnixMs", "cameraId", "projectorIds", "dataPath", "meshId", "residual", "points", "notes"],
            scan.EnumerateObject().Select(p => p.Name));
    }
}
