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

    private static ScanJudgement Judge(Correspondence[] pairs, bool guessed = false) =>
        ScanDoubt.IntoModel(guessed, Camera, Projector, SolveLocks.Shift, pairs);

    [Fact]
    public void AnErrorNeighboursShareIsADoubtAndOneEachPairHasOfItsOwnIsNot()
    {
        var noise = new Pcg32(5);
        var noisy = Judge(Wall(200, 150, _ => new Vec2d(noise.NextGaussian(), noise.NextGaussian()) * 0.5));
        Assert.Empty(noisy.Doubt);
        var parted = Judge(Wall(120, 90, p => new Vec2d(p.X > 0 ? 0.5 : -0.5, 0)));
        Assert.Equal([ScanDoubt.Disagrees], parted.Doubt.Select(d => d.Reason));
        Assert.Equal(0.5, parted.SharedPx, 2);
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
        var far = ScanDoubt.IntoModel(false, wide, Projector, SolveLocks.Shift, pairs);
        Assert.InRange(far.Tiles, near.Tiles / 2, near.Tiles * 2);
        Assert.Equal(near.Doubt, far.Doubt);
        Assert.InRange(far.SharedPx / near.SharedPx, 0.8, 1.25);
    }

    [Fact]
    public void AFinishedScansWordsGiveBackWhatItTookAsGiven()
    {
        var alone = ScanDoubt.Given(false, false, ["Left", "Right"]);
        Assert.Equal("taken as given: the camera's zoom and lens, no lens shift for Left, Right, as none is typed — a mistake there may not show", alone);
        Assert.Equal("taken as given: the lens shift as typed — a mistake there may not show", ScanDoubt.Given(false, true, []));
        Assert.Equal("taken as given: the model, the camera's zoom and lens, and where the camera stands and aims — a mistake there may not show", ScanDoubt.Given(true, false, ["Left"]));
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
