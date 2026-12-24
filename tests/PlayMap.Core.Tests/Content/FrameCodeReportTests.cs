using System.Collections.Immutable;
using System.Text.Json.Nodes;
using PlayMap.Core.Content;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;

namespace PlayMap.Core.Tests.Content;

/// <summary>What a recording of frame codes is said to show, held on scripted readings: each fault found where it was put and nowhere
/// else, the code's wrap, a refresh beside a frame's boundary, and every case the recording cannot decide said as that and never as a
/// fault or as clean.</summary>
public sealed class FrameCodeReportTests
{
    private const int Height = 1080;
    private const int Node = 0xC0DE;

    private static readonly FrameCodeLayout Layout = FrameCode.Layout(1920, Height);
    private static readonly FrameCodeAsk Capture = new(FrameCodeSource.Capture, FrameRate.Fps60);
    private static readonly FrameCodeAsk Camera = new(FrameCodeSource.Camera, FrameRate.Fps60);

    // ---- a capture -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(100)]
    [InlineData(FrameCode.Steps - 4 * 50)]
    public void EveryPictureNextIsCleanAcrossTheWrapToo(int start)
    {
        var report = Of(Capture, 60, Enumerable.Range(0, 120).Select(i => Whole(start + 4L * i)));
        Assert.Equal(FrameCodeVerdict.Clean, report.Verdict);
        Assert.Equal(0, report.ExitCode);
        Assert.Empty(report.Events);
        var o = Assert.Single(report.Outputs);
        Assert.Equal(("C0DE", 1, 120, 120, 119, 120), (o.Node, o.Output, o.Pictures, o.Read, o.Next, o.ThreeBands));
        Assert.Equal(60, o.ShowRate, 6);
        Assert.Equal(60, report.FileRate, 6);
        Assert.Empty(o.Notes);
    }

    [Fact]
    public void ARepeatAMissAndAStepBackAreEachSaidWhereTheyAre()
    {
        // Frame 20 left out; 41 sent three times; back from 70 to 65.
        var frames = Enumerable.Range(0, 120).SelectMany(f => f switch { 20 => (int[])[], 41 => [41, 41, 41], _ => [f] }).ToList();
        frames.InsertRange(frames.IndexOf(70) + 1, [65, 66, 67, 68, 69, 70]);
        var report = Of(Capture, 60, frames.Select(f => Whole(4L * f)));
        Assert.Equal(FrameCodeVerdict.Faults, report.Verdict);
        Assert.Equal(2, report.ExitCode);
        Assert.Collection(report.Events,
            e => Assert.Equal((FrameCodeFinding.Missed, 21, 20, 20, 1), (e.Kind, e.Picture, e.FromFrame, e.ToFrame, e.Count)),
            e => Assert.Equal((FrameCodeFinding.Repeated, 42, 41, 41, 2), (e.Kind, e.Picture, e.FromFrame, e.ToFrame, e.Count)),
            e => Assert.Equal((FrameCodeFinding.WentBack, 73, 70, 65, 1), (e.Kind, e.Picture, e.FromFrame, e.ToFrame, e.Count)));
        var o = Assert.Single(report.Outputs);
        Assert.Equal((2, 1, 1, 0), (o.Repeated, o.Missed, o.WentBack, o.Torn));
        Assert.Equal(o.Read - 1, o.Next + o.Repeated + 2);
        Assert.Contains("picture 42 (0.683 s), node C0DE output 1: frame 41 repeated twice", report.Text(), StringComparison.Ordinal);
        Assert.EndsWith("faults found\n", report.Text(), StringComparison.Ordinal);
    }

    [Fact]
    public void AMissAcrossTheWrapNamesTheNumbersEitherSideOfIt()
    {
        var report = Of(Capture, 60, Enumerable.Range(65_500, 100).Where(f => f is not (65_535 or 65_536 or 65_537)).Select(f => Whole(4L * f)));
        var e = Assert.Single(report.Events);
        Assert.Equal((FrameCodeFinding.Missed, 65_535, 1, 3), (e.Kind, e.FromFrame, e.ToFrame, e.Count));
        Assert.EndsWith("frames 65535 to 1 missed", e.Words(), StringComparison.Ordinal);
    }

    [Fact]
    public void ARefreshBesideAFramesBoundaryIsNoFault()
    {
        // The output samples the show's clock right at the boundary, and the clock slews a few microseconds either way.
        var rng = new Pcg32(17);
        var steps = new List<long>();
        for (var i = 1; i <= 600; i++)
            steps.Add(FrameCode.StepAt(i / 60.0 + rng.Range(-20e-6, 20e-6), 60));
        var plain = steps.Zip(steps.Skip(1), (a, b) => (b >> 2) - (a >> 2)).ToList();
        Assert.Contains(0L, plain);
        Assert.Contains(2L, plain);
        var report = Of(Capture, 60, steps.Select(s => Whole(s)));
        Assert.Equal(FrameCodeVerdict.Clean, report.Verdict);
        Assert.Equal(599, Assert.Single(report.Outputs).Next);

        // The very same, with one picture sent again and one left out: only those two are told.
        steps[200] = steps[199];
        steps.RemoveAt(400);
        report = Of(Capture, 60, steps.Select(s => Whole(s)));
        var o = Assert.Single(report.Outputs);
        Assert.Equal((1, 2), (o.Repeated, o.Missed));
        Assert.Equal([201, 202, 401], report.Events.Select(e => e.Picture));
    }

    [Fact]
    public void AGapInTheFilesClockIsTheFiles()
    {
        // Three pictures never written: the file's clock says so, and the show moved on as far.
        var pictures = Enumerable.Range(0, 120).Where(i => i is < 50 or > 52).Select(i => At(i, 60, Whole(4L * i)));
        var report = FrameCodeReport.Of(Capture, pictures);
        Assert.Equal((1, 3), (report.FileGaps, report.FileMissing));
        Assert.Empty(report.Events);
        Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);
        Assert.Equal(3, report.ExitCode);
        Assert.Contains("the file's gap, not the output's", report.Text(), StringComparison.Ordinal);

        // A clock that goes back is the file's as well.
        report = FrameCodeReport.Of(Capture, Enumerable.Range(0, 120).Select(i => At(i < 60 ? i : i - 30, 60, Whole(4L * i))));
        Assert.Equal(1, report.FileGaps);
        Assert.Empty(report.Events);
    }

    [Fact]
    public void AnUnreadPictureIsCountedWithItsReasonAndNeverFilledIn()
    {
        var report = Of(Capture, 60, Enumerable.Range(0, 120).Select(i => i switch
        {
            30 or 31 => Nothing(FrameCodeRefusal.TooFaint),
            90 => Nothing(FrameCodeRefusal.CheckBitsWrong),
            _ => Whole(4L * i),
        }));
        Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);
        Assert.Equal(3, report.ExitCode);
        Assert.Empty(report.Events);
        Assert.Equal([new FrameCodeUnread("too faint", 2), new FrameCodeUnread("check bits wrong", 1)], report.Unread.AsEnumerable());
        var o = Assert.Single(report.Outputs);
        Assert.Equal((117, 116), (o.Read, o.Next));
        Assert.Contains("clean in what was read, 3 of 120 not read", report.Text(), StringComparison.Ordinal);

        // A frame lost behind an unread picture is missed all the same; which one cannot be known, and is not said.
        var frames = Enumerable.Range(0, 121).Where(f => f != 31).ToList();
        report = Of(Capture, 60, frames.Select(f => f == 30 ? Nothing(FrameCodeRefusal.TooFaint) : Whole(4L * f)));
        var e = Assert.Single(report.Events);
        Assert.Equal((FrameCodeFinding.Missed, 30, 31, 1), (e.Kind, e.FromFrame, e.ToFrame, e.Count));
        Assert.EndsWith("1 missed of frames 30 to 31", e.Words(), StringComparison.Ordinal);
    }

    [Fact]
    public void ATearIsBothNumbersAndWhereAndTakesNoStepWithIt()
    {
        var middle = Layout.Middle;
        var report = Of(Capture, 60, Enumerable.Range(0, 120).Select(i => i switch
        {
            // Inside the middle band; between the middle band and the bottom one.
            60 => Reading(Row(4 * 59, Layout.Top), new Strip(4 * 59, middle, middle + 19), new Strip(4 * 60, middle + 21, middle + 59), Row(4 * 60, Layout.Bottom)),
            80 => Reading(Row(4 * 79, Layout.Top), Row(4 * 79, middle), Row(4 * 80, Layout.Bottom)),
            _ => Whole(4L * i),
        }));
        Assert.Collection(report.Events,
            e => Assert.Equal((FrameCodeFinding.Torn, 61, 59, 60, middle + 19, middle + 21), (e.Kind, e.Picture, e.FromFrame, e.ToFrame, e.FromRow, e.ToRow)),
            e => Assert.Equal((FrameCodeFinding.Torn, 81, 79, 80, middle + 59, Layout.Bottom), (e.Kind, e.Picture, e.FromFrame, e.ToFrame, e.FromRow, e.ToRow)));
        var o = Assert.Single(report.Outputs);
        Assert.Equal((2, 0, 0, 0, 119, 120), (o.Torn, o.Repeated, o.Missed, o.WentBack, o.Next, o.ThreeBands));

        // Torn in every picture, as an output that waits for no vblank is: every step is still a step.
        report = Of(Capture, 60, Enumerable.Range(1, 119).Select(i => Reading(Row(4 * i, Layout.Top), Row(4 * i, middle), Row(4 * i + 4, Layout.Bottom))));
        o = Assert.Single(report.Outputs);
        Assert.Equal((119, 0, 0, 0), (o.Torn, o.Repeated, o.Missed, o.WentBack));
    }

    [Fact]
    public void ABandNotReadIsSaidForATearMayLieThere()
    {
        var report = Of(Capture, 60, Enumerable.Range(0, 60).Select(i => Reading(Row(4 * i, Layout.Middle))));
        var o = Assert.Single(report.Outputs);
        Assert.Equal(0, o.ThreeBands);
        Assert.Contains(o.Notes, n => n.StartsWith("all three bands read in 0 of 60", StringComparison.Ordinal));
        Assert.Equal(FrameCodeVerdict.Clean, report.Verdict);

        // A mask hides a bar in every picture. One that comes and goes in a capture was there and was not read.
        report = Of(Capture, 60, Enumerable.Range(0, 60).Select(i => i == 30 ? Reading(Row(4 * i, Layout.Middle), Row(4 * i, Layout.Bottom)) : Whole(4L * i)));
        Assert.Equal((FrameCodeVerdict.CleanInWhatWasRead, 3), (report.Verdict, report.ExitCode));
        report = Of(Capture, 60, Enumerable.Range(0, 60).Select(i => i < 59 ? Reading(Row(4 * i, Layout.Middle), Row(4 * i, Layout.Bottom)) : Whole(4L * i)));
        Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);
    }

    [Fact]
    public void AnOutputOfAnotherRateIsJudgedByItsOwn()
    {
        // 60 frames a second on a 50 Hz output: a frame is left out now and then by design.
        var steps = Enumerable.Range(0, 200).Select(i => Whole(FrameCode.StepAt(i / 50.0, 60))).ToList();
        var ask = Capture with { Refresh = FrameRate.Fps50 };
        Assert.Equal(FrameCodeVerdict.Clean, Of(ask, 50, steps).Verdict);
        steps.RemoveAt(100);
        var missed = Assert.Single(Of(ask, 50, steps).Events);
        Assert.Equal((FrameCodeFinding.Missed, 1, 101), (missed.Kind, missed.Count, missed.Picture));

        // 120 Hz: the two halves of a frame are two pictures, and one sent twice is seen though its frame's number was due twice.
        ask = Capture with { Refresh = new FrameRate(120, 1) };
        steps = [.. Enumerable.Range(0, 240).Select(i => Whole(FrameCode.StepAt(i / 120.0, 60)))];
        Assert.Equal(FrameCodeVerdict.Clean, Of(ask, 120, steps).Verdict);
        steps[101] = steps[100];
        var o = Assert.Single(Of(ask, 120, steps).Outputs);
        Assert.Equal((1, 1), (o.Repeated, o.Missed));
    }

    [Fact]
    public void APictureTheFilesOwnRateDoublesIsNotTheOutputs()
    {
        // A 60 Hz output written at 50 pictures a second: one in six is left out by the writer.
        var report = Of(Capture, 50, Enumerable.Range(0, 200).Select(i => Whole(FrameCode.StepAt(Math.Floor(i / 50.0 * 60) / 60, 60))));
        var o = Assert.Single(report.Outputs);
        Assert.Empty(report.Events);
        Assert.True(o.NotJudged > 30, $"{o.NotJudged}");
        Assert.Equal(FrameCodeVerdict.CannotSay, report.Verdict);
        Assert.Contains(o.Notes, n => n.Contains("about 40 are not in it", StringComparison.Ordinal));
        Assert.Contains(o.Notes, n => n.StartsWith("the file runs at 50 pictures a second and the output at 60", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(FrameCodeSource.Capture, 60, 50)]
    [InlineData(FrameCodeSource.Camera, 240, 7.5)]
    public void AFileWhoseClockRunsAtAnotherSpeedJudgesNoStep(FrameCodeSource source, double taken, double shown)
    {
        // The rate typed is not the show's; a phone's slow motion exported at an eighth of its speed.
        var stretch = 60 / shown;
        var report = FrameCodeReport.Of(new FrameCodeAsk(source, FrameRate.Fps60),
            Enumerable.Range(0, 480).Select(i => At(i, taken / stretch, Whole(FrameCode.StepAt(Math.Floor(i / taken * 60) / 60, 60)))));
        var o = Assert.Single(report.Outputs);
        Assert.Empty(report.Events);
        Assert.Equal((0, 0, 0), (o.Repeated, o.Held, o.Missed));
        Assert.Equal(FrameCodeVerdict.CannotSay, report.Verdict);
        Assert.Equal(shown, o.ShowRate, 0.2);
        Assert.Contains(o.Notes, n => n.StartsWith("by the file's clock the show ran at", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(FrameCodeSource.Capture, 60, 120)]
    [InlineData(FrameCodeSource.Capture, 60, 600)]
    [InlineData(FrameCodeSource.Camera, 240, 480)]
    [InlineData(FrameCodeSource.Camera, 240, 2400)]
    public void AHitchHoweverLongIsAFindingAndNotAnotherRate(FrameCodeSource source, double taken, int pictures)
    {
        // The refresh each of the recording's pictures falls in; frame 50 is where it goes wrong.
        var ask = new FrameCodeAsk(source, FrameRate.Fps60);
        var refreshes = Enumerable.Range(0, pictures).Select(i => i * 60 / (int)taken).ToList();
        foreach (var n in (int[])[1, 5, 6, 10, 30])
        {
            var report = Of(ask, taken, refreshes.Select(r => Whole(4L * (r < 50 ? r : r + n))));
            var o = Assert.Single(report.Outputs);
            Assert.Equal((n, 0, 0, 2), (o.Missed, o.Repeated, o.Held, report.ExitCode));
            Assert.Equal((FrameCodeFinding.Missed, 50, 49 + n), (report.Events.Single().Kind, report.Events[0].FromFrame, report.Events[0].ToFrame));
            Assert.Equal(60, o.ShowRate, 1e-6);

            // Shown n times more, and then on from where it stood: a player that stalls.
            report = Of(ask, taken, refreshes.Select(r => Whole(4L * (r < 50 ? r : Math.Max(50, r - n)))));
            o = Assert.Single(report.Outputs);
            Assert.Equal((0, n, 2), (o.Missed, o.Repeated + o.Held, report.ExitCode));
            Assert.Equal(60, o.ShowRate, 1e-6);

            // And then on where it would have been.
            report = Of(ask, taken, refreshes.Select(r => Whole(4L * (r >= 50 && r < 50 + n ? 50 : r))));
            o = Assert.Single(report.Outputs);
            Assert.Equal((n - 1, n - 1), (o.Missed, o.Repeated + o.Held));
        }
    }

    [Fact]
    public void ManyHitchesAreNoOtherRateAndAWrongRateIsOneUnderHitches()
    {
        // One frame in ten never sent: the count ran at 66 a second and the output's steps are still its own.
        var report = Of(Capture, 60, Enumerable.Range(0, 600).Select(i => Whole(4L * (i + i / 10))));
        var o = Assert.Single(report.Outputs);
        Assert.Equal((59, FrameCodeVerdict.Faults), (o.Missed, report.Verdict));
        Assert.Equal(60, o.ShowRate, 1e-6);

        // The show at 50 and two hitches: the rate given is still wrong in every other step.
        report = Of(Capture, 60, Enumerable.Range(0, 600).Select(i => Whole(FrameCode.StepAt((i + (i > 200 ? 12 : 0) + (i > 400 ? 30 : 0)) / 60.0, 50))));
        o = Assert.Single(report.Outputs);
        Assert.Empty(report.Events);
        Assert.Equal(FrameCodeVerdict.CannotSay, report.Verdict);
        Assert.Equal(50, o.ShowRate, 0.2);
    }

    [Theory]
    [InlineData(24, 100)]
    [InlineData(24, 120)]
    [InlineData(25, 120)]
    [InlineData(24, 144)]
    [InlineData(30, 120)]
    [InlineData(30, 144)]
    [InlineData(30, 240)]
    [InlineData(24, 72)]
    public void AnOutputFarFasterThanTheShowIsNeverFullOfRepeats(int rate, int refresh)
    {
        // Every picture is new; two of them may carry the same quarter, and the clock slews a little.
        var ask = new FrameCodeAsk(FrameCodeSource.Capture, new FrameRate(rate, 1)) { Refresh = new FrameRate(refresh, 1) };
        var rng = new Pcg32(5);
        var steps = Enumerable.Range(1, 600).Select(i => FrameCode.StepAt((double)i / refresh + rng.Range(-20e-6, 20e-6), rate)).ToList();
        var report = Of(ask, refresh, steps.Select(s => Whole(s)));
        var o = Assert.Single(report.Outputs);
        Assert.Empty(report.Events);
        Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);
        Assert.Contains(o.Notes, n => n.EndsWith("one sent again, or one missed, may look like none", StringComparison.Ordinal));

        // The same through a camera at four pictures for each of the output's.
        report = Of(ask with { Source = FrameCodeSource.Camera }, 4 * refresh, steps.SelectMany(s => Enumerable.Repeat(Whole(s), 4)));
        Assert.Empty(report.Events);
        Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);

        // One that stands longer than a number can is a repeat all the same, and one further on than a picture can take it is missed.
        var held = steps.Select((s, i) => i is > 300 and < 320 ? steps[300] : s).ToList();
        o = Assert.Single(Of(ask, refresh, held.Select(s => Whole(s))).Outputs);
        Assert.InRange(o.Repeated, 14, 19);
        Assert.InRange(o.Missed, 14, 19);
        o = Assert.Single(Of(ask with { Source = FrameCodeSource.Camera }, 4 * refresh, held.SelectMany(s => Enumerable.Repeat(Whole(s), 4))).Outputs);
        Assert.InRange(o.Held, 14, 20);
    }

    [Fact]
    public void ACaptureThatHoldsHalfTheOutputsPicturesIsNeverClean()
    {
        // The output sends every frame twice and drops the next; a card at 30 a second takes the first of each two.
        var report = Of(Capture, 30, Enumerable.Range(0, 120).Select(i => Whole(8L * i)));
        var o = Assert.Single(report.Outputs);
        Assert.Empty(report.Events);
        Assert.Equal((FrameCodeVerdict.CannotSay, 3), (report.Verdict, report.ExitCode));
        Assert.Contains("the file holds 30 pictures a second of the 60 the output sent: about 119 are not in it, and what they showed is not known", o.Notes);

        // Which of two pictures is kept is up to whoever wrote the file: one off is no fault of the output's.
        report = Of(Capture, 30, Enumerable.Range(0, 120).Select(i => Whole(i == 0 ? 0 : 8L * i - 4)));
        o = Assert.Single(report.Outputs);
        Assert.Empty(report.Events);
        Assert.Equal((FrameCodeVerdict.CannotSay, 1), (report.Verdict, o.NotJudged));

        // What it does hold can still be wrong.
        report = Of(Capture, 30, Enumerable.Range(0, 120).Select(i => Whole(8L * (i == 60 ? 59 : i))));
        Assert.Equal(FrameCodeVerdict.Faults, report.Verdict);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(1, 1_000_000_000)]
    [InlineData(1000, 1)]
    public void AWrongRateIsNeverCleanHoweverFewStepsItMakesDue(int numerator, int denominator)
    {
        var report = Of(Capture with { Rate = new FrameRate(numerator, denominator) }, 60, Enumerable.Range(0, 120).Select(i => Whole(4L * i)));
        Assert.Equal(FrameCodeVerdict.CannotSay, report.Verdict);
        Assert.Contains(Assert.Single(report.Outputs).Notes, n => n.StartsWith("by the file's clock the show ran at 60 frames a second", StringComparison.Ordinal));
        Assert.Equal(numerator is 1 && denominator > 1, FrameCodeAsk.Refusal(new FrameRate(numerator, denominator)).Length > 0);
    }

    [Fact]
    public void ARecordingTooShortToTellTheRateIsNotClean()
    {
        var report = Of(Capture, 60, [Whole(4), Whole(8)]);
        Assert.Equal(FrameCodeVerdict.CannotSay, report.Verdict);
        Assert.Contains(Assert.Single(report.Outputs).Notes, n => n.StartsWith("too short", StringComparison.Ordinal));
        Assert.Equal(FrameCodeVerdict.Clean, Of(Capture, 60, Enumerable.Range(0, 6).Select(i => Whole(4L * i))).Verdict);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(50)]
    public void ARefreshSlowerThanTheOutputsIsSaidAndHidesNothing(int refresh)
    {
        // Frame 20 missed, 40 sent again and 41 missed.
        var frames = Enumerable.Range(0, 121).Where(f => f != 20).Select(f => f == 41 ? 40 : f).ToList();
        Assert.Equal(2, Of(Capture, 60, frames.Select(f => Whole(4L * f))).ExitCode);
        var report = Of(Capture with { Refresh = new FrameRate(refresh, 1) }, 60, frames.Select(f => Whole(4L * f)));
        Assert.Equal((FrameCodeVerdict.CannotSay, 3), (report.Verdict, report.ExitCode));
        Assert.Contains(Assert.Single(report.Outputs).Notes, n => n.StartsWith($"the output changed its picture more often than {refresh} times a second", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(FrameCodeSource.Capture)]
    [InlineData(FrameCodeSource.Camera)]
    public void AFileWithNoClockJudgesNothingAndSaysSo(FrameCodeSource source)
    {
        var report = FrameCodeReport.Of(new FrameCodeAsk(source, FrameRate.Fps60), Enumerable.Range(0, 120).Select(i => new FrameCodePicture(0, Whole(4L * i))));
        var o = Assert.Single(report.Outputs);
        Assert.Equal((FrameCodeVerdict.CannotSay, 3, 119), (report.Verdict, report.ExitCode, o.NotJudged));
        Assert.Contains(o.Notes, n => n.StartsWith("the file has no clock", StringComparison.Ordinal));
        Assert.Empty(report.Events);
    }

    [Fact]
    public void ClocksRoundedToAMillisecondReadTheSame()
    {
        var report = FrameCodeReport.Of(new FrameCodeAsk(FrameCodeSource.Capture, FrameRate.Fps5994),
            Enumerable.Range(0, 3600).Select(i => new FrameCodePicture((long)Math.Round(i * 1001 / 60.0) * 1_000_000, Whole(4L * i))));
        Assert.Equal(FrameCodeVerdict.Clean, report.Verdict);
        Assert.Equal(60000 / 1001.0, report.FileRate, 1e-3);
    }

    [Theory]
    [InlineData(120, 120, 1)]
    [InlineData(120, 240, 1)]
    [InlineData(240, 240, 1)]
    [InlineData(60, 60, 16)]
    public void AMillisecondIsNoOtherRateWhereAPictureLastsFew(int rate, int output, int each)
    {
        var ask = new FrameCodeAsk(each == 1 ? FrameCodeSource.Capture : FrameCodeSource.Camera, new FrameRate(rate, 1)) { Refresh = new FrameRate(output, 1) };
        for (var k = 0; k < 20; k++)
        {
            var sent = Sent(rate, output, 600, k / 20.0);
            FrameCodeReport Rounded() => FrameCodeReport.Of(ask, sent.SelectMany(s => Enumerable.Repeat(s, each))
                .Select((s, i) => new FrameCodePicture((long)Math.Round(i * 1000.0 / (output * each)) * 1_000_000, Whole(s))));
            Assert.Equal(FrameCodeVerdict.Clean, Rounded().Verdict);
            sent[301] = sent[300];
            Assert.Equal(FrameCodeVerdict.Faults, Rounded().Verdict);
        }
    }

    [Fact]
    public void TwoFieldsWovenAreSaidAndNothingIsClean()
    {
        var report = Of(Capture, 60, Enumerable.Range(0, 60).Select(i => i % 2 == 0 ? Whole(4L * i) : Nothing(FrameCodeRefusal.Interlaced)));
        Assert.Equal(30, report.Interlaced);
        Assert.Equal(FrameCodeVerdict.CannotSay, report.Verdict);
        Assert.Contains("interlaced: give a progressive capture", report.Text(), StringComparison.Ordinal);
    }

    [Fact]
    public void AReportListsSoManyFindingsAndCountsThemAll()
    {
        var report = Of(Capture, 60, Enumerable.Range(0, 900).Select(i => Whole(4L * (i / 3 * 3))));
        var o = Assert.Single(report.Outputs);
        Assert.Equal((600, 598), (o.Repeated, o.Missed));
        Assert.Equal(FrameCodeReport.MaxEvents, report.Events.Length);
        Assert.Equal(300 + 299, report.Events.Length + report.EventsNotListed);
    }

    [Fact]
    public void ARecordingThatHoldsNothingSaysWhy()
    {
        var report = Of(Capture, 60, Enumerable.Range(0, 10).Select(_ => Nothing(FrameCodeRefusal.TooSmall)));
        Assert.Equal((FrameCodeVerdict.CannotSay, 3, 0), (report.Verdict, report.ExitCode, report.Read));
        Assert.Equal([new FrameCodeUnread("too small", 10)], report.Unread.AsEnumerable());
        Assert.Equal(FrameCodeVerdict.CannotSay, FrameCodeReport.Of(Capture, []).Verdict);
        // One picture steps nowhere, and the same picture for ever is a fault.
        Assert.Equal(FrameCodeVerdict.CannotSay, Of(Capture, 60, [Whole(4)]).Verdict);
        Assert.Equal(99, Assert.Single(Of(Capture, 60, Enumerable.Repeat(Whole(4), 100)).Outputs).Repeated);
    }

    // ---- a camera --------------------------------------------------------------------------------------------

    [Fact]
    public void AFastCameraSeesEachPictureStandAndCallsNoChangeATear()
    {
        // Four pictures a frame; the display draws down the picture, so the newest number comes in at the top first.
        var report = Of(Camera, 240, Enumerable.Range(4, 400).Select(i => (i % 4) switch
        {
            0 => Reading(Row(i, Layout.Top), Row(i - 4, Layout.Middle), Row(i - 4, Layout.Bottom)),
            1 => Reading(Row(i - 1, Layout.Top), new Strip(i - 1, Layout.Middle, Layout.Middle + 19), new Strip(i - 5, Layout.Middle + 30, Layout.Middle + 59), Row(i - 5, Layout.Bottom)),
            _ => Whole(i - i % 4),
        }));
        Assert.Equal(FrameCodeVerdict.Clean, report.Verdict);
        Assert.Empty(report.Events);
        var o = Assert.Single(report.Outputs);
        Assert.Equal((0, 200, 99, 300), (o.Torn, o.ChangedWhileFilmed, o.Next, o.Same));
    }

    [Fact]
    public void AFastCameraSeesAHeldPictureAndAMissedOne()
    {
        // Frame 30 stands for two of the output's pictures and 31 never comes.
        int Shown(int refresh) => refresh == 31 ? 30 : refresh;
        var report = Of(Camera, 240, Enumerable.Range(0, 400).Select(i => Whole(4L * Shown(i / 4))));
        Assert.Collection(report.Events,
            e => Assert.Equal((FrameCodeFinding.Held, 121, 30, 1), (e.Kind, e.Picture, e.FromFrame, e.Count)),
            e => Assert.Equal((FrameCodeFinding.Missed, 129, 31, 1), (e.Kind, e.Picture, e.FromFrame, e.Count)));
        Assert.Equal(FrameCodeVerdict.Faults, report.Verdict);

        // The same with every change of picture a mixed exposure nobody can read: the hold is still certain, the miss is not.
        report = Of(Camera, 240, Enumerable.Range(0, 400).Select(i => i % 4 == 0 && i > 0 ? Nothing(FrameCodeRefusal.CheckBitsWrong) : Whole(4L * Shown(i / 4))));
        var o = Assert.Single(report.Outputs);
        Assert.Equal((1, 0, 1), (o.Held, o.Missed, o.NotJudged));
    }

    [Theory]
    [InlineData(60)]
    [InlineData(120)]
    public void ASlowCameraCannotSayWhatWasHeldOrMissed(double taken)
    {
        var steps = Enumerable.Range(0, 300).Select(i => 4L * (long)(i / taken * 60)).ToList();
        for (var i = 100; i < 104; i++)
            steps[i] = steps[99];
        var report = Of(Camera, taken, steps.Select(s => Whole(s)));
        var o = Assert.Single(report.Outputs);
        Assert.Empty(report.Events);
        Assert.Equal((0, 0), (o.Held, o.Missed));
        Assert.True(o.NotJudged > 0);
        Assert.Equal(FrameCodeVerdict.CannotSay, report.Verdict);
        Assert.Contains(o.Notes, n => n.Contains("it cannot say whether one was held or missed", StringComparison.Ordinal));

        // A step back is one at any speed.
        report = Of(Camera, taken, steps.Select((s, i) => Whole(i < 200 ? s : s - 40)));
        Assert.Equal(FrameCodeFinding.WentBack, Assert.Single(report.Events).Kind);
        Assert.Equal(FrameCodeVerdict.Faults, report.Verdict);
    }

    [Fact]
    public void ABandThatComesAndGoesIsNoStepBack()
    {
        // The bottom band lags the top one by a frame and is read in every other picture.
        var report = Of(Camera, 240, Enumerable.Range(4, 200).Select(i => i % 2 == 0
            ? Reading(Row(i / 4 * 4, Layout.Top)) : Reading(Row(i / 4 * 4 - 4, Layout.Bottom))));
        Assert.Equal(0, Assert.Single(report.Outputs).WentBack);
    }

    [Fact]
    public void TwoOutputsInOnePictureAreInStepWithinOneOrOut()
    {
        FrameCodeReading Both(int a, int b, int rows = 0) => Reading([.. Bands(a), .. Bands(b, 2, rows)]);
        // A quarter apart is the same frame; the second display changing two pictures late is one frame apart half the time, and no fault.
        var report = Of(Camera, 240, Enumerable.Range(4, 240).Select(i => Both(i / 4 * 4, (i - 2) / 4 * 4 + 1)));
        var pair = Assert.Single(report.Pairs);
        Assert.Equal((1, 2, 120, 120, 0), (pair.OutputA, pair.OutputB, pair.Same, pair.WithinOne, pair.Apart));
        Assert.Equal(FrameCodeVerdict.Clean, report.Verdict);

        report = Of(Camera, 240, Enumerable.Range(0, 240).Select(i => Both(i / 4 * 4, i / 4 * 4 + (i is >= 80 and < 100 ? 12 : 0))));
        pair = Assert.Single(report.Pairs);
        Assert.Equal((220, 0, 20, 3.0), (pair.Same, pair.WithinOne, pair.Apart, pair.Furthest));
        var e = Assert.Single(report.Events, x => x.Kind == FrameCodeFinding.OutOfStep);
        Assert.Equal((81, 20, 20, 23), (e.Picture, e.Count, e.FromFrame, e.ToFrame));
        Assert.Equal(FrameCodeVerdict.Faults, report.Verdict);

        // At different heights the shutter and the displays took them at different moments: what those can make up is not judged, and said.
        FrameCodeReading Stacked(int step, int apart) => Reading(Row(step, Layout.Top), new Strip(step + apart, 300, 340, 2));
        report = Of(Camera, 240, Enumerable.Range(0, 240).Select(i => Stacked(i / 4 * 4, 12)));
        pair = Assert.Single(report.Pairs);
        Assert.Equal((0, 240), (pair.Compared, pair.NotCompared));
        Assert.Equal((FrameCodeVerdict.CannotSay, 3), (report.Verdict, report.ExitCode));
        Assert.Contains("beside node C0DE output 2: not compared\n", report.Text(), StringComparison.Ordinal);

        // More than they can make up is a fault at any height.
        report = Of(Camera, 240, Enumerable.Range(0, 240).Select(i => Stacked(i / 4 * 4, 400)));
        pair = Assert.Single(report.Pairs);
        Assert.Equal((240, 0, 100.0, 2), (pair.Apart, pair.NotCompared, pair.Furthest, report.ExitCode));

        // Compared in some pictures and not in others: in step in what was compared.
        report = Of(Camera, 240, Enumerable.Range(0, 240).Select(i => i < 100 ? Both(i / 4 * 4, i / 4 * 4) : Stacked(i / 4 * 4, 0)));
        pair = Assert.Single(report.Pairs);
        Assert.Equal((100, 140), (pair.Same, pair.NotCompared));
        Assert.Equal(FrameCodeVerdict.CleanInWhatWasRead, report.Verdict);
    }

    [Theory]
    [InlineData(60, 30, 8)]
    [InlineData(50, 25, 8)]
    [InlineData(60, 24, 10)]
    [InlineData(120, 60, 8)]
    public void TwoDisplaysARefreshApartAreInStepWhereTheShowMovesTwoFramesInOne(int rate, int refresh, int quarters)
    {
        var ask = new FrameCodeAsk(FrameCodeSource.Camera, new FrameRate(rate, 1)) { Refresh = new FrameRate(refresh, 1) };
        FrameCodeReport Pair(int late, int behind) => Of(ask, 8 * refresh, Enumerable.Range(16, 480).Select(i =>
            Reading([.. Bands(i / 8 * quarters), .. Bands(((i - late) / 8 * quarters) - behind, 2)])));
        // The second display changes seven eighths of a refresh later: in most pictures it still shows the refresh before.
        var report = Pair(7, 0);
        Assert.Equal(0, Assert.Single(report.Pairs).Apart);
        Assert.Equal(FrameCodeVerdict.Clean, report.Verdict);
        // Two refreshes behind is two pictures behind.
        Assert.Equal(FrameCodeVerdict.Faults, Pair(0, 2 * quarters).Verdict);
    }

    // ---- a file at another rate than the output ------------------------------------------------------------------

    [Theory]
    [InlineData(59.94, 60, 490)]
    [InlineData(59.94, 60, 510)]
    [InlineData(59.94, 60, 3600)]
    [InlineData(60, 59.94, 490)]
    [InlineData(60, 59.94, 510)]
    [InlineData(60, 59.94, 3600)]
    public void AFileALittleOffTheOutputsRateExcusesOnlyWhatItsClockCan(double output, double file, int pictures)
    {
        // The card drops or doubles one picture in a thousand by itself: what it wrote is no fault of the output's.
        var ask = Capture with { Rate = Rate(output) };
        foreach (var past in (double[])[0.05, 0.35, 0.65, 0.95])
        {
            var clean = Of(ask, Rate(file).Value, Taken(Sent(output, output, pictures + 9), output, file, pictures, past));
            Assert.Empty(clean.Events);
            Assert.Contains(clean.Verdict, (FrameCodeVerdict[])[FrameCodeVerdict.Clean, FrameCodeVerdict.CleanInWhatWasRead]);
        }

        // Every tenth picture sent again and the next left out, and one alone every hundredth.
        var o = Assert.Single(Of(ask, Rate(file).Value, Enumerable.Range(0, pictures).Select(i => Whole(4L * (i % 10 == 9 ? i - 1 : i)))).Outputs);
        Assert.InRange(o.Repeated, (pictures / 10) - 1, pictures / 10);
        Assert.InRange(o.Missed, (pictures / 10) - 2, pictures / 10);
        var stalls = Of(ask, Rate(file).Value, Enumerable.Range(0, pictures).Select(i => Whole(4L * (i - (i / 100)))));
        Assert.Equal(FrameCodeVerdict.Faults, stalls.Verdict);
        Assert.InRange(stalls.Outputs[0].Repeated, ((pictures - 1) / 100) - (pictures / 1000) - 1, (pictures - 1) / 100);
    }

    [Fact]
    public void ACardsOwnClockExcusesNoMoreThanItsDrift()
    {
        // Thirty millionths off for ten minutes: about one picture is the card's, and sixty stalls are not.
        var report = Of(Capture, 60 * (1 + 30e-6), Enumerable.Range(0, 36000).Select(i => Whole(4L * (i - (i / 580)))));
        Assert.Equal(FrameCodeVerdict.Faults, report.Verdict);
        Assert.InRange(report.Outputs[0].Repeated, 60, 62);
    }

    [Theory]
    [InlineData(24, 120, 75)]
    [InlineData(24, 100, 60)]
    [InlineData(24, 120, 119.88)]
    [InlineData(24, 119.88, 120)]
    public void ACardAtAnotherRateFindsNoRepeatInAnOutputFasterThanItsNumbers(double rate, double output, double file)
    {
        var ask = new FrameCodeAsk(FrameCodeSource.Capture, Rate(rate)) { Refresh = Rate(output) };
        for (var k = 0; k < 40; k++)
        {
            var report = Of(ask, Rate(file).Value, Taken(Sent(rate, output, 2000, k / 40.0), output, file, 600));
            Assert.Empty(report.Events);
        }
    }

    [Theory]
    [InlineData(24, 50)]
    [InlineData(23.976, 50)]
    [InlineData(25, 50)]
    [InlineData(30, 60)]
    [InlineData(29.97, 60)]
    [InlineData(60, 120)]
    public void APictureMissedAtHalfARefreshIsNeverClean(double rate, double output)
    {
        // Two quarters a picture: where a step may be one picture or two, those beside it say which.
        var found = 0;
        for (var k = 0; k < 100; k++)
        {
            foreach (var each in (int[])[1, 4])
            {
                var ask = new FrameCodeAsk(each == 1 ? FrameCodeSource.Capture : FrameCodeSource.Camera, Rate(rate)) { Refresh = Rate(output) };
                var sent = Sent(rate, output, 400, k / 100.0);
                Assert.Equal(FrameCodeVerdict.Clean, Of(ask, each * Rate(output).Value, sent.SelectMany(s => Enumerable.Repeat(Whole(s), each))).Verdict);
                sent.RemoveAt(150 + k);
                var report = Of(ask, each * Rate(output).Value, sent.SelectMany(s => Enumerable.Repeat(Whole(s), each)));
                Assert.NotEqual(FrameCodeVerdict.Clean, report.Verdict);
                found += report.Outputs[0].Missed;
            }
        }
        Assert.InRange(found, 196, 200);
    }

    [Theory]
    [InlineData(80)]
    [InlineData(85)]
    [InlineData(89)]
    public void APictureSentTwiceIsNeverCleanInAFileALittleFaster(int file)
    {
        var found = 0;
        for (var k = 0; k < 100; k++)
        {
            var sent = Sent(60, 60, 400, k / 100.0);
            var ask = Capture with { Refresh = FrameRate.Fps60 };
            Assert.Empty(Of(ask, file, Taken(sent, 60, file, 480, k / 100.0)).Events);
            sent.Insert(150 + k, sent[150 + k]);
            var report = Of(ask, file, Taken(sent, 60, file, 480, k / 100.0));
            Assert.NotEqual(FrameCodeVerdict.Clean, report.Verdict);
            found += report.Outputs[0].Repeated;

            // Held for two more there is no doubt.
            sent.Insert(150 + k, sent[150 + k]);
            Assert.Equal(FrameCodeVerdict.Faults, Of(ask, file, Taken(sent, 60, file, 480, k / 100.0)).Verdict);
        }
        Assert.InRange(found, file == 80 ? 0 : 60, 110);
    }

    // ---- a clip of whole frames ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(30, 60)]
    [InlineData(24, 60)]
    [InlineData(23.976, 60)]
    [InlineData(25, 60)]
    [InlineData(25, 50)]
    [InlineData(24, 50)]
    [InlineData(60, 50)]
    [InlineData(60, 30)]
    [InlineData(59.94, 60)]
    [InlineData(24, 144)]
    public void AClipOnAnOutputOfAnotherRateIsJudgedByHowItsFramesStand(double rate, double output)
    {
        foreach (var each in (int[])[1, 2, 4])
        {
            var ask = new FrameCodeAsk(each == 4 ? FrameCodeSource.Camera : FrameCodeSource.Capture, Rate(rate)) { Refresh = Rate(output) };
            FrameCodeReport Shown(IEnumerable<long> frames) => Of(ask, each * Rate(output).Value, frames.SelectMany(f => Enumerable.Repeat(Clip(4 * f), each)));
            var stands = (int)Math.Ceiling(Rate(output).Value / Rate(rate).Value);
            for (var k = 0; k < 10; k++)
            {
                List<long> frames = [.. Enumerable.Range(0, 600).Select(j => (long)Math.Floor((j + (k / 10.0)) * Rate(rate).Value / Rate(output).Value + 1e-9))];
                var report = Shown(frames);
                Assert.Empty(report.Events);
                Assert.Equal(FrameCodeVerdict.Clean, report.Verdict);

                // The player stops for so long that no frame may stand it, and goes on from there; or leaves frames out.
                List<long> held = [.. frames];
                held.InsertRange(300, Enumerable.Repeat(frames[300], stands + 1));
                Assert.Equal((FrameCodeVerdict.Faults, 0), (Shown(held).Verdict, Shown(held).Outputs[0].Missed));
                List<long> left = [.. frames];
                left.RemoveRange(300, 3 * stands);
                Assert.Equal((FrameCodeVerdict.Faults, 0), (Shown(left).Verdict, Shown(left).Outputs[0].Repeated + Shown(left).Outputs[0].Held));
                Assert.Equal(FrameCodeVerdict.Faults, Shown(frames.Select(f => Math.Min(f, frames[400]))).Verdict);
            }
        }
    }

    [Fact]
    public void AClipInAFileOfTwiceItsRateAsksForTheOutputsOwn()
    {
        var report = Of(new FrameCodeAsk(FrameCodeSource.Capture, FrameRate.Fps30), 60, Enumerable.Range(0, 600).Select(i => Clip(i / 2 * 4)));
        Assert.Empty(report.Events);
        Assert.Equal((FrameCodeVerdict.CleanInWhatWasRead, 3), (report.Verdict, report.ExitCode));
        Assert.Contains(report.Outputs[0].Notes, n => n.Contains("say the output's own rate with refresh=", StringComparison.Ordinal));
    }

    // ---- what was asked for ----------------------------------------------------------------------------------

    [Fact]
    public void AnExpectedOutputNeverSeenIsNeverClean()
    {
        Assert.True(FrameCodeAsk.TryExpected("7a31c0de:1, 7a31c0de:2", out var expected, out _));
        var report = Of(Capture with { Expected = expected }, 60, Enumerable.Range(0, 60).Select(i => Whole(4L * i)));
        Assert.Equal([(1, FrameCodeVerdict.Clean), (2, FrameCodeVerdict.NotSeen)], report.Outputs.Select(o => (o.Output, o.Verdict)));
        Assert.Equal((FrameCodeVerdict.NotSeen, 3), (report.Verdict, report.ExitCode));
        Assert.Contains("node 7a31c0de (C0DE) output 2: not seen", report.Text(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOutputNobodyAskedForIsToldAndDecidesNothing()
    {
        Assert.True(FrameCodeAsk.TryExpected("C0DE:1", out var expected, out _));
        var report = Of(Capture with { Expected = expected }, 60, Enumerable.Range(0, 60).Select(i => i == 30 ? Reading([.. Bands(120), .. Bands(9, 2)]) : Whole(4L * i)));
        Assert.Equal(FrameCodeVerdict.Clean, report.Verdict);
        Assert.Equal([true, false], report.Outputs.Select(o => o.Expected));
        Assert.Equal(1, report.Outputs[1].Read);
    }

    [Fact]
    public void TwoNodesOfOneTagAreRefusedAndBothNamed()
    {
        Assert.False(FrameCodeAsk.TryExpected("1111c0de:1,2222C0DE:1", out var none, out var problem));
        Assert.Empty(none);
        Assert.Contains("'1111c0de' and '2222C0DE' share the tag C0DE", problem, StringComparison.Ordinal);
        Assert.True(FrameCodeAsk.TryExpected("1111c0de:1,1111C0DE:2,none:0", out var three, out problem));
        Assert.Equal("", problem);
        Assert.Equal([(Node, 1), (Node, 2), (0, 0)], three.Select(e => (e.Node, e.Output)));
        foreach (var bad in (string[])["", "1", "c0de:", ":1", "c0de:64", "c0de:-1", "c0de:x", "c0de:1,"])
        {
            Assert.False(FrameCodeAsk.TryExpected(bad, out _, out problem), bad);
            Assert.NotEqual("", problem);
        }
    }

    [Fact]
    public void TheJsonHoldsTheFieldsAScriptReads()
    {
        var json = JsonNode.Parse(Of(Capture, 60, Enumerable.Range(0, 60).Where(i => i != 20).Select(i => Whole(4L * i))).ToJson())!;
        Assert.Equal("faults", (string)json["verdict"]!);
        Assert.Equal(2, (int)json["exitCode"]!);
        Assert.Equal(1, (int)json["outputs"]![0]!["missed"]!);
        Assert.Equal("missed", (string)json["events"]![0]!["kind"]!);
        Assert.Equal(20, (int)json["events"]![0]!["fromFrame"]!);
    }

    [Fact]
    public void ARecordingNotReadToItsEndIsNeverClean()
    {
        var clean = Of(Capture, 60, Enumerable.Range(0, 60).Select(i => Whole(4L * i)));
        Assert.Equal(FrameCodeVerdict.Clean, clean.StoppedBy("").Verdict);
        var stopped = clean.StoppedBy("the decoder refused picture 61");
        Assert.Equal((FrameCodeVerdict.CleanInWhatWasRead, 3), (stopped.Verdict, stopped.ExitCode));
        Assert.Contains("not read to its end: the decoder refused picture 61", stopped.Text(), StringComparison.Ordinal);
        var faults = Of(Capture, 60, Enumerable.Range(0, 60).Select(i => Whole(4L * Math.Min(i, 40))));
        Assert.Equal(2, faults.StoppedBy("cut").ExitCode);
    }

    // ---- scripting -------------------------------------------------------------------------------------------

    private readonly record struct Strip(long Step, int First, int Last, int Output = 1);

    private static FrameCodeReport Of(FrameCodeAsk ask, double rate, IEnumerable<FrameCodeReading> readings) =>
        FrameCodeReport.Of(ask, readings.Select((r, i) => At(i, rate, r)));

    private static FrameCodePicture At(int i, double rate, FrameCodeReading reading) => new((long)Math.Round(i * 1e9 / rate), reading);

    private static Strip Row(long step, int top) => new(step, top, top + Layout.BandHeight - 1);

    private static Strip[] Bands(long step, int output = 1, int lower = 0) =>
        [.. new[] { Layout.Top, Layout.Middle, Layout.Bottom }.Select(t => Row(step, t + lower) with { Output = output })];

    private static FrameCodeReading Whole(long step) => Reading(Bands(step));

    private static FrameCodeReading Reading(params Strip[] strips) => new(1920, Height,
        [.. strips.Select(s => new FrameCodeSighting(FrameCode.OfStep(s.Step, s.Output, Node), s.First, s.Last, s.Last - s.First + 1, 400, 1400, 8, 0, false))], []);

    private static FrameCodeReading Clip(long step) => new(1920, Height,
        [.. Bands(step).Select(s => new FrameCodeSighting(FrameCode.OfStep(s.Step, 0, 0), s.First, s.Last, s.Last - s.First + 1, 400, 1400, 8, 0, false))], []);

    /// <summary>The numbers of an output's pictures, the first so much of a picture past a frame's start.</summary>
    private static List<long> Sent(double rate, double output, int pictures, double past = 0.3) =>
        [.. Enumerable.Range(0, pictures).Select(j => (long)FrameCode.StepAt((j + past) / Rate(output).Value, Rate(rate).Value))];

    /// <summary>What a card at a rate of its own takes of them.</summary>
    private static IEnumerable<FrameCodeReading> Taken(List<long> sent, double output, double file, int pictures, double past = 0.5) =>
        Enumerable.Range(0, pictures).Select(i => (int)Math.Floor(past + (i * Rate(output).Value / Rate(file).Value))).TakeWhile(j => j < sent.Count).Select(j => Whole(sent[j]));

    private static FrameRate Rate(double rate) => rate == Math.Floor(rate) ? new((int)rate, 1) : new((int)Math.Ceiling(rate) * 1000, 1001);

    private static FrameCodeReading Nothing(FrameCodeRefusal reason) => new(1920, Height, [], [new FrameCodeRefused(reason, 500, 540, 40, 400, 1400)]);
}
