using System.Text.Json;
using PlayMap.Core.Bus;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Core.Wire;
using PlayMap.Engine.Host;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Show;
using PlayMap.Engine.Tests.Host;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Media.Hap;
using Xunit.Abstractions;
using HostRig = PlayMap.Engine.Tests.Rendering.HostRig;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>An optimised sequence on the air: a set Patterns wrote, imported, made into a version by the real worker and played by the node's
/// renderer over black, white and a blue, beside the same pictures played as a sequence. Then when a version plays and when the pictures do, and a
/// node that has the version and not the pictures.</summary>
[Collection("render host")]
public sealed class SequencePlaysTests(ITestOutputHelper log)
{
    private const int W = 960;
    private const int H = 540;
    private const int UpW = 1315;
    private const int UpH = 740;
    private const long Start = 5_000_000_000;
    private const long PictureNs = 20_000_000;

    private static MediaItem Item(OptimiseRig rig, string id) => rig.Engine.Store.Project.FindMedia(id)!;

    private static async Task<string> Import(OptimiseRig rig, string location, string name)
    {
        using var reply = JsonDocument.Parse(await rig.Ok($"MEDIA IMPORT {WireGrammar.Quote(location)} {name}"));
        var id = reply.RootElement.GetProperty("id").GetString()!;
        await rig.Until(() => rig.Engine.Store.Project.FindMedia(id) is { ContentHash.Length: > 0 }, "the import");
        return id;
    }

    private static async Task<MediaVersion> Optimise(OptimiseRig rig, string media, string to = "")
    {
        using var reply = JsonDocument.Parse(await rig.Ok($"MEDIA OPTIMISE {media}{(to.Length > 0 ? " TO " + to : "")}"));
        var job = reply.RootElement.GetProperty("jobs")[0].GetProperty("id").GetString()!;
        await rig.Until(() => JobStates.IsOver(rig.Job(job).State), "the job's end");
        Assert.True(rig.Job(job).State == JobStates.Done, rig.Job(job).Words);
        return Item(rig, media).Versions.Single(v => v.Id == rig.Job(job).Version);
    }

    private static Task Edit(OptimiseRig rig, Func<Project, Project> change) =>
        rig.Engine.Lane.RunAsync(() => rig.Engine.Store.Replace(change(rig.Engine.Store.Project), "the test's show"));

    private static PlaylistItem Entry(string id, string media, EndAction end = EndAction.Hold) => PlaylistItem.For(id, SourceRef.Media(media), id) with { End = end };

    private static Canvas Stage(string id, int w, int h, string ground, params (string Playlist, RectD Rect)[] layers) =>
        new(id, id, w, h, ground, [.. layers.Select((l, i) => new Layer($"ly_{id}_{i}", l.Playlist, SourceRef.Playlist(l.Playlist), l.Rect, 1, LayerBlend.Normal, true))]);

    private static Output Shown(string id, Canvas canvas) => HostRig.Screen(id, SourceRef.Canvas(canvas.Id), canvas.Width, canvas.Height) with { Mode = OutputMode.Canvas };

    private static byte[] Rgb(byte[] bgra, int stride, int left, int width, int height)
    {
        var rgb = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (i, o) = ((y * stride + left + x) * 4, (y * width + x) * 3);
                (rgb[o], rgb[o + 1], rgb[o + 2]) = (bgra[i + 2], bgra[i + 1], bgra[i]);
            }
        }
        return rgb;
    }

    private static int Most(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var most = 0;
        for (var i = 0; i < a.Length; i++)
            most = Math.Max(most, Math.Abs(a[i] - b[i]));
        return most;
    }

    private static async Task<byte[]> Frame(OptimiseRig rig, string output)
    {
        await rig.Host!.FramesAsync(3).WaitAsync(OptimiseRig.Patience);
        return await rig.Host.ReadOutputAsync(output) ?? throw new InvalidOperationException($"{output} has no picture");
    }

    /// <summary>The floors are of the picture over each ground: at its own size, scaled up by the renderer's own sampling, and along the edges of
    /// what is drawn, where a fill left out, an alpha used twice or an alpha taken as used already each shows.</summary>
    [FfmpegFact]
    public Task TheVersionOnTheAirIsThePicturesOverEveryGroundInHapQAlpha() => PlaysAsThePictures("", "hap_q_alpha", 48, 50);

    [FfmpegFact]
    public Task TheVersionOnTheAirIsThePicturesOverEveryGroundInHapAlpha() => PlaysAsThePictures("hap-alpha", "hap_alpha", 45, 48);

    private async Task PlaysAsThePictures(string to, string codec, double floor, double scaledFloor)
    {
        var files = PlayMap.Media.ImageSequence.Resolve(OverColours.PatternsFolder());
        var pictures = files.Select(OptimiseClips.Rgba).ToArray();
        await using var rig = OptimiseRig.Start(render: true);
        var id = await Import(rig, OverColours.PatternsFolder(), "Title");
        var version = await Optimise(rig, id, to);
        var grounds = OverColours.Grounds.Select((g, i) => Stage($"cv_{i}", W * 2, H, $"#{g.R:X2}{g.G:X2}{g.B:X2}", ("pl_pictures", new RectD(0, 0, W, H)), ("pl_version", new RectD(W, 0, W, H)))).ToArray();
        var up = Stage("cv_up", UpW, UpH, "#FFFFFF", ("pl_version", new RectD(0, 0, UpW, UpH)));
        await Edit(rig, p => p with
        {
            Media = p.Media.Add(Item(rig, id) with { Id = "md_pictures", Name = "Pictures", Versions = [] }),
            Playlists = [new Playlist("pl_version", "Version", [Entry("it_version", id)], false, null), new Playlist("pl_pictures", "Pictures", [Entry("it_pictures", "md_pictures")], false, null)],
            Canvases = [.. grounds, up],
            Outputs = [.. grounds.Select((c, i) => Shown($"op_{i}", c)), Shown("op_up", up)],
        });
        await rig.Ok("PLAYLIST GO pl_version");
        await rig.Ok("PLAYLIST GO pl_pictures");
        await rig.Until(() => rig.Media.OpenDecoders().Any(d => d.ItemId == id), "the version's decoder");
        var open = Assert.Single(rig.Media.OpenDecoders());
        Assert.Equal((id, codec), (open.ItemId, open.Codec));
        Assert.IsType<HapVideoSource>(open.Source);
        Assert.True(version.Info.HasAlpha);

        OverColours.Difference? own = null, scaled = null;
        for (var k = 0; k < files.Count; k++)
        {
            rig.Clock.NowNs = Start + k * PictureNs + PictureNs / 2;
            var picture = pictures[k];
            var right = OverColours.Over(picture, OverColours.Grounds[0]);
            // The sequence says which picture the instant is; the version beside it is held to that one.
            var seen = 255;
            for (var tries = 0; seen > 1 && tries < 200; tries++)
                seen = Most(Rgb(await Frame(rig, "op_0"), W * 2, 0, W, H), right);
            Assert.True(seen <= 1, $"picture {k} never came: {seen} levels off");
            for (var g = 0; g < OverColours.Grounds.Length; g++)
            {
                right = OverColours.Over(picture, OverColours.Grounds[g]);
                var px = await Frame(rig, "op_" + g);
                Assert.True(Most(Rgb(px, W * 2, 0, W, H), right) <= 1, $"picture {k} over {OverColours.Grounds[g].Name}");
                var d = OverColours.Compare(Rgb(px, W * 2, W, W, H), right, picture, W);
                own = own?.Worse(d) ?? d;
            }
            if (k % 4 != 3)
                continue;
            var large = OverColours.Scaled(picture, W, H, 1.37, right: true);
            var s = OverColours.Compare(Rgb(await Frame(rig, "op_up"), UpW, 0, UpW, UpH), OverColours.Over(large, OverColours.Grounds[1]), large, UpW);
            scaled = scaled?.Worse(s) ?? s;
        }
        log.WriteLine($"{codec} on the air: at its own size {own}; scaled over white {scaled}");
        Assert.True(own!.Value.Psnr >= floor && Math.Abs(own.Value.Edge) <= 1, $"at its own size {own}");
        Assert.True(scaled!.Value.Psnr >= scaledFloor && Math.Abs(scaled.Value.Edge) <= 1, $"scaled {scaled}");
        Assert.Same(open.Source, Assert.Single(rig.Media.OpenDecoders()).Source);
    }

    private static string Grey(OptimiseRig rig, string name = "grey", int pictures = 5) =>
        SequenceClips.Folder(rig.Dir.FullName, name, [.. Enumerable.Range(0, pictures).Select(i => $"g_{i:00000}.png")]);

    private static async Task<string> GreyRated(OptimiseRig rig, string rate = "50", string name = "Grey")
    {
        var id = await Import(rig, Grey(rig, name), name);
        await rig.Ok($"MEDIA RATE {id} {rate}");
        return id;
    }

    private static Project Screen(SourceRef source) =>
        Project.CreateDefault("Optimise") with { Outputs = [HostRig.Screen("op_1", source, SequenceClips.Width, SequenceClips.Height)] };

    /// <summary>The level on the screen, once it is the one that is waited for.</summary>
    private static async Task Level(OptimiseRig rig, int level)
    {
        var at = (-1, -1, -1);
        for (var tries = 0; Math.Abs(at.Item1 - level) > 4 && tries < 300; tries++)
            at = HostRig.At(await Frame(rig, "op_1"), SequenceClips.Width, SequenceClips.Width / 2, SequenceClips.Height / 2);
        Assert.True(Math.Abs(at.Item1 - level) <= 4, $"{at} is not {level}");
    }

    /// <summary>A picture that is up stays up while its version lands and while what plays is chosen: each is for the item's next open.</summary>
    [FfmpegFact]
    public async Task AVersionIsPlayedFromTheItemsNextOpenAndNothingOpenChanges()
    {
        await using var rig = OptimiseRig.Start(Screen(SourceRef.None), render: true);
        var id = await GreyRated(rig);
        await rig.Ok($"OUTPUT SOURCE op_1 media:{id}");
        await Level(rig, 40);
        var version = await Optimise(rig, id);
        await Level(rig, 40);
        Assert.Empty(rig.Media.OpenDecoders());

        async Task Again(int decoders)
        {
            // What is not shown for that many frames is closed at the sweep after them, the pictures as a clip; only then is the item's
            // next open a new one.
            await rig.Ok("OUTPUT SOURCE op_1 none");
            await rig.Host!.FramesAsync(2 * EngineSources.IdleFrames).WaitAsync(OptimiseRig.Patience);
            await rig.Until(() => rig.Media.OpenDecoders().Count == 0, "the close");
            await rig.Ok($"OUTPUT SOURCE op_1 media:{id}");
            await Level(rig, 40);
            Assert.Equal(decoders, rig.Media.OpenDecoders().Count);
        }
        await Again(1);
        var open = Assert.Single(rig.Media.OpenDecoders());
        Assert.Equal("hap_q", open.Codec);
        Assert.IsType<HapVideoSource>(open.Source);

        await rig.Ok($"MEDIA USE {id} SOURCE");
        await Level(rig, 40);
        Assert.Same(open.Source, Assert.Single(rig.Media.OpenDecoders()).Source);
        await Again(0);
        await rig.Ok($"MEDIA USE {id} {version.Id}");
        await Again(1);
        await rig.Ok($"MEDIA USE {id} AUTO");

        // At another rate the version's times are wrong, and the pictures play.
        await rig.Ok($"MEDIA RATE {id} 25");
        await Again(0);
        await rig.Ok($"MEDIA RATE {id} 50");
        await Again(1);
    }

    /// <summary>Through a loop's end and into the playlist's next item, the version and the pictures it is of show the same.</summary>
    [FfmpegFact]
    public async Task ItLoopsAndGivesWayToTheNextItemAsThePicturesDo()
    {
        await using var rig = OptimiseRig.Start(Screen(SourceRef.Playlist("pl_1")), render: true);
        var id = await GreyRated(rig);
        var next = await GreyRated(rig, name: "Next");
        await Optimise(rig, id);
        await Optimise(rig, next);
        foreach (var use in new[] { "SOURCE", "AUTO" })
        {
            if (use == "SOURCE")
            {
                await rig.Ok($"MEDIA USE {id} SOURCE");
                await rig.Ok($"MEDIA USE {next} SOURCE");
            }
            else
            {
                await rig.Ok($"MEDIA USE {id} AUTO");
                await rig.Ok($"MEDIA USE {next} AUTO");
            }
            // Entries of their own each time, so each opens what is to play and nothing is kept from the time before.
            var (first, second) = ("it_a_" + use, "it_b_" + use);
            await Edit(rig, p => p with { Playlists = [new Playlist("pl_1", "Two", [Entry(first, id, EndAction.Next), Entry(second, next, EndAction.Next)], true, null)] });
            var start = rig.Clock.NowNs;
            await rig.Ok("PLAYLIST GO pl_1 #1");
            // Five pictures of an item, five of the next, and round again.
            foreach (var i in new[] { 0, 3, 4, 5, 8, 9, 10, 14 })
            {
                rig.Clock.NowNs = start + i * PictureNs + PictureNs / 2;
                await Level(rig, 40 + i % 5 * 40);
                Assert.Equal(i % 10 < 5 ? first : second, rig.Engine.Snapshot.Playback.Playlists["pl_1"].ItemId);
            }
            var open = rig.Media.OpenDecoders();
            if (use == "AUTO")
                Assert.All(open, d => Assert.Equal("hap_q", d.Codec));
            Assert.Equal(use == "AUTO", open.Count > 0);
        }
    }

    private static async Task<IReadOnlyList<PreflightRow>> Rows(OptimiseRig rig, IPreflightCheck check) =>
        await check.RunAsync(new PreflightContext(rig.Engine, PreflightDepth.Quick, false), CancellationToken.None);

    /// <summary>A show opened on another node: the version's file came by its hash, the folder of pictures did not.</summary>
    [FfmpegFact]
    public async Task ANodeWithTheVersionAndNotThePicturesPlaysIt()
    {
        await using var made = OptimiseRig.Start(Screen(SourceRef.None));
        var id = await GreyRated(made);
        var version = await Optimise(made, id);
        var item = Item(made, id) with { Location = Path.Combine(made.Dir.FullName, "elsewhere", "grey") };

        await using var rig = OptimiseRig.Start(Screen(SourceRef.Media(id)) with { Media = [item] }, render: true);
        await rig.Until(() => rig.Media.Readiness(item).Words != MediaBackend.Checking, "the check");
        Assert.False(rig.Media.Readiness(item).Present);
        var row = Assert.Single(await Rows(rig, new MediaCheck()), r => r.Id == "media:" + id);
        Assert.Equal((Light.Red, "missing", $"Grey is an image sequence, and its pictures are not on this machine — copy the folder, or fetch its version {version.Id}", $"MEDIA FETCH {id} VERSION {version.Id}"),
            (row.Light, row.Value, row.Note, row.Fix));
        Assert.Empty(rig.Media.OpenDecoders());

        rig.Media.AddVerified(version.ContentHash, made.Media.PathForHash(version.ContentHash)!, "grey.mov");
        var ready = rig.Media.Readiness(item);
        Assert.Equal((true, true, true, $"{version.Id} plays: the pictures are not on this node"), (ready.Present, ready.Verified, ready.Decodable, ready.Words));
        await rig.Ok("OUTPUT SOURCE op_1 none");
        await rig.Host!.FramesAsync(3).WaitAsync(OptimiseRig.Patience);
        await rig.Ok($"OUTPUT SOURCE op_1 media:{id}");
        await Level(rig, 40);
        Assert.Equal("hap_q", Assert.Single(rig.Media.OpenDecoders()).Codec);
        Assert.DoesNotContain(await Rows(rig, new MediaCheck()), r => r.Id == "media:" + id && r.Light == Light.Red);
        // The rate is the item's, so a node without the pictures still knows the version is of another one.
        await rig.Ok($"MEDIA RATE {id} 25");
        Assert.False(rig.Media.Readiness(Item(rig, id)).Present);
        Assert.Null(Assert.Single(await Rows(rig, new MediaCheck()), r => r.Id == "media:" + id).Fix);
    }

    /// <summary>Preflight says that a large sequence plays a file a picture, with the line that makes its version; not of a small one, not
    /// before its rate is said, not of one the rules keep, and not once a version plays.</summary>
    [FfmpegFact]
    public async Task ALargeSequenceThatPlaysFromItsPicturesIsAmberWithTheLineThatMakesAVersion()
    {
        await using var rig = OptimiseRig.Start(Screen(SourceRef.None));
        var id = await GreyRated(rig);
        await rig.Ok($"OUTPUT SOURCE op_1 media:{id}");
        async Task<PreflightRow?> Row() => (await Rows(rig, new OptimisePreflight())).SingleOrDefault(r => r.Id == "optimise.sequence:" + id);
        Assert.Null(await Row());
        Task Info(Func<MediaInfo, MediaInfo> change) => Edit(rig, p => p with { Media = [.. p.Media.Select(m => m.Id == id ? m with { Info = change(m.Info) } : m)] });
        await Info(i => i with { Width = 1920, Height = 1080 });
        var row = await Row();
        Assert.Equal((Light.Amber, "plays from its pictures", $"MEDIA OPTIMISE {id}", "Grey is 5 pictures · 50/1, 1920×1080: this node decodes a file a picture on the CPU — a HAP version plays on the GPU"),
            row is { } r ? (r.Light, r.Value, r.Fix, r.Note) : default);
        await Info(i => i with { VideoCodec = "exr" });
        Assert.Null(await Row());
        await Info(i => i with { VideoCodec = "hdr", PixelFormat = "gbrpf32le" });
        Assert.Null(await Row());
        await Info(i => i with { VideoCodec = "png", PixelFormat = "gray", FrameRate = "" });
        Assert.Null(await Row());
        await Info(i => i with { FrameRate = "50/1" });
        await Edit(rig, p => p with { Optimise = p.Optimise with { Mode = OptimiseMode.Never } });
        Assert.Null(await Row());
        await Edit(rig, p => p with { Optimise = p.Optimise with { Mode = OptimiseMode.Ask } });
        Assert.NotNull(await Row());

        var version = await Optimise(rig, id, "hap");
        Assert.Null(await Row());
        await rig.Ok($"MEDIA USE {id} SOURCE");
        row = await Row();
        Assert.Null(row!.Fix);
        Assert.Contains($"it has {version.Id}, and ", row.Note, StringComparison.Ordinal);
    }
}
