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
        _dir.Delete(recursive: true);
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
    /// that shows a colour.</summary>
    private async Task<(MediaBackend Media, EngineCore Engine)> LookingAsync(Func<string, PicturesStamp?> look)
    {
        var media = new MediaBackend(new NodeHome(Path.Combine(_dir.FullName, "looking")), NullLogger.Instance) { SweepsItself = false, LookAt = look };
        var engine = new EngineCore(EngineServices.ForTests(_clock) with { Media = media }, Project.CreateDefault("Show") with
        {
            Media = [_item],
            Playlists =
            [
                new Playlist("pl_one", "One", [PlaylistItem.For("it_one", new SourceRef(SourceKind.Color, "#101010"), "t") with { End = EndAction.Hold }], true, null),
                new Playlist("pl_two", "Two", [PlaylistItem.For("it_two", SourceRef.Media(_item.Id), "t") with { End = EndAction.Hold }], true, null),
            ],
        });
        media.Attach(engine);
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
}
