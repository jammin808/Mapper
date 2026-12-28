using System.Collections.Immutable;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Core.Time;

namespace PlayMap.Core.Export;

/// <summary>What a run comes to: where a playlist waits for a person, or where it begins again.</summary>
public enum RunEnd
{
    /// <summary>It holds its last picture.</summary>
    Holds,
    /// <summary>It stops, and one black picture ends its file.</summary>
    Black,
    /// <summary>It comes to an item it has played: its file is one pass.</summary>
    Loops,
    /// <summary>Its last item plays until a person's next GO.</summary>
    UntilTold,
}

/// <summary>An item of a run and the instant it is the only one on the air (a fade into it is over then).</summary>
public sealed record RunItem(PlaylistItem Item, long FromNs);

/// <summary>What one GO plays, from its first frame at 0 to <see cref="EndNs"/>: its last item's end, or, for one that plays until told,
/// the instant that item is alone on the air.</summary>
/// <param name="First">The place in the list of the item the GO is for.</param>
/// <param name="LoopsTo">The item a looping run goes back to.</param>
public sealed record ExportRun(Playlist List, int First, ImmutableArray<RunItem> Items, RunEnd End, long EndNs, PlaylistItem? LoopsTo = null);

/// <summary>A playlist as runs, each from a GO to where the playlist next waits for a person, by the rules the playlist's own transport
/// plays by. Pure: a clip's length is asked for.</summary>
public static class ExportPlan
{
    /// <summary>Every run a person's GOs make of a list, in its order: an item no earlier run plays begins one.</summary>
    /// <param name="mediaDurationNs">A library item's length (0: unknown).</param>
    public static ImmutableArray<ExportRun> Runs(Playlist list, Func<string, long> mediaDurationNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        var runs = ImmutableArray.CreateBuilder<ExportRun>();
        var played = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Items.Length; i++)
        {
            if (played.Contains(list.Items[i].Id))
                continue;
            var run = Run(list, i, mediaDurationNs);
            played.UnionWith(run.Items.Select(r => r.Item.Id));
            runs.Add(run);
        }
        return runs.ToImmutable();
    }

    /// <summary>What a GO on one item plays. Never longer than the list: an item met again ends it.</summary>
    public static ExportRun Run(Playlist list, int first, Func<string, long> mediaDurationNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(mediaDurationNs);
        ClipTransport Cued(int index) => PlaylistCursor.Idle(list.Id)
            .CueItem(list, index, list.Items[index].Source is { Kind: SourceKind.Media } media ? mediaDurationNs(media.Id) : 0).Clip;
        var items = ImmutableArray.CreateBuilder<RunItem>();
        ExportRun Ends(RunEnd end, long atNs, PlaylistItem? to = null) => new(list, first, items.ToImmutable(), end, atNs, to);

        var at = first;
        var from = 0L;
        var clip = Cued(at).Play(0).Transport;
        while (true)
        {
            var item = list.Items[at];
            items.Add(new RunItem(item, from));
            var end = clip.HasLength ? clip.Anchor.LeaderAt(clip.OutNs) : long.MaxValue;
            if (end == long.MaxValue)
                return Ends(RunEnd.UntilTold, from);
            if (item.End is EndAction.Hold or EndAction.Stop)
                return Ends(item.End == EndAction.Hold ? RunEnd.Holds : RunEnd.Black, end);
            at = PlaylistCursor.NextIndex(list, at);
            if (at < 0)
                return Ends(RunEnd.Holds, end);
            var next = list.Items[at];
            if (items.Any(r => r.Item.Id == next.Id))
                return Ends(RunEnd.Loops, end, next);
            // The next item comes in as the transport schedules it: over the end of the one before, playing from its window's opening
            // (a fade) or its middle (through black).
            var coming = Cued(at);
            var window = Transitions.WindowNs(next.Transition, next.TransitionNs, end, clip.Anchor.LeaderAt(clip.InNs),
                coming.HasLength ? (long)(coming.LengthNs / (coming.Anchor.Rate > 0 ? coming.Anchor.Rate : 1)) : 0);
            clip = coming.Play(end - Transitions.IncomingLeadNs(next.Transition, window)).Transport;
            from = end;
        }
    }

    /// <summary>The runs that start on the same GO: the list's own, and every other's in its sync group that has an item in that place.</summary>
    public static ImmutableArray<ExportRun> Together(Project project, ExportRun run, Func<string, long> mediaDurationNs)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(run);
        return
        [
            run,
            .. project.Playlists.Where(l => l.Id != run.List.Id && l.SyncGroup is { } group && group == run.List.SyncGroup && run.First < l.Items.Length)
                .Select(l => Run(l, run.First, mediaDurationNs)),
        ];
    }

    /// <summary>How many frames begin before an instant: frame k is at <see cref="FrameRate.TimeOf"/>, the first nanosecond of its interval
    /// at the exact rate, so a clip of the same rate shows its frame k there.</summary>
    public static long Frames(FrameRate rate, long lengthNs) => lengthNs <= 0 ? 0 : rate.FrameAt(lengthNs - 1) + 1;

    /// <summary>The frames of a run's file, one black one last where it stops. <paramref name="toldNs"/> is how long an item that plays until
    /// told is given.</summary>
    public static long Frames(ExportRun run, FrameRate rate, long toldNs)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Frames(rate, run.EndNs + (run.End == RunEnd.UntilTold ? toldNs : 0)) + (run.End == RunEnd.Black ? 1 : 0);
    }
}
