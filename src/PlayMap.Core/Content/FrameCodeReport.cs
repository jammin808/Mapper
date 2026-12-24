using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using PlayMap.Core.Time;

namespace PlayMap.Core.Content;

/// <summary>Where a recording comes from. A file cannot tell, so a person says it.</summary>
public enum FrameCodeSource
{
    /// <summary>A capture card on the output's own signal: one picture for each the output sends.</summary>
    Capture,

    /// <summary>A camera that looks at the light: its pictures keep no step with the output's.</summary>
    Camera,
}

/// <summary>An output the recording should hold: the node's id (or its tag in four hexadecimal digits; "none" for a clip or a canvas
/// drawn by no node) and the output's number.</summary>
public readonly record struct FrameCodeExpected(string NodeId, int Output)
{
    public const string NoNode = "none";

    public int Node => string.Equals(NodeId, NoNode, StringComparison.OrdinalIgnoreCase) ? 0 : FrameCode.NodeTag(NodeId);
}

/// <summary>What a person says of a recording: its source, the show's frame rate, the output's refresh rate when it is another one, and
/// the outputs it should hold (empty: whichever it shows).</summary>
public sealed record FrameCodeAsk(FrameCodeSource Source, FrameRate Rate)
{
    public FrameRate? Refresh { get; init; }

    public ImmutableArray<FrameCodeExpected> Expected { get; init; } = [];

    /// <summary>The pictures an output sends a second.</summary>
    public FrameRate OutputRate => Refresh ?? Rate;

    /// <summary>The slowest and the fastest rate a recording is judged at. Under the slowest a recording of any length is a step or two, and
    /// nothing can be held against it.</summary>
    public const int SlowestRate = 1;
    public const int FastestRate = 1000;

    /// <summary>Why a rate is none of a show, an output or a folder of stills, in words; "" when it can be one.</summary>
    public static string Refusal(FrameRate rate) => rate.IsValid && rate.Value is >= SlowestRate and <= FastestRate ? ""
        : string.Create(CultureInfo.InvariantCulture, $"{rate.Numerator}/{rate.Denominator} is no rate this judges: {SlowestRate} to {FastestRate} a second");

    /// <summary>Reads "&lt;node&gt;:&lt;output&gt;,…". Two nodes whose tags are the same are refused and both named: their codes cannot be told
    /// apart, so a report would give one of them the other's pictures.</summary>
    public static bool TryExpected(string? text, out ImmutableArray<FrameCodeExpected> expected, out string problem)
    {
        expected = [];
        problem = "";
        var list = ImmutableArray.CreateBuilder<FrameCodeExpected>();
        foreach (var word in (text ?? "").Split(',', StringSplitOptions.TrimEntries))
        {
            var colon = word.LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(word.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var output)
                || output > FrameCode.MaxOutput)
            {
                problem = $"'{word}' is not <node>:<output>, an output being 0 to {FrameCode.MaxOutput}";
                return false;
            }
            var one = new FrameCodeExpected(word[..colon].Trim(), output);
            foreach (var other in list)
            {
                if (other.Node == one.Node && !string.Equals(other.NodeId, one.NodeId, StringComparison.OrdinalIgnoreCase))
                {
                    problem = $"nodes '{other.NodeId}' and '{one.NodeId}' share the tag {FrameCode.NodeWord(one.Node)}: their codes cannot be told apart, so record them one at a time";
                    return false;
                }
            }
            if (!list.Any(o => o.Node == one.Node && o.Output == one.Output))
                list.Add(one);
        }
        expected = list.ToImmutable();
        return true;
    }
}

/// <summary>One picture of a recording: when it is by the file's own clock, and what the reader read in it.</summary>
public sealed record FrameCodePicture(long TimeNs, FrameCodeReading Reading);

/// <summary>What was seen between two pictures, or in one.</summary>
public enum FrameCodeFinding
{
    /// <summary>The output sent the same picture again.</summary>
    Repeated,

    /// <summary>A camera saw one number stay longer than the output's refresh.</summary>
    Held,

    /// <summary>Numbers the show counted and the output never sent.</summary>
    Missed,

    /// <summary>A number before the last one.</summary>
    WentBack,

    /// <summary>One picture holds two numbers at two heights.</summary>
    Torn,

    /// <summary>Two outputs in one picture two frames or more apart.</summary>
    OutOfStep,
}

/// <summary>One finding: the picture it is at (the first is 1), the output, the show frames it speaks of (<see cref="FromFrame"/> to
/// <see cref="ToFrame"/>, as the code counts them), how many, and for a tear the rows it lies between.</summary>
public sealed record FrameCodeEvent(FrameCodeFinding Kind, int Picture, double Seconds, string Node, int Output, int FromFrame, int ToFrame, int Count,
    int FromRow = 0, int ToRow = 0)
{
    public string Words()
    {
        var what = Kind switch
        {
            FrameCodeFinding.Repeated => string.Create(CultureInfo.InvariantCulture, $"frame {FromFrame} repeated {Times(Count)}"),
            FrameCodeFinding.Held => string.Create(CultureInfo.InvariantCulture, $"frame {FromFrame} held for {Count} more of the output's pictures"),
            FrameCodeFinding.Missed when FromFrame == ToFrame => string.Create(CultureInfo.InvariantCulture, $"frame {FromFrame} missed"),
            FrameCodeFinding.Missed when ((ToFrame - FromFrame) & 0xFFFF) + 1 == Count => string.Create(CultureInfo.InvariantCulture, $"frames {FromFrame} to {ToFrame} missed"),
            FrameCodeFinding.Missed => string.Create(CultureInfo.InvariantCulture, $"{Count} missed of frames {FromFrame} to {ToFrame}"),
            FrameCodeFinding.WentBack => string.Create(CultureInfo.InvariantCulture, $"went back from frame {FromFrame} to {ToFrame}"),
            FrameCodeFinding.Torn => string.Create(CultureInfo.InvariantCulture, $"torn between rows {FromRow} and {ToRow}: frame {FromFrame} above, {ToFrame} below"),
            _ => string.Create(CultureInfo.InvariantCulture, $"two frames or more from the output beside it for {Count} pictures: frame {ToFrame} beside {FromFrame}"),
        };
        return string.Create(CultureInfo.InvariantCulture, $"picture {Picture} ({Seconds:0.000} s), node {Node} output {Output}: {what}");
    }

    private static string Times(int n) => n switch { 1 => "once", 2 => "twice", _ => string.Create(CultureInfo.InvariantCulture, $"{n} times") };
}

/// <summary>What a report may claim. Only <see cref="Clean"/> says that nothing is wrong, and it needs every picture read.</summary>
public enum FrameCodeVerdict
{
    Clean,
    Faults,

    /// <summary>No fault in what was read, and pictures that were not read or could not be judged.</summary>
    CleanInWhatWasRead,

    /// <summary>An expected output never seen.</summary>
    NotSeen,

    CannotSay,
}

/// <summary>Pictures left unread for one reason.</summary>
public sealed record FrameCodeUnread(string Why, int Pictures);

/// <summary>One output's account. <see cref="Next"/> and <see cref="Same"/> count pictures that say what they should; a repeat counts the
/// output's pictures sent again and a miss the show's never sent. <see cref="NotJudged"/> counts steps this recording cannot decide.</summary>
public sealed record FrameCodeOutputReport(string Node, string NodeId, int Output, int Pictures, int Read)
{
    public int Next { get; init; }
    public int Same { get; init; }
    public int Repeated { get; init; }
    public int Held { get; init; }
    public int Missed { get; init; }
    public int WentBack { get; init; }
    public int Torn { get; init; }

    /// <summary>A camera's pictures that hold two numbers: a rolling shutter and a tear look alike.</summary>
    public int ChangedWhileFilmed { get; init; }

    public int NotJudged { get; init; }

    /// <summary>Pictures with all three bands read; in the rest a tear may lie where nothing was read.</summary>
    public int ThreeBands { get; init; }

    /// <summary>Pictures where the code read right to left: mirrored, or upside down.</summary>
    public int Reversed { get; init; }

    /// <summary>The frames a second the show ran at by the file's clock; 0 when too few steps were read to say.</summary>
    public double ShowRate { get; init; }

    /// <summary>Whether it was asked for: any output is when none is named.</summary>
    public bool Expected { get; init; } = true;

    public ImmutableArray<FrameCodeUnread> Unread { get; init; } = [];

    /// <summary>Why it is no more than its verdict, in words.</summary>
    public ImmutableArray<string> Notes { get; init; } = [];

    public FrameCodeVerdict Verdict { get; init; }
}

/// <summary>Two outputs seen in the same pictures: how often they said the same frame, one no more than a frame away (or a refresh,
/// where the show moves on further in one), and further, and the furthest apart in frames. <see cref="NotCompared"/> counts the pictures that show their bars at different heights only
/// and too little apart to say more.</summary>
public sealed record FrameCodePair(string NodeA, int OutputA, string NodeB, int OutputB, int Same, int WithinOne, int Apart, double Furthest, int NotCompared)
{
    public int Compared => Same + WithinOne + Apart;
}

/// <summary>
/// What a recording of frame codes says of the outputs in it: every picture's number against the one before it and the time between the
/// two by the file's own clock. Pure: the same pictures give the same report.
///
/// <para><b>Steps</b> are counted in quarters of a show frame. A refresh samples the show's clock, so next to a frame's boundary a few
/// microseconds make plain frame numbers read a repeat and then a skip although every picture was new; the quarter tells the two apart:
/// a picture sent again says the very same quarter, a new one three to five on, a missed one seven or more. A clip of whole frames has no
/// quarters: on an output of another rate it is judged by how evenly its frames stand.</para>
///
/// <para><b>What cannot be known is said.</b> A picture not read is counted with its reason and never filled in from its neighbours. A
/// gap in the file's clock is the file's, never the output's. A camera slower than <see cref="CameraRatio"/> times the output cannot
/// tell a held or a missed picture, a camera's picture with two numbers is not called a tear, and a file whose clock runs at another
/// speed than the show judges no step at all. That speed is the one most of the steps agree on, so a hitch, however long, stays a hitch.
/// A file a little off its output's rate drops or doubles one picture in many: so many are the writer's, and every one more is a fault.
/// A capture that holds fewer pictures than its output sent cannot answer for the ones it never held, and an output so much faster than
/// the show that two new pictures may say the same quarter (<see cref="CoarseUnit"/>) is never called clean.</para>
/// </summary>
public sealed record FrameCodeReport(FrameCodeSource Source, double Rate, double OutputRate, double FileRate, int Pictures, int Read)
{
    /// <summary>The pictures a camera needs for each the output sends before a held or a missed one shows.</summary>
    public const double CameraRatio = 2.5;

    /// <summary>The findings a report lists; its counts hold every one.</summary>
    public const int MaxEvents = 200;

    /// <summary>The least quarters of a frame the show must move for each of the output's pictures. Under it a new picture may say the very
    /// number of the one before, and two of them no more than one does: an output over about 2.6 times the show's rate.</summary>
    public const double CoarseUnit = 1.55;

    /// <summary>The share of an output's pictures a capture must hold before its silence about the rest means nothing.</summary>
    private const double Holds = 0.98;

    /// <summary>The share of the steps that must agree on another speed before it is the rate that is wrong and not the output.</summary>
    private const double Agree = 0.75;

    /// <summary>How far a refresh may fall from its time, in quarters: the output's clock slews against the show's.</summary>
    private const double Slew = 0.05;

    private const int Half = FrameCode.Steps / 2;

    /// <summary>A file's interval over this many times its usual one is a gap in the file.</summary>
    private const double GapAt = 1.5;

    /// <summary>The coarsest clocks a container stamps its pictures with: a millisecond (Matroska) and a 600th of a second (QuickTime).</summary>
    private static readonly double[] CoarseClocks = [1e9 / 1000, 1e9 / 600];

    /// <summary>The places where the file's own clock skips, and the pictures it lacks there.</summary>
    public int FileGaps { get; init; }
    public int FileMissing { get; init; }

    /// <summary>Pictures whose alternate lines hold two frames.</summary>
    public int Interlaced { get; init; }

    public ImmutableArray<FrameCodeUnread> Unread { get; init; } = [];
    public ImmutableArray<FrameCodeOutputReport> Outputs { get; init; } = [];
    public ImmutableArray<FrameCodePair> Pairs { get; init; } = [];
    public ImmutableArray<FrameCodeEvent> Events { get; init; } = [];

    /// <summary>Findings past <see cref="MaxEvents"/>, counted and not listed.</summary>
    public int EventsNotListed { get; init; }

    public FrameCodeVerdict Verdict { get; init; }

    /// <summary>Why the recording was not read to its end; "" when it was.</summary>
    public string Stopped { get; init; } = "";

    /// <summary>The report of a recording whose reading stopped early: no more than clean in what was read.</summary>
    public FrameCodeReport StoppedBy(string why) => string.IsNullOrEmpty(why) ? this
        : this with { Stopped = why, Verdict = Verdict == FrameCodeVerdict.Clean ? FrameCodeVerdict.CleanInWhatWasRead : Verdict };

    /// <summary>What a script reads: 0 clean, 2 faults found, 3 not enough read to say.</summary>
    public int ExitCode => Verdict switch { FrameCodeVerdict.Clean => 0, FrameCodeVerdict.Faults => 2, _ => 3 };

    // ---- the pictures ----------------------------------------------------------------------------------------

    /// <summary>One strip of one output in one picture: its quarter and the rows it was read on.</summary>
    private readonly record struct Row(int Step, int First, int Last)
    {
        public double Middle => (First + Last) / 2.0;
    }

    private sealed class Seen(long timeNs, int height, FrameCodeRefusal reason, bool nothing)
    {
        public long TimeNs { get; } = timeNs;
        public int Height { get; } = height;
        public FrameCodeRefusal Reason { get; } = reason;
        public bool Nothing { get; } = nothing;
        public Dictionary<(int Node, int Output), (List<Row> Rows, bool Reversed)> Outputs { get; } = [];

        /// <summary>The file's clock skips, or goes back, before this picture.</summary>
        public bool Gap { get; set; }
    }

    /// <summary>Judges a recording. The pictures are taken one at a time and only their numbers kept.</summary>
    public static FrameCodeReport Of(FrameCodeAsk ask, IEnumerable<FrameCodePicture> pictures)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(pictures);
        if (!ask.Rate.IsValid || !ask.OutputRate.IsValid)
            throw new ArgumentException("the show's rate and the output's are both more than nothing", nameof(ask));
        var seen = new List<Seen>();
        var interlaced = 0;
        foreach (var p in pictures)
        {
            var r = p.Reading;
            var most = r.Refusals.IsEmpty ? FrameCodeRefusal.NoStrip : r.Refusals.MaxBy(x => x.Lines)!.Reason;
            var one = new Seen(p.TimeNs, r.Height, most, r.Sightings.IsEmpty);
            foreach (var s in r.Sightings)
            {
                var key = (s.Fields.Node, s.Fields.Output);
                if (!one.Outputs.TryGetValue(key, out var rows))
                    one.Outputs[key] = rows = ([], s.Reversed);
                rows.Rows.Add(new Row(s.Fields.Step, s.FirstRow, s.LastRow));
            }
            if (r.Refusals.Any(x => x.Reason == FrameCodeRefusal.Interlaced))
                interlaced++;
            seen.Add(one);
        }
        var (fileRate, gaps, missing, grain) = Clock(seen);
        var events = new List<FrameCodeEvent>();
        // The outputs asked for come first, in the order given.
        var keys = ask.Expected.Select(e => (e.Node, e.Output)).Concat(seen.SelectMany(s => s.Outputs.Keys).Distinct().Order()).Distinct().ToList();
        var outputs = new List<FrameCodeOutputReport>();
        foreach (var key in keys)
        {
            var id = ask.Expected.FirstOrDefault(e => (e.Node, e.Output) == key).NodeId ?? "";
            outputs.Add(new Judge(ask, seen, fileRate, grain, key, id, events).Run(gaps, interlaced));
        }
        // An output nobody asked for is told of and decides nothing: a camera sees the wall beside the one it was pointed at.
        var asked = outputs.FindAll(o => o.Expected);
        var pairs = ask.Source == FrameCodeSource.Camera ? InStep(ask, fileRate, seen, keys[..asked.Count], events) : [];
        var verdict = asked.Exists(o => o.Verdict == FrameCodeVerdict.Faults) || pairs.Exists(p => p.Apart > 0) ? FrameCodeVerdict.Faults
            : asked.Count == 0 || pairs.Exists(p => p.Compared == 0) ? FrameCodeVerdict.CannotSay
            : asked.Max(o => o.Verdict);
        if (verdict == FrameCodeVerdict.Clean && pairs.Exists(p => p.NotCompared > 0))
            verdict = FrameCodeVerdict.CleanInWhatWasRead;
        var ordered = events.OrderBy(e => e.Picture).ThenBy(e => e.Kind).ToList();
        return new FrameCodeReport(ask.Source, ask.Rate.Value, ask.OutputRate.Value, fileRate, seen.Count, seen.Count(s => !s.Nothing))
        {
            FileGaps = gaps,
            FileMissing = missing,
            Interlaced = interlaced,
            Unread = Tally(seen.Where(s => s.Nothing).Select(s => FrameCodeReading.Words(s.Reason))),
            Outputs = [.. outputs],
            Pairs = [.. pairs],
            Events = [.. ordered.Take(MaxEvents)],
            EventsNotListed = Math.Max(0, ordered.Count - MaxEvents),
            Verdict = verdict,
        };
    }

    /// <summary>The file's own rate, where its clock skips (an interval well over the usual one, or none), and how far the others differ, ns:
    /// what its stamps are rounded to.</summary>
    private static (double Rate, int Gaps, int Missing, long Grain) Clock(List<Seen> seen)
    {
        var steps = new List<long>();
        for (var i = 1; i < seen.Count; i++)
        {
            var d = seen[i].TimeNs - seen[i - 1].TimeNs;
            if (d > 0)
                steps.Add(d);
        }
        if (steps.Count == 0)
        {
            // No two pictures lie apart: nothing says how much of the show passed between them.
            foreach (var s in seen)
                s.Gap = true;
            return (0, 0, 0, 0);
        }
        steps.Sort();
        var usual = steps[steps.Count / 2];
        // Rounded to a coarse clock, the intervals of a fast camera are one tick or two, and two is no gap.
        var tick = Array.Find(CoarseClocks, c => seen.TrueForAll(p => Math.Abs(p.TimeNs - Math.Round(p.TimeNs / c) * c) <= 2));
        var (least, most) = (long.MaxValue, 0L);
        var (gaps, missing, whole, count) = (0, 0, 0L, 0);
        for (var i = 1; i < seen.Count; i++)
        {
            var d = seen[i].TimeNs - seen[i - 1].TimeNs;
            if (d > 0 && d < usual * GapAt + Math.Max(1, tick))
            {
                (least, most) = (Math.Min(least, d), Math.Max(most, d));
                whole += d;
                count++;
                continue;
            }
            seen[i].Gap = true;
            gaps++;
            missing += d > 0 ? (int)Math.Min(1_000_000_000, Math.Round(d / (double)usual) - 1) : 0;
        }
        // The mean of the intervals, not the usual one: a container that rounds each stamp to a millisecond rounds none of their sum.
        return (count * 1e9 / whole, gaps, missing, most - least);
    }

    private static ImmutableArray<FrameCodeUnread> Tally(IEnumerable<string> why) =>
        [.. why.GroupBy(w => w, StringComparer.Ordinal).Select(g => new FrameCodeUnread(g.Key, g.Count())).OrderByDescending(u => u.Pictures).ThenBy(u => u.Why, StringComparer.Ordinal)];

    /// <summary>From one quarter to another, the short way round the code's wrap.</summary>
    private static int Apart(int from, int to) => ((to - from) % FrameCode.Steps + FrameCode.Steps + Half) % FrameCode.Steps - Half;

    /// <summary>From one quarter to another, the way round the wrap that lies nearest to so many.</summary>
    private static double Apart(int from, int to, double near)
    {
        var about = (long)Math.Round(near);
        return about + Apart(0, (int)(((to - from - about) % FrameCode.Steps + FrameCode.Steps) % FrameCode.Steps));
    }

    private static int Frame(int step) => ((step % FrameCode.Steps + FrameCode.Steps) % FrameCode.Steps) >> 2;

    // ---- one output ------------------------------------------------------------------------------------------

    private sealed class Judge(FrameCodeAsk ask, List<Seen> seen, double fileRate, long grain, (int Node, int Output) key, string id, List<FrameCodeEvent> events)
    {
        private readonly string _node = FrameCode.NodeWord(key.Node);
        private readonly double _refresh = ask.OutputRate.Value;

        /// <summary>The quarters the show moves on for each picture the output sends.</summary>
        private readonly double _unit = 4 * ask.Rate.Value / ask.OutputRate.Value;

        /// <summary>The output's pictures for each of the show's frames.</summary>
        private readonly double _share = ask.OutputRate.Value / ask.Rate.Value;

        /// <summary>The output's pictures for each of the file's.</summary>
        private readonly double _due = fileRate > 0 ? ask.OutputRate.Value / fileRate : 0;

        /// <summary>Whether the pictures are a clip's: every one the first quarter of a frame, drawn by no node, on an output that has another
        /// rate. A picture sent again and the clip's own frame still standing then say the same.</summary>
        private readonly bool _clip = ask.OutputRate.Value != ask.Rate.Value && Clip(seen, key);

        /// <summary>Whether a number may stand for more than one new picture, or a missed one look like none.</summary>
        private readonly bool _coarse = 4 * ask.Rate.Value / ask.OutputRate.Value < CoarseUnit && !Clip(seen, key);

        /// <summary>How many more of the output's pictures than one a number may stand for with nothing wrong.</summary>
        private readonly int _stands = (int)Math.Ceiling((1 + Slew) * ask.OutputRate.Value / (4 * ask.Rate.Value)) - 1;

        private readonly List<FrameCodeEvent> _steps = [];
        private readonly List<Step> _seen = [];
        private readonly List<string> _notes = [];
        private int _next;
        private int _same;
        private int _back;
        private int _torn;
        private int _changed;
        private int _notJudged;

        // The slips laid to whoever wrote the file, and the picture of the last one.
        private int _laid;
        private int _laidAt = int.MinValue;

        // From each number's first picture to the next number's: the quarters the show moved, and those due by the file's clock.
        private readonly List<(double Moved, double Due)> _paces = [];

        public FrameCodeOutputReport Run(int gaps, int interlaced)
        {
            var (read, bands, reversed, most, fewer) = (0, 0, 0, 0, 0);
            for (var i = 0; i < seen.Count; i++)
            {
                if (!seen[i].Outputs.TryGetValue(key, out var o))
                    continue;
                read++;
                o.Rows.Sort((a, b) => a.First.CompareTo(b.First));
                var here = Bands(o.Rows);
                if (here >= FrameCode.Bands)
                    bands++;
                fewer = here > most ? read - 1 : here < most ? fewer + 1 : fewer;
                most = Math.Max(most, here);
                if (o.Reversed)
                    reversed++;
                Whole(i, o.Rows);
            }
            var expected = ask.Expected.IsEmpty || ask.Expected.Any(e => (e.Node, e.Output) == key);
            var unread = Tally(seen.Where(s => !s.Outputs.ContainsKey(key)).Select(s => s.Nothing || s.Reason != FrameCodeRefusal.NoStrip
                ? FrameCodeReading.Words(s.Reason) : "not in the picture"));
            var report = new FrameCodeOutputReport(_node, id, key.Output, seen.Count, read) { ThreeBands = bands, Reversed = reversed, Unread = unread, Expected = expected };
            if (!expected)
                _notes.Add("not one of the outputs expected: it decides nothing");
            if (read == 0)
                return report with { Verdict = FrameCodeVerdict.NotSeen, Notes = ["not seen"] };

            var perPicture = fileRate / _refresh;
            // Under one and a half a picture sent twice may stand no longer than one sent once, and each is held against the clock instead.
            var fast = ask.Source == FrameCodeSource.Camera || _clip || perPicture >= 1.5 * (1 - 1e-3);
            var judged = ask.Source == FrameCodeSource.Camera ? perPicture >= CameraRatio * (1 - 1e-3) : !_clip || Locked || perPicture >= 2 * (1 - 1e-3);
            if (fast)
                Runs(judged);
            else
                PictureByPicture();
            Settle(judged);
            if (_laid > 0)
                _notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"the file runs at {fileRate:0.###} pictures a second and the output at {_refresh:0.###}: writing it at that rate alone drops or doubles one now and then"));

            var (showRate, rateApart, rateKnown) = Pace(fast, judged);
            var tooOften = !rateApart && TooOften();
            var held = ask.Source == FrameCodeSource.Capture && fileRate > 0 && perPicture < Holds;
            if (fileRate <= 0 && seen.Count > 1)
                _notes.Add("the file has no clock, every picture having the same time: no step was judged");
            if (tooOften)
            {
                _steps.RemoveAll(e => e.Kind != FrameCodeFinding.WentBack);
                _notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"the output changed its picture more often than {_refresh:0.###} times a second: say the output's own rate with refresh=; no step was judged"));
            }
            if (held && !rateApart)
                _notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"the file holds {fileRate:0.###} pictures a second of the {_refresh:0.###} the output sent: about {Math.Round((seen.Count - 1) * (1 / perPicture - 1)):0} are not in it, and what they showed is not known"));
            if (_coarse)
                _notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"the output sends {_refresh / ask.Rate.Value:0.##} pictures for each of the show's frames: one sent again, or one missed, may look like none"));
            if (rateApart)
            {
                _steps.RemoveAll(e => e.Kind != FrameCodeFinding.WentBack);
                _notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"by the file's clock the show ran at {showRate:0.###} frames a second, not {ask.Rate.Value:0.###}: the rate given is wrong, or the file plays at another speed than it was recorded; no step was judged"));
            }
            var unsaid = ask.Source == FrameCodeSource.Capture && ask.Refresh is null && perPicture >= 1.5 && Clip(seen, key);
            if (unsaid)
                _notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"a clip of whole frames in a file of {fileRate:0.###} pictures a second: say the output's own rate with refresh= and how evenly its frames stood is judged too"));
            if (!judged && ask.Source == FrameCodeSource.Capture && fileRate > 0 && !held)
                _notes.Add("a clip of whole frames is judged in a file at the output's own rate, or at twice that and more; no step was judged");
            else if (!judged && fileRate > 0 && ask.Source == FrameCodeSource.Camera)
                _notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"the camera takes {perPicture:0.##} pictures for each of the output's: under {CameraRatio} it cannot say whether one was held or missed"));
            if (interlaced > 0)
                _notes.Add(FrameCodeReading.Words(FrameCodeRefusal.Interlaced));
            if (bands < read)
                _notes.Add(string.Create(CultureInfo.InvariantCulture, $"all three bands read in {bands} of {read} pictures: a tear at a band not read is not seen"));
            // A capture sees the same bars in every picture: where one that is read elsewhere is not, part of the picture was not. A camera
            // loses one to every change of picture it takes in two halves.
            var partly = ask.Source == FrameCodeSource.Capture && fewer > 0;
            events.AddRange(_steps);

            int Of(FrameCodeFinding kind) => _steps.Where(e => e.Kind == kind).Sum(e => e.Count);
            report = report with
            {
                Next = _next,
                Same = _same,
                Repeated = Of(FrameCodeFinding.Repeated),
                Held = Of(FrameCodeFinding.Held),
                Missed = Of(FrameCodeFinding.Missed),
                WentBack = _back,
                Torn = _torn,
                ChangedWhileFilmed = _changed,
                NotJudged = _notJudged,
                ShowRate = showRate,
            };
            var faults = report.Repeated + report.Held + report.Missed + _back + _torn > 0;
            if (!faults && !rateApart && !rateKnown && _paces.Count > 0)
                _notes.Add("too short, or too uneven, to tell whether the rate given is the show's");
            var sure = judged && rateKnown && !rateApart && !tooOften && !held && interlaced == 0;
            if (_notJudged > 0)
                _notes.Add(string.Create(CultureInfo.InvariantCulture, $"{_notJudged} steps this recording cannot decide"));
            return report with
            {
                Notes = [.. _notes],
                Verdict = faults ? FrameCodeVerdict.Faults
                    : !sure || _next == 0 ? FrameCodeVerdict.CannotSay
                    : read < seen.Count || gaps > 0 || _notJudged > 0 || _coarse || partly || unsaid ? FrameCodeVerdict.CleanInWhatWasRead
                    : FrameCodeVerdict.Clean,
            };
        }

        /// <summary>The show's rate by the file's clock, whether that is another than the rate given, and whether the recording is long
        /// enough to tell. The speed is that of the steps that agree with the middle one: a hitch disagrees, and says nothing of it. Only
        /// where most steps agree on another speed is the rate wrong; steps that agree on none are the output's own faults.</summary>
        private (double Rate, bool Apart, bool Known) Pace(bool fast, bool judged)
        {
            if (_paces.Count == 0)
                return (0, false, false);
            // A step is whole quarters. A camera, or a file faster than the output, sees a change up to one of its own pictures late; a file
            // or a camera out of step with the output has one of the output's pictures more or less in some steps, and so has a clip's frame.
            // And the file's stamps are rounded.
            var picture = fast ? 4 * ask.Rate.Value / fileRate : 0;
            var loose = !judged || (!fast && Resampled());
            var room = 1.25 + picture + (loose || _clip ? _unit : 0) + (4 * ask.Rate.Value * grain / 1e9);
            // The rate given first: where most steps agree with it their mean says how nearly.
            var near = Near(1);
            if (near.Count < Agree * _paces.Count)
                near = Near(_paces.Select(p => p.Moved / p.Due).Order().ElementAt(_paces.Count / 2));
            var agree = near.Count >= Agree * _paces.Count;
            var all = agree ? near : _paces;
            var (moved, due) = (all.Sum(p => p.Moved), all.Sum(p => p.Due));
            var slack = 0.02 * due + 2 + 2 * picture + (loose ? _unit : 0);
            return (ask.Rate.Value * moved / due, agree && Math.Abs(moved - due) > slack, agree && slack < due / 2);

            List<(double Moved, double Due)> Near(double speed) => _paces.FindAll(p => Math.Abs(p.Moved - (speed * p.Due)) <= room);
        }

        /// <summary>Whether the number changed more often than the output's refresh allows. A long stand counts as no more than two
        /// refreshes, so that a hold does not make up for it.</summary>
        private bool TooOften() =>
            _paces.Count > 1.03 * _paces.Sum(p => Math.Min(2, p.Due / _unit)) + 2;

        /// <summary>Whether a capture takes each of the output's pictures once, but for a card's own clock.</summary>
        private bool Locked => Math.Abs(_due - 1) < 1 - Holds;

        /// <summary>Whether the file's rate is not the output's by more than its clock's own rounding: whoever wrote it then dropped or doubled
        /// a picture here and there, and at a half or a third of the rate chose which of the output's pictures to keep.</summary>
        private bool Resampled() =>
            fileRate > 0 && (fileRate < Holds * _refresh || Math.Abs(_due - 1) * seen.Count > 2e-3 + (grain * _refresh / 1e9));

        /// <summary>Whether one picture too few or too many is whoever wrote the file's. A file slower than the output drops one and a
        /// faster one doubles one, never the other way round, and the two clocks slip past each other by a whole picture no more often than
        /// their difference says. A file of half the output's rate or less takes whichever picture it likes.</summary>
        private bool Written(int i, int slip, double owed)
        {
            if (Math.Abs(slip) != 1 || !Resampled())
                return false;
            var beat = Math.Abs(_due - 1);
            if (_due < GapAt && (Math.Sign(slip) != Math.Sign(owed) || (_laidAt >= 0 && i - _laidAt < ((1 - Slew) / beat) - 1)))
                return false;
            (_laidAt, _laid) = (i, _laid + 1);
            return true;
        }

        private static bool Clip(List<Seen> seen, (int Node, int Output) key) =>
            key == (0, 0) && seen.TrueForAll(s => !s.Outputs.TryGetValue(key, out var o) || o.Rows.TrueForAll(r => (r.Step & 3) == 0));

        /// <summary>How many of the three bands a picture's strips are: a tear inside a band leaves two strips a few rows apart, and two
        /// bands lie many times their own height apart.</summary>
        private static int Bands(List<Row> rows)
        {
            var bands = 1;
            for (var i = 1; i < rows.Count; i++)
            {
                if (rows[i].First - rows[i - 1].Last > Math.Max(8, Math.Max(rows[i].Last - rows[i].First, rows[i - 1].Last - rows[i - 1].First)))
                    bands++;
            }
            return bands;
        }

        /// <summary>The strips of one picture that say another number than the strip above them.</summary>
        private static IEnumerable<(Row Above, Row Below)> Changes(List<Row> rows) =>
            rows.Zip(rows.Skip(1)).Where(p => p.First.Step != p.Second.Step);

        /// <summary>Whether a picture says one number. A capture's that says two is torn; a camera's changed while it was filmed.</summary>
        private void Whole(int i, List<Row> rows)
        {
            var changed = false;
            foreach (var (above, below) in Changes(rows))
            {
                changed = true;
                if (ask.Source == FrameCodeSource.Capture)
                    events.Add(Event(FrameCodeFinding.Torn, i, Frame(above.Step), Frame(below.Step), 1) with { FromRow = above.Last, ToRow = Math.Max(above.Last, below.First) });
            }
            if (!changed)
                return;
            if (ask.Source == FrameCodeSource.Capture)
                _torn++;
            else
                _changed++;
        }

        private FrameCodeEvent Event(FrameCodeFinding kind, int i, int from, int to, int count) =>
            new(kind, i + 1, (seen[i].TimeNs - seen[0].TimeNs) / 1e9, _node, key.Output, from, to, count);

        /// <summary>The output's pictures from one of the file's to another, not yet whole. The file's own are counted: no gap lies between two
        /// that are compared, and stamps may be rounded to more than a picture.</summary>
        private double Passed(int from, int to) => (to - from) * _due;

        /// <summary>One step between two pictures read: from one number to another, so many quarters, the output's pictures that passed, what
        /// rounding those to a whole number left out, and those the number says it sent. <see cref="Unsure"/> where the same number may be
        /// another picture, <see cref="Blind"/> where a picture between the two was not read and may have shown what is missing. A run of
        /// steps nothing breaks has one <see cref="Run"/>.</summary>
        private readonly record struct Step(int At, int Last, int From, int To, double Quarters, int Passed, double Owed, int Sent, bool Unsure, bool Blind, int Run)
        {
            public int Slip => Sent - Passed;
        }

        /// <summary>A file no faster than the output: each picture against the last one read, as many of the output's pictures on as the
        /// file's clock says passed.</summary>
        private void PictureByPicture()
        {
            var last = -1;
            var (change, gap, run) = (-1, false, 0);
            for (var i = 0; i < seen.Count; i++)
            {
                gap |= seen[i].Gap;
                if (!seen[i].Outputs.TryGetValue(key, out var now))
                    continue;
                if (last < 0 || gap)
                {
                    _notJudged += last >= 0 ? 1 : 0;
                    (last, change, gap, run) = (i, i, false, run + 1);
                    continue;
                }
                var before = seen[last].Outputs[key].Rows;
                var due = Passed(last, i);
                var passed = Math.Max(1, (int)Math.Round(due));
                var near = passed * _unit;
                if (Back(before, now.Rows, near, seen[i].Height, out var from, out var to))
                {
                    _back++;
                    _steps.Add(Event(FrameCodeFinding.WentBack, i, Frame(from), Frame(to), 1));
                    (last, change, run) = (i, i, run + 1);
                    continue;
                }
                // Of a torn picture's numbers the pair that fits best is taken: the tear is counted once, as a tear.
                var (step, sent) = (double.NaN, 0);
                foreach (var a in before)
                    foreach (var b in now.Rows)
                    {
                        var d = Apart(a.Step, b.Step, near);
                        var n = d < 0 ? 0 : Steps(d, passed);
                        if (double.IsNaN(step) || Math.Abs(n - passed) < Math.Abs(sent - passed))
                            (step, sent, from, to) = (d, n, a.Step, b.Step);
                    }
                // Where the show moves less than a quarter a picture, a new one may say the same as the last. A file at another rate than
                // the output's is only sure of the whole pictures between two of its own.
                var stood = Passed(change, i);
                var alike = _coarse && step == 0 && (Resampled() ? Math.Floor(stood - Slew) : Math.Round(stood)) <= _stands;
                _seen.Add(new Step(i, last, from, to, step, passed, due - passed, sent, alike, false, run));
                if (sent > 0)
                {
                    var moved = (seen[i].TimeNs - seen[change].TimeNs) / 1e9 * 4 * ask.Rate.Value;
                    _paces.Add((Apart(Newest(seen[change].Outputs[key].Rows), Newest(now.Rows), moved), moved));
                    change = i;
                }
                last = i;
            }
        }

        /// <summary>Says of each step what it was, once those beside it are known.</summary>
        private void Settle(bool judged)
        {
            for (var k = 0; k < _seen.Count; k++)
            {
                var s = _seen[k];
                if (s.Slip == 0 && TwoFit(s) && Beside(k) is var more and not 0)
                {
                    s = more > 0 ? s with { Sent = s.Sent + 1 } : s with { Unsure = true };
                    _seen[k] = s;
                }
                // A picture held and the next one left out are the output's two, never the file's one.
                var made = _due < GapAt && (Against(k - 1, s.Slip) || Against(k + 1, s.Slip));
                if (s.Slip == 0 && !s.Unsure)
                    _next++;
                else if (s.Unsure || !judged || s.Blind || (!made && Written(s.At, s.Slip, s.Owed)))
                    _notJudged++;
                else if (s.Slip < 0)
                    Again(s.At, s.Last, s.From, -s.Slip);
                else
                    Skipped(s.At, s.From, s.To, s.Slip);
            }
        }

        private bool Against(int k, int slip) => k >= 0 && k < _seen.Count && !_seen[k].Unsure && _seen[k].Slip * slip < 0;

        /// <summary>Whether a step that is as long as it may be is also as short as one with a picture missed: at half the output's rate a
        /// refresh beside a quarter's boundary may move three quarters, and so may two.</summary>
        private bool TwoFit(Step s) => !_coarse && s.Quarters > (s.Passed * _unit) + (_unit / 4) && s.Quarters >= ((s.Passed + 1) * _unit) - 1 - Slew;

        /// <summary>How many steps to either side say which it was: over more, the file's clock and the show's may drift by half a quarter.</summary>
        private const int Beyond = 200;

        /// <summary>Whether a step that may be one picture or two was one (0), two (1), or cannot be told (-1). The number runs a part of a
        /// quarter ahead of the show and never more than one level on: a third level is a picture missed, and both levels seen on one side of
        /// the step leave no room for one.</summary>
        private int Beside(int k)
        {
            double Ahead(int j) => _seen[j].Quarters - (_seen[j].Sent * _unit);
            var (level, low) = (-Ahead(k), -Ahead(k));
            for (var j = k - 1; j >= Math.Max(0, k - Beyond) && _seen[j].Run == _seen[k].Run; j--)
            {
                level -= Ahead(j);
                if (level > -0.5)
                    return 0;
                if (level < low - 0.5)
                    return 1;
            }
            level = 0;
            for (var j = k + 1; j < Math.Min(_seen.Count, k + Beyond) && _seen[j].Run == _seen[k].Run; j++)
            {
                level += Ahead(j);
                if (level < -0.5)
                    return 0;
                if (level > 0.5)
                    return 1;
            }
            return -1;
        }

        /// <summary>A file faster than the output shows each of its pictures several times: how long each number stands, and whether the
        /// next one follows it. A number stands at least from its first picture to its last, whatever a mixed exposure hid between two.</summary>
        private void Runs(bool judged)
        {
            var last = -1;
            var (number, first, until, run) = (0, 0, 0, 0);
            var (gap, unread) = (false, false);
            for (var i = 0; i < seen.Count; i++)
            {
                gap |= seen[i].Gap;
                if (!seen[i].Outputs.TryGetValue(key, out var now))
                {
                    unread = true;
                    continue;
                }
                var newest = Newest(now.Rows);
                var before = last >= 0 ? seen[last].Outputs[key].Rows : null;
                if (before is null || gap)
                {
                    if (before is not null)
                    {
                        Stood(judged, number, first, until);
                        _notJudged++;
                    }
                    (last, number, first, until, gap, unread, run) = (i, newest, i, i, false, false, run + 1);
                    continue;
                }
                if (Back(before, now.Rows, 0, seen[i].Height, out var from, out var to))
                {
                    Stood(judged, number, first, until);
                    _back++;
                    _steps.Add(Event(FrameCodeFinding.WentBack, i, Frame(from), Frame(to), 1));
                    (last, number, first, until, unread, run) = (i, newest, i, i, false, run + 1);
                    continue;
                }
                last = i;
                var step = Apart(number, newest);
                if (step <= 0)
                {
                    // An older number than the newest seen is a band the picture before did not have.
                    _same++;
                    if (step == 0)
                        (until, unread) = (i, false);
                    continue;
                }
                if (_clip)
                {
                    Turned(judged && !unread, number, newest, first, i);
                }
                else
                {
                    _seen.Add(new Step(i, i, number, newest, step, 1, 0, Steps(step, 1), false, unread, run));
                    Stood(judged, number, first, until);
                }
                _paces.Add((step, (seen[i].TimeNs - seen[first].TimeNs) / 1e9 * 4 * ask.Rate.Value));
                (number, first, until, unread) = (newest, i, i, false);
            }
            if (last >= 0)
                Stood(judged, number, first, until);
        }

        // How far a clip's frames run behind an even pattern, in the output's pictures, the least and the most of it, and whether the frame
        // that stands was seen to come.
        private double _behind;
        private double _least;
        private double _most;
        private bool _begun;

        /// <summary>A clip's frame gave way to a later one. On an output of another rate its frames stand by turns for the whole number of
        /// pictures under and over their share, or are left out by turns; and they come evenly, never a whole share off their place.</summary>
        private void Turned(bool judged, int number, int next, int first, int i)
        {
            var frames = Apart(number, next) / 4;
            var stood = Refreshes(first, i);
            var found = judged ? Fault(stood, 1) : (Over: 0, Left: 0, Unsure: true);
            if (found.Over + found.Left > 0 && Locked && Math.Sign(_due - 1) is var slip and not 0 && Fault(stood + slip, 1 + Math.Max(0, slip)) is (0, 0, _) && Written(i, slip, slip))
                found = (0, 0, true);
            if (found.Over > 0)
                Stand(number, first, found.Over);
            if (found.Left > 0)
                _steps.Add(Event(FrameCodeFinding.Missed, i, Frame(number + 4), Frame(next - 4), found.Left));
            if (found.Unsure)
                _notJudged++;
            if (found != (0, 0, false))
            {
                Start();
                return;
            }
            _next++;
            if (_begun)
            {
                _behind += stood - (frames * _share);
                (_least, _most) = (Math.Min(_least, _behind), Math.Max(_most, _behind));
            }
            _begun = true;

            // The output's pictures it stood too long, the frames left out too many where so many pictures may each have brought one, and
            // whether it cannot be told.
            (int Over, int Left, bool Unsure) Fault(int pictures, int each)
            {
                var (over, left) = (Math.Max(0, pictures - Longest - each + 1), Math.Max(0, frames - Math.Max(each, (int)Math.Ceiling((each / _share) - 1e-6))));
                if (over + left > 0 || !_begun)
                    return (over, left, false);
                var behind = _behind + pictures - (frames * _share);
                var (room, off) = (Math.Min(1, _share), Math.Max(_most, behind) - Math.Min(_least, behind));
                // Just a whole share off is what the two clocks' own drift does as well; short of its share a frame is no picture lost.
                return off < room - 1e-6 ? (0, 0, false) : off < room + 0.1 ? (0, 0, true) : behind > _most ? (1, 0, false) : _share < 1 ? (0, 1, false) : (0, 0, true);
            }
        }

        /// <summary>Begins a clip's pattern anew, at a frame that was seen to come or at one that stood already.</summary>
        private void Start(bool begun = true) => (_behind, _least, _most, _begun) = (0, 0, 0, begun);

        /// <summary>The most of the output's pictures a clip's frame stands for.</summary>
        private int Longest => Math.Max(1, (int)Math.Ceiling(_share - 1e-6));

        /// <summary>The output's whole pictures from one of the file's to another: right for a file that takes each once, or twice and more.</summary>
        private int Refreshes(int from, int to) => (int)Math.Round(Passed(from, to));

        /// <summary>Whether one number stood for more of the output's pictures than it may: certain once its first and its last picture lie
        /// further apart than that many refreshes.</summary>
        private void Stood(bool judged, int number, int first, int until)
        {
            if (_clip)
            {
                // The last frame before the recording ends or breaks off: it stood from its first picture to its last at the least.
                if (judged && Refreshes(first, until) + (Locked ? 1 : 0) - Longest is > 0 and var over)
                    Stand(number, first, over);
                Start(false);
                return;
            }
            var stood = (seen[until].TimeNs - seen[first].TimeNs) / 1e9 * _refresh;
            // From the first to the last of the file's pictures of one the output sent there is less than a refresh, and of one sent twice at
            // the least half as many pictures again: between the two for a file that has few, and a little over a refresh for one with many.
            var few = ((Math.Ceiling(1 / _due) + Math.Floor(2 / _due)) / 2) - 1;
            var most = Math.Min(1.1 + (grain * _refresh / 1e9), few * _due);
            if (!judged || stood <= most)
                return;
            if (stood <= _stands + 1.1 + (grain * _refresh / 1e9))
            {
                _notJudged++;
                return;
            }
            Stand(number, first, Math.Max(1, (int)Math.Round(stood + _due) - 1 - _stands));
        }

        private void Stand(int number, int first, int more) =>
            _steps.Add(Event(ask.Source == FrameCodeSource.Camera ? FrameCodeFinding.Held : FrameCodeFinding.Repeated, first, Frame(number), Frame(number), more));

        /// <summary>A repeat; one that follows straight on another of the same picture is the same one, longer.</summary>
        private void Again(int i, int last, int step, int count)
        {
            if (_steps.Count > 0 && _steps[^1] is { Kind: FrameCodeFinding.Repeated } r && r.FromFrame == Frame(step) && r.Picture + r.Count == last + 2)
                _steps[^1] = r with { Count = r.Count + count };
            else
                _steps.Add(Event(FrameCodeFinding.Repeated, i, Frame(step), Frame(step), count));
        }

        private void Skipped(int i, int from, int to, int count)
        {
            var first = Frame((int)Math.Round(from + _unit));
            var end = Frame((int)Math.Round(to - _unit));
            _steps.Add(Event(FrameCodeFinding.Missed, i, first, end, count));
        }

        /// <summary>How many of the output's pictures a step of so many quarters is, where so many were due. A quarter either way is the
        /// refresh falling beside a quarter's boundary, and no more than that is let pass.</summary>
        private int Steps(double quarters, int due)
        {
            if (quarters <= 0)
                return 0;
            if (Math.Abs(quarters - due * _unit) <= 1 + Slew)
                return due;
            return Math.Max(1, (int)(quarters > due * _unit ? Math.Ceiling((quarters - 1 - Slew) / _unit) : Math.Floor((quarters + 1 + Slew) / _unit)));
        }

        private static int Newest(List<Row> rows)
        {
            var newest = rows[0].Step;
            foreach (var r in rows)
                if (Apart(newest, r.Step) > 0)
                    newest = r.Step;
            return newest;
        }

        /// <summary>Whether a picture says an earlier number than the last one on the same rows. Two rows apart prove nothing: a display
        /// and a camera both go down the picture as they work.</summary>
        private bool Back(List<Row> before, List<Row> now, double near, int height, out int from, out int to)
        {
            var together = false;
            foreach (var a in before)
                foreach (var b in now)
                {
                    var shared = Math.Min(a.Last, b.Last) - Math.Max(a.First, b.First) + 1;
                    if (shared * 2 < Math.Min(a.Last - a.First, b.Last - b.First) + 1)
                        continue;
                    together = true;
                    if (Apart(a.Step, b.Step, near) >= 0)
                        continue;
                    (from, to) = (a.Step, b.Step);
                    return true;
                }
            (from, to) = (Newest(before), Newest(now));
            return !together && height > 0 && before.TrueForAll(a => now.TrueForAll(b => Apart(a.Step, b.Step, near) < -_unit - 1));
        }
    }

    // ---- outputs side by side --------------------------------------------------------------------------------

    /// <summary>Every two outputs seen in the same picture, compared where their strips lie at about the same height: a rolling shutter
    /// takes two heights at two moments, and a display draws two at two. Two displays draw a frame up to a refresh apart, so a frame's
    /// difference, or a refresh's where the show moves on further in one, is told and is no fault; two frames or more is. At different heights
    /// only a difference those two cannot make up is judged: more than that past one of the camera's pictures and one of the output's.</summary>
    private static List<FrameCodePair> InStep(FrameCodeAsk ask, double fileRate, List<Seen> seen, List<(int Node, int Output)> keys, List<FrameCodeEvent> events)
    {
        // A step is whole quarters, and the file's own rate is known to a few millionths.
        var beside = Math.Max(6, Math.Ceiling(4 * ask.Rate.Value / ask.OutputRate.Value - 1e-3) + 1);
        var acrossHeights = fileRate > 0 ? Math.Ceiling(beside + 1 + 4 * ask.Rate.Value / ask.OutputRate.Value + 4 * ask.Rate.Value / fileRate - 1e-3) : double.PositiveInfinity;
        var pairs = new List<FrameCodePair>();
        for (var a = 0; a < keys.Count; a++)
            for (var b = a + 1; b < keys.Count; b++)
            {
                var (same, one, apart, furthest, unlike) = (0, 0, 0, 0, 0);
                FrameCodeEvent? open = null;
                for (var i = 0; i < seen.Count; i++)
                {
                    if (!seen[i].Outputs.TryGetValue(keys[a], out var left) || !seen[i].Outputs.TryGetValue(keys[b], out var right))
                        continue;
                    var (l, r) = (from x in left.Rows from y in right.Rows orderby Math.Abs(x.Middle - y.Middle) select (x, y)).First();
                    var d = Math.Abs(Apart(l.Step, r.Step));
                    if (Math.Abs(l.Middle - r.Middle) * 10 > seen[i].Height && d <= acrossHeights)
                    {
                        unlike++;
                        continue;
                    }
                    furthest = Math.Max(furthest, d);
                    if (d <= 1)
                        same++;
                    else if (d <= beside)
                        one++;
                    else
                    {
                        apart++;
                        open ??= new FrameCodeEvent(FrameCodeFinding.OutOfStep, i + 1, (seen[i].TimeNs - seen[0].TimeNs) / 1e9,
                            FrameCode.NodeWord(keys[b].Node), keys[b].Output, Frame(l.Step), Frame(r.Step), 0);
                        open = open with { Count = open.Count + 1 };
                        continue;
                    }
                    if (open is not null)
                        events.Add(open);
                    open = null;
                }
                if (open is not null)
                    events.Add(open);
                if (same + one + apart + unlike > 0)
                    pairs.Add(new FrameCodePair(FrameCode.NodeWord(keys[a].Node), keys[a].Output, FrameCode.NodeWord(keys[b].Node), keys[b].Output, same, one, apart, furthest / 4.0, unlike));
            }
        return pairs;
    }

    // ---- the words -------------------------------------------------------------------------------------------

    public static string Words(FrameCodeVerdict verdict) => verdict switch
    {
        FrameCodeVerdict.Clean => "clean",
        FrameCodeVerdict.Faults => "faults found",
        FrameCodeVerdict.CleanInWhatWasRead => "clean in what was read",
        FrameCodeVerdict.NotSeen => "not seen",
        _ => "cannot say",
    };

    /// <summary>The report for a person: what was read, each output, the findings and what a recording of this kind can never say.</summary>
    public string Text()
    {
        var sb = new StringBuilder();
        void Line(FormattableString s) => sb.Append(s.ToString(CultureInfo.InvariantCulture)).Append('\n');
        Line($"{(Source == FrameCodeSource.Capture ? "capture" : "camera")}: {Pictures} pictures at {FileRate:0.###} a second, {Read} with a frame code read; the show at {Rate:0.###}, the output at {OutputRate:0.###}");
        foreach (var u in Unread)
            Line($"  not read: {u.Pictures}, {u.Why}");
        if (Stopped.Length > 0)
            Line($"  not read to its end: {Stopped}");
        if (FileGaps > 0)
            Line($"  the file's own clock skips in {FileGaps} places ({FileMissing} pictures): the file's gap, not the output's");
        foreach (var o in Outputs)
        {
            var name = o.NodeId.Length > 0 && !string.Equals(o.NodeId, o.Node, StringComparison.OrdinalIgnoreCase) ? $"{o.NodeId} ({o.Node})" : o.Node;
            var part = o.Verdict == FrameCodeVerdict.CleanInWhatWasRead && o.Read < o.Pictures
                ? string.Create(CultureInfo.InvariantCulture, $", {o.Pictures - o.Read} of {o.Pictures} not read") : "";
            Line($"node {name} output {o.Output}: {Words(o.Verdict)}{part}");
            if (o.Read == 0)
                continue;
            if (Source == FrameCodeSource.Capture)
                Line($"  read {o.Read} of {o.Pictures}; next {o.Next}, repeated {o.Repeated}, missed {o.Missed}, went back {o.WentBack}, torn {o.Torn}");
            else
                Line($"  read {o.Read} of {o.Pictures}; next {o.Next}, same frame still showing {o.Same}, held {o.Held}, missed {o.Missed}, went back {o.WentBack}, changed while being filmed {o.ChangedWhileFilmed}");
            foreach (var u in o.Unread)
                Line($"  not read: {u.Pictures}, {u.Why}");
            if (o.Reversed > 0)
                Line($"  mirrored or upside down in {o.Reversed}");
            foreach (var n in o.Notes)
                Line($"  {n}");
        }
        foreach (var p in Pairs)
        {
            Line($"node {p.NodeA} output {p.OutputA} beside node {p.NodeB} output {p.OutputB}: {(p.Compared == 0 ? "not compared" : string.Create(CultureInfo.InvariantCulture, $"same frame {p.Same}, a frame or a refresh apart {p.WithinOne}, further {p.Apart}, {p.Furthest:0.##} frames at the most"))}");
            if (p.NotCompared > 0)
                Line($"  not compared in {p.NotCompared}: their bars lie at different heights, which a camera takes at different moments; put the outputs side by side");
        }
        foreach (var e in Events)
            Line($"{e.Words()}");
        if (EventsNotListed > 0)
            Line($"and {EventsNotListed} more, counted above");
        Line($"{(Source == FrameCodeSource.Capture ? "A capture cannot say when light left the display, what the projector did after the cable, whether the card itself repeated or dropped a picture unless the file's clock shows it, or that the file was damaged where its decoder did not notice." : "A camera cannot say when within a frame the light changed, a tear from its own rolling shutter, or that the file was damaged where its decoder did not notice.")}");
        Line($"{Words(Verdict)}");
        return sb.ToString();
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>The report as JSON, for a file of evidence or a script.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json);
}
