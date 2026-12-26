using System.Text.Json;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Media;
using FfmpegFactAttribute = PlayMap.Engine.Tests.Host.FfmpegFactAttribute;
using HostRig = PlayMap.Engine.Tests.Rendering.HostRig;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>An image sequence at the node's door: a folder or a pattern that is one run imports and plays; one that is not is refused in
/// words, has no hash, reads "unplayable" and never reaches the air; and a project that already names such a folder plays the pictures it
/// played.</summary>
[Collection("render host")]
public sealed class SequenceImportTests
{
    private static OptimiseRig Start(Project? project = null, bool render = false, DirectoryInfo? dir = null)
    {
        var rig = OptimiseRig.Start(project, render, dir: dir);
        rig.Media.Said += words => rig.Engine.Journal.Add("media", words, ok: false);
        return rig;
    }

    private static async Task<string> Import(OptimiseRig rig, string location, string name = "Titles")
    {
        using var reply = JsonDocument.Parse(await rig.Ok($"MEDIA IMPORT {WireGrammar.Quote(location)} {name}"));
        var id = reply.RootElement.GetProperty("id").GetString()!;
        await rig.Until(() => rig.Engine.Store.Project.FindMedia(id) is { } m && (m.Kind != MediaKind.Video || m.ContentHash.Length > 0), "the import");
        return id;
    }

    private static async Task<JsonElement> Row(OptimiseRig rig, string id)
    {
        while (true)
        {
            using var list = JsonDocument.Parse(await rig.Ok("MEDIA LIST"));
            var row = list.RootElement.EnumerateArray().Single(r => r.GetProperty("id").GetString() == id).Clone();
            if (row.GetProperty("words").GetString() != Engine.Host.MediaBackend.Checking)
                return row;
            await Task.Delay(20);
        }
    }

    [FfmpegFact]
    public async Task ARefusedImportNeverReachesTheAirAndSaysWhy()
    {
        var project = HostRig.WithOutputs(HostRig.Screen("op_1", SourceRef.None, 32, 18));
        await using var rig = Start(project, render: true);
        var folder = SequenceClips.Folder(rig.Dir.FullName, "two", "s_00000.png", "s_00001.png", "other_001.png");
        const string words = "two sequences here: other_%03d.png (1) and s_%05d.png (2) — import one by its pattern";
        var id = await Import(rig, folder);

        var item = rig.Engine.Store.Project.FindMedia(id)!;
        Assert.Equal((MediaKind.ImageSequence, "", MediaInfo.Unknown), (item.Kind, item.ContentHash, item.Info));
        Assert.Null(rig.Media.Open(item));
        var row = await Row(rig, id);
        Assert.Equal(("unplayable", words), (row.GetProperty("state").GetString(), row.GetProperty("words").GetString()));
        Assert.True(row.GetProperty("present").GetBoolean());
        Assert.False(row.GetProperty("ready").GetBoolean());
        var said = Assert.Single(rig.Engine.Journal.Recent(50), r => r.Text.Contains("two sequences here", StringComparison.Ordinal));
        Assert.Equal($"two imported, but it will not play here: {words}", said.Text);

        await rig.Ok($"OUTPUT SOURCE op_1 media:{id}");
        await rig.Host!.FramesAsync(10).WaitAsync(OptimiseRig.Patience);
        var px = (await rig.Host.ReadOutputAsync("op_1").WaitAsync(OptimiseRig.Patience))!;
        Assert.Equal((0, 0, 0), HostRig.At(px, 32, 16, 9));
        // The same output does show a run that is one: what it did not draw above was the refusal's doing.
        var one = await Import(rig, Path.Combine(folder, "s_%05d.png"));
        await rig.Ok($"OUTPUT SOURCE op_1 media:{one}");
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (HostRig.At(px, 32, 16, 9).R <= 20)
        {
            Assert.True(waited.Elapsed < OptimiseRig.Patience, "the run's picture never came");
            await rig.Host.FramesAsync(2).WaitAsync(OptimiseRig.Patience);
            px = (await rig.Host.ReadOutputAsync("op_1").WaitAsync(OptimiseRig.Patience))!;
        }
    }

    /// <summary>A refused import has no hash, no count and no rate, so it never plays: not when its folder is put right, and not after the node
    /// starts again on the project. Every word it then says leads to the import that mends it.</summary>
    [FfmpegFact]
    public async Task ARefusedImportStaysRefusedWhenItsFolderIsPutRightAndSaysToImportItAgain()
    {
        string json, id, folder;
        var dir = Directory.CreateTempSubdirectory("playmap-refused-");
        try
        {
            await using (var rig = Start())
            {
                folder = SequenceClips.Folder(dir.FullName, "two", "s_00000.png", "s_00001.png", "s_00002.png", "other_001.png");
                id = await Import(rig, folder);
                File.Delete(Path.Combine(folder, "other_001.png"));
                File.Delete(Path.Combine(folder, "s_00001.png"));
                Assert.Null(rig.Media.Open(rig.Engine.Store.Project.FindMedia(id)!));
                json = ProjectJson.Serialize(rig.Engine.Store.Project);
            }
            await using var next = Start(ProjectJson.Read(json).Project);
            Assert.Null(next.Media.Open(next.Engine.Store.Project.FindMedia(id)!));
            var row = await Row(next, id);
            Assert.Equal(("unplayable", "it was refused when it was imported; its pictures are whole now — import it again"),
                (row.GetProperty("state").GetString(), row.GetProperty("words").GetString()));
            var rate = await next.Run($"MEDIA RATE {id} 50");
            Assert.EndsWith("import it again once its pictures are whole", rate.Payload, StringComparison.Ordinal);
            var again = await Import(next, folder);
            Assert.Equal("ready", (await Row(next, again)).GetProperty("state").GetString());
            using var source = next.Media.Open(next.Engine.Store.Project.FindMedia(again)!);
            Assert.NotNull(source);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [FfmpegFact]
    public async Task APatternPicksOneRunAndAFolderWithAGapPlaysAndSaysSo()
    {
        await using var rig = Start();
        var folder = SequenceClips.Folder(rig.Dir.FullName, "runs", "s_00000.png", "s_00001.png", "s_00004.png", "other_001.png");
        var id = await Import(rig, Path.Combine(folder, "s_%05d.png"));
        var item = rig.Engine.Store.Project.FindMedia(id)!;
        Assert.Equal(MediaKind.ImageSequence, item.Kind);
        Assert.True(ContentHasher.IsValid(item.ContentHash));
        Assert.Equal(3 * 40_000_000, item.Info.DurationNs);
        var row = await Row(rig, id);
        Assert.Equal(("ready", "2 pictures missing, first 00002; rate not given: plays at 25"), (row.GetProperty("state").GetString(), row.GetProperty("words").GetString()));
        Assert.Single(rig.Engine.Journal.Recent(50), r => r.Text == "s imported: 2 pictures missing, first 00002");
        using var source = rig.Media.Open(item);
        Assert.NotNull(source);

        var none = await Import(rig, Path.Combine(folder, "t_%05d.png"));
        row = await Row(rig, none);
        Assert.Equal(("unplayable", "no pictures match t_%05d.png"), (row.GetProperty("state").GetString(), row.GetProperty("words").GetString()));

        var refused = await rig.Run("MEDIA IMPORT " + WireGrammar.Quote(Path.Combine(rig.Dir.FullName, "nothing #1.mov")));
        Assert.False(refused.Ok);
        Assert.StartsWith("no file ", refused.Payload, StringComparison.Ordinal);
        refused = await rig.Run("MEDIA IMPORT " + WireGrammar.Quote(Path.Combine(folder, "s_%09999999999d.png")));
        Assert.StartsWith("no file ", refused.Payload, StringComparison.Ordinal);
    }

    [FfmpegFact]
    public async Task AClipWithAHashInItsNameIsThatClip()
    {
        await using var rig = Start();
        var clip = OptimiseClips.Mpeg4WithAudio(rig.Dir.FullName, 64, 48, 1, "VT #2 %d.mp4");
        var id = await rig.ImportAsync(clip, "VT");
        var item = rig.Engine.Store.Project.FindMedia(id)!;
        Assert.Equal((MediaKind.Video, await ContentHasher.ComputeAsync(clip)), (item.Kind, item.ContentHash));
        Assert.Equal("ready", (await Row(rig, id)).GetProperty("state").GetString());
    }

    /// <summary>An upgrade never blacks out a show that worked: a folder of two runs an older project hashed is opened without being asked
    /// again, its pictures in the order they had, and its row says what is wrong.</summary>
    [FfmpegFact]
    public async Task AnOlderProjectsFolderOfTwoRunsPlaysThePicturesItPlayed()
    {
        await using var rig = Start();
        string[] played = ["other_1.png", "other_2.png", "s_00000.png", "s_00001.png"];
        var folder = SequenceClips.Folder(rig.Dir.FullName, "old", played);
        // The identity: SHA-256 over each picture's name and hash, in the order they play.
        var manifest = new System.Text.StringBuilder();
        foreach (var name in played)
            manifest.Append(name).Append(' ').Append(await ContentHasher.ComputeAsync(Path.Combine(folder, name))).Append('\n');
        var hash = ContentHasher.Prefix + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(manifest.ToString())));
        var info = MediaInfo.Unknown with { DurationNs = 160_000_000, Width = 32, Height = 18, FrameRate = "25/1", VideoCodec = "png", Container = "sequence" };
        var item = new MediaItem("md_old", "Old", MediaKind.ImageSequence, folder, hash, 1, info, []);
        Assert.True(rig.Engine.Store.Apply("old", p => p with { Media = p.Media.Add(item) }).Changed);

        var row = await Row(rig, "md_old");
        Assert.Equal("ready", row.GetProperty("state").GetString());
        Assert.StartsWith("two sequences here: other_%d.png (2) and s_%05d.png (2)", row.GetProperty("words").GetString(), StringComparison.Ordinal);
        using var source = rig.Media.Open(item)!;
        for (var i = 0; i < played.Length; i++)
        {
            var at = i * 40_000_000L + 1;
            source.Prepare(at, false, 1);
            await rig.Until(() => source.IsReadyAt(at), "the picture");
            using var lease = source.Acquire(at)!;
            Assert.Equal(40 + i * 50, First(lease));
        }

        static unsafe int First(Core.Media.VideoFrameLease lease) => *(byte*)lease.Planes[0].Data;
    }
}
