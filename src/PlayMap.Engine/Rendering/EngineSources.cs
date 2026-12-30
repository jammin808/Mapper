using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Threading;
using PlayMap.Engine.Playback;
using PlayMap.Media.Export;
using PlayMap.Media.Sources;
using PlayMap.Render.Engine;

namespace PlayMap.Engine.Rendering;

/// <summary>The renderer's pictures from the engine: library items, the playlists' running items, live
/// inputs, the Stagewatch timer and the scan's raw frames.
///
/// <para>A picture source is opened through the engine's media backend on a worker (opening never runs on the
/// render thread) and kept per consumer: a playlist item has its own decoder (so the next item prerolls while
/// the current one plays, and one clip twice in a row is two decoders), a library item shown directly has one,
/// a live input has one. A playlist's item and media time at a leader instant come from its lane
/// (<see cref="PlaylistPlayback.At"/>, the clip's <c>PositionAt</c>, wrapped for a loop), so the frame is a pure
/// function of the leader's clock; the next item is prepared at its in point
/// <see cref="PrepareAheadNs"/> before its switch, so the switch is gapless; a looping item sets the decoder's
/// loop. A library item shown directly loops on the leader's clock. A decoder no frame has used for
/// <see cref="IdleFrames"/> frames, or whose item left the project, is disposed on a worker.</para>
///
/// <para>A playlist whose next item comes in with a fade or a dip is mixed across the window its lane
/// schedules (<see cref="PlaylistPlayback.MixAt"/>, <see cref="Mix"/>): each side is the item's routed picture,
/// or a ref made here for that one item's frames (the playlist's id and the item's, which no real id can
/// spell); the incoming item is prepared ahead of the window's opening, as a cut's is ahead of the switch.</para>
///
/// <para>A playlist on a generator, a colour, a canvas or another playlist is routed to it (<see cref="Route"/>); an
/// idle playlist is black. Acquire never blocks and answers null while a source opens or has nothing new: the renderer holds
/// the picture it has. Called on the render thread only; nothing here allocates per frame once warm.</para>
///
/// <para>Every open and close handed to a worker is counted until it ends: <see cref="CloseAll"/> hands every source to a worker to
/// close and returns at once, and <see cref="Dispose"/> returns once every source has closed (it holds its file no more), or after
/// <see cref="CloseWait"/> with the words naming the sources still closing. A close may take the renderer's device lock (a decoder on
/// its device): the render thread closes the sources while it holds the lock and waits for them only once it has let go.</para></summary>
internal sealed class EngineSources : ISourceProvider, IDisposable
{
    public const int IdleFrames = 120;
    public const long PrepareAheadNs = 2_000_000_000;

    /// <summary>A source that could not open is opened again after this many frames (a file fetched from a
    /// peer, a camera plugged in).</summary>
    public const int RetryFrames = 300;

    private const int SweepEvery = 30;

    /// <summary>How long <see cref="Dispose"/> waits for the opens and closes on workers to end, by default.</summary>
    public static readonly TimeSpan DefaultCloseWait = TimeSpan.FromSeconds(5);

    /// <summary>How long an export waits for a frame a decoder has not brought.</summary>
    public static readonly TimeSpan FrameWait = TimeSpan.FromSeconds(10);

    private static long s_epochs;

    /// <summary>What a decoder is for: a playlist item's picture (one for each picture while an item goes from one to another), a
    /// library item shown directly, or a live input.</summary>
    private readonly record struct SlotKey(string Id, string MediaId);

    private sealed class Slot
    {
        /// <summary>The item as last seen; a newer record that differs only in its versions or use replaces it once (wp2-optimise).</summary>
        public required MediaItem Item { get; set; }
        public required long Epoch { get; init; }
        public required long OpenedFrame { get; init; }
        public IVideoSource? Source;
        public string? Problem;
        public int Retired;
        public long LastUsed;
        public long PreparedSeq = long.MinValue;
        public (bool On, long In, long Out) Loop;
        public bool LoopSet;
        /// <summary>When the clip's pictures begin, read for an export alone, once a picture's own length does not say what follows it.</summary>
        public long[]? Times;
    }

    private readonly IMediaBackend? _media;
    private readonly ScanFrames? _scan;
    private readonly TimerView? _timer;
    private readonly RemappedLeasePool _leases = new();
    private readonly Dictionary<SlotKey, Slot> _itemSlots = [];
    private readonly Dictionary<SlotKey, Slot> _mediaSlots = [];
    private readonly Dictionary<SlotKey, Slot> _liveSlots = [];
    private readonly Dictionary<string, (CameraRig Rig, MediaItem Item)> _rigItems = new(StringComparer.Ordinal);
    private readonly List<SlotKey> _stale = [];
    private readonly List<string> _staleRefs = [];
    private readonly Dictionary<string, SourceRef> _itemRefs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string PlaylistId, string ItemId)> _itemRefOwners = new(StringComparer.Ordinal);
    private readonly Func<SlotKey, Slot, bool> _itemGone;
    private readonly Func<SlotKey, Slot, bool> _mediaGone;
    private readonly Func<SlotKey, Slot, bool> _liveGone;
    private Project _project = Project.CreateDefault();
    private PlaybackSnapshot _playback = PlaybackSnapshot.Empty;
    private long _frame;
    private bool _air;
    private bool _closed;
    private bool _disposed;

    /// <summary>Where a decoder's open and its dispose run: a worker of the thread pool, never the render thread (a test hands in a
    /// queue it runs itself, so it waits on the open's fact rather than on the pool).</summary>
    private readonly Action<Action> _work;

    /// <summary>The opens and closes handed to <see cref="_work"/> that have not ended, by slot (a slot can have an open and a close).</summary>
    private readonly Lock _busyGate = new();
    private readonly List<Slot> _busy = [];
    private readonly ManualResetEventSlim _settled = new(true);
    private readonly Action<string>? _said;

    /// <summary>Null in a node: a frame is what a decoder has now. Set for an export: the frame asked for, waited for this long.</summary>
    private readonly TimeSpan? _exact;

    /// <param name="closeWait">How long <see cref="Dispose"/> waits for the sources to close (<see cref="DefaultCloseWait"/>).</param>
    /// <param name="said">Hears the words when a close outlives that wait.</param>
    /// <param name="exact">Set for an export alone: opens and closes run at once, and a clip, sequence or picture gives the frame of the
    /// instant asked for, waited for this long, or none and the words in <see cref="Missed"/>.</param>
    public EngineSources(IMediaBackend? media, ScanFrames? scan = null, TimerView? timer = null, Action<Action>? work = null,
        TimeSpan? closeWait = null, Action<string>? said = null, TimeSpan? exact = null)
    {
        _exact = exact;
        _work = work ?? (exact is not null ? static a => a() : static a => ThreadPool.UnsafeQueueUserWorkItem(static w => w(), a, preferLocal: false));
        CloseWait = closeWait ?? DefaultCloseWait;
        _said = said;
        _media = media;
        _scan = scan;
        _timer = timer;
        _itemGone = ItemGone;
        _mediaGone = MediaGone;
        _liveGone = LiveGone;
        // The render thread queues an open under the gate while a worker ends one: a first wait allocates nothing.
        LockWaits.Prepare(_busyGate);
    }

    /// <summary>How long <see cref="Dispose"/> waits for every source to close.</summary>
    public TimeSpan CloseWait { get; }

    /// <summary>Opens and closes handed to a worker that have not ended.</summary>
    public int Closing
    {
        get
        {
            lock (_busyGate)
                return _busy.Count;
        }
    }

    /// <summary>Decoders open now (all consumers).</summary>
    public int OpenSources => _itemSlots.Count + _mediaSlots.Count + _liveSlots.Count;

    /// <summary>The frame's air is drawn (its outputs and sends): live inputs drawn from here until the next frame — previews — are
    /// drawn for preview, not for program (tally).</summary>
    public void EndAir()
    {
        _air = false;
        AirEnds++;
    }

    /// <summary>Frames whose air was marked ended (render thread writes; read by tests and health).</summary>
    public long AirEnds { get; private set; }

    /// <summary>Why a library item could not be opened, or null.</summary>
    public string? Problem(string mediaOrItemId) =>
        (_itemSlots.FirstOrDefault(s => s.Key.Id == mediaOrItemId).Value ?? _mediaSlots.GetValueOrDefault(new(mediaOrItemId, mediaOrItemId))
            ?? _liveSlots.GetValueOrDefault(new(mediaOrItemId, mediaOrItemId)))?.Problem;

    /// <summary>The first picture an exact frame asked for and did not get, in words; null when it got every one. Render thread.</summary>
    public string? Missed { get; private set; }

    /// <summary>Once a frame on the render thread, before the renderer asks for anything.</summary>
    public void BeginFrame(EngineSnapshot snapshot, long frame)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _project = snapshot.Project.Project;
        _playback = snapshot.Playback;
        _frame = frame;
        _air = true;
        Missed = null;
        if (frame % SweepEvery == 0)
        {
            Sweep(_itemSlots, _itemGone);
            Sweep(_mediaSlots, _mediaGone);
            Sweep(_liveSlots, _liveGone);
        }
    }

    public VideoFrameLease? Acquire(SourceRef source, long leaderNs)
    {
        ArgumentNullException.ThrowIfNull(source);
        switch (source.Kind)
        {
            case SourceKind.Media:
                return _project.FindMedia(source.Id) is { } item ? MediaAt(item, leaderNs) : null;
            case SourceKind.Playlist:
                return _itemRefOwners.TryGetValue(source.Id, out var owner)
                    ? ItemOf(owner.PlaylistId, owner.ItemId, leaderNs)
                    : PlaylistAt(source.Id, leaderNs);
            case SourceKind.Live:
                if (_scan is not null && _scan.TryAcquire(source, out var scanFrame))
                    return scanFrame;
                return LiveFor(source.Id) is { } live ? Live(source.Id, live) : null;
            case SourceKind.Timer:
                return _timer?.Acquire();
            default:
                return null;
        }
    }

    public SourceRef? Route(SourceRef source, long leaderNs)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Kind is SourceKind.Media or SourceKind.Live)
            return LossOf(source.Id);
        if (source.Kind != SourceKind.Playlist)
            return null;
        // An item's own frames (a side of a mix) are never routed again, save to what its live input shows on loss.
        if (_itemRefOwners.TryGetValue(source.Id, out var owner))
            return _playback.Playlists.TryGetValue(owner.PlaylistId, out var mixing) && !mixing.IsIdle
                ? string.Equals(mixing.ItemId, owner.ItemId, StringComparison.Ordinal) ? LossOf(mixing.Source)
                : string.Equals(mixing.NextItemId, owner.ItemId, StringComparison.Ordinal) ? LossOf(mixing.NextSource) : null
                : null;
        if (!_playback.Playlists.TryGetValue(source.Id, out var lane) || lane.IsIdle)
            return SourceRef.None;
        PrepareNext(lane, leaderNs);
        var (now, _, _) = lane.At(leaderNs);
        if (LossOf(now) is { } loss)
            return loss;
        // An item that plays another playlist shows that playlist's picture (the renderer refuses a loop).
        return Drawn(now) || now.Kind == SourceKind.Playlist ? now : null;
    }

    private SourceRef? LossOf(SourceRef source) => source.Kind is SourceKind.Media or SourceKind.Live ? LossOf(source.Id) : null;

    /// <summary>What a live input shows instead of its feed while its loss policy holds (black or its fallback; validation keeps a
    /// fallback off live inputs, so this never routes to another), or null. A routed input's consumer slot stays in use, so the
    /// feed is read again the frame the policy lets go. Allocation-free.</summary>
    private SourceRef? LossOf(string id)
    {
        if (!_liveSlots.TryGetValue(new(id, id), out var slot) || Volatile.Read(ref slot.Source) is not VideoIo.LiveHandle handle || handle.LossRoute is not { } route)
            return null;
        slot.LastUsed = _frame;
        return route;
    }

    public SourceMix? Mix(SourceRef source, long leaderNs)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Kind != SourceKind.Playlist || _itemRefOwners.ContainsKey(source.Id) || !_playback.Playlists.TryGetValue(source.Id, out var lane) || lane.IsIdle
            || lane.ItemId is null || lane.NextItemId is null || lane.MixAt(leaderNs) is not { } mix)
            return null;
        PrepareNext(lane, leaderNs);
        return new SourceMix(SideOf(lane.PlaylistId, lane.ItemId, lane.Source), SideOf(lane.PlaylistId, lane.NextItemId, lane.NextSource),
            mix.Kind, mix.Progress)
        {
            FromItem = OnAir(lane, lane.ItemId, lane.Clip, leaderNs),
            ToItem = OnAir(lane, lane.NextItemId, lane.NextClip, leaderNs),
        };
    }

    public ItemOnAir? Item(SourceRef source, long leaderNs)
    {
        ArgumentNullException.ThrowIfNull(source);
        // An item's own frames (a side of a mix) are named by the mix, never again here.
        if (source.Kind != SourceKind.Playlist || _itemRefOwners.ContainsKey(source.Id) || !_playback.Playlists.TryGetValue(source.Id, out var lane)
            || lane.IsIdle)
            return null;
        var (_, clip, itemId) = lane.At(leaderNs);
        return OnAir(lane, itemId, clip, leaderNs);
    }

    /// <summary>An item on the air with the leader instant it started: the instant its in point plays on its clip's anchor (the
    /// same on every node; a seek, a pause or a rate change moves it with the item's own picture), or the frame's own instant while
    /// the item is cued and has not started. One that left its list is as the lane keeps it.</summary>
    private ItemOnAir? OnAir(PlaylistPlayback lane, string? itemId, Core.Playback.ClipTransport clip, long leaderNs)
    {
        if (itemId is null || (_project.FindPlaylist(lane.PlaylistId)?.Items.Find(itemId)
            ?? (string.Equals(itemId, lane.NextItem?.Id, StringComparison.Ordinal) ? lane.NextItem : lane.Item)) is not { } item)
            return null;
        var a = clip.Anchor;
        var start = clip.State == Core.Playback.TransportState.Cued ? leaderNs
            : a.Rate > 0 ? a.LeaderNs - (long)Math.Round((a.MediaNs - clip.InNs) / a.Rate) : a.LeaderNs;
        return new ItemOnAir(item, start);
    }

    /// <summary>A picture the renderer draws itself, not frames from a decoder.</summary>
    private static bool Drawn(SourceRef source) => source.Kind is SourceKind.Generator or SourceKind.Color or SourceKind.Canvas or SourceKind.None;

    /// <summary>One side of a mix: the item's routed picture (another playlist's included), or the ref for its frames
    /// (made once per item).</summary>
    private SourceRef SideOf(string playlistId, string itemId, SourceRef source)
    {
        if (Drawn(source) || source.Kind == SourceKind.Playlist)
            return source;
        if (!_itemRefs.TryGetValue(itemId, out var made) || !_itemRefOwners.TryGetValue(made.Id, out var owner)
            || !string.Equals(owner.PlaylistId, playlistId, StringComparison.Ordinal))
        {
            made = SourceRef.Playlist(playlistId + "/" + itemId);
            _itemRefs[itemId] = made;
            _itemRefOwners[made.Id] = (playlistId, itemId);
        }
        return made;
    }

    /// <summary>The frame one item of a playlist shows at a leader instant, while it is the current or the next.</summary>
    private VideoFrameLease? ItemOf(string playlistId, string itemId, long leaderNs)
    {
        if (!_playback.Playlists.TryGetValue(playlistId, out var lane) || lane.IsIdle)
            return null;
        if (string.Equals(lane.ItemId, itemId, StringComparison.Ordinal))
            return ItemFrame(lane.Source, lane.Clip, itemId, leaderNs, Repeats(lane));
        if (string.Equals(lane.NextItemId, itemId, StringComparison.Ordinal))
            return ItemFrame(lane.NextSource, lane.NextClip, itemId, leaderNs);
        return null;
    }

    // ---- playlists ------------------------------------------------------------------------------------

    private VideoFrameLease? PlaylistAt(string playlistId, long leaderNs)
    {
        if (!_playback.Playlists.TryGetValue(playlistId, out var lane) || lane.IsIdle)
            return null;
        var (source, clip, itemId) = lane.At(leaderNs);
        return itemId is null ? null : ItemFrame(source, clip, itemId, leaderNs, Repeats(lane));
    }

    /// <summary>The item on the air follows itself with the same picture, so its decoder goes round as a looping item's does.</summary>
    private static bool Repeats(PlaylistPlayback lane) =>
        lane.NextItemId is not null && string.Equals(lane.NextItemId, lane.ItemId, StringComparison.Ordinal) && lane.NextSource == lane.Source;

    /// <summary>An item's frame at a leader instant on its own clip, from the item's own decoder.</summary>
    private VideoFrameLease? ItemFrame(SourceRef source, Core.Playback.ClipTransport clip, string itemId, long leaderNs, bool repeats = false)
    {
        if (source.Kind == SourceKind.Live)
            return LiveFor(source.Id) is { } liveItem ? Live(source.Id, liveItem) : null;
        if (source.Kind != SourceKind.Media || _project.FindMedia(source.Id) is not { } item)
            return null;
        if (item.Kind == MediaKind.Stream)
            return Live(item.Id, item);
        var slot = SlotFor(_itemSlots, new(itemId, item.Id), item);
        var src = slot is null ? null : Volatile.Read(ref slot.Source);
        if (slot is null || src is null)
            return Miss(item, slot?.Problem, leaderNs);
        if (slot.PreparedSeq != clip.Seq)
        {
            // A discontinuity (load, seek, pause, play, rate, loop): the decoder's play head and loop move once.
            SetLoop(slot, src, clip.Loop || repeats, clip.InNs, clip.OutNs);
            src.Prepare(clip.PositionAt(leaderNs), clip.State == Core.Playback.TransportState.Playing, Pace(clip));
            slot.PreparedSeq = clip.Seq;
        }
        var at = clip.PositionAt(leaderNs);
        // At the out point a decoder that goes round is at the next pass's first frame, not at the last one of this.
        if (slot.Loop.On && !clip.Loop && !repeats && clip.HasLength)
            at = Math.Min(at, clip.OutNs - 1);
        return _leases.Wrap(_exact is null ? src.Acquire(at) : Exactly(slot, src, at, leaderNs), slot.Epoch);
    }

    /// <summary>A decoder told of a fast clip leaves out frames to keep up; an export's leaves out none.</summary>
    private double Pace(Core.Playback.ClipTransport clip) => _exact is null ? clip.Anchor.Rate : 1;

    /// <summary>Opens and prerolls the item a playlist switches to next, once the instant it first shows (its
    /// transition window's opening, or the switch) is near; it prerolls at its first frame. An item that follows itself with the same
    /// picture has the one decoder, which plays on to the switch.</summary>
    private void PrepareNext(PlaylistPlayback lane, long leaderNs)
    {
        if (lane.NextItemId is null || Repeats(lane) || leaderNs >= lane.SwitchAtLeaderNs || lane.NextShowsAtNs - leaderNs > PrepareAheadNs
            || lane.NextSource.Kind != SourceKind.Media || _project.FindMedia(lane.NextSource.Id) is not { } item || item.Kind == MediaKind.Stream)
            return;
        var slot = SlotFor(_itemSlots, new(lane.NextItemId, item.Id), item);
        var src = slot is null ? null : Volatile.Read(ref slot.Source);
        if (slot is null || src is null || slot.PreparedSeq == lane.NextClip.Seq)
            return;
        var clip = lane.NextClip;
        SetLoop(slot, src, clip.Loop, clip.InNs, clip.OutNs);
        src.Prepare(clip.PositionAt(Math.Max(lane.NextShowsAtNs, leaderNs)), true, Pace(clip));
        slot.PreparedSeq = clip.Seq;
    }

    /// <summary>Sets a decoder's loop when it changes (setting it refills the decoder's queue, so never per seek). One that goes round the
    /// same stretch serves a clip that does not as it is: the clip stops short of its out point.</summary>
    private static void SetLoop(Slot slot, IVideoSource src, bool loop, long inNs, long outNs)
    {
        if (src is not FfmpegVideoSource video || slot.Loop == (loop, inNs, outNs) || (!loop && (!slot.Loop.On || slot.Loop == (true, inNs, outNs))))
            return;
        video.SetLoop(loop, inNs, outNs);
        slot.Loop = (loop, inNs, outNs);
    }

    // ---- library items and live inputs ----------------------------------------------------------------

    /// <summary>A library item shown directly (not through a playlist) loops on the leader's clock: every node
    /// shows the same frame at the same instant without a transport.</summary>
    private VideoFrameLease? MediaAt(MediaItem item, long leaderNs)
    {
        if (item.Kind == MediaKind.Stream)
            return Live(item.Id, item);
        var slot = SlotFor(_mediaSlots, new(item.Id, item.Id), item);
        var src = slot is null ? null : Volatile.Read(ref slot.Source);
        if (slot is null || src is null)
            return Miss(item, slot?.Problem, leaderNs);
        // Its length, which says where in it the instant is, is the file's own once that is open.
        if (_exact is not null && slot.PreparedSeq == long.MinValue)
            Await(slot, src, 0);
        var duration = src.Info.DurationNs > 0 ? src.Info.DurationNs : item.Info.DurationNs;
        if (duration <= 0)
            return _leases.Wrap(_exact is null ? src.Acquire(0) : Exactly(slot, src, 0, leaderNs), slot.Epoch);
        if (!slot.LoopSet && src is FfmpegVideoSource video)
        {
            video.SetLoop(true, 0, 0);
            slot.LoopSet = true;
        }
        var t = ((leaderNs % duration) + duration) % duration;
        if (slot.PreparedSeq == long.MinValue)
        {
            src.Prepare(t, true, 1);
            slot.PreparedSeq = 0;
        }
        return _leases.Wrap(_exact is null ? src.Acquire(t) : Exactly(slot, src, t, leaderNs), slot.Epoch);
    }

    // ---- an export's frames -----------------------------------------------------------------------------

    /// <summary>The frame whose own time holds <paramref name="at"/>, or none and why in <see cref="Missed"/>: never the one before it.
    /// Past a clip's end its last frame stands.</summary>
    private VideoFrameLease? Exactly(Slot slot, IVideoSource src, long at, long leaderNs)
    {
        Await(slot, src, at);
        var lease = src.Acquire(at);
        if (lease is not null && Clip(src) is not null)
        {
            // A picture may say it lasts into the next: which is the newest at the instant is known once the one after it is here.
            var ends = lease.PtsNs + lease.DurationNs;
            lease.Dispose();
            SpinWait.SpinUntil(() => src.IsReadyAt(ends) || Failed(slot), _exact!.Value);
            lease = src.Acquire(at);
        }
        if (lease is not null && (src is ImageSource || Holds(lease, slot, src, at)))
            return lease;
        lease?.Dispose();
        return Miss(slot.Item, src.Health is { Ready: false } health ? health.Status : null, leaderNs);
    }

    private void Await(Slot slot, IVideoSource src, long at)
    {
        src.Prepare(at, true, 1);
        SpinWait.SpinUntil(() => src.IsReadyAt(at) || Failed(slot), _exact!.Value);
    }

    private static string? Clip(IVideoSource src) => src switch
    {
        FfmpegVideoSource video => video.Path,
        PlayMap.Media.Hap.HapVideoSource hap => hap.Path,
        _ => null,
    };

    private static bool Holds(VideoFrameLease lease, Slot slot, IVideoSource src, long at)
    {
        var duration = src.Info.DurationNs;
        var loops = slot.LoopSet || slot.Loop.On;
        if (!loops && duration > 0 && at >= duration)
            return true;
        var since = at - lease.PtsNs;
        // A decoder that goes round counts its frames' times on through every pass.
        var pass = loops ? (slot.Loop.Out > 0 ? slot.Loop.Out : duration) - slot.Loop.In : 0;
        if (pass > 0)
            since = ((since % pass) + pass) % pass;
        // A sequence's picture that lasts longer stands in for one before it that could not be read.
        if (since >= 0 && since < lease.DurationNs)
            return !(src is ImageSequenceSource pictures && lease.DurationNs > 3 * pictures.Rate.FrameDurationNs / 2);
        if (Clip(src) is not { } path)
            return false;
        // Past its own length a clip's picture stands only while the file has none newer: with one, that one was lost.
        slot.Times ??= PictureTimes.Of(path);
        var file = pass > 0 ? slot.Loop.In + ((at - slot.Loop.In) % pass + pass) % pass : at;
        var newest = Array.BinarySearch(slot.Times, file);
        if (newest < 0)
            newest = ~newest - 1;
        // What a file keeps beside a picture and never shows (VP8's hidden frames) is given the picture's time and a tick.
        return newest >= 0 && Math.Abs(file - since - slot.Times[newest]) <= 2_000_000;
    }

    private VideoFrameLease? Miss(MediaItem item, string? why, long leaderNs)
    {
        if (_exact is not null && item.Kind is (MediaKind.Video or MediaKind.Image or MediaKind.ImageSequence))
            Missed ??= string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{item.Name} had no frame at {leaderNs / 1e9:0.000} s{(why is null ? "" : $" ({why})")}");
        return null;
    }

    /// <summary>A live input's item: a stream in the library, or a camera rig whose source is a device or a
    /// stream (made into an item once per rig instance).</summary>
    private MediaItem? LiveFor(string id)
    {
        if (_project.FindMedia(id) is { Kind: MediaKind.Stream } item)
            return item;
        if (_project.Stage.Cameras.Find(id) is not { SourceKind: CameraSourceKind.Device or CameraSourceKind.Stream } rig || rig.Source.Length == 0)
            return null;
        if (_rigItems.TryGetValue(id, out var known) && ReferenceEquals(known.Rig, rig))
            return known.Item;
        var made = new MediaItem(rig.Id, rig.Name, MediaKind.Stream, rig.Source, "", 0, MediaInfo.Unknown, []);
        _rigItems[id] = (rig, made);
        return made;
    }

    private VideoFrameLease? Live(string id, MediaItem item)
    {
        var slot = SlotFor(_liveSlots, new(id, id), item);
        var src = slot is null ? null : Volatile.Read(ref slot.Source);
        if (src is VideoIo.LiveHandle handle)
            handle.ForAir = _air;
        // A live source has only now: its newest frame, whatever the time asked.
        return slot is null || src is null ? null : _leases.Wrap(src.Acquire(0), slot.Epoch);
    }

    // ---- decoders -------------------------------------------------------------------------------------

    private Slot? SlotFor(Dictionary<SlotKey, Slot> slots, SlotKey key, MediaItem item)
    {
        if (slots.TryGetValue(key, out var slot))
        {
            // A new version or a change of use (wp2-optimise) is for the item's next open: an open decoder keeps what it opened. The
            // slot then holds the newer record, so the next frame matches it by reference.
            if (!ReferenceEquals(slot.Item, item) && slot.Item != item && slot.Item with { Versions = item.Versions, Use = item.Use } == item)
                slot.Item = item;
            if (ReferenceEquals(slot.Item, item) || slot.Item == item)
            {
                slot.LastUsed = _frame;
                return slot;
            }
            // The item changed under the same key (a relinked file): a fresh decoder for it.
            Retire(slot);
            slots.Remove(key);
        }
        if (_media is null || _closed)
            return null;
        slot = new Slot { Item = item, Epoch = Interlocked.Increment(ref s_epochs), LastUsed = _frame, OpenedFrame = _frame };
        slots[key] = slot;
        QueueOpen(_media, slot);
        return slot;
    }

    // The open's closure is made here, not in the caller: a lambda that captures this has its closure made at its method's entry
    // in an optimised build, and the caller runs every frame.
    private void QueueOpen(IMediaBackend media, Slot slot)
    {
        Begin(slot);
        _work(() =>
        {
            try
            {
                Open(media, slot);
            }
            finally
            {
                End(slot);
            }
        });
    }

    private void Begin(Slot slot)
    {
        lock (_busyGate)
        {
            _busy.Add(slot);
            _settled.Reset();
        }
    }

    private void End(Slot slot)
    {
        lock (_busyGate)
        {
            _busy.Remove(slot);
            if (_busy.Count == 0)
                _settled.Set();
        }
    }

    private void Open(IMediaBackend media, Slot slot)
    {
        try
        {
            var source = media.Open(slot.Item);
            if (source is null)
            {
                slot.Problem = $"{slot.Item.Name} has no picture source on this node";
                return;
            }
            Volatile.Write(ref slot.Source, source);
            // Retired while it opened: nobody will ask for it, so it goes at once.
            if (Volatile.Read(ref slot.Retired) != 0)
                DisposeSource(slot);
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            slot.Problem = $"{slot.Item.Name}: {ex.Message}";
        }
    }

    private void Retire(Slot slot)
    {
        Volatile.Write(ref slot.Retired, 1);
        DisposeSource(slot);
    }

    /// <summary>A decoder is disposed on a worker: stopping its thread may wait on a read.</summary>
    private void DisposeSource(Slot slot)
    {
        if (Interlocked.Exchange(ref slot.Source, null) is not { } source)
            return;
        Begin(slot);
        _work(() =>
        {
            try
            {
                source.Dispose();
            }
            finally
            {
                End(slot);
            }
        });
    }

    /// <summary>True when the source could not open (the backend refused it, or it opened and gave up).</summary>
    private static bool Failed(Slot slot)
    {
        if (slot.Problem is not null)
            return true;
        var opened = Volatile.Read(ref slot.Source) switch
        {
            FfmpegVideoSource v => v.Opened,
            ImageSource i => i.Opened,
            ImageSequenceSource q => q.Opened,
            CaptureSource c => c.Opened,
            _ => null,
        };
        if (opened is not { IsCompleted: true })
            return false;
#pragma warning disable VSTHRD002 // The task has completed (checked above): Result reads it, it never waits.
        return !opened.IsCompletedSuccessfully || !opened.Result;
#pragma warning restore VSTHRD002
    }

    private bool ItemGone(SlotKey key, Slot slot) => _project.FindMedia(slot.Item.Id) is null || !HasItem(key.Id);

    private bool MediaGone(SlotKey key, Slot slot) => _project.FindMedia(key.Id) is null;

    private bool LiveGone(SlotKey key, Slot slot) => _project.FindMedia(key.Id) is null && _project.Stage.Cameras.Find(key.Id) is null;

    /// <summary>An item is in a list, or a playlist still plays it or has it next.</summary>
    private bool HasItem(string itemId)
    {
        foreach (var (_, lane) in _playback.Playlists)
            if (string.Equals(lane.ItemId, itemId, StringComparison.Ordinal) || string.Equals(lane.NextItemId, itemId, StringComparison.Ordinal))
                return true;
        foreach (var list in _project.Playlists)
            foreach (var it in list.Items)
                if (string.Equals(it.Id, itemId, StringComparison.Ordinal))
                    return true;
        return false;
    }

    private void Sweep(Dictionary<SlotKey, Slot> slots, Func<SlotKey, Slot, bool> gone)
    {
        if (ReferenceEquals(slots, _itemSlots))
            SweepItemRefs();
        foreach (var (key, slot) in slots)
            if (_frame - slot.LastUsed > IdleFrames || gone(key, slot) || (Failed(slot) && _frame - slot.OpenedFrame > RetryFrames))
                _stale.Add(key);
        foreach (var key in _stale)
        {
            Retire(slots[key]);
            slots.Remove(key);
        }
        _stale.Clear();
    }

    /// <summary>Forgets the refs made for items that are gone.</summary>
    private void SweepItemRefs()
    {
        foreach (var (itemId, made) in _itemRefs)
            if (!HasItem(itemId))
            {
                _staleRefs.Add(itemId);
                _itemRefOwners.Remove(made.Id);
            }
        foreach (var itemId in _staleRefs)
            _itemRefs.Remove(itemId);
        _staleRefs.Clear();
    }

    /// <summary>Hands every source to a worker to close and returns at once; nothing opens after it. Render thread.</summary>
    public void CloseAll()
    {
        if (_closed)
            return;
        _closed = true;
        foreach (var slots in new[] { _itemSlots, _mediaSlots, _liveSlots })
        {
            foreach (var slot in slots.Values)
                Retire(slot);
            slots.Clear();
        }
    }

    /// <summary>Closes every source (<see cref="CloseAll"/>) and returns once each has closed — an open still running closes what it
    /// opened first — or after <see cref="CloseWait"/>, saying which are still closing. Called with no lock a close takes.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CloseAll();
        if (_settled.Wait(CloseWait))
        {
            _settled.Dispose();
            return;
        }
        string names;
        lock (_busyGate)
            names = string.Join(", ", _busy.Select(s => s.Item.Name).Distinct(StringComparer.Ordinal));
        // Still closing on a worker, which sets the event later: it is left to the collector, never disposed under the worker.
        _said?.Invoke(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"render: {names} did not close within {CloseWait.TotalSeconds:0.#} s of the stop — the file stays open until it does"));
    }
}
