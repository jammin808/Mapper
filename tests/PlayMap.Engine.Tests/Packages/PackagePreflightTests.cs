using PlayMap.Core.Bus;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Engine.Fleet;
using PlayMap.Engine.Host;
using PlayMap.Engine.Packages;
using PlayMap.Engine.Show;
using PlayMap.Engine.Tests.Facade;
using PlayMap.Engine.Tests.Host;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>What preflight and the context say of the packages a show uses.</summary>
public sealed class PackagePreflightTests : IAsyncLifetime, IAsyncDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-packagepreflight-");
    private SiteRig _rig = null!;
    private MediaBackend _media = null!;

    public Task InitializeAsync()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        _media = new MediaBackend(new NodeHome(Path.Combine(_dir.FullName, "home")), NullLogger.Instance) { SweepsItself = false };
        _rig = new SiteRig(null, s => s with { Media = _media });
        _media.Attach(_rig.Engine);
        return Task.CompletedTask;
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    public async ValueTask DisposeAsync()
    {
        await _rig.DisposeAsync();
        await _media.DisposeAsync();
        _dir.DeleteClosed();
    }

    private Project Show => _rig.Engine.Store.Project;

    private string Here => _media.Packages.Packages[0].Folder;

    /// <summary>Release 3 in the library, and its first title in a list.</summary>
    private async Task InUse(bool approved)
    {
        var folder = TitlePackages.Make(Path.Combine(_dir.FullName, "stick"));
        if (approved)
            TitlePackages.Approve(folder);
        await _rig.Ok("PACKAGE IMPORT " + WireGrammar.Quote(folder));
        await _rig.Engine.WhenPackaged.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Empty(await Check());
        Assert.Null(Item());
        await _rig.Ok("PLAYLIST NEW Main");
        await _rig.Ok($"PLAYLIST ADD {Show.Playlists[^1].Id} media:{Show.Media[0].Id}");
    }

    private Task<IReadOnlyList<PreflightRow>> Check(PreflightDepth depth = PreflightDepth.Quick, CancellationToken stop = default) =>
        new PackagePreflight().RunAsync(new PreflightContext(_rig.Engine, depth, false), stop);

    private async Task<(Light Light, string Value, string Words)> Row(PreflightDepth depth = PreflightDepth.Quick)
    {
        var row = Assert.Single(await Check(depth));
        Assert.Equal(("package:" + Show.Packages[0].Id, "packages", "Titles release 3", (string?)null), (row.Id, row.Section, row.Item, row.Fix));
        Assert.DoesNotContain("Fenn", row.Note, StringComparison.Ordinal);
        return (row.Light, row.Value, row.Note);
    }

    /// <summary>The context's item of the packages.</summary>
    private (Light Light, string Words)? Item()
    {
        var items = new List<ContextItem>();
        _rig.Engine.AddModuleContext(items, []);
        return items.SingleOrDefault(i => i.Id == "packages") is { } item ? (item.Light, item.State) : null;
    }

    private static string Picture(string person, int n) => $"media/{person}/64x36/{person}_64x36_{n:00000}.png";

    [FfmpegFact]
    public async Task APackageNobodyApprovedIsAmberWhileTheShowUsesIt()
    {
        await InUse(approved: false);
        Assert.Equal((Light.Amber, "not approved", "names and sizes are as listed; not approved"), await Row());
        Assert.Equal((Light.Amber, "Titles release 3: 2 titles, 1 in use; not approved"), Item());
    }

    /// <summary>A picture whose bytes are others under the same size and time is seen by nothing that reads names, sizes and first pictures.</summary>
    [FfmpegFact]
    public async Task ATamperedPictureIsFoundByTheFullCheckAloneAndNamed()
    {
        await InUse(approved: true);
        Assert.Equal((Light.Green, "approved", "names and sizes are as listed; approved; its files were read whole when it came in, and not since this start"), await Row());
        Assert.Equal((Light.Green, "approved", "every byte is as listed; approved"), await Row(PreflightDepth.Full));
        Assert.Null(Item());

        TitlePackages.Spoil(Path.Combine(Here, Picture(TitlePackages.First, 5)));
        Assert.Equal(Light.Green, (await Row()).Light);
        _media.LookAgain();
        Assert.True(await Eventually.TrueAsync(() => _media.Readiness(Show.Media[0]) is { Words: "ready", Verified: true }), _media.Readiness(Show.Media[0]).Words);
        Assert.Equal((Light.Red, "not as listed", $"'{Picture(TitlePackages.First, 5)}' holds other bytes than listed"), await Row(PreflightDepth.Full));
    }

    [FfmpegFact]
    public async Task OnlyAPictureTheShowPlaysIsRed()
    {
        await InUse(approved: true);
        File.Delete(Path.Combine(Here, Picture(TitlePackages.Second, 5)));
        Assert.Equal((Light.Amber, "not as listed", $"'{Picture(TitlePackages.Second, 5)}' is not there"), await Row());
        File.WriteAllText(Path.Combine(Here, "media", TitlePackages.First, "64x36", "Ada Quill.txt"), "");
        Assert.Equal((Light.Amber, "not as listed", $"'{Picture(TitlePackages.Second, 5)}' is not there, and 1 more"), await Row());
        File.Delete(Path.Combine(Here, Picture(TitlePackages.First, 5)));
        Assert.Equal(Light.Red, (await Row()).Light);
    }

    [FfmpegFact]
    public async Task APackageThatIsNotHereIsRedWithItsName()
    {
        await InUse(approved: true);
        Directory.Delete(Here, recursive: true);
        _media.Packages.ForgetGone();
        var words = Show.Packages[0].Words + " is not on this machine: import it here";
        Assert.Equal((Light.Red, "missing", words), await Row());
        Assert.Equal((Light.Red, "Titles release 3: 2 titles, 1 in use; " + words), Item());

        // The title plays from a version of it that is here: what the audience sees does not need the package.
        var version = Path.Combine(_dir.FullName, "version.mov");
        await File.WriteAllBytesAsync(version, [1, 2, 3]);
        var hash = PackageManifest.HashOf(await File.ReadAllBytesAsync(version));
        _media.AddVerified(hash, version, "version.mov");
        var recipe = Recipe.For("hap-q-alpha", EncodeQuality.Show);
        Assert.True(_rig.Engine.Store.Apply("a version", p => p with
        {
            Media = p.Media.Update(p.Media[0].Id, m => m with
            {
                Versions = [new MediaVersion("mv_1", "hap-q-alpha", recipe.Canonical(), recipe.KeyFor(m), hash, 3, m.Info, new VersionQuality(50, 48, 3, 0), "", "", 1)],
            }),
        }).Changed);
        Assert.Equal((Light.Amber, "missing", words), await Row());
        Assert.Equal(Light.Amber, Item()!.Value.Light);
    }

    /// <summary>A check begun as its budget ends.</summary>
    private sealed class Late(IPreflightCheck check) : IPreflightCheck
    {
        private readonly TaskCompletionSource<bool> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<bool> Stopped => _stopped.Task;

        public string Section => check.Section;

        public PreflightDepth MinDepth => check.MinDepth;

        public TimeSpan Budget => TimeSpan.Zero;

        public async Task<IReadOnlyList<PreflightRow>> RunAsync(PreflightContext context, CancellationToken ct)
        {
            var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var _ = ct.Register(ended.SetResult);
            await ended.Task;
            try
            {
                var rows = await check.RunAsync(context, ct);
                _stopped.SetResult(false);
                return rows;
            }
            catch (OperationCanceledException)
            {
                _stopped.SetResult(true);
                throw;
            }
        }
    }

    [FfmpegFact]
    public async Task AFullCheckStopsWhenItsTimeIsUpAndSaysSo()
    {
        await InUse(approved: true);
        var late = new Late(new PackagePreflight());
        var (rows, complete) = await PreflightRunner.RunAsync([late], new PreflightContext(_rig.Engine, PreflightDepth.Full, false), new ManualClock(0), "node", CancellationToken.None);
        Assert.False(complete);
        Assert.Equal((Light.Grey, "did not finish in 0 s"), (Assert.Single(rows).Light, rows[0].Note));
        Assert.True(await late.Stopped.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    /// <summary>A backup that has just started asks for no file it has not looked at yet and has in a package.</summary>
    [FfmpegFact]
    public async Task AStillOfAPackageIsHereBeforeItWasRead()
    {
        await _rig.Ok("PACKAGE IMPORT " + WireGrammar.Quote(TitlePackages.MakeStills(Path.Combine(_dir.FullName, "stick"))));
        await _rig.Engine.WhenPackaged.WaitAsync(TimeSpan.FromMinutes(1));
        var still = Show.Media[0];
        await using var started = new MediaBackend(new NodeHome(Path.Combine(_dir.FullName, "home")), NullLogger.Instance) { SweepsItself = false };
        Assert.True(await Eventually.TrueAsync(() => started.Packages.IsRead));
        Assert.Null(started.PathForHash(still.ContentHash));
        Assert.True(BackupNode.Holds(started, Show, still));
        Assert.False(BackupNode.Holds(started, Show with { Packages = [] }, still with { Id = "md_other", ContentHash = "sha256:" + new string('7', 64) }));
    }

    [Fact]
    public void TheExeRunsTheCheck() =>
        Assert.Contains(PackageExtension.Factory, EngineParts.Standard().Extensions);
}
