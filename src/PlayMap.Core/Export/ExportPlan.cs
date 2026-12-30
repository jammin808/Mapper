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
public sealed record RunItem(PlaylistItem Item, long FromNs)
{
    /// <summary>The instant it first shows, at its fade's opening: the air's sound is its own from there on.</summary>
    public long ShowsNs { get; init; }

    /// <summary>Its transport, playing.</summary>
    public ClipTransport Clip { get; init; } = ClipTransport.Empty;
}

/// <summary>One item's sound in a run: which instants of the run have it, and the place in its file the first of them hears.</summary>
/// <param name="File">Where the file is on this machine.</param>
public sealed record RunSound(string MediaId, string File, long FromNs, long UntilNs, long MediaNs, double Rate, double Volume);

/// <summary>What one GO plays, from its first frame at 0 to <see cref="EndNs"/>: its last item's end, or, for one that plays until told,
/// the instant that item is alone on the air.</summary>
/// <param name="First">The place in the list of the item the GO is for.</param>
/// <param name="Again">The item a looping run goes back to, as it comes in over the end of the last.</param>
public sealed record ExportRun(Playlist List, int First, ImmutableArray<RunItem> Items, RunEnd End, long EndNs, RunItem? Again = null)
{
    public PlaylistItem? LoopsTo => Again?.Item;
}

/// <summary>A playlist as runs, each from a GO to where the playlist next waits for a person, by the rules the playlist's own transport
/// plays by, moved on once at each frame of a rate as a file's is: an item is lined up at the first frame the one before it is over on, so one shorter
/// than the transitions on both sides of it is seen, and heard, for what they leave of it. Pure: a clip's length is asked for.</summary>
public static class ExportPlan
{
    /// <summary>The rates the air sounds an item at; at any other it is silent there, and in a file.</summary>
    public const double SlowestHeard = 0.5, FastestHeard = 2;

    /// <summary>The library item whose sound a playlist's item has on the air at the item's own rate and volume; null for one that is silent.</summary>
    public static MediaItem? Heard(Project project, PlaylistItem item)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(item);
        return item.Source.Kind == SourceKind.Media && item is { Rate: >= SlowestHeard and <= FastestHeard, Volume: > 0 }
            && project.FindMedia(item.Source.Id) is { IsFile: true, Info.AudioChannels: > 0 } media ? media : null;
    }

    /// <summary>What the air sounds of a run by itself: each item from the instant it first shows to the instant the next one does, one at a
    /// time, for the air mixes no two.</summary>
    /// <param name="file">Where a library item's sound is on this machine.</param>
    public static ImmutableArray<RunSound> Sound(Project project, ExportRun run, long lengthNs, Func<MediaItem, string> file)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(file);
        var sounds = ImmutableArray.CreateBuilder<RunSound>();
        ImmutableArray<RunItem> items = run.Again is { } again ? run.Items.Add(again) : run.Items;
        for (var i = 0; i < items.Length; i++)
        {
            var (item, clip) = (items[i].Item, items[i].Clip);
            if (Heard(project, item) is not { } media)
                continue;
            // A dip's item shows black until it plays, and stands at its first picture.
            var from = Math.Max(items[i].ShowsNs, clip.Anchor.LeaderNs);
            var until = Math.Min(lengthNs, i + 1 < items.Length ? items[i + 1].ShowsNs : long.MaxValue);
            until = Math.Min(until, clip.HasLength ? clip.Anchor.LeaderAt(clip.OutNs) : long.MaxValue);
            if (until > from)
                sounds.Add(new RunSound(media.Id, file(media), from, until, clip.Anchor.MediaAt(from), item.Rate, Math.Min(item.Volume, 4)));
        }
        return sounds.ToImmutable();
    }

    /// <summary>Every run a person's GOs make of a list, in its order: an item no earlier run plays begins one.</summary>
    /// <param name="mediaDurationNs">A library item's length (0: unknown).</param>
    public static ImmutableArray<ExportRun> Runs(Playlist list, FrameRate rate, Func<string, long> mediaDurationNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        var runs = ImmutableArray.CreateBuilder<ExportRun>();
        var played = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Items.Length; i++)
        {
            if (played.Contains(list.Items[i].Id))
                continue;
            var run = Run(list, i, rate, mediaDurationNs);
            played.UnionWith(run.Items.Select(r => r.Item.Id));
            runs.Add(run);
        }
        return runs.ToImmutable();
    }

    /// <summary>What a GO on one item plays. Never longer than the list: an item met again ends it.</summary>
    public static ExportRun Run(Playlist list, int first, FrameRate rate, Func<string, long> mediaDurationNs)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(mediaDurationNs);
        ClipTransport Cued(int index) => PlaylistCursor.Idle(list.Id)
            .CueItem(list, index, list.Items[index].Source is { Kind: SourceKind.Media } media ? mediaDurationNs(media.Id) : 0).Clip;
        var items = ImmutableArray.CreateBuilder<RunItem>();
        ExportRun Ends(RunEnd end, long atNs, RunItem? again = null) => new(list, first, items.ToImmutable(), end, atNs, again);

        var at = first;
        var coming = new RunItem(list.Items[at], 0) { Clip = Cued(at).Play(0).Transport };
        // The frame the item on the air was lined up at, and its instant.
        long frame = 0, linedUp = 0;
        while (true)
        {
            items.Add(coming);
            var (item, clip) = (coming.Item, coming.Clip);
            var over = clip.HasLength ? clip.Anchor.LeaderAt(clip.OutNs) : long.MaxValue;
            if (over == long.MaxValue)
                return Ends(RunEnd.UntilTold, coming.FromNs);
            // It is on the frame it was lined up at, however little of it is left there.
            var last = Math.Max(over, linedUp + 1);
            if (item.End is EndAction.Hold or EndAction.Stop)
                return Ends(item.End == EndAction.Hold ? RunEnd.Holds : RunEnd.Black, last);
            at = PlaylistCursor.NextIndex(list, at);
            if (at < 0)
                return Ends(RunEnd.Holds, last);
            var next = list.Items[at];
            // The next item comes in as the transport schedules it: over the end of the one before, playing from its window's opening
            // (a fade) or its middle (through black).
            var cued = Cued(at);
            var end = Math.Max(over, linedUp);
            var window = next.Id == item.Id ? 0 : Transitions.WindowNs(next.Transition, next.TransitionNs, end, clip.Anchor.LeaderAt(clip.InNs),
                cued.HasLength ? (long)(cued.LengthNs / (cued.Anchor.Rate > 0 ? cued.Anchor.Rate : 1)) : 0);
            coming = new RunItem(next, end)
            {
                ShowsNs = Math.Max(end - window, linedUp),
                Clip = cued.Play(end - Transitions.IncomingLeadNs(next.Transition, window)).Transport,
            };
            if (items.Any(r => r.Item.Id == next.Id))
                return Ends(RunEnd.Loops, end, coming);
            frame = Math.Max(frame + 1, Frames(rate, end));
            linedUp = rate.TimeOf(frame);
        }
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
