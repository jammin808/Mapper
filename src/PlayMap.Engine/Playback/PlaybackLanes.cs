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
    /// in and out points and its transition. The item on the air stays as it was loaded; what its end does follows the list. Left alone:
    /// a next item that shows within <see cref="EngineSources.PrepareAheadNs"/> (its decoder is open or its window has begun), which item
    /// a GO chose and when, and a lane a chase drives. A list whose record did not change is not looked at, and nothing is published when the lanes stay as they are.</summary>
    public void Follow(Project project, long nowLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(project);
        var changed = false;
        foreach (var list in project.Playlists)
        {
            if (_followed.TryGetValue(list.Id, out var seen) && ReferenceEquals(seen, list))
                continue;
            _followed[list.Id] = list;
            changed |= Refresh(list, nowLeaderNs, withdrawn: false);
        }
        if (changed)
            Publish();
    }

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
        return !lane.NextByGo && After(coming, lane) is var there and >= 0 && After(list, lane) is var here and >= 0 && coming.Items[there] != list.Items[here];
    }

    private bool Refresh(Playlist list, long nowLeaderNs, bool withdrawn)
    {
        if (_guards.ContainsKey(list.Id) || Lane(list.Id) is not { IsIdle: false, ItemId: not null } lane)
            return false;
        var from = Coming(list.Id) ?? list;
        var next = lane;
        if (from.Items.IndexOfId(lane.NextItemId) is var follows and >= 0)
            next = next with { NextIndex = follows, NextItem = from.Items[follows] };
        if (list.Items.IndexOfId(lane.ItemId) is var at and >= 0)
        {
            next = next with { Index = at, Item = list.Items[at] };
            if (lane.Clip.Loop && list.Items[at].End != EndAction.Loop && EndsThisPass(lane.Clip, nowLeaderNs))
                next = next with { Clip = lane.Clip with { Loop = false } };
        }
        var ready = nowLeaderNs + EngineSources.PrepareAheadNs;
        var leave = withdrawn ? nowLeaderNs : ready;
        if (lane.Clip.State == TransportState.Playing)
        {
            if (lane.NextByGo && lane.NextShowsAtNs > (FollowsItself(lane) ? nowLeaderNs : leave))
                next = Retaken(from, next);
            else if (!lane.NextByGo && (lane.NextItemId is null || lane.NextShowsAtNs > leave))
                next = Schedule(list, next, nowLeaderNs, leave, lane.NextItemId is null ? ready : long.MinValue);
        }
        _lanes[list.Id] = next;
        // What an item's record says beside what plays is the lane's own to keep: no reader is woken for it.
        return next with { Item = lane.Item, NextItem = lane.NextItem } != lane;
    }

    /// <summary>Whether a looping clip whose item no longer loops can end with the pass it is in: held or unmeasured, or with the time
    /// left to make the next item ready. One nearer its end plays one pass more.</summary>
    private static bool EndsThisPass(ClipTransport clip, long nowLeaderNs) =>
        clip.State != TransportState.Playing || !clip.HasLength || clip.Anchor.LeaderAt(clip.OutNs) - nowLeaderNs >= EngineSources.PrepareAheadNs;

    /// <summary>The lane's next item is the one on the air: one decoder plays both.</summary>
    private static bool FollowsItself(PlaylistPlayback lane) => string.Equals(lane.NextItemId, lane.ItemId, StringComparison.Ordinal);

    /// <summary>The next item a GO chose, at the instant the GO gave it, loaded as a list has it; one the list no longer has stays as it
    /// was loaded.</summary>
    private PlaylistPlayback Retaken(Playlist from, PlaylistPlayback lane)
    {
        var index = from.Items.IndexOfId(lane.NextItemId);
        if (index < 0)
            return lane;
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
        _lanes[list.Id] = HeldUntil(until, list, index, lane.Clip.Seq, clip => clip.Play(atLeaderNs).Transport)
            ?? Schedule(list, loaded with { Clip = played.Transport }, atLeaderNs);
        Publish();
        return (true, $"{list.Name}: playing {Label(list, index)}");
    }

    /// <summary>An item held as the live list has it until the instant its clip starts, then the same item as a commit that lands then
    /// has it; null when there is no live version to hold.</summary>
    private PlaylistPlayback? HeldUntil(Playlist? live, Playlist committed, int index, long seq, Func<ClipTransport, ClipTransport> starts)
    {
        var held = live?.Items.IndexOfId(committed.Items[index].Id) ?? -1;
        if (live is null || held < 0)
            return null;
        var now = Load(live, held, seq);
        now = now with { Clip = starts(now.Clip) };
        var then = Load(committed, index, now.Clip.Seq);
        var at = now.Clip.Anchor.LeaderNs;
        return now with
        {
            SwitchAtLeaderNs = at,
            NextIndex = index,
            NextItemId = then.ItemId,
            NextItem = then.Item,
            NextSource = then.Source,
            NextClip = then.Clip.Play(at).Transport,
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
    /// an item that left the list, NEXT goes to the item that was to follow it, or to the one now in its place.</summary>
    public static int StepTarget(Playlist list, PlaylistPlayback? lane, int step, long atLeaderNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (lane is null || lane.IsIdle)
            return step > 0 ? 0 : -1;
        var on = OnAir(lane, atLeaderNs);
        var here = list.Items.IndexOfId(on.ItemId);
        if (here >= 0)
            return PlaylistCursor.StepIndex(list, here, step);
        if (step < 0)
            return PlaylistCursor.StepIndex(list, Math.Min(on.Index, list.Items.Length), step);
        var kept = list.Items.IndexOfId(on.NextItemId);
        return kept >= 0 ? kept : InPlaceOf(list, on.Index);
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
        lane = OnAir(lane, nowLeaderNs);
        var r = verb(lane.Clip);
        if (!r.Ok)
            return (false, r.Words);
        _lanes[list.Id] = Schedule(list, lane with { Clip = r.Transport }, nowLeaderNs);
        Publish();
        return (true, r.Words);
    }

    /// <summary>Takes a sync-group leader's transport for an item exactly as sent: the same anchor gives the
    /// same frame for the same leader instant on every node. The follower schedules the next item itself
    /// from the same anchor, so the switch lands on the same frame too. An item already on the air keeps the picture it was loaded
    /// with, as the leader's does, unless the leader shows the one the list has now.</summary>
    /// <param name="shows">The picture the leader shows, when it said so.</param>
    /// <param name="go">The anchor is a GO here: the item is loaded from the list whatever is on the air.</param>
    /// <param name="until">As for <see cref="Go"/>.</param>
    public (bool Ok, string Words) Adopt(Playlist list, int index, ClipTransport clip, long nowLeaderNs, SourceRef? shows = null, bool go = false, Playlist? until = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(clip);
        if (index < 0 || index >= list.Items.Length)
            return (false, $"{list.Name} has no item {index + 1}");
        var item = list.Items[index];
        var lane = Lane(list.Id) ?? Idle(list.Id);
        var on = lane.NextItemId is not null && nowLeaderNs >= lane.SwitchAtLeaderNs ? Promote(lane) : lane;
        if (go || !string.Equals(on.ItemId, item.Id, StringComparison.Ordinal) || (shows is not null && shows == item.Source && shows != on.Source))
        {
            _lanes[list.Id] = HeldUntil(until, list, index, clip.Seq, _ => clip) ?? Schedule(list, Load(list, index, clip.Seq) with { Clip = clip }, nowLeaderNs);
        }
        else
        {
            if (lane.Index == index && lane.Clip == clip && ReferenceEquals(on, lane))
                return (false, "already at that anchor");
            // The same anchor under another number leaves what comes next as it is.
            _lanes[list.Id] = on.Clip with { Seq = clip.Seq } == clip && on.NextItemId is not null ? on with { Clip = clip }
                : Schedule(list, on with { Index = index, Item = item, Clip = clip }, nowLeaderNs);
        }
        Publish();
        return (true, $"{list.Name}: following {Label(list, index)}");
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
                lane = Promote(lane);
                if (list.Items.IndexOfId(lane.ItemId) is var place and >= 0)
                    lane = lane with { Index = place };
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
                else if (ticked.Loop && list.Items.Find(lane.ItemId) is { End: not EndAction.Loop })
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
    /// stops if it was to, else goes on to the item that was to follow it, or to the one now in its place.</summary>
    private static int After(Playlist list, PlaylistPlayback lane)
    {
        var at = list.Items.IndexOfId(lane.ItemId);
        if (at >= 0)
            return list.Items[at].End is EndAction.Hold or EndAction.Stop ? -1 : PlaylistCursor.NextIndex(list, at);
        if (lane.Item is { End: EndAction.Hold or EndAction.Stop })
            return -1;
        var kept = list.Items.IndexOfId(lane.NextItemId);
        if (kept < 0 && lane.Item is { End: EndAction.Goto } gone)
            kept = list.Items.IndexOfId(gone.GotoItemId);
        return kept >= 0 ? kept : InPlaceOf(list, lane.Index);
    }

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
        var there = After(coming, lane);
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
        if (!itself && loaded.Source.Kind == SourceKind.Media)
            switchAt = Math.Max(switchAt, mediaFromNs);
        // An item has one decoder: following itself it plays on what it loaded, and a new source waits for its next load.
        if (itself && loaded.Source != lane.Source)
            loaded = loaded with
            {
                Source = lane.Source,
                Clip = loaded.Clip with { InNs = lane.Clip.InNs, OutNs = lane.Clip.OutNs, Anchor = loaded.Clip.Anchor with { MediaNs = lane.Clip.InNs } },
            };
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
