using System.Diagnostics;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Tests.Export;
using PlayMap.Media;

namespace PlayMap.Engine.Tests.Rendering;

/// <summary>On the air, moving pictures that go from their file to one output with no conversion between, and with nothing else drawn: the
/// output shows the picture of each instant.</summary>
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
            var at = ExportShow.Rate.TimeOf(k);
            await node.Engine.Lane.RunAsync(() =>
            {
                clock.NowNs = at;
                node.Engine.Playback.Tick(node.Engine.Store.Project, at);
            });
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

    /// <summary>The number of the picture the output shows; -1 while it shows none (the lower half of each is grey).</summary>
    private static int Shown(byte[] picture) => HostRig.At(picture, 64, 32, 36).G > 64 ? Clips.IndexIn(picture, 64) : -1;
}
