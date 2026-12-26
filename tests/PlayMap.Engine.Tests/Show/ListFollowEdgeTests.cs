using System.Collections.Immutable;
using System.Text.Json;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Core.Wire;
using PlayMap.Engine.Playback;
using PlayMap.Engine.Rendering;
using PlayMap.Render.Engine;

namespace PlayMap.Engine.Tests.Show;

/// <summary>Where a playing list goes when the edit is awkward: the item on the air or the one coming in leaves the list, an end changes
/// under a looping item, a draft reorders, a GO is given ahead, a sync member hears an edit late. STATE names what then plays.</summary>
public sealed class ListFollowEdgeTests
{
    private const long S = 1_000_000_000;
    private static readonly SourceRef RedRef = SourceRef.Solid("#FF0000");

    private static PlaylistPlayback Lane(ShowRig rig) => rig.Engine.Playback.Lane("pl_show")!;

    private static PlaylistItem Item(ShowRig rig, string id) => rig.Engine.Store.Project.FindPlaylist("pl_show")!.Items.Find(id)!;

    /// <summary>Five ten-second items, it_a to it_e.</summary>
    private static ShowRig Five(Func<PlaylistItem, PlaylistItem>? mend = null)
    {
        var p = ShowRig.OneScreen();
        var items = p.Playlists[0].Items;
        items = items.AddRange(new[] { "it_d", "it_e" }.Select(id => items[0] with { Id = id, Label = id }));
        return new ShowRig(p with { Playlists = [p.Playlists[0] with { Items = mend is null ? items : [.. items.Select(mend)] }] });
    }

    private static Func<PlaylistItem, PlaylistItem> Fades(string id, long ns) =>
        i => i.Id == id ? i with { Transition = TransitionKind.Fade, TransitionNs = ns } : i;

    /// <summary>Lets the lane's ticks see the clock at an instant, and what they made of it.</summary>
    private static async Task At(ShowRig rig, long leaderNs)
    {
        rig.Clock.NowNs = leaderNs;
        await rig.Ticked();
        await rig.Ticked();
    }

    private static Task<string> Red(ShowRig rig, string item) => rig.Ok($"SET {item} source {{\"kind\":\"color\",\"id\":\"#FF0000\"}}");

    private static string? StateNext(ShowRig rig)
    {
        var next = rig.State().GetProperty("playlists").EnumerateArray().Single(l => l.GetProperty("id").GetString() == "pl_show").GetProperty("next");
        return next.ValueKind == JsonValueKind.Null ? null : next.GetProperty("id").GetString();
    }

    /// <summary>STATE's next is the item the list then plays.</summary>
    private static async Task PlaysWhatStateSays(ShowRig rig, string next)
    {
        Assert.Equal(next, StateNext(rig));
        await At(rig, Lane(rig).SwitchAtLeaderNs);
        Assert.Equal(next, Lane(rig).ItemId);
    }

    // ---- an item leaves the list --------------------------------------------------------------------------

    [Fact]
    public async Task AnItemTakenOutAsItIsMadeReadyPlaysAndTheListGoesOnAfterIt()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        await At(rig, Lane(rig).SwitchAtLeaderNs - S);
        await rig.Ok("PLAYLIST REMOVE pl_show it_b");
        await PlaysWhatStateSays(rig, "it_b");
        await PlaysWhatStateSays(rig, "it_c");
    }

    [Fact]
    public async Task AnItemTakenOutWhileAGoMixesItInPlaysAndTheListGoesOnAfterIt()
    {
        await using var rig = Five(Fades("it_c", 2 * S));
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(1_000);
        await rig.Ok("PLAYLIST GO pl_show it_c");
        rig.Advance(500);
        await rig.Ok("PLAYLIST REMOVE pl_show it_c");
        await PlaysWhatStateSays(rig, "it_c");
        await PlaysWhatStateSays(rig, "it_d");
    }

    [Theory]
    [InlineData("VIDEO PAUSE", "PLAYLIST REMOVE pl_show it_a", "VIDEO PLAY")]
    [InlineData("PLAYLIST REMOVE pl_show it_a", "VIDEO PAUSE", "VIDEO PLAY")]
    public async Task ThePlayingItemTakenOutAroundAPauseGoesOnToTheOneInItsPlace(params string[] lines)
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(3_000);
        foreach (var line in lines)
            await rig.Ok(line);
        await PlaysWhatStateSays(rig, "it_b");
    }

    [Theory]
    [InlineData("hold")]
    [InlineData("stop")]
    public async Task ThePlayingItemTakenOutStillHoldsOrStopsAtItsEnd(string end)
    {
        await using var rig = Five(i => i with { End = Enum.Parse<EndAction>(end, ignoreCase: true) });
        await rig.Ok("PLAYLIST GO pl_show");
        var ends = Lane(rig).Clip.Anchor.LeaderAt(Lane(rig).Clip.OutNs);
        rig.Advance(3_000);
        await rig.Ok("PLAYLIST REMOVE pl_show it_a");
        await rig.Ok("VIDEO PAUSE");
        await rig.Ok("VIDEO PLAY");
        Assert.Null(StateNext(rig));
        await At(rig, ends);
        Assert.Equal(end == "hold" ? "it_a" : null, Lane(rig).ItemId);
    }

    [Theory]
    [InlineData("PLAYLIST NEXT pl_show", "it_c")]
    [InlineData("PLAYLIST GO pl_show", "it_c")]
    [InlineData("PLAYLIST PREV pl_show", "it_a")]
    public async Task ASkipFromAnItemThatLeftTheListSkipsNothing(string line, string to)
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_b");
        rig.Advance(1_000);
        await rig.Ok("PLAYLIST REMOVE pl_show it_b");
        await rig.Ok(line);
        Assert.Equal(to, Lane(rig).ItemId);
    }

    /// <summary>A title that left the list keeps its place in it through what is edited after: the one that followed it comes next,
    /// whatever goes in or out above, and one put after the last follows it.</summary>
    [Theory]
    [InlineData("it_b", "it_c", "PLAYLIST REMOVE pl_show it_b", "PLAYLIST REMOVE pl_show it_a")]
    [InlineData("it_b", "it_c", "PLAYLIST REMOVE pl_show it_b", "PLAYLIST MOVE pl_show it_e 0")]
    [InlineData("it_b", "it_d", "PLAYLIST REMOVE pl_show it_b", "PLAYLIST REMOVE pl_show it_c")]
    [InlineData("it_b", "it_c", "PLAYLIST REMOVE pl_show it_b", "PLAYLIST MOVE pl_show it_c 3")]
    [InlineData("it_e", "it_a", "PLAYLIST REMOVE pl_show it_e", "PLAYLIST MOVE pl_show it_a 3")]
    [InlineData("it_e", null, "PLAYLIST REMOVE pl_show it_e", "PLAYLIST REMOVE pl_show it_d")]
    public async Task ATitleThatLeftTheListKeepsItsPlaceInIt(string playing, string? next, params string[] edits)
    {
        foreach (var paused in new[] { false, true })
        {
            await using var rig = Five();
            await rig.Ok("PLAYLIST GO pl_show " + playing);
            rig.Advance(1_000);
            if (paused)
                await rig.Ok("VIDEO PAUSE");
            foreach (var edit in edits)
                await rig.Ok(edit);
            Assert.Equal(next, StateNext(rig));
            if (paused)
                await rig.Ok("VIDEO PLAY");
            if (next is not null)
                await PlaysWhatStateSays(rig, next);
            else
                Assert.Equal(long.MaxValue, Lane(rig).SwitchAtLeaderNs);
        }
    }

    /// <summary>The last title of a list that repeats, taken out as it plays, goes on to the first; one that named the title it goes to
    /// goes there; one that loops loops on.</summary>
    [Theory]
    [InlineData("it_e", "it_a", "PLAYLIST LOOP pl_show ON")]
    [InlineData("it_b", "it_d", "SET it_b gotoItemId \"it_d\"", "SET it_b end \"goto\"")]
    [InlineData("it_b", null, "SET it_b end \"loop\"")]
    public async Task ATitleThatLeftTheListGoesWhereItWasToGo(string playing, string? next, params string[] first)
    {
        await using var rig = Five();
        foreach (var line in first)
            await rig.Ok(line);
        await rig.Ok("PLAYLIST GO pl_show " + playing);
        rig.Advance(1_000);
        await rig.Ok("PLAYLIST REMOVE pl_show " + playing);
        Assert.Equal(next, StateNext(rig));
        if (next is not null)
        {
            await PlaysWhatStateSays(rig, next);
            return;
        }
        await At(rig, rig.Now + 25 * S);
        Assert.Equal((playing, TransportState.Playing), (Lane(rig).ItemId, Lane(rig).Clip.State));
    }

    /// <summary>A list edited while a chase drives it and the title on the air taken out once it is driven by hand: the title's place is
    /// where the list had it last.</summary>
    [Fact]
    public void ATitlesPlaceIsWhereTheListHadItLastWhoeverDroveIt()
    {
        var p = ShowRig.OneScreen();
        var one = p.Playlists[0].Items[0];
        Project With(params string[] ids) => p with { Playlists = [p.Playlists[0] with { Items = [.. ids.Select(id => one with { Id = id, Label = id })] }] };
        var lanes = new PlaybackLanes(_ => 0);
        var (first, moved, without) = (With("it_a", "it_b", "it_c", "it_d"), With("it_d", "it_a", "it_b", "it_c"), With("it_d", "it_a", "it_c"));
        lanes.Reconcile(first);
        lanes.Follow(first, 0);
        Assert.True(lanes.Go(first.Playlists[0], 1, 0).Ok);
        lanes.Guard(first.Playlists[0], "a chase drives it", S);
        lanes.Follow(moved, 2 * S);
        lanes.Guard(moved.Playlists[0], null, 3 * S);
        lanes.Follow(without, 4 * S);
        Assert.Equal(("it_b", "it_c"), (lanes.Lane("pl_show")!.ItemId, lanes.Lane("pl_show")!.NextItemId));
    }

    /// <summary>The title made ready is taken out with the first one: once it plays its old place is past the list's end.</summary>
    [Fact]
    public async Task PreviousFromAPlacePastTheEndOfTheListIsTheLastTitle()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_d");
        await At(rig, Lane(rig).SwitchAtLeaderNs - S);
        await rig.Ok("PLAYLIST REMOVE pl_show it_e");
        await rig.Ok("PLAYLIST REMOVE pl_show it_a");
        await At(rig, Lane(rig).SwitchAtLeaderNs);
        Assert.Equal("it_e", Lane(rig).ItemId);
        await rig.Ok("PLAYLIST PREV pl_show");
        Assert.Equal("it_d", Lane(rig).ItemId);
    }

    [Fact]
    public async Task PreviousFromATitleThatLeftTheListIsTheOneBeforeItsPlace()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_d");
        rig.Advance(1_000);
        await rig.Ok("PLAYLIST REMOVE pl_show it_d");
        await rig.Ok("PLAYLIST PREV pl_show");
        Assert.Equal("it_c", Lane(rig).ItemId);
    }

    /// <summary>PANIC NEXT goes on from a title that left the list as NEXT does.</summary>
    [Fact]
    public async Task APanicThatGoesToTheNextTitleGoesOnFromOneThatLeftTheList()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_b");
        rig.Advance(1_000);
        await rig.Ok("PLAYLIST REMOVE pl_show it_b");
        await rig.Ok("PANIC NEXT FADE 0");
        await At(rig, rig.Now + S);
        Assert.Equal(("it_c", TransportState.Cued), (Lane(rig).ItemId, Lane(rig).Clip.State));
    }

    // ---- what an end does changes --------------------------------------------------------------------------

    [Theory]
    [InlineData(3, 1)]
    [InlineData(9, 2)]
    public async Task ALoopingItemSetToGoOnEndsWithAPassThatLeavesTimeToMakeTheNextReady(int atSeconds, int passes)
    {
        await using var rig = Five(i => i.Id == "it_a" ? i with { End = EndAction.Loop } : i);
        await rig.Ok("PLAYLIST GO pl_show");
        var began = rig.Now;
        await At(rig, began + atSeconds * S);
        var seq = Lane(rig).Clip.Seq;
        await rig.Ok("SET it_a end \"next\"");
        Assert.Equal(("it_a", seq), (Lane(rig).ItemId, Lane(rig).Clip.Seq));
        Assert.Equal(atSeconds * S, Lane(rig).Clip.PositionAt(rig.Now));
        Assert.Equal("it_b", StateNext(rig));
        for (var pass = 1; pass < passes; pass++)
        {
            await At(rig, began + pass * 10 * S);
            Assert.Equal("it_a", Lane(rig).ItemId);
        }
        Assert.Equal(began + passes * 10 * S, Lane(rig).SwitchAtLeaderNs);
        await PlaysWhatStateSays(rig, "it_b");
    }

    [Fact]
    public async Task AnItemSetToLoopFollowsItself()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(3_000);
        await rig.Ok("SET it_a end \"loop\"");
        for (var pass = 0; pass < 3; pass++)
        {
            Assert.Equal("it_a", StateNext(rig));
            await At(rig, rig.Now + 10 * S);
            Assert.Equal(("it_a", TransportState.Playing), (Lane(rig).ItemId, Lane(rig).Clip.State));
        }
    }

    /// <summary>A list of one title that repeats shows the title's new picture as its next pass begins.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("BLIND COMMIT NEXT pl_show")]
    [InlineData("SET it_a end \"loop\"")]
    public async Task ARepeatingTitlesNewPictureComesWithItsNextPass(string? line)
    {
        await using var rig = new ShowRig(ShowRig.OneScreen() is var p ? p with { Playlists = [p.Playlists[0] with { Items = p.Playlists[0].Items[..1], Loop = true }] } : null);
        if (line?.StartsWith("SET", StringComparison.Ordinal) == true)
            await rig.Ok(line);
        await rig.Ok("PLAYLIST GO pl_show");
        var ends = Lane(rig).Clip.Anchor.LeaderAt(Lane(rig).Clip.OutNs);
        var old = Lane(rig).Source;
        await At(rig, rig.Now + 3 * S);
        if (line?.StartsWith("BLIND", StringComparison.Ordinal) == true)
            await rig.Ok("BLIND ON");
        await Red(rig, "it_a");
        if (line?.StartsWith("BLIND", StringComparison.Ordinal) == true)
            await rig.Ok(line);
        await At(rig, ends - 1);
        Assert.Equal(old, Lane(rig).At(rig.Now).Source);
        await At(rig, ends);
        Assert.Equal((RedRef, 0L, TransportState.Playing), (Lane(rig).Source, Lane(rig).Clip.PositionAt(rig.Now), Lane(rig).Clip.State));
        await At(rig, ends + 12 * S);
        Assert.Equal((RedRef, TransportState.Playing), (Lane(rig).Source, Lane(rig).Clip.State));
    }

    /// <summary>What the live list does at an item's end is the live list's: a waiting draft in which the item no longer holds does not
    /// step it.</summary>
    [Fact]
    public async Task ADraftDoesNotMakeTheStepAHeldItemWaitsFor()
    {
        await using var rig = Five(i => i.Id == "it_a" ? i with { End = EndAction.Hold } : i);
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("BLIND ON");
        await rig.Ok("SET it_a end \"next\"");
        await rig.Ok("BLIND COMMIT ON GO pl_show");
        Assert.Equal("it_a", StateNext(rig));
        await At(rig, rig.Now + 11 * S);
        Assert.Equal(("it_a", TransportState.Ended), (Lane(rig).ItemId, Lane(rig).Clip.State));
        await rig.Ok("PLAYLIST NEXT pl_show");
        await At(rig, rig.Now + S);
        Assert.Equal(("it_b", EndAction.Next), (Lane(rig).ItemId, Item(rig, "it_a").End));
    }

    // ---- STATE names what then plays -----------------------------------------------------------------------

    [Fact]
    public async Task StateNamesWhatIsBeingMadeReadyNotTheListsNewOrder()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        await At(rig, Lane(rig).SwitchAtLeaderNs - S);
        await rig.Ok("PLAYLIST MOVE pl_show it_c 1");
        await PlaysWhatStateSays(rig, "it_b");
    }

    [Fact]
    public async Task StateNamesTheItemAGoMixesIn()
    {
        await using var rig = Five(Fades("it_d", 4 * S));
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(1_000);
        await rig.Ok("PLAYLIST GO pl_show it_d");
        await PlaysWhatStateSays(rig, "it_d");
    }

    [Fact]
    public async Task StateNamesWhatFollowsAnItemThatLeftTheList()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_c");
        rig.Advance(1_000);
        await rig.Ok("PLAYLIST REMOVE pl_show it_c");
        await PlaysWhatStateSays(rig, "it_d");
    }

    // ---- a draft waits --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("PLAYLIST REMOVE pl_show it_b", "it_c")]
    [InlineData("PLAYLIST MOVE pl_show it_e 1", "it_e")]
    [InlineData("PLAYLIST MOVE pl_show it_a 2", "it_d")]
    public async Task ADraftsOwnOrderIsPlayedAtItsStepByTheClockOrByNext(string edit, string next)
    {
        foreach (var byHand in new[] { false, true })
        {
            await using var rig = Five();
            await rig.Ok("PLAYLIST GO pl_show");
            await rig.Ok("BLIND ON");
            await rig.Ok(edit);
            await rig.Ok("BLIND COMMIT NEXT pl_show");
            if (byHand)
            {
                Assert.Equal(next, StateNext(rig));
                await rig.Ok("PLAYLIST NEXT pl_show EXPECT " + next);
                Assert.Equal(next, Lane(rig).ItemId);
            }
            else
            {
                await PlaysWhatStateSays(rig, next);
            }
        }
    }

    [Fact]
    public async Task ADraftsVolumeOfTheNextItemIsHeardAtTheStep()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("BLIND ON");
        await rig.Ok("SET it_b volume 0.2");
        await rig.Ok("BLIND COMMIT NEXT pl_show");
        await At(rig, Lane(rig).SwitchAtLeaderNs);
        Assert.Equal(("it_b", 0.2), (Lane(rig).ItemId, Lane(rig).Volume));
    }

    /// <summary>A GO given ahead under a waiting draft: the live item is held up to its instant and the draft's plays from it; the draft
    /// discarded, the live one plays. A title only the draft has leaves what is on the air there until its instant; the draft discarded,
    /// the list goes on as it was.</summary>
    [Theory]
    [InlineData("BLIND COMMIT ON GO pl_show", "PLAYLIST GO pl_show it_b AT +5000", false, false)]
    [InlineData("BLIND COMMIT ON GO pl_show", "PLAYLIST GO pl_show it_b AT +5000", true, false)]
    [InlineData("BLIND COMMIT NEXT pl_show", "PLAYLIST NEXT pl_show AT +5000", false, false)]
    [InlineData("BLIND COMMIT NEXT pl_show", "PLAYLIST NEXT pl_show AT +5000", true, false)]
    [InlineData("BLIND COMMIT NEXT pl_show", "PLAYLIST NEXT pl_show AT +5000", false, true)]
    [InlineData("BLIND COMMIT NEXT pl_show", "PLAYLIST NEXT pl_show AT +5000", true, true)]
    public async Task NothingOfADraftShowsBeforeTheInstantOfTheGoThatLandsIt(string commit, string go, bool discard, bool onlyInTheDraft)
    {
        foreach (var fades in new[] { false, true })
        {
            await using var rig = Five(fades ? Fades("it_b", S) : null);
            await rig.Ok("PLAYLIST GO pl_show");
            var ends = Lane(rig).SwitchAtLeaderNs;
            rig.Advance(1_000);
            var card = Item(rig, "it_b").Source;
            var comes = "it_b";
            await rig.Ok("BLIND ON");
            if (onlyInTheDraft)
            {
                comes = await rig.Ok("PLAYLIST ADD pl_show color:#FF0000 New");
                await rig.Ok("PLAYLIST MOVE pl_show New 1");
            }
            else
            {
                await Red(rig, "it_b");
            }
            await rig.Ok(commit);
            var at = rig.Now + 5 * S;
            await rig.Ok(go);
            // The first of a fade is the outgoing item's: it plays on up to the instant, as under a title only the draft has.
            var stays = onlyInTheDraft || fades;
            Assert.Equal(stays ? comes : "it_c", StateNext(rig));
            await At(rig, at - S);
            Assert.Equal((stays ? "it_a" : "it_b", card), (Lane(rig).At(rig.Now).ItemId, Lane(rig).At(rig.Now).Source));
            Assert.Null(Lane(rig).MixAt(rig.Now));
            if (discard)
                await rig.Ok("BLIND DISCARD");
            await At(rig, at);
            await At(rig, at + S);
            if (onlyInTheDraft && discard)
                Assert.Equal(("it_a", card, "it_b", ends), (Lane(rig).ItemId, Lane(rig).Source, Lane(rig).NextItemId, Lane(rig).SwitchAtLeaderNs));
            else
                Assert.Equal((comes, discard ? card : RedRef, onlyInTheDraft ? "it_b" : "it_c"), (Lane(rig).ItemId, Lane(rig).Source, Lane(rig).NextItemId));
        }
    }

    [Theory]
    [InlineData("PLAYLIST NEXT pl_show")]
    [InlineData("PLAYLIST ANCHOR")]
    public async Task EveryGoBringsTheItemOfACommitThatWaitsForOne(string go)
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST SYNC pl_show g1");
        await rig.Ok("PLAYLIST CUE pl_show it_b");
        await rig.Ok("PLAYLIST GO pl_show it_a");
        rig.Advance(1_000);
        await rig.Ok("BLIND ON");
        await Red(rig, "it_b");
        await rig.Ok("BLIND COMMIT ON GO pl_show");
        if (go == "PLAYLIST ANCHOR")
        {
            await using var leader = Five();
            leader.Clock.NowNs = rig.Now;
            await leader.Ok("PLAYLIST GO pl_show it_b");
            go = "PLAYLIST ANCHOR pl_show " + leader.Engine.AnchorJson("pl_show");
        }
        await rig.Ok(go);
        Assert.Equal(("it_b", RedRef), (Lane(rig).At(rig.Now).ItemId, Lane(rig).At(rig.Now).Source));
        await At(rig, rig.Now + S);
        Assert.Equal((RedRef, RedRef), (Lane(rig).Source, Item(rig, "it_b").Source));
    }

    [Fact]
    public async Task VideoPlayPlaysTheItemThatIsLoadedAndTheCommitItLandsGivesWhatFollows()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_a");
        rig.Advance(1_000);
        await rig.Ok("VIDEO PAUSE");
        var loaded = Lane(rig).Source;
        await rig.Ok("BLIND ON");
        await Red(rig, "it_a");
        await Red(rig, "it_b");
        await rig.Ok("BLIND COMMIT ON GO pl_show");
        await rig.Ok("VIDEO PLAY");
        Assert.Equal(("it_a", loaded, "it_b", RedRef), (Lane(rig).ItemId, Lane(rig).Source, Lane(rig).NextItemId, Lane(rig).NextSource));
        await At(rig, rig.Now + S);
        Assert.Equal((loaded, RedRef, RedRef), (Lane(rig).Source, Lane(rig).NextSource, Item(rig, "it_a").Source));
    }

    /// <summary>A draft that takes out the item on the air and the one before it: the committed list goes on at the item that followed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADraftThatTakesOutTheItemOnTheAirGoesOnInItsPlace(bool byHand)
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_b");
        await rig.Ok("BLIND ON");
        await rig.Ok("PLAYLIST REMOVE pl_show it_b");
        await rig.Ok("PLAYLIST REMOVE pl_show it_a");
        await rig.Ok("BLIND COMMIT NEXT pl_show");
        if (byHand)
        {
            await rig.Ok("PLAYLIST NEXT pl_show EXPECT it_c");
            await At(rig, rig.Now + S);
            Assert.Equal("it_c", Lane(rig).ItemId);
        }
        else
        {
            await PlaysWhatStateSays(rig, "it_c");
        }
        await PlaysWhatStateSays(rig, "it_d");
    }

    /// <summary>A clip verb takes back a GO given ahead; the item it leaves on the air holds as the live list says, whatever the end the
    /// waiting draft gives it.</summary>
    [Fact]
    public async Task AHeldItemWaitsOnWhenAClipVerbTakesBackTheGoADraftWaitsFor()
    {
        await using var rig = Five(i => i.Id == "it_a" ? i with { End = EndAction.Hold } : i with { Transition = TransitionKind.Fade, TransitionNs = S });
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("BLIND ON");
        await rig.Ok("SET it_a end \"next\"");
        await rig.Ok("BLIND COMMIT ON GO pl_show");
        await rig.Ok("PLAYLIST NEXT pl_show AT +5000");
        await rig.Ok("VIDEO SEEK 0:01");
        Assert.Equal((null, long.MaxValue), (Lane(rig).NextItemId, Lane(rig).SwitchAtLeaderNs));
    }

    /// <summary>A commit is too late when it changes what is being made ready: which item it is, or the item itself.</summary>
    [Theory]
    [InlineData("PLAYLIST MOVE pl_show it_e 1")]
    [InlineData("SET it_b volume 0.2")]
    public async Task ACommitThatChangesWhatIsBeingMadeReadyIsTooLate(string edit)
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("BLIND ON");
        await rig.Ok(edit);
        await At(rig, Lane(rig).SwitchAtLeaderNs - S);
        Assert.StartsWith("too late to change what Show plays next", await rig.Refused("BLIND COMMIT NEXT pl_show"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACommitThatChangesTheItemAGoAheadIsAboutToMixInIsTooLate()
    {
        await using var rig = Five(Fades("it_c", S));
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("PLAYLIST GO pl_show it_c AT +1500");
        await rig.Ok("BLIND ON");
        await rig.Ok("SET it_c volume 0.2");
        Assert.StartsWith("too late to change what Show plays next", await rig.Refused("BLIND COMMIT NEXT pl_show"), StringComparison.Ordinal);
    }

    /// <summary>At the very instant of a step the lane's next item is the one on the air, so what is next is what follows that one.</summary>
    [Fact]
    public async Task WhatIsNextAtTheInstantOfAStepFollowsTheItemItBrings()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        var list = rig.Engine.Store.Project.Playlists[0];
        var lane = Lane(rig);
        Assert.Equal("it_b", PlaybackLanes.NextOf(list, lane, lane.SwitchAtLeaderNs - 1)?.Id);
        Assert.Equal("it_c", PlaybackLanes.NextOf(list, lane, lane.SwitchAtLeaderNs)?.Id);
    }

    // ---- a clip whose length is not known yet --------------------------------------------------------------

    /// <summary>A clip put next before anything knows how long it is plays for its own length once that is known, whenever that is, and
    /// the list goes on after it.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(9)]
    [InlineData(12)]
    public void AClipMeasuredLateDoesNotStopTheList(int knownAtSeconds)
    {
        var length = 0L;
        MediaItem Clip() => new("md_1", "md_1", MediaKind.Video, "/clips/md_1.mp4", "", 0, MediaInfo.Unknown with { DurationNs = length }, []);
        PlaylistItem Card(string id) => PlaylistItem.For(id, RedRef, id) with { DurationNs = 10 * S };
        var project = Project.CreateDefault() with
        {
            Media = [Clip()],
            Playlists = [new Playlist("pl_1", "List", [Card("it_1"), PlaylistItem.For("it_2", SourceRef.Media("md_1"), "Clip"), Card("it_3")], false, null)],
        };
        var lanes = new PlaybackLanes(_ => length);
        lanes.Reconcile(project);
        Assert.True(lanes.Go(project.Playlists[0], 0, 0).Ok);
        for (var at = 0L; at <= 17 * S; at += S / 2)
        {
            if (at == knownAtSeconds * S)
            {
                length = 6 * S;
                project = project with { Media = [Clip()] };
            }
            lanes.Follow(project, at);
            lanes.Tick(project, at);
            Assert.Equal(at < 10 * S ? "it_1" : at < 16 * S ? "it_2" : "it_3", lanes.Lane("pl_1")!.At(at).ItemId);
        }
    }

    /// <summary>A clip whose length became known only after it was put next has it, and what follows, from the first verb given on it,
    /// though the verb comes before the switch.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVerbOnAnIncomingClipMeasuredLateDoesNotStopTheList(bool seeks)
    {
        var length = 0L;
        MediaItem Clip() => new("md_1", "md_1", MediaKind.Video, "/clips/md_1.mp4", "", 0, MediaInfo.Unknown with { DurationNs = length }, []);
        PlaylistItem Card(string id) => PlaylistItem.For(id, RedRef, id) with { DurationNs = 10 * S };
        var clip = PlaylistItem.For("it_2", SourceRef.Media("md_1"), "Clip") with { Transition = TransitionKind.Fade, TransitionNs = 2 * S };
        var project = Project.CreateDefault() with { Media = [Clip()], Playlists = [new Playlist("pl_1", "List", [Card("it_1"), clip, Card("it_3")], false, null)] };
        var lanes = new PlaybackLanes(_ => length);
        lanes.Reconcile(project);
        lanes.Follow(project, 0);
        Assert.True(lanes.Go(project.Playlists[0], 0, 0).Ok);
        Assert.True(lanes.Go(project.Playlists[0], 1, 3 * S).Ok);
        length = 6 * S;
        project = project with { Media = [Clip()] };
        lanes.Follow(project, 3 * S + S / 2);
        Assert.True(lanes.Transport(project.Playlists[0], c => seeks ? c.Seek(S, 4 * S) : c.SetRate(1.5, 4 * S), 4 * S).Ok);
        var lane = lanes.Lane("pl_1")!;
        Assert.Equal(("it_2", 6 * S, "it_3", lane.Clip.Anchor.LeaderAt(6 * S)), (lane.ItemId, lane.Clip.OutNs, lane.NextItemId, lane.SwitchAtLeaderNs));
    }

    /// <summary>A looping clip told to go on before anything knows how long it is plays the one pass, though its length is known only in
    /// that pass's last second.</summary>
    [Fact]
    public void ALoopingClipOfNoKnownLengthToldToGoOnPlaysOnePass()
    {
        var length = 0L;
        MediaItem Clip() => new("md_1", "md_1", MediaKind.Video, "/clips/md_1.mp4", "", 0, MediaInfo.Unknown with { DurationNs = length }, []);
        Project With(EndAction end) => Project.CreateDefault() with
        {
            Id = "prj_1",
            Media = [Clip()],
            Playlists = [new Playlist("pl_1", "List", [PlaylistItem.For("it_1", SourceRef.Media("md_1"), "Clip") with { End = end }, PlaylistItem.For("it_2", RedRef, "Card") with { DurationNs = 10 * S }], false, null)],
        };
        var lanes = new PlaybackLanes(_ => length);
        lanes.Reconcile(With(EndAction.Loop));
        lanes.Follow(With(EndAction.Loop), 0);
        Assert.True(lanes.Go(With(EndAction.Loop).Playlists[0], 0, 0).Ok);
        lanes.Follow(With(EndAction.Next), 3 * S);
        length = 10 * S;
        lanes.Follow(With(EndAction.Next), 9 * S);
        Assert.Equal(("it_2", 10 * S), (lanes.Lane("pl_1")!.NextItemId, lanes.Lane("pl_1")!.SwitchAtLeaderNs));
    }

    /// <summary>A held clip told in its last second to go on, in a list of its own that repeats, goes round without a hold: its decoder is
    /// open.</summary>
    [Fact]
    public void AClipThatComesToFollowItselfGoesRoundAtItsEnd()
    {
        var clip = PlaylistItem.For("it_1", SourceRef.Media("md_1"), "Clip") with { End = EndAction.Hold };
        Project With(PlaylistItem item) => Project.CreateDefault() with { Playlists = [new Playlist("pl_1", "List", [item], true, null)] };
        var lanes = new PlaybackLanes(_ => 10 * S);
        lanes.Reconcile(With(clip));
        lanes.Follow(With(clip), 0);
        Assert.True(lanes.Go(With(clip).Playlists[0], 0, 0).Ok);
        lanes.Follow(With(clip with { End = EndAction.Next }), 9 * S);
        Assert.Equal(("it_1", 10 * S), (lanes.Lane("pl_1")!.NextItemId, lanes.Lane("pl_1")!.SwitchAtLeaderNs));
    }

    // ---- a GO or an edit gives an instant ------------------------------------------------------------------

    [Fact]
    public async Task AFadeGivenForLaterIsKeptThroughAnEditOfTheList()
    {
        await using var rig = Five(Fades("it_d", S));
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(1_000);
        await rig.Ok("PLAYLIST GO pl_show it_d AT +5000");
        var given = Lane(rig);
        await Red(rig, "it_b");
        Assert.Equal(given, Lane(rig));
    }

    [Fact]
    public async Task ALongerFadeOnTheNextItemOpensNoEarlierThanItCanBeMadeReady()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        await At(rig, Lane(rig).SwitchAtLeaderNs - 6 * S);
        await rig.Ok("SET it_b transitionNs 9000000000");
        await rig.Ok("SET it_b transition \"fade\"");
        Assert.Equal((rig.Now + 2 * S, rig.Now + 6 * S), (Lane(rig).MixStartNs, Lane(rig).SwitchAtLeaderNs));
    }

    /// <summary>Media added as the last item ends takes over once its decoder has had the time every next item has, the last frame held
    /// until then; a picture the renderer draws needs none.</summary>
    [Theory]
    [InlineData(true, 1_700)]
    [InlineData(false, 0)]
    public void AnItemAddedAsTheLastOneEndsHasTheTimeToBeMadeReady(bool media, int heldMs)
    {
        var clip = new MediaItem("md_1", "md_1", MediaKind.Video, "/clips/md_1.mp4", "", 0, MediaInfo.Unknown with { DurationNs = 10 * S }, []);
        var card = PlaylistItem.For("it_1", RedRef, "Card") with { DurationNs = 10 * S };
        var project = Project.CreateDefault() with { Media = [clip], Playlists = [new Playlist("pl_1", "List", [card], false, null)] };
        var lanes = new PlaybackLanes(_ => 10 * S);
        lanes.Reconcile(project);
        Assert.True(lanes.Go(project.Playlists[0], 0, 0).Ok);
        lanes.Follow(project, 0);
        var added = media ? PlaylistItem.For("it_2", SourceRef.Media("md_1"), "Clip") : card with { Id = "it_2" };
        project = project with { Playlists = [project.Playlists[0] with { Items = ImmutableArray.Create(card, added) }] };
        lanes.Follow(project, 10 * S - 300_000_000);
        var switches = 10 * S + heldMs * 1_000_000L;
        Assert.Equal(("it_2", switches), (lanes.Lane("pl_1")!.NextItemId, lanes.Lane("pl_1")!.SwitchAtLeaderNs));
        lanes.Tick(project, switches - 1);
        Assert.Equal("it_1", lanes.Lane("pl_1")!.At(switches - 1).ItemId);
        lanes.Tick(project, switches);
        Assert.Equal("it_2", lanes.Lane("pl_1")!.ItemId);
    }

    [Fact]
    public async Task AGoWithNoItemNamedPlaysTheCuedOne()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST CUE pl_show it_c");
        await rig.Ok("PLAYLIST GO pl_show");
        Assert.Equal(("it_c", TransportState.Playing, "it_d"), (Lane(rig).ItemId, Lane(rig).Clip.State, Lane(rig).NextItemId));
    }

    /// <summary>A goto whose target has left the list goes on in the list's order, whether the item that names it plays or comes next.</summary>
    [Theory]
    [InlineData("it_b")]
    [InlineData("it_a")]
    public async Task AGotoWhoseTargetLeftTheListGoesOnInItsOrder(string names)
    {
        await using var rig = Five(i => i.Id == names ? i with { End = EndAction.Goto, GotoItemId = "it_e" } : i);
        await rig.Ok("PLAYLIST GO pl_show it_a");
        await At(rig, rig.Now + S);
        await rig.Ok("PLAYLIST REMOVE pl_show it_e");
        await PlaysWhatStateSays(rig, "it_b");
        await PlaysWhatStateSays(rig, "it_c");
        Assert.Equal(TransportState.Playing, Lane(rig).Clip.State);
    }

    /// <summary>The last item's goto with no target left ends the list, or starts it again when the list loops.</summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "it_a")]
    public async Task TheLastItemsGotoWithNoTargetEndsTheListAsItsLoopSays(bool loop, string? next)
    {
        await using var rig = Five(i => i.Id == "it_e" ? i with { End = EndAction.Goto, GotoItemId = "it_c" } : i);
        if (loop)
            await rig.Ok("PLAYLIST LOOP pl_show ON");
        await rig.Ok("PLAYLIST GO pl_show it_e");
        await rig.Ok("PLAYLIST REMOVE pl_show it_c");
        Assert.Equal((next, next), (Lane(rig).NextItemId, StateNext(rig)));
    }

    private static ItemOnAir? OnAir(ShowRig rig, long leaderNs)
    {
        using var sources = new EngineSources(null);
        sources.BeginFrame(rig.Engine.Snapshot, 1);
        return sources.Item(SourceRef.Playlist("pl_show"), leaderNs);
    }

    /// <summary>A title taken out while it plays keeps the effects it has on the air, as they were last edited, whether another follows
    /// it or it holds.</summary>
    [Theory]
    [InlineData("next")]
    [InlineData("hold")]
    public async Task ATitleTakenOutKeepsItsEffectsOnTheAir(string end)
    {
        await using var rig = Five(i => i with { End = Enum.Parse<EndAction>(end, ignoreCase: true) });
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("FX ADD it_a fx.invert");
        var had = OnAir(rig, rig.Now);
        Assert.Single(had!.Value.Item.Fx.Slots);
        await rig.Ok("PLAYLIST REMOVE pl_show it_a");
        Assert.Equal(had, OnAir(rig, rig.Now));
    }

    /// <summary>A title taken out as it is made ready comes in with its own effects, not those of the title before it.</summary>
    [Fact]
    public async Task ATitleTakenOutAsItIsMadeReadyComesInWithItsEffects()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("FX ADD it_b fx.invert");
        var step = Lane(rig).SwitchAtLeaderNs;
        await At(rig, step - S);
        await rig.Ok("PLAYLIST REMOVE pl_show it_b");
        var shown = OnAir(rig, step)!.Value.Item;
        Assert.Equal("it_b", shown.Id);
        Assert.Single(shown.Fx.Slots);
    }

    // ---- a commit and the GOs around it ------------------------------------------------------------------------

    /// <summary>A step given for before a commit's instant is made in the live list, and shows its version of the title.</summary>
    [Theory]
    [InlineData("PLAYLIST NEXT pl_show", 0)]
    [InlineData("PLAYLIST NEXT pl_show AT +3000", 3)]
    [InlineData("PLAYLIST GO pl_show", 0)]
    [InlineData("PLAYLIST GO pl_show AT +3000", 3)]
    public async Task AStepBeforeTheCommitsInstantPlaysTheLiveVersion(string second, int aheadSeconds)
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_a");
        await At(rig, rig.Now + S);
        await rig.Ok("BLIND ON");
        foreach (var item in new[] { "it_b", "it_c" })
            await Red(rig, item);
        await rig.Ok("BLIND COMMIT ON GO pl_show");
        await rig.Ok("PLAYLIST NEXT pl_show AT +5000");
        await At(rig, rig.Now + S / 2);
        var given = rig.Now;
        await rig.Ok(second);
        await At(rig, given + aheadSeconds * S + S / 10);
        var shown = Lane(rig).At(rig.Now);
        Assert.NotEqual(RedRef, Item(rig, shown.ItemId!).Source);
        Assert.Equal(Item(rig, shown.ItemId!).Source, shown.Source);
        await rig.Ok("BLIND DISCARD");
        await At(rig, given + 6 * S);
        Assert.NotEqual(RedRef, Lane(rig).At(rig.Now).Source);
    }

    /// <summary>A step given for the commit's instant or after it is made in the list the commit makes.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    public async Task AStepFromTheCommitsInstantOnPlaysTheCommittedVersion(int aheadSeconds)
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_a");
        await At(rig, rig.Now + S);
        await rig.Ok("BLIND ON");
        await Red(rig, "it_c");
        await rig.Ok("BLIND COMMIT ON GO pl_show");
        var given = rig.Now;
        await rig.Ok("PLAYLIST GO pl_show it_b AT +5000");
        await rig.Ok($"PLAYLIST GO pl_show it_c AT +{aheadSeconds}000");
        await At(rig, given + 5 * S);
        await At(rig, given + aheadSeconds * S);
        Assert.Equal(("it_c", RedRef, RedRef), (Lane(rig).ItemId, Lane(rig).At(rig.Now).Source, Item(rig, "it_c").Source));
    }

    /// <summary>A draft discarded right behind the timed GO its commit waited for is not shown at the GO's instant.</summary>
    [Fact]
    public async Task ADraftDiscardedRightBehindItsTimedGoIsNotShown()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show it_a");
        await At(rig, rig.Now + S);
        var live = Item(rig, "it_b").Source;
        await rig.Ok("BLIND ON");
        await Red(rig, "it_b");
        await rig.Ok("BLIND COMMIT ON GO pl_show");
        // The two lines run in one turn of the lane: no tick is between them.
        Assert.True(WireGrammar.TryParse("PLAYLIST GO pl_show it_b AT +5000", out var go, out _));
        Assert.True(WireGrammar.TryParse("BLIND DISCARD", out var discard, out _));
        var at = rig.Now + 5 * S;
        var (first, then) = await rig.Engine.Lane.RunAsync(() => (rig.Engine.HandleAsync(go, ShowRig.Desk, CancellationToken.None).AsTask(),
            rig.Engine.HandleAsync(discard, ShowRig.Desk, CancellationToken.None).AsTask()));
        Assert.True((await first).Ok);
        Assert.True((await then).Ok);
        await At(rig, at + S / 10);
        Assert.Equal(("it_b", live), (Lane(rig).At(rig.Now).ItemId, Lane(rig).At(rig.Now).Source));
    }

    /// <summary>What an armed show, a lock set since or another show opened keeps from landing is not played: the step, by the clock,
    /// by NEXT or by a GO given ahead, shows the live version.</summary>
    [Theory]
    [InlineData("armed", null)]
    [InlineData("armed", "PLAYLIST NEXT pl_show")]
    [InlineData("armed", "PLAYLIST GO pl_show it_b AT +3000")]
    [InlineData("lock", null)]
    [InlineData("lock", "PLAYLIST NEXT pl_show")]
    [InlineData("lock", "PLAYLIST GO pl_show it_b AT +3000")]
    [InlineData("another show", "PLAYLIST NEXT pl_show")]
    public async Task ACommitTheAirWouldNotKeepIsNotPlayed(string why, string? step)
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        await At(rig, rig.Now + S);
        var live = Item(rig, "it_b").Source;
        await rig.Ok("BLIND ON", ShowRig.Remote);
        await rig.Ok("SET it_b source {\"kind\":\"color\",\"id\":\"#FF0000\"}", ShowRig.Remote);
        await rig.Ok("BLIND COMMIT NEXT pl_show", ShowRig.Remote);
        Assert.Equal(RedRef, Lane(rig).NextSource);
        switch (why)
        {
            case "armed":
                await rig.Ok("SHOW ARM");
                break;
            case "lock":
                await rig.Engine.Lane.RunAsync(() => rig.Engine.Store.ApplyUnrecorded("a lock from the pair",
                    p => p with { Show = p.Show with { Locks = [new ShowLock(LockAreas.Playlists, LockKind.Area, "Desk", 0, "")] } }));
                break;
        }
        var by = Lane(rig).SwitchAtLeaderNs;
        if (step is not null)
        {
            Assert.True(WireGrammar.TryParse(step, out var line, out _));
            // The show and the step come in one turn of the lane: no tick is between them.
            Assert.True((await await rig.Engine.Lane.RunAsync(() =>
            {
                if (why == "another show")
                    rig.Engine.Store.Replace(rig.Engine.Store.Project with { Id = "prj_other" }, "another show");
                return rig.Engine.HandleAsync(line, ShowRig.Desk, CancellationToken.None).AsTask();
            })).Ok);
            by = rig.Now + (step.Contains("AT", StringComparison.Ordinal) ? 3 * S : 0);
            Assert.Equal(("it_b", live), (Lane(rig).At(by).ItemId, Lane(rig).At(by).Source));
        }
        else
        {
            await At(rig, rig.Now + S / 10);
        }
        await At(rig, by);
        Assert.Equal(("it_b", live, live), (Lane(rig).ItemId, Lane(rig).Source, Item(rig, "it_b").Source));
    }

    /// <summary>A GO of a named title plays that title, whatever order the waiting draft gives the list.</summary>
    [Fact]
    public async Task AGoOfANamedTitlePlaysItWhateverOrderADraftGives()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("BLIND ON");
        await rig.Ok("PLAYLIST MOVE pl_show it_e 0");
        await rig.Ok("BLIND COMMIT NEXT pl_show");
        await rig.Ok("PLAYLIST GO pl_show it_c EXPECT it_c");
        Assert.Equal("it_c", Lane(rig).ItemId);
    }

    /// <summary>A draft that gives the list another order is not too late for the step a GO made: the GO's title comes in all the
    /// same.</summary>
    [Fact]
    public async Task ACommitThatReordersAroundTheTitleAGoIsMixingInIsNotTooLate()
    {
        await using var rig = Five(Fades("it_c", S));
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("PLAYLIST GO pl_show it_c AT +1500");
        var step = Lane(rig).SwitchAtLeaderNs;
        await rig.Ok("BLIND ON");
        await rig.Ok("PLAYLIST MOVE pl_show it_e 1");
        await rig.Ok("BLIND COMMIT NEXT pl_show");
        await At(rig, step);
        Assert.Equal(("it_c", 1), (Lane(rig).ItemId, rig.Engine.Store.Project.FindPlaylist("pl_show")!.Items.IndexOfId("it_e")));
    }

    /// <summary>A commit that landed is not one withdrawn: the step being made ready from then on stays as it is through an edit too
    /// late for it.</summary>
    [Fact]
    public void ACommitThatLandedLeavesTheStepBeingMadeReady()
    {
        Project With(SourceRef second) => Project.CreateDefault() with
        {
            Id = "prj_1",
            Playlists = [new Playlist("pl_1", "List", [PlaylistItem.For("it_1", SourceRef.Solid("#00FF00"), "One") with { DurationNs = 10 * S }, PlaylistItem.For("it_2", second, "Two") with { DurationNs = 10 * S }], false, null)],
        };
        var live = With(SourceRef.Solid("#0000FF"));
        var landed = With(RedRef);
        var lanes = new PlaybackLanes(_ => 0);
        lanes.Reconcile(live);
        lanes.Follow(live, 0);
        Assert.True(lanes.Go(live.Playlists[0], 0, 0).Ok);
        lanes.ComesNext(landed.Playlists[0], live, S);
        lanes.Landed();
        lanes.Follow(landed, 9 * S);
        var late = With(SourceRef.Solid("#00FFFF"));
        lanes.Follow(late, 9 * S + S / 10);
        lanes.ComesNext(null, late, 9 * S + S / 5);
        Assert.Equal(("it_2", RedRef), (lanes.Lane("pl_1")!.NextItemId, lanes.Lane("pl_1")!.NextSource));
    }

    /// <summary>A clip only a waiting draft's library has is put next with its length.</summary>
    [Fact]
    public async Task AClipOnlyTheDraftHasIsPutNextWithItsLength()
    {
        await using var rig = Five();
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("BLIND ON");
        var clip = new MediaItem("md_new", "New", MediaKind.Video, "/clips/new.mp4", "", 0, MediaInfo.Unknown with { DurationNs = 7 * S }, []);
        await rig.Engine.Lane.RunAsync(() => rig.Engine.BlindNow!.Store.Apply("a clip", p => p with { Media = p.Media.Add(clip) }));
        await rig.Ok("SET it_b durationNs 0");
        await rig.Ok("SET it_b source {\"kind\":\"media\",\"id\":\"md_new\"}");
        await rig.Ok("BLIND COMMIT NEXT pl_show");
        Assert.Equal((SourceRef.Media("md_new"), 7 * S), (Lane(rig).NextSource, Lane(rig).NextClip.OutNs));
    }

    // ---- a sync group ----------------------------------------------------------------------------------------

    private static async Task<(ShowRig Leader, ShowRig Member)> GroupAsync()
    {
        var (leader, member) = (Five(), Five());
        foreach (var rig in new[] { leader, member })
            await rig.Ok("PLAYLIST SYNC pl_show g1");
        await leader.Ok("PLAYLIST GO pl_show");
        await HearAsync(leader, member);
        return (leader, member);
    }

    private static Task<string> HearAsync(ShowRig leader, ShowRig member) => member.Ok("PLAYLIST ANCHOR pl_show " + leader.Engine.AnchorJson("pl_show"));

    [Fact]
    public async Task AMemberThatHearsAPauseKeepsThePictureTheItemWasLoadedWith()
    {
        var (leader, member) = await GroupAsync();
        await using var first = leader;
        await using var second = member;
        var loaded = Lane(leader).Source;
        foreach (var rig in new[] { leader, member })
        {
            await Red(rig, "it_a");
            rig.Advance(1_000);
        }
        await leader.Ok("VIDEO PAUSE");
        await HearAsync(leader, member);
        Assert.Equal((loaded, loaded, TransportState.Paused), (Lane(leader).Source, Lane(member).Source, Lane(member).Clip.State));
        Assert.Equal("already at that anchor", await member.Refused("PLAYLIST ANCHOR pl_show " + leader.Engine.AnchorJson("pl_show")));
    }

    [Fact]
    public async Task AMemberTheEditReachedTooLateTakesTheLeadersPictureAtTheStep()
    {
        var (leader, member) = await GroupAsync();
        await using var first = leader;
        await using var second = member;
        var step = Lane(leader).SwitchAtLeaderNs;
        await At(leader, step - 2_050_000_000);
        await Red(leader, "it_b");
        await At(member, step - 1_950_000_000);
        await Red(member, "it_b");
        Assert.NotEqual(Lane(leader).NextSource, Lane(member).NextSource);
        foreach (var rig in new[] { leader, member })
            await At(rig, step);
        await HearAsync(leader, member);
        Assert.Equal((RedRef, RedRef), (Lane(leader).Source, Lane(member).Source));
    }

    /// <summary>The other way round: the member has the edit before the step is made ready, the leader after. The member shows what the
    /// leader does, for that step and until the leader's own next one, also of a title both lists have dropped by then, and also when the
    /// leader's word comes before the member's own step.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 20)]
    public async Task AMemberTheEditReachedFirstShowsTheLeadersPictureForTheWholeTitle(bool dropped, int behindMs)
    {
        var (leader, member) = await GroupAsync();
        await using var first = leader;
        await using var second = member;
        var step = Lane(leader).SwitchAtLeaderNs;
        await At(member, step - 2_050_000_000);
        await Red(member, "it_b");
        await At(leader, step - 1_950_000_000);
        await Red(leader, "it_b");
        await At(leader, step);
        await At(member, step - behindMs * 1_000_000L);
        if (dropped)
        {
            foreach (var rig in new[] { leader, member })
                await rig.Ok("PLAYLIST REMOVE pl_show it_b");
        }
        await HearAsync(leader, member);
        foreach (var rig in new[] { leader, member })
            await At(rig, step + 5 * S);
        Assert.Equal(("it_b", Lane(leader).Source, Lane(leader).Clip), (Lane(member).ItemId, Lane(member).Source, Lane(member).Clip));
        Assert.NotEqual(RedRef, Lane(member).Source);
        Assert.Equal("already at that anchor", await member.Refused("PLAYLIST ANCHOR pl_show " + leader.Engine.AnchorJson("pl_show")));
    }

    /// <summary>The leader's anchor said to a node that may already be at it: an edit of the leader's list alone moves nothing.</summary>
    private static async Task HearAgainAsync(ShowRig leader, ShowRig other, bool mirrors)
    {
        var anchor = leader.Engine.AnchorJson("pl_show")!;
        var said = mirrors ? await other.Engine.AdoptMirrorAnchorAsync("pl_show", anchor) : await other.Run("PLAYLIST ANCHOR pl_show " + anchor);
        Assert.True(said.Ok || said.Payload == "already at that anchor", said.Payload);
    }

    /// <summary>The leader's anchor taken by a member, or by the backup that mirrors it.</summary>
    private static async Task TakeAsync(ShowRig leader, ShowRig other, bool mirrors)
    {
        var anchor = leader.Engine.AnchorJson("pl_show")!;
        if (!mirrors)
            await other.Ok("PLAYLIST ANCHOR pl_show " + anchor);
        else
            Assert.True((await other.Engine.AdoptMirrorAnchorAsync("pl_show", anchor)).Ok);
    }

    /// <summary>A member that joins after the title on the air was edited shows the picture the leader loaded, and so does a
    /// backup.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMemberThatJoinsLateShowsThePictureTheLeaderLoaded(bool mirrors)
    {
        await using var leader = Five();
        await using var member = Five();
        foreach (var rig in new[] { leader, member })
            await rig.Ok("PLAYLIST SYNC pl_show g1");
        await leader.Ok("PLAYLIST GO pl_show");
        var loaded = Lane(leader).Source;
        foreach (var rig in new[] { leader, member })
        {
            rig.Advance(1_000);
            await Red(rig, "it_a");
        }
        await TakeAsync(leader, member, mirrors);
        Assert.Equal((loaded, loaded), (Lane(leader).Source, Lane(member).Source));
    }

    /// <summary>A title both lists have dropped is followed while it plays, never taken for the one now in its place; a member that does
    /// not have it on the air refuses the anchor and keeps its own.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnchorOfATitleTheListsDroppedIsNotTakenForAnother(bool mirrors)
    {
        var (leader, member) = await GroupAsync();
        await using var first = leader;
        await using var second = member;
        var step = Lane(leader).SwitchAtLeaderNs;
        foreach (var rig in new[] { leader, member })
        {
            await At(rig, step - S);
            await rig.Ok("PLAYLIST REMOVE pl_show it_b");
            await At(rig, step);
        }
        Assert.Equal(("it_b", "it_c"), (Lane(member).ItemId, Lane(member).NextItemId));
        await leader.Ok("VIDEO PAUSE");
        await TakeAsync(leader, member, mirrors);
        Assert.Equal(("it_b", Lane(leader).Clip), (Lane(member).ItemId, Lane(member).Clip));

        await using var other = Five();
        await other.Ok("PLAYLIST SYNC pl_show g1");
        await other.Ok("PLAYLIST REMOVE pl_show it_b");
        await other.Ok("PLAYLIST GO pl_show it_d");
        var anchor = leader.Engine.AnchorJson("pl_show")!;
        Assert.Equal("Show has no item it_b", mirrors ? (await other.Engine.AdoptMirrorAnchorAsync("pl_show", anchor)).Payload : await other.Refused("PLAYLIST ANCHOR pl_show " + anchor));
        Assert.Equal("it_d", Lane(other).ItemId);
    }

    /// <summary>Shows made apart have titles of other ids: the leader's GO, pause and next title are followed by their place, each
    /// node with its own picture.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShowsMadeApartFollowByPlace(bool mirrors)
    {
        await using var leader = Five();
        await using var member = Five(i => i with { Id = "own" + i.Id[2..], Source = i.Id == "it_c" ? RedRef : i.Source });
        foreach (var rig in new[] { leader, member })
            await rig.Ok("PLAYLIST SYNC pl_show g1");
        foreach (var line in new[] { "PLAYLIST GO pl_show", "PLAYLIST GO pl_show it_c", "VIDEO PAUSE", "VIDEO PLAY" })
        {
            await leader.Ok(line);
            await TakeAsync(leader, member, mirrors);
            var at = Lane(leader).Index;
            Assert.Equal(("own" + Lane(leader).ItemId![2..], at, Lane(leader).Clip.State, Lane(leader).Clip.Anchor), (Lane(member).ItemId, Lane(member).Index, Lane(member).Clip.State, Lane(member).Clip.Anchor));
        }
        Assert.Equal((RedRef, "own_d"), (Lane(member).Source, Lane(member).NextItemId));
        await At(member, Lane(member).SwitchAtLeaderNs);
        await At(leader, member.Now);
        await TakeAsync(leader, member, mirrors);
        Assert.Equal(("it_d", "own_d"), (Lane(leader).ItemId, Lane(member).ItemId));
    }

    /// <summary>A title added on each node has an id of its own on each: it is followed by its place, and goes on being so through
    /// an edit the member does not have.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATitleAddedOnEachNodeIsFollowedByItsPlace(bool mirrors)
    {
        var (leader, member) = await GroupAsync();
        await using var first = leader;
        await using var second = member;
        foreach (var rig in new[] { leader, member })
            await rig.Ok("PLAYLIST ADD pl_show color:#FF0000");
        string Added(ShowRig rig) => rig.Engine.Store.Project.FindPlaylist("pl_show")!.Items[^1].Id;
        Assert.NotEqual(Added(leader), Added(member));
        foreach (var line in new[] { "PLAYLIST GO pl_show " + Added(leader), "PLAYLIST REMOVE pl_show it_a", "VIDEO PAUSE" })
        {
            await leader.Ok(line);
            await HearAgainAsync(leader, member, mirrors);
            Assert.Equal((Added(member), RedRef, Lane(leader).Clip.State), (Lane(member).ItemId, Lane(member).Source, Lane(member).Clip.State));
        }
    }

    /// <summary>A title followed by its place stays on the member's air through any edit of the leader's list, or of its own, and the
    /// leader's next verb: no transport was given to another one.</summary>
    [Theory]
    [InlineData(false, "it_a 4", null)]
    [InlineData(false, "it_c 0", null)]
    [InlineData(true, "it_e 0", null)]
    [InlineData(false, "it_a", null)]
    [InlineData(true, "it_a", null)]
    [InlineData(false, "it_c", "own_c")]
    [InlineData(true, "it_a", "own_c")]
    public async Task AnEditOfTheLeadersListMovesNoTitleFollowedByItsPlace(bool mirrors, string edit, string? dropped)
    {
        await using var leader = Five();
        await using var member = Five(i => i with { Id = "own" + i.Id[2..], Source = i.Id == "it_c" ? RedRef : i.Source });
        foreach (var rig in new[] { leader, member })
            await rig.Ok("PLAYLIST SYNC pl_show g1");
        await leader.Ok("PLAYLIST GO pl_show it_c");
        await TakeAsync(leader, member, mirrors);
        Assert.Equal("own_c", Lane(member).ItemId);
        if (dropped is not null)
            await member.Ok("PLAYLIST REMOVE pl_show " + dropped);
        await member.Ok("BLIND ON");
        await Red(member, "own_e");
        await member.Ok("BLIND COMMIT ON GO pl_show");

        await leader.Ok($"PLAYLIST {(edit.Contains(' ', StringComparison.Ordinal) ? "MOVE" : "REMOVE")} pl_show {edit}");
        await HearAgainAsync(leader, member, mirrors);
        await At(member, member.Now + S / 10);
        Assert.Equal(("own_c", RedRef), (Lane(member).ItemId, Lane(member).Source));
        Assert.NotEqual(RedRef, Item(member, "own_e").Source);

        await leader.Ok("VIDEO PAUSE");
        await HearAgainAsync(leader, member, mirrors);
        Assert.Equal(("own_c", RedRef, Lane(leader).Clip), (Lane(member).ItemId, Lane(member).Source, Lane(member).Clip));
    }

    /// <summary>What a leader says between two titles, or of one the lane plays though no list ever dropped it, is no other title's
    /// place.</summary>
    [Fact]
    public void ANamelessTitleAndOneTheLanePlaysAreNoOthersPlace()
    {
        PlaylistItem Card(string id) => PlaylistItem.For(id, RedRef, id) with { DurationNs = 10 * S };
        Project With(string show, params string[] ids) => Project.CreateDefault() with { Id = show, Playlists = [new Playlist("pl_1", "List", [.. ids.Select(Card)], false, "g1")] };
        var lanes = new PlaybackLanes(_ => 0);
        lanes.Reconcile(With("prj_1", "it_1", "it_2", "it_3"));
        lanes.Follow(With("prj_1", "it_1", "it_2", "it_3"), 0);
        Assert.True(lanes.Go(With("prj_1", "it_1", "it_2", "it_3").Playlists[0], 0, 0).Ok);
        Assert.Equal((-1, false), Place(With("prj_1", "it_1", "it_2", "it_3"), null, 1));

        // The show is opened again as another one, made apart, under the title on the air and the one made ready behind it.
        var apart = With("prj_2", "own_1", "own_2", "own_3");
        lanes.Follow(apart, 9 * S);
        Assert.Equal(("it_1", "it_2"), (lanes.Lane("pl_1")!.ItemId, lanes.Lane("pl_1")!.NextItemId));
        Assert.Equal(((-1, false), (-1, false)), (Place(apart, "it_1", 0), Place(apart, "it_2", 1)));
        Assert.Equal((2, true), Place(apart, "it_3", 2));

        (int, bool) Place(Project p, string? id, int index) => (lanes.PlaceOf(p.Playlists[0], id, index, out var byPlace), byPlace);
    }

    /// <summary>The titles a list dropped are that show's: in another show made apart, one of the same id is followed by its place.</summary>
    [Fact]
    public void ATitleAnotherShowDroppedIsFollowedByItsPlace()
    {
        PlaylistItem Card(string id) => PlaylistItem.For(id, RedRef, id) with { DurationNs = 10 * S };
        Project With(string show, params string[] ids) => Project.CreateDefault() with { Id = show, Playlists = [new Playlist("pl_1", "List", [.. ids.Select(Card)], false, "g1")] };
        var lanes = new PlaybackLanes(_ => 0);
        lanes.Reconcile(With("prj_1", "it_1", "it_2"));
        lanes.Follow(With("prj_1", "it_1", "it_2"), 0);
        lanes.Follow(With("prj_1", "it_1"), 0);
        Assert.Equal(-1, lanes.PlaceOf(With("prj_1", "it_1").Playlists[0], "it_2", 0, out _));
        var apart = With("prj_2", "own_1", "own_2");
        lanes.Follow(apart, 0);
        Assert.Equal((0, 1), (lanes.PlaceOf(apart.Playlists[0], "it_1", 0, out _), lanes.PlaceOf(apart.Playlists[0], "it_2", 1, out _)));
    }

    /// <summary>A member's draft discarded right behind the leader's GO ahead that would have landed it is not shown.</summary>
    [Fact]
    public async Task AMembersDraftDiscardedRightBehindTheLeadersTimedGoIsNotShown()
    {
        var (leader, member) = await GroupAsync();
        await using var first = leader;
        await using var second = member;
        var live = Item(member, "it_b").Source;
        await member.Ok("BLIND ON");
        await Red(member, "it_b");
        await member.Ok("BLIND COMMIT ON GO pl_show");
        await leader.Ok("PLAYLIST GO pl_show it_b AT +5000");
        Assert.True(WireGrammar.TryParse("PLAYLIST ANCHOR pl_show " + leader.Engine.AnchorJson("pl_show"), out var go, out _));
        Assert.True(WireGrammar.TryParse("BLIND DISCARD", out var discard, out _));
        var at = member.Now + 5 * S;
        // The two lines run in one turn of the lane: no tick is between them.
        var (heard, then) = await member.Engine.Lane.RunAsync(() => (member.Engine.HandleAsync(go, ShowRig.Desk, CancellationToken.None).AsTask(),
            member.Engine.HandleAsync(discard, ShowRig.Desk, CancellationToken.None).AsTask()));
        Assert.True((await heard).Ok);
        Assert.True((await then).Ok);
        await At(member, at + S / 10);
        Assert.Equal(("it_b", live), (Lane(member).At(member.Now).ItemId, Lane(member).At(member.Now).Source));
    }

    /// <summary>A title only a member's waiting commit has is not taken for the one in its place: the leader's GO lands the commit and
    /// plays it.</summary>
    [Fact]
    public async Task ATitleOnlyAWaitingCommitHasIsNotTakenForAnother()
    {
        await using var member = Five();
        await member.Ok("PLAYLIST SYNC pl_show g1");
        await member.Ok("PLAYLIST GO pl_show");
        await member.Ok("BLIND ON");
        var added = await member.Ok("PLAYLIST ADD pl_show color:#FF0000");
        await member.Ok("BLIND COMMIT ON GO pl_show");
        var project = member.Engine.Store.Project;
        var list = project.FindPlaylist("pl_show")!;
        await using var leader = new ShowRig(project with { Playlists = [list with { Items = list.Items.Insert(1, PlaylistItem.For(added, RedRef, "New") with { DurationNs = 10 * S }) }] });
        await leader.Ok("PLAYLIST GO pl_show " + added);
        await HearAsync(leader, member);
        await At(member, member.Now + S);
        Assert.Equal((added, RedRef, 5), (Lane(member).ItemId, Lane(member).Source, Lane(member).Index));
    }

    /// <summary>The leader's anchor said again under a later number leaves what is being made ready as it is.</summary>
    [Fact]
    public void TheSameAnchorUnderAnotherNumberLeavesWhatComesNext()
    {
        PlaylistItem Card(string id, string color) => PlaylistItem.For(id, SourceRef.Solid(color), id) with { DurationNs = 10 * S };
        var project = Project.CreateDefault() with { Playlists = [new Playlist("pl_1", "List", [Card("it_1", "#000001"), Card("it_2", "#000002")], false, "g1")] };
        var lanes = new PlaybackLanes(_ => 0);
        lanes.Reconcile(project);
        lanes.Follow(project, 0);
        var clip = ClipTransport.Empty with { Key = "it_1", State = TransportState.Cued, OutNs = 10 * S, Seq = 5 };
        clip = clip.Play(0).Transport;
        Assert.True(lanes.Adopt(project.Playlists[0], 0, clip, 0).Ok);
        project = project with { Playlists = [project.Playlists[0] with { Items = [project.Playlists[0].Items[0], Card("it_2", "#FF0000")] }] };
        lanes.Follow(project, 9 * S);
        Assert.Equal(SourceRef.Solid("#000002"), lanes.Lane("pl_1")!.NextSource);
        Assert.True(lanes.Adopt(project.Playlists[0], 0, clip with { Seq = clip.Seq + 3 }, 9 * S).Ok);
        Assert.Equal((SourceRef.Solid("#000002"), clip.Seq + 3), (lanes.Lane("pl_1")!.NextSource, lanes.Lane("pl_1")!.Clip.Seq));
    }

    /// <summary>A member with a commit waiting for a GO plays the committed title when the leader's GO comes, from its instant and not
    /// before.</summary>
    [Theory]
    [InlineData("it_b", 0)]
    [InlineData("it_b", 5)]
    [InlineData("it_a", 15)]
    public async Task AMembersCommitLandsOnTheLeadersGoAtItsInstant(string item, int aheadSeconds)
    {
        var (leader, member) = await GroupAsync();
        await using var first = leader;
        await using var second = member;
        foreach (var rig in new[] { leader, member })
            await At(rig, rig.Now + S);
        var live = Item(member, item).Source;
        await member.Ok("BLIND ON");
        await Red(member, item);
        await member.Ok("BLIND COMMIT ON GO pl_show");
        var at = leader.Now + aheadSeconds * S;
        await leader.Ok($"PLAYLIST GO pl_show {item}" + (aheadSeconds > 0 ? $" AT +{aheadSeconds}000" : ""));
        await HearAsync(leader, member);
        if (aheadSeconds > 0)
        {
            await At(member, at - S);
            Assert.Equal((item, live), (Lane(member).At(member.Now).ItemId, Lane(member).At(member.Now).Source));
        }
        await At(member, at + S);
        Assert.Equal((item, RedRef, RedRef), (Lane(member).ItemId, Lane(member).Source, Item(member, item).Source));
    }

    /// <summary>A PLAY that resumes the title on the air lands a member's commit without giving the title another picture, as the
    /// leader's own does.</summary>
    [Fact]
    public async Task AMembersCommitLandsOnTheLeadersPlayAndTheTitleKeepsItsPicture()
    {
        var (leader, member) = await GroupAsync();
        await using var first = leader;
        await using var second = member;
        foreach (var rig in new[] { leader, member })
            await At(rig, rig.Now + S);
        await leader.Ok("VIDEO PAUSE");
        await HearAsync(leader, member);
        var loaded = Lane(leader).Source;
        await member.Ok("BLIND ON");
        await Red(member, "it_a");
        await Red(member, "it_b");
        await member.Ok("BLIND COMMIT ON GO pl_show");
        await leader.Ok("VIDEO PLAY");
        await HearAsync(leader, member);
        await At(member, member.Now + S);
        Assert.Equal((RedRef, "it_a", loaded, RedRef), (Item(member, "it_a").Source, Lane(member).ItemId, Lane(member).Source, Lane(member).NextSource));
    }

    /// <summary>A leader's GO ahead to a title only a member's waiting commit has, with nothing on the member's air: nothing shows until
    /// its instant, and nothing at all when the commit is withdrawn first.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATitleOnlyACommitHasShowsNothingBeforeItsInstant(bool withdrawn)
    {
        PlaylistItem Card(string id) => PlaylistItem.For(id, RedRef, id) with { DurationNs = 10 * S };
        Project With(params PlaylistItem[] items) => Project.CreateDefault() with { Playlists = [new Playlist("pl_1", "List", [.. items], false, "g1")] };
        var (live, committed) = (With(Card("it_1")), With(Card("it_1"), Card("it_2")));
        var lanes = new PlaybackLanes(_ => 0);
        lanes.Reconcile(live);
        lanes.Follow(live, 0);
        var clip = ClipTransport.Load("it_2", 0, 10 * S, false, 5).Play(5 * S).Transport;
        Assert.True(lanes.Adopt(committed.Playlists[0], 1, clip, 0, go: true, until: live.Playlists[0]).Ok);
        lanes.ComesNext(committed.Playlists[0], live, 0);
        Assert.Equal((null, "it_2"), (lanes.Lane("pl_1")!.At(4 * S).ItemId, lanes.Lane("pl_1")!.NextItemId));
        if (withdrawn)
        {
            lanes.ComesNext(null, live, 4 * S);
            lanes.Tick(live, 5 * S);
            Assert.True(lanes.Lane("pl_1")!.IsIdle);
        }
        else
        {
            lanes.Tick(live, 5 * S);
            Assert.Equal(("it_2", RedRef), (lanes.Lane("pl_1")!.ItemId, lanes.Lane("pl_1")!.Source));
        }
    }

    /// <summary>A title keeps the picture it was made ready with here when the leader names one this node does not have.</summary>
    [Fact]
    public async Task AnAnchorThatNamesNoPictureThisNodeHasLeavesTheOneMadeReady()
    {
        var (leader, member) = await GroupAsync();
        await using var first = leader;
        await using var second = member;
        var step = Lane(leader).SwitchAtLeaderNs;
        await At(leader, step);
        await At(member, step - S);
        await Red(member, "it_b");
        await At(member, step);
        var loaded = Lane(member).Source;
        Assert.NotEqual(RedRef, loaded);
        await leader.Ok("VIDEO PAUSE");
        var anchor = leader.Engine.AnchorJson("pl_show")!;
        var said = $"\"source\":\"{Lane(leader).Source}\"";
        Assert.Contains(said, anchor, StringComparison.Ordinal);
        await member.Ok("PLAYLIST ANCHOR pl_show " + anchor.Replace(said, "\"source\":\"media:md_gone\"", StringComparison.Ordinal));
        Assert.Equal(("it_b", loaded, TransportState.Paused), (Lane(member).ItemId, Lane(member).Source, Lane(member).Clip.State));
    }

    [Fact]
    public void AnAnchorHeardAtTheStepBeforeTheTickThatMakesItKeepsThePictureMadeReady()
    {
        PlaylistItem Card(string id, string color) => PlaylistItem.For(id, SourceRef.Solid(color), id) with { DurationNs = 10 * S };
        Project With(string color) => Project.CreateDefault() with { Playlists = [new Playlist("pl_1", "List", [Card("it_1", "#000001"), Card("it_2", color)], false, "g1")] };
        var lanes = new PlaybackLanes(_ => 0);
        lanes.Reconcile(With("#000002"));
        lanes.Follow(With("#000002"), 0);
        Assert.True(lanes.Go(With("#000002").Playlists[0], 0, 0).Ok);
        lanes.Follow(With("#FF0000"), 9 * S);
        var clip = lanes.Lane("pl_1")!.NextClip;
        Assert.True(lanes.Adopt(With("#FF0000").Playlists[0], 1, clip with { Seq = clip.Seq + 1 }, 10 * S).Ok);
        Assert.Equal(("it_2", SourceRef.Solid("#000002")), (lanes.Lane("pl_1")!.ItemId, lanes.Lane("pl_1")!.Source));
    }
}
