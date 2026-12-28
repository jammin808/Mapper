using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Drawing;
using PlayMap.Engine.Tests.Rendering;
using SkiaSharp;

namespace PlayMap.Engine.Tests.Stills;

/// <summary>A small show taken in from a stage drawing: a deck with a step, a lectern and a riser on it, two towers, a truss on them and one
/// in front, a venue's back wall, a wide screen that shows a flat colour, a portrait one that shows the test card, and a projector. Its
/// pictures are made by the line people send.</summary>
internal sealed class SampleStage : IAsyncDisposable
{
    public const int W = 1920;
    public const int H = 1080;

    private readonly string _folder;

    private SampleStage(HostRig rig, string folder)
    {
        Rig = rig;
        _folder = folder;
    }

    public HostRig Rig { get; }

    /// <summary>How long the last set took, from its line to its end.</summary>
    public TimeSpan Took { get; private set; }

    /// <summary>The set's last words.</summary>
    public string Words => Rig.Engine.Stills!.Words;

    /// <param name="shared">Whether the six sides of a drawn box share its eight corners, or each has four of its own.</param>
    /// <param name="main">What the wide screen shows.</param>
    /// <param name="media">The library <paramref name="main"/> is in.</param>
    /// <param name="inOne">Whether everything but the screens is on one layer, and so comes in as one surface.</param>
    public static async Task<SampleStage> Start(bool shared, SourceRef? main = null, MediaItem? media = null, bool inOne = false)
    {
        var folder = Directory.CreateTempSubdirectory("playmap-sample-stage-").FullName;
        var project = Project.CreateDefault("Sample") with
        {
            Generators = [new Generator("gn_card", "Test card", "pattern.testcard", ParamSet.Empty)],
            Media = media is null ? [] : [media],
            Outputs = [],
        };
        var rig = HostRig.Start(project, media is null ? null : new MediaFiles());
        var sample = new SampleStage(rig, folder);
        try
        {
            await rig.Ok("PROJECT SAVE " + WireGrammar.Quote(Path.Combine(folder, "show.playmap")));
            await rig.Ok("DRAWING READ " + WireGrammar.Quote(Drawn(shared, inOne).Write(Path.Combine(folder, "stage.mvr"))));
            await rig.Engine.WhenDrawn.WaitAsync(HostRig.Patience);
            await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ALL");
            await rig.Engine.WhenDrawn.WaitAsync(HostRig.Patience);
            await rig.Engine.Lane.RunAsync(() => rig.Engine.Store.Apply("the show on the drawing", p => p.WithStage(s => s with
            {
                Projectors = [Lamp],
                Surfaces = [.. s.Surfaces.Select(f => f with
                {
                    Visible = true,
                    Content = f.Name switch
                    {
                        "Main screen" => SurfaceContent.Empty with { Source = main ?? SourceRef.Solid("#2060FF") },
                        "Side screen" => SurfaceContent.Empty with { Source = SourceRef.Generator("gn_card") },
                        _ => f.Content,
                    },
                })],
            })));
            return sample;
        }
        catch
        {
            await sample.DisposeAsync();
            throw;
        }
    }

    /// <summary>A piece of the drawing: the layer it is on, its name and the boxes it is made of, in the stage's metres (x to the audience's
    /// right, y up, z towards the audience). Each screen comes in as a surface, and each other layer's pieces as one.</summary>
    public sealed record Piece(string Layer, string Name, ImmutableArray<(Vec3d Min, Vec3d Max)> Boxes)
    {
        public bool Screen => Layer == "Video";

        public StageBox Whole => new(Boxes.Aggregate(Boxes[0].Min, (a, b) => Vec3d.Min(a, b.Min)), Boxes.Aggregate(Boxes[0].Max, (a, b) => Vec3d.Max(a, b.Max)), Screen);
    }

    public static readonly ImmutableArray<Piece> Pieces =
    [
        One("Set", "Deck", new Vec3d(-6, 0, -3), new Vec3d(6, 0.8, 3)),
        One("Set", "Step", new Vec3d(-5, 0, 3), new Vec3d(-3.4, 0.4, 3.8)),
        One("Set", "Lectern", new Vec3d(-4.2, 0.8, 1.6), new Vec3d(-3.5, 1.95, 2.1)),
        One("Set", "Riser", new Vec3d(-1.8, 0.8, -2), new Vec3d(1.8, 1.1, 0)),
        One("Rigging", "Tower left", new Vec3d(-6.15, 0, -3.75), new Vec3d(-5.85, 6, -3.45)),
        One("Rigging", "Tower right", new Vec3d(5.85, 0, -3.75), new Vec3d(6.15, 6, -3.45)),
        Truss("Back truss", -3.6),
        Truss("Front truss", 4.5),
        One("Hall", "Back wall", new Vec3d(-10, 0, -5), new Vec3d(10, 7.5, -4.8)),
        One("Video", "Main screen", new Vec3d(-3, 1.6, -3.4), new Vec3d(3, 4.975, -3.3)),
        One("Video", "Side screen", new Vec3d(3.8, 1.6, -3.4), new Vec3d(5.7, 4.978, -3.3)),
    ];

    public static readonly Projector Lamp = new("pj_1", "Lamp", Intrinsics.FromThrowRatio(1920, 1080, 2.2), LensDistortion.None,
        Pose.LookAt(new Vec3d(0, 6.2, 10), new Vec3d(0, 3.2875, -3.35), Vec3d.UnitY), 0, "#3EC1F3", false, [], SolveLocks.None, 0);

    /// <summary>The ends of the projector's lines.</summary>
    private static IReadOnlyList<Vec3d> LampLines() =>
        [.. StageLight.Of(Lamp, Pieces.Where(p => p.Screen).Select(p => (Standing(p.Whole), Primitives.Box())), Vec3d.Zero).Lines.SelectMany(l => new[] { l.From, l.To })];

    private static Surface Standing(StageBox box) =>
        new("sf_box", "Box", "ms_box", new Transform3((box.Min + box.Max) * 0.5, Vec3d.Zero, box.Max - box.Min), [], SurfaceContent.Empty, 1, [], true, false, "#808080", ["screen"]);

    private static Piece One(string layer, string name, Vec3d min, Vec3d max) => new(layer, name, [(min, max)]);

    /// <summary>Four long tubes and the uprights between them.</summary>
    private static Piece Truss(string name, double z)
    {
        const double Long = 12.4, Tube = 0.05, Side = 0.4;
        var from = new Vec3d(-Long / 2, 6, z - Side / 2);
        var bars = ImmutableArray.CreateBuilder<(Vec3d, Vec3d)>();
        foreach (var d in (ReadOnlySpan<double>)[0, Side - Tube])
        {
            foreach (var y in (ReadOnlySpan<double>)[0, Side - Tube])
                bars.Add((from + new Vec3d(0, y, d), from + new Vec3d(Long, y + Tube, d + Tube)));
            for (var i = 0; i <= 11; i++)
                bars.Add((from + new Vec3d(i * (Long - Tube) / 11, Tube, d), from + new Vec3d(i * (Long - Tube) / 11 + Tube, Side - Tube, d + Tube)));
        }
        return new Piece("Rigging", name, bars.ToImmutable());
    }

    /// <summary>The cameras its pictures are taken with.</summary>
    public static StageCameras Cameras(bool crew = false) => StageViews.Of(
        [.. Pieces.GroupBy(p => p.Screen ? p.Name : p.Layer).Select(s => new StageBox(s.Select(p => p.Whole.Min).Aggregate(Vec3d.Min), s.Select(p => p.Whole.Max).Aggregate(Vec3d.Max), s.First().Screen))],
        null, crew ? LampLines() : null)!;

    private static DrawingFile Drawn(bool shared, bool inOne)
    {
        var (drawing, id) = (new DrawingFile(), 0);
        foreach (var layer in Pieces.GroupBy(p => inOne && !p.Screen ? "Stage" : p.Layer))
        {
            drawing.Layer(layer.Key);
            foreach (var piece in layer)
            {
                var (min, max) = (piece.Whole.Min, piece.Whole.Max);
                drawing.Shape(++id, piece.Name, Boxes(shared, [.. piece.Boxes.Select(b => (b.Min - min, b.Max - min))]), (min.X * 1000, -max.Z * 1000, min.Y * 1000), piece.Screen);
            }
        }
        return drawing;
    }

    /// <summary>Boxes in one model, in metres from its own near lower left corner: x across, y up, z towards the audience's side of it.</summary>
    private static byte[] Boxes(bool shared, IReadOnlyList<(Vec3d Min, Vec3d Max)> boxes)
    {
        ReadOnlySpan<int> sides = [4, 5, 6, 7, 0, 3, 2, 1, 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7];
        var (points, corners) = (new List<float>(), new List<int>());
        foreach (var (min, max) in boxes)
        {
            Vec3d At(int i) => new(i is 1 or 2 or 5 or 6 ? max.X : min.X, i % 4 < 2 ? min.Z : max.Z, i < 4 ? min.Y : max.Y);
            var first = points.Count / 3;
            void Put(Vec3d p) => points.AddRange([(float)(p.X * 1000), (float)(p.Y * 1000), (float)(p.Z * 1000)]);
            for (var i = 0; i < (shared ? 8 : sides.Length); i++)
                Put(At(shared ? i : sides[i]));
            for (var side = 0; side < 6; side++)
                foreach (var k in (ReadOnlySpan<int>)[0, 1, 2, 0, 2, 3])
                    corners.Add(first + (shared ? sides[side * 4 + k] : side * 4 + k));
        }
        return DrawingFile.Mesh3ds([.. points], [.. corners]);
    }

    /// <summary>The three pictures, by view, BGRA.</summary>
    public async Task<IReadOnlyDictionary<string, byte[]>> Make(bool crew = false, string? keep = null)
    {
        var began = Stopwatch.StartNew();
        await Rig.Ok("STAGE STILL ALL" + (crew ? " CREW" : ""));
        await Rig.Engine.WhenStilled.WaitAsync(HostRig.Patience * 3);
        Took = began.Elapsed;
        Assert.True(Rig.Engine.Stills!.State == "done", Words);
        var made = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var file in Rig.Engine.Stills.Files)
        {
            var path = Path.Combine(_folder, file);
            using var picture = SKBitmap.Decode(path);
            Assert.Equal((W, H), (picture.Width, picture.Height));
            using var bgra = new SKBitmap(new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            Assert.True(picture.CopyTo(bgra, SKColorType.Bgra8888));
            var view = Path.GetFileNameWithoutExtension(file).Split('-').First(w => w is "front" or "oblique" or "audience");
            made[view] = bgra.Bytes;
            if (keep is not null)
                File.Copy(path, Path.Combine(keep, view + (crew ? "-crew" : "") + ".png"), overwrite: true);
        }
        return made;
    }

    public async ValueTask DisposeAsync()
    {
        await Rig.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }
}
