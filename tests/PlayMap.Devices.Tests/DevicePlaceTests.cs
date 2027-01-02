using PlayMap.Core.Time;
using PlayMap.Devices.Commands;
using PlayMap.Devices.Drivers;
using PlayMap.Devices.Manager;
using PlayMap.Devices.Model;

namespace PlayMap.Devices.Tests;

/// <summary>A place at a projector's door (<see cref="DevicePlace"/>): the order, and whom an edit sends where.</summary>
public sealed class DevicePlaceTests
{
    private const string Id = "dv00000001";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static ProjectorLink Link(string host = "10.0.0.1") => TestSupport.Link(ProjectorProtocol.PjLink, 1, pollMs: 1000) with { Id = Id, Host = host };

    private static DeviceManager Manager(params ProjectorLink[] links)
    {
        var m = new DeviceManager(new FakeFactory(_ => new FakeDriver()), new ManualClock(), DeviceLog.None);
        m.SetLinks(links);
        return m;
    }

    private static Task<bool> Enter(DevicePlace place) => place.EnterAsync(CancellationToken.None).WaitAsync(Limit);

    private static async Task<string> HostOf(DevicePlace place)
    {
        var host = "";
        await place.RunAsync((d, _) =>
        {
            host = d.Link.Host;
            return Task.FromResult(CommandResult.Observed("host", "read"));
        }, CancellationToken.None).WaitAsync(Limit);
        return host;
    }

    /// <summary>Between being let in and knowing it, an edit made the device another projector: a command given for the one before is not sent, and
    /// one that follows the device goes to the one it is now.</summary>
    [Fact]
    public async Task APlaceLetInButNotBegunIsNotHeldToTheProjectorBefore()
    {
        await using var m = Manager(Link());
        using (var given = m.Stand(Id))
        {
            m.SetLinks([Link("10.0.0.2")]);
            Assert.False(await Enter(given));
            Assert.Equal("not sent: the device was set to another projector while this waited for the one before", given.Refusal);
        }
        using var follows = m.Stand(Id, follows: true);
        m.SetLinks([Link("10.0.0.3")]);
        Assert.True(await Enter(follows));
        m.SetLinks([Link("10.0.0.4")]);
        Assert.Equal("10.0.0.3", await HostOf(follows));
    }

    /// <summary>What follows the device keeps its place before what came later, whichever door it came to, and waits for the one of its kind that is
    /// under way at the door before.</summary>
    [Fact]
    public async Task WhatFollowsTheDeviceKeepsItsOrderAtTheNextDoor()
    {
        await using var m = Manager(Link());
        var first = m.Stand(Id, follows: true);
        Assert.True(await Enter(first));
        using var second = m.Stand(Id, follows: true);
        m.SetLinks([Link("10.0.0.2")]);
        using var later = m.Stand(Id);
        var (secondIn, laterIn) = (second.EnterAsync(CancellationToken.None), later.EnterAsync(CancellationToken.None));
        Assert.False(secondIn.IsCompleted || laterIn.IsCompleted);
        first.Dispose();
        Assert.True(await secondIn.WaitAsync(Limit));
        Assert.Equal("10.0.0.2", await HostOf(second));
        Assert.False(laterIn.IsCompleted);
        second.Dispose();
        Assert.True(await laterIn.WaitAsync(Limit));
    }

    /// <summary>Taken out of the show, what follows the device waits for its turn and no longer; back by then it goes.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatFollowsADeviceTakenOutWaitsOnlyForItsTurn(bool back)
    {
        await using var m = Manager(Link());
        var first = m.Stand(Id);
        Assert.True(await Enter(first));
        using var second = m.Stand(Id, follows: true);
        m.SetLinks([]);
        using var third = m.Stand(Id, follows: true);
        var (secondIn, thirdIn) = (second.EnterAsync(CancellationToken.None), third.EnterAsync(CancellationToken.None));
        Assert.False(secondIn.IsCompleted || thirdIn.IsCompleted);
        if (back)
            m.SetLinks([Link()]);
        Assert.False(secondIn.IsCompleted);
        first.Dispose();
        Assert.Equal(back, await secondIn.WaitAsync(Limit));
        second.Dispose();
        Assert.Equal(back, await thirdIn.WaitAsync(Limit));
        if (!back)
            Assert.Equal($"No projector link '{Id}'.", second.Refusal);
    }

    /// <summary>Sent away with the device that was taken out, a place may be left only once the device is back: it takes nothing of it along, and
    /// the door the device has now lets one in at a time.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlaceSentAwayAndLeftLateTakesNothingOfTheDeviceThatIsBack(bool follows)
    {
        await using var m = Manager(Link());
        var first = m.Stand(Id);
        Assert.True(await Enter(first));
        var late = m.Stand(Id, follows);
        m.SetLinks([]);
        first.Dispose();
        Assert.False(await Enter(late));
        m.SetLinks([Link()]);
        using var inside = m.Stand(Id);
        Assert.True(await Enter(inside));
        late.Dispose();
        Assert.NotNull(m.State(Id));
        m.SetLinks([Link() with { Name = "Box two" }]);
        using var next = m.Stand(Id);
        var nextIn = next.EnterAsync(CancellationToken.None);
        Assert.False(nextIn.IsCompleted, "two at one projector");
        inside.Dispose();
        Assert.True(await nextIn.WaitAsync(Limit));
    }

    /// <summary>A place given up before its turn holds nobody up, nor does one given up twice, and a door nobody is at is forgotten.</summary>
    [Fact]
    public async Task APlaceGivenUpHoldsNobodyUp()
    {
        await using var m = Manager(Link());
        var first = m.Stand(Id);
        var second = m.Stand(Id);
        using var third = m.Stand(Id);
        second.Dispose();
        second.Dispose();
        Assert.False(await Enter(second));
        first.Dispose();
        first.Dispose();
        Assert.True(await Enter(third));
    }

    /// <summary>The close waits for whoever holds a place, so a row that is written before the place is left is written before the close ends.</summary>
    [Fact]
    public async Task TheCloseWaitsForWhoeverHoldsAPlace()
    {
        var m = Manager(Link());
        var place = m.Stand(Id);
        Assert.True(await Enter(place));
        var closes = m.DisposeAsync().AsTask();
        await Task.Delay(50);
        Assert.False(closes.IsCompleted);
        place.Dispose();
        await closes.WaitAsync(Limit);
    }
}
