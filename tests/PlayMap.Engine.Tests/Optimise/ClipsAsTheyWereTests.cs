using System.Collections.Immutable;
using System.Text.RegularExpressions;
using PlayMap.Core.Model;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Tests.Host;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>What a clip's optimise answers and does, held to what it was before image sequences were optimised too: the reply to the byte, the
/// job's key, and a disk that is short, which a clip hears of when its job starts and not when it is asked for.</summary>
[Collection("render host")]
public sealed partial class ClipsAsTheyWereTests
{
    private const string Hash = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [FfmpegFact]
    public async Task TheReplyAndTheKeyAreTheOnesTheyWere()
    {
        await using var rig = Rig(0);
        var one = await rig.Run("MEDIA OPTIMISE m1 TO hap");
        Assert.Equal("""{"stage":"accepted","jobs":[{"id":"oj#","media":"m1","to":"hap","key":"ok:71610c91f5ddb409c378cc3dc21371c4"}],"skipped":[]}""", Masked(one.Payload!));
        Assert.Equal(("optimising 1 clip in the background", false), (one.Effect, one.Applied));
        var all = await rig.Run("MEDIA OPTIMISE ALL TO hap");
        Assert.Equal("""{"stage":"accepted","jobs":[{"id":"oj#","media":"m2","to":"hap","key":"ok:dad03855de28abbb61a5f010e65a044d"}],"skipped":[{"media":"m1","why":"already queued (oj#)"}]}""", Masked(all.Payload!));
        Assert.Equal("optimising 1 clip in the background", all.Effect);
        var none = await rig.Run("MEDIA OPTIMISE m1 m2 TO hap");
        Assert.Equal("nothing to do: Clip m1: already queued (oj#); Clip m2: already queued (oj#)", Masked(none.Payload!));
        await rig.Ok("MEDIA OPTIMISE CANCEL ALL");
        Assert.Equal("optimising 2 clips in the background", (await rig.Run("MEDIA OPTIMISE ALL TO hap-q")).Effect);
        await rig.Ok("MEDIA OPTIMISE CANCEL ALL");
    }

    [FfmpegFact]
    public async Task AShortDiskFailsAClipsJobAndNotItsRequest()
    {
        await using var rig = Rig(9_000_000);
        var asked = await rig.Run("MEDIA OPTIMISE m1 TO hap");
        Assert.True(asked.Ok, asked.Payload);
        Assert.Equal("optimising 1 clip in the background", asked.Effect);
        await rig.Until(() => rig.Service.Jobs.Any(j => j.State == JobStates.Failed), "the job's end");
        Assert.Equal("needs 0.0 GB + 9000000 GB margin; # GB free beside *", Beside().Replace(Free().Replace(rig.Service.Jobs.Single().Words, "# GB free"), "beside *"));
    }

    private static OptimiseRig Rig(int minFreeGb)
    {
        var dir = Directory.CreateTempSubdirectory("playmap-optimise-");
        var clip = OptimiseClips.Mpeg4WithAudio(dir.FullName, 64, 48, 0.4);
        var info = MediaInfo.Unknown with { Width = 64, Height = 48, FrameRate = "25/1", DurationNs = 400_000_000, VideoCodec = "mpeg4", PixelFormat = "yuv420p" };
        MediaItem Item(string id, string hash) => new(id, "Clip " + id, MediaKind.Video, clip, hash, new FileInfo(clip).Length, info, []);
        var project = Project.CreateDefault("Optimise") with { Media = ImmutableArray.Create(Item("m1", Hash), Item("m2", Hash[..^1] + "b")) };
        // Held at its first frame, so what is queued stays queued while the replies are read.
        return OptimiseRig.Start(project, options: OptimiseRig.HeldAtFirstFrame(), settings: s => s with { MinFreeGb = minFreeGb }, dir: dir);
    }

    private static string Masked(string reply) => Id().Replace(reply, "oj#");

    [GeneratedRegex("oj[0-9a-f]{8}")]
    private static partial Regex Id();

    [GeneratedRegex("[0-9.]+ GB free")]
    private static partial Regex Free();

    [GeneratedRegex("beside .*")]
    private static partial Regex Beside();
}
