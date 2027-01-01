using System.Collections.Immutable;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Engine.Rendering;

namespace PlayMap.Engine.Playback;

/// <summary>What the render thread needs to show one playlist at any instant, without asking anyone: the
/// current item and its transport, and — when the current item will end into another — the next item with
/// the leader instant it takes over, already anchored. The switch therefore lands on the exact frame on every
/// node, whatever the control lane is doing at that moment. When the next item comes in with a fade or a dip,
/// <see cref="MixStartNs"/> opens its window before the switch (<see cref="Transitions"/>): the next item is
/// anchored to start inside it, so both pictures are known for every instant of the window.</summary>
public sealed record PlaylistPlayback(
    string PlaylistId,
    int Index,
    string? ItemId,
    SourceRef Source,
    ClipTransport Clip,
    /// <summary>The leader instant the next item takes over (long.MaxValue = none scheduled).</summary>
    long SwitchAtLeaderNs,
    int NextIndex,
    string? NextItemId,
    SourceRef NextSource,
    ClipTransport NextClip,
    TransitionKind Transition,
    long TransitionNs,
    double Volume,
    /// <summary>How the next item comes in over the current one (a cut when none is scheduled).</summary>
    TransitionKind NextTransition = TransitionKind.Cut,
    /// <summary>The leader instant the next item's transition window opens (long.MaxValue = a cut at the switch).</summary>
    long MixStartNs = long.MaxValue,
    /// <summary>A GO chose the next item and its instant, not the list's order: an edit of the list leaves both.</summary>
    bool NextByGo = false)
{
    /// <summary>The current item as its list last had it: once it has left the list, what its end was to do is read here.</summary>
    public PlaylistItem? Item { get; init; }

    /// <summary>The next item as the list it comes from has it (the live list, or the one a waiting commit makes).</summary>
    public PlaylistItem? NextItem { get; init; }

    /// <summary>The item to show at a leader instant: the current one, or the next once its switch came.</summary>
    public (SourceRef Source, ClipTransport Clip, string? ItemId) At(long leaderNs) =>
        leaderNs >= SwitchAtLeaderNs && NextItemId is not null ? (NextSource, NextClip, NextItemId) : (Source, Clip, ItemId);

    /// <summary>The transition a leader instant falls in — the current item going out, the next coming in —
    /// with how far through its window it is (0..1), or null when one picture shows.</summary>
    public (TransitionKind Kind, double Progress)? MixAt(long leaderNs)
    {
        if (NextItemId is null || NextTransition == TransitionKind.Cut || leaderNs < MixStartNs || leaderNs >= SwitchAtLeaderNs
            || SwitchAtLeaderNs <= MixStartNs)
            return null;
        return (NextTransition, (double)(leaderNs - MixStartNs) / (SwitchAtLeaderNs - MixStartNs));
    }

    /// <summary>The leader instant the next item first shows: its window's opening, or the switch for a cut.</summary>
    public long NextShowsAtNs => Math.Min(MixStartNs, SwitchAtLeaderNs);

    public bool IsIdle => Index < 0;
}

/// <summary>Every playlist's playback, published as one immutable value for the render thread and STATE.</summary>
public sealed record PlaybackSnapshot(ImmutableDictionary<string, PlaylistPlayback> Playlists, string? FocusedId, long Revision)
{
    public static readonly PlaybackSnapshot Empty = new(ImmutableDictionary<string, PlaylistPlayback>.Empty.WithComparers(StringComparer.Ordinal), null, 0);

    public PlaylistPlayback? Focused => FocusedId is not null && Playlists.TryGetValue(FocusedId, out var p) ? p : null;
}

/// <summary>The playlists' transports. Single writer: the engine's control lane calls every method; readers
/// take <see cref="Snapshot"/>. Every verb answers what it did or why it did nothing, in Patterns' words.</summary>
public sealed class PlaybackLanes
{
    private readonly Func<string, long> _mediaDurationNs;
    private readonly Dictionary<string, PlaylistPlayback> _lanes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _guards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Playlist> _followed = new(StringComparer.Ordinal);

    /// <summary>The items that left each list of this show, the last <see cref="MaxLeft"/> of them, by id.</summary>
    private readonly Dictionary<string, Queue<string>> _left = new(StringComparer.Ordinal);
    private const int MaxLeft = 256;
    private string? _showId;
    private ImmutableArray<MediaItem> _measured = [];
    private Playlist? _coming;
    private string? _focused;
    private long _revision;
    private volatile PlaybackSnapshot _snapshot = PlaybackSnapshot.Empty;

    /// <param name="mediaDurationNs">The probed length of a source's media (0 = unknown or not media).</param>
    public PlaybackLanes(Func<string, long> mediaDurationNs)
    {
        _mediaDurationNs = mediaDurationNs;
    }

    public PlaybackSnapshot Snapshot => _snapshot;

    public string? FocusedId => _focused;

    public event Action<PlaybackSnapshot>? Changed;

    /// <summary>Keeps the lanes in step with the project: a removed playlist's lane goes; a new one is idle;
    /// the focus falls to the first playlist when its own goes.</summary>
    public void Reconcile(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var changed = false;
        foreach (var id in _lanes.Keys.ToList())
        {
            if (project.FindPlaylist(id) is null)
            {
                _lanes.Remove(id);
                _guards.Remove(id);
                _followed.Remove(id);
                _left.Remove(id);
                changed = true;
            }
        }
        foreach (var list in project.Playlists)
        {
            if (!_lanes.ContainsKey(list.Id))
            {
                _lanes[list.Id] = Idle(list.Id);
                changed = true;
            }
        }
        if (_focused is null || !_lanes.ContainsKey(_focused))
        {
            var first = project.Playlists.Length > 0 ? project.Playlists[0].Id : null;
            if (!string.Equals(first, _focused, StringComparison.Ordinal))
            {
                _focused = first;
                changed = true;
            }
        }
        if (changed)
            Publish();
    }

    /// <summary>Every playing playlist whose list changed takes what comes next from the list as it is now: the item, its source, its
    /// in and out points and its transition. The item on the air stays as it was loaded but for its volume, which is the live list's at
    /// once; what its end does follows the list. Left alone: a next item that shows within <see cref="EngineSources.PrepareAheadNs"/> (its
    /// decoder is open or its window has begun), which item a GO chose and when, and the transport of a lane a chase drives. A list is
    /// looked at when its record changed, and every list when the library did (a clip's length can be known after the clip was put in a
    /// list); nothing is published when the lanes stay as they are.</summary>
    public void Follow(Project project, long nowLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(project);
        var changed = false;
        var library = project.Media != _measured;
        _measured = project.Media;
        var another = !string.Equals(_showId, project.Id, StringComparison.Ordinal);
        _showId = project.Id;
        if (another)
            _left.Clear();
        foreach (var list in project.Playlists)
        {
            var was = _followed.GetValueOrDefault(list.Id);
            if (!library && ReferenceEquals(was, list))
                continue;
            _followed[list.Id] = list;
            if (was is not null && !another)
                NoteLeft(was, list);
            changed |= Refresh(list, nowLeaderNs, withdrawn: false, was);
        }
        if (changed)
            Publish();
    }

    private void NoteLeft(Playlist was, Playlist list)
    {
        if (was.Items == list.Items)
            return;
        var here = list.Items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var item in was.Items)
        {
            if (here.Contains(item.Id))
                continue;
            if (!_left.TryGetValue(list.Id, out var left))
                _left[list.Id] = left = new Queue<string>();
            if (left.Contains(item.Id))
                continue;
            if (left.Count == MaxLeft)
                left.Dequeue();
            left.Enqueue(item.Id);
        }
    }

    /// <summary>The place here of the item another node names, at <paramref name="index"/> in its own list: the item of that id, else, in
    /// a list that never had that id (made apart, or the title added on each node), the one in the same place, and then that one for as
    /// long as it is on the air, wherever an edit on either node puts it. Negative for an item that is not in this list: one that left it,
    /// or that only the list a waiting commit makes has, is no other item's place.</summary>
    /// <param name="byPlace">The item was found by its place alone: it is another record than the one named.</param>
    public int PlaceOf(Playlist list, string? itemId, int index, out bool byPlace)
    {
        ArgumentNullException.ThrowIfNull(list);
        byPlace = false;
        if (list.Items.IndexOfId(itemId) is var named and >= 0)
            return named;
        var lane = Lane(list.Id);
        if (itemId is null || lane is not null && (lane.ItemId == itemId || lane.NextItemId == itemId)
            || (_left.TryGetValue(list.Id, out var left) && left.Contains(itemId)))
            return -1;
        byPlace = true;
        return lane is not null && Plays(lane, itemId) ? list.Items.IndexOfId(lane.ItemId) : index;
    }

    /// <summary>Whether a lane's current item is the one an id names: its own, or the one another node named when this lane took its
    /// transport (the clip's <see cref="ClipTransport.Key"/>).</summary>
    private static bool Plays(PlaylistPlayback lane, string id) =>
        string.Equals(lane.ItemId, id, StringComparison.Ordinal) || string.Equals(lane.Clip.Key, id, StringComparison.Ordinal);

    /// <summary>The list a waiting commit makes of one playlist at its next step (null: none waits): the item that comes next is
    /// taken from it, so the step the commit names shows the committed item. A commit that no longer lands gives the live list's next
    /// back, however near the step is.</summary>
    public void ComesNext(Playlist? coming, Project project, long nowLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (ReferenceEquals(coming, _coming))
            return;
        var was = _coming;
        _coming = coming;
        var changed = false;
        if (was is not null && was.Id != coming?.Id && project.FindPlaylist(was.Id) is { } back)
            changed = Refresh(back, nowLeaderNs, withdrawn: true);
        if (coming is not null && project.FindPlaylist(coming.Id) is { } list)
            changed |= Refresh(list, nowLeaderNs, withdrawn: false);
        if (changed)
            Publish();
    }

    /// <summary>The commit <see cref="ComesNext"/> named landed: the lanes already play it.</summary>
    public void Landed() => _coming = null;

    /// <summary>The list a waiting commit makes of a playlist at its next step, or null.</summary>
    public Playlist? Coming(string playlistId) => _coming is { } coming && string.Equals(coming.Id, playlistId, StringComparison.Ordinal) ? coming : null;

    /// <summary>Whether a commit that makes <paramref name="coming"/> of a list changes what the list plays next, and that item is
    /// already being made ready, so the change can no longer be brought at the step.</summary>
    public bool TooLateFor(Playlist list, Playlist coming, long nowLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(coming);
        if (Lane(list.Id) is not { NextItemId: { } next } lane || lane.NextShowsAtNs - nowLeaderNs > EngineSources.PrepareAheadNs)
            return false;
        if (coming.Items.Find(next) != list.Items.Find(next))
            return true;
        return !lane.NextByGo && AfterIn(coming, list, lane) is var there and >= 0 && After(list, lane) is var here and >= 0 && coming.Items[there] != list.Items[here];
    }

    private bool Refresh(Playlist list, long nowLeaderNs, bool withdrawn, Playlist? was = null)
    {
        if (Lane(list.Id) is not { IsIdle: false } lane)
            return false;
        if (_guards.ContainsKey(list.Id))
        {
            // The timecode decides what a chased lane shows and when; how loud its items are is the live list's to say there too.
            var volume = list.Items.Find(lane.ItemId)?.Volume ?? lane.Volume;
            var coming = lane.NextItem is { } item && list.Items.Find(item.Id) is { } now ? item with { Volume = now.Volume } : lane.NextItem;
            _lanes[list.Id] = lane with { Volume = volume, NextItem = coming };
            return volume != lane.Volume;
        }
        var from = Coming(list.Id) ?? list;
        var next = Measured(lane);
        var left = false;
        if (from.Items.IndexOfId(lane.NextItemId) is var follows and >= 0)
            next = next with { NextIndex = follows, NextItem = from.Items[follows] };
        else
            left = was is not null && was.Items.IndexOfId(lane.NextItemId) >= 0;
        if (list.Items.IndexOfId(lane.ItemId) is var at and >= 0)
        {
            // The live list's volume, never that of a commit that waits: the room hears an edit when it lands.
            next = next with { Index = at, Item = list.Items[at], Volume = list.Items[at].Volume };
            if (lane.Clip.Loop && !LoopsOn(list.Items[at], lane) && EndsThisPass(next.Clip, nowLeaderNs))
                next = next with { Clip = next.Clip with { Loop = false } };
        }
        else if (was is not null && lane.ItemId is not null)
        {
            next = next with { Index = PlaceIn(list, was, lane) };
            left |= was.Items.IndexOfId(lane.ItemId) >= 0;
        }
        var ready = nowLeaderNs + EngineSources.PrepareAheadNs;
        var leave = withdrawn ? nowLeaderNs : ready;
        if (lane.NextByGo)
        {
            if (lane.NextShowsAtNs > leave)
                next = Retaken(from, next) ?? (withdrawn ? WithoutGo(list, next, nowLeaderNs) : next);
        }
        else if (lane.Clip.State == TransportState.Playing && (lane.NextItemId is null || lane.NextShowsAtNs > leave))
        {
            next = Schedule(list, next, nowLeaderNs, leave, lane.NextItemId is null ? ready : long.MinValue);
        }
        _lanes[list.Id] = next;
        // What an item's record says beside what plays and how loud is the lane's own to keep: no reader is woken for it until the item, on
        // the air or next, leaves the list, and the lane's record is all there is of it.
        return left || next with { Item = lane.Item, NextItem = lane.NextItem } != lane;
    }

    /// <summary>The lane once the GO it waits for is no more: what is on the air goes on in the list's order.</summary>
    private PlaylistPlayback WithoutGo(Playlist list, PlaylistPlayback lane, long nowLeaderNs) =>
        lane.ItemId is null
            ? Idle(list.Id) with { Clip = ClipTransport.Empty with { Seq = lane.Clip.Seq + 1 } }
            : Schedule(list, lane, nowLeaderNs, nowLeaderNs, nowLeaderNs + EngineSources.PrepareAheadNs);

    /// <summary>A clip loaded before its length was known ends where its media does once it is.</summary>
    private PlaylistPlayback Measured(PlaylistPlayback lane) =>
        lane.Clip.OutNs == 0 && lane.Source.Kind == SourceKind.Media && _mediaDurationNs(lane.Source.Id) is > 0 and var length
            ? lane with { Clip = lane.Clip with { OutNs = length } }
            : lane;

    /// <summary>Whether a looping clip's item still asks for another pass of what it loaded; one that names another picture goes on to
    /// itself, loaded again.</summary>
    private static bool LoopsOn(PlaylistItem item, PlaylistPlayback lane) => item.End == EndAction.Loop && item.Source == lane.Source;

    /// <summary>Where the item on the air stood in the list that had it, in a list that does not: at the first item from there on that is
    /// still in it, else after the last one before it.</summary>
    private static int PlaceIn(Playlist list, Playlist was, PlaylistPlayback lane)
    {
        var place = was.Items.IndexOfId(lane.ItemId) is var had and >= 0 ? had + 1 : Math.Min(lane.Index, was.Items.Length);
        for (var i = place; i < was.Items.Length; i++)
            if (list.Items.IndexOfId(was.Items[i].Id) is var follows and >= 0)
                return follows;
        for (var i = place - 1; i >= 0; i--)
            if (list.Items.IndexOfId(was.Items[i].Id) is var before and >= 0)
                return before + 1;
        return lane.Index;
    }

    /// <summary>Whether a looping clip whose item no longer loops can end with the pass it is in: unmeasured, or held or with the time
    /// left to make the next item ready. One nearer its end plays one pass more.</summary>
    private static bool EndsThisPass(ClipTransport clip, long nowLeaderNs) =>
        !clip.HasLength || clip.Anchor.LeaderAt(clip.OutNs) - nowLeaderNs >= EngineSources.PrepareAheadNs;

    private static bool FollowsItself(PlaylistPlayback lane) => string.Equals(lane.NextItemId, lane.ItemId, StringComparison.Ordinal);

    /// <summary>The next item a GO chose, at the instant the GO gave it, loaded as a list has it; null when the list does not have it.</summary>
    private PlaylistPlayback? Retaken(Playlist from, PlaylistPlayback lane)
    {
        var index = from.Items.IndexOfId(lane.NextItemId);
        if (index < 0)
            return null;
        var loaded = Load(from, index, lane.Clip.Seq);
        return lane with
        {
            NextIndex = index,
            NextItem = loaded.Item,
            NextSource = loaded.Source,
            NextClip = loaded.Clip.Play(lane.NextClip.Anchor.LeaderNs).Transport,
        };
    }

    public (bool Ok, string Words) Focus(string playlistId)
    {
        if (!_lanes.ContainsKey(playlistId))
            return (false, $"no playlist {playlistId}");
        if (string.Equals(_focused, playlistId, StringComparison.Ordinal))
            return (false, "already focused");
        _focused = playlistId;
        Publish();
        return (true, "focused");
    }

    public PlaylistPlayback? Lane(string? playlistId) =>
        playlistId is not null && _lanes.TryGetValue(playlistId, out var l) ? l : null;

    /// <summary>Cues an item (held on its first frame) without playing it.</summary>
    public (bool Ok, string Words) Cue(Playlist list, int index, long nowLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (GuardOf(list.Id) is { } guarded)
            return (false, guarded);
        if (index < 0 || index >= list.Items.Length)
            return (false, $"{list.Name} has no item {index + 1}");
        var lane = Lane(list.Id) ?? Idle(list.Id);
        _lanes[list.Id] = Schedule(list, Load(list, index, lane.Clip.Seq), nowLeaderNs);
        Publish();
        return (true, $"{list.Name}: cued {Label(list, index)}");
    }

    /// <summary>Cues an item and plays it at an instant (now or a scheduled start).</summary>
    /// <param name="until">For a start still to come on which a commit lands (<paramref name="list"/> is the committed list): the live
    /// list, whose version of the item is held up to that instant, so nothing of the draft shows before it.</param>
    public (bool Ok, string Words) Go(Playlist list, int index, long atLeaderNs, Playlist? until = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (GuardOf(list.Id) is { } guarded)
            return (false, guarded);
        if (index < 0 || index >= list.Items.Length)
            return (false, list.Items.Length == 0 ? $"{list.Name} is empty" : $"{list.Name} has no item {index + 1}");
        var lane = Lane(list.Id) ?? Idle(list.Id);
        if (ManualMix(list, lane, index, atLeaderNs) is { } mixed)
        {
            _lanes[list.Id] = mixed;
            Publish();
            return (true, $"{list.Name}: {(mixed.NextTransition == TransitionKind.Dip ? "dipping" : "fading")} into {Label(list, index)}");
        }
        var loaded = Load(list, index, lane.Clip.Seq);
        var played = loaded.Clip.Play(atLeaderNs);
        _lanes[list.Id] = HeldUntil(until, list, index, lane, atLeaderNs, clip => clip.Play(atLeaderNs).Transport)
            ?? Schedule(list, loaded with { Clip = played.Transport }, atLeaderNs);
        Publish();
        return (true, $"{list.Name}: playing {Label(list, index)}");
    }

    /// <summary>An item held as the live list has it until the instant a commit lands with its GO, then the same item as committed. An
    /// item only the committed list has leaves what is on the air there until that instant. Null when nothing is to be held.</summary>
    private PlaylistPlayback? HeldUntil(Playlist? live, Playlist committed, int index, PlaylistPlayback on, long atLeaderNs, Func<ClipTransport, ClipTransport> starts)
    {
        if (live is null)
            return null;
        PlaylistPlayback held;
        if (live.Items.IndexOfId(committed.Items[index].Id) is var there and >= 0)
        {
            held = Load(live, there, on.Clip.Seq);
            held = held with { Clip = starts(held.Clip) };
        }
        else
        {
            // Not idle even with nothing on the air: the switch must stand.
            held = on.IsIdle ? on with { Index = index } : on;
        }
        var then = Load(committed, index, held.Clip.Seq);
        return held with
        {
            SwitchAtLeaderNs = atLeaderNs,
            NextIndex = index,
            NextItemId = then.ItemId,
            NextItem = then.Item,
            NextSource = then.Source,
            NextClip = then.Clip.Play(atLeaderNs).Transport,
            NextTransition = TransitionKind.Cut,
            MixStartNs = long.MaxValue,
            NextByGo = true,
        };
    }

    /// <summary>A GO (or NEXT, PREV) into an item that comes in with a fade or a dip keeps the item on the air through the
    /// transition's window: it stays the lane's current item, the incoming one is its next with the switch at the window's end and
    /// the window opening at the GO's instant, so the source provider mixes both sides exactly as between scheduled items. The item
    /// on the air at the GO's instant is the outgoing one (an incoming item already mixing in counts as on the air). Null when the GO
    /// cuts: nothing on the air, the same item again, a cut, or a playlist in a sync group (its followers adopt the leader's item
    /// and anchor, which carries no window, so the group cuts together at the GO).</summary>
    private PlaylistPlayback? ManualMix(Playlist list, PlaylistPlayback lane, int index, long atLeaderNs)
    {
        if (lane.IsIdle || list.SyncGroup is not null)
            return null;
        var outgoing = lane.NextItemId is not null && atLeaderNs >= lane.NextShowsAtNs ? Promote(lane) : lane;
        var incoming = list.Items[index];
        if (outgoing.ItemId is null || outgoing.Source.IsNone || string.Equals(outgoing.ItemId, incoming.Id, StringComparison.Ordinal))
            return null;
        var loaded = Load(list, index, outgoing.Clip.Seq);
        var rate = loaded.Clip.Anchor.Rate > 0 ? loaded.Clip.Anchor.Rate : 1;
        var window = Transitions.WindowNs(incoming.Transition, incoming.TransitionNs, atLeaderNs + incoming.TransitionNs, long.MaxValue,
            loaded.Clip.HasLength ? (long)(loaded.Clip.LengthNs / rate) : 0);
        if (window <= 0)
            return null;
        var switchAt = atLeaderNs + window;
        return outgoing with
        {
            SwitchAtLeaderNs = switchAt,
            NextIndex = index,
            NextItemId = loaded.ItemId,
            NextItem = incoming,
            NextSource = loaded.Source,
            NextClip = loaded.Clip.Play(switchAt - Transitions.IncomingLeadNs(incoming.Transition, window)).Transport,
            NextTransition = incoming.Transition,
            MixStartNs = atLeaderNs,
            NextByGo = true,
        };
    }

    /// <summary>The place in the list of the item on the air at an instant: the incoming one once its transition window opened. -1 for
    /// an item that left the list.</summary>
    public static int OnAirIndex(Playlist list, PlaylistPlayback lane, long leaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(lane);
        return list.Items.IndexOfId(OnAir(lane, leaderNs).ItemId);
    }

    /// <summary>The lane as the item on the air at an instant leaves it.</summary>
    private static PlaylistPlayback OnAir(PlaylistPlayback lane, long leaderNs) =>
        lane.NextItemId is not null && leaderNs >= lane.NextShowsAtNs ? Promote(lane) : lane;

    /// <summary>Where NEXT (1) or PREV (-1) given for an instant goes, in list order (wrapping when the list loops): -1 = nowhere. From
    /// an item that left the list, NEXT goes to the one now in its place.</summary>
    /// <param name="live">The live list, when <paramref name="list"/> is the one a waiting commit makes of it.</param>
    public static int StepTarget(Playlist list, PlaylistPlayback? lane, int step, long atLeaderNs, Playlist? live = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (lane is null || lane.IsIdle)
            return step > 0 ? 0 : -1;
        var on = OnAir(lane, atLeaderNs);
        var here = list.Items.IndexOfId(on.ItemId);
        if (here >= 0)
            return PlaylistCursor.StepIndex(list, here, step);
        var place = live is null || ReferenceEquals(live, list) ? Math.Min(on.Index, list.Items.Length) : PlaceIn(list, live, on);
        return step < 0 ? PlaylistCursor.StepIndex(list, place, step) : InPlaceOf(list, place);
    }

    /// <summary>What a playlist plays after what it shows at an instant: the item scheduled, else the one the list's order gives (the
    /// item itself for one that loops or holds). Null when nothing follows.</summary>
    public static PlaylistItem? NextOf(Playlist list, PlaylistPlayback? lane, long leaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (lane is null || lane.IsIdle)
            return list.Items.Length > 0 ? list.Items[0] : null;
        if (lane.NextItemId is not null)
        {
            if (leaderNs >= lane.SwitchAtLeaderNs)
                lane = Promote(lane);
            else if (!(lane.NextByGo && FollowsItself(lane)))
                return list.Items.Find(lane.NextItemId) ?? lane.NextItem;
        }
        var at = list.Items.IndexOfId(lane.ItemId);
        var next = at >= 0 ? PlaylistCursor.NextIndex(list, at) : lane.Clip.Loop ? -1 : After(list, lane);
        return next >= 0 ? list.Items[next] : null;
    }

    /// <summary>NEXT / PREV: the neighbouring item in list order (<see cref="StepTarget"/>), playing.</summary>
    public (bool Ok, string Words) Step(Playlist list, int step, long atLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (GuardOf(list.Id) is { } guarded)
            return (false, guarded);
        var target = StepTarget(list, Lane(list.Id), step, atLeaderNs);
        if (target < 0)
            return (false, step > 0 ? $"{list.Name} is at its last item" : $"{list.Name} is at its first item");
        return Go(list, target, atLeaderNs);
    }

    /// <summary>A clip verb on a playlist's current item (VIDEO PLAY/PAUSE/STOP/RESTART/SEEK/END/RATE).</summary>
    public (bool Ok, string Words) Transport(Playlist list, Func<ClipTransport, TransportResult> verb, long nowLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(verb);
        if (GuardOf(list.Id) is { } guarded)
            return (false, guarded);
        var lane = Lane(list.Id);
        if (lane is null || lane.IsIdle)
            return (false, $"nothing is loaded in {list.Name} — PLAYLIST GO {list.Id} starts it");
        // A verb that lands once the next item shows acts on the item on the air: the incoming one from its window's opening (a
        // fade or dip a GO started is kept and the verb lands on the GO's item), the next one after a switch.
        lane = Measured(OnAir(lane, nowLeaderNs));
        var r = verb(lane.Clip);
        if (!r.Ok)
            return (false, r.Words);
        _lanes[list.Id] = Schedule(list, lane with { Clip = r.Transport }, nowLeaderNs);
        Publish();
        return (true, r.Words);
    }

    /// <summary>Takes a sync-group leader's transport for an item exactly as sent: the same anchor gives the
    /// same frame for the same leader instant on every node. The follower schedules the next item itself
    /// from the same anchor, so the switch lands on the same frame too. The item shows the picture the leader's does, whatever the list
    /// here has by now.</summary>
    /// <param name="index">The item's place in the list; negative for one that is not in it, which is followed while this lane still has
    /// it on the air or next (the anchor's <see cref="ClipTransport.Key"/> names it).</param>
    /// <param name="shows">The picture the leader shows, when it said one this node has.</param>
    /// <param name="go">The anchor is a GO here: the item is loaded from the list whatever is on the air.</param>
    /// <param name="until">As for <see cref="Go"/>.</param>
    public (bool Ok, string Words) Adopt(Playlist list, int index, ClipTransport clip, long nowLeaderNs, SourceRef? shows = null, bool go = false, Playlist? until = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(clip);
        if (index >= list.Items.Length)
            return (false, $"{list.Name} has no item {index + 1}");
        var lane = Lane(list.Id) ?? Idle(list.Id);
        var on = lane.NextItemId is not null && nowLeaderNs >= lane.SwitchAtLeaderNs ? Promote(lane) : lane;
        if (index < 0)
        {
            if (!Plays(on, clip.Key) && string.Equals(on.NextItemId, clip.Key, StringComparison.Ordinal))
                on = Promote(on);
            if (!Plays(on, clip.Key))
                return (false, $"{list.Name} has no item {clip.Key}");
            on = on with { Source = shows ?? on.Source };
        }
        else if (go || !string.Equals(on.ItemId, list.Items[index].Id, StringComparison.Ordinal) || (shows is not null && shows != on.Source))
        {
            var loaded = Load(list, index, clip.Seq) with { Clip = clip };
            // A GO that lands a commit plays the item as the list it lands has it: the leader's anchor names what it held until then.
            _lanes[list.Id] = HeldUntil(until, list, index, on, clip.Anchor.LeaderNs, _ => clip)
                ?? Schedule(list, go || shows is null ? loaded : loaded with { Source = shows }, nowLeaderNs);
            Publish();
            return (true, $"{list.Name}: following {Label(list, index)}");
        }
        else
        {
            on = on with { Index = index, Item = list.Items[index] };
        }
        if (lane.Clip == clip && lane.Source == on.Source && string.Equals(lane.ItemId, on.ItemId, StringComparison.Ordinal))
            return (false, "already at that anchor");
        // The same anchor under another number leaves what comes next as it is.
        _lanes[list.Id] = on.Clip with { Seq = clip.Seq } == clip && on.NextItemId is not null ? on with { Clip = clip }
            : Schedule(list, on with { Clip = clip }, nowLeaderNs);
        Publish();
        return (true, $"{list.Name}: following {(index < 0 ? on.Item?.Label ?? clip.Key : Label(list, index))}");
    }

    /// <summary>Advances every lane to a leader instant: commits a switch that has come, ends or loops clips.
    /// Called by the control lane every few milliseconds; idempotent.</summary>
    public void Tick(Project project, long nowLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(project);
        var changed = false;
        foreach (var id in _lanes.Keys.ToList())
        {
            var lane = _lanes[id];
            if (lane.IsIdle)
                continue;
            var list = project.FindPlaylist(id);
            if (list is null)
                continue;
            var chased = _guards.ContainsKey(id);
            if (nowLeaderNs >= lane.SwitchAtLeaderNs && lane.NextItemId is not null)
            {
                // A chased lane's next switch is the chase's to schedule (timecode decides what follows).
                lane = Measured(Promote(lane));
                if (!chased)
                    lane = Schedule(list, lane, nowLeaderNs);
                _lanes[id] = lane;
                changed = true;
                continue;
            }
            if (chased)
                continue;
            var ticked = lane.Clip.Tick(nowLeaderNs);
            if (!ReferenceEquals(ticked, lane.Clip))
            {
                // An item that ends while another mixes in over it holds its last frame until the switch.
                if (ticked.State == TransportState.Ended && (list.Items.Find(lane.ItemId) ?? lane.Item) is { End: EndAction.Stop } && lane.NextItemId is null)
                    _lanes[id] = Idle(id) with { Clip = ClipTransport.Empty with { Seq = ticked.Seq + 1 } };
                // A pass that ends once the item no longer loops is followed by its last.
                else if (ticked.Loop && list.Items.Find(lane.ItemId) is { } item && !LoopsOn(item, lane))
                    _lanes[id] = Schedule(list, lane with { Clip = ticked with { Loop = false } }, nowLeaderNs);
                else
                    _lanes[id] = lane with { Clip = ticked };
                changed = true;
            }
        }
        if (changed)
            Publish();
    }

    /// <summary>The words that refuse manual transport on a playlist (a chase drives it), or null.</summary>
    public string? GuardOf(string playlistId) => _guards.GetValueOrDefault(playlistId);

    /// <summary>A chase takes (words) or gives back (null) a playlist's transport: while taken, CUE, GO, NEXT, PREV and the clip verbs
    /// are refused with the words, and only <see cref="Chase"/> moves the lane. Given back, the lane plays on by hand from where it
    /// is: a running clip at its item's own rate, the next item scheduled as usual.</summary>
    public void Guard(Playlist list, string? words, long nowLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (words is not null)
        {
            _guards[list.Id] = words;
            return;
        }
        if (!_guards.Remove(list.Id) || Lane(list.Id) is not { IsIdle: false } lane || lane.ItemId is null)
            return;
        var item = list.Items.IndexOfId(lane.ItemId) is var i and >= 0 ? list.Items[i] : null;
        var clip = lane.Clip;
        if (clip.State == TransportState.Playing && item is not null)
            clip = clip with { Anchor = clip.Anchor.WithRate(item.Rate > 0 ? item.Rate : 1, nowLeaderNs), Seq = clip.Seq + 1 };
        _lanes[list.Id] = Schedule(list, lane with { Clip = clip }, nowLeaderNs);
        Publish();
    }

    /// <summary>A chase's lane exactly as computed: the item at <paramref name="index"/> on <paramref name="clip"/> and, when
    /// <paramref name="nextIndex"/> is one, the next item on <paramref name="nextClip"/> from the leader instant
    /// <paramref name="switchAtLeaderNs"/> (the exact frame its timecode starts). Answers false when the lane already is that.</summary>
    public bool Chase(Playlist list, int index, ClipTransport clip, int nextIndex, ClipTransport nextClip, long switchAtLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(nextClip);
        if (index < 0 || index >= list.Items.Length)
            return false;
        var current = Lane(list.Id);
        var seq = Math.Max(current?.Clip.Seq ?? 0, current?.NextClip.Seq ?? 0);
        var lane = Load(list, index, seq) with { Clip = clip with { Seq = seq + 1 } };
        lane = WithNext(list, lane, nextIndex, nextClip, switchAtLeaderNs, seq + 2);
        if (current is not null && Same(current, lane))
            return false;
        _lanes[list.Id] = lane;
        Publish();
        return true;
    }

    /// <summary>A chase between items: black (nothing current) until the next item takes over at its exact instant.</summary>
    public bool ChaseGap(Playlist list, int nextIndex, ClipTransport nextClip, long switchAtLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(nextClip);
        var current = Lane(list.Id);
        var seq = Math.Max(current?.Clip.Seq ?? 0, current?.NextClip.Seq ?? 0);
        PlaylistPlayback lane;
        if (nextIndex < 0 || nextIndex >= list.Items.Length || switchAtLeaderNs == long.MaxValue)
        {
            lane = Idle(list.Id) with { Clip = ClipTransport.Empty with { Seq = seq + 1 } };
        }
        else
        {
            // Not idle (the next switch must stand), but nothing shows before it: no current item.
            lane = Idle(list.Id) with { Index = nextIndex, Clip = ClipTransport.Empty with { Seq = seq + 1 } };
            lane = WithNext(list, lane, nextIndex, nextClip, switchAtLeaderNs, seq + 2);
        }
        if (current is not null && Same(current, lane))
            return false;
        _lanes[list.Id] = lane;
        Publish();
        return true;
    }

    private PlaylistPlayback WithNext(Playlist list, PlaylistPlayback lane, int nextIndex, ClipTransport nextClip, long switchAtLeaderNs, long seq)
    {
        if (nextIndex < 0 || nextIndex >= list.Items.Length || switchAtLeaderNs == long.MaxValue)
            return lane with { SwitchAtLeaderNs = long.MaxValue, NextIndex = -1, NextItemId = null, NextItem = null, NextSource = SourceRef.None, NextClip = ClipTransport.Empty };
        var item = list.Items[nextIndex];
        return lane with
        {
            SwitchAtLeaderNs = switchAtLeaderNs,
            NextIndex = nextIndex,
            NextItemId = item.Id,
            NextItem = item,
            NextSource = item.Source,
            NextClip = nextClip with { Seq = seq },
            NextTransition = TransitionKind.Cut,
            MixStartNs = long.MaxValue,
            NextByGo = false,
        };
    }

    /// <summary>Two lanes show the same thing at every instant (the sequence numbers aside).</summary>
    private static bool Same(PlaylistPlayback a, PlaylistPlayback b) =>
        a.Index == b.Index && string.Equals(a.ItemId, b.ItemId, StringComparison.Ordinal) && a.Clip with { Seq = 0 } == b.Clip with { Seq = 0 }
        && a.SwitchAtLeaderNs == b.SwitchAtLeaderNs && string.Equals(a.NextItemId, b.NextItemId, StringComparison.Ordinal)
        && a.NextClip with { Seq = 0 } == b.NextClip with { Seq = 0 };

    private PlaylistPlayback Load(Playlist list, int index, long seq)
    {
        var item = list.Items[index];
        var cursor = PlaylistCursor.Idle(list.Id) with { Clip = ClipTransport.Empty with { Seq = seq } };
        var cued = cursor.CueItem(list, index, item.Source.Kind == SourceKind.Media ? _mediaDurationNs(item.Source.Id) : 0);
        return new PlaylistPlayback(list.Id, index, item.Id, item.Source, cued.Clip, long.MaxValue, -1, null,
            SourceRef.None, ClipTransport.Empty, item.Transition, item.TransitionNs, item.Volume) { Item = item };
    }

    /// <summary>What the end of a lane's item leads to in a list, by the items' ids: -1 = nothing. An item that left the list holds or
    /// stops if it was to, else goes to the item it named, or to the one now in its place.</summary>
    private static int After(Playlist list, PlaylistPlayback lane)
    {
        var at = list.Items.IndexOfId(lane.ItemId);
        if (at >= 0)
            return list.Items[at].End is EndAction.Hold or EndAction.Stop ? -1 : PlaylistCursor.NextIndex(list, at);
        if (lane.Item is { End: EndAction.Hold or EndAction.Stop })
            return -1;
        return lane.Item is { End: EndAction.Goto, GotoItemId: { } named } && list.Items.IndexOfId(named) is var there and >= 0 ? there : InPlaceOf(list, lane.Index);
    }

    /// <summary><see cref="After"/> in the list a waiting commit makes of a playlist: where it took the item on the air out, that item's
    /// place is read from the live one.</summary>
    private static int AfterIn(Playlist coming, Playlist list, PlaylistPlayback lane) =>
        After(coming, coming.Items.IndexOfId(lane.ItemId) >= 0 ? lane : lane with { Index = PlaceIn(coming, list, lane) });

    /// <summary>The item now at a place an item left, or the first when a looping list ends before it: -1 = none.</summary>
    private static int InPlaceOf(Playlist list, int index) => index < list.Items.Length ? index : list.Loop && list.Items.Length > 0 ? 0 : -1;

    /// <summary>The list a lane's next item is read from and its place there: the live list, or the one a waiting commit makes of it
    /// at this step, in that list's own order. The step is the live list's: where it makes none, or the committed list names nothing
    /// after the item on the air, the live list says what follows.</summary>
    private (Playlist From, int Next) Upcoming(Playlist list, PlaylistPlayback lane)
    {
        var next = After(list, lane);
        if (Coming(list.Id) is not { } coming || (next < 0 && list.Items.IndexOfId(lane.ItemId) >= 0))
            return (list, next);
        var there = AfterIn(coming, list, lane);
        return there >= 0 ? (coming, there) : (list, next);
    }

    /// <summary>Works out what follows the current item and when, so the render switches on the exact frame.
    /// Only a playing item with a known out point that ends into another item gets a scheduled switch. The next item's window opens no
    /// earlier than <paramref name="opensFromNs"/>. Media that nothing had announced takes over no earlier than
    /// <paramref name="mediaFromNs"/> (its decoder is to open): the item before it holds its last frame until then.</summary>
    private PlaylistPlayback Schedule(Playlist list, PlaylistPlayback lane, long nowLeaderNs, long opensFromNs = long.MinValue, long mediaFromNs = long.MinValue)
    {
        var none = lane with
        {
            SwitchAtLeaderNs = long.MaxValue, NextIndex = -1, NextItemId = null, NextItem = null, NextSource = SourceRef.None, NextClip = ClipTransport.Empty,
            NextTransition = TransitionKind.Cut, MixStartNs = long.MaxValue, NextByGo = false,
        };
        if (lane.Index < 0 || lane.Clip.State != TransportState.Playing || !lane.Clip.HasLength || lane.Clip.Loop)
            return none;
        var (from, next) = Upcoming(list, lane);
        if (next < 0)
            return none;
        var switchAt = lane.Clip.Anchor.LeaderAt(lane.Clip.OutNs);
        if (switchAt == long.MaxValue)
            return none;
        if (switchAt < nowLeaderNs)
            switchAt = nowLeaderNs;
        var loaded = Load(from, next, lane.Clip.Seq);
        var itself = string.Equals(loaded.ItemId, lane.ItemId, StringComparison.Ordinal);
        // An item that follows itself with the same picture has its decoder open.
        if (!(itself && loaded.Source == lane.Source) && loaded.Source.Kind == SourceKind.Media)
            switchAt = Math.Max(switchAt, mediaFromNs);
        // The next item's window ends at the switch; one item following itself cuts.
        var incoming = from.Items[next];
        var rate = loaded.Clip.Anchor.Rate > 0 ? loaded.Clip.Anchor.Rate : 1;
        var window = itself ? 0
            : Transitions.WindowNs(incoming.Transition, incoming.TransitionNs, switchAt, Math.Max(opensFromNs, lane.Clip.Anchor.LeaderAt(lane.Clip.InNs)),
                loaded.Clip.HasLength ? (long)(loaded.Clip.LengthNs / rate) : 0);
        var nextClip = loaded.Clip.Play(switchAt - Transitions.IncomingLeadNs(incoming.Transition, window)).Transport;
        return lane with
        {
            SwitchAtLeaderNs = switchAt,
            NextIndex = next,
            NextItemId = loaded.ItemId,
            NextItem = incoming,
            NextSource = loaded.Source,
            NextClip = nextClip,
            NextTransition = window > 0 ? incoming.Transition : TransitionKind.Cut,
            MixStartNs = window > 0 ? switchAt - window : long.MaxValue,
            NextByGo = false,
        };
    }

    /// <summary>The next item becomes the current one, with its own transition and volume.</summary>
    private static PlaylistPlayback Promote(PlaylistPlayback lane) =>
        new(lane.PlaylistId, lane.NextIndex, lane.NextItemId, lane.NextSource,
            lane.NextClip with { Seq = Math.Max(lane.NextClip.Seq, lane.Clip.Seq) + 1 }, long.MaxValue, -1, null, SourceRef.None,
            ClipTransport.Empty, lane.NextItem?.Transition ?? lane.Transition, lane.NextItem?.TransitionNs ?? lane.TransitionNs,
            lane.NextItem?.Volume ?? lane.Volume)
        { Item = lane.NextItem };

    private static PlaylistPlayback Idle(string id) =>
        new(id, -1, null, SourceRef.None, ClipTransport.Empty, long.MaxValue, -1, null, SourceRef.None, ClipTransport.Empty, TransitionKind.Cut, 0, 1);

    private static string Label(Playlist list, int index)
    {
        var item = list.Items[index];
        return string.IsNullOrWhiteSpace(item.Label) ? $"item {index + 1}" : item.Label;
    }

    private void Publish()
    {
        _revision++;
        var snap = new PlaybackSnapshot(_lanes.ToImmutableDictionary(StringComparer.Ordinal), _focused, _revision);
        _snapshot = snap;
        Changed?.Invoke(snap);
    }
}
