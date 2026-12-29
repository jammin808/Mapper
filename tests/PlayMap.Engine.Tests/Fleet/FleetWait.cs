using System.Globalization;
using PlayMap.Engine.Tests.Host;
using PlayMap.Net.Fleet;

namespace PlayMap.Engine.Tests.Fleet;

/// <summary>How a wait ended: whether what it waited for came true, how far it moved the clocks, and what the monitor said of the peer
/// each time a subscription to it had ended and waited to dial again (empty when none did).</summary>
internal readonly record struct Waited(bool Held, TimeSpan Moved, string Met);

/// <summary>Waits on what a node's fleet monitor holds of a peer while the fleet runs on clocks the test moves by hand. A monitor whose
/// subscription to a peer ended without a record (refused, cut, or made to another machine under the peer's id) dials again only once
/// its backoff (0.5 s doubling to 8 s, spread by up to a fifth) has run out on its fleet clock, and until then takes no newer hello of
/// that peer, and a dial to a machine that never answers ends only once its connect deadline (5 s) has run out on that clock: a wait
/// that never moved it would wait for good on either. A dial from one of the test's nodes to another at the port it serves is a different
/// thing: nothing excuses its silence, so no clock moves while one is under way, and one that is lost fails the wait and is named.</summary>
internal static class FleetWait
{
    /// <summary>How far a look moves the clocks unless the caller says: at 50 ms a look (20 ms apart), the monitor's longest wait passes
    /// within 192 looks.</summary>
    public static readonly TimeSpan RedialStep = TimeSpan.FromMilliseconds(50);

    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(20);

    /// <summary>The patience of a wait, in looks (10 s of <see cref="LookEvery"/>). A look needs the timer and the thread pool as a
    /// subscription does, so a host whose pool runs nothing for seconds spends none of it, and a subscription that stands while the host
    /// runs spends all of it.</summary>
    private const int Looks = 500;

    /// <summary>Looks every 20 ms, <paramref name="looks"/> times, until <paramref name="holds"/> is true. No look moves a clock while one
    /// of <paramref name="nodes"/> dials another at the port it serves (<see cref="Between"/>). Otherwise each look that finds it false
    /// while <paramref name="a"/>'s monitor waits to dial any machine again (<see cref="FleetMonitor.Redialling"/>, so the wait's timer
    /// stands) moves each of <paramref name="clocks"/> a <paramref name="step"/> (<see cref="RedialStep"/> unless given); while it has a
    /// dial under way (<see cref="FleetMonitor.Dialling"/>: to a machine that is none of the nodes), only each step's worth of such looks
    /// does, the pace of a show's clock, so that dial has all of its deadline. A clock other nodes share moves for them too (the age of
    /// every record one holds).</summary>
    public static async Task<Waited> UntilAsync(Func<bool> holds, HostRig a, HostRig b, IReadOnlyList<HostRig> nodes, IReadOnlyList<ManualTime> clocks,
        TimeSpan? step = null, int looks = Looks)
    {
        var monitor = a.Engine.Services.FleetPeers as FleetMonitor;
        var by = step ?? RedialStep;
        var moved = TimeSpan.Zero;
        var dialled = TimeSpan.Zero;
        var met = new List<string>();
        for (var look = 0; !holds(); look++)
        {
            if (look >= looks)
                return new Waited(false, moved, string.Join("; ", met));
            var waiting = monitor?.Redialling > 0;
            if (waiting && monitor!.WordsOf(b.Id) is { Length: > 0 } words && !met.Contains(words))
                met.Add(words);
            if (Between(nodes).Count == 0)
            {
                if (monitor?.Dialling.Count > 0)
                    dialled += LookEvery;
                if (waiting || dialled >= by)
                {
                    dialled = TimeSpan.Zero;
                    foreach (var clock in clocks)
                        clock.Advance(by);
                    moved += by;
                }
            }
            await Task.Delay(LookEvery);
        }
        return new Waited(true, moved, string.Join("; ", met));
    }

    /// <summary>The dials under way from one of the nodes to another at the web port it serves, in words.</summary>
    public static IReadOnlyList<string> Between(IReadOnlyList<HostRig> nodes) =>
    [
        .. from x in nodes
           from dial in (x.Engine.Services.FleetPeers as FleetMonitor)?.Dialling ?? []
           from y in nodes
           where y != x && y.Id == dial.NodeId && y.Network.HttpPort == dial.Port
           select string.Create(CultureInfo.InvariantCulture, $"{x.Id} dials {y.Id} at {dial.Host}:{dial.Port}"),
    ];

    /// <summary>What a node's hello and fleet monitor hold of a peer, for a wait that fails, and the dials still under way between the
    /// nodes that meet.</summary>
    public static string Knows(HostRig a, HostRig b, params HostRig[] others)
    {
        var between = Between([a, b, .. others]);
        var peer = a.Network.Hello!.Peers.Find(b.Id);
        var table = peer is null
            ? $"its hello has no {b.Id}"
            : string.Create(CultureInfo.InvariantCulture, $"its hello has {b.Id} at {peer.Address}:{peer.Hello.Port("http")} ({peer.Liveness})");
        var monitor = a.Engine.Services.FleetPeers as FleetMonitor;
        return string.Create(CultureInfo.InvariantCulture,
            $"{table}, and {b.Id} serves {b.Network.HttpPort}; its monitor keeps {monitor?.Count} machines, {monitor?.Subscriptions} subscribed or waiting to dial again ({monitor?.Redialling} waiting); its subscription to {b.Id}: {monitor?.StandsOf(b.Id)}, and what it last said of it: {(monitor?.WordsOf(b.Id) is { Length: > 0 } words ? words : "nothing")}; {b.Id} feeds {b.Engine.Services.HealthHub?.Watchers} watchers; under way between them: {(between.Count == 0 ? "no dial" : string.Join(", ", between))}");
    }
}
