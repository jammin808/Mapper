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

    private static string[] Shapes(Playlist list) => [.. ExportPlan.Runs(list, Length).Select(Shape)];

    [Fact]
    public void ARunEndsAtAHoldAtAStopAndAtTheEndOfTheList()
    {
        var list = List(Clip("a"), Clip("b", EndAction.Hold), Clip("c", EndAction.Stop), Clip("d"), Clip("e"));

        Assert.Equal(["a b: Holds 20", "c: Black 10", "d e: Holds 20"], Shapes(list));
        Assert.Equal([0, 2, 3], ExportPlan.Runs(list, Length).Select(r => r.First));
        Assert.Equal([0, 10 * Second], ExportPlan.Runs(list, Length)[0].Items.Select(i => i.FromNs));
        Assert.Empty(ExportPlan.Runs(List(), Length));
    }

    [Fact]
    public void ALoopingItemALoopingListAndAGotoBackAreOnePass()
    {
        Assert.Equal(["a b: Loops 20", "c: Holds 10"], Shapes(List(Clip("a"), Clip("b", EndAction.Loop), Clip("c"))));
        Assert.Equal("b", ExportPlan.Runs(List(Clip("a"), Clip("b", EndAction.Loop)), Length)[0].LoopsTo!.Id);

        var looping = List(Clip("a"), Clip("b"), Clip("c")) with { Loop = true };
        Assert.Equal(["a b c: Loops 30"], Shapes(looping));
        Assert.Equal("a", ExportPlan.Runs(looping, Length)[0].LoopsTo!.Id);

        var back = List(Clip("a"), Clip("b"), Clip("c", EndAction.Goto, "b"), Clip("d"));
        Assert.Equal(["a b c: Loops 30", "d: Holds 10"], Shapes(back));
        Assert.Equal("b", ExportPlan.Runs(back, Length)[0].LoopsTo!.Id);
    }

    [Fact]
    public void AGotoIsFollowedAndOneThatNamesNoItemGoesOnInTheListsOrder()
    {
        Assert.Equal(["a c: Holds 20", "b: Holds 10"], Shapes(List(Clip("a", EndAction.Goto, "c"), Clip("b", EndAction.Hold), Clip("c"))));
        Assert.Equal(["a b: Holds 20"], Shapes(List(Clip("a", EndAction.Goto, "gone"), Clip("b"))));
        // The GO a person gives for an item another run plays too.
        var list = List(Clip("a"), Clip("b", EndAction.Hold), Clip("c", EndAction.Goto, "b"));
        Assert.Equal("c b: Holds 20", Shape(ExportPlan.Run(list, 2, Length)));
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

        var run = ExportPlan.Runs(list, Length)[0];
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

    [Fact]
    public void PlaylistsInOneSyncGroupRunTogetherFromTheSamePlace()
    {
        var main = List(Clip("a", EndAction.Hold), Clip("b")) with { SyncGroup = "wall" };
        var side = new Playlist("pl_2", "Side", [Clip("x", EndAction.Hold), Clip("y", EndAction.Loop)], false, "wall");
        var brief = new Playlist("pl_3", "Brief", [Clip("z")], false, "wall");
        var alone = new Playlist("pl_4", "Alone", [Clip("q")], false, null);
        var project = Project.CreateDefault() with { Playlists = [main, side, brief, alone] };
        var runs = ExportPlan.Runs(main, Length);

        Assert.Equal(["a: Holds 10", "x: Holds 10", "z: Holds 10"], ExportPlan.Together(project, runs[0], Length).Select(Shape));
        Assert.Equal(["b: Holds 10", "y: Loops 10"], ExportPlan.Together(project, runs[1], Length).Select(Shape));
        Assert.Equal(["q: Holds 10"], ExportPlan.Together(project, ExportPlan.Run(alone, 0, Length), Length).Select(Shape));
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

    [Fact]
    public void AStopEndsInOneBlackPicture()
    {
        var held = ExportPlan.Runs(List(Clip("a", EndAction.Hold)), Length)[0];
        Assert.Equal(250, ExportPlan.Frames(held, FrameRate.Fps25, 0));
        Assert.Equal(251, ExportPlan.Frames(held with { End = RunEnd.Black }, FrameRate.Fps25, 0));
    }
}
