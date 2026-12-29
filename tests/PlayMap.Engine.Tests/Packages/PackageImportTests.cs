using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;
using PlayMap.Engine.Host;
using PlayMap.Engine.Packages;
using PlayMap.Engine.Tests.Facade;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media.Packages;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>PACKAGE IMPORT, its CANCEL and LIST on a node: one edit that adds and changes nothing there, no trace of an import that ended any
/// other way, never into an armed show, and no person's name told.</summary>
[Collection(SurveyPerfCollection.Name)]
public sealed class PackageImportTests(ITestOutputHelper log) : IAsyncLifetime, IAsyncDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-packageimport-");
    private string _source = "";
    private SiteRig _rig = null!;
    private MediaBackend _media = null!;

    /// <summary>The node's disk: the test may hold it at the first picture it writes, and counts them.</summary>
    private sealed class HeldDisk : RoomyDisk, IDisposable
    {
        private int _written;

        public int Written => Volatile.Read(ref _written);

        public bool Holds { get; set; }

        public TaskCompletionSource Reached { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ManualResetEventSlim Goes { get; } = new();

        public override Stream Create(string path)
        {
            if (path.EndsWith(".png", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _written);
                if (Holds)
                {
                    Reached.TrySetResult();
                    Goes.Wait(TimeSpan.FromSeconds(60));
                }
            }
            return base.Create(path);
        }

        public void Dispose() => Goes.Dispose();
    }

    private readonly HeldDisk _disk = new();

    public Task InitializeAsync()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        _source = TitlePackages.Make(Path.Combine(_dir.FullName, "The stick"));
        var home = new NodeHome(Path.Combine(_dir.FullName, "home"));
        _media = new MediaBackend(home, NullLogger.Instance, new PackageStore(home.Folder, _disk)) { SweepsItself = false };
        _rig = new SiteRig(null, s => s with { Media = _media });
        _media.Attach(_rig.Engine);
        return Task.CompletedTask;
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    public async ValueTask DisposeAsync()
    {
        _disk.Goes.Set();
        await _rig.DisposeAsync();
        await _media.DisposeAsync();
        _disk.Dispose();
        _dir.DeleteClosed();
    }

    private EngineCore Engine => _rig.Engine;

    private Project Show => Engine.Store.Project;

    private string[] Folders(string home = "home") => Directory.Exists(Path.Combine(_dir.FullName, home, "packages"))
        ? [.. Directory.EnumerateFileSystemEntries(Path.Combine(_dir.FullName, home, "packages")).Select(f => Path.GetFileName(f))] : [];

    private static string Line(string path) => "PACKAGE IMPORT " + WireGrammar.Quote(path);

    private Task Ended() => Engine.WhenPackaged.WaitAsync(TimeSpan.FromMinutes(5));

    private async Task<PackageJob> Import(string path)
    {
        var reply = await _rig.Run(Line(path));
        Assert.True(reply is { Ok: true, Applied: false }, reply.Payload);
        Assert.Equal("accepted", SiteRig.Json(reply.Payload!).GetProperty("stage").GetString());
        await Ended();
        return Engine.PackageImport!;
    }

    private async Task<PackageJob> Imported(string path)
    {
        var job = await Import(path);
        Assert.True(job.State == "done", job.Words);
        return job;
    }

    /// <summary>Nothing came of the import: no folder, no item, and a state that says so.</summary>
    private void AssertNothingLeft(Project before, string words)
    {
        Assert.Equal(("refused", words + ". Nothing was taken in"), (Engine.PackageImport!.State, Engine.PackageImport.Words));
        Assert.Same(before, Show);
        Assert.Empty(Folders());
        Assert.Empty(_media.Packages.Packages);
    }

    [Fact]
    public async Task AFolderWithAPictureOpenGoesOnceThePictureIsLetGoAndNotBefore()
    {
        var held = Directory.EnumerateFiles(_source, "*.png", SearchOption.AllDirectories).First();
        var there = Directory.EnumerateFiles(_source, "*", SearchOption.AllDirectories).Count();
        Task gone;
        using (File.OpenRead(held))
        {
            gone = TitlePackages.RemoveAsync(_source);
            await Task.Delay(300);
            Assert.False(gone.IsCompleted);
            Assert.True(File.Exists(held));
            if (OperatingSystem.IsLinux())
                Assert.Equal(there, Directory.EnumerateFiles(_source, "*", SearchOption.AllDirectories).Count());
        }
        await gone;
        Assert.False(Directory.Exists(_source));
    }

    [FfmpegFact]
    public async Task ATitleComesInAsAnItemThatPlaysHere()
    {
        var revision = Engine.Store.Current.Revision;
        var job = await Imported(_source);

        var package = Assert.Single(Show.Packages);
        Assert.Equal($"{package.Words} is in: 2 new, 0 as they were; not approved; to play them from the GPU, MEDIA OPTIMISE {Show.Media[0].Id} {Show.Media[1].Id}", job.Words);
        Assert.Equal((1.0, revision + 1), (job.Progress, Engine.Store.Current.Revision));
        var manifest = TitlePackages.Read(_source);
        Assert.Equal((manifest.Name, manifest.Release, manifest.Hash), (package.Name, package.Release, package.Hash));
        Assert.Equal(manifest.Outputs.Zip(Show.Media, (o, m) => new PackageItem(o.Person, o.Width, o.Height, m.Id)), package.Items.AsEnumerable());
        Assert.Equal(["Titles r3 p0001 64x36", "Titles r3 id-1042 64x36"], Show.Media.Select(m => m.Name));
        Assert.Equal(manifest.Identities().AsEnumerable(), Show.Media.Select(m => m.ContentHash));
        Assert.All(Show.Media, m =>
        {
            Assert.Equal((MediaKind.ImageSequence, 64, 36, "24/1", manifest.Rate!.Value.TimeOf(28)), (m.Kind, m.Info.Width, m.Info.Height, m.Info.FrameRate, m.Info.DurationNs));
            Assert.Equal(new DirectoryInfo(m.Location).EnumerateFiles().Sum(f => f.Length), m.SizeBytes);
            using var source = _media.Open(m);
            Assert.NotNull(source);
        });
        Assert.True(await Eventually.TrueAsync(() => Show.Media.All(m => _media.Readiness(m).Words == "ready")), _media.Readiness(Show.Media[0]).Words);
        // What each title is was learnt by the check of the copy: the cache is written once, and no picture is read again for it.
        Assert.Equal(1, _media.HashCacheSaves);
    }

    [FfmpegFact]
    public async Task AStillComesInAsAPicture()
    {
        var stills = TitlePackages.MakeStills(Path.Combine(_dir.FullName, "stills"));
        var job = await Imported(stills);
        Assert.DoesNotContain("OPTIMISE", job.Words, StringComparison.Ordinal);
        var manifest = TitlePackages.Read(stills);
        Assert.Equal(manifest.Identities().AsEnumerable(), Show.Media.Select(m => m.ContentHash));
        Assert.Equal(manifest.Outputs.Select(o => (MediaKind.Image, o.Width, o.Height)), Show.Media.Select(m => (m.Kind, m.Info.Width, m.Info.Height)));
        Assert.All(Show.Media, m => Assert.True(File.Exists(m.Location), m.Location));
        Assert.True(await Eventually.TrueAsync(() => Show.Media.All(m => _media.Readiness(m).Words == "ready")), _media.Readiness(Show.Media[0]).Words);
    }

    /// <summary>A show plays titles of release 3 as release 4 comes in, in which one of two people was drawn anew.</summary>
    [FfmpegFact]
    public async Task ANewReleaseAddsWhatIsNewAndLeavesWhatPlaysAlone()
    {
        await Imported(_source);
        var (kept, old) = (Show.Media[0], Show.Media[1]);
        await _rig.Ok("PLAYLIST NEW Titles");
        await _rig.Ok($"PLAYLIST ADD {Show.Playlists[0].Id} media:{old.Id}");
        await _rig.Ok($"PLAYLIST GO {Show.Playlists[0].Id}");
        var (before, lanes) = (Show, Engine.Playback.Snapshot);
        var second = TitlePackages.Make(Path.Combine(_dir.FullName, "later"), release: 4);
        TitlePackages.Redraw(second, TitlePackages.Second);

        var job = await Imported(second);

        Assert.Contains("release 4", job.Words, StringComparison.Ordinal);
        Assert.Contains("1 new, 1 as they were", job.Words, StringComparison.Ordinal);
        Assert.Equal([kept.Id, old.Id], Show.Media.Take(2).Select(m => m.Id));
        Assert.All(Show.Media.Take(2).Zip(before.Media), p => Assert.Same(p.Second, p.First));
        Assert.Equal([kept.Id, Show.Media[2].Id], Show.Packages[1].Items.Select(i => i.MediaId));
        Assert.Equal(before with { Media = Show.Media, Packages = Show.Packages }, Show);
        Assert.Same(lanes, Engine.Playback.Snapshot);
    }

    [FfmpegFact]
    public async Task OneUndoTakesItOutAndTheSameLinePutsItBackWithoutACopy()
    {
        var before = Show;
        await Imported(_source);
        var written = _disk.Written;
        await _rig.Ok("UNDO");
        Assert.Equal((before.Media, before.Packages), (Show.Media, Show.Packages));

        Assert.Contains("2 new, 0 as they were", (await Imported(_source)).Words, StringComparison.Ordinal);
        Assert.Equal((2, 1, written), (Show.Media.Length, Show.Packages.Length, _disk.Written));

        // All of it here and in the show: there is nothing to do, and the reason is said.
        var full = Show;
        var again = await Import(_source);
        Assert.Equal(("refused", $"{Show.Packages[0].Words} is here already, and its titles are in the library. Nothing was taken in"), (again.State, again.Words));
        Assert.Same(full, Show);
        Assert.Single(Folders());

        // An approval that came since is something.
        TitlePackages.Approve(_source);
        Assert.Contains("0 new, 2 as they were; its approval came with it", (await Imported(_source)).Words, StringComparison.Ordinal);
        Assert.Equal((PackageStanding.Approved, "approved"), (_media.Packages.Packages[0].Standing, Row().GetProperty("approval").GetString()));
        Assert.Same(full, Show);
    }

    private JsonElement Row() => _rig.State().GetProperty("packages").GetProperty("rows")[0];

    /// <summary>The user's own item of the same pictures is the title.</summary>
    [FfmpegFact]
    public async Task ATitleThatWasBroughtInByHandIsTheItemItWas()
    {
        await Imported(_source);
        var (first, second) = (Show.Media[0], Show.Media[1]);
        await Engine.EditAsync(SiteRig.Desk, "as if by hand", p => p with
        {
            Packages = [],
            // The other is the same pictures at another rate, which is another title.
            Media = [first with { Name = "Mine", Location = "/elsewhere" }, second with { Info = second.Info with { FrameRate = "25/1" } }],
        });

        await Imported(_source);
        Assert.Equal(["Mine", second.Name, second.Name], Show.Media.Select(m => m.Name));
        Assert.Equal([first.Id, Show.Media[2].Id], Show.Packages[0].Items.Select(i => i.MediaId));
    }

    [FfmpegFact]
    public async Task ItIsNotTakenIntoAnArmedShowABlindDraftOrALockedLibrary()
    {
        var before = Show;
        await _rig.Ok("SHOW ARM");
        Assert.Contains("armed", await _rig.Refused(Line(_source)), StringComparison.Ordinal);
        await _rig.Ok("SHOW DISARM");
        await _rig.Ok("BLIND ON");
        Assert.Contains("blind", await _rig.Refused(Line(_source)), StringComparison.Ordinal);
        await _rig.Ok("BLIND DISCARD");
        await _rig.Ok("LOCK AREA media");
        Assert.StartsWith("media is locked by", await _rig.Refused(Line(_source)), StringComparison.Ordinal);
        await _rig.Ok("UNLOCK AREA media");

        Assert.Equal(before.Media, Show.Media);
        Assert.Null(Engine.PackageImport);
        Assert.False(_rig.State().TryGetProperty("packages", out _));
        Assert.Equal((0, 0), (_disk.Written, Folders().Length));
        Assert.Equal("PACKAGE IMPORT <path> | PACKAGE IMPORT CANCEL", await _rig.Refused("PACKAGE IMPORT"));
        Assert.Equal("no package is being taken in", await _rig.Refused("PACKAGE IMPORT CANCEL"));
    }

    [Theory]
    [InlineData("SHOW ARM", "stopped: the show is armed")]
    [InlineData("PACKAGE IMPORT CANCEL", "stopped by Test desk")]
    public async Task OneThatIsStoppedWhileItCopiesLeavesNothing(string line, string words)
    {
        _disk.Holds = true;
        await _rig.Ok(Line(_source));
        await _disk.Reached.Task.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Contains("being taken in already", await _rig.Refused(Line(_source)), StringComparison.Ordinal);
        Assert.Equal("importing", _rig.State().GetProperty("packages").GetProperty("state").GetString());
        await _rig.Ok(line);
        if (line != "SHOW ARM")
            Assert.Equal("the import is ending already", await _rig.Refused(line));
        var before = Show;
        _disk.Goes.Set();
        await Ended();
        AssertNothingLeft(before, words);
        Assert.Equal(1, _disk.Written);
        Assert.Contains(Engine.Journal.Recent(10), r => r.Text == $"a package was not taken in: {words}. Nothing was taken in" && !r.Ok);
    }

    /// <summary>The copy is whole and has its name, and the edit is still to come.</summary>
    [Theory]
    [InlineData("SHOW ARM", "stopped: the show is armed")]
    [InlineData("PACKAGE IMPORT CANCEL", "stopped by Test desk")]
    [InlineData("LOCK AREA media", "media is locked by Test desk")]
    [InlineData("PROJECT NEW Another", "stopped: another project was opened")]
    public async Task WhatComesBetweenTheLastCheckAndTheEditLeavesNothingEither(string line, string words)
    {
        var landed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var goes = new ManualResetEventSlim();
        Engine.PackageLandedForTests = () =>
        {
            landed.SetResult();
            goes.Wait(TimeSpan.FromMinutes(1));
        };
        await _rig.Ok(Line(_source));
        await landed.Task.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Single(Folders());
        await _rig.Ok(line);
        var before = Show;
        goes.Set();
        await Ended();
        Assert.StartsWith(words, Engine.PackageImport!.Words, StringComparison.Ordinal);
        AssertNothingLeft(before, Engine.PackageImport.Words[..^". Nothing was taken in".Length]);
    }

    [FfmpegFact]
    public async Task ANodeThatClosesStopsTheImport()
    {
        var home = new NodeHome(Path.Combine(_dir.FullName, "closing"));
        await using var media = new MediaBackend(home, NullLogger.Instance, new PackageStore(home.Folder, _disk)) { SweepsItself = false };
        var engine = new EngineCore(EngineServices.ForTests() with { Media = media });
        media.Attach(engine);
        _disk.Holds = true;
        Assert.True(WireGrammar.TryParse(Line(_source), out var line, out _));
        Assert.True((await engine.HandleAsync(line, SessionInfo.Desk("t"), CancellationToken.None)).Ok);
        await _disk.Reached.Task.WaitAsync(TimeSpan.FromMinutes(1));

        var closing = engine.DisposeAsync().AsTask();
        Assert.True(await Eventually.TrueAsync(() => engine.Stopping), "it never began to stop");
        Assert.False(closing.IsCompleted);
        _disk.Goes.Set();
        await closing.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.True(engine.WhenPackaged.IsCompletedSuccessfully);
        Assert.Equal(1, _disk.Written);
        Assert.Empty(Folders("closing"));
        Assert.Empty(engine.Store.Project.Packages);
    }

    [FfmpegFact]
    public async Task APackageThatIsRefusedSaysWhyAndAPictureThatCannotBeShownIsNamed()
    {
        var before = Show;
        Assert.Equal("refused", (await Import(Path.Combine(_dir.FullName, "nowhere"))).State);
        Assert.DoesNotContain(_dir.Name, Engine.PackageImport!.Words, StringComparison.Ordinal);
        AssertNothingLeft(before, Engine.PackageImport.Words[..^". Nothing was taken in".Length]);

        // Its list and its header are right, and no decoder makes a picture of it.
        TitlePackages.Damage(_source, TitlePackages.Second);
        var job = await Imported(_source);
        Assert.EndsWith("; id-1042 cannot be shown: this node makes no picture of it", job.Words, StringComparison.Ordinal);
        Assert.DoesNotContain(_dir.Name, job.Words, StringComparison.Ordinal);
        Assert.Equal("24/1", Show.Media[1].Info.FrameRate);
    }

    /// <summary>What the cache holds saves time alone. Something holds the place it is written in, as a virus scanner does.</summary>
    [FfmpegFact]
    public async Task ACacheThatCannotBeSavedKeepsNoPackageOut()
    {
        Directory.CreateDirectory(Path.Combine(_dir.FullName, "home", "hash-cache.json.tmp"));
        await Imported(_source);
        Assert.Equal((2, 1, 0), (Show.Media.Length, Folders().Length, _media.HashCacheSaves));
        Assert.True(await Eventually.TrueAsync(() => Show.Media.All(m => _media.Readiness(m).Words == "ready")), _media.Readiness(Show.Media[0]).Words);
    }

    /// <summary>What a system says of a failure names the path it met, and the node's folder may hold a person's name.</summary>
    [FfmpegTheory]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task AFailureTellsNoPathOfTheNode(Type kind)
    {
        var before = Show;
        var home = Path.Combine(_dir.FullName, "home");
        Engine.PackageLandedForTests = () => throw (Exception)Activator.CreateInstance(kind, $"Access to the path '{home}/hash-cache.json.tmp' is denied.")!;
        await Import(_source);
        AssertNothingLeft(before, "something went wrong, and this node's own log says what");
        Assert.DoesNotContain(home, string.Join('\n', Engine.State().Json, Engine.Context(), string.Join('\n', Engine.Journal.Recent(100).Select(r => r.Text))), StringComparison.Ordinal);
    }

    [FfmpegFact]
    public async Task MediaImportNamesTheVerbThatTakesAPackage()
    {
        var before = Show;
        Assert.EndsWith($"{Line(_source)} takes its titles in", await _rig.Refused("MEDIA IMPORT " + WireGrammar.Quote(_source)), StringComparison.Ordinal);
        Assert.Same(before, Show);
        // One person's pictures are a sequence as any other.
        await _rig.Ok("MEDIA IMPORT " + WireGrammar.Quote(Path.Combine(_source, "media", TitlePackages.First, "64x36")));
        Assert.True(await Eventually.TrueAsync(() => Show.Media is [{ Info.Width: 64, Info.Height: 36 }]), "it was never read");
    }

    /// <summary>The people's list and the approval hold names, and the path a person's folder: only the line as it was typed holds the path.</summary>
    [FfmpegFact]
    public async Task NobodysNameAndNoPathIsTold()
    {
        TitlePackages.Approve(_source, by: "Mara Fenn");
        await Imported(_source);
        await Import(_source);
        var list = await _rig.Ok("PACKAGE LIST");
        var told = string.Join('\n', Engine.State().Json, list, await _rig.Ok("MEDIA LIST"), ProjectJson.Serialize(Show), string.Join('\n', Engine.Journal.Recent(100).Select(r => r.Text)));
        var people = File.ReadAllText(Path.Combine(_source, "media", "people.csv"));
        Assert.All(["Ada", "Quill", "Lark"], name => Assert.Contains(name, people, StringComparison.Ordinal));
        Assert.All(["Ada", "Quill", "Lark", "Mara", "Fenn", "The stick"], name => Assert.DoesNotContain(name, told, StringComparison.Ordinal));
        Assert.DoesNotContain(_dir.Name, list + _rig.State().GetProperty("packages").GetRawText(), StringComparison.Ordinal);
    }

    [FfmpegFact]
    public async Task ThePackagesOfTheShowAndOfTheFolderAreToldApart()
    {
        await Imported(_source);
        var later = TitlePackages.Make(Path.Combine(_dir.FullName, "later"), release: 4);
        TitlePackages.Stored(Path.Combine(_dir.FullName, "home"), later);
        var row = Row();
        Assert.Equal(("Titles", 3, "none", 2, 0, "grey", "2 titles, 0 in use; not approved"), (row.GetProperty("name").GetString(), row.GetProperty("release").GetInt32(), row.GetProperty("approval").GetString(),
            row.GetProperty("outputs").GetInt32(), row.GetProperty("used").GetInt32(), row.GetProperty("light").GetString(), row.GetProperty("words").GetString()));

        await _rig.Ok("PLAYLIST NEW Titles");
        await _rig.Ok($"PLAYLIST ADD {Show.Playlists[0].Id} media:{Show.Media[0].Id}");
        Assert.Equal(("amber", "2 titles, 1 in use; not approved"), (Row().GetProperty("light").GetString(), Row().GetProperty("words").GetString()));
        await _rig.Ok($"MEDIA REMOVE {Show.Media[1].Id}");
        Assert.Equal("2 titles, 1 in use, 1 removed; not approved", Row().GetProperty("words").GetString());
        TitlePackages.Approve(_source);
        await Imported(_source);
        Assert.Equal(("green", "2 titles, 1 in use; approved"), (Row().GetProperty("light").GetString(), Row().GetProperty("words").GetString()));

        // The other is in the folder alone, once the store has read it: on a node that starts again.
        await Task.Run(() => _media.Packages.Load());
        var list = SiteRig.Json(await _rig.Ok("PACKAGE LIST")).EnumerateArray().ToList();
        Assert.Equal(["Titles 3", "Titles 4"], list.Select(r => $"{r.GetProperty("name")} {r.GetProperty("release")}"));
        Assert.Equal([Show.Packages[0].Id, ""], list.Select(r => r.GetProperty("id").GetString()));
        Assert.All(list, r => Assert.Matches("^packages/Titles-r[34]-[0-9a-f]{12}$", r.GetProperty("folder").GetString()));
        Assert.Equal(TitlePackages.Read(later).Files.Sum(f => f.Size), list[1].GetProperty("bytes").GetInt64());
        Assert.Equal("in this node's folder, and not in this show", list[1].GetProperty("words").GetString());
        Assert.Single(_rig.State().GetProperty("packages").GetProperty("rows").EnumerateArray());

        // Somebody deleted what the show uses.
        await TitlePackages.RemoveAsync(_media.Packages.Packages[0].Folder);
        _media.Packages.ForgetGone();
        await _rig.Ok("BLACKOUT ON");
        Assert.Equal("red", Row().GetProperty("light").GetString());
        Assert.EndsWith("is not on this machine: import it here", Row().GetProperty("words").GetString(), StringComparison.Ordinal);
    }

    /// <summary>The most outputs a package may have: its edit holds the lane no longer than a survey's slice.</summary>
    [FfmpegFact]
    public async Task TheMostTitlesComeInWithinASurveysSlice()
    {
        var large = TitlePackages.MakeLarge(Path.Combine(_dir.FullName, "large"), PackageLimits.Outputs);
        await Imported(large);
        Assert.Equal(PackageLimits.Outputs, Show.Media.Length);
        var held = new List<double>();
        for (var i = 0; i < 5; i++)
        {
            await _rig.Ok("UNDO");
            await Imported(large);
            held.Add(Engine.PackageHeldMs);
        }
        held.Sort();
        var builds = new List<double>();
        for (var i = 0; i < 9; i++)
        {
            await _rig.Ok(i % 2 == 0 ? "BLACKOUT ON" : "BLACKOUT OFF");
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            Engine.State();
            builds.Add(System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        }
        var first = builds[0];
        builds.Sort();
        log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"the lane was held {held[0]:0.00} to {held[^1]:0.00} ms, {held[2]:0.00} in the middle; STATE took {builds[0]:0.00} to {builds[^1]:0.00} ms, {builds[4]:0.00} in the middle and {first:0.00} the first"));
        Assert.InRange(held[2], 0, SurveyImportTests.LaneSliceBudgetMs);

        // Every one of them shown by a list, and the other release in their place.
        await Imported(TitlePackages.MakeLarge(Path.Combine(_dir.FullName, "next"), PackageLimits.Outputs, release: 4));
        Assert.Equal(2 * PackageLimits.Outputs, Show.Media.Length);
        await _rig.Ok("PLAYLIST NEW All");
        Engine.Store.Apply("list", p => p with { Playlists = p.Playlists.Update(p.Playlists[^1].Id, l => l with
        {
            Items = [.. p.Packages[0].Items.Select((t, i) => PlaylistItem.For("it_" + i, SourceRef.Media(t.MediaId), p.FindMedia(t.MediaId)!.Name))],
        }) });
        var uses = new List<double>();
        for (var i = 0; i < 9; i++)
        {
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            PackageSwap.Of(Show, Show.Packages[1], atOnce: false, (_, _) => true, Engine.Playback, 0);
            uses.Add(System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        }
        Assert.StartsWith("1000 places show Titles release 4 now", (await _rig.Run($"PACKAGE USE {Show.Packages[1].Id} BY NUMBER")).Effect, StringComparison.Ordinal);
        List<double> States(bool context = false)
        {
            var times = new List<double>();
            for (var i = 0; i < 9; i++)
            {
                Engine.Store.Apply("a name", p => p with { Name = "Show " + i.ToString(CultureInfo.InvariantCulture) });
                var began = System.Diagnostics.Stopwatch.GetTimestamp();
                _ = context ? Engine.Context() : Engine.State().Json;
                times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            }
            return times;
        }
        var both = States();
        foreach (var package in _media.Packages.Packages)
            await TitlePackages.RemoveAsync(package.Folder);
        _media.Packages.ForgetGone();
        foreach (var (what, times) in new[] { ("PACKAGE USE's edit", uses), ("STATE with both here", both), ("STATE with neither here", States()), ("the context then", States(context: true)) })
        {
            times.Sort();
            log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{what} took {times[0]:0.00} to {times[^1]:0.00} ms, {times[4]:0.00} in the middle"));
        }
        Assert.InRange(uses[4], 0, SurveyImportTests.LaneSliceBudgetMs);
    }
}
