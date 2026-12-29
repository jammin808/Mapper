using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using PlayMap.Core.Bus;
using PlayMap.Core.Fleet;
using PlayMap.Core.Time;
using PlayMap.Net.Bus;
using PlayMap.Net.Fleet;
using PlayMap.Net.Tls;

namespace PlayMap.Net.Tests.Fleet;

/// <summary>A peer's health dial: a dial the peer fails before the monitor stops ends with words that say so; one the peer fails as
/// the monitor's stop is taken ends as the stop, never as a fault of the feed. And its silence: a peer that upgrades and then sends no
/// record is dropped once it has said nothing for a link's drop time on the feed's clock, and dialled again; what is no record is
/// silence too, and the time this node's reader or the whole machine stood still is not the peer's silence. Whatever ends a
/// subscription, the monitor dials again.</summary>
public sealed class HealthFeedsTests
{
    private const string PeerId = "0badc0de";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>The silence after which every link of the node is dropped and dialled again (Show Bus §14 <c>link.drop.ms</c>).</summary>
    private static readonly TimeSpan Drop = TimeSpan.FromMilliseconds(PeerLink.DropMs);
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(1);

    [Fact]
    public async Task ADialThePeerFailsAsTheStopIsTakenEndsAsTheStop()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var client = new HealthFeedClient(new PinStore(), TimeProvider.System);
        var dial = new FleetDial(PeerId, "FOH-B", "127.0.0.1", port, null);

        // Before the stop: the peer takes the dial's upgrade and resets it, and the feed's end says so.
        using (var running = new CancellationTokenSource())
        {
            var run = client.RunAsync(dial, _ => { }, _ => { }, running.Token);
            using var peer = await TakeUpgradeAsync(listener);
            Reset(peer);
            var end = await run.WaitAsync(Patience);
            Assert.StartsWith($"FOH-B's health at 127.0.0.1:{port} did not answer: ", end.Words, StringComparison.Ordinal);
            Assert.False(end.Heard || end.Refused);
        }

        // As the stop is taken: the peer resets the dial in a callback on the stop registered after the dial linked its own token to
        // it, so it runs first when the stop is taken (a token's callbacks run newest first), and the dial ends before the stop reaches
        // its own token: the order in which a dial refused late (on Windows about 2 s for a peer that went away) can meet a stop taken
        // with CancelAsync, whose callbacks run after it returns.
        using var stop = new CancellationTokenSource();
        var late = client.RunAsync(dial, _ => { }, _ => { }, stop.Token);
        using var held = await TakeUpgradeAsync(listener);
        using var ended = new ManualResetEventSlim();
        _ = late.ContinueWith(_ => ended.Set(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        var failedAfterTheStop = false;
        var endedBeforeTheDialsCancel = false;
        using (stop.Token.Register(() =>
        {
            failedAfterTheStop = stop.IsCancellationRequested;
            Reset(held);
            endedBeforeTheDialsCancel = ended.Wait(Patience);
        }))
        {
            await stop.CancelAsync();
        }

        Assert.True(failedAfterTheStop && endedBeforeTheDialsCancel,
            $"the peer failed the dial after the stop: {failedAfterTheStop}, and the dial ended before the stop reached its token: {endedBeforeTheDialsCancel}");
        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => late);
        Assert.Equal(stop.Token, thrown.CancellationToken);
    }

    [Fact]
    public async Task ASubscriptionThatHearsNoRecordForTheDropTimeEndsHoweverLongItStoodBefore()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var time = new ManualTime();
        var client = new HealthFeedClient(new PinStore(), time);
        var dial = new FleetDial(PeerId, "FOH-B", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, null);

        // The peer upgrades and never says a word: the subscription stands to the last moment of the drop time, and ends at it.
        var connected = Signal();
        var silent = client.RunAsync(dial, _ => { }, _ => connected.TrySetResult(), CancellationToken.None);
        using (await UpgradeAsync(listener))
        {
            await connected.Task.WaitAsync(Patience);
            await CountedAsync(time);
            time.Advance(Drop - Moment);
            Assert.False(silent.IsCompleted);
            time.Advance(Moment);
            var end = await silent.WaitAsync(Patience);
            Assert.Equal("FOH-B sent no health record for 12 s: its feed is dropped", end.Words);
            Assert.False(end.Heard || end.Refused);
        }

        // A record starts the silence again: only a whole drop time after the last one ends the subscription.
        var records = Signal();
        var spoke = client.RunAsync(dial, _ => records.TrySetResult(), _ => { }, CancellationToken.None);
        using (var peer = await UpgradeAsync(listener))
        {
            for (var i = 0; i < 3; i++)
            {
                records = Signal();
                await SayAsync(peer);
                await records.Task.WaitAsync(Patience);
                await CountedAsync(time);
                time.Advance(Drop - Moment);
                Assert.False(spoke.IsCompleted);
            }
            time.Advance(Moment);
            var end = await spoke.WaitAsync(Patience);
            Assert.Equal("FOH-B sent no health record for 12 s: its feed is dropped", end.Words);
            Assert.True(end.Heard && !end.Refused);
        }
    }

    [Fact]
    public async Task WhatIsNoRecordDoesNotKeepASubscriptionUp()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var time = new ManualTime();
        var client = new HealthFeedClient(new PinStore(), time);
        var dial = new FleetDial(PeerId, "FOH-B", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, null);

        // The peer says a word that is no record ten times a second, and a record never: each word is on its way before the clock's step.
        var heard = 0;
        var connected = Signal();
        var run = client.RunAsync(dial, _ => Interlocked.Increment(ref heard), _ => connected.TrySetResult(), CancellationToken.None);
        using var peer = await UpgradeAsync(listener);
        await connected.Task.WaitAsync(Patience);
        await CountedAsync(time);
        var step = TimeSpan.FromMilliseconds(100);
        var said = TimeSpan.Zero;
        while (said < Drop)
        {
            Assert.False(run.IsCompleted, string.Create(CultureInfo.InvariantCulture, $"ended after {said.TotalSeconds:0.0} s"));
            await peer.SendAsync("{\"no\":\"record\"}"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
            await Task.Delay(5);   // the reader takes the word in before the clock moves on
            time.Advance(step);
            said += step;
        }
        var end = await run.WaitAsync(Patience);
        Assert.Equal("FOH-B sent no health record for 12 s: its feed is dropped", end.Words);
        Assert.False(end.Heard || end.Refused);
        Assert.Equal(0, heard);
    }

    [Fact]
    public async Task ASubscriptionWhoseReaderStoodStillReadsWhatThePeerSentMeanwhile()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var time = new ManualTime();
        var client = new HealthFeedClient(new PinStore(), time);
        var dial = new FleetDial(PeerId, "FOH-B", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, null);

        // The first record's reader is held while the peer goes on saying one a second, past the drop time.
        var records = 0;
        var held = Signal();
        var all = Signal();
        using var go = new ManualResetEventSlim();
        var run = Task.Run(() => client.RunAsync(dial, _ =>
        {
            var n = Interlocked.Increment(ref records);
            if (n == 1)
            {
                held.TrySetResult();
                go.Wait(Patience);
            }
            if (n == 14)
                all.TrySetResult();
        }, _ => { }, CancellationToken.None));
        using var peer = await UpgradeAsync(listener);
        await SayAsync(peer);
        await held.Task.WaitAsync(Patience);
        for (var i = 1; i < 14; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await SayAsync(peer);
        }
        go.Set();
        Assert.Same(all.Task, await Task.WhenAny(all.Task, run).WaitAsync(Patience));

        // The subscription stands, and its silence is counted from the last record read.
        await CountedAsync(time);
        time.Advance(Drop - Moment);
        Assert.False(run.IsCompleted);
        time.Advance(Moment);
        var end = await run.WaitAsync(Patience);
        Assert.Equal("FOH-B sent no health record for 12 s: its feed is dropped", end.Words);
        Assert.Equal(14, records);
    }

    [Fact]
    public async Task ASubscriptionOutlivesAPauseOfThisMachineLongerThanTheDropTime()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var time = new ManualTime();
        var client = new HealthFeedClient(new PinStore(), time);
        var dial = new FleetDial(PeerId, "FOH-B", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, null);

        var records = Signal();
        var run = client.RunAsync(dial, _ => records.TrySetResult(), _ => { }, CancellationToken.None);
        using var peer = await UpgradeAsync(listener);
        await SayAsync(peer);
        await records.Task.WaitAsync(Patience);
        await CountedAsync(time);

        // This machine stood still past the drop time: its timers come late, before the reader has looked at its socket again.
        time.Pause(TimeSpan.FromSeconds(14));
        records = Signal();
        await SayAsync(peer);
        Assert.Same(records.Task, await Task.WhenAny(records.Task, run).WaitAsync(Patience));

        // A peer that went away meanwhile is still dropped, once this machine has waited for it while it ran.
        await CountedAsync(time);
        time.Pause(TimeSpan.FromSeconds(14));
        Assert.False(run.IsCompleted);
        time.Advance(Drop);
        var end = await run.WaitAsync(Patience);
        Assert.Equal("FOH-B sent no health record for 12 s: its feed is dropped", end.Words);
        Assert.True(end.Heard && !end.Refused);
    }

    [Fact]
    public async Task ASilentPeerIsDroppedAtTheDropTimeThoughEveryTimerComesEarly()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var time = new ManualTime { Early = TimeSpan.FromMilliseconds(15) };
        var client = new HealthFeedClient(new PinStore(), time);
        var connected = Signal();
        var run = client.RunAsync(new FleetDial(PeerId, "FOH-B", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, null), _ => { },
            _ => connected.TrySetResult(), CancellationToken.None);
        using var peer = await UpgradeAsync(listener);
        await connected.Task.WaitAsync(Patience);
        await CountedAsync(time);
        time.Advance(Drop - Moment);
        Assert.False(run.IsCompleted);
        time.Advance(Moment);
        Assert.Equal("FOH-B sent no health record for 12 s: its feed is dropped", (await run.WaitAsync(Patience)).Words);
    }

    [Fact]
    public async Task TextNoRecordCanHoldIsSilenceAndTheNextRecordIsRead()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new HealthFeedClient(new PinStore(), new ManualTime());
        var names = new List<string>();
        var heard = Signal();
        using var stop = new CancellationTokenSource();
        var run = client.RunAsync(new FleetDial(PeerId, "FOH-B", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, null), r =>
        {
            names.Add(r.Facts.Name);
            heard.TrySetResult();
        }, _ => { }, stop.Token);
        using var peer = await UpgradeAsync(listener);
        // Half a surrogate pair is JSON that no string can hold.
        foreach (var json in new[] { $$"""{"node":"{{PeerId}}","name":"\ud800"}""", """{"node":"\udc00","name":"FOH-B"}""" })
            await peer.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);
        await SayAsync(peer);
        Assert.Same(heard.Task, await Task.WhenAny(heard.Task, run).WaitAsync(Patience));
        Assert.Equal(["FOH-B"], names);
        await stop.CancelAsync();
        await run.WaitAsync(Patience);
    }

    [Fact]
    public async Task ASubscriptionThatFaultsIsSaidAndDialledAgain()
    {
        var time = new ManualTime();
        var table = new PeerTable(new ManualClock());
        var feeds = new FaultsFirst();
        await using var monitor = new FleetMonitor(new FleetMonitorOptions { SelfId = "5e1f0000", Table = () => table, Feeds = feeds, Time = time });
        monitor.Start();
        table.Hear(new ShowBusHello(ShowBusConstants.KindPlayMap, 1, 1, PeerId, "FOH-B", "show-pc", new Dictionary<string, int> { ["http"] = 9940 },
            ShowBusHello.PlayMapCaps, 0, null, null), "127.0.0.1");
        for (var looks = 0; monitor.Redialling == 0; looks++)
        {
            Assert.True(looks < 1500, $"it does not wait to dial again: {monitor.StandsOf(PeerId)}");
            await Task.Delay(20);
        }
        Assert.Equal("FOH-B's health feed faulted: broken by the test", monitor.WordsOf(PeerId));
        Assert.False(feeds.Again.IsCompleted);
        time.Advance(FleetMonitor.Backoff(PeerId, 1));
        await feeds.Again.WaitAsync(Patience);
    }

    /// <summary>A transport whose first subscription throws what no transport should; the next one stands.</summary>
    private sealed class FaultsFirst : IHealthFeeds
    {
        private readonly TaskCompletionSource _again = Signal();
        private int _dials;

        public Task Again => _again.Task;

        public async Task<FeedEnd> RunAsync(FleetDial dial, Action<HealthRecord> onRecord, Action<string> onPin, CancellationToken ct)
        {
            if (Interlocked.Increment(ref _dials) == 1)
                throw new InvalidOperationException("broken by the test");
            _again.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new FeedEnd("", false, false);
        }
    }

    [Fact]
    public async Task ALivePeerWhoseFirstSubscriptionWentSilentIsHeardOnItsNext()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var time = new ManualTime();
        var table = new PeerTable(new ManualClock());
        await using var monitor = new FleetMonitor(new FleetMonitorOptions
        {
            SelfId = "5e1f0000",
            Table = () => table,
            Feeds = new HealthFeedClient(new PinStore(), time),
            Time = time,
        });
        monitor.Start();
        table.Hear(new ShowBusHello(ShowBusConstants.KindPlayMap, 1, 1, PeerId, "FOH-B", "show-pc",
            new Dictionary<string, int> { ["http"] = ((IPEndPoint)listener.LocalEndpoint).Port }, ShowBusHello.PlayMapCaps, 0, null, null), "127.0.0.1");

        using var silent = await UpgradeAsync(listener);
        Assert.Empty(monitor.Peers());

        // The peer's hello goes on and its web port answers, but this subscription carries nothing. The fleet's clock alone brings the
        // next one: the drop time, then the wait before a dial.
        var next = UpgradeAsync(listener);
        var moved = TimeSpan.Zero;
        for (var looks = 0; !next.IsCompleted && looks < 500; looks++)
        {
            time.Advance(TimeSpan.FromMilliseconds(250));
            moved += TimeSpan.FromMilliseconds(250);
            await Task.Delay(20);
        }
        Assert.True(next.IsCompleted, string.Create(CultureInfo.InvariantCulture,
            $"never dialled again in {moved.TotalSeconds:0} s of the fleet's clock: {monitor.Subscriptions} subscribed, {monitor.Redialling} waiting to dial"));
        using var speaking = await next;
        await SayAsync(speaking);
        var looked = 0;
        while (monitor.Peers().Count == 0 && looked++ < 500)
            await Task.Delay(20);
        Assert.Equal(PeerId, Assert.Single(monitor.Peers()).Health!.Facts.Node);
    }

    /// <summary>Waits until the silence of a subscription known to be connected is counted on the clock the feed was given: the one timer
    /// that stands on it (none does while a record is handed on). Before the connect the one timer may be the dial's own deadline.</summary>
    private static async Task CountedAsync(ManualTime time)
    {
        for (var looks = 0; time.Waiting != 1; looks++)
        {
            Assert.True(looks < 1500, $"{time.Waiting} timers stand on the feed's clock: its silence is not counted on it");
            await Task.Delay(20);
        }
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The next dial taken and upgraded: the peer's end of the socket, nothing said on it yet.</summary>
    private static async Task<WebSocket> UpgradeAsync(TcpListener listener)
    {
        var (socket, request) = await TakeRequestAsync(listener);
        var key = request.Split("\r\n").Single(l => l.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase)).Split(':', 2)[1].Trim();
#pragma warning disable CA5350 // the handshake's own hash (RFC 6455 §4.2.2), no secret
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
#pragma warning restore CA5350
        var stream = new NetworkStream(socket, ownsSocket: true);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n"));
        return WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.Zero });
    }

    /// <summary>The peer says one health record of its own.</summary>
    private static async Task SayAsync(WebSocket peer)
    {
        var json = HealthJson.Write(HealthRecord.Of(new HealthFacts { Node = PeerId, Name = "FOH-B" }));
        await peer.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    /// <summary>The next dial's connection, once its upgrade request is in (the dial has linked its token by then).</summary>
    private static async Task<Socket> TakeUpgradeAsync(TcpListener listener) => (await TakeRequestAsync(listener)).Socket;

    private static async Task<(Socket Socket, string Request)> TakeRequestAsync(TcpListener listener)
    {
        using var patience = new CancellationTokenSource(Patience);
        var socket = await listener.AcceptSocketAsync(patience.Token);
        try
        {
            var buffer = new byte[4096];
            var request = new StringBuilder();
            while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                var n = await socket.ReceiveAsync(buffer, SocketFlags.None, patience.Token);
                Assert.True(n > 0, "the dial closed before its upgrade request was in: " + request);
                request.Append(Encoding.ASCII.GetString(buffer, 0, n));
            }
            Assert.StartsWith("GET /health HTTP/1.1", request.ToString(), StringComparison.Ordinal);
            return (socket, request.ToString());
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>The peer goes: the connection is reset, not closed in order.</summary>
    private static void Reset(Socket socket)
    {
        socket.LingerState = new LingerOption(true, 0);
        socket.Close();
    }
}
