using System.Collections.Immutable;
using System.Text.Json;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Engine.Playback;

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
    /// discarded, the live one plays.</summary>
    [Theory]
    [InlineData("BLIND COMMIT ON GO pl_show", "PLAYLIST GO pl_show it_b AT +5000", false)]
    [InlineData("BLIND COMMIT ON GO pl_show", "PLAYLIST GO pl_show it_b AT +5000", true)]
    [InlineData("BLIND COMMIT NEXT pl_show", "PLAYLIST NEXT pl_show AT +5000", false)]
    [InlineData("BLIND COMMIT NEXT pl_show", "PLAYLIST NEXT pl_show AT +5000", true)]
    public async Task NothingOfADraftShowsBeforeTheInstantOfTheGoThatLandsIt(string commit, string go, bool discard)
    {
        foreach (var fades in new[] { false, true })
        {
            await using var rig = Five(fades ? Fades("it_b", S) : null);
            await rig.Ok("PLAYLIST GO pl_show");
            rig.Advance(1_000);
            var card = Item(rig, "it_b").Source;
            await rig.Ok("BLIND ON");
            await Red(rig, "it_b");
            await rig.Ok(commit);
            var at = rig.Now + 5 * S;
            await rig.Ok(go);
            await At(rig, at - S);
            Assert.Equal(card, Lane(rig).At(rig.Now).Source);
            Assert.Null(Lane(rig).MixAt(rig.Now));
            if (discard)
                await rig.Ok("BLIND DISCARD");
            await At(rig, at);
            await At(rig, at + S);
            Assert.Equal(("it_b", discard ? card : RedRef, "it_c"), (Lane(rig).ItemId, Lane(rig).Source, Lane(rig).NextItemId));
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
}
