using System.Text.Json;
using PlayMap.Core.Bus;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Tests.Optimise;
using PlayMap.Render.Platform;
using Xunit.Abstractions;
using HostRig = PlayMap.Engine.Tests.Rendering.HostRig;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>A title's whole way: a package Patterns' own tool made goes in by the wire, the real worker makes its versions, and the node's renderer
/// draws its pictures and both versions as layers over black, white and a blue, each as the package's own files are there.</summary>
[Collection("render host")]
public sealed class PackageOnTheAirTests(ITestOutputHelper log)
{
    private const int W = 960;
    private const int H = 540;
    private const int UpW = 1315;
    private const int UpH = 740;
    private const double Up = 1.37;

    /// <summary>The layers beside each other: what plays, and the floors of its PSNR at its own size and scaled up over white.</summary>
    private static readonly (string Plays, double Own, double Scaled)[] Layers = [("pictures", 0, 0), ("hap_q_alpha", 48, 50), ("hap_alpha", 45, 48)];

    private static async Task<MediaVersion> Optimise(OptimiseRig node, string line)
    {
        using var reply = JsonDocument.Parse(await node.Ok(line));
        var job = reply.RootElement.GetProperty("jobs")[0].GetProperty("id").GetString()!;
        await node.Until(() => JobStates.IsOver(node.Job(job).State), "the job's end");
        Assert.True(node.Job(job).State == JobStates.Done, node.Job(job).Words);
        return node.Engine.Store.Project.Media[0].Versions.Single(v => v.Id == node.Job(job).Version);
    }

    private static Canvas Stage(string id, string ground, int w, int h, params string[] plays) =>
        new(id, id, w * plays.Length, h, ground, [.. plays.Select((p, i) => new Layer($"ly_{id}_{i}", p, SourceRef.Playlist("pl_" + p), new RectD(i * w, 0, w, h), 1, LayerBlend.Normal, true))]);

    /// <summary>One layer's place in an output's BGRA picture, as RGB.</summary>
    private static byte[] Rgb(byte[] bgra, int layer, int w, int h)
    {
        var (rgb, stride) = (new byte[w * h * 3], bgra.Length / h / 4);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var (i, o) = ((y * stride + layer * w + x) * 4, (y * w + x) * 3);
                (rgb[o], rgb[o + 1], rgb[o + 2]) = (bgra[i + 2], bgra[i + 1], bgra[i]);
            }
        }
        return rgb;
    }

    [FfmpegTheory]
    [InlineData("core330")]
    [InlineData("es300")]
    public async Task ATitleOfAPackageIsItsPicturesOverEveryGround(string dialect)
    {
        var manifest = TitlePackages.Read(TitlePackages.Wide);
        var (title, rate) = (Assert.Single(manifest.Outputs), manifest.Rate!.Value);
        Assert.Equal((W, H, FrameRate.Fps5994), (title.Width, title.Height, rate));
        var pictures = Enumerable.Range(0, manifest.Frames).Select(f => OptimiseClips.Rgba(Path.Combine(TitlePackages.Wide, manifest.PictureOf(title, f)))).ToArray();

        await using var node = OptimiseRig.Start();
        await node.Ok("PACKAGE IMPORT " + WireGrammar.Quote(TitlePackages.Wide));
        await node.Engine.WhenPackaged.WaitAsync(OptimiseRig.Patience);
        var words = node.Engine.PackageImport!.Words;
        Assert.True(node.Engine.PackageImport.State == "done", words);
        // The line that the import's own words end in.
        var line = words[words.IndexOf("MEDIA OPTIMISE", StringComparison.Ordinal)..];
        MediaVersion[] versions = [await Optimise(node, line), await Optimise(node, line + " TO hap-alpha")];
        var item = Assert.Single(node.Engine.Store.Project.Media);

        var grounds = OverColours.Grounds.Select((g, i) => Stage("cv_" + i, $"#{g.R:X2}{g.G:X2}{g.B:X2}", W, H, [.. Layers.Select(l => l.Plays)]));
        Canvas[] canvases = [.. grounds, Stage("cv_up", "#FFFFFF", UpW, UpH, [.. Layers.Skip(1).Select(l => l.Plays)])];
        var show = Project.CreateDefault("Titles") with
        {
            Media = [.. Layers.Select((l, i) => item with { Id = "md_" + l.Plays, Versions = i == 0 ? [] : [versions[i - 1]] })],
            Playlists = [.. Layers.Select(l => new Playlist("pl_" + l.Plays, l.Plays, [PlaylistItem.For("it_" + l.Plays, SourceRef.Media("md_" + l.Plays), l.Plays) with { End = EndAction.Hold }], false, null))],
            Canvases = [.. canvases],
            Outputs = [.. canvases.Select(c => HostRig.Screen("op_" + c.Id, SourceRef.Canvas(c.Id), c.Width, c.Height) with { Mode = OutputMode.Canvas })],
        };
        await using var screen = HostRig.Start(show, node.Media, RenderHostOptions.Default with { Windows = false, Platform = new PlatformRequest("gl", dialect) });
        Assert.Equal(dialect, screen.Host.Machine().Dialect);
        var start = screen.Clock.NowNs;
        foreach (var layer in Layers)
            await screen.Ok("PLAYLIST GO pl_" + layer.Plays);
        Assert.True(await Host.Eventually.TrueAsync(() => node.Media.OpenDecoders().Count == 2, 30_000), "the versions' decoders");
        Assert.Equal(["hap_alpha", "hap_q_alpha"], node.Media.OpenDecoders().Select(d => d.Codec).Order());

        var (own, up) = (new OverColours.Difference?[Layers.Length], new OverColours.Difference?[Layers.Length]);
        double Psnr(byte[] shown, int layer, byte[] to) => OverColours.Compare(Rgb(shown, layer, W, H), to, pictures[0], W).Psnr;
        for (var k = 0; k < pictures.Length; k++)
        {
            screen.Clock.NowNs = start + (rate.TimeOf(k) + rate.TimeOf(k + 1)) / 2;
            var picture = pictures[k];
            for (var g = 0; g < OverColours.Grounds.Length; g++)
            {
                var right = OverColours.Over(picture, OverColours.Grounds[g]);
                var before = OverColours.Over(pictures[Math.Max(0, k - 1)], OverColours.Grounds[g]);
                // The instant's own is up once the pictures are within 2 levels of it, and no version is nearer to the one before. The
                // decibel is for two pictures that are all but one: either may be the nearer after a block codec.
                var px = await screen.ReadUntil("op_cv_" + g, p => OverColours.Compare(Rgb(p, 0, W, H), right, picture, W).Most <= 2
                    && Enumerable.Range(1, Layers.Length - 1).All(l => Psnr(p, l, right) >= Psnr(p, l, before) - 1));
                for (var l = 0; l < Layers.Length; l++)
                {
                    var d = OverColours.Compare(Rgb(px, l, W, H), right, picture, W);
                    own[l] = own[l]?.Worse(d) ?? d;
                }
            }
            if (k % 3 != 1)
                continue;
            var large = OverColours.Scaled(picture, W, H, Up, right: true);
            var white = OverColours.Over(large, OverColours.Grounds[1]);
            var scaled = await screen.Read("op_cv_up");
            for (var l = 1; l < Layers.Length; l++)
            {
                var d = OverColours.Compare(Rgb(scaled, l - 1, UpW, UpH), white, large, UpW);
                up[l] = up[l]?.Worse(d) ?? d;
            }
        }
        for (var l = 0; l < Layers.Length; l++)
            log.WriteLine($"{dialect}, {Layers[l].Plays}: at its own size {own[l]}; scaled over white {up[l]?.ToString() ?? "not measured"}");
        for (var l = 1; l < Layers.Length; l++)
        {
            Assert.True(own[l]!.Value.Psnr >= Layers[l].Own && Math.Abs(own[l]!.Value.Edge) <= 1, $"{Layers[l].Plays} at its own size {own[l]}");
            Assert.True(up[l]!.Value.Psnr >= Layers[l].Scaled && Math.Abs(up[l]!.Value.Edge) <= 1, $"{Layers[l].Plays} scaled {up[l]}");
        }
    }
}
