using System.Collections.Immutable;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Time;

namespace PlayMap.Core.Tests.Export;

/// <summary>A playlist as runs: each from a GO to where a person is waited for, its length the transport's own, and its frames at the
/// exact instants of the rate.</summary>
public sealed class ExportPlanTests
{
    private const long Second = 1_000_000_000;

    /// <summary>Every clip is ten seconds long; "unknown" was never measured.</summary>
    private static long Length(string mediaId) => mediaId == "unknown" ? 0 : 10 * Second;

    private static PlaylistItem Clip(string id, EndAction end = EndAction.Next, string? to = null) =>
        PlaylistItem.For(id, SourceRef.Media("md_" + id), id) with { End = end, GotoItemId = to };

    private static Playlist List(params PlaylistItem[] items) => new("pl_1", "Main", [.. items], false, null);

    private static string Shape(ExportRun run) => $"{string.Join(' ', run.Items.Select(i => i.Item.Id))}: {run.End} {run.EndNs / 1e9:0.###}";

    private static string[] Shapes(Playlist list) => [.. ExportPlan.Runs(list, FrameRate.Fps25, Length).Select(Shape)];

    [Fact]
    public void ARunEndsAtAHoldAtAStopAndAtTheEndOfTheList()
    {
        var list = List(Clip("a"), Clip("b", EndAction.Hold), Clip("c", EndAction.Stop), Clip("d"), Clip("e"));

        Assert.Equal(["a b: Holds 20", "c: Black 10", "d e: Holds 20"], Shapes(list));
        Assert.Equal([0, 2, 3], ExportPlan.Runs(list, FrameRate.Fps25, Length).Select(r => r.First));
        Assert.Equal([0, 10 * Second], ExportPlan.Runs(list, FrameRate.Fps25, Length)[0].Items.Select(i => i.FromNs));
        Assert.Empty(ExportPlan.Runs(List(), FrameRate.Fps25, Length));
    }

    [Fact]
    public void ALoopingItemALoopingListAndAGotoBackAreOnePass()
    {
        Assert.Equal(["a b: Loops 20", "c: Holds 10"], Shapes(List(Clip("a"), Clip("b", EndAction.Loop), Clip("c"))));
        Assert.Equal("b", ExportPlan.Runs(List(Clip("a"), Clip("b", EndAction.Loop)), FrameRate.Fps25, Length)[0].LoopsTo!.Id);

        var looping = List(Clip("a"), Clip("b"), Clip("c")) with { Loop = true };
        Assert.Equal(["a b c: Loops 30"], Shapes(looping));
        Assert.Equal("a", ExportPlan.Runs(looping, FrameRate.Fps25, Length)[0].LoopsTo!.Id);

        var back = List(Clip("a"), Clip("b"), Clip("c", EndAction.Goto, "b"), Clip("d"));
        Assert.Equal(["a b c: Loops 30", "d: Holds 10"], Shapes(back));
        Assert.Equal("b", ExportPlan.Runs(back, FrameRate.Fps25, Length)[0].LoopsTo!.Id);
    }

    [Fact]
    public void AGotoIsFollowedAndOneThatNamesNoItemGoesOnInTheListsOrder()
    {
        Assert.Equal(["a c: Holds 20", "b: Holds 10"], Shapes(List(Clip("a", EndAction.Goto, "c"), Clip("b", EndAction.Hold), Clip("c"))));
        Assert.Equal(["a b: Holds 20"], Shapes(List(Clip("a", EndAction.Goto, "gone"), Clip("b"))));
        // The GO a person gives for an item another run plays too.
        var list = List(Clip("a"), Clip("b", EndAction.Hold), Clip("c", EndAction.Goto, "b"));
        Assert.Equal("c b: Holds 20", Shape(ExportPlan.Run(list, 2, FrameRate.Fps25, Length)));
    }

    [Fact]
    public void AnItemUntilToldHasNoEndAndTheRunSaysFromWhenItPlays()
    {
        var bars = PlaylistItem.For("bars", SourceRef.Generator("gn_1"), "Bars");
        var list = List(Clip("a"), bars, Clip("c"));

        Assert.Equal(["a bars: UntilTold 10", "c: Holds 10"], Shapes(list));
        // A clip whose length nobody measured never ends on the air either, looping or not.
        var unknown = PlaylistItem.For("u", SourceRef.Media("unknown"), "u");
        Assert.Equal(["u: UntilTold 0"], Shapes(List(unknown)));
        Assert.Equal(["u: UntilTold 0"], Shapes(List(unknown with { End = EndAction.Loop })));

        var run = ExportPlan.Runs(list, FrameRate.Fps25, Length)[0];
        Assert.Equal(15 * 25, ExportPlan.Frames(run, FrameRate.Fps25, 5 * Second));
    }

    [Fact]
    public void InAndOutPointsARateAndAFadeSetTheLength()
    {
        var slow = Clip("a") with { InNs = 2 * Second, OutNs = 6 * Second, Rate = 0.5 };
        Assert.Equal(["a: Holds 8"], Shapes(List(slow)));
        // The second item plays from the opening of its fade, so the pair is two seconds shorter; through black it starts half way.
        var faded = Clip("b") with { Transition = TransitionKind.Fade, TransitionNs = 2 * Second };
        Assert.Equal(["a b: Holds 18"], Shapes(List(Clip("a"), faded)));
        Assert.Equal(["a b: Holds 19"], Shapes(List(Clip("a"), faded with { Transition = TransitionKind.Dip })));
        // The first item cuts in.
        Assert.Equal(["b: Holds 10"], Shapes(List(faded)));
    }

    /// <summary>Clips of ten seconds with sound, but for the one named mute, and a picture.</summary>
    private static Project Sounding(Playlist list) => Project.CreateDefault("Sound") with
    {
        Playlists = [list],
        Media = [.. list.Items.Where(i => i.Source.Kind == SourceKind.Media).Select(i => new MediaItem(i.Source.Id, i.Id, MediaKind.Video, i.Id + ".mov", "", 0,
            MediaInfo.Unknown with { DurationNs = 10 * Second, AudioChannels = i.Id == "mute" ? 0 : 2 }, []))],
    };

    private static string[] Heard(params PlaylistItem[] items)
    {
        var run = ExportPlan.Run(List(items), 0, FrameRate.Fps25, Length);
        return [.. ExportPlan.Sound(Sounding(List(items)), run, run.EndNs, m => m.Location)
            .Select(s => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{s.File} {s.FromNs / 1e9:0.###} to {s.UntilNs / 1e9:0.###} from {s.MediaNs / 1e9:0.###} at {s.Rate} × {s.Volume}"))];
    }

    /// <summary>The air's sound is one item's at a time: the next one's own from the instant it first shows.</summary>
    [Fact]
    public void TheSoundIsCutWhereTheNextItemFirstShows()
    {
        Assert.Equal(["a.mov 0 to 10 from 0 at 1 × 1", "b.mov 10 to 20 from 0 at 1 × 0.5"], Heard(Clip("a"), Clip("b") with { Volume = 0.5 }));
        var faded = Clip("b") with { Transition = TransitionKind.Fade, TransitionNs = 2 * Second };
        Assert.Equal(["a.mov 0 to 8 from 0 at 1 × 1", "b.mov 8 to 18 from 0 at 1 × 1"], Heard(Clip("a"), faded));
        // Through black the next one shows from the window's opening and plays from its middle: silent between.
        Assert.Equal(["a.mov 0 to 8 from 0 at 1 × 1", "b.mov 9 to 19 from 0 at 1 × 1"], Heard(Clip("a"), faded with { Transition = TransitionKind.Dip }));
        Assert.Equal(["a.mov 0 to 2 from 2 at 2 × 1"], Heard(Clip("a") with { InNs = 2 * Second, OutNs = 6 * Second, Rate = 2 }));
        Assert.Equal(["a.mov 0 to 10 from 0 at 1 × 4"], Heard(Clip("a") with { Volume = 9 }));
    }

    /// <summary>An item shorter than the transitions on both sides of it is heard for as long as it is seen; the one after it, lined up only once
    /// it is alone, from the frame after.</summary>
    [Fact]
    public void AnItemShorterThanItsTransitionsIsHeardWhileItIsSeen()
    {
        PlaylistItem Item(string id, double seconds, double fade = 0, TransitionKind kind = TransitionKind.Fade) =>
            Clip(id) with { OutNs = (long)(seconds * Second), Transition = fade > 0 ? kind : TransitionKind.Cut, TransitionNs = (long)(fade * Second) };
        Assert.Equal(["a.mov 0 to 1.2 from 0 at 1 × 1", "b.mov 1.2 to 2 from 0 at 1 × 1", "c.mov 2 to 3.4 from 0.6 at 1 × 1"],
            Heard(Item("a", 2), Item("b", 1, 0.8), Item("c", 2, 0.8)));
        Assert.Equal(["a.mov 0 to 1.6 from 0 at 1 × 1", "b.mov 1.6 to 2 from 0 at 1 × 1", "c.mov 2 to 3.6 from 0.4 at 1 × 1"],
            Heard(Item("a", 2), Item("b", 0.4, 1), Item("c", 2, 1)));
        // Through black: the window opens before the item plays.
        Assert.Equal(["a.mov 0 to 1.4 from 0 at 1 × 1", "b.mov 1.7 to 2.3 from 0 at 1 × 1", "c.mov 2.3 to 4.3 from 0 at 1 × 1"],
            Heard(Item("a", 2), Item("b", 0.6, 0.6, TransitionKind.Dip), Item("c", 2)));
    }

    /// <summary>A looping file's last seconds are the first item's again, where that fades in over the end.</summary>
    [Fact]
    public void TheItemARunLoopsToIsHeardOverItsEnd()
    {
        var list = List(Clip("a") with { Transition = TransitionKind.Fade, TransitionNs = 2 * Second }, Clip("b")) with { Loop = true };
        var run = ExportPlan.Run(list, 0, FrameRate.Fps25, Length);
        Assert.Equal((RunEnd.Loops, 20 * Second), (run.End, run.EndNs));
        Assert.Equal([("md_a", 0, 10 * Second), ("md_b", 10 * Second, 18 * Second), ("md_a", 18 * Second, 20 * Second)],
            ExportPlan.Sound(Sounding(list), run, run.EndNs, m => m.Location).Select(s => (s.MediaId, s.FromNs, s.UntilNs)));
    }

    [Fact]
    public void WhatIsSilentOnTheAirIsSilentInAFile()
    {
        Assert.Equal(["c.mov 20 to 30 from 0 at 1 × 1"], Heard(Clip("mute"), Clip("b") with { Volume = 0 }, Clip("c")));
        // At a rate no sound is played at.
        Assert.Empty(Heard(Clip("a") with { Rate = 0.4 }));
        Assert.Empty(Heard(Clip("a") with { Rate = 2.5 }));
        var bars = PlaylistItem.For("bars", SourceRef.Generator("gn_1"), "Bars") with { DurationNs = Second };
        Assert.Equal(["a.mov 1 to 11 from 0 at 1 × 1"], Heard(bars, Clip("a")));
    }

    /// <summary>The last item of a file as long as a person said is heard to the file's end, and a longer one no further.</summary>
    [Fact]
    public void TheSoundEndsWithTheFile()
    {
        var list = List(Clip("a"));
        var run = ExportPlan.Run(list, 0, FrameRate.Fps25, Length);
        Assert.Equal(3 * Second, ExportPlan.Sound(Sounding(list), run, 3 * Second, m => m.Location).Single().UntilNs);
        Assert.Equal(10 * Second, ExportPlan.Sound(Sounding(list), run, 12 * Second, m => m.Location).Single().UntilNs);
        run = ExportPlan.Run(list, 0, FrameRate.Fps25, _ => 0);
        Assert.Equal((RunEnd.UntilTold, 12 * Second), (run.End, ExportPlan.Sound(Sounding(list), run, 12 * Second, m => m.Location).Single().UntilNs));
    }

    [Fact]
    public void FiftyNineNinetyFoursInstantsAreExactAndNoTwoAreEqual()
    {
        var rate = FrameRate.Fps5994;
        var before = -1L;
        for (var k = 0L; k < 60_000; k++)
        {
            var at = rate.TimeOf(k);
            Assert.True(at > before, $"frame {k} at {at} after {before}");
            // Within the nanosecond of k × 1001 ÷ 60000 s, never before it.
            Assert.InRange((Int128)at * 60000 - (Int128)k * 1001 * Second, 0, 59999);
            Assert.Equal(k, rate.FrameAt(at));
            Assert.Equal(k, ExportPlan.Frames(rate, at));
            Assert.Equal(k + 1, ExportPlan.Frames(rate, at + 1));
            before = at;
        }
        // 215784.2 frames fit an hour, so 215785 begin in it.
        Assert.Equal(215_785, ExportPlan.Frames(rate, 3600 * Second));
        Assert.Equal(0, ExportPlan.Frames(rate, 0));
    }

    [Theory]
    [InlineData(1920, 1080, "60", "")]
    [InlineData(64, 2, "240", "")]
    [InlineData(16384, 8704, "24", "")]
    [InlineData(127, 72, "25", "AV1 needs even sides, and this picture is 127 × 72: make it as HAP Q")]
    [InlineData(1080, 8706, "25", "AV1 is made of at most 16384 × 8704, and this picture is 1080 × 8706: make it as HAP Q")]
    [InlineData(16386, 64, "25", "AV1 is made of at most 16384 × 8704, and this picture is 16386 × 64: make it as HAP Q")]
    [InlineData(1920, 1080, "300", "AV1 is made at up to 240 frames a second, and the outputs run at 300: make it as HAP Q")]
    public void WhatAv1CannotBeMadeOfIsSaidOfThePictureAndTheRate(int width, int height, string rate, string words)
    {
        Assert.True(FrameRate.TryParse(rate, out var at));
        Assert.Equal(words, ExportFormat.Av1.Refusal(width, height, at));
        Assert.Equal("", ExportFormat.HapQ.Refusal(width, height, at));
    }

    [Fact]
    public void AStopEndsInOneBlackPicture()
    {
        var held = ExportPlan.Runs(List(Clip("a", EndAction.Hold)), FrameRate.Fps25, Length)[0];
        Assert.Equal(250, ExportPlan.Frames(held, FrameRate.Fps25, 0));
        Assert.Equal(251, ExportPlan.Frames(held with { End = RunEnd.Black }, FrameRate.Fps25, 0));
    }
}
