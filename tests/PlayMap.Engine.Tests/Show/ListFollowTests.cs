using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Engine.Playback;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media.Sources;

namespace PlayMap.Engine.Tests.Show;

/// <summary>A playing list follows an edit of what comes next: the step shows the item as the list has it then. The item on the air, a
/// step that is being made ready, a mix a GO began and a chased list stay as they are; a waiting blind commit that lands at the step, or
/// on a GO, brings its own item there.</summary>
public sealed class ListFollowTests
{
    private const string Red = "color:#FF0000";
    private static readonly SourceRef RedRef = SourceRef.Solid("#FF0000");

    private static PlaylistPlayback Lane(ShowRig rig) => rig.Engine.Playback.Lane("pl_show")!;

    private const long Second = 1_000_000_000;

    private static PlaylistItem Title(string id, string media) => PlaylistItem.For(id, SourceRef.Media(media), id);

    private static PlaylistItem Item(ShowRig rig, string id) => rig.Engine.Store.Project.FindPlaylist("pl_show")!.Items.Find(id)!;

    /// <summary>Lets the lane's ticks see the clock at an instant.</summary>
    private static async Task At(ShowRig rig, long leaderNs)
    {
        rig.Clock.NowNs = leaderNs;
        await rig.Ticked();
    }

    private static Task<string> Source(ShowRig rig, string item, string color = "#FF0000") =>
        rig.Ok($"SET {item} source {{\"kind\":\"color\",\"id\":\"{color}\"}}");

    [Fact]
    public async Task TheStepShowsTheNextItemsNewSourceAndTheOneOnTheAirIsUntouched()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(4_000);
        var before = Lane(rig);
        var card = Item(rig, "it_b").Source;

        await Source(rig, "it_b");
        await Source(rig, "it_a", "#0000FF");
        var lane = Lane(rig);
        Assert.Equal((before.Source, before.Clip, before.SwitchAtLeaderNs), (lane.Source, lane.Clip, lane.SwitchAtLeaderNs));
        Assert.NotEqual(card, lane.NextSource);
        Assert.Equal(("it_a", before.Source), (lane.At(before.SwitchAtLeaderNs - 1).ItemId, lane.At(before.SwitchAtLeaderNs - 1).Source));
        Assert.Equal(("it_b", RedRef), (lane.At(before.SwitchAtLeaderNs).ItemId, lane.At(before.SwitchAtLeaderNs).Source));

        await At(rig, before.SwitchAtLeaderNs);
        Assert.Equal(("it_b", RedRef, "it_c"), (Lane(rig).ItemId, Lane(rig).Source, Lane(rig).NextItemId));
    }

    [Fact]
    public async Task AnItemAddedAfterTheLastOneIsFollowedToAndOneTakenOutOrMovedIsNot()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show it_c");
        Assert.Null(Lane(rig).NextItemId);
        var ends = Lane(rig).Clip.Anchor.LeaderAt(Lane(rig).Clip.OutNs);
        var added = await rig.Ok($"PLAYLIST ADD pl_show {Red} Encore");
        Assert.Equal((added, RedRef, ends), (Lane(rig).NextItemId, Lane(rig).NextSource, Lane(rig).SwitchAtLeaderNs));

        await rig.Ok($"PLAYLIST REMOVE pl_show {added}");
        Assert.Null(Lane(rig).NextItemId);

        // Moved before A, the last item plays on and A follows it; taken out of the list, it plays to its end and A follows still.
        await rig.Ok("PLAYLIST MOVE pl_show it_c 0");
        Assert.Equal(("it_c", 0, "it_a", 1), (Lane(rig).ItemId, Lane(rig).Index, Lane(rig).NextItemId, Lane(rig).NextIndex));
        await rig.Ok("PLAYLIST REMOVE pl_show it_c");
        Assert.Equal(("it_c", "it_a", ends), (Lane(rig).ItemId, Lane(rig).NextItemId, Lane(rig).SwitchAtLeaderNs));
        await At(rig, ends);
        Assert.Equal(("it_a", 0, "it_b"), (Lane(rig).ItemId, Lane(rig).Index, Lane(rig).NextItemId));
    }

    [Fact]
    public async Task WhatTheEndDoesFollowsTheListToo()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show it_c");
        await rig.Ok("PLAYLIST LOOP pl_show ON");
        Assert.Equal("it_a", Lane(rig).NextItemId);
        await rig.Ok("SET it_c end \"hold\"");
        Assert.Null(Lane(rig).NextItemId);
    }

    [Fact]
    public async Task AStepBeingMadeReadyIsNotChanged()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        var step = Lane(rig).SwitchAtLeaderNs;
        var card = Item(rig, "it_b").Source;
        await At(rig, step - EngineSources.PrepareAheadNs);
        await Source(rig, "it_b");
        Assert.Equal(card, Lane(rig).NextSource);
        await At(rig, step);
        Assert.Equal(("it_b", card), (Lane(rig).ItemId, Lane(rig).Source));
    }

    [Fact]
    public async Task AMixAGoBeganIsNotChanged()
    {
        await using var rig = new ShowRig();
        await rig.Ok("SET it_c transition \"fade\"");
        await rig.Ok("SET it_c transitionNs 5000000000");
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(1_000);
        await rig.Ok("PLAYLIST GO pl_show it_c");
        var mixing = Lane(rig);
        Assert.Equal(("it_a", "it_c"), (mixing.ItemId, mixing.NextItemId));
        await Source(rig, "it_c");
        await Source(rig, "it_b");
        Assert.Equal(mixing with { NextItem = Item(rig, "it_c") }, Lane(rig));
    }

    [Fact]
    public async Task AChasedListIsLeftToItsChase()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        var before = Lane(rig);
        rig.Engine.Playback.Guard(rig.Engine.Store.Project.FindPlaylist("pl_show")!, "chased", rig.Now);
        await Source(rig, "it_b");
        Assert.Equal(before, Lane(rig));
    }

    [Fact]
    public async Task AnEditElsewherePublishesNothing()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        var before = rig.Engine.Playback.Snapshot;
        await rig.Ok("SET cv_main background \"#FF0000\"");
        await rig.Ok("SET it_a label \"Opening\"");
        Assert.Same(before, rig.Engine.Playback.Snapshot);
    }

    [Theory]
    [InlineData("BLIND COMMIT NEXT pl_show")]
    [InlineData("BLIND COMMIT")]
    [InlineData("BLIND COMMIT ON GO pl_show")]
    public async Task ABlindDraftsNewSourceComesAtTheStepItsCommitNames(string commit)
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(4_000);
        await rig.Ok("BLIND ON");
        await Source(rig, "it_b");
        await rig.Ok("SET cv_main background \"#00FF00\"");
        Assert.NotEqual(RedRef, Lane(rig).NextSource);
        await rig.Ok(commit);
        long step;
        if (commit.Contains("ON GO", StringComparison.Ordinal))
        {
            Assert.NotEqual(RedRef, Lane(rig).NextSource);
            step = rig.Now + 300_000_000;
            await rig.Ok("PLAYLIST GO pl_show AT +300");
        }
        else
        {
            step = Lane(rig).SwitchAtLeaderNs;
            if (commit == "BLIND COMMIT")
            {
                rig.Advance(200);
                await rig.Ticked();
                Assert.Equal(RedRef, Item(rig, "it_b").Source);
            }
        }
        Assert.Equal(("it_b", RedRef), (Lane(rig).At(step).ItemId, Lane(rig).At(step).Source));
        await At(rig, step - 1);
        // A cut given for a later instant holds its first frame until then; a scheduled step is the switch itself.
        Assert.Equal(commit.Contains("ON GO", StringComparison.Ordinal) ? "it_b" : "it_a", Lane(rig).At(step - 1).ItemId);
        await At(rig, step);
        Assert.Equal(("it_b", RedRef, "it_c"), (Lane(rig).ItemId, Lane(rig).Source, Lane(rig).NextItemId));
        Assert.Equal((RedRef, "#00FF00"), (Item(rig, "it_b").Source, rig.Engine.Store.Project.Canvases[0].Background));
    }

    [Fact]
    public async Task ACommitThatIsDroppedGivesTheListsOwnNextBackHoweverNearTheStep()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        var step = Lane(rig).SwitchAtLeaderNs;
        var card = Item(rig, "it_b").Source;
        await rig.Ok("BLIND ON");
        await Source(rig, "it_b");
        await rig.Ok("BLIND COMMIT NEXT pl_show");
        Assert.Equal(RedRef, Lane(rig).NextSource);
        await At(rig, step - 500_000_000);
        await rig.Ok("BLIND DISCARD");
        Assert.Equal(("it_b", card, step), (Lane(rig).NextItemId, Lane(rig).NextSource, Lane(rig).SwitchAtLeaderNs));
        await At(rig, step);
        Assert.Equal(card, Lane(rig).Source);
    }

    [Fact]
    public async Task ACommitForAStepBeingMadeReadyIsRefusedOnlyWhenItChangesWhatComes()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        var step = Lane(rig).SwitchAtLeaderNs;
        await rig.Ok("BLIND ON");
        await Source(rig, "it_b");
        await At(rig, step - 1_500_000_000);
        Assert.Equal("too late to change what Show plays next — it is made ready 2 s ahead and comes in 1500 ms; the next one, ON GO or AT",
            await rig.Refused("BLIND COMMIT NEXT pl_show"));
        await rig.Ok("BLIND DISCARD");
        await rig.Ok("BLIND ON");
        await rig.Ok("SET cv_main background \"#00FF00\"");
        await rig.Ok("BLIND COMMIT NEXT pl_show");
        await At(rig, step);
        Assert.Equal("#00FF00", rig.Engine.Store.Project.Canvases[0].Background);
    }

    [Fact]
    public async Task ADraftThatTakesTheNextItemOutBringsTheOneThatFollows()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        var step = Lane(rig).SwitchAtLeaderNs;
        await rig.Ok("BLIND ON");
        await rig.Ok("PLAYLIST REMOVE pl_show it_b");
        await rig.Ok("BLIND COMMIT NEXT pl_show");
        Assert.Equal("it_c", Lane(rig).NextItemId);
        await At(rig, step);
        Assert.Equal(("it_c", 1), (Lane(rig).ItemId, Lane(rig).Index));
    }

    /// <summary>A one-title list that repeats has one decoder: it is moved once as it opens (where the show stands then) and once as each
    /// pass after begins, and plays on to the end of each: nothing is made ready on it meanwhile.</summary>
    [Fact]
    public void ARepeatingTitleKeepsItsOneDecoder()
    {
        using var show = new Played(repeats: true, Title("it_1", "md_old"));
        show.Play(3 * Played.Length);
        Assert.Equal(["md_old"], show.Media.Opened);
        Assert.Equal(3, show.Media.Prepared.Count);
        Assert.Equal([0L, 0], show.Media.Prepared.Skip(1));
    }

    /// <summary>A repeating title given another picture plays the pass it is in to its end; the new picture's decoder opens beside the old
    /// one the time a next item is made ready in, not before, and shows with the next pass.</summary>
    [Fact]
    public void ARepeatingTitlesNewPictureIsMadeReadyForItsNextPass()
    {
        using var show = new Played(repeats: true, Title("it_1", "md_old"));
        show.Play(Played.Length / 2);
        show.Edit(Title("it_1", "md_new"));
        show.Play(Played.Length - EngineSources.PrepareAheadNs - Second);
        Assert.Equal(["md_old"], show.Media.Opened);
        show.Play(Played.Length - Second);
        Assert.Equal((SourceRef.Media("md_old"), 2), (show.Lane.Source, show.Media.Opened.Count));
        show.Play(Played.Length + Second);
        Assert.Equal((SourceRef.Media("md_new"), 0L), (show.Lane.Source, show.Media.Prepared[^1]));
        show.Play(3 * Played.Length);
        Assert.Equal(["md_old", "md_new"], show.Media.Opened);
    }

    /// <summary>A title taken out of its list as it plays keeps the decoder it plays from to its end.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATitleThatLeftTheListPlaysOnFromItsDecoder(bool loops)
    {
        using var show = new Played(repeats: false, Title("it_1", "md_old") with { End = loops ? EndAction.Loop : EndAction.Next }, Title("it_2", "md_new"));
        show.Play(3 * Second);
        show.Edit(Title("it_2", "md_new"));
        show.Play(Played.Length - 3 * Second);
        Assert.Equal(["md_old"], show.Media.Opened);
        show.Play(2 * Played.Length - Second);
        Assert.Equal(loops ? ["md_old"] : ["md_old", "md_new"], show.Media.Opened);
        Assert.Equal(loops ? "it_1" : "it_2", show.Lane.ItemId);
    }

    /// <summary>A title opened ahead of its step and passed over is closed while the show goes on, as the one that was on the air is; the one that
    /// plays is closed with the show, and each is closed once.</summary>
    [Fact]
    public void ATitleOpenedAheadAndPassedOverIsClosed()
    {
        var show = new Played(repeats: false, Title("it_1", "md_old"), Title("it_2", "md_new"), Title("it_3", "md_last") with { End = EndAction.Hold });
        using (show)
        {
            show.Play(Played.Length - Second);
            Assert.Equal(["md_old", "md_new"], show.Media.Opened);
            Assert.Empty(show.Media.Closed);
            show.Go(2);
            show.Play(3 * Played.Length);
            Assert.Equal("it_3", show.Lane.ItemId);
            Assert.Equal(["md_new", "md_old"], show.Media.Closed.Order(StringComparer.Ordinal));
        }
        Assert.Equal(["md_old", "md_new", "md_last"], show.Media.Opened);
        Assert.Equal(show.Media.Opened.Order(StringComparer.Ordinal), show.Media.Closed.Order(StringComparer.Ordinal));
    }

    /// <summary>A title that is not to come round again after all plays its last pass with no frame missing, and holds its last picture at
    /// the end, though its decoder has the first of another pass.</summary>
    [FfmpegFact]
    public Task ATitleThatNoLongerRepeatsHoldsItsLastPicture() => HoldsItsLastPictureAsync(loops: false);

    [FfmpegFact]
    public Task ATitleThatNoLongerLoopsHoldsItsLastPicture() => HoldsItsLastPictureAsync(loops: true);

    private static Task HoldsItsLastPictureAsync(bool loops) => WithAClipAsync((media, worker, sources) =>
    {
        const long Pass = 2_000_000_000, Frame = 40_000_000;
        var title = Title("it_1", "md_1") with { End = loops ? EndAction.Loop : EndAction.Next };
        Project With(PlaylistItem item, bool repeats) => Project.CreateDefault() with
        {
            Media = [new MediaItem("md_1", "Title", MediaKind.Video, "/clip.mp4", "", 0, MediaInfo.Unknown with { DurationNs = Pass }, [])],
            Playlists = [new Playlist("pl_1", "Title", [item], repeats, null)],
        };
        var project = With(title, !loops);
        var lanes = new PlaybackLanes(_ => Pass);
        lanes.Reconcile(project);
        lanes.Follow(project, 0);
        Assert.True(lanes.Go(project.Playlists[0], 0, 0).Ok);
        var shown = new List<long>();
        // Too near its end to make another title ready, the pass on the air is followed by one more.
        for (long at = 0, frame = 1; at < 2 * Pass + 10 * Frame; at += Frame, frame++)
        {
            if (at == 12 * Frame)
            {
                project = With(title with { End = EndAction.Hold }, false);
                lanes.Follow(project, at);
            }
            lanes.Tick(project, at);
            sources.BeginFrame(new EngineSnapshot(new ProjectSnapshot(project, 1, ""), lanes.Snapshot, AirState.Initial), frame);
            sources.Route(SourceRef.Playlist("pl_1"), at);
            using (var lease = sources.Acquire(SourceRef.Playlist("pl_1"), at))
            {
                // The frame the file is opened on, and the one its decoder is first aimed on, show nothing yet. A decoder that goes round
                // numbers its frames on from pass to pass.
                if (frame > 2)
                    shown.Add(lease is null ? -1 : lease.PtsNs / Frame % 50);
            }
            worker.Run();
            var next = at + Frame < 2 * Pass ? (at + Frame) % Pass : Pass - Frame;
            Assert.True(Assert.Single(media.Opened).WaitUntilReady(next, TimeSpan.FromSeconds(20)), $"no frame at {at + Frame}");
        }
        Assert.Equal([.. Enumerable.Range(2, 98).Select(i => i % 50L), .. Enumerable.Repeat(49L, 10)], shown);
    });

    [FfmpegFact]
    public Task ARepeatingClipHasItsNextPassDecodedBeforeThisOneEnds() => WithAClipAsync((media, worker, sources) =>
    {
        const long Pass = 2_000_000_000, Frame = 40_000_000;
        var item = new MediaItem("md_1", "Title", MediaKind.Video, "/clip.mp4", "", 0, MediaInfo.Unknown with { DurationNs = Pass }, []);
        var project = Project.CreateDefault() with { Media = [item], Playlists = [new Playlist("pl_1", "Title", [PlaylistItem.For("it_1", SourceRef.Media("md_1"), "Title")], true, null)] };
        var lanes = new PlaybackLanes(_ => Pass);
        lanes.Reconcile(project);
        Assert.True(lanes.Go(project.Playlists[0], 0, 0).Ok);
        for (long at = 0, frame = 1; at < Pass; at += Frame, frame++)
        {
            lanes.Tick(project, at);
            sources.BeginFrame(new EngineSnapshot(new ProjectSnapshot(project, 1, ""), lanes.Snapshot, AirState.Initial), frame);
            sources.Route(SourceRef.Playlist("pl_1"), at);
            sources.Acquire(SourceRef.Playlist("pl_1"), at)?.Dispose();
            worker.Run();
            Assert.True(Assert.Single(media.Opened).WaitUntilReady(at, TimeSpan.FromSeconds(20)), $"no frame at {at}");
        }
        Assert.True(Assert.Single(media.Opened).WaitUntilReady(0, TimeSpan.FromSeconds(10)), "the next pass is not decoded");
    });

    /// <summary>A clip opened ahead of its step has its file open; stopped before it was ever shown, a show that goes lets go of that file as
    /// of the one on the air, on the workers of its own the sources have in a node.</summary>
    [FfmpegFact]
    public async Task AClipOpenedAheadAndNeverShownIsLetGoOfWithTheShow()
    {
        const long Pass = 2_000_000_000, Frame = 40_000_000;
        var folder = Directory.CreateTempSubdirectory("playmap-repeat-");
        try
        {
            var media = new Clips(await FfmpegFactAttribute.MakeClipAsync(folder.FullName));
            MediaItem Clip(string id) => new(id, id, MediaKind.Video, "/clip.mp4", "", 0, MediaInfo.Unknown with { DurationNs = Pass }, []);
            var project = Project.CreateDefault() with
            {
                Media = [Clip("md_1"), Clip("md_2")],
                Playlists = [new Playlist("pl_1", "Titles", [Title("it_1", "md_1"), Title("it_2", "md_2")], false, null)],
            };
            var lanes = new PlaybackLanes(_ => Pass);
            lanes.Reconcile(project);
            Assert.True(lanes.Go(project.Playlists[0], 0, 0).Ok);
            using (var sources = new EngineSources(media))
            {
                sources.BeginFrame(new EngineSnapshot(new ProjectSnapshot(project, 1, ""), lanes.Snapshot, AirState.Initial), 1);
                sources.Route(SourceRef.Playlist("pl_1"), Frame);
                Assert.Null(sources.Acquire(SourceRef.Playlist("pl_1"), Frame));
                Assert.True(await Eventually.TrueAsync(() => sources.Closing == 0), "the clips were never opened");
                Assert.Equal(["md_1", "md_2"], media.Opened.Select(o => o.Key).Order(StringComparer.Ordinal));
                foreach (var clip in media.Opened)
                    Assert.True(await clip.Opened.WaitAsync(TimeSpan.FromSeconds(20)));
                if (OperatingSystem.IsLinux())
                    Assert.Equal(["clip.mp4", "clip.mp4"], TestFolders.Open(folder));
            }
            Assert.All(media.Opened, clip => Assert.True(clip.IsDisposed));
        }
        finally
        {
            folder.DeleteClosed();
        }
    }

    /// <summary>Plays a clip on disk through sources whose opens and closes the test runs; when they have gone, every clip they opened is
    /// closed and its file is let go of.</summary>
    private static async Task WithAClipAsync(Action<Clips, Worker, EngineSources> play)
    {
        var folder = Directory.CreateTempSubdirectory("playmap-repeat-");
        try
        {
            var media = new Clips(await FfmpegFactAttribute.MakeClipAsync(folder.FullName));
            using (var worker = new Worker())
            using (var sources = new EngineSources(media, work: worker.Add, closeWait: TimeSpan.Zero))
                play(media, worker, sources);
            Assert.All(media.Opened, clip => Assert.True(clip.IsDisposed));
        }
        finally
        {
            folder.DeleteClosed();
        }
    }

    /// <summary>The worker a test's sources open and close on: the test runs what they handed it, on its own thread. Disposed after the
    /// sources, it runs the closes they left it, so what they opened is closed when it returns.</summary>
    private sealed class Worker : IDisposable
    {
        private readonly Queue<Action> _work = new();

        public void Add(Action work) => _work.Enqueue(work);

        public void Run()
        {
            while (_work.TryDequeue(out var work))
                work();
        }

        public void Dispose() => Run();
    }

    /// <summary>One clip on disk behind every library item.</summary>
    private sealed class Clips(string path) : IMediaBackend
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<FfmpegVideoSource> _opened = new();

        /// <summary>Every source that was opened, in order.</summary>
        public IReadOnlyCollection<FfmpegVideoSource> Opened => _opened;

        public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();

        public IVideoSource? Open(MediaItem item)
        {
            var source = new FfmpegVideoSource(path, null, item.Id);
            _opened.Enqueue(source);
            return source;
        }

        public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

        public string? PathForHash(string contentHash) => null;
    }

    /// <summary>A list played from the top through the lanes and the sources, frame by frame on a clock moved by hand.</summary>
    private sealed class Played : IDisposable
    {
        /// <summary>Every clip's length.</summary>
        public const long Length = 10 * Second;

        private readonly PlaybackLanes _lanes = new(_ => Length);
        private readonly Worker _worker = new();
        private readonly EngineSources _sources;
        private Project _project;
        private long _at;
        private long _frame;

        public Played(bool repeats, params PlaylistItem[] items)
        {
            _sources = new EngineSources(Media, work: _worker.Add, closeWait: TimeSpan.Zero);
            _project = Project.CreateDefault() with { Media = [Clip("md_old"), Clip("md_new"), Clip("md_last")], Playlists = [new Playlist("pl_1", "List", [.. items], repeats, null)] };
            _lanes.Reconcile(_project);
            _lanes.Follow(_project, 0);
            Assert.True(_lanes.Go(_project.Playlists[0], 0, 0).Ok);
        }

        public CountedMedia Media { get; } = new();

        public PlaylistPlayback Lane => _lanes.Lane("pl_1")!;

        public void Edit(params PlaylistItem[] items)
        {
            _project = _project with { Playlists = [_project.Playlists[0] with { Items = [.. items] }] };
            _lanes.Follow(_project, _at);
        }

        /// <summary>Plays on to an instant.</summary>
        public void Play(long to)
        {
            for (; _at < to; _at += Second / 10)
            {
                _lanes.Tick(_project, _at);
                _sources.BeginFrame(new EngineSnapshot(new ProjectSnapshot(_project, 1, ""), _lanes.Snapshot, AirState.Initial), ++_frame);
                _sources.Route(SourceRef.Playlist("pl_1"), _at);
                _sources.Acquire(SourceRef.Playlist("pl_1"), _at)?.Dispose();
                _worker.Run();
            }
        }

        /// <summary>Goes to a title now.</summary>
        public void Go(int index) => Assert.True(_lanes.Go(_project.Playlists[0], index, _at).Ok);

        public void Dispose()
        {
            _sources.Dispose();
            _worker.Dispose();
        }

        private static MediaItem Clip(string id) => new(id, id, MediaKind.Video, "/clips/" + id + ".mp4", "", 0, MediaInfo.Unknown with { DurationNs = Length }, []);
    }

    private sealed class CountedMedia : IMediaBackend
    {
        public List<string> Opened { get; } = [];

        /// <summary>What was closed, by item: once for every time it was opened when nothing is left open.</summary>
        public List<string> Closed { get; } = [];

        /// <summary>The positions its sources' play heads were moved to.</summary>
        public List<long> Prepared { get; } = [];

        public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();

        public IVideoSource? Open(MediaItem item)
        {
            Opened.Add(item.Id);
            return new Dark(item.Id, Prepared, Closed);
        }

        public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

        public string? PathForHash(string contentHash) => null;
    }

    private sealed class Dark(string key, List<long> prepared, List<string> closed) : IVideoSource
    {
        public string Key => key;
        public MediaInfo Info => MediaInfo.Unknown;
        public SourceHealth Health => new(true, "ok", 0, 0, 0, 0, "fake", false);
        public VideoFrameLease? Acquire(long mediaNs) => null;
        public bool IsReadyAt(long mediaNs) => true;

        public void Prepare(long mediaNs, bool playing, double rate) => prepared.Add(mediaNs);

        public void Dispose() => closed.Add(key);
    }
}
