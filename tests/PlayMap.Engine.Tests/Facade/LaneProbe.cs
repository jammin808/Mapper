using System.Diagnostics;
using System.Globalization;
using PlayMap.Core.Time;

namespace PlayMap.Engine.Tests.Facade;

/// <summary>A span of the lane's by its readings: the stopwatch's, the collections' pauses in it, and the lane thread's own processor
/// time, at least what it worked in the span.</summary>
internal readonly record struct LaneSpan(double WallMs, double PauseMs, double WorkMs)
{
    /// <summary>How long the lane was held (ms): the stopwatch's span less the collections' pauses, which stop every thread and are not
    /// the lane's, and never less than the lane's own work, so a collection the lane's own line brings on, which runs on its thread, is
    /// the lane's. A line that works, sleeps, or waits for a lock or a file holds the lane for all of it but what a pause covers; a
    /// thread the machine keeps off the processor reads as held.</summary>
    public double HeldMs => Math.Max(WallMs - PauseMs, Math.Min(WallMs, WorkMs));
}

/// <summary>What an answer of the lane's took: how long the lane was held (<see cref="LaneSpan.HeldMs"/>) and the stopwatch's span,
/// collections' pauses and all.</summary>
internal readonly record struct LaneAnswer(double HeldMs, double WallMs)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{HeldMs:0.0} ms ({WallMs:0.0} ms with the collections' pauses in it)");
}

/// <summary>How long the control lane keeps a line waiting or takes to answer one, read on the lane, by the stopwatch. Whatever holds
/// the lane ahead of the line is in it — a slice's work, a wait inside a slice, the lane thread stopped — and the asking test's own
/// pace and its continuation after the lane has answered never are. An answer
/// tells the collections' pauses apart (<see cref="LaneSpan.HeldMs"/>).</summary>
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
        return new LaneAnswer(waited.HeldMs + turn.HeldMs, waited.WallMs + turn.WallMs);
    }
}
