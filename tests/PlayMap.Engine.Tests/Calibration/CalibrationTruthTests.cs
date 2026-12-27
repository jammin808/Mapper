using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Engine.Scanning;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>A scan judged against pictures and a truth PlayMap did not make (tests/fixtures/calibration-truth): its own simulators share
/// the solver's camera model and ray caster, so a mistake both make would never show there. An answer that says "solved" and names no
/// doubt is right to half a projector pixel.</summary>
public sealed class CalibrationTruthTests(TruthFixture scans, ITestOutputHelper output) : IClassFixture<TruthFixture>
{
    [Fact]
    public void WhatAScanReadsHoldsNoTruth()
    {
        Assert.Empty(Directory.GetDirectories(scans.Folder));
        Assert.Equal(["box-lens.json", "box-lens.png", "box-moved.png", "box.json", "box.png", "curve.json", "curve.png", "flat.json", "flat.png", "square.json", "square.png"],
            Directory.GetFiles(scans.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        foreach (var file in Directory.GetFiles(scans.Folder, "*.json"))
            Assert.DoesNotContain("AsBuilt", File.ReadAllText(file), StringComparison.Ordinal);
    }

    public static TheoryData<string, bool, string> Right => new()
    {
        { "box", false, "dark" }, { "box", true, "dark" },
        { "curve", false, "dark" }, { "curve", true, "dark" },
        { "box-lens", false, "dark" }, { "box-lens", true, "dark" },
        { "box", false, "lit" }, { "box", true, "lit" },
        { "curve", false, "lit" }, { "curve", true, "lit" },
        { "flat", true, "dark" },
    };

    [Theory]
    [MemberData(nameof(Right))]
    public void AScanThatCanBeSolvedIsRight(string set, bool intoModel, string room)
    {
        var verdict = Judge(new TruthCase(set) { IntoModel = intoModel, Room = room == "lit" ? TruthRoom.Lit : TruthRoom.Dark }, out var scan);
        Assert.True(verdict.Right, verdict.ToString());
        // A solver that doubts everything is as little use as one that doubts nothing.
        Assert.Empty(scan.Solution.Projectors[0].Doubt!);
    }

    /// <summary>Points off one plane fix the lens shift with the rest, so a shift nobody typed does no harm into a model.</summary>
    [Fact]
    public void AModelFindsALensShiftNobodyTyped()
    {
        var verdict = Judge(new TruthCase("box") { IntoModel = true, ShiftTold = false }, out var scan);
        Assert.True(verdict.Right, verdict.ToString());
        Assert.Empty(scan.Solution.Projectors[0].Doubt!);
    }

    private TruthVerdict Judge(TruthCase of, out ScanOutcome scan)
    {
        scan = scans.Scan(of);
        var verdict = new TruthJudge(of.Set).Judge(scan.Solution, of.IntoModel);
        output.WriteLine($"{of}: {verdict}");
        output.WriteLine(scan.Solution.Projectors[0].Words);
        return verdict;
    }

    // ---- the judge itself ----

    /// <summary>The perfect answer passes, and each of these does not: a judge that could not say no would prove nothing. A flat wall is
    /// its own mirror image, so the mirrored answer is the box's.</summary>
    [Theory]
    [InlineData("moved", true)]
    [InlineData("mirrored", false)]
    [InlineData("mirrored", true)]
    [InlineData("half a pixel", false)]
    [InlineData("half a pixel", true)]
    [InlineData("Y and Z swapped", false)]
    [InlineData("Y and Z swapped", true)]
    [InlineData("scaled", true)]
    public void TheJudgeRefusesAWrongAnswer(string wrong, bool intoModel)
    {
        var judge = new TruthJudge("box");
        var perfect = judge.Perfect();
        var right = judge.Judge(perfect, intoModel);
        output.WriteLine($"perfect: {right}");
        Assert.True(right is { Right: true, PictureWorst: < 0.01, NearerP95: < 0.01, ShapeP95: < 1e-5 }, right.ToString());

        var said = judge.Judge(wrong switch
        {
            "moved" => Changed(perfect, p => p + new Vec3d(0.02, 0, 0)),
            "mirrored" => Changed(perfect, p => new Vec3d(-p.X, p.Y, p.Z)),
            "Y and Z swapped" => Changed(perfect, p => p with { Y = p.Z, Z = p.Y }),
            "scaled" => Changed(perfect, p => p * 1.05),
            _ => perfect with
            {
                Projectors = [perfect.Projectors[0] with
                {
                    Intrinsics = perfect.Projectors[0].Intrinsics with { Cx = perfect.Projectors[0].Intrinsics.Cx - 0.5, Cy = perfect.Projectors[0].Intrinsics.Cy - 0.5 },
                }],
            },
        }, intoModel);
        output.WriteLine($"{wrong}: {said}");
        Assert.False(said.Right, said.ToString());
    }

    /// <summary>The whole answer with every place in it changed: the cloud's points, and the projector where it stands and as it is
    /// turned. A change that is a mirror leaves the projector's axes left-handed, which no pose can say, so it is turned as near as one can.</summary>
    private static ScanSolution Changed(ScanSolution answer, Func<Vec3d, Vec3d> change)
    {
        var p = answer.Projectors[0];
        var axes = p.Pose.CameraToWorld;
        Vec3d Way(Vec3d v) => (change(axes * v) - change(Vec3d.Zero)).Normalized();
        var pose = new Pose(change(p.Pose.Position), Mat3d.FromColumns(Way(Vec3d.UnitX), Way(Vec3d.UnitY), Way(Vec3d.UnitZ)).NearestRotation().ToRotationVector());
        var cloud = answer.Cloud!;
        return answer with
        {
            Projectors = [p with { Pose = pose }],
            Cloud = new PointCloud([.. cloud.Points.Select(x => PointCloud.IsValid(x) ? change(x) : x)], gridWidth: cloud.GridWidth, gridHeight: cloud.GridHeight),
        };
    }
}
