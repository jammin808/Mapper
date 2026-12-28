using System.Diagnostics;
using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Phone;
using PlayMap.Core.Scan;
using Xunit.Abstractions;

namespace PlayMap.Core.Tests.Scan;

/// <summary>What the picture shown before the patterns and again after them says of a camera or a projector knocked between the columns and
/// the rows, through the project's own simulator: its light, its lenses, its noise and its decoder.</summary>
public sealed class ScanStillnessTests(ITestOutputHelper output)
{
    private const double Fov = 50;

    private static readonly Vec3d Middle = new(0, 0.8, 0);

    /// <summary>A stage and where its two devices stand for the columns; <see cref="Rows"/> says where they stand from the rows on.</summary>
    private sealed record Stage(string Surface, string Camera)
    {
        public double Fov { get; init; } = ScanStillnessTests.Fov;

        public Vec3d? Aim { get; init; }

        public Vec3d CameraBy { get; init; }

        public Vec3d ProjectorBy { get; init; }

        /// <summary>The level between the marks: black, or the grey a phone that holds its exposure is shown.</summary>
        public byte Ground { get; init; }

        public SimOptions First { get; init; } = new() { NoiseSigma = 2, CameraGamma = 2.2 };

        public SimOptions Last { get; init; } = new() { NoiseSigma = 2, CameraGamma = 2.2, Seed = 2 };

        public (int W, int H) CameraRaster { get; init; } = (320, 240);

        public (int W, int H) ProjectorRaster { get; init; } = (256, 160);

        public int Supersample { get; init; } = 2;

        /// <summary>What the surface has on it, as the share of the light it gives back; null for the scene's own, which is plain.</summary>
        public Func<Vec3d, double>? Paint { get; init; }

        /// <summary>The camera's lens after the columns: how far it spreads a point (camera pixels, on top of what it did).</summary>
        public double Softer { get; init; }

        /// <summary>The light is traced once for each place the two devices stand; a stage and what is made of it with "with" share it.</summary>
        private readonly Dictionary<(SimDevice Camera, SimDevice Projector, int Supersample, Func<Vec3d, double>? Paint), SimGeometry> _traced = [];

        public Picture Shoot()
        {
            var (pw, ph) = ProjectorRaster;
            var of = Surface == "box" ? SimScenes.FloorAndBox(pw, ph) : SimScenes.WallAndCylinder(pw, ph);
            of = of with { Albedo = Paint ?? of.Albedo };
            var target = Surface == "box" ? Vec3d.Zero : Middle;
            var p = of.Projector;
            // Above the projector, or beside it at its height, and aimed where it is.
            var stand = p.Pose.Position + (Camera == "above" ? new Vec3d(0, 0.7, 0) : new Vec3d(-1.3, 0, 0));
            var c = new SimDevice(Intrinsics.FromFieldOfView(CameraRaster.W, CameraRaster.H, Fov), LensDistortion.None, Pose.LookAt(stand, Aim ?? target, Vec3d.UnitY));
            static SimDevice By(SimDevice d, Vec3d by) => d with { Pose = d.Pose with { Position = d.Pose.Position + by } };
            var plan = ScanPlan.Create(pw, ph, new ScanPlanOptions { Mode = ScanMode.Fast });
            SimGeometry Traced(SimDevice camera, SimDevice projector)
            {
                if (!_traced.TryGetValue((camera, projector, Supersample, Paint), out var traced))
                {
                    traced = new SimGeometry(of with { Projector = projector, Camera = camera }, Supersample);
                    _traced.Add((camera, projector, Supersample, Paint), traced);
                }
                return traced;
            }
            var first = new ScanSimulator(Traced(c, p), plan, First);
            var last = new ScanSimulator(Traced(By(c, CameraBy), By(p, ProjectorBy)), plan, Last);
            byte[] After(byte[] picture) => Softer > 0 ? Spread(picture, CameraRaster.W, Softer) : picture;
            var frames = plan.Frames.Select(f => f.Axis == ScanAxis.Rows ? After(last.Render(f.Index)) : first.Render(f.Index)).ToArray();
            var map = new StructuredLightDecoder(plan).Decode(first.CameraWidth, first.CameraHeight, frames);
            var raster = new byte[pw * ph];
            CellLocate.RenderFrame(0, raster, pw, ph, CellLocate.Candidates(pw, ph), Ground);
            return new Picture(first.RenderRaster(raster, 1000), After(last.RenderRaster(raster, 1001)), map);
        }

        /// <summary>A picture with every point spread as a lens out of focus spreads it.</summary>
        private static byte[] Spread(byte[] picture, int width, double sigma)
        {
            var (height, reach) = (picture.Length / width, (int)Math.Ceiling(3 * sigma));
            double[] share = [.. Enumerable.Range(-reach, 2 * reach + 1).Select(i => Math.Exp(-i * i / (2 * sigma * sigma)))];
            var all = share.Sum();
            double[] Along(double[] from, int step, int count, int stride) =>
                [.. from.Select((_, k) => Enumerable.Range(-reach, 2 * reach + 1).Sum(i => share[i + reach] / all * from[k + (Math.Clamp(k / step % count + i, 0, count - 1) - k / step % count) * stride]))];
            return [.. Along(Along([.. picture.Select(v => (double)v)], 1, width, 1), width, height, width).Select(v => (byte)Math.Round(v))];
        }
    }

    private sealed record Picture(byte[] Before, byte[] After, CorrespondenceMap Map)
    {
        public StillnessReading Read(bool single = false) => ScanStillness.Compare(ScanStillness.Mean([Before]), ScanStillness.Mean([After]), Map, single);

        /// <summary>The picture after, each pixel made anew from where it stands.</summary>
        public Picture Altered(Func<int, int, double, double> level) => this with
        {
            After = [.. After.Select((v, k) => (byte)Math.Clamp(Math.Round(level(k % Map.Width, k / Map.Width, v)), 0, 255))],
        };
    }

    private StillnessReading Say(string what, StillnessReading r)
    {
        output.WriteLine($"{what}: {r.Answer}, {r.CameraPx:0.000} camera px, {r.ProjectorPx:0.00} projector px (least {r.LeastProjectorPx:0.00}), {r.Found} of {r.Asked} tiles");
        return r;
    }

    public static TheoryData<string, string> Stages => new() { { "box", "above" }, { "box", "beside" }, { "curve", "above" }, { "curve", "beside" } };

    /// <summary>Nothing moved: whatever the noise, the lamp beside the wall and the camera's exposure do, nothing is said to have.</summary>
    [Theory]
    [MemberData(nameof(Stages))]
    public void AStillScanIsStill(string surface, string camera)
    {
        var stage = new Stage(surface, camera);
        foreach (var (what, last) in new[]
        {
            ("noise 2", stage.Last),
            ("noise 4", stage.Last with { NoiseSigma = 4 }),
            ("darker by a fifth", stage.Last with { Exposure = 0.8 }),
            ("brighter by a fifth", stage.Last with { Exposure = 1.2 }),
            ("a lamp switched on", stage.Last with { Ambient = 0.15 }),
        })
        {
            var r = Say(what, (stage with { Last = last }).Shoot().Read());
            Assert.Equal((ScanStillness.Still, ""), (r.Answer, r.Words));
            Assert.True(r.CameraPx < 0.12, $"{what}: {r.CameraPx}");
        }
        var lit = Say("a light that comes from one side", stage.Shoot().Altered((x, _, v) => v + 60.0 * x / 320).Read());
        Assert.Equal(ScanStillness.Still, lit.Answer);
        Assert.True(lit.CameraPx < 0.12, $"{lit.CameraPx}");
    }

    /// <summary>A knock of the camera or the projector between the columns and the rows, wherever the camera stands.</summary>
    [Theory]
    [MemberData(nameof(Stages))]
    public void AKnockIsSeenAndMeasured(string surface, string camera)
    {
        var stage = new Stage(surface, camera);
        foreach (var (what, moved, least, most) in new[]
        {
            ("the projector 10 mm sideways", stage with { ProjectorBy = new Vec3d(0.01, 0, 0) }, 0.6, 1.8),
            ("the projector 40 mm sideways", stage with { ProjectorBy = new Vec3d(-0.04, 0, 0) }, 2.5, 7.0),
            ("the camera 10 mm up", stage with { CameraBy = new Vec3d(0, 0.01, 0) }, 0.6, 1.8),
            ("the camera 40 mm up", stage with { CameraBy = new Vec3d(0, 0.04, 0) }, 2.5, 7.0),
        })
        {
            var r = Say(what, moved.Shoot().Read());
            Assert.Equal(ScanStillness.Moved, r.Answer);
            Assert.InRange(r.CameraPx, least, most);
            Assert.StartsWith("the camera or the projector moved about ", r.Words, StringComparison.Ordinal);
        }
    }

    /// <summary>Bricks of several shades in pale mortar; patches of paint, black to white, a hand wide; and near-black and near-white squares: a
    /// chessboard of them, or blackness with a small white square in it here and there.</summary>
    private static Func<Vec3d, double> Painted(string wall) => p =>
    {
        double along = p.X + p.Z + 20, up = p.Y + 20;
        static double Shade(int i, int j) => new Pcg32((ulong)(i * 7919 + j)).NextFloat();
        if (wall == "checks")
            return ((int)(along / 0.05) + (int)(up / 0.05)) % 2 == 0 ? 0.03 : 0.85;
        if (wall == "black")
            return along % 0.16 < 0.05 && up % 0.12 < 0.05 ? 0.85 : 0.03;
        if (wall == "paint")
            return 0.06 + 0.8 * Shade((int)(along / 0.07), (int)(up / 0.05));
        var row = (int)(up / 0.08);
        along += row % 2 * 0.12;
        return up % 0.08 < 0.012 || along % 0.24 < 0.012 ? 0.75 : 0.12 + 0.35 * Shade((int)(along / 0.24), row);
    };

    /// <summary>A room so bright against the projector's white, a camera fine enough to see what is on the wall.</summary>
    private static Stage Wall(string wall, double room) => new("curve", "beside")
    {
        CameraRaster = (640, 480),
        ProjectorRaster = (640, 400),
        Supersample = 1,
        Paint = wall == "plain" ? null : Painted(wall),
        First = Lit(room),
        Last = Lit(room) with { Seed = 2 },
    };

    /// <summary>A bright room's camera is exposed for it: the projector's white and the room's light together stay under its full scale.</summary>
    private static SimOptions Lit(double room)
    {
        var white = room < 0.5 ? 0.5 : 0.3;
        return new SimOptions { NoiseSigma = 2, CameraGamma = 2.2, ProjectorGain = white, Ambient = white * room };
    }

    public static TheoryData<string, double> Walls => new() { { "bricks", 0.07 }, { "bricks", 0.33 }, { "paint", 0.07 }, { "paint", 0.33 } };

    /// <summary>What is on the wall stands still when the projector alone is knocked, and in a room with light in it the camera sees it well: the
    /// move is read off the projector's light, as large as on a plain wall in the same place.</summary>
    [Theory]
    [MemberData(nameof(Walls))]
    public void AKnockIsSeenAndMeasuredWhateverIsOnTheWall(string wall, double room)
    {
        var (stage, plain) = (Wall(wall, room), Wall("plain", 0.07));
        var still = Say("nothing", stage.Shoot().Read());
        Assert.Equal((ScanStillness.Still, ""), (still.Answer, still.Words));
        Assert.True(still.CameraPx < 0.15, $"{still.CameraPx}");
        foreach (var (what, knocked) in new (string, Func<Stage, Stage>)[]
        {
            ("the projector 6 mm", s => s with { ProjectorBy = new Vec3d(-0.005, 0.0035, 0) }),
            ("the camera 10 mm", s => s with { CameraBy = new Vec3d(0, 0.01, 0) }),
        })
        {
            var truth = Say(what + ", a plain wall", knocked(plain).Shoot().Read());
            var r = Say(what, knocked(stage).Shoot().Read());
            Assert.Equal((ScanStillness.Moved, ScanStillness.Moved), (truth.Answer, r.Answer));
            Assert.InRange(r.CameraPx, 0.7 * truth.CameraPx, 1.3 * truth.CameraPx);
        }
    }

    public static TheoryData<string, double> BrightRooms => new() { { "checks", 1 }, { "checks", 1.6 }, { "black", 1 }, { "black", 1.6 } };

    /// <summary>In a room as bright as the projector's white its light hardly shows on what is near black, and everything else on the wall stands
    /// still when the projector alone is knocked: that the wall stood still is never told as if the light had, and with nobody near it nothing
    /// is said to have moved.</summary>
    [Theory]
    [MemberData(nameof(BrightRooms))]
    public void AWallThatStoodStillIsNotTheLightThatDid(string wall, double room)
    {
        var stage = Wall(wall, room);
        var nothing = stage.Shoot();
        Assert.False(Say("nothing", nothing.Read()).InDoubt);
        Assert.False(Say("nothing, a single picture", nothing.Read(single: true)).InDoubt);
        foreach (var by in new[] { new Vec3d(-0.0086, 0.005, 0), new Vec3d(0.02, 0, 0), new Vec3d(0, -0.03, 0) })
        {
            var knocked = (stage with { ProjectorBy = by }).Shoot();
            Assert.NotEqual(ScanStillness.Still, Say($"the projector {1000 * by.Length:0} mm", knocked.Read()).Answer);
            Assert.NotEqual(ScanStillness.Still, Say("a single picture", knocked.Read(single: true)).Answer);
        }
    }

    /// <summary>A chessboard's white squares carry light enough to be asked by: the knock is measured there and not only suspected, and with
    /// nobody near it the scan is judged.</summary>
    [Theory]
    [InlineData(0.33)]
    [InlineData(1)]
    public void ALightIsReadWhereTheWallGivesItBack(double room)
    {
        var stage = Wall("checks", room);
        Assert.Equal((ScanStillness.Still, ""), Say("nothing", stage.Shoot().Read()) is var still ? (still.Answer, still.Words) : default);
        Func<Stage, Stage> knocked = s => s with { ProjectorBy = new Vec3d(-0.0086, 0.005, 0) };
        var truth = Say("a plain wall", knocked(Wall("plain", 0.07)).Shoot().Read());
        var r = Say("the projector 10 mm", knocked(stage).Shoot().Read());
        Assert.Equal(ScanStillness.Moved, r.Answer);
        Assert.InRange(r.CameraPx, 0.7 * truth.CameraPx, 1.3 * truth.CameraPx);
    }

    /// <summary>A wall in one colour has nothing of its own a tile could hold on to: however weak the light on it, a scan nobody touched is
    /// judged, and a knock is seen.</summary>
    [Theory]
    [InlineData(0.07, 0.05)]
    [InlineData(1.6, 0.25)]
    [InlineData(0.33, 0.7)]
    [InlineData(1.6, 0.7)]
    public void APlainWallInAnyRoomIsJudged(double room, double shade)
    {
        var stage = Wall("plain", room) with { Paint = _ => shade };
        Assert.Equal((ScanStillness.Still, ""), Say("nothing", stage.Shoot().Read()) is var still ? (still.Answer, still.Words) : default);
        Assert.Equal(ScanStillness.Moved, Say("the projector 10 mm", (stage with { ProjectorBy = new Vec3d(-0.0086, 0.005, 0) }).Shoot().Read()).Answer);
    }

    /// <summary>Between the columns and the rows the room's lights go up or down, or the camera's lens focuses anew: what is on the wall looks
    /// another, each tile leans its own way, and nothing has moved. Only edges spread by three pixels, over bricks in a bright room, still lean
    /// together by up to 0.7 px: the limit docs/MAPPING.md names.</summary>
    [Theory]
    [MemberData(nameof(Walls))]
    public void ALampOrANewFocusIsNoMoveWhateverIsOnTheWall(string wall, double room)
    {
        var stage = Wall(wall, room);
        foreach (var (what, changed) in new[]
        {
            ("the room twice as bright", stage with { Last = stage.Last with { Ambient = 2 * stage.Last.Ambient } }),
            ("the room dark", stage with { Last = stage.Last with { Ambient = 0.005 } }),
            ("a softer focus", stage with { Softer = 1.5 }),
            ("a much softer focus", stage with { Softer = 3 }),
            ("a shorter exposure", stage with { Last = stage.Last with { Exposure = 0.6 } }),
        })
        {
            var r = Say(what, changed.Shoot().Read());
            if (changed.Softer >= 3 && wall == "bricks" && room > 0.3)
                Assert.True(r.CameraPx < 0.7, $"{r.CameraPx}");
            else
                Assert.Equal((ScanStillness.Still, ""), (r.Answer, r.Words));
        }
    }

    /// <summary>Between the columns and the rows a room as bright as the projector's white, or brighter, goes dark or half dark, or comes up from
    /// the dark, on a wide camera's picture and a close one's: all of the wall changes alike, and nothing has moved.</summary>
    [Theory]
    [InlineData("plain", 1, 50)]
    [InlineData("plain", 1.5, 22)]
    [InlineData("plain", 2, 50)]
    [InlineData("plain", 2, 22)]
    [InlineData("bricks", 1, 50)]
    [InlineData("bricks", 1.5, 50)]
    [InlineData("bricks", 1.5, 22)]
    [InlineData("bricks", 2, 34)]
    public void HouseLightsThatGoDownOrUpAreNoMove(string wall, double room, double fov)
    {
        var stage = Wall(wall, room) with { Fov = fov };
        var dark = stage.Last with { Ambient = 0.005 };
        foreach (var (what, changed) in new[]
        {
            ("the room dark", stage with { Last = dark }),
            ("the room half as bright", stage with { Last = stage.Last with { Ambient = stage.Last.Ambient / 2 } }),
            ("the room lit from the dark", stage with { First = stage.First with { Ambient = 0.005 } }),
        })
            Assert.Equal((ScanStillness.Still, ""), Say(what, changed.Shoot().Read()) is var r ? (r.Answer, r.Words) : default);
        Assert.Equal(ScanStillness.Moved, Say("the room dark and the projector 10 mm",
            (stage with { Last = dark, ProjectorBy = new Vec3d(-0.0086, 0.005, 0) }).Shoot().Read()).Answer);
    }

    /// <summary>A wall that has marks of its own everywhere, seen by a camera close enough to see only the inside of the light: that few of its
    /// tiles have an edge of the light in them is how the light is, and says nothing against it.</summary>
    [Theory]
    [InlineData(28, 0.1)]
    [InlineData(28, 0.8)]
    [InlineData(22, 0.3)]
    [InlineData(22, 0.8)]
    public void ACloseCameraJudgesABrickWall(double fov, double room)
    {
        var stage = Wall("bricks", room) with { Fov = fov };
        Assert.Equal((ScanStillness.Still, ""), Say("nothing", stage.Shoot().Read()) is var still ? (still.Answer, still.Words) : default);
        foreach (var (what, knocked) in new[]
        {
            ("the projector 6 mm", stage with { ProjectorBy = new Vec3d(-0.005, 0.0035, 0) }),
            ("the camera 6 mm", stage with { CameraBy = new Vec3d(0, 0.006, 0) }),
        })
            Assert.Equal(ScanStillness.Moved, Say(what, knocked.Shoot().Read()).Answer);
    }

    /// <summary>The camera sees only the inside of the picture, so none of the light's own edges, on a plain wall: the stripes of the columns
    /// laid on those of the rows cannot say, and this can.</summary>
    [Theory]
    [MemberData(nameof(Stages))]
    public void AKnockIsSeenWithTheEdgesOfTheLightOutsideThePicture(string surface, string camera)
    {
        var stage = new Stage(surface, camera) { Fov = 22 };
        Assert.Equal(ScanStillness.Still, Say("nothing", stage.Shoot().Read()).Answer);
        Assert.Equal(ScanStillness.Moved, Say("the projector 10 mm", (stage with { ProjectorBy = new Vec3d(0.01, 0, 0) }).Shoot().Read()).Answer);
        Assert.Equal(ScanStillness.Moved, Say("the camera 10 mm", (stage with { CameraBy = new Vec3d(0, 0.01, 0) }).Shoot().Read()).Answer);
    }

    /// <summary>The limit, held as a fact: 3 mm is under what so coarse a camera is asked to see, and it is read for what it is.</summary>
    [Fact]
    public void AMoveUnderTheMarkIsNotSaid()
    {
        var r = Say("the projector 3 mm", (new Stage("box", "above") { ProjectorBy = new Vec3d(0.003, 0, 0) }).Shoot().Read());
        Assert.Equal((ScanStillness.Still, ""), (r.Answer, r.Words));
        Assert.InRange(r.CameraPx, 0.1, r.LeastProjectorPx);
    }

    /// <summary>A camera whose pixel spans several of the projector's says how large a move it could not have seen.</summary>
    [Fact]
    public void ACoarseCameraSaysWhatItCannotSee()
    {
        var r = Say("eight projector pixels a camera pixel", new Stage("curve", "above") { ProjectorRaster = (1920, 1200), Supersample = 4 }.Shoot().Read());
        Assert.Equal(ScanStillness.Still, r.Answer);
        Assert.InRange(r.LeastProjectorPx, 1.5, 4);
        Assert.StartsWith("nothing moved that this camera could see: a move under about ", r.Words, StringComparison.Ordinal);
    }

    /// <summary>One corner of the picture in view, on the grey a phone is shown; and a small picture, whose marks repeat every few pixels.</summary>
    [Fact]
    public void AnAwkwardFramingInventsNoMove()
    {
        var corner = new Stage("curve", "above") { Fov = 24, Aim = new Vec3d(1.0, 1.5, 0), Ground = 96 };
        var r = Say("a corner, nothing moved", corner.Shoot().Read());
        Assert.Equal(ScanStillness.Still, r.Answer);
        Assert.True(r.CameraPx < 0.2, $"{r.CameraPx}");
        var small = new Stage("curve", "above") { Fov = 90 };
        Assert.Equal(ScanStillness.Still, Say("small, nothing moved", small.Shoot().Read()).Answer);
        var up = Say("small, the camera 20 mm up", (small with { CameraBy = new Vec3d(0, 0.02, 0) }).Shoot().Read());
        Assert.Equal(ScanStillness.Moved, up.Answer);
        Assert.InRange(up.CameraPx, 0.5, 2);
    }

    /// <summary>A picture made by hand, on which every camera pixel is the projector's own.</summary>
    /// <param name="black">What the scan's black saw there, and <paramref name="way"/> how much brighter its white was.</param>
    private static Picture Drawn(Func<int, int, double> before, Func<int, int, double> after, Func<int, int, double>? black = null, float way = 0)
    {
        const int W = 320, H = 240;
        var map = new CorrespondenceMap(W, H, W, H, new PixelRect(0, 0, W, H), ScanAxes.Both, true)
        {
            White = black is null ? null : [.. Enumerable.Range(0, W * H).Select(k => (byte)(black(k % W, k / W) + way))],
        };
        for (var k = 0; k < map.Flags.Length; k++)
            (map.Flags[k], map.ProjectorX[k], map.ProjectorY[k], map.Contrast[k]) = (DecodeStatus.Valid, k % W + 0.5f, k / W + 0.5f, way);
        byte[] Draw(Func<int, int, double> level, ulong seed)
        {
            var noise = new Pcg32(seed);
            return [.. Enumerable.Range(0, W * H).Select(k => (byte)Math.Clamp(level(k % W, k / W) + 2 * noise.NextGaussian(), 0, 255))];
        }
        return new Picture(Draw(before, 1), Draw(after, 2), map);
    }

    /// <summary>Stripes one way slide along themselves and nobody can tell: what they show is not judged, neither moved nor still.</summary>
    [Fact]
    public void StripesOneWayAreNotAsked()
    {
        static double Stripes(int x, int y) => (x + y) / 12 % 2 == 0 ? 180 : 30;
        var r = Say("stripes, slid along themselves", Drawn(Stripes, (x, y) => Stripes(x + 5, y - 5)).Read());
        Assert.Equal((ScanStillness.Unchecked, 0), (r.Answer, r.Asked));
    }

    /// <summary>Marks all alike, one every sixteen pixels: the move is to the nearest place that looks so and not to another mark's.</summary>
    [Fact]
    public void OfMarksAllAlikeTheNearestIsTheOne()
    {
        static double Marks(int x, int y) => x % 16 < 8 && y % 16 < 8 ? 180 : 30;
        var r = Say("marks, 2 px sideways", Drawn(Marks, (x, y) => Marks(x + 2, y)).Read());
        Assert.Equal(ScanStillness.Moved, r.Answer);
        Assert.InRange(r.CameraPx, 1.9, 2.1);
    }

    /// <summary>What is painted on a wall stands where it stood, whatever the light on it did: where that light is too weak to be asked, it is
    /// said that nobody could judge and why; and the same marks of a light that shows are judged.</summary>
    [Fact]
    public void TheWallAloneNeverSaysThatTheLightStoodStill()
    {
        static double Marks(int x, int y) => x % 16 < 8 && y % 16 < 8 ? 180 : 30;
        var painted = Say("painted marks under a weak light", Drawn(Marks, Marks, Marks, 8).Read());
        Assert.Equal(ScanStillness.Unchecked, painted.Answer);
        Assert.Equal("whether anything moved was not checked: the projector's light does not stand out enough from what is on the wall", painted.Words);
        var shown = Say("marks of light on a plain wall", Drawn(Marks, Marks, (_, _) => 20, 170).Read());
        Assert.Equal((ScanStillness.Still, ""), (shown.Answer, shown.Words));
        // Most of the picture gone is no question of the light: it is not the picture it was.
        Assert.Equal(ScanStillness.Changed, Say("painted marks gone", Drawn(Marks, (_, _) => 30, Marks, 8).Read()).Answer);
    }

    /// <summary>A shift made by hand: the mean of a few pictures is held to a third of a camera pixel, a single one to half of one.</summary>
    [Theory]
    [InlineData(0.40, ScanStillness.Moved, ScanStillness.Still)]
    [InlineData(0.60, ScanStillness.Moved, ScanStillness.Moved)]
    public void ASinglePictureHasTheWiderMark(double by, string few, string single)
    {
        // A camera pixel spans two of the projector's or so: the camera's own mark is the one that counts.
        var of = new Stage("curve", "above") { ProjectorRaster = (512, 320) }.Shoot();
        var slid = of with { After = Slid(of.Before, of.Map.Width, by) };
        Assert.Equal(few, Say("the mean of a few", slid.Read()).Answer);
        Assert.Equal(single, Say("a single picture", slid.Read(single: true)).Answer);
    }

    private static byte[] Slid(byte[] picture, int width, double by) =>
        [.. picture.Select((v, k) => (byte)Math.Round(k % width == 0 ? v : v * (1 - by) + picture[k - 1] * by))];

    /// <summary>Somebody in a quarter of the light hides nothing; in most of it, the picture has changed.</summary>
    [Fact]
    public void APersonInTheLightMovesNothingUntilTheyStandInMostOfIt()
    {
        var of = new Stage("curve", "above").Shoot();
        int[] lit = [.. Enumerable.Range(0, of.Map.Flags.Length).Where(k => (of.Map.Flags[k] & DecodeStatus.Valid) != 0).Select(k => k % of.Map.Width).Order()];
        double At(double share) => lit[(int)(share * (lit.Length - 1))];
        Picture Person(double from, double to) => of.Altered((x, _, v) => x >= At(from) && x < At(to) ? 40 : v);
        var quarter = Say("a quarter", Person(0.4, 0.65).Read());
        Assert.Equal(ScanStillness.Still, quarter.Answer);
        var most = Say("most", Person(0.1, 0.8).Read());
        Assert.Equal(ScanStillness.Changed, most.Answer);
        Assert.StartsWith("the picture changed while the patterns ran", most.Words, StringComparison.Ordinal);
    }

    /// <summary>What moved farther than it is looked for, and a picture with no light left in it, is in doubt: never still.</summary>
    [Fact]
    public void AMovePastTheSearchIsNoStillPicture()
    {
        var of = new Stage("curve", "above").Shoot();
        // Marks in rows are like themselves turned round, so how far it went is anybody's guess; that it is not where it was is said.
        Assert.True(Say("another way up", (of with { After = [.. of.After.Reverse()] }).Read()).InDoubt);
        Assert.Equal(ScanStillness.Changed, Say("dark", of.Altered((_, _, _) => 3).Read()).Answer);
        Assert.NotEqual(ScanStillness.Still, Say("the camera turned away", (new Stage("curve", "above") { CameraBy = new Vec3d(0.6, 0.35, 0) }).Shoot().Read()).Answer);
    }

    /// <summary>Too little to ask, or nothing to compare with: not checked, and it says why. It is no doubt, and never still.</summary>
    [Fact]
    public void WhatCannotBeComparedIsNotCalledStill()
    {
        var of = new Stage("curve", "above").Shoot();
        var size = of.Map.Width * of.Map.Height;
        StillnessReading Read(float[] before, float[] after, CorrespondenceMap map) => ScanStillness.Compare(before, after, map, false);
        var whole = ScanStillness.Mean([of.Before]);
        var nothing = new CorrespondenceMap(of.Map.Width, of.Map.Height, 256, 160, of.Map.Region, ScanAxes.Both, false);
        foreach (var (what, r) in new[]
        {
            ("nothing decoded", Read(whole, whole, nothing)),
            ("a flat picture before", Read(new float[size], whole, of.Map)),
            ("another size", Read(whole, new float[7], of.Map)),
            ("one pixel", ScanStillness.Compare([1], [1], new CorrespondenceMap(1, 1, 256, 160, of.Map.Region, ScanAxes.Both, false), false)),
            ("a camera that sent nothing", StillnessReading.NotChecked("the camera sent no picture")),
        })
        {
            Say(what, r);
            Assert.Equal(ScanStillness.Unchecked, r.Answer);
            Assert.StartsWith("whether anything moved was not checked: ", r.Words, StringComparison.Ordinal);
        }
        // Five tiles that would answer are too few to believe.
        var few = new CorrespondenceMap(of.Map.Width, of.Map.Height, 256, 160, of.Map.Region, ScanAxes.Both, false);
        var tiles = 0;
        for (var t = 1; t < 9 && tiles < 5; t++, tiles++)
        {
            for (var y = 96; y < 120; y++)
            {
                for (var x = 24 * (t + 1); x < 24 * (t + 2); x++)
                {
                    var k = y * few.Width + x;
                    (few.Flags[k], few.ProjectorX[k], few.ProjectorY[k]) = (DecodeStatus.Valid, x, y);
                }
            }
        }
        var five = Say("five tiles", Read(whole, whole, few));
        Assert.Equal(ScanStillness.Unchecked, five.Answer);
        Assert.InRange(five.Asked, 1, 5);
    }

    /// <summary>What nobody could judge rides in a finished scan's words and is read back from them, and from no words that say nothing of it.</summary>
    [Fact]
    public void WhatWasNotJudgedIsReadBackFromTheScansWords()
    {
        Assert.Equal("", ScanStillness.Told(""));
        var dark = StillnessReading.NotChecked("the camera sent no picture for 0.5 s") with { Beside = "whether the camera moved between projectors was not checked" };
        var told = ScanStillness.Told(dark.Words);
        Assert.Equal("standing still: whether anything moved was not checked: the camera sent no picture for 0.5 s; whether the camera moved between projectors was not checked", told);
        Assert.Equal(told, ScanStillness.In($"1 of 1 projector solved; {told}; taken as given: the model — a mistake there may not show; in doubt: Left — too little"));
        Assert.Equal(told, ScanStillness.In($"1 of 1 projector solved; {told}; in doubt: Left — too little"));
        Assert.Equal(told, ScanStillness.In($"2 views solved together. {told}. view v3 disagrees with the others — SCAN DROP it."));
        Assert.Equal(told, ScanStillness.In($"2 views solved together. {told}."));
        Assert.Equal("", ScanStillness.In("1 of 1 projector solved; in doubt: Left — too little"));
        // A move is said as one, whatever else was not looked at.
        var moved = new StillnessReading(ScanStillness.Moved, 3, 3.2, 0.5, 9, 9, "") { Beside = dark.Beside };
        Assert.Equal("the camera or the projector moved about 3.2 px while the patterns ran", moved.Words);
    }

    [Fact]
    public void TheMeanIsOfPicturesOfOneSize()
    {
        Assert.Equal([2f, 5f], ScanStillness.Mean([[1, 4], [3, 6]]));
        Assert.Throws<ArgumentException>(() => ScanStillness.Mean([[1, 4], [3]]));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScanStillness.Mean([]));
    }

    /// <summary>A camera with more pixels than the projector, scanning quickly, reads the same projector pixel several times over: what a camera
    /// pixel spans is known all the same, and how far a move was in the projector's.</summary>
    [Fact]
    public void ACameraFinerThanTheProjectorKnowsItsScale()
    {
        var stage = new Stage("box", "beside") { CameraRaster = (960, 720), ProjectorBy = new Vec3d(0.01, 0, 0) };
        var r = Say("three times as fine", stage.Shoot().Read());
        Assert.Equal(ScanStillness.Moved, r.Answer);
        Assert.InRange(r.ProjectorPx / r.CameraPx, 0.3, 0.6);
        Assert.InRange(r.ProjectorPx, 0.8, 2);
    }

    /// <summary>What it costs on a full picture, on the machine that runs it; a bound far above it, so only a different order of work fails.</summary>
    [Fact]
    public void AFullPictureIsReadInAMoment()
    {
        const int W = 1920, H = 1080;
        var plan = new byte[W * H];
        CellLocate.RenderFrame(0, plan, W, H, CellLocate.Candidates(W, H), 0);
        var map = new CorrespondenceMap(W, H, W, H, new PixelRect(0, 0, W, H), ScanAxes.Both, true) { White = [.. plan.Select(_ => (byte)200)] };
        for (var k = 0; k < plan.Length; k++)
            (map.Flags[k], map.ProjectorX[k], map.ProjectorY[k], map.Contrast[k]) = (DecodeStatus.Valid, k % W + 0.5f, k / W + 0.5f, 180);
        var noise = new Pcg32(5);
        var levels = ScanStillness.Mean([[.. plan.Select(v => (byte)Math.Clamp(20 + v * 0.7 + 2 * noise.NextGaussian(), 0, 255))]]);
        ScanStillness.Compare(levels, levels, map, true);
        var clock = Stopwatch.StartNew();
        var r = ScanStillness.Compare(levels, levels, map, true);
        output.WriteLine($"{W} x {H}: {clock.Elapsed.TotalMilliseconds:0} ms, {r.Asked} tiles");
        Assert.Equal(ScanStillness.Still, r.Answer);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed}");
    }
}
