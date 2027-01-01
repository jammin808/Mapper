using System.Collections.Immutable;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Engine.Playback;

namespace PlayMap.Engine.Tests.Show;

/// <summary>The volume of the item on the air is the live list's: an edit of it is published at once and moves nothing else of the lane,
/// a draft's is not heard before it lands, and an item that left the list keeps the one it had.</summary>
public sealed class ListVolumeTests
{
    private const long S = 1_000_000_000;

    private static PlaylistPlayback Lane(ShowRig rig) => rig.Engine.Playback.Lane("pl_show")!;

    /// <summary>The volume every reader of the published snapshot has.</summary>
    private static double Heard(ShowRig rig) => rig.Engine.Snapshot.Playback.Playlists["pl_show"].Volume;

    private static async Task At(ShowRig rig, long leaderNs)
    {
        rig.Clock.NowNs = leaderNs;
        await rig.Ticked();
    }

    [Fact]
    public async Task AnEditAndItsUndoArePublishedAtOnceAndMoveNothingElse()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(4_000);
        await rig.Ticked();
        var before = rig.Engine.Playback.Snapshot.Playlists["pl_show"];
        var published = new List<PlaybackSnapshot>();
        rig.Engine.Playback.Changed += published.Add;
        var anchors = 0;
        rig.Engine.AnchorPublished += (_, _) => anchors++;

        await rig.Ok("SET it_a volume 0.5");
        Assert.Equal(0.5, Heard(rig));
        Assert.Equal(before with { Volume = 0.5, Item = Lane(rig).Item }, Lane(rig));
        await rig.Ok("UNDO");
        Assert.Equal(1, Heard(rig));
        Assert.Equal(before, Lane(rig));
        await rig.Ok("REDO");
        Assert.Equal(0.5, Heard(rig));
        // One publish for each step that is heard.
        Assert.Equal([0.5, 1, 0.5], published.Select(p => p.Playlists["pl_show"].Volume));

        // The next item's, and what nobody hears, wake nobody.
        await rig.Ok("SET it_b volume 0.25");
        await rig.Ok("SET it_a label \"Opening\"");
        Assert.Equal((3, 0), (published.Count, anchors));
        Assert.Equal(before.Clip, Lane(rig).Clip);

        await At(rig, Lane(rig).SwitchAtLeaderNs);
        Assert.Equal(("it_b", 0.25), (Lane(rig).ItemId, Heard(rig)));
    }

    /// <summary>A held item's volume follows too: it is at the list's from the first block it plays again.</summary>
    [Fact]
    public async Task AHeldItemsVolumeFollows()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(1_000);
        await rig.Ok("VIDEO PAUSE ON pl_show");
        var held = Lane(rig).Clip;
        await rig.Ok("SET it_a volume 0.5");
        Assert.Equal((0.5, held), (Heard(rig), Lane(rig).Clip));
    }

    [Theory]
    [InlineData("BLIND COMMIT")]
    [InlineData("BLIND COMMIT NEXT pl_show")]
    public async Task ADraftsVolumeIsHeardWhenItLands(string commit)
    {
        // An item that follows itself is on the air before the commit's step and after it.
        var p = ShowRig.OneScreen();
        var list = p.Playlists[0];
        await using var rig = new ShowRig(p with { Playlists = [list with { Items = [list.Items[0]], Loop = true }] });
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(4_000);
        await rig.Ok("BLIND ON");
        await rig.Ok("SET it_a volume 0.5");
        // A live edit of the list beside the draft has the lane look at it again.
        await rig.Ok("SET pl_show name \"Evening\"", ShowRig.Companion);
        await rig.Ticked();
        Assert.Equal(("Evening", 1), (rig.Engine.Store.Project.Playlists[0].Name, Heard(rig)));

        // The draft's list is not the live one any more: its version is the one to land.
        await rig.Ok(commit + " FORCE");
        await rig.Ticked();
        Assert.Equal(1, Heard(rig));

        var lands = commit == "BLIND COMMIT" ? rig.Now + S : Lane(rig).SwitchAtLeaderNs;
        await At(rig, lands);
        Assert.True(await ShowRig.Eventually(() => rig.Engine.Store.Project.Playlists[0].Items[0].Volume == 0.5), "the commit did not land");
        Assert.Equal(("it_a", 0.5), (Lane(rig).ItemId, Heard(rig)));
    }

    [Fact]
    public async Task AnItemThatLeftTheListKeepsItsVolumeAndOnePutBackHasTheLists()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        await rig.Ok("SET it_a volume 0.5");
        await rig.Ok("PLAYLIST REMOVE pl_show it_a");
        await rig.Ok("SET it_b volume 0.25");
        Assert.Equal(("it_a", 0.5), (Lane(rig).ItemId, Heard(rig)));
        await rig.Ok("UNDO");
        await rig.Ok("UNDO");
        Assert.Equal(("it_a", 0.5), (Lane(rig).ItemId, Heard(rig)));
        await rig.Ok("UNDO");
        Assert.Equal(1, Heard(rig));
    }

    /// <summary>A chase decides what plays and when; how loud it is stays the list's, for the item on the air and for the next.</summary>
    [Fact]
    public async Task AChasedListsVolumesFollowAndItsTransportDoesNot()
    {
        await using var rig = new ShowRig();
        await rig.Ok("PLAYLIST GO pl_show");
        var before = Lane(rig);
        rig.Engine.Playback.Guard(rig.Engine.Store.Project.FindPlaylist("pl_show")!, "chased", rig.Now);
        await rig.Ok("SET it_a volume 0.5");
        Assert.Equal(0.5, Heard(rig));
        Assert.Equal(before with { Volume = 0.5 }, Lane(rig));
        var published = rig.Engine.Playback.Snapshot;
        await rig.Ok("SET it_b volume 0.25");
        Assert.Same(published, rig.Engine.Playback.Snapshot);
        await At(rig, before.SwitchAtLeaderNs);
        Assert.Equal(("it_b", 0.25), (Lane(rig).ItemId, Heard(rig)));
    }

    /// <summary>A lane that follows another node's item, found by its place, is at the volume this node's list gives the one it plays.</summary>
    [Fact]
    public void ALaneTakenFromAnotherNodeIsAtThisListsVolume()
    {
        var p = ShowRig.OneScreen();
        Project With(double volume) => p with { Playlists = p.Playlists.Update("pl_show", l => l with { Items = l.Items.Update("it_b", i => i with { Volume = volume }) }) };
        var lanes = new PlaybackLanes(_ => 0);
        var (first, louder) = (With(1), With(2));
        lanes.Reconcile(first);
        lanes.Follow(first, 0);
        var theirs = new ClipTransport("their_b", TransportState.Playing, new TimelineAnchor(0, 0, 1, true), 0, 10 * S, false, 7);
        Assert.True(lanes.Adopt(first.Playlists[0], lanes.PlaceOf(first.Playlists[0], "their_b", 1, out var byPlace), theirs, S).Ok);
        Assert.True(byPlace);
        lanes.Follow(louder, 2 * S);
        var lane = lanes.Lane("pl_show")!;
        Assert.Equal(("it_b", 2.0, theirs), (lane.ItemId, lane.Volume, lane.Clip));
        Assert.Equal(2, lanes.Snapshot.Playlists["pl_show"].Volume);
    }

    /// <summary>A mix a GO began keeps its two sides: the one going out takes its own edit, the one coming in its own.</summary>
    [Fact]
    public async Task EachSideOfAMixHasItsOwnVolume()
    {
        await using var rig = new ShowRig();
        await rig.Ok("SET it_c transition \"fade\"");
        await rig.Ok("SET it_c transitionNs 5000000000");
        await rig.Ok("PLAYLIST GO pl_show");
        rig.Advance(2_000);
        await rig.Ok("PLAYLIST GO pl_show it_c");
        rig.Advance(1_000);
        var mixing = Lane(rig);
        Assert.Equal(("it_a", "it_c"), (mixing.ItemId, mixing.NextItemId));
        await rig.Ok("SET it_a volume 0.5");
        await rig.Ok("SET it_c volume 0.25");
        Assert.Equal(mixing with { Volume = 0.5, Item = Lane(rig).Item, NextItem = Lane(rig).NextItem }, Lane(rig));
        await At(rig, mixing.SwitchAtLeaderNs);
        Assert.Equal(("it_c", 0.25), (Lane(rig).ItemId, Heard(rig)));
    }
}
