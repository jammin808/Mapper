using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Mapping;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Calibration;

/// <summary>What the doubt is worked out from, on pairs made up for it: the scans it was made for are judged in the engine's tests,
/// against pictures PlayMap did not make.</summary>
public class ScanDoubtTests
{
    private static readonly DeviceView Camera = new(Intrinsics.FromFieldOfView(320, 240, 46), LensDistortion.None,
        Pose.LookAt(new Vec3d(-1.5, 1.7, 4.8), new Vec3d(0, 1.4, 0), Vec3d.UnitY));

    private static readonly DeviceView Projector = new(Intrinsics.FromThrowRatio(256, 160, 1.45, 0, 0.15), LensDistortion.None,
        Pose.LookAt(new Vec3d(0.7, 1.1, 4.2), new Vec3d(0.1, 1.35, 0), Vec3d.UnitY));

    /// <summary>Points on a wall bent once down its middle, so that everything about the projector can be told, each with the pixel that
    /// lights it moved by <paramref name="moved"/>.</summary>
    private static Correspondence[] Wall(int across, int down, Func<Vec3d, Vec2d> moved)
    {
        var pairs = new List<Correspondence>();
        for (var y = 0; y < down; y++)
            for (var x = 0; x < across; x++)
            {
                var at = new Vec3d(-1.3 + 2.6 * x / (across - 1), 0.5 + 1.8 * y / (down - 1), 0);
                at = at with { Z = Math.Abs(at.X) * 0.8 };
                pairs.Add(new Correspondence(at, Projector.Project(at)!.Value + moved(at)));
            }
        return [.. pairs];
    }

    /// <summary>The projector as the solve finds it from the pairs, which is what a scan's doubt is asked of.</summary>
    private static PoseSolution Solved(Correspondence[] pairs) =>
        PoseSolver.Solve(pairs, Projector.Intrinsics, Projector.Lens, new() { Locks = SolveLocks.Shift | SolveLocks.Distortion, OutlierThresholdPx = 3 });

    private static ScanJudgement Judge(Correspondence[] pairs, bool guessed = false, DeviceView? camera = null)
    {
        var solved = Solved(pairs);
        return ScanDoubt.IntoModel(guessed, camera ?? Camera, new DeviceView(solved.Intrinsics, solved.Lens, solved.Pose), SolveLocks.Shift, pairs, solved.Inliers);
    }

    [Fact]
    public void AnErrorNeighboursShareIsADoubtAndOneEachPairHasOfItsOwnIsNot()
    {
        for (var draw = 1UL; draw <= 50; draw++)
        {
            var noise = new Pcg32(draw);
            var noisy = Judge(Wall(120, 90, _ => new Vec2d(noise.NextGaussian(), noise.NextGaussian()) * 0.5));
            Assert.True(noisy.Doubt.Count == 0, $"draw {draw}: {noisy}");
        }
        // With no noise, all that is left of the pairs once they are solved is what neighbours share.
        var halves = Wall(120, 90, p => new Vec2d(p.X > 0 ? 0.5 : -0.5, 0));
        var parted = Judge(halves);
        Assert.Equal([ScanDoubt.Disagrees], parted.Doubt.Select(d => d.Reason));
        Assert.InRange(parted.SharedPx / Solved(halves).RmsPx, 0.8, 1.1);
    }

    /// <summary>A solve made from some of the pairs is a little way from what all of them say. How far is known, so a sound answer is not doubted
    /// for it, and one it has carried off is.</summary>
    [Fact]
    public void WhatTheSolveLeftUndoneCountsAsItIs()
    {
        var pairs = Wall(120, 90, _ => Vec2d.Zero);
        bool[] all = [.. pairs.Select(_ => true)];
        ScanJudgement At(double zoom) => ScanDoubt.IntoModel(false, Camera,
            Projector with { Intrinsics = Projector.Intrinsics with { Fx = Projector.Intrinsics.Fx * zoom, Fy = Projector.Intrinsics.Fy * zoom } }, SolveLocks.Shift, pairs, all);
        var (near, off) = (At(1.001), At(1.01));
        Assert.True(near.Doubt.Count == 0 && near.SharedPx < 0.01, near.ToString());
        Assert.Equal([ScanDoubt.Disagrees], off.Doubt.Select(d => d.Reason));
        // Nothing but the zoom is off, so the picture's edge is out by that share of its half width.
        Assert.InRange(off.WallPx / near.WallPx, 9, 11);
    }

    /// <summary>A zoom told loosely on a wall that is bent is not blamed on a flat one.</summary>
    [Fact]
    public void ALooseZoomIsCalledAFlatWallsOnlyOnAFlatWall()
    {
        var loose = Judge(Wall(120, 90, p => new Vec2d(p.X > 0 ? 0.13 : -0.13, 0)));
        Assert.True(loose.WallPx < ScanDoubt.LimitPx && loose.NearerPx > ScanDoubt.LimitPx, loose.ToString());
        Assert.Equal([ScanDoubt.Zoom], loose.Doubt.Select(d => d.Reason));
        Assert.StartsWith("zoom and distance are not known well enough", loose.Doubt[0].Words, StringComparison.Ordinal);
        Assert.DoesNotContain("flat", loose.Doubt[0].Words, StringComparison.Ordinal);
    }

    /// <summary>What stands on the stage and not in its model is thrown out by the solve, and the doubt says where the camera sees it. Where the
    /// rest does not agree either, no one place is to blame.</summary>
    [Theory]
    [InlineData(0, "the picture's bottom left, as the camera sees it, disagrees with the rest: something there is not in the stage's model")]
    [InlineData(0.5, "part of the picture disagrees with the rest: ")]
    public void SomethingTheModelHasNotIsSaidWhereItIs(double parted, string words)
    {
        static bool Lectern(Vec3d at) => at is { X: < -0.4, Y: < 1.2 };
        var judged = Judge(Wall(120, 90, p => Lectern(p) ? new Vec2d(14, 3) : new Vec2d(p.X > 0 ? parted : -parted, 0)));
        Assert.Equal([ScanDoubt.Disagrees], judged.Doubt.Select(d => d.Reason));
        Assert.StartsWith(words, judged.Doubt[0].Words, StringComparison.Ordinal);
        Assert.Contains("the stage's model", judged.Doubt[0].Words, StringComparison.Ordinal);
    }

    /// <summary>Twice the pairs say nothing new of an error they all share, so the doubt does not fade as a camera's pixels grow.</summary>
    [Fact]
    public void MorePairsDoNotShrinkTheReachOfASharedError()
    {
        double Reach(int across, int down)
        {
            var points = Wall(across, down, _ => Vec2d.Zero).Select(p => p.World).ToArray();
            return SolveUncertaintyAnalysis.Reach(Projector, SolveLocks.Shift, points, points)!.Value;
        }
        var few = Reach(30, 20);
        Assert.InRange(Reach(120, 80) / few, 0.9, 1.1);
        // Left free, the lens shift trades with where the projector aims, and the same error reaches further.
        var wall = Wall(30, 20, _ => Vec2d.Zero).Select(p => p.World).ToArray();
        Assert.True(SolveUncertaintyAnalysis.Reach(Projector, SolveLocks.None, wall, wall) > few);
    }

    /// <summary>An answer nothing could be asked of is not one that has no doubt.</summary>
    [Fact]
    public void TooFewPairsAreADoubtOfTheirOwn()
    {
        var few = Wall(12, 10, _ => Vec2d.Zero);
        Assert.Equal([ScanDoubt.Little], Judge(few).Doubt.Select(d => d.Reason));
        Assert.Equal([ScanDoubt.Camera, ScanDoubt.Little], Judge(few, guessed: true).Doubt.Select(d => d.Reason));
        Assert.Equal([ScanDoubt.Little], Judge([]).Doubt.Select(d => d.Reason));
        Assert.Null(SolveUncertaintyAnalysis.Reach(Projector, SolveLocks.None, [.. few.Take(4).Select(p => p.World)], [few[0].World]));
    }

    /// <summary>What counts is how much of the picture was read and not how much of the camera's view it fills: the same wall, seen from
    /// so far or through so wide a lens that it covers a tenth of the view, is judged by as many tiles.</summary>
    [Fact]
    public void ASmallPictureInTheCameraIsJudgedAsALargeOneIs()
    {
        var pairs = Wall(120, 90, p => new Vec2d(p.X > 0 ? 0.5 : -0.5, 0));
        var wide = Camera with { Intrinsics = Intrinsics.FromFieldOfView(320, 240, 120) };
        var near = Judge(pairs);
        var far = Judge(pairs, camera: wide);
        Assert.InRange(far.Tiles, near.Tiles / 2, near.Tiles * 2);
        Assert.Equal(near.Doubt, far.Doubt);
        Assert.InRange(far.SharedPx / near.SharedPx, 0.8, 1.25);
    }

    [Fact]
    public void AFinishedScansWordsGiveBackWhatItTookAsGiven()
    {
        var alone = ScanDoubt.Given(false, false, true, ["Left", "Right"]);
        Assert.Equal("taken as given: the camera's zoom and lens, no lens shift for Left, Right, as none is typed — a mistake there may not show", alone);
        Assert.Equal("taken as given: the lens shift as the project holds it — a mistake there may not show", ScanDoubt.Given(false, true, true, []));
        Assert.Equal("taken as given: the model, the camera's zoom and lens, where the camera stands and aims — a mistake there may not show", ScanDoubt.Given(true, false, false, []));
        Assert.Equal("taken as given: the model, where the camera stands and aims, no lens shift for Left, as none is typed — a mistake there may not show", ScanDoubt.Given(true, true, true, ["Left"]));
        Assert.Equal(alone, ScanDoubt.GivenIn("sc_1 ready; scaled; " + alone));
        Assert.Equal(alone, ScanDoubt.GivenIn("sc_1 ready; scaled; " + alone + "; in doubt: Left — flat"));
        Assert.Equal("", ScanDoubt.GivenIn("sc_1 ready; in doubt: Left — flat"));
    }

    [Fact]
    public void AFinishedScansMessageGivesItsDoubtBack()
    {
        var doubt = Judge(Wall(120, 90, _ => Vec2d.Zero), guessed: true).Doubt;
        Assert.Equal("in doubt: the camera is not calibrated: zoom and distance are a guess", ScanDoubt.Words(doubt));
        var said = ScanDoubt.WordsOfEach([("Left", doubt), ("Middle", []), ("Right", null), ("Far", doubt)]);
        Assert.Equal("in doubt: Left — the camera is not calibrated: zoom and distance are a guess; Far — the camera is not calibrated: zoom and distance are a guess", said);
        Assert.Equal(said, ScanDoubt.In("sc_1 ready — SCAN APPLY sc_1 puts it on the stage. 4 of 4 projectors solved; " + said));
        Assert.Equal("", ScanDoubt.In("1 of 1 projector solved"));
        Assert.Equal("", ScanDoubt.WordsOfEach([("Middle", []), ("Right", null)]));
        Assert.Equal("", ScanDoubt.Words([]));
        Assert.Equal("", ScanDoubt.Words(null));
    }
}
