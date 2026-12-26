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

    /// <summary>A one-title list that repeats has one decoder: its source changed, it plays on what it loaded through three passes and
    /// opens nothing beside it; loaded again, it plays the new one.</summary>
    [Fact]
    public void ARepeatingTitleKeepsItsOneDecoderUntilItIsLoadedAgain()
    {
        const long Pass = 10_000_000_000;
        static MediaItem Clip(string id) => new(id, id, MediaKind.Video, "/clips/" + id + ".mp4", "", 0, MediaInfo.Unknown with { DurationNs = Pass }, []);
        var item = PlaylistItem.For("it_1", SourceRef.Media("md_old"), "Title");
        Project With(PlaylistItem i) => Project.CreateDefault() with { Media = [Clip("md_old"), Clip("md_new")], Playlists = [new Playlist("pl_1", "Title", [i], true, null)] };
        var project = With(item);
        var media = new CountedMedia();
        var opens = new Queue<Action>();
        using var sources = new EngineSources(media, work: opens.Enqueue, closeWait: TimeSpan.Zero);
        var lanes = new PlaybackLanes(_ => Pass);
        lanes.Reconcile(project);
        Assert.True(lanes.Go(project.Playlists[0], 0, 0).Ok);
        long frame = 0;
        void Play(long from, long to)
        {
            for (var at = from; at < to; at += 500_000_000)
            {
                lanes.Tick(project, at);
                sources.BeginFrame(new EngineSnapshot(new ProjectSnapshot(project, 1, ""), lanes.Snapshot, AirState.Initial), ++frame);
                sources.Route(SourceRef.Playlist("pl_1"), at);
                sources.Acquire(SourceRef.Playlist("pl_1"), at)?.Dispose();
                while (opens.TryDequeue(out var open))
                    open();
            }
        }

        Play(0, Pass / 2);
        project = With(item with { Source = SourceRef.Media("md_new") });
        lanes.Reconcile(project);
        lanes.Follow(project, Pass / 2);
        Play(Pass / 2, Pass * 3);
        Assert.Equal(["md_old"], media.Opened);
        // The decoder is moved once as it opens (where the show stands then) and once as each pass after begins, and plays on to the end of
        // each: nothing is made ready on it meanwhile.
        Assert.Equal(3, media.Prepared.Count);
        Assert.Equal([0L, 0], media.Prepared.Skip(1));
        Assert.Equal(SourceRef.Media("md_old"), lanes.Lane("pl_1")!.Source);

        Assert.True(lanes.Go(project.Playlists[0], 0, Pass * 3).Ok);
        Play(Pass * 3, Pass * 4);
        Assert.Equal(["md_old", "md_new"], media.Opened);
    }

    [FfmpegFact]
    public async Task ARepeatingClipHasItsNextPassDecodedBeforeThisOneEnds()
    {
        const long Pass = 2_000_000_000, Frame = 40_000_000;
        var folder = Directory.CreateTempSubdirectory("playmap-repeat-");
        try
        {
            var media = new Clips(await FfmpegFactAttribute.MakeClipAsync(folder.FullName));
            var item = new MediaItem("md_1", "Title", MediaKind.Video, "/clip.mp4", "", 0, MediaInfo.Unknown with { DurationNs = Pass }, []);
            var project = Project.CreateDefault() with { Media = [item], Playlists = [new Playlist("pl_1", "Title", [PlaylistItem.For("it_1", SourceRef.Media("md_1"), "Title")], true, null)] };
            var opens = new Queue<Action>();
            using var sources = new EngineSources(media, work: opens.Enqueue, closeWait: TimeSpan.Zero);
            var lanes = new PlaybackLanes(_ => Pass);
            lanes.Reconcile(project);
            Assert.True(lanes.Go(project.Playlists[0], 0, 0).Ok);
            for (long at = 0, frame = 1; at < Pass; at += Frame, frame++)
            {
                lanes.Tick(project, at);
                sources.BeginFrame(new EngineSnapshot(new ProjectSnapshot(project, 1, ""), lanes.Snapshot, AirState.Initial), frame);
                sources.Route(SourceRef.Playlist("pl_1"), at);
                sources.Acquire(SourceRef.Playlist("pl_1"), at)?.Dispose();
                while (opens.TryDequeue(out var open))
                    open();
                Assert.True(media.Opened!.WaitUntilReady(at, TimeSpan.FromSeconds(20)), $"no frame at {at}");
            }
            Assert.True(media.Opened!.WaitUntilReady(0, TimeSpan.FromSeconds(10)), "the next pass is not decoded");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>One clip on disk behind every library item.</summary>
    private sealed class Clips(string path) : IMediaBackend
    {
        public FfmpegVideoSource? Opened { get; private set; }

        public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();

        public IVideoSource? Open(MediaItem item) => Opened = new FfmpegVideoSource(path, null, item.Id);

        public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

        public string? PathForHash(string contentHash) => null;
    }

    private sealed class CountedMedia : IMediaBackend
    {
        public List<string> Opened { get; } = [];

        /// <summary>The positions its sources' play heads were moved to.</summary>
        public List<long> Prepared { get; } = [];

        public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();

        public IVideoSource? Open(MediaItem item)
        {
            Opened.Add(item.Id);
            return new Dark(item.Id, Prepared);
        }

        public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

        public string? PathForHash(string contentHash) => null;
    }

    private sealed class Dark(string key, List<long> prepared) : IVideoSource
    {
        public string Key => key;
        public MediaInfo Info => MediaInfo.Unknown;
        public SourceHealth Health => new(true, "ok", 0, 0, 0, 0, "fake", false);
        public VideoFrameLease? Acquire(long mediaNs) => null;
        public bool IsReadyAt(long mediaNs) => true;

        public void Prepare(long mediaNs, bool playing, double rate) => prepared.Add(mediaNs);

        public void Dispose()
        {
            // It holds nothing.
        }
    }
}
