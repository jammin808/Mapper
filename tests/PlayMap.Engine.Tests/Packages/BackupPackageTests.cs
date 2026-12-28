using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Bus;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Fleet;
using PlayMap.Engine.Tests.Host;
using PlayMap.Engine.Tests.Sync;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>A show's titles from a package on a hot backup: one that has the package lacks nothing, and one that has not says which to import; no
/// node asks another for a title's pictures.</summary>
public sealed class BackupPackageTests
{
    private const long Second = 1_000_000_000;

    private static async Task Import(HostRig rig, string folder)
    {
        await rig.OkAsync("PACKAGE IMPORT " + WireGrammar.Quote(folder));
        await rig.Engine.WhenPackaged.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.True(rig.Engine.PackageImport is { State: "done" }, rig.Engine.PackageImport?.Words);
    }

    private static async Task<(Light Light, string Value, string Note)> Files(HostRig backup)
    {
        var row = (await BackupRig.PreflightAsync(backup)).Single(r => r.Id == "backup:files");
        return (row.Light, row.Value, row.Note);
    }

    [FfmpegFact]
    public async Task ABackupWithThePackageLacksNothingAndOneWithoutItSaysWhichToImport()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        var clock = new ManualClock(1_000 * Second);
        var time = new ManualTime();
        await using var a = await BackupRig.StartAsync("FOH-A", BackupRig.PrimaryId, clock, time);
        await using var b = await BackupRig.StartAsync("FOH-B", BackupRig.BackupId, clock, time);
        await SyncRig.OpenShowAsync(a, SyncRig.Show());
        var folder = TitlePackages.Make(Path.Combine(a.Dir.FullName, "stick"));
        await Import(a, folder);
        // The two nodes of this test share a disk, where a second machine would find nothing at the first one's paths.
        foreach (var here in a.Host.Media.Packages.Packages)
            Directory.Delete(here.Folder, recursive: true);
        await a.OkAsync("SYNC LEAD show");
        await BackupRig.MeetAsync(a, b);
        await b.OkAsync($"CREDENTIAL SET node.{a.Id} {HostRig.Token}");
        await b.OkAsync("FLEET BACKUP " + a.Id);

        Assert.True(await Eventually.TrueAsync(() => BackupRig.MirrorState(b) == "different"), BackupRig.Saw(b));
        var words = b.Engine.Store.Project.Packages[0].Words;
        Assert.Equal((Light.Amber, "1 missing", $"import {words} here (a mirror takes nothing in: FLEET SOLO before it, FLEET BACKUP after) — the backup cannot play what the primary plays"), await Files(b));
        Assert.Equal($"Titles r3 p0001 64x36 is a title of {words}, and its pictures do not travel between nodes: import that package here",
            (await b.RunAsync("MEDIA FETCH " + b.Engine.Store.Project.Media.Single(m => m.Name == "Titles r3 p0001 64x36").Id)).Payload);

        await b.OkAsync("FLEET SOLO");
        await Import(b, folder);
        await b.OkAsync("FLEET BACKUP " + a.Id);
        Assert.True(await Eventually.TrueAsync(() => BackupRig.MirrorState(b) == "identical"), BackupRig.Saw(b));
        Assert.Equal((Light.Green, "all here", "every file and optimised version the show names is here, verified by its hash"), await Files(b));
        Assert.DoesNotContain("pulled", b.Journal(), StringComparison.Ordinal);
    }

    /// <summary>A still is a file like any other, and one a package here holds is asked of nobody.</summary>
    [FfmpegFact]
    public async Task AStillOfAPackageThatIsHereIsNeitherMissingNorPulled()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        var clock = new ManualClock(1_000 * Second);
        var time = new ManualTime();
        await using var a = await BackupRig.StartAsync("FOH-A", BackupRig.PrimaryId, clock, time);
        await using var b = await BackupRig.StartAsync("FOH-B", BackupRig.BackupId, clock, time);
        await SyncRig.OpenShowAsync(a, SyncRig.Show());
        var folder = TitlePackages.MakeStills(Path.Combine(a.Dir.FullName, "stick"));
        await Import(a, folder);
        foreach (var here in a.Host.Media.Packages.Packages)
            Directory.Delete(here.Folder, recursive: true);
        await Import(b, folder);
        await a.OkAsync("SYNC LEAD show");
        await BackupRig.MeetAsync(a, b);
        await b.OkAsync($"CREDENTIAL SET node.{a.Id} {HostRig.Token}");
        await b.OkAsync("FLEET BACKUP " + a.Id);

        Assert.True(await Eventually.TrueAsync(() => BackupRig.MirrorState(b) == "identical"), BackupRig.Saw(b));
        Assert.Contains(b.Engine.Store.Project.Media, m => m.Kind == PlayMap.Core.Model.MediaKind.Image && m.Location.StartsWith(a.Dir.FullName, StringComparison.Ordinal));
        Assert.Equal((Light.Green, "all here", "every file and optimised version the show names is here, verified by its hash"), await Files(b));
        Assert.DoesNotContain("pulled", b.Journal(), StringComparison.Ordinal);
    }
}
