using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Host;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media.Packages;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>A show's titles from a package are found by their hash on any node that has the package, wherever the show was made, and a node that
/// has not says which package to import. The test makes each sweep itself.</summary>
public sealed class PackageHereTests : IAsyncLifetime, IAsyncDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-packagehere-");
    private readonly ManualClock _clock = new(5_000_000_000);
    private readonly List<IAsyncDisposable> _made = [];
    private string _source = "";

    public Task InitializeAsync()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        _source = TitlePackages.Make(Path.Combine(_dir.FullName, "stick"));
        return Task.CompletedTask;
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    public async Task DisposeAsync()
    {
        if (!_dir.Exists)
            return;
        _made.Reverse();
        foreach (var one in _made)
            await one.DisposeAsync();
        _dir.DeleteClosed();
        _dir.Refresh();
    }

    private string Home(string name) => Path.Combine(_dir.FullName, name);

    /// <summary>A show made on another machine, whose folders are nowhere here: read from its file.</summary>
    private Project Show()
    {
        var manifest = TitlePackages.Read(_source);
        var (first, second) = (manifest.Outputs[0], manifest.Outputs[1]);
        MediaItem Item(string id, string folder, string hash) => new(id, "Titles r3 " + folder, MediaKind.ImageSequence, "/the/other/machine/" + folder, hash, 1,
            MediaInfo.Unknown with { Width = 64, Height = 36, FrameRate = "24/1" }, []);
        var show = Project.CreateDefault("Show") with
        {
            Media = [Item("md0a0b0c01", first.Folder, manifest.Identities()[0]), Item("md0a0b0c02", second.Folder, manifest.Identities()[1])],
            Packages = [new MediaPackage("pk0a0b0c01", manifest.Name, manifest.Release, manifest.Hash,
                [new PackageItem(first.Person, 64, 36, "md0a0b0c01"), new PackageItem(second.Person, 64, 36, "md0a0b0c02")])],
        };
        return ProjectJson.Read(ProjectJson.Serialize(show)).Project;
    }

    private async Task<(MediaBackend Media, EngineCore Engine)> NodeAsync(string home, PackageStore? packages = null)
    {
        var node = new NodeHome(Home(home));
        var media = new MediaBackend(node, NullLogger.Instance, packages ?? new PackageStore(node.Folder, new RoomyDisk())) { SweepsItself = false };
        _made.Add(media);
        var engine = new EngineCore(EngineServices.ForTests(_clock) with { Media = media }, Show());
        _made.Add(engine);
        media.Attach(engine);
        await Task.Yield();
        return (media, engine);
    }

    private static async Task<IReadOnlyList<MediaReadiness>> CheckedAsync(MediaBackend media, EngineCore engine)
    {
        MediaReadiness[] Now() => [.. engine.Store.Project.Media.Select(media.Readiness)];
        Assert.True(await Eventually.TrueAsync(() => Now().All(r => r.Words != MediaBackend.Checking)), "the checks never ended");
        return Now();
    }

    [FfmpegFact]
    public async Task ASecondNodeWithThePackagePlaysAShowThatWasMadeOnTheFirst()
    {
        TitlePackages.Stored(Home("second"), _source);
        var (media, engine) = await NodeAsync("second");
        // The worker reads the packages before it checks an item.
        Assert.True(await Eventually.TrueAsync(() => media.Packages.Packages.Length == 1), "the package here was never read");
        Assert.All(await CheckedAsync(media, engine), r => Assert.Equal((true, true, true, "ready"), (r.Present, r.Verified, r.Decodable, r.Words)));
        foreach (var item in engine.Store.Project.Media)
        {
            using var source = media.Open(item);
            Assert.NotNull(source);
            // A peer is given files, and this is a folder.
            Assert.Null(media.PathForHash(item.ContentHash));
        }
        Assert.Empty(media.Manifest());
    }

    /// <summary>A disk whose folders are listed only when the test says so.</summary>
    private sealed class SlowDisk : PackageDisk, IDisposable
    {
        public ManualResetEventSlim Goes { get; } = new();

        public override IEnumerable<PackageEntry> In(string folder, string inside)
        {
            Goes.Wait(TimeSpan.FromSeconds(30));
            return base.In(folder, inside);
        }

        public void Dispose() => Goes.Dispose();
    }

    [FfmpegFact]
    public async Task ATitleThatWasMissingIsFoundOnceThePackagesAreRead()
    {
        TitlePackages.Stored(Home("slow"), _source);
        using var disk = new SlowDisk();
        var (media, engine) = await NodeAsync("slow", new PackageStore(Home("slow"), disk));
        var changed = 0;
        media.Changed += () => Interlocked.Increment(ref changed);
        Assert.All(engine.Store.Project.Media, m => Assert.Equal((false, MediaBackend.Checking), (media.Readiness(m).Present, media.Readiness(m).Words)));
        Assert.Equal(0, Volatile.Read(ref changed));

        disk.Goes.Set();
        // Nobody sweeps here: who shows it is told, and asks again.
        Assert.True(await Eventually.TrueAsync(() => Volatile.Read(ref changed) > 0), "nobody was told");
        Assert.All(await CheckedAsync(media, engine), r => Assert.Equal((true, "ready"), (r.Present, r.Words)));
    }

    [FfmpegFact]
    public async Task ATitleOfAPackageThatIsNotHereSaysWhichToImport()
    {
        var (media, engine) = await NodeAsync("without");
        var package = engine.Store.Project.Packages[0];
        Assert.StartsWith("Titles release 3 (", package.Words, StringComparison.Ordinal);
        Assert.All(await CheckedAsync(media, engine), r => Assert.Equal((false, package.Words + " is not on this machine: import it here"), (r.Present, r.Words)));
        var stray = engine.Store.Project.Media[0] with { Id = "md0a0b0c03" };
        media.Readiness(stray);
        Assert.True(await Eventually.TrueAsync(() => media.Readiness(stray).Words == "missing: " + stray.Location), media.Readiness(stray).Words);
    }

    /// <summary>The pictures were read twice to come here. Were they read again, those that are other bytes by now would be seen.</summary>
    [FfmpegFact]
    public async Task AfterAnImportACheckReadsTheFirstPictureOfATitleAndNoOther()
    {
        var (media, engine) = await NodeAsync("primed");
        await CheckedAsync(media, engine);
        var package = media.Packages.Import(_source).Package!;
        await media.RememberAsync(package, CancellationToken.None);
        media.LookAgain();
        Assert.Equal(1, media.HashCacheSaves);
        foreach (var output in package.Manifest.Outputs)
            foreach (var picture in Directory.GetFiles(package.PlaceOf(output)).Order(StringComparer.Ordinal).Skip(1))
                TitlePackages.Spoil(picture);
        TitlePackages.Spoil(Directory.GetFiles(package.PlaceOf(package.Manifest.Outputs[1])).Order(StringComparer.Ordinal).First());

        var now = await CheckedAsync(media, engine);
        Assert.Equal((true, true, true, "ready"), (now[0].Present, now[0].Verified, now[0].Decodable, now[0].Words));
        Assert.Equal((true, true, false), (now[1].Present, now[1].Verified, now[1].Decodable));
        Assert.Equal(1, media.HashCacheSaves);
    }

    [FfmpegFact]
    public async Task ATitleWhoseFolderWasDeletedIsMissingAndStaysSo()
    {
        var package = TitlePackages.Stored(Home("deleted"), _source);
        var (media, engine) = await NodeAsync("deleted");
        Assert.True(await Eventually.TrueAsync(() => media.Packages.Packages.Length == 1), "the package here was never read");
        await CheckedAsync(media, engine);
        Directory.Delete(package.Folder, recursive: true);

        for (var n = 0; n < 4; n++)
        {
            _clock.AdvanceMs(MediaBackend.SweepEvery.TotalMilliseconds);
            media.Sweep();
            if (n == 0)
                await CheckedAsync(media, engine);
            Assert.All(engine.Store.Project.Media.Select(media.Readiness), r => Assert.Equal((false, false, $"{engine.Store.Project.Packages[0].Words} is not on this machine: import it here"),
                (r.Present, r.Verified, r.Words)));
        }
        Assert.Empty(media.Packages.Packages);
        Assert.Null(media.Open(engine.Store.Project.Media[0]));

        await media.RememberAsync(media.Packages.Import(_source).Package!, CancellationToken.None);
        media.LookAgain();
        Assert.All(await CheckedAsync(media, engine), r => Assert.Equal((true, "ready"), (r.Present, r.Words)));
    }

    [Fact]
    public async Task ATitleTakenFromTheLibraryStaysInThePackagesRecord()
    {
        var (_, engine) = await NodeAsync("removed");
        var record = engine.Store.Project.Packages[0];
        Assert.True(WireGrammar.TryParse("MEDIA REMOVE md0a0b0c01", out var line, out _));
        var reply = await engine.HandleAsync(line, new SessionInfo("t1", "wire", "10.0.0.9", false, "Test", true), CancellationToken.None);
        Assert.True(reply.Ok, reply.Payload);
        Assert.Equal(["md0a0b0c02"], engine.Store.Project.Media.Select(m => m.Id));
        Assert.Same(record, Assert.Single(engine.Store.Project.Packages));
    }
}
