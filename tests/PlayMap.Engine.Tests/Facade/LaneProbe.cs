using System.Diagnostics;
using System.Globalization;
using PlayMap.Core.Time;

namespace PlayMap.Engine.Tests.Facade;

/// <summary>A span of the lane's by its readings: the stopwatch's, the collections' pauses in it, and the lane thread's own processor
/// time, at least what it worked in the span.</summary>
internal readonly record struct LaneSpan(double WallMs, double PauseMs, double WorkMs)
{
    /// <summary>What of the span is the lane's own for certain (ms): the longer of the stopwatch's span outside the collections' pauses
    /// (work, a sleep, a wait for a lock or a file, a wait for a processor) and the lane thread's processor time, a collection's on its
    /// own thread included. It is a floor, not the time the lane was held: a line held through a pause, or one whose own collection
    /// waited for a processor, held the lane for longer.</summary>
    public double OwnMs => Math.Max(WallMs - PauseMs, Math.Min(WallMs, WorkMs));
}

/// <summary>What an answer of the lane's took: what of it was the lane's own for certain (<see cref="LaneSpan.OwnMs"/>) and the
/// stopwatch's span, collections' pauses and all.</summary>
internal readonly record struct LaneAnswer(double OwnMs, double WallMs)
{
    /// <summary>The most of an answer that may be the lane's own while a collection's pause in it is still told apart (ms). An idle
    /// lane's answer, its waits for a processor on a loaded machine included, stays under it; a line that holds the lane for a quarter
    /// of a second goes over it, by the time outside the pauses or by its own work.</summary>
    public const double IdleMs = 40;

    /// <summary>How long the lane was held (ms). Where the lane's own is at most <see cref="IdleMs"/>, the lane was idle or all but
    /// idle when the pauses stopped the process, and it was held for its own alone. Where it is more, the lane was at something, a
    /// pause cannot be told from it, and the stopwatch's whole span is the lane's. So a hold is missed only where all of it but
    /// <see cref="IdleMs"/> is under pauses and the lane thread worked no more than that: of a line that sleeps for 250 ms, 210 ms
    /// at least.</summary>
    public double HeldMs => OwnMs > IdleMs ? WallMs : OwnMs;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{HeldMs:0.0} ms (the lane's own for certain {OwnMs:0.0} ms, {WallMs:0.0} ms by the stopwatch with the collections' pauses in it)");
}

/// <summary>How long the control lane keeps a line waiting or takes to answer one, read on the lane, by the stopwatch. Whatever holds
/// the lane ahead of the line is in it — a slice's work, a wait inside a slice, the lane thread kept off the processor — and the asking
/// test's own pace and its continuation after the lane has answered never are. A collection's pause is in a wait
/// (<see cref="WaitedMsAsync"/>) whatever the lane was at; an answer (<see cref="AnsweredAsync"/>) leaves it out where the lane was all
/// but idle (<see cref="LaneAnswer.HeldMs"/>).</summary>
internal sealed class LaneProbe(ControlLane lane)
{
    /// <summary>The lane thread's processor time when the probe last read it on the lane (ns; before its first answer, none): what the
    /// lane has worked since is at least what it worked since any later instant.</summary>
    private long _workedNs;

    /// <summary>An instant by the stopwatch, the collections' pauses until it and the lane thread's processor time.</summary>
    private readonly record struct Instant(long Timestamp, TimeSpan Paused, long WorkedNs)
    {
        /// <summary>Now, read on the lane.</summary>
        public static Instant OnLane() => new(Stopwatch.GetTimestamp(), GC.GetTotalPauseDuration(), ThreadTime.NowNs());

        /// <summary>The span from <paramref name="start"/> to this instant. A stopwatch read is the tick it falls in, so a span is taken
        /// one tick longer than its reads, never shorter than it lasted.</summary>
        public LaneSpan Since(Instant start) => new((Timestamp - start.Timestamp + 1) * 1e3 / Stopwatch.Frequency,
            (Paused - start.Paused).TotalMilliseconds, (WorkedNs - start.WorkedNs) / 1e6);
    }

    /// <summary>Posts an empty line and answers how long the lane kept it waiting (ms): from the instant it is posted to the instant
    /// the lane starts it. A stopwatch read is the tick it falls in, so a span is taken one tick longer than its reads, never shorter
    /// than it lasted.</summary>
    public async Task<double> WaitedMsAsync()
    {
        var posted = Stopwatch.GetTimestamp();
        var started = await lane.RunAsync(Stopwatch.GetTimestamp);
        return (started - posted + 1) * 1e3 / Stopwatch.Frequency;
    }

    /// <summary>Asks a line of the lane, waits for its answer, and answers how long the lane took to come through it: how long an
    /// empty line posted just before it waited for the lane, and the lane's turn from that line's end to the start of an empty line
    /// posted just behind it. <paramref name="ask"/> posts its line to the lane before it returns (the engine posts an on-lane verb's
    /// line before its first await). The line before holds the lane until the asked line and the one behind are both posted, so the
    /// turn holds the lane's work between them alone — the asked line's, and whatever else the lane was given meanwhile, as an import's
    /// slices — and the asking thread's pace between its posts is in neither span.</summary>
    public async Task<LaneAnswer> AnsweredAsync(Func<Task> ask)
    {
        // The line before owns the gate once the asking thread has set it: it waits on it and lets it go, whatever the asking thread
        // does after.
        var bothPosted = new ManualResetEventSlim();
        var posted = new Instant(Stopwatch.GetTimestamp(), GC.GetTotalPauseDuration(), _workedNs);
        var ahead = lane.RunAsync(() =>
        {
            var started = Instant.OnLane();
            bothPosted.Wait();
            var ended = Instant.OnLane();
            bothPosted.Dispose();
            return (Started: started, Ended: ended);
        });
        Task answer;
        Task<Instant> behind;
        try
        {
            answer = ask();
            behind = lane.RunAsync(Instant.OnLane);
        }
        finally
        {
            bothPosted.Set();
        }
        var (started, ended) = await ahead;
        var reached = await behind;
        await answer;
        _workedNs = reached.WorkedNs;
        var (waited, turn) = (started.Since(posted), reached.Since(ended));
        return new LaneAnswer(waited.OwnMs + turn.OwnMs, waited.WallMs + turn.WallMs);
    }
}
