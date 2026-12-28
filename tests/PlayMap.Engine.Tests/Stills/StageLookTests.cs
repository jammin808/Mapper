using System.Globalization;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Stills;

/// <summary>What a person sees in the pictures of the sample stage, measured in the pictures themselves: which piece each pixel shows is
/// worked out here from the pieces' boxes and the cameras.</summary>
[Collection("render host")]
public sealed class StageLookTests(ITestOutputHelper log)
{
    private const int W = SampleStage.W;
    private const int H = SampleStage.H;
    private const int Nothing = -1;

    /// <summary>The least step in brightness, of 255, a person sees at a glance between two pieces side by side.</summary>
    private const double Apart = 8;

    /// <summary>The piece in each pixel, by its place in <see cref="SampleStage.Pieces"/>; every other pixel each way, the rest unasked.</summary>
    private static int[] Seen(StageCamera camera)
    {
        var (k, eye) = (camera.Intrinsics, camera.Pose.Position);
        var axes = camera.Pose.CameraToWorld;
        var boxes = SampleStage.Pieces.SelectMany((p, i) => p.Boxes.Select(b => (Piece: i, b.Min, b.Max))).ToArray();
        var seen = new int[W * H];
        Parallel.For(0, H / 2, row =>
        {
            for (var x = 0; x < W; x += 2)
            {
                var ray = axes * new Vec3d((x + 0.5 - k.Cx) / k.Fx, (row * 2 + 0.5 - k.Cy) / k.Fy, 1);
                var (nearest, piece) = (double.MaxValue, Nothing);
                foreach (var (i, min, max) in boxes)
                {
                    var (a, b) = ((min - eye).Over(ray), (max - eye).Over(ray));
                    var (lo, hi) = (Vec3d.Min(a, b), Vec3d.Max(a, b));
                    var into = Math.Max(lo.X, Math.Max(lo.Y, lo.Z));
                    if (into >= camera.NearM && into <= Math.Min(hi.X, Math.Min(hi.Y, hi.Z)) && into < nearest)
                        (nearest, piece) = (into, i);
                }
                seen[row * 2 * W + x] = piece;
            }
        });
        return seen;
    }

    private static double Light(byte[] bgra, int x, int y)
    {
        var at = (y * W + x) * 4;
        return 0.114 * bgra[at] + 0.587 * bgra[at + 1] + 0.299 * bgra[at + 2];
    }

    /// <summary>For each two pieces side by side in a picture, the middle of the steps in brightness across their border, a few pixels in
    /// from it on either side, and how much darker than the darker of them the border itself is.</summary>
    private static Dictionary<(string, string), (double Step, double Line, int At)> Borders(byte[] picture, int[] seen)
    {
        const int In = 6;
        var found = new Dictionary<(string, string), List<(double Step, double Line)>>();
        void Look(int x, int y, int dx, int dy)
        {
            int At(int n) => seen[(y + dy * n) * W + x + dx * n];
            var (a, b) = (At(0), At(2));
            if (a == b || a == Nothing || b == Nothing || Enumerable.Range(1, In).Any(n => At(-n * 2) != a || At(2 + n * 2) != b))
                return;
            double Side(int from) => Enumerable.Range(0, 5).Average(n => Light(picture, x + dx * (from + n), y + dy * (from + n)));
            var (one, other) = (Side(-10), Side(7));
            var line = Enumerable.Range(-1, 5).Min(n => Light(picture, x + dx * n, y + dy * n));
            var key = a < b ? (SampleStage.Pieces[a].Name, SampleStage.Pieces[b].Name) : (SampleStage.Pieces[b].Name, SampleStage.Pieces[a].Name);
            if (!found.TryGetValue(key, out var list))
                found[key] = list = [];
            list.Add((Math.Abs(one - other), Math.Min(one, other) - line));
        }
        for (var y = 16; y < H - 16; y += 2)
            for (var x = 16; x < W - 16; x += 2)
            {
                if (seen[y * W + x] == Nothing)
                    continue;
                Look(x, y, 1, 0);
                Look(x, y, 0, 1);
            }
        static double Middle(IEnumerable<double> of)
        {
            var sorted = of.Order().ToArray();
            return sorted[sorted.Length / 2];
        }
        return found.Where(f => f.Value.Count >= 10).ToDictionary(f => f.Key, f => (Middle(f.Value.Select(v => v.Step)), Middle(f.Value.Select(v => v.Line)), f.Value.Count));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task EveryTwoPiecesSideBySideStandApart(bool shared, bool crew)
    {
        await using var stage = await SampleStage.Start(shared);
        var pictures = await stage.Make(crew);
        var cameras = SampleStage.Cameras(crew);
        var alike = new List<string>();
        foreach (var view in new[] { StageView.Front, StageView.Oblique, StageView.Audience })
        {
            var borders = Borders(pictures[view.ToString().ToLowerInvariant()], Seen(cameras.Of(view)));
            Assert.True(borders.Count >= 8, $"{view}: {borders.Count} borders");
            foreach (var (pair, (step, line, at)) in borders.OrderBy(b => b.Key))
            {
                var words = string.Create(CultureInfo.InvariantCulture, $"{view} {pair.Item1} | {pair.Item2}: step {step:0.0}, line {line:0.0}, at {at}");
                log.WriteLine(words);
                // A screen has a light or a colour of its own: there the line round what stands before it tells the two apart.
                if (step < Apart && (!pair.Item2.EndsWith("screen", StringComparison.Ordinal) || line < Apart))
                    alike.Add(words);
            }
        }
        Assert.True(alike.Count == 0, string.Join('\n', alike));
    }

    /// <summary>A flat side is one flat look, whether or not the drawing's sides share corners: the deck's long front does not turn into a barrel.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFlatSideLooksFlat(bool shared)
    {
        await using var stage = await SampleStage.Start(shared);
        var picture = (await stage.Make())["front"];
        var camera = SampleStage.Cameras().FromFront;
        var along = Enumerable.Range(0, 40).Select(i => On(camera, new Vec3d(-3 + i * 0.22, 0.4, 3))).Select(p => Light(picture, p.X, p.Y)).ToArray();
        Assert.True(along.Max() - along.Min() <= 2, string.Create(CultureInfo.InvariantCulture, $"{along.Min():0.0} to {along.Max():0.0}"));
    }

    private static (int X, int Y) On(StageCamera camera, Vec3d world)
    {
        var p = CameraModel.Project(world, camera.Intrinsics, LensDistortion.None, camera.Pose)!.Value;
        return ((int)Math.Floor(p.X), (int)Math.Floor(p.Y));
    }

    /// <summary>The floor is there in front of the stage, and gone into the background far from it; it hides nothing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFloorLiesUnderTheStageAndFadesOut(bool crew)
    {
        await using var stage = await SampleStage.Start(shared: false);
        var pictures = await stage.Make(crew);
        var camera = SampleStage.Cameras(crew).FromOblique;
        var picture = pictures["oblique"];
        // Between the grid's lines.
        double At(double x, double z) { var p = On(camera, new Vec3d(x, 0, z)); return Light(picture, p.X, p.Y); }
        var ground = Light(picture, 3, 3);
        Assert.InRange(ground, 15, 25);
        var clear = At(1.5, 4.4);
        log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"background {ground:0.0}, the floor {clear:0.0}"));
        Assert.True(clear >= ground + 10, "no floor before the stage");
        Assert.InRange(clear, 0, 70);
        foreach (var view in new[] { StageView.Front, StageView.Oblique, StageView.Audience })
        {
            var (at, shot) = (SampleStage.Cameras(crew).Of(view), pictures[view.ToString().ToLowerInvariant()]);
            var corner = view == StageView.Front ? Light(shot, W / 2, H - 2) : Light(shot, 2, 2);
            Assert.True(corner <= ground + 3, string.Create(CultureInfo.InvariantCulture, $"{view}: {corner:0.0} at the picture's edge"));
            // The lowest of the deck is as light as the rest of its front: the floor does not lie over it.
            var (low, middle) = (On(at, new Vec3d(1.5, 0.06, 3)), On(at, new Vec3d(1.5, 0.4, 3)));
            Assert.InRange(Light(shot, low.X, low.Y), Light(shot, middle.X, middle.Y) - 12, Light(shot, middle.X, middle.Y) + 12);
        }
    }

    /// <summary>The trusses and the towers are whole in the pictures: no pixel of them at an edge, and each is seen.</summary>
    [Fact]
    public void TheRiggingIsWholeInEveryPicture()
    {
        foreach (var crew in new[] { false, true })
            foreach (var view in new[] { StageView.Front, StageView.Oblique, StageView.Audience })
            {
                var camera = SampleStage.Cameras(crew).Of(view);
                foreach (var piece in SampleStage.Pieces.Where(p => p.Name != "Back wall"))
                    foreach (var (min, max) in piece.Boxes)
                        foreach (var corner in new[] { min, max, new Vec3d(min.X, max.Y, max.Z), new Vec3d(max.X, max.Y, max.Z), new Vec3d(min.X, max.Y, min.Z) })
                        {
                            var p = camera.Pose.WorldToCamera(corner);
                            Assert.True(p.Z >= camera.NearM, $"{view}: {piece.Name} is cut away");
                            var (x, y) = On(camera, corner);
                            Assert.True(x is >= 0 and < W && y is >= 0 and < H, $"{view}: {piece.Name} is out of the picture at {x}, {y}");
                        }
            }
    }

    /// <summary>A drawing with one layer, its hall in it, makes the pictures of the same drawing with its pieces on layers of their own: the
    /// wide screen is at the same place in each.</summary>
    [Fact]
    public async Task ADrawingWithOneLayerIsFramedAsOneWithSeveral()
    {
        await using var stage = await SampleStage.Start(shared: true, inOne: true);
        Assert.Single(stage.Rig.Engine.Store.Project.Stage.Surfaces, s => !StageViews.IsScreen(s));
        var pictures = await stage.Make();
        var main = SampleStage.Pieces.Single(p => p.Name == "Main screen").Whole;
        foreach (var view in new[] { StageView.Front, StageView.Oblique, StageView.Audience })
        {
            var (camera, picture) = (SampleStage.Cameras().Of(view), pictures[view.ToString().ToLowerInvariant()]);
            bool Blue(int x, int y) => picture[(y * W + x) * 4] > 200 && picture[(y * W + x) * 4 + 2] < 60;
            foreach (var x in new[] { main.Min.X, main.Max.X })
            {
                // The upper corners: nothing stands before them.
                var side = Math.Sign(x);
                var (within, beside) = (On(camera, new Vec3d(x - side * 0.08, main.Max.Y - 0.08, main.Max.Z)), On(camera, new Vec3d(x + side * 0.2, main.Max.Y + 0.08, main.Max.Z)));
                Assert.True(Blue(within.X, within.Y), $"{view}: no screen at {within}");
                Assert.False(Blue(beside.X, beside.Y), $"{view}: screen at {beside}");
            }
        }
    }

    /// <summary>The test card's circle on the portrait screen, seen from straight ahead, is a circle: what is light in the card's upper
    /// half, between its corners and under its name, is as wide as high.</summary>
    [Fact]
    public async Task ACircleOnAPortraitScreenIsRound()
    {
        await using var stage = await SampleStage.Start(shared: false);
        var picture = (await stage.Make())["front"];
        var camera = SampleStage.Cameras().FromFront;
        var side = SampleStage.Pieces.Single(p => p.Name == "Side screen").Whole;
        var (a, b) = (On(camera, new Vec3d(side.Min.X, side.Max.Y, side.Max.Z)), On(camera, new Vec3d(side.Max.X, side.Min.Y, side.Max.Z)));
        int Across(double part) => (int)(a.X + (b.X - a.X) * part);
        int Down(double part) => (int)(a.Y + (b.Y - a.Y) * part);
        var lit = (from y in Enumerable.Range(Down(0.15), Down(0.575) - Down(0.15))
                   from x in Enumerable.Range(Across(0.2), Across(0.8) - Across(0.2))
                   where Light(picture, x, y) > 60
                   select (X: x, Y: y)).ToArray();
        var (wide, high) = (lit.Max(p => p.X) - lit.Min(p => p.X) + 1, lit.Max(p => p.Y) - lit.Min(p => p.Y) + 1);
        log.WriteLine($"{wide} wide, {high} high");
        Assert.InRange(wide, 40, Across(0.8) - Across(0.2) - 2);
        Assert.InRange(high / (double)wide, 0.95, 1.05);
    }
}

file static class Along
{
    /// <summary>How far along a ray each side's plane is.</summary>
    public static Vec3d Over(this Vec3d a, Vec3d ray) => new(a.X / ray.X, a.Y / ray.Y, a.Z / ray.Z);
}
