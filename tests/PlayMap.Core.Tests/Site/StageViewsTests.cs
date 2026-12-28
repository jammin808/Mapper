using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;

namespace PlayMap.Core.Tests.Site;

/// <summary>Where the pictures of a stage are taken from: what is framed, which side is the front, and that every corner of the frame is
/// inside each picture. The numbers are worked out beside each test, or by the design's own calculation in another language.</summary>
public sealed class StageViewsTests
{
    private static StageBox Box(double x0, double y0, double z0, double x1, double y1, double z1, bool screen = false) =>
        new(new Vec3d(x0, y0, z0), new Vec3d(x1, y1, z1), screen);

    private static StageBox Screen(double x0, double y0, double z0, double x1, double y1, double z1) => Box(x0, y0, z0, x1, y1, z1, screen: true);

    private static readonly StageBox Deck14 = Box(-7, 0, -3, 7, 0.8, 3);
    private static readonly StageBox Lectern = Box(3.2, 0.8, 1.4, 3.9, 2, 1.9);

    /// <summary>A venue's back wall: 24 m of it.</summary>
    private static readonly StageBox Wall24 = Box(-12, 0, -4, 12, 7, -4);

    private static Viewpoint Eye(Vec3d at, Vec3d target, int width = 1920, int height = 1080, double degrees = 50) =>
        new("vp_seat", "Row F", Intrinsics.FromFieldOfView(width, height, degrees), Pose.LookAt(at, target, Vec3d.UnitY));

    private static StageCameras Cameras(params StageBox[] drawn) => StageViews.Of(drawn) ?? throw new InvalidOperationException("no cameras");

    private static void Near(Vec3d expected, Vec3d actual, double within = 1e-3) =>
        Assert.True(Vec3d.Distance(expected, actual) <= within, $"expected {expected}, got {actual}");

    private static void SameBox(StageBox expected, StageBox actual)
    {
        Near(expected.Min, actual.Min, 1e-9);
        Near(expected.Max, actual.Max, 1e-9);
    }

    /// <summary>The corner that comes nearest to the picture's edge, as a part of half the picture (1 is on the edge), and the depth of the
    /// one nearest to the eye.</summary>
    private static (double Reach, double Nearest) Corners(StageCamera camera, StageBox frame)
    {
        var (reach, nearest) = (0.0, double.MaxValue);
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vec3d((i & 1) == 0 ? frame.Min.X : frame.Max.X, (i & 2) == 0 ? frame.Min.Y : frame.Max.Y, (i & 4) == 0 ? frame.Min.Z : frame.Max.Z);
            nearest = Math.Min(nearest, camera.Pose.WorldToCamera(corner).Z);
            var pixel = CameraModel.Project(corner, camera.Intrinsics, LensDistortion.None, camera.Pose);
            Assert.True(pixel is not null, $"{camera.View}: a corner of the frame is behind the eye");
            reach = Math.Max(reach, Math.Max(Math.Abs(pixel.Value.X - 960) / 960, Math.Abs(pixel.Value.Y - 540) / 540));
        }
        return (reach, nearest);
    }

    [Fact]
    public void AStageOffCentreIsSeenStraightOnFromTheNearestPointThatLeavesTheMargin()
    {
        var cameras = Cameras(Screen(20, 0, -14, 30, 5, -10));

        // Half its width, 5 m, over tan(6°) × 0.92 = 0.0966959 is 51.7085 m; its nearer face stands at z = −10.
        Near(new Vec3d(25, 2.5, 41.7085), cameras.FromFront.Pose.Position);
        Near(-Vec3d.UnitZ, cameras.FromFront.Pose.Forward, 1e-6);
        Assert.Equal(12, cameras.FromFront.Intrinsics.HorizontalFovDegrees, 6);
        Near(new Vec3d(37.9541, 10.7202, 6.5004), cameras.FromOblique.Pose.Position);
        Assert.Equal(40, cameras.FromOblique.Intrinsics.HorizontalFovDegrees, 6);
        // 8 m in front of the frame: 0.8 of its 10 m is as much as 1.5 of its 5 m and more than 4 m.
        Near(new Vec3d(25, 1.7, -2), cameras.FromAudience.Pose.Position);
        Assert.Equal(69.467, cameras.FromAudience.Intrinsics.HorizontalFovDegrees, 3);
        Assert.Equal("+Z", cameras.Front);
        Assert.All(Enum.GetValues<StageView>(), view =>
        {
            var camera = cameras.Of(view);
            Assert.Equal(view, camera.View);
            Assert.Null(camera.ViewpointId);
            Assert.Equal((1920, 1080), (camera.Intrinsics.Width, camera.Intrinsics.Height));
        });
    }

    [Fact]
    public void AComputedCameraDrawsNothingNearerThanAQuarterOfAMetreInFrontOfTheFrame()
    {
        var cameras = Cameras(Screen(20, 0, -14, 30, 5, -10));

        // The nearest corner of the frame stands 51.7085 m, 18.9448 m and 7.839 m from the three eyes.
        Assert.Equal(51.4585, cameras.FromFront.NearM, 1e-3);
        Assert.Equal(18.6948, cameras.FromOblique.NearM, 1e-3);
        Assert.Equal(7.589, cameras.FromAudience.NearM, 1e-3);
    }

    [Fact]
    public void ASurfaceThatIsTurnedIsBoxedWhereItStands()
    {
        // A plane 4 m by 2 m, turned a quarter about the upright and set at (10, 3, −5): its width runs along Z.
        var turned = new Surface("sf_1", "Side", "ms_1", new Transform3(new Vec3d(10, 3, -5), new Vec3d(0, Math.PI / 2, 0), new Vec3d(2, 1, 1)), [],
            SurfaceContent.Empty, 1, [], true, false, "#808080", []);
        var box = StageBox.Of(turned, new Vec3d(-1, -1, 0), new Vec3d(1, 1, 0));

        SameBox(Box(10, 2, -7, 10, 4, -3), box);
        Assert.False(box.Screen);
        Assert.True(StageBox.Of(turned with { Tags = ["Screen"] }, Vec3d.Zero, Vec3d.Zero).Screen);
        Assert.True(StageBox.Of(turned with { Content = SurfaceContent.Empty with { Source = SourceRef.Media("md_1") } }, Vec3d.Zero, Vec3d.Zero).Screen);
    }

    [Fact]
    public void EveryCornerOfTheFrameIsInsideEachPictureByTheMargin()
    {
        var random = new Pcg32(20261227);
        for (var i = 0; i < 4000; i++)
        {
            var size = new Vec3d(random.Range(0.5, 60), random.Range(0.5, 20), random.Range(0.0, 30));
            var middle = new Vec3d(random.Range(-50.0, 50), random.Range(-3.0, 10), random.Range(-50.0, 50));
            var around = random.Range(0, 2 * Math.PI);
            var eye = Eye(middle + new Vec3d(Math.Sin(around), 0, Math.Cos(around)) * 100, middle);
            var cameras = StageViews.Of([new StageBox(middle - size * 0.5, middle + size * 0.5, true)], eye)!;

            // The side the eye is on, and AUDIENCE without it: the same stage turned so that this side is +Z.
            foreach (var camera in new[] { cameras.FromFront, cameras.FromOblique, Cameras(cameras.Frame).FromAudience })
            {
                var frame = camera.View == StageView.Audience ? Cameras(cameras.Frame).Frame : cameras.Frame;
                var (reach, nearest) = Corners(camera, frame);
                Assert.True(reach <= 0.92 + 1e-6, $"{camera.View} {i}: a corner reaches {reach:0.0000} of the half picture ({frame})");
                Assert.True(camera.View == StageView.Audience || reach > 0.92 - 1e-6, $"{camera.View} {i}: it could stand nearer ({reach:0.0000})");
                Assert.Equal(nearest - 0.25, camera.NearM, 6);
            }
        }
    }

    [Fact]
    public void TheDeckAndTheLecternAreFramedAndTheVenuesWallIsNot()
    {
        var cameras = Cameras(Screen(-5, 1.4, -2, 4, 4.6, -2), Screen(-9.5, 1.6, -1.6, -6.6, 3.6, 0.5), Screen(5.6, 1.6, -1.6, 8.5, 3.6, 0.5), Deck14, Lectern,
            Box(-30, 0, -20, 30, 14, 25), Box(-8, 6, 0, 8, 6.4, 0.4));

        SameBox(Box(-9.5, 0, -3, 8.5, 4.6, 3), cameras.Frame);
    }

    [Fact]
    public void TheDeckIsKeptBehindOneSixMetreScreenAndTheHallIsNot()
    {
        var screen = Screen(-3, 1.5, -2, 3, 4.9, -2);

        // 14 m is within 2.5 × 6 m; 24 m and 16 m are not, and the truss at 6.4 m is over 1.25 × 4.9 m as well.
        SameBox(Box(-7, 0, -3, 7, 4.9, 3), Cameras(screen, Deck14, Lectern, Wall24, Box(-8, 6, 0, 8, 6.4, 0.4)).Frame);
        // Width alone would let a hall round a 30 m wall in: its roof keeps it out. The deck stays.
        SameBox(Box(-16, 0, -3, 16, 6, 6), Cameras(Screen(-15, 1, -2, 15, 6, -2), Box(-16, 0, -3, 16, 1, 6), Box(-17, 0, -5, 17, 12, 40)).Frame);
        // And height alone would let a long low wall in: its width keeps it out.
        SameBox(Box(-7, 0, -3, 7, 4.9, 3), Cameras(screen, Deck14, Box(-20, 0, -6, 20, 2, -6)).Frame);
    }

    [Fact]
    public void HeightsAreFromTheFloorUnderTheScreens()
    {
        // The same screen and truss 5 m down: the truss stands 6.4 m over that floor and the screen's top 4.9 m, so it is still left out,
        // and a tower as high as the screen is still in.
        var frame = Cameras(Screen(-3, -5, -2, 3, -0.1, -2), Box(-3, 1, 0, 3, 1.4, 0.4), Box(4, -5, 0, 5, 0.5, 1)).Frame;

        SameBox(Box(-3, -5, -2, 5, 0.5, 1), frame);
    }

    [Fact]
    public void WithNothingShownEverythingDrawnIsFramed() =>
        SameBox(Box(-12, 0, -4, 12, 7, 3), Cameras(Deck14, Lectern, Wall24).Frame);

    [Fact]
    public void AFlatSurfaceAloneIsFramedWithTheFloorUnderIt()
    {
        var cameras = Cameras(Screen(-2, 1, 0, 2, 3, 0));

        SameBox(Box(-2, 0, 0, 2, 3, 0), cameras.Frame);
        // 1.5 m of its 3 m over tan(6°) × 0.92 × 9/16 is 27.5778 m, more than 2 m over tan(6°) × 0.92.
        Near(new Vec3d(0, 1.5, 27.5778), cameras.FromFront.Pose.Position);
        Assert.All(Enum.GetValues<StageView>(), view => Assert.True(Corners(cameras.Of(view), cameras.Frame).Reach <= 0.92 + 1e-6, $"{view}"));
    }

    [Fact]
    public void AStageBelowZeroHasItsFloorThere()
    {
        var cameras = Cameras(Screen(-4, -2, -1, 4, 3, 1));

        Near(new Vec3d(0, 0.5, 46.9631), cameras.FromFront.Pose.Position);
        // The eye is 1.7 m above −2.
        Near(new Vec3d(0, -0.3, 8.5), cameras.FromAudience.Pose.Position);
        Assert.Equal(65.384, cameras.FromAudience.Intrinsics.HorizontalFovDegrees, 3);
    }

    [Fact]
    public void AViewpointBehindTheStageTurnsTheFrontToMinusZ()
    {
        var stage = Screen(-9.5, 0, -3, 9, 4.6, 3);
        var eye = Eye(new Vec3d(3, 1.6, -20), new Vec3d(0, 2, 0));
        var cameras = StageViews.Of([stage], eye)!;

        Assert.Equal("-Z", cameras.Front);
        Near(new Vec3d(-0.25, 2.3, -98.6607), cameras.FromFront.Pose.Position);
        Near(Vec3d.UnitZ, cameras.FromFront.Pose.Forward, 1e-6);
        // The audience's right is −X from behind.
        Near(new Vec3d(-17.5402, 13.2717, -24.693), cameras.FromOblique.Pose.Position);
        // Its own eye and lens, with nothing cut away in front of it.
        Assert.Equal(eye.Pose, cameras.FromAudience.Pose);
        Assert.Equal(eye.Intrinsics, cameras.FromAudience.Intrinsics);
        Assert.Equal((0.0, "vp_seat"), (cameras.FromAudience.NearM, cameras.FromAudience.ViewpointId));

        // From the side: +X, then −X.
        var side = StageViews.Of([Screen(-3, 0, -9, 3, 4.6, 9.5)], Eye(new Vec3d(20, 1.6, 3), Vec3d.Zero))!;
        Assert.Equal("+X", side.Front);
        Near(new Vec3d(98.6607, 2.3, 0.25), side.FromFront.Pose.Position);
        Near(new Vec3d(24.693, 13.2717, -17.0402), side.FromOblique.Pose.Position);
        Assert.Equal("-X", StageViews.Of([stage], Eye(new Vec3d(-20, 1.6, 3), Vec3d.Zero))!.Front);
    }

    [Fact]
    public void AViewpointsLensKeepsItsScaleAndAllItSeesInAPictureOfAnotherShape()
    {
        // A 4:3 viewpoint, 800 × 600: at 1.8 times its size it is 1440 × 1080, with 240 pixels free at each side.
        var eye = Eye(new Vec3d(0, 1.6, 20), Vec3d.Zero, 800, 600);
        var lens = StageViews.Of([Screen(-3, 0, -1, 3, 3, 1)], eye)!.FromAudience.Intrinsics;

        Assert.Equal((1920, 1080), (lens.Width, lens.Height));
        Assert.Equal(lens.Fx, lens.Fy, 9);
        Assert.Equal(eye.Intrinsics.Fx * 1.8, lens.Fx, 9);
        Assert.Equal((960.0, 540.0), (Math.Round(lens.Cx, 9), Math.Round(lens.Cy, 9)));
        var corner = new Vec2d((0 - eye.Intrinsics.Cx) / eye.Intrinsics.Fx, 0);
        Assert.Equal(240, corner.X * lens.Fx + lens.Cx, 9);
    }

    [Fact]
    public void TheAudienceStepsBackWhereTheWidestLensDoesNotHoldTheStage()
    {
        // 12 m high and 30 m deep: at 18 m the near corners are outside 75°. One step of a tenth, 19.8 m, holds them.
        var cameras = Cameras(Screen(-2, 0, -15, 2, 12, 15));

        Near(new Vec3d(0, 1.7, 34.8), cameras.FromAudience.Pose.Position);
        Assert.Equal(71.52, cameras.FromAudience.Intrinsics.HorizontalFovDegrees, 2);
        Assert.True(Corners(cameras.FromAudience, cameras.Frame).Reach <= 0.92 + 1e-6);
    }

    [Fact]
    public void ASmallStageFillsTheAudiencesPictureAsALargeOneDoes()
    {
        // 0.4 m of it, 4 m away: through a lens of 13 degrees.
        var cameras = Cameras(Screen(-0.2, 0.2, 0, 0.2, 0.5, 0.1));

        Assert.Equal(13.0399, cameras.FromAudience.Intrinsics.HorizontalFovDegrees, 4);
        Assert.Equal(4.1, cameras.FromAudience.Pose.Position.Z, 6);
        Assert.Equal(0.92, Corners(cameras.FromAudience, cameras.Frame).Reach, 6);
    }

    [Fact]
    public void ADeckMuchWiderThanItsScreenIsFramedWhole()
    {
        // 12 m of deck is over 2.5 times 4.5 m of screen.
        var screen = Screen(-2.25, 1, -2, 2.25, 3.53, -2);
        var deck = Box(-6, 0, -3, 6, 0.8, 3);
        var cameras = Cameras(screen, deck);

        SameBox(Box(-6, 0, -3, 6, 3.53, 3), cameras.Frame);
        // Half its width, 6 m, over 0.0966959 from its nearer side at z = 3.
        Near(new Vec3d(0, 1.765, 65.0502), cameras.FromFront.Pose.Position);
        // As wide, and a wall; the hall's floor; and a deck of more than five times the screen, which is a hall's.
        SameBox(cameras.Frame, Cameras(screen, deck, Box(-6, 0, -4, 6, 3.4, -4), Box(-9, -0.2, -6, 9, 0, 12), Box(-12, 0, -4, 12, 0.3, 9)).Frame);
    }

    /// <summary>A truss 12 m long over the deck's front edge, 8 m up, and a tower beside the deck.</summary>
    private static readonly StageBox[] Rig = [Box(-6, 7.6, 3.6, 6, 8, 4), Box(-7.6, 0, -1, -7.2, 8, -0.6)];

    [Fact]
    public void TheStagesOwnTrussesAndTowersAreWholeInEveryPicture()
    {
        StageBox[] stage = [Screen(-4, 1.5, -3, 4, 6, -2.9), Deck14, Lectern];
        var (bare, rigged) = (Cameras(stage), Cameras([.. stage, .. Rig]));
        // What is framed is the same, and the cameras stand where the rigging is in the picture too, with nothing of it cut away.
        SameBox(bare.Frame, rigged.Frame);
        SameBox(Box(-7.6, 0, -3, 7, 8, 4), rigged.Rigged);
        foreach (var view in Enum.GetValues<StageView>())
        {
            var (reach, nearest) = Corners(rigged.Of(view), rigged.Rigged);
            Assert.InRange(reach, 0.9, 0.92 + 1e-9);
            Assert.True(nearest > rigged.Of(view).NearM, $"{view} cuts the rigging");
        }
    }

    [Fact]
    public void AHallsWallsAndRoofDoNotCountAsRigging()
    {
        StageBox[] stage = [Screen(-4, 1.5, -3, 4, 6, -2.9), Deck14, Lectern];
        var bare = Cameras(stage);
        // A back wall and a roof wider than the stage, a bar by the doors, and a lamp high over the deck.
        var hall = Cameras([.. stage, Wall24, Box(-12, 9, -4, 12, 9.2, 30), Box(-3, 0, 20, 3, 1.1, 21), Box(-1, 12.5, 0, 1, 13, 1)]);
        SameBox(bare.Rigged, hall.Rigged);
        foreach (var view in Enum.GetValues<StageView>())
            Assert.Equal(bare.Of(view), hall.Of(view));
    }

    [Fact]
    public void WhatStandsFarFromTheScreensIsNotFramed()
    {
        var screen = Screen(-3, 1.5, -2, 3, 4.9, -2);

        // A bar at the far end and a desk at the back, each smaller than the screen; the lectern stands 4 m aside.
        SameBox(Box(-3, 0, -2, 7.5, 4.9, 1), Cameras(screen, Box(7, 0, 0.5, 7.5, 1.2, 1), Box(-2, 0, 28, 2, 1.1, 29), Box(20, 0, 0, 22, 1, 2)).Frame);
        // As far as the screens are wide, and 12 m at the most.
        SameBox(Box(-3, 0, -2, 3, 4.9, 4.4), Cameras(screen, Box(0, 0, 3.9, 1, 1, 4.4), Box(0, 0, 4.1, 1, 1, 5)).Frame);
        SameBox(Box(-15, 0, -2, 15, 6, 11), Cameras(Screen(-15, 1, -2, 15, 6, -2), Box(0, 0, 9.9, 1, 1, 11), Box(0, 0, 10.1, 1, 1, 12)).Frame);
    }

    [Fact]
    public void AStageMeasuredFromFarBelowStandsOnItsOwnFloor()
    {
        // The deck and the screen of a hall on the third floor, in a model measured from the street.
        var cameras = Cameras(Screen(-3, 13.5, -2, 3, 16.9, -2), Box(-7, 12, -3, 7, 12.8, 3));

        SameBox(Box(-7, 12, -3, 7, 16.9, 3), cameras.Frame);
        Assert.Equal(13.7, cameras.FromAudience.Pose.Position.Y, 9);
        // Screens flown over a floor nobody drew: it is at 0 as long as they do not hang far higher than they are high.
        SameBox(Box(-3, 0, -2, 3, 9, -2), Cameras(Screen(-3, 7, -2, 3, 9, -2)).Frame);
        SameBox(Box(-3, 0, -2, 3, 19, -2), Cameras(Screen(-3, 10, -2, 3, 19, -2)).Frame);
    }

    [Fact]
    public void TheEyesStandWhereTheProjectorsAreInThePictureAndCutAwayTheSame()
    {
        StageBox[] stage = [Screen(-3, 0, -2, 3, 4, 2)];
        var (without, with) = (StageViews.Of(stage)!, StageViews.Of(stage, null, [new Vec3d(0, 5, 12), new Vec3d(0, double.NaN, 0), new Vec3d(0, 30, 100)])!);

        Near(new Vec3d(0, 2, 38.7705), without.FromFront.Pose.Position);
        Near(new Vec3d(9.9981, 8.3444, 14.2787), without.FromOblique.Pose.Position);
        // The one at 12 m; the one in the roof 100 m back would put the eye at more than three times the distance.
        Near(new Vec3d(0, 2, 67.1557), with.FromFront.Pose.Position);
        Near(new Vec3d(16.6105, 12.5404, 23.7223), with.FromOblique.Pose.Position);
        // Still a quarter of a metre in front of the stage: a wall between the lamp and it is cut away as before.
        Assert.Equal(64.9057, with.FromFront.NearM, 1e-3);
        Assert.Equal(26.7276, with.FromOblique.NearM, 1e-3);
        Assert.Equal(without.FromAudience, with.FromAudience);
        Assert.Equal(without.Frame, with.Frame);
    }

    [Fact]
    public void ASurfaceOfAPartOfItsModelIsBoxedByThatPart()
    {
        // Two squares of a metre, the second 9 m aside.
        var mesh = new MeshData([0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 10, 0, 0, 11, 0, 0, 11, 1, 0, 10, 1, 0], [], [], [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7]);
        var surface = new Surface("sf_1", "Part", "ms_1", new Transform3(new Vec3d(0, 0, 5), Vec3d.Zero, new Vec3d(2, 2, 2)), [], SurfaceContent.Empty, 1, [], true, false, "#808080", []);

        SameBox(Box(0, 0, 5, 22, 2, 5), StageBox.Of(surface, mesh)!.Value);
        SameBox(Box(20, 0, 5, 22, 2, 5), StageBox.Of(surface with { Faces = [3, 2, 99, -1] }, mesh)!.Value);
        Assert.Null(StageBox.Of(surface with { Faces = [99] }, mesh));
        Assert.Null(StageBox.Of(surface, new MeshData(mesh.Positions, [], [], [])));
    }

    /// <summary>Boxes in one model: each has six sides of its own, whose corners are at the same places.</summary>
    private static MeshData InOne(params StageBox[] boxes)
    {
        var (points, corners) = (new List<float>(), new List<uint>());
        foreach (var box in boxes)
        {
            var one = Primitives.Box();
            corners.AddRange(one.Indices.Select(i => i + (uint)(points.Count / 3)));
            for (var v = 0; v < one.VertexCount; v++)
            {
                var (p, size) = (one.Position(v), box.Max - box.Min);
                points.AddRange([(float)(box.Min.X + (p.X + 0.5) * size.X), (float)(box.Min.Y + (p.Y + 0.5) * size.Y), (float)(box.Min.Z + (p.Z + 0.5) * size.Z)]);
            }
        }
        return new MeshData([.. points], [], [], [.. corners]);
    }

    [Fact]
    public void TheSeparatePiecesOfAModelHaveABoxEach()
    {
        var all = Shown(Vec3d.Zero, 0, new Vec3d(1, 1, 1)) with { Tags = [] };
        StageBox[] pieces = [Box(-7, 0, -3, 7, 1, 3), Box(3, 1.5, 1, 4, 2.5, 2), Box(-20, 0, -9, 20, 12, -8.5)];
        Assert.Equal(pieces.OrderBy(b => b.Min.X), StageBox.PiecesOf(all, InOne(pieces)).OrderBy(b => b.Min.X));
        // One that touches another by a corner is a part of it, and only the triangles a surface draws count.
        Assert.Equal([Box(0, 0, 0, 2, 2, 2)], StageBox.PiecesOf(all, InOne(Box(0, 0, 0, 1, 1, 1), Box(1, 1, 1, 2, 2, 2))));
        Assert.Equal([pieces[1]], StageBox.PiecesOf(all with { Faces = [.. Enumerable.Range(12, 12)] }, InOne(pieces)));
    }

    /// <summary>A drawing with one layer brings the stage in with the hall round it, as one surface.</summary>
    [Fact]
    public void AStageThatCameInAsOneWithItsHallIsFramedByItsPieces()
    {
        var screen = Screen(-3, 1.6, -3.4, 3, 4.975, -3.3);
        StageBox[] stage = [Deck14, Lectern, Box(-6, 5.8, 3.6, 6, 6.2, 4)];
        StageBox[] hall = [Box(-15, 0, -20, 15, 0.05, 25), Box(-15, 0, -8, 15, 10, -7.8), Box(-15, 9.6, -20, 15, 10, 25)];
        // Rows of chairs, the first 1.5 m from the deck.
        var chairs = Enumerable.Range(0, 200).Select(i => Box(-9 + i % 20 * 0.9, 0, 4.5 + i / 20, -8.5 + i % 20 * 0.9, 0.9, 5 + i / 20));
        var alone = Cameras([screen, .. stage]);
        foreach (var rest in new[] { [.. stage, .. hall], (StageBox[])[.. stage, .. hall, .. chairs] })
        {
            var one = rest.Aggregate((a, b) => Box(Math.Min(a.Min.X, b.Min.X), Math.Min(a.Min.Y, b.Min.Y), Math.Min(a.Min.Z, b.Min.Z), Math.Max(a.Max.X, b.Max.X), Math.Max(a.Max.Y, b.Max.Y), Math.Max(a.Max.Z, b.Max.Z)));
            SameBox(alone.Frame, Cameras([.. StageViews.Told([screen, one], () => rest)]).Frame);
        }
        // Where something else is framed already, or nothing is a screen, the boxes are as they were.
        StageBox[] apart = [screen, Deck14, hall[1]];
        Assert.Same(apart, StageViews.Told(apart, () => throw new InvalidOperationException("asked for the pieces")));
        Assert.Same(stage, StageViews.Told(stage, () => throw new InvalidOperationException("asked for the pieces")));
    }

    private static Projector Lamp(Vec3d at, Vec3d to, double throwRatio) => new("pj_1", "Lamp", Intrinsics.FromThrowRatio(1920, 1080, throwRatio), LensDistortion.None,
        Pose.LookAt(at, to, Vec3d.UnitY), 0, "#FF0000", false, [], SolveLocks.None, 0);

    private static Surface Shown(Vec3d at, double turned, Vec3d size, params int[] faces) =>
        new("sf_1", "Screen", "ms_1", new Transform3(at, new Vec3d(0, turned, 0), size), [.. faces], SurfaceContent.Empty, 1, [], true, false, "#808080", ["screen"]);

    /// <summary>Where a projector's lines go from its lens (the picture's corners, from the upper left on), and all round the picture.</summary>
    private static (Vec3d[] Corners, Vec3d[] Round) Ends(StageLight light, Projector lamp) =>
        ([.. light.Lines.Take(4).Select(l => l.To)], [.. light.Lines.Skip(4).SkipLast(2).Select(l => l.From)]);

    [Fact]
    public void AProjectorsLinesGoToWhatItLightsOnATurnedScreen()
    {
        // 4 m wide, turned 45°, its projector square on 7 m away: a lens of 1.75 fills it, one of 1.6 goes 4 % past each edge.
        var (centre, turn) = (new Vec3d(1, 3, -2), Math.PI / 4);
        var (across, normal) = (new Vec3d(Math.Cos(turn), 0, -Math.Sin(turn)), new Vec3d(Math.Sin(turn), 0, Math.Cos(turn)));
        var screen = (Shown(centre, turn, new Vec3d(4, 2.25, 1)), Primitives.Plane());
        // Another stands behind it, in the light that goes past.
        var behind = (Shown(centre - normal * 3, turn, new Vec3d(12, 9, 1)), Primitives.Plane());
        foreach (var (ratio, part) in new[] { (1.75, 1.0), (1.6, 1.75 / 1.6) })
        {
            var lamp = Lamp(centre + normal * 7, centre, ratio);
            var (corners, round) = Ends(StageLight.Of(lamp, [behind, screen], Vec3d.Zero), lamp);
            foreach (var (corner, u, v) in new[] { (corners[0], -1, 1), (corners[1], 1, 1), (corners[2], 1, -1), (corners[3], -1, -1) })
                Near(centre + across * (2 * u * part) + Vec3d.UnitY * (1.125 * v * part), corner, 1e-3);
            Assert.All(round, p => Assert.Equal(0, Vec3d.Dot(p - centre, normal), 1e-6));
        }
    }

    [Fact]
    public void ALensShiftedToItsScreenIsFollowedAndNotItsAxis()
    {
        // The lens is level, 3.5 m over the middle of the screen it fills, so its axis passes over the screen.
        var lamp = Lamp(new Vec3d(0, 6.5, 12.3), new Vec3d(0, 6.5, 0), 12.3 / 6);
        lamp = lamp with { Intrinsics = lamp.Intrinsics with { Cy = 540 - lamp.Intrinsics.Fy * 3.5 / 12.3 } };
        var (corners, _) = Ends(StageLight.Of(lamp, [(Shown(new Vec3d(0, 3, 0), 0, new Vec3d(6, 3.375, 1)), Primitives.Plane())], Vec3d.Zero), lamp);
        Near(new Vec3d(-3, 4.6875, 0), corners[0], 1e-3);
        Near(new Vec3d(3, 1.3125, 0), corners[2], 1e-3);
    }

    [Fact]
    public void AFloorThatRunsOnBehindTheLensIsLitWhereItLiesBeforeIt()
    {
        var floor = new MeshData([-10, 0, 20, 10, 0, 20, 10, 0, -20, -10, 0, -20], [], [], [0, 1, 2, 0, 2, 3]);
        var lamp = Lamp(new Vec3d(0, 5, 0), new Vec3d(0, 0, -6), 1.5);
        var light = StageLight.Of(lamp, [(Shown(Vec3d.Zero, 0, new Vec3d(1, 1, 1)), floor)], new Vec3d(0, 2, 0));
        Assert.All(Ends(light, lamp).Round, p => Assert.InRange(p.Y, -1e-6, 1e-6));
    }

    [Fact]
    public void AProjectorsPictureFollowsACurvedScreen()
    {
        // The part of a tube of 5 m that lies behind z = −2.5, 6 m high and hollow towards the projector.
        var tube = Primitives.Cylinder(5, 6, 240, caps: false);
        int[] back = [.. Enumerable.Range(0, tube.TriangleCount).Where(t => tube.Position(tube.Triangle(t).A).Z < -2.5 && tube.Position(tube.Triangle(t).B).Z < -2.5 && tube.Position(tube.Triangle(t).C).Z < -2.5)];
        var screen = (Shown(Vec3d.Zero, 0, new Vec3d(1, 1, 1), back), tube);
        static double Out(Vec3d p) => Math.Sqrt(p.X * p.X + p.Z * p.Z);
        var inside = Lamp(new Vec3d(0, 0, 4), new Vec3d(0, 0, -5), 1.5);
        Assert.All(Ends(StageLight.Of(inside, [screen], Vec3d.Zero), inside).Round, p => Assert.InRange(Out(p), 4.999, 5.0001));
        // Past the screen's sides the picture goes on as the screen does at its edge, and jumps nowhere.
        var wide = Lamp(new Vec3d(0, 0, 4), new Vec3d(0, 0, -5), 0.7);
        var round = Ends(StageLight.Of(wide, [screen], Vec3d.Zero), wide).Round;
        Assert.Contains(round, p => p.Z > -2.4);
        for (var i = 0; i < round.Length; i++)
        {
            Assert.InRange(Out(round[i]), 4.999, 5.6);
            Assert.InRange(Vec3d.Distance(round[i], round[(i + 1) % round.Length]), 0, 0.8);
        }
    }

    [Fact]
    public void AProjectorThatLightsNoScreenIsDrawnAsDeepAsTheStageIsAway()
    {
        var lamp = Lamp(new Vec3d(0, 2, 10), new Vec3d(0, 2, 0), 2);
        foreach (var screens in new[] { Array.Empty<(Surface, MeshData)>(), [(Shown(new Vec3d(0, 2, 20), 0, new Vec3d(4, 2, 1)), Primitives.Plane())] })
        {
            var light = StageLight.Of(lamp, screens, new Vec3d(0, 2, 2));
            Near(new Vec3d(-2, 3.125, 2), light.Lines[0].To, 1e-9);
            // The mark over the top edge.
            Near(new Vec3d(0, 3.125 + 0.08 * 8, 2), light.Lines[^1].From, 1e-9);
        }
    }

    [Fact]
    public void NoNumberOfACameraIsAnythingButANumber()
    {
        // Points, lines, what stands far out, and boxes that are none beside one that is.
        StageBox[][] stages =
        [
            [Screen(0, 0, 0, 0, 0, 0)],
            [Screen(1, 0, 1, 1, 3, 1)],
            [Box(0, 0, 0, 1e-9, 1e-9, 1e-9)],
            [Screen(9e6, 0, 9e6, 9.1e6, 10, 9.1e6)],
            [Screen(-1, 0, -1, 1, 2, 1), Screen(double.NaN, 0, 0, 1, 1, 1), Screen(0, 0, 0, double.PositiveInfinity, 1, 1), Box(-1e300, 0, 0, 1e300, 1, 1)],
        ];
        foreach (var stage in stages)
        {
            var cameras = Cameras(stage);
            foreach (var camera in new[] { cameras.FromFront, cameras.FromOblique, cameras.FromAudience })
            {
                var k = camera.Intrinsics;
                var all = camera.Pose.Position.Length + camera.Pose.Rotation.Length + k.Fx + k.Fy + k.Cx + k.Cy + camera.NearM;
                Assert.True(double.IsFinite(all) && k.Fx > 0 && camera.NearM > 0, $"{camera}");
            }
        }
        SameBox(Box(-1, 0, -1, 1, 2, 1), Cameras(stages[^1]).Frame);

        Assert.Null(StageViews.Of([]));
        Assert.Null(StageViews.Of([Screen(double.NaN, 0, 0, 1, 1, 1)]));
        // A viewpoint without a lens or a place is no seat: the pictures are taken as if there were none.
        foreach (var broken in new[]
                 {
                     Eye(new Vec3d(0, 1, -20), Vec3d.Zero) with { Intrinsics = new Intrinsics(0, 0, 0, 0, 0, 0) },
                     new Viewpoint("vp_seat", "Row F", Intrinsics.FromFieldOfView(1920, 1080, 50), new Pose(new Vec3d(0, double.NaN, -20), Vec3d.Zero)),
                 })
        {
            var cameras = StageViews.Of([Screen(-1, 0, -1, 1, 2, 1)], broken)!;
            Assert.Equal(("+Z", null), (cameras.Front, cameras.FromAudience.ViewpointId));
        }
    }
}
