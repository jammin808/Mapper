using System.Text.Json;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Tests.Host;
using PlayMap.Engine.Tests.Optimise;
using PlayMap.Engine.Tests.Sync;
using PlayMap.Media;

namespace PlayMap.Engine.Tests.Fleet;

/// <summary>An image sequence on a hot backup: its pictures do not travel, a version of it does. One whose version came plays and is not called
/// missing; one with neither is counted, with what brings it and no line that would fail.</summary>
public sealed class BackupSequenceTests
{
    private const long Second = SyncRig.Second;

    private static string Words(HostRig rig) => BackupRig.Fleet(rig).GetProperty("mirror").GetProperty("words").GetString()!;

    [Fact]
    public async Task AVersionTravelsAndThePicturesDoNot()
    {
        var clock = new ManualClock(1_000 * Second);
        var time = new ManualTime();
        await using var a = await BackupRig.StartAsync("FOH-A", BackupRig.PrimaryId, clock, time);
        await using var b = await BackupRig.StartAsync("FOH-B", BackupRig.BackupId, clock, time);
        var file = Path.Combine(a.Dir.FullName, "version.mov");
        await File.WriteAllBytesAsync(file, [.. Enumerable.Range(0, 20_000).Select(i => (byte)(i * 7))]);
        var hash = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(file)));
        a.Host.Media.AddVerified(hash, file, "version.mov");
        var info = MediaInfo.Unknown with { FrameRate = "50/1", DurationNs = 100_000_000 };
        var titles = new MediaItem("md_titles", "Titles", MediaKind.ImageSequence, "/nowhere/titles", "sha256:" + new string('7', 64), 5_000, info, []);
        var recipe = Recipe.For("hap-q-alpha", EncodeQuality.Show);
        var version = new MediaVersion("mv_1", "hap-q-alpha", recipe.Canonical(), recipe.KeyFor(titles), hash, 20_000, info,
            new VersionQuality(50, 48, 3, 0), Recipe.EncoderFor(titles), BackupRig.PrimaryId, 1);
        titles = titles with { Versions = [version] };
        var plain = titles with { Id = "md_plain", Name = "Plain", ContentHash = "sha256:" + new string('8', 64), Versions = [] };
        await SyncRig.OpenShowAsync(a, SyncRig.Show() with { Media = [titles, plain] });
        await a.OkAsync("SYNC LEAD show");
        await BackupRig.MeetAsync(a, b);

        await b.OkAsync($"CREDENTIAL SET node.{a.Id} {HostRig.Token}");
        await b.OkAsync("FLEET BACKUP " + a.Id);
        Assert.True(await Eventually.TrueAsync(() => b.Engine.Services.Media!.PathForHash(hash) is not null), b.Journal());
        Assert.True(SequenceHere.Plays(b.Engine.Services.Media!, b.Engine.Store.Project.FindMedia("md_titles")!));
        const string words = "1 image sequence the show names cannot play here: the pictures do not travel — PREFLIGHT names it, and what brings it";
        Assert.True(await Eventually.TrueAsync(() => Words(b) == words), BackupRig.Saw(b));
        Assert.Equal("different", BackupRig.MirrorState(b));
        // Nothing asks the primary for a sequence as if it were a file.
        Assert.DoesNotContain("titles", b.Journal(), StringComparison.Ordinal);
        var files = (await BackupRig.PreflightAsync(b)).Single(r => r.Id == "backup:files");
        Assert.Equal(("1 missing", "Plain (an image sequence does not travel: copy the folder) — the backup cannot play what the primary plays", (string?)null), (files.Value, files.Note, files.Fix));

        // With only the one whose version came, the backup plays what the primary plays.
        await SyncRig.OpenShowAsync(a, SyncRig.Show() with { Media = [titles] });
        Assert.True(await Eventually.TrueAsync(() => BackupRig.MirrorState(b) == "identical"), BackupRig.Saw(b));
        Assert.Equal("all here", (await BackupRig.PreflightAsync(b)).Single(r => r.Id == "backup:files").Value);
    }

    /// <summary>The same folder of pictures on both machines, and no version of them: the backup plays its own and lacks nothing.</summary>
    [Fact]
    public async Task PicturesOnBothMachinesAreNotMissing()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        var clock = new ManualClock(1_000 * Second);
        var time = new ManualTime();
        await using var a = await BackupRig.StartAsync("FOH-A", BackupRig.PrimaryId, clock, time);
        await using var b = await BackupRig.StartAsync("FOH-B", BackupRig.BackupId, clock, time);
        var folder = SequenceClips.Folder(a.Dir.FullName, "titles", "s_0001.png", "s_0002.png", "s_0003.png");
        var titles = (await MediaLibrary.ImportAsync(folder, new ContentHasher(new HashCache(Path.Combine(a.Dir.FullName, "import.json"))))).ToItem("md_titles");
        await SyncRig.OpenShowAsync(a, SyncRig.Show() with { Media = [titles] });
        await a.OkAsync("SYNC LEAD show");
        await BackupRig.MeetAsync(a, b);
        await b.OkAsync($"CREDENTIAL SET node.{a.Id} {HostRig.Token}");
        await b.OkAsync("FLEET BACKUP " + a.Id);

        Assert.True(await Eventually.TrueAsync(() => BackupRig.MirrorState(b) == "identical"), BackupRig.Saw(b));
        Assert.True(await Eventually.TrueAsync(() => b.Engine.Services.Media!.Readiness(titles).Verified), "the backup's pictures were not checked");
        Assert.Equal("identical", BackupRig.MirrorState(b));
        Assert.Equal("all here", (await BackupRig.PreflightAsync(b)).Single(r => r.Id == "backup:files").Value);
    }

    [Fact]
    public async Task AFetchOfASequenceSaysWhatBringsItInstead()
    {
        var clock = new ManualClock(1_000 * Second);
        await using var b = await BackupRig.StartAsync("FOH-B", BackupRig.BackupId, clock, new ManualTime());
        var info = MediaInfo.Unknown with { FrameRate = "50/1", DurationNs = 100_000_000 };
        var titles = new MediaItem("md_titles", "Titles", MediaKind.ImageSequence, "/nowhere/titles", "sha256:" + new string('7', 64), 5_000, info, []);
        var recipe = Recipe.For("hap-q-alpha", EncodeQuality.Show);
        var version = new MediaVersion("mv_1", "hap-q-alpha", recipe.Canonical(), recipe.KeyFor(titles), "sha256:" + new string('6', 64), 20_000, info,
            new VersionQuality(50, 48, 3, 0), Recipe.EncoderFor(titles), BackupRig.PrimaryId, 1);
        await SyncRig.OpenShowAsync(b, SyncRig.Show() with { Media = [titles with { Versions = [version] }, titles with { Id = "md_plain", Name = "Plain" }] });
        Assert.Equal("Titles is an image sequence, and its pictures do not travel between nodes — copy the folder, or fetch its version mv_1: MEDIA FETCH md_titles VERSION mv_1",
            (await b.RunAsync("MEDIA FETCH md_titles")).Payload);
        Assert.Equal("Plain is an image sequence, and its pictures do not travel between nodes — copy the folder", (await b.RunAsync("MEDIA FETCH md_plain")).Payload);
        Assert.Equal("nothing to fetch: an image sequence's pictures do not travel between nodes — PREFLIGHT says what brings each", (await b.RunAsync("MEDIA FETCH ALL")).Payload);
    }
}
