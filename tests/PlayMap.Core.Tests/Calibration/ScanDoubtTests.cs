using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Mapping;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan.MultiView;
using ProjectorCalibration = PlayMap.Core.Calibration.ProjectorCalibration;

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

    /// <summary>What neighbours share weighs more than its size when it runs on across the picture, as what a solve hides of something told wrong does.
    /// Noise never runs on, however rough.</summary>
    [Fact]
    public void WhatRunsOnAcrossThePictureIsADoubtAtHalfTheLimit()
    {
        var smooth = Judge(Wall(120, 90, p => new Vec2d(p.X > 0 ? 0.08 : -0.08, 0)));
        Assert.InRange(smooth.NearerPx, ScanDoubt.LimitPx / 2, ScanDoubt.LimitPx);
        Assert.Equal([ScanDoubt.Disagrees], smooth.Doubt.Select(d => d.Reason));
        Assert.StartsWith("what the answer does not fit runs smoothly across the picture", smooth.Doubt[0].Words, StringComparison.Ordinal);
        var loud = 0;
        for (var draw = 1UL; draw <= 20; draw++)
        {
            var noise = new Pcg32(draw);
            var noisy = Judge(Wall(60, 45, _ => new Vec2d(noise.NextGaussian(), noise.NextGaussian()) * 0.7));
            Assert.True(noisy.NearerPx > ScanDoubt.LimitPx || noisy.Doubt.Count == 0, $"draw {draw}: {noisy}");
            loud += noisy.NearerPx is > ScanDoubt.LimitPx / 2 and <= ScanDoubt.LimitPx ? 1 : 0;
        }
        Assert.InRange(loud, 5, 20);
    }

    /// <summary>A projector solved from what the camera sees of <paramref name="surface"/> (its depth over the camera's picture), as well as can be.</summary>
    private static ProjectorCalibration Alone(Func<Vec2d, double> surface, double zoomSigma = 0.001)
    {
        List<Vec2d> seen = [], lit = [];
        List<Vec3d> points = [];
        var optics = Intrinsics.FromFieldOfView(320, 240, 46);
        var projector = new DeviceView(Intrinsics.FromThrowRatio(256, 160, 1.45), LensDistortion.None, Pose.LookAt(new Vec3d(1.6, 0.3, 0.2), new Vec3d(0, 0, 4.5), -Vec3d.UnitY));
        for (var y = 2.5; y < 240; y += 4)
            for (var x = 2.5; x < 320; x += 4)
            {
                var ray = CameraModel.PixelRayCamera(new Vec2d(x, y), optics, LensDistortion.None);
                var point = ray * (surface(new Vec2d(x / 320 - 0.5, y / 240 - 0.5)) / ray.Z);
                if (projector.Project(point) is not { } at)
                    continue;
                seen.Add(new Vec2d(x, y));
                lit.Add(at);
                points.Add(point);
            }
        return new ProjectorCalibration("P", projector.Intrinsics, projector.Lens, projector.Pose, seen, lit, [.. points], new double[points.Count],
            [.. points.Select(_ => true)], 0, true, true, zoomSigma, "");
    }

    /// <summary>One plane fits two zooms equally well, so a fit however good says nothing of which was found.</summary>
    [Fact]
    public void AFlatWallAloneNeverTellsItsZoomHoweverWellItFits()
    {
        // One over the depth of a plane is linear across the picture.
        double Flat(Vec2d at) => 1 / (0.22 + 0.03 * at.X - 0.02 * at.Y);
        ScanJudgement Of(ProjectorCalibration solved, bool guessed = false) => ScanDoubt.Alone(guessed, solved, solved.InlierCount, true);
        var flat = Of(Alone(Flat));
        Assert.True(Math.Max(flat.NearerPx, flat.ZoomPx) < 0.01, flat.ToString());
        Assert.Equal([ScanDoubt.Zoom], flat.Doubt.Select(d => d.Reason));
        Assert.Contains("the wall is flat", flat.Doubt[0].Words, StringComparison.Ordinal);
        Assert.Equal([ScanDoubt.Camera, ScanDoubt.Zoom], Of(Alone(Flat), guessed: true).Doubt.Select(d => d.Reason));
        // A zoom that was typed and held is not in question, and a wall with something to tell it by tells it.
        Assert.Empty(Of(Alone(Flat, double.NaN)).Doubt);
        Assert.Empty(Of(Alone(at => Flat(at) + 0.4 * at.X * at.X)).Doubt);
    }

    /// <summary>A flat wall's answer can come out with a bent wall and the wrong zoom, and fit. What the camera and the projector saw of the wall
    /// is still what they see of one plane, and that is what is asked; a wall that is bent is not taken for one, however roughly it was read.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(0.15)]
    [InlineData(0.45)]
    public void AFlatWallFoundBentIsAFlatWall(double noise)
    {
        double Bent(Vec2d at) => 4.5 + 2.5 * at.X * at.X;
        var bent = Alone(Bent);
        var draw = new Pcg32(3);
        var lit = (List<Vec2d>)bent.ProjectorPixels;
        for (var i = 0; i < lit.Count; i++)
            lit[i] += new Vec2d(draw.NextGaussian(), draw.NextGaussian()) * noise;
        Assert.DoesNotContain(ScanDoubt.Alone(false, bent, bent.InlierCount, true).Doubt, d => d.Words.Contains("the wall is flat", StringComparison.Ordinal));

        // The same wall found, of pairs a plane gave: along the ray each pair's point is moved to where the plane would be lit.
        var flat = Alone(_ => 4.5);
        var read = flat with { Points = bent.Points };
        lit = (List<Vec2d>)read.ProjectorPixels;
        Assert.Equal(bent.Points.Length, lit.Count);
        for (var i = 0; i < lit.Count; i++)
            lit[i] += new Vec2d(draw.NextGaussian(), draw.NextGaussian()) * noise;
        var judged = ScanDoubt.Alone(false, read, read.InlierCount, true);
        Assert.True(judged.WallPx < ScanDoubt.LimitPx / 2, judged.ToString());
        Assert.Contains("the wall is flat", Assert.Single(judged.Doubt, d => d.Reason == ScanDoubt.Zoom).Words, StringComparison.Ordinal);
        // Held, the zoom is not in question.
        Assert.Empty(ScanDoubt.Alone(false, read with { FocalUncertainty = double.NaN }, read.InlierCount, true).Doubt);
    }

    /// <summary>With no model, neighbours that share an error worth half the limit on the surface are a doubt, and what a right answer leaves
    /// them is none.</summary>
    [Theory]
    [InlineData(0.12, ScanDoubt.Disagrees)]
    [InlineData(0.04, "")]
    public void AnAnswerAloneIsDoubtedAtHalfTheLimitOnTheSurface(double off, string doubt)
    {
        var solved = Alone(at => 4.5 + 8 * at.X * at.X);
        var lit = (List<Vec2d>)solved.ProjectorPixels;
        for (var i = 0; i < lit.Count; i++)
            lit[i] += new Vec2d(0, solved.CameraPixels[i].X < 160 ? off : -off);
        var judged = ScanDoubt.Alone(false, solved, solved.InlierCount, true);
        Assert.True(judged.WallPx < ScanDoubt.LimitPx && judged.NearerPx < ScanDoubt.LimitPx, judged.ToString());
        Assert.Equal(doubt.Length > 0 ? [doubt] : [], judged.Doubt.Select(d => d.Reason));
    }

    /// <summary>A pair that is no number says nothing, and an answer that is no number is not known.</summary>
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void PairsThatAreNoNumbersAreLeftOut(double bad)
    {
        var pairs = Wall(120, 90, _ => Vec2d.Zero);
        var sound = Judge(pairs);
        bool[] all = [.. pairs.Select(_ => true)];
        ScanJudgement Into(DeviceView projector) => ScanDoubt.IntoModel(false, Camera, projector, SolveLocks.Shift, pairs, all);
        pairs[7] = pairs[7] with { Pixel = new Vec2d(bad, 3) };
        pairs[700] = pairs[700] with { World = new Vec3d(0, bad, 0) };
        var judged = Into(Projector);
        Assert.Empty(judged.Doubt);
        Assert.InRange(judged.SharedPx, 0, sound.SharedPx + 0.001);
        Assert.Equal([ScanDoubt.Little], Into(Projector with { Intrinsics = Projector.Intrinsics with { Fx = bad } }).Doubt.Select(d => d.Reason));

        var alone = Alone(at => 4.5 + at.X * at.X);
        alone.Points[9] = new Vec3d(0, bad, 4);
        ((List<Vec2d>)alone.ProjectorPixels)[90] = new Vec2d(bad, bad);
        Assert.Empty(ScanDoubt.Alone(false, alone, alone.InlierCount, true).Doubt);
        Assert.Equal([ScanDoubt.Little], ScanDoubt.Alone(false, alone with { Intrinsics = alone.Intrinsics with { Fx = bad } }, alone.InlierCount, true).Doubt.Select(d => d.Reason));
    }

    /// <summary>An answer of numbers no stage has, finite as they are, is not known, whoever is asked of it, and so is one with no zoom; a
    /// pair of such a number says nothing.</summary>
    [Fact]
    public void AnAnswerNoStageCouldHaveIsNotKnown()
    {
        double[] absurd = [1e160, 1e200, 1e300, -1e200];
        var alone = Alone(at => 4.5 + at.X * at.X);
        var pairs = Wall(120, 90, _ => Vec2d.Zero);
        bool[] all = [.. pairs.Select(_ => true)];
        IEnumerable<DeviceView> Broken(DeviceView d) => absurd.SelectMany<double, DeviceView>(a =>
        [
            d with { Intrinsics = d.Intrinsics with { Fx = a } }, d with { Intrinsics = d.Intrinsics with { Fy = a } }, d with { Intrinsics = d.Intrinsics with { Cx = a } },
            d with { Lens = d.Lens with { K1 = a } }, d with { Lens = d.Lens with { K2 = a } }, d with { Pose = d.Pose with { Position = new Vec3d(a, 0, 0) } },
            d with { Pose = d.Pose with { Position = new Vec3d(0, 0, a) } },
        ]).Append(d with { Intrinsics = d.Intrinsics with { Fx = 0, Fy = 0 } });
        foreach (var d in Broken(alone.View))
            Assert.Equal([ScanDoubt.Little], ScanDoubt.Alone(false, alone with { Intrinsics = d.Intrinsics, Lens = d.Lens, Pose = d.Pose }, alone.InlierCount, true).Doubt.Select(x => x.Reason));
        foreach (var d in Broken(Projector))
            Assert.Equal([ScanDoubt.Little], ScanDoubt.IntoModel(false, Camera, d, SolveLocks.Shift, pairs, all).Doubt.Select(x => x.Reason));
        foreach (var d in Broken(Camera))
            Assert.NotEmpty(ScanDoubt.IntoModel(false, d, Projector, SolveLocks.Shift, pairs, all).Doubt);

        foreach (var a in absurd)
        {
            var some = Alone(at => 4.5 + at.X * at.X);
            some.Points[9] = new Vec3d(a, 0, 4);
            some.Points[12] = new Vec3d(0, 0, Math.Abs(a));
            ((List<Vec2d>)some.ProjectorPixels)[90] = new Vec2d(a, 1);
            ((List<Vec2d>)some.CameraPixels)[95] = new Vec2d(3, a);
            Assert.Empty(ScanDoubt.Alone(false, some, some.InlierCount, true).Doubt);
            Correspondence[] read = [.. pairs];
            read[7] = read[7] with { Pixel = new Vec2d(a, 3) };
            read[700] = read[700] with { World = new Vec3d(0, a, 0) };
            Assert.Empty(ScanDoubt.IntoModel(false, Camera, Projector, SolveLocks.Shift, read, all).Doubt);
            Assert.Null(SolveUncertaintyAnalysis.Of(Projector.Intrinsics, Projector.Lens, Projector.Pose, read, SolveLocks.Shift));
            Assert.Null(SolveUncertaintyAnalysis.Of(Projector.Intrinsics with { Fx = a }, Projector.Lens, Projector.Pose, pairs, SolveLocks.Shift));
        }
    }

    /// <summary>Views solved together tell their camera's zoom when they stand apart and see two projectors' light on more than one plane, by
    /// what their own solve left: the same answer read ten times worse, from one place, by one projector, or of a flat wall, tells nothing
    /// of it.</summary>
    [Theory]
    [InlineData("corner", 2, 3, 0.02, true)]
    [InlineData("corner", 2, 3, 0.2, false)]
    [InlineData("corner", 2, 0.4, 0.002, false)]
    [InlineData("corner", 2, 0, 0.002, false)]
    [InlineData("corner", 1, 3, 0.02, false)]
    [InlineData("flat", 2, 3, 0.002, false)]
    public void OnlyViewsApartOfASurfaceWithReliefMeasureTheZoom(string surface, int lit, double apart, double left, bool measured)
    {
        var aim = new Vec3d(0, 1.4, 0);
        double Depth(double x) => surface == "corner" ? Math.Abs(x) : 0;
        SolvedView View(string id, double x) => new(id, "cm", Pose.LookAt(new Vec3d(x, 1.9, 4.8), aim, Vec3d.UnitY), left, 400, 400);
        SolvedProjector Lit(string id, double x) => new(id, Projector.Intrinsics, LensDistortion.None, Pose.LookAt(new Vec3d(x, 0.8, 4.4), aim, Vec3d.UnitY), false, left, 200, 200, 0, "");
        SolvedProjector[] projectors = [.. new[] { Lit("a", -0.7), Lit("b", 0.8) }.Take(lit)];
        var noise = new Pcg32(5);
        var tracks = new List<SolvedTrack>();
        foreach (var p in projectors)
            for (var i = 0; i < 480 / lit; i++)
            {
                // Where the light lands, a little off along its ray as a solved depth is.
                var x = -1 + 2 * noise.NextDouble();
                var at = new Vec3d(x, 0.7 + 1.4 * noise.NextDouble(), Depth(x));
                tracks.Add(new SolvedTrack(p.Id, p.View.Project(at)!.Value, at + (at - p.Pose.Position) * (0.002 * noise.NextGaussian()), left, 2));
            }
        MultiViewResult solved = new([View("v1", -1.4), View("v2", -1.4 + apart)], [.. projectors], [new SolvedRig("cm", Camera.Intrinsics, LensDistortion.None, false, 0.001)],
            [.. tracks], left, false, [], 9, "");
        Assert.Equal(measured, ScanDoubt.ZoomMeasured(solved, "cm"));
        Assert.False(ScanDoubt.ZoomMeasured(solved, "another"));
        // A kept scan's file may lack any of it, or hold what no solve has.
        Assert.False(ScanDoubt.ZoomMeasured(solved with { Tracks = default }, "cm"));
        Assert.False(ScanDoubt.ZoomMeasured(solved with { Views = default }, "cm"));
        Assert.False(ScanDoubt.ZoomMeasured(solved with { Projectors = default }, "cm"));
        Assert.False(ScanDoubt.ZoomMeasured(solved with { Rigs = default }, "cm"));
        Assert.False(ScanDoubt.ZoomMeasured(solved with { Views = [.. solved.Views, solved.Views[0] with { Id = "v3", RigId = "gone" }] }, "cm"));
        foreach (var bad in new[] { double.NaN, double.PositiveInfinity, 1e200 })
        {
            Assert.False(ScanDoubt.ZoomMeasured(solved with { RmsPx = bad }, "cm"));
            Assert.False(ScanDoubt.ZoomMeasured(solved with { Rigs = [solved.Rigs[0] with { Intrinsics = Camera.Intrinsics with { Fx = bad } }] }, "cm"));
            Assert.False(ScanDoubt.ZoomMeasured(solved with { Views = solved.Views.SetItem(1, solved.Views[1] with { Pose = new Pose(new Vec3d(0, bad, 0), Vec3d.Zero) }) }, "cm"));
            Assert.Equal(measured, ScanDoubt.ZoomMeasured(solved with { Tracks = solved.Tracks.SetItem(3, solved.Tracks[3] with { Point = new Vec3d(bad, 0, 0) }) }, "cm"));
        }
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
