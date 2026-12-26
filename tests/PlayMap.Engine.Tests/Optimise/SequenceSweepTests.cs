using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Bus;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Host;
using PlayMap.Engine.Show;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>What the sweep sees of a sequence that was checked: a picture changed, taken away or put in is a sequence checked again, as a
/// clip whose file changed is; one nothing happened to is not. The test makes each sweep itself.</summary>
public sealed class SequenceSweepTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly string[] Pictures = ["s_0001.png", "s_0002.png", "s_0003.png", "s_0004.png"];

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-seqsweep-");
    private readonly ManualClock _clock = new(5_000_000_000);
    private EngineCore _engine = null!;
    private MediaBackend _media = null!;
    private MediaItem _item = null!;
    private string _folder = "";

    public async Task InitializeAsync()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        _folder = SequenceClips.Folder(_dir.FullName, "titles", Pictures);
        var found = await MediaLibrary.ImportAsync(_folder, new ContentHasher(new HashCache(Path.Combine(_dir.FullName, "import.json"))));
        _item = found.ToItem("md_titles");
        _engine = new EngineCore(EngineServices.ForTests(_clock), Project.CreateDefault("Show") with { Media = [_item] });
        _media = Backend();
        _media.Attach(_engine);
        await CheckedAsync();
        Assert.Equal((true, true, "ready"), Now());
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    public async Task DisposeAsync()
    {
        if (!_dir.Exists)
            return;
        await _engine.DisposeAsync();
        await _media.DisposeAsync();
        _dir.DeleteClosed();
        _dir.Refresh();
    }

    private MediaBackend Backend() => new(new NodeHome(Path.Combine(_dir.FullName, "node")), NullLogger.Instance) { SweepsItself = false };

    private (bool Present, bool Verified, string Words) Now()
    {
        var r = _media.Readiness(_item);
        return (r.Present, r.Verified, r.Words);
    }

    private async Task CheckedAsync() =>
        Assert.True(await Eventually.TrueAsync(() => _media.Readiness(_item).Words != MediaBackend.Checking), "the check never ended");

    /// <summary>Two sweeps see the folder as it is now and settled, and the check they ask for ends.</summary>
    private async Task SweptAsync()
    {
        for (var i = 0; i < 2; i++)
        {
            _clock.AdvanceMs(MediaBackend.SweepEvery.TotalMilliseconds);
            _media.Sweep();
        }
        await CheckedAsync();
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("taken away")]
    [InlineData("put in")]
    public async Task APictureThatIsNotAsItWasCheckedIsSeen(string what)
    {
        var third = Path.Combine(_folder, "s_0003.png");
        switch (what)
        {
            case "changed":
                SequenceClips.Picture(third, 251);
                File.SetLastWriteTimeUtc(third, File.GetLastWriteTimeUtc(third).AddSeconds(5));
                break;
            case "taken away":
                File.Delete(Path.Combine(_folder, "s_0004.png"));
                break;
            default:
                SequenceClips.Picture(Path.Combine(_folder, "s_0005.png"), 90);
                break;
        }
        await SweptAsync();
        Assert.Equal((true, false, "the file's bytes are not the ones the project names"), Now());
    }

    [Fact]
    public async Task PicturesPutBackAsTheyWereAreReadyAgain()
    {
        var last = Path.Combine(_folder, "s_0004.png");
        var aside = Path.Combine(_dir.FullName, "aside.png");
        File.Move(last, aside);
        await SweptAsync();
        Assert.False(Now().Verified);
        File.Move(aside, last);
        await SweptAsync();
        Assert.Equal((true, true, "ready"), Now());
    }

    [Fact]
    public async Task AFolderThatWentIsMissing()
    {
        Directory.Move(_folder, _folder + "-away");
        await SweptAsync();
        Assert.False(Now().Present);
        Directory.Move(_folder + "-away", _folder);
        // A sweep passes over an item whose check still runs, and the words "missing" stand before it ends: the sweep after it sees the folder.
        Assert.True(await Eventually.TrueAsync(() =>
        {
            Sweep(_media);
            return Now() == (true, true, "ready");
        }), "the folder that came back was never read");
    }

    /// <summary>A folder being copied into is another at every look: it is read again once two looks in a row find it the same.</summary>
    [Fact]
    public async Task AFolderStillChangingIsNotReadAgainUntilItSettles()
    {
        for (byte n = 5; n < 9; n++)
        {
            SequenceClips.Picture(Path.Combine(_folder, $"s_{n:D4}.png"), n);
            _media.Sweep();
            Assert.Equal((true, true, "ready"), Now());
        }
        _media.Sweep();
        await CheckedAsync();
        Assert.False(Now().Verified);
    }

    /// <summary>However long a drive takes to list its folders, the sweep leaves it alone for fifty times as long.</summary>
    [Fact]
    public async Task TheFoldersAreLookedAtForAFiftiethOfTheTime()
    {
        var looks = 0;
        await using var slow = new MediaBackend(new NodeHome(Path.Combine(_dir.FullName, "slow")), NullLogger.Instance)
        {
            SweepsItself = false,
            LookAt = folder =>
            {
                Interlocked.Increment(ref looks);
                _clock.AdvanceMs(2_000);
                return PicturesStamp.Of(folder);
            },
        };
        slow.Attach(_engine);
        Assert.True(await Eventually.TrueAsync(() => slow.Readiness(_item).Verified), "the check never ended");
        Assert.Equal(1, looks);
        for (var s = 0; s < 1_020; s += 3)
        {
            slow.Sweep();
            _clock.AdvanceMs(3_000);
        }
        // 1 020 s of sweeps every 3 s: a look of 2 s, then 100 s of rest.
        Assert.InRange(looks - 1, 9, 11);
    }

    /// <summary>A backend whose looks at the folder are the test's, and an engine that uses it, with a playlist that shows the sequence and one
    /// that shows a colour; saved as <paramref name="savedAs"/> before the sequence is asked for, when one is given.</summary>
    private async Task<(MediaBackend Media, EngineCore Engine)> LookingAsync(Func<string, PicturesStamp?> look, SourceRef? onOutput = null,
        Func<EngineCore, bool>? moves = null, string? savedAs = null)
    {
        var media = new MediaBackend(new NodeHome(Path.Combine(_dir.FullName, "looking")), NullLogger.Instance)
        {
            SweepsItself = false, LookAt = look, Moves = moves ?? OutputPicture.AnyMoves,
        };
        var show = Project.CreateDefault("Show");
        var engine = new EngineCore(EngineServices.ForTests(_clock) with { Media = media }, show with
        {
            Media = [_item],
            Generators = [.. show.Generators, new Generator("gn_warp", "Warp", "fractal.warp", ParamSet.Empty)],
            // The output the test puts on, showing what it says; off until then.
            Outputs = onOutput is { } source ? [show.Outputs[0] with { Mode = OutputMode.Source, Source = source, Enabled = false }] : show.Outputs,
            Playlists =
            [
                new Playlist("pl_one", "One", [PlaylistItem.For("it_one", new SourceRef(SourceKind.Color, "#101010"), "t") with { End = EndAction.Hold }], true, null),
                new Playlist("pl_two", "Two", [PlaylistItem.For("it_two", SourceRef.Media(_item.Id), "t") with { End = EndAction.Hold }], true, null),
            ],
        });
        media.Attach(engine);
        if (savedAs is not null)
            await Ok(engine, "PROJECT SAVE " + WireGrammar.Quote(savedAs));
        Assert.True(await Eventually.TrueAsync(() => media.Readiness(_item).Verified), "the check never ended");
        return (media, engine);
    }

    private static async Task Ok(EngineCore engine, string line)
    {
        Assert.True(WireGrammar.TryParse(line, out var parsed, out var error), error?.Reason);
        var reply = await engine.HandleAsync(parsed!, SessionInfo.Desk("t"), CancellationToken.None);
        Assert.True(reply.Ok, $"{line} → {reply.Effect}");
    }

    private void Sweep(MediaBackend media)
    {
        _clock.AdvanceMs(MediaBackend.SweepEvery.TotalMilliseconds);
        Volatile.Write(ref _sweeper, Environment.CurrentManagedThreadId);
        media.Sweep();
        Volatile.Write(ref _sweeper, 0);
    }

    private int _sweeper;

    /// <summary>A look asked for now is the sweep's own, not that of a check, which another thread makes.</summary>
    private bool Sweeping => Volatile.Read(ref _sweeper) == Environment.CurrentManagedThreadId;

    private async Task<PreflightRow> RowAsync(EngineCore engine) =>
        (await new MediaCheck().RunAsync(new PreflightContext(engine, PreflightDepth.Quick, false), CancellationToken.None)).Single(r => r.Id == "media:" + _item.Id);

    /// <summary>A check of a folder that changed reads every picture of it: the drive is the show's while one plays, and the item says that its
    /// folder changed until it is read.</summary>
    [Fact]
    public async Task AFolderThatChangesWhileAShowPlaysIsReadOnceNothingPlays()
    {
        var checks = 0;
        var (media, engine) = await LookingAsync(f =>
        {
            if (!Sweeping)
                Interlocked.Increment(ref checks);
            return PicturesStamp.Of(f);
        });
        await using var _ = engine;
        await using var __ = media;
        void Swept(int times)
        {
            for (var i = 0; i < times; i++)
                Sweep(media);
        }

        var ready = media.Readiness(_item);
        Assert.Equal(1, checks);
        await Ok(engine, "PLAYLIST GO pl_one");
        Assert.True(engine.IsAnimating);
        var third = Path.Combine(_folder, "s_0003.png");
        var written = File.GetLastWriteTimeUtc(third);
        File.SetLastWriteTimeUtc(third, written.AddHours(1));
        Swept(20);
        Assert.Equal(ready with { Words = MediaBackend.FolderChanged }, media.Readiness(_item));
        Assert.Equal((Light.Amber, "changed", MediaBackend.FolderChanged), await RowAsync(engine) is var row ? (row.Light, row.Value, row.Note) : default);
        Assert.Equal(1, checks);

        // As it was again: there is nothing to read.
        File.SetLastWriteTimeUtc(third, written);
        Swept(1);
        Assert.Equal(ready, media.Readiness(_item));

        SequenceClips.Picture(third, 251);
        File.SetLastWriteTimeUtc(third, written.AddHours(2));
        Swept(3);
        Assert.Equal(MediaBackend.FolderChanged, media.Readiness(_item).Words);
        await Ok(engine, "VIDEO STOP ON pl_one");
        Assert.False(engine.IsAnimating);
        Swept(1);
        Assert.True(await Eventually.TrueAsync(() => media.Readiness(_item).Words != MediaBackend.Checking), "the check never ended");
        Assert.Equal((false, "the file's bytes are not the ones the project names"), (media.Readiness(_item).Verified, media.Readiness(_item).Words));
        Assert.Equal(2, checks);
    }

    public static TheoryData<string, string> EveryWayInEveryShow()
    {
        var all = new TheoryData<string, string>();
        foreach (var shown in new[] { "a playlist", "the sequence on an output", "a generator on an output" })
            foreach (var way in new[] { "a picture put in", "the folder away and back changed", "the pictures away and back changed" })
                all.Add(shown, way);
        return all;
    }

    /// <summary>However its folder changed, and whatever it is the node shows that moves, a sequence that was checked is not read whole again
    /// until nothing does; it says so in amber, and the show it is in goes on with it.</summary>
    [Theory]
    [MemberData(nameof(EveryWayInEveryShow))]
    public async Task ASequenceThatWasCheckedIsNotReadAgainWhileAnythingShownMoves(string shown, string way)
    {
        var (media, engine) = await LookingAsync(PicturesStamp.Of,
            shown switch { "a playlist" => null, "the sequence on an output" => SourceRef.Media(_item.Id), _ => SourceRef.Generator("gn_warp") });
        await using var _ = engine;
        await using var __ = media;
        var ready = media.Readiness(_item);
        var output = engine.Store.Project.Outputs[0].Id;
        await Ok(engine, shown == "a playlist" ? "PLAYLIST GO pl_one" : $"OUTPUT ENABLE {output} ON");
        // The cache is written after every reading of all the pictures, and not else.
        var readings = media.HashCacheSaves;
        var away = Path.Combine(_dir.FullName, "away");
        if (way.StartsWith("the folder", StringComparison.Ordinal))
        {
            Directory.Move(_folder, away);
            Sweep(media);
            Assert.False(media.Readiness(_item).Present);
            Directory.Move(away, _folder);
        }
        else if (way.StartsWith("the pictures", StringComparison.Ordinal))
        {
            Directory.CreateDirectory(away);
            foreach (var picture in Pictures)
                File.Move(Path.Combine(_folder, picture), Path.Combine(away, picture));
            Assert.True(await Eventually.TrueAsync(() => Swept(media) is { Present: false }), "the pictures that went were never missed");
            foreach (var picture in Pictures)
                File.Move(Path.Combine(away, picture), Path.Combine(_folder, picture));
        }
        SequenceClips.Picture(Path.Combine(_folder, "s_0005.png"), 90);

        Assert.True(await Eventually.TrueAsync(() => Swept(media).Words == MediaBackend.FolderChanged), "it never said that its folder changed");
        for (var i = 0; i < 5; i++)
            Assert.Equal(ready with { Words = MediaBackend.FolderChanged }, Swept(media));
        Assert.Equal((Light.Amber, "changed"), await RowAsync(engine) is var row ? (row.Light, row.Value) : default);
        Assert.Equal(readings, media.HashCacheSaves);

        await Ok(engine, shown == "a playlist" ? "VIDEO STOP ON pl_one" : $"OUTPUT ENABLE {output} OFF");
        Assert.True(await Eventually.TrueAsync(() => Swept(media).Words == "the file's bytes are not the ones the project names"), "it was never read once nothing moved");
        Assert.Equal(readings + 1, media.HashCacheSaves);
    }

    private MediaReadiness Swept(MediaBackend media)
    {
        Sweep(media);
        return media.Readiness(_item);
    }

    /// <summary>A folder with none of the item's pictures in it is a missing item, whatever plays; the same pictures back are the item as it was
    /// checked, and none of them is read for it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASequenceWithNoPictureLeftIsMissingAndReadyWhenTheyAreBack(bool playing)
    {
        var (media, engine) = await LookingAsync(PicturesStamp.Of);
        await using var _ = engine;
        await using var __ = media;
        var ready = media.Readiness(_item);
        if (playing)
            await Ok(engine, "PLAYLIST GO pl_two");
        var readings = media.HashCacheSaves;
        var away = Directory.CreateDirectory(Path.Combine(_dir.FullName, "away")).FullName;
        foreach (var picture in Pictures)
            File.Move(Path.Combine(_folder, picture), Path.Combine(away, picture));
        Sweep(media);
        Sweep(media);
        Assert.Equal((false, "missing: " + _item.Location), (media.Readiness(_item).Present, media.Readiness(_item).Words));
        foreach (var picture in Pictures)
            File.Move(Path.Combine(away, picture), Path.Combine(_folder, picture));
        Assert.True(await Eventually.TrueAsync(() => Swept(media) == ready), "the pictures that came back were never seen");
        Assert.Equal(readings, media.HashCacheSaves);
    }

    /// <summary>Pictures come back one after another. A check that finds some of them, the one asked while the item was missing or a later one,
    /// reads none: two looks in a row have to find the same first, as of any folder that changed. All back, they are what was checked; left at
    /// some, they are another sequence and are read as one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASequenceComingBackIsNotReadBeforeTwoLooksHaveFoundTheSame(bool all)
    {
        var (media, engine) = await LookingAsync(PicturesStamp.Of);
        await using var _ = engine;
        await using var __ = media;
        var ready = media.Readiness(_item);
        var readings = media.HashCacheSaves;
        var away = Directory.CreateDirectory(Path.Combine(_dir.FullName, "away")).FullName;
        void Moved(string from, string to, IEnumerable<string> pictures)
        {
            foreach (var picture in pictures)
                File.Move(Path.Combine(from, picture), Path.Combine(to, picture));
        }

        Moved(_folder, away, Pictures);
        Sweep(media);
        Sweep(media);
        // The sweeps have forgotten what they knew of it: this is the first to ask, and its check finds the first two back.
        Moved(away, _folder, Pictures[..2]);
        Assert.Equal(MediaBackend.Checking, media.Readiness(_item).Words);
        Assert.True(await Eventually.TrueAsync(() => media.Readiness(_item).Words != MediaBackend.Checking), "the check never ended");
        Assert.Equal((ready with { Words = MediaBackend.FolderChanged }, readings), (media.Readiness(_item), media.HashCacheSaves));
        if (all)
            Moved(away, _folder, Pictures[2..]);
        Sweep(media);
        Assert.True(await Eventually.TrueAsync(() => media.Readiness(_item).Words != MediaBackend.Checking), "the check never ended");
        Assert.Equal(all ? (ready, readings) : (ready with { Verified = false, Words = "the file's bytes are not the ones the project names" }, readings + 1),
            (media.Readiness(_item), media.HashCacheSaves));
    }

    /// <summary>A sequence named relative to its show is found elsewhere once the show is saved in another folder. Names, sizes and times alike
    /// there are no proof of the same pictures: it is not called ready before those have been read, whatever plays meanwhile.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PicturesInAnotherPlaceAreReadHoweverAlikeTheirListing(bool playing)
    {
        _item = _item with { Location = "titles" };
        var (media, engine) = await LookingAsync(PicturesStamp.Of, savedAs: Path.Combine(_dir.FullName, "show.playmap"));
        await using var _ = engine;
        await using var __ = media;
        var readings = media.HashCacheSaves;
        var other = Path.Combine(_dir.FullName, "other");
        var copy = Directory.CreateDirectory(Path.Combine(other, "titles")).FullName;
        foreach (var picture in Pictures)
        {
            var from = Path.Combine(_folder, picture);
            var bytes = await File.ReadAllBytesAsync(from);
            bytes[^20] ^= 0xFF;
            var to = Path.Combine(copy, picture);
            await File.WriteAllBytesAsync(to, bytes);
            File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from));
        }
        Assert.Equal(PicturesStamp.Of(_folder), PicturesStamp.Of(copy));

        if (playing)
            await Ok(engine, "PLAYLIST GO pl_one");
        await Ok(engine, "PROJECT SAVE " + WireGrammar.Quote(Path.Combine(other, "show.playmap")));
        Directory.Move(_folder, _folder + "-away");
        if (playing)
        {
            Assert.True(await Eventually.TrueAsync(() => Swept(media).Words == MediaBackend.FolderChanged), "it never said that its folder changed");
            for (var i = 0; i < 5; i++)
                Assert.Equal(MediaBackend.FolderChanged, Swept(media).Words);
            Assert.Equal(readings, media.HashCacheSaves);
            await Ok(engine, "VIDEO STOP ON pl_one");
        }
        var said = new HashSet<string>();
        Assert.True(await Eventually.TrueAsync(() =>
        {
            var words = Swept(media).Words;
            said.Add(words);
            return words == "the file's bytes are not the ones the project names";
        }), "the pictures in the other place were never read: " + string.Join("; ", said));
        Assert.Equal(readings + 1, media.HashCacheSaves);
    }

    /// <summary>A reading gives way between two pictures once something moves, and is made again from the first when nothing does.</summary>
    [Fact]
    public async Task AReadingUnderWayGivesWayToAShowThatStarts()
    {
        var asked = 0;
        var moves = false;
        var (media, engine) = await LookingAsync(PicturesStamp.Of, moves: _ =>
        {
            // The sweep asks, the check asks before its first picture, and then after each of them: the show starts during the second.
            if (Interlocked.Increment(ref asked) == 4)
                Volatile.Write(ref moves, true);
            return Volatile.Read(ref moves);
        });
        await using var _ = engine;
        await using var __ = media;
        var ready = media.Readiness(_item);
        var readings = media.HashCacheSaves;
        for (var i = 0; i < 3; i++)
            Sweep(media);
        Assert.Equal(0, asked);
        SequenceClips.Picture(Path.Combine(_folder, "s_0005.png"), 90);
        Sweep(media);
        Sweep(media);
        Assert.True(await Eventually.TrueAsync(() => media.Readiness(_item).Words != MediaBackend.Checking), "the check never ended");
        Assert.Equal(ready with { Words = MediaBackend.FolderChanged }, media.Readiness(_item));
        Assert.Equal(4, asked);
        for (var i = 0; i < 5; i++)
            Assert.Equal(MediaBackend.FolderChanged, Swept(media).Words);
        Assert.Equal(readings, media.HashCacheSaves);

        Volatile.Write(ref moves, false);
        Assert.True(await Eventually.TrueAsync(() => Swept(media).Words == "the file's bytes are not the ones the project names"), "it was never read once nothing moved");
        Assert.Equal(readings + 1, media.HashCacheSaves);
    }

    /// <summary>STATE is told when a sequence starts to say that its folder changed and when it stops, and not at every sweep between.</summary>
    [Fact]
    public async Task AFolderThatChangedIsToldOnceAndOnceMoreWhenItIsAsItWas()
    {
        var (media, engine) = await LookingAsync(PicturesStamp.Of);
        await using var _ = engine;
        await using var __ = media;
        await Ok(engine, "PLAYLIST GO pl_one");
        var told = 0;
        media.Changed += () => Interlocked.Increment(ref told);
        var third = Path.Combine(_folder, "s_0003.png");
        var written = File.GetLastWriteTimeUtc(third);
        File.SetLastWriteTimeUtc(third, written.AddHours(1));
        for (var i = 0; i < 6; i++)
            Sweep(media);
        Assert.Equal((MediaBackend.FolderChanged, 1), (media.Readiness(_item).Words, told));
        File.SetLastWriteTimeUtc(third, written);
        for (var i = 0; i < 3; i++)
            Sweep(media);
        Assert.Equal(("ready", 2), (media.Readiness(_item).Words, told));
    }

    [Fact]
    public async Task AFolderThatGoesWhileAShowPlaysIsMissingAtTheNextSweep()
    {
        var (media, engine) = await LookingAsync(PicturesStamp.Of);
        await using var _ = engine;
        await using var __ = media;
        await Ok(engine, "PLAYLIST GO pl_one");
        Directory.Move(_folder, _folder + "-away");
        Sweep(media);
        Assert.False(media.Readiness(_item).Present);
        Directory.Move(_folder + "-away", _folder);
    }

    /// <summary>What was found of the item stands but for its bytes while it is read again: a show's preflight says that it is being read, not that
    /// it cannot be.</summary>
    [Fact]
    public async Task AnItemBeingReadAgainIsBeingReadAndNotUnreadable()
    {
        using var gate = new ManualResetEventSlim(true);
        var (media, engine) = await LookingAsync(f =>
        {
            if (!Sweeping)
                gate.Wait();
            return PicturesStamp.Of(f);
        });
        await using var _ = engine;
        await using var __ = media;
        try
        {
            gate.Reset();
            var third = Path.Combine(_folder, "s_0003.png");
            File.SetLastWriteTimeUtc(third, File.GetLastWriteTimeUtc(third).AddHours(1));
            // The sweeps' own looks pass; the check they ask for waits at the gate.
            Sweep(media);
            Sweep(media);
            Assert.Equal(new MediaReadiness(true, false, true, true, MediaBackend.Checking), media.Readiness(_item));
            Assert.Equal((Light.Amber, "checking"), await RowAsync(engine) is var row ? (row.Light, row.Value) : default);
        }
        finally
        {
            gate.Set();
        }
        Assert.True(await Eventually.TrueAsync(() => media.Readiness(_item).Verified), "the check never ended");
    }

    /// <summary>A listing that failed once (a share that blinked) is no change; it is one when the next look fails too.</summary>
    [Fact]
    public async Task OneListingThatFailedIsNoChange()
    {
        var fails = 0;
        var checks = 0;
        var (media, engine) = await LookingAsync(f =>
        {
            if (!Sweeping)
                Interlocked.Increment(ref checks);
            else if (fails-- > 0)
                return null;
            return PicturesStamp.Of(f);
        });
        await using var _ = engine;
        await using var __ = media;
        var ready = media.Readiness(_item);
        foreach (var (failed, checkedAgain) in new[] { (1, false), (2, true) })
        {
            fails = failed;
            for (var i = 0; i < 2; i++)
            {
                Sweep(media);
                if (!checkedAgain)
                    Assert.Equal(ready, media.Readiness(_item));
            }
            Assert.True(await Eventually.TrueAsync(() => Volatile.Read(ref checks) == (checkedAgain ? 2 : 1)), "the check is not as asked");
        }
        Assert.True(await Eventually.TrueAsync(() => media.Readiness(_item) == ready), "the check never ended");
    }

    /// <summary>One look a sleeping drive held up for a minute does not put the next ones off by fifty.</summary>
    [Fact]
    public async Task OneSlowLookIsNotTheFoldersPace()
    {
        var slow = false;
        var looks = 0;
        var (media, engine) = await LookingAsync(f =>
        {
            looks++;
            if (slow)
                _clock.AdvanceMs(60_000);
            slow = false;
            return PicturesStamp.Of(f);
        });
        await using var _ = engine;
        await using var __ = media;
        Sweep(media);
        slow = true;
        Sweep(media);
        looks = 0;
        for (var i = 0; i < 5; i++)
            Sweep(media);
        Assert.Equal(5, looks);
    }

    /// <summary>The stamp is of the names, sizes and times of the pictures alone, in whatever order they are listed, and opens none.</summary>
    [Fact]
    public void TheStampSaysWhatAFolderHolds()
    {
        var before = PicturesStamp.Of(_folder);
        Assert.Equal(Pictures.Length, before!.Value.Pictures);
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "no picture");
        File.WriteAllText(Path.Combine(_folder, "._s_0001.png"), "hidden");
        Assert.Equal(before, PicturesStamp.Of(_folder));
        Assert.Equal(before, PicturesStamp.Of(Path.Combine(_folder, "s_%04d.png")));
        File.Move(Path.Combine(_folder, "s_0004.png"), Path.Combine(_folder, "s_0005.png"));
        Assert.NotEqual(before, PicturesStamp.Of(_folder));
        Assert.Null(PicturesStamp.Of(Path.Combine(_dir.FullName, "nowhere")));
    }

    /// <summary>Two sequences in one folder: a picture of the one is nothing to the other, which its pattern tells apart.</summary>
    [Fact]
    public void APictureOfAnotherSequenceInTheFolderIsNoChange()
    {
        var pattern = Path.Combine(_folder, "s_%04d.png");
        var before = PicturesStamp.Of(pattern);
        SequenceClips.Picture(Path.Combine(_folder, "b_0001.png"), 90);
        Assert.Equal(before, PicturesStamp.Of(pattern));
        Assert.Equal(1, PicturesStamp.Of(Path.Combine(_folder, "b_%04d.png"))!.Value.Pictures);
        SequenceClips.Picture(Path.Combine(_folder, "s_0005.png"), 90);
        Assert.Equal(Pictures.Length + 1, PicturesStamp.Of(pattern)!.Value.Pictures);
    }
}
