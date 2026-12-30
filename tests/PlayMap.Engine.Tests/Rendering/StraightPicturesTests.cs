using System.Diagnostics;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Export;
using PlayMap.Engine.Tests.Export;
using PlayMap.Media;

namespace PlayMap.Engine.Tests.Rendering;

/// <summary>On the air, moving pictures that go from their file to an output with nothing drawn between that is not theirs: each output shows
/// the picture of each instant, whole.</summary>
[Collection("render host")]
public sealed class StraightPicturesTests
{
    /// <summary>The kinds that go up as RGBA and are drawn from the very texture they went up to. The mask that lands on the output is the
    /// last texture its next frames bind, so the graphics device is left at another unit than the pictures'. An APNG states no length, and
    /// a file with none stands at its start when an output shows it from the library, so it plays from a playlist.</summary>
    [Packages.FfmpegTheory]
    [InlineData("numbers", "", false, 20)]
    [InlineData("numbers.gif", "-c:v gif", false, 8)]
    [InlineData("numbers.apng", "-c:v apng -f apng", true, 8)]
    [InlineData("numbers.mkv", "-c:v ffv1 -pix_fmt bgr0", false, 8)]
    public async Task AnOutputShowsEachPictureOnceAMaskHasLandedOnIt(string name, string codec, bool listed, int frames)
    {
        using var files = new ExportShow();
        var pictures = files.Numbered("numbers", 30);
        var path = codec.Length == 0 ? pictures : files.FromNumbered(pictures, name, codec);
        var imported = await MediaLibrary.ImportAsync(path, new ContentHasher());
        Assert.Equal((codec.Length == 0 ? MediaKind.ImageSequence : MediaKind.Video, ""), (imported.Kind, imported.Message));
        var media = SourceRef.Media("md_numbers");
        var clock = new ManualClock();
        await using var node = HostRig.Start(
            HostRig.WithOutputs(HostRig.Screen("op_t", listed ? SourceRef.Playlist("pl_main") : media, 64, 48)) with
            {
                Media = [imported.ToItem("md_numbers")],
                Playlists = [new Playlist("pl_main", "Main", [PlaylistItem.For("it_a", media, "a")], false, null)],
            },
            new MediaFiles(), clock: clock);
        if (listed)
            await node.Ok("PLAYLIST GO pl_main");
        await node.ReadUntil("op_t", px => Shown(px) == 0);
        await node.Engine.Lane.RunAsync(() => node.Engine.Store.Apply("a mask", p => p with
        {
            Outputs = p.Outputs.Update("op_t", o => o with { Masks = [new Mask("mk_a", "Top", BezierPath.Rectangle(0, 0, 1, 0.875), MaskMode.Add, 0, false, true)] }),
        }));
        await node.ReadUntil("op_t", px => Shown(px) == 0 && HostRig.At(px, 64, 32, 46).G == 0);

        var seen = new List<int> { 0 };
        for (var k = 1; k < frames; k++)
        {
            await At(node, clock, k);
            var waited = Stopwatch.StartNew();
            var shown = Shown(await node.Read("op_t"));
            while (shown != k && waited.Elapsed < HostRig.Patience)
                shown = Shown(await node.Read("op_t"));
            seen.Add(shown);
            if (shown != k)
                break;
        }
        Assert.Equal(Enumerable.Range(0, frames), seen);
    }

    /// <summary>Two outputs of one file with nothing but their own masks between them: the last texture a frame binds is a mask from the first
    /// frame on, so the pictures' next one goes up with the graphics device at a mask's unit. A picture that is written into the other
    /// output's mask shows on that output alone, so each is, to the byte, the one of a node begun at that instant. The mask maps are half
    /// their output's size: at four times the pictures' size a picture fits into them, at one it does not. HAP's blocks and 4:4:4's planes
    /// are drawn into a picture of their own before the output samples it.</summary>
    [Packages.FfmpegTheory]
    [InlineData("numbers", "", 1)]
    [InlineData("numbers", "", 4)]
    [InlineData("numbers.mov", "-c:v hap", 1)]
    [InlineData("numbers.mkv", Tinted, 1)]
    public async Task TwoOutputsWithAMaskEachAreThoseOfANodeBegunAtTheInstant(string name, string codec, int scale)
    {
        using var files = new ExportShow();
        var pictures = files.Numbered("numbers", 30);
        var imported = await MediaLibrary.ImportAsync(codec.Length == 0 ? pictures : files.FromNumbered(pictures, name, codec), new ContentHasher());
        Assert.Equal("", imported.Message);
        var (width, height) = (64 * scale, 48 * scale);
        Output Masked(string id, double w, double h) => HostRig.Screen(id, SourceRef.Media("md_numbers"), width, height) with
        {
            Masks = [new Mask("mk_" + id, "Edge", BezierPath.Rectangle(0, 0, w, h), MaskMode.Add, 0, false, true)],
        };
        var show = HostRig.WithOutputs(Masked("op_a", 1, 0.875), Masked("op_b", 0.875, 1)) with { Media = [imported.ToItem("md_numbers")] };
        // From a picture that is white in places: what is written into a mask is seen where the picture under it is not black.
        const int from = 21;
        var clock = new ManualClock(ExportShow.Rate.TimeOf(from));
        await using var node = await Begun(show, clock);
        Assert.Equal((from, from), (await Both(node, from, width)).Shown);
        for (var k = from + 1; k <= from + 5; k++)
        {
            await At(node, clock, k);
            var run = await Both(node, k, width);
            Assert.Equal((k, k), run.Shown);
            await using var fresh = await Begun(show, new ManualClock(ExportShow.Rate.TimeOf(k)));
            var begun = await Both(fresh, k, width);
            Assert.Equal((k, k), begun.Shown);
            Assert.True(run.A.AsSpan().SequenceEqual(begun.A), $"picture {k} of op_a is not the one of a node begun there");
            Assert.True(run.B.AsSpan().SequenceEqual(begun.B), $"picture {k} of op_b is not the one of a node begun there");
        }
    }

    /// <summary>4:4:4 pictures, a plane a channel, whose colour goes on with their number.</summary>
    private const string Tinted = "-vf format=yuv444p,geq=lum='lum(X,Y)':cb='128+6*N':cr='128-6*N' -c:v ffv1";

    /// <summary>A node with its masks in use, its files opened as a node opens them (HAP as its blocks).</summary>
    private static async Task<HostRig> Begun(Project show, ManualClock clock)
    {
        var node = HostRig.Start(show, new ExportMedia(show.Media), clock: clock);
        await node.Host.Stage!.WhenSettledAsync(node.Engine.Store.Current.Revision).WaitAsync(HostRig.Patience);
        return node;
    }

    private static Task At(HostRig node, ManualClock clock, int picture)
    {
        var at = ExportShow.Rate.TimeOf(picture);
        return node.Engine.Lane.RunAsync(() =>
        {
            clock.NowNs = at;
            node.Engine.Playback.Tick(node.Engine.Store.Project, at);
        });
    }

    /// <summary>Both outputs once each shows the picture asked for, or as they were when the patience ended.</summary>
    private static async Task<(byte[] A, byte[] B, (int A, int B) Shown)> Both(HostRig node, int picture, int width)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var (a, b) = (await node.Read("op_a"), await node.Read("op_b"));
            var shown = (Shown(a, width), Shown(b, width));
            if (shown == (picture, picture) || waited.Elapsed > HostRig.Patience)
                return (a, b, shown);
        }
    }

    /// <summary>The number of the picture the output shows; -1 while it shows none (the lower half of each is grey). The number is read at the
    /// middle of each of its blocks, the picture filling the output.</summary>
    private static int Shown(byte[] picture, int width = 64)
    {
        var scale = width / 64;
        if (HostRig.At(picture, width, 32 * scale, 36 * scale).G <= 64)
            return -1;
        return Enumerable.Range(0, 8).Sum(b => HostRig.At(picture, width, ((b * 8) + 4) * scale, 12 * scale).G > 128 ? 1 << b : 0);
    }
}
