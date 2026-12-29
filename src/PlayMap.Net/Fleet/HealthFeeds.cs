using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Bus;
using PlayMap.Core.Fleet;
using PlayMap.Net.Tls;

namespace PlayMap.Net.Fleet;

/// <summary>Where a peer's health is read: its id and name, the address its hello came from, its web port, and the certificate its
/// hello names (null when it serves no TLS).</summary>
public sealed record FleetDial(string NodeId, string Name, string Host, int Port, string? Fingerprint)
{
    public bool Tls => Fingerprint is { Length: > 0 };
}

/// <summary>How a subscription to a peer's health ended: its words, whether a record arrived, whether the peer's certificate was
/// refused (a changed or foreign certificate: no record is read until the operator accepts it).</summary>
public sealed record FeedEnd(string Words, bool Heard, bool Refused);

/// <summary>The fleet monitor's transport: one subscription to a peer's health until it ends (a fake in tests).</summary>
public interface IHealthFeeds
{
    /// <summary>Runs one subscription until the peer closes, goes, falls silent, sends what is not its own record, or
    /// <paramref name="ct"/> stops it. <paramref name="onPin"/> hears the pin's verdict ("pinned", "first use", "plain", "refused") once
    /// it is known. A dial that ends once <paramref name="ct"/> is cancelled ends as that cancel, whatever it met.</summary>
    Task<FeedEnd> RunAsync(FleetDial dial, Action<HealthRecord> onRecord, Action<string> onPin, CancellationToken ct);
}

/// <summary>A peer's <c>/health</c> as a WebSocket: <c>wss://</c> with the certificate checked against the pin (and the hello's
/// fingerprint) when the hello offers TLS, <c>ws://</c> when it offers none. The pin is set on the first record that is the peer's
/// own (its node id is the hello's), as the first link that authenticated sets the node's other pins; a certificate that changed
/// after is refused, and says so, until the operator removes the old pin from the fleet's pin file (read again on every dial).
/// A subscription never outlives its records: a peer sends one a second, and one that has sent none for <see cref="DropAfter"/>
/// (a machine that lost its power, a node that answers and says nothing) is dropped, so its reader can dial again. Only a time this
/// node was there to hear one counts (<see cref="RecordSilence"/>).
/// Pins live in their own file (fingerprints are public).</summary>
public sealed class HealthFeedClient(Func<PinStore> pins, TimeProvider time, ILogger? log = null) : IHealthFeeds
{
    private readonly ILogger _log = log ?? NullLogger.Instance;

    /// <summary>Pins kept in one store for the client's life (a test, or a node with no pin file).</summary>
    public HealthFeedClient(PinStore pins, TimeProvider time, ILogger? log = null)
        : this(() => pins, time, log)
    {
    }

    /// <summary>The words for a certificate refused: changed since it was pinned, or not the one the hello names.</summary>
    public static string RefusedWords(PinVerdict verdict, string name, string presented) => verdict == PinVerdict.Changed
        ? $"CERTIFICATE CHANGED: {name} now shows {TlsFingerprint.Short(presented)} — refused until its old pin is removed from the fleet's pin file"
        : PinStore.Words(verdict, name, presented);

    /// <summary>How long a dial and its upgrade may take.</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The silence after which a subscription is dropped, counted from its connect and then from each record read (what is no
    /// record is silence too): every other link of the node drops at the same.</summary>
    public TimeSpan DropAfter { get; init; } = TimeSpan.FromMilliseconds(PeerLink.DropMs);

    public async Task<FeedEnd> RunAsync(FleetDial dial, Action<HealthRecord> onRecord, Action<string> onPin, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dial);
        ArgumentNullException.ThrowIfNull(onRecord);
        ArgumentNullException.ThrowIfNull(onPin);
        var key = PinStore.NodeKey(dial.NodeId);
        PinVerdict? verdict = null;
        var presented = "";
        using var socket = new ClientWebSocket();
        if (dial.Tls)
        {
            socket.Options.RemoteCertificateValidationCallback = pins().Validator(key, dial.Fingerprint, (v, p) =>
            {
                verdict = v;
                presented = p;
            });
        }
        var host = IPAddress.TryParse(dial.Host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? "[" + dial.Host + "]" : dial.Host;
        var uri = new Uri(string.Create(CultureInfo.InvariantCulture, $"{(dial.Tls ? "wss" : "ws")}://{host}:{dial.Port}/health"));
        try
        {
            using (var dialing = new CancellationTokenSource(ConnectTimeout, time))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, dialing.Token))
                await socket.ConnectAsync(uri, linked.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or HttpRequestException)
        {
            // Once the stop is taken, whatever the dial ends on is the stop's (a refusal or a reset as well as the cancel): the
            // subscription ends as the stop, never as a fault of the feed.
            ct.ThrowIfCancellationRequested();
            if (verdict is PinVerdict.Changed or PinVerdict.Mismatch)
            {
                onPin("refused");
                return new FeedEnd(RefusedWords(verdict.Value, dial.Name, presented), false, true);
            }
            return new FeedEnd($"{dial.Name}'s health at {uri.Authority} did not answer: {ex.Message}", false, false);
        }
        using var silent = new RecordSilence(time, DropAfter);
        silent.Start();
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct, silent.Token);
        onPin(!dial.Tls ? "plain" : verdict == PinVerdict.Pinned ? "pinned" : "first use");
        var heard = false;
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var r = await socket.ReceiveAsync(buffer, reading.Token);
                if (r.MessageType == WebSocketMessageType.Close)
                    return new FeedEnd($"{dial.Name} closed its health feed", heard, false);
                await message.WriteAsync(buffer.AsMemory(0, r.Count), ct);
                if (message.Length > HealthJson.MaxBytes)
                    return new FeedEnd($"{dial.Name} sent a health record over {HealthJson.MaxBytes / 1024} KB: dropped, the feed closed", heard, false);
                if (!r.EndOfMessage)
                    continue;
                var json = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                message.SetLength(0);
                if (Read(json) is not { } record)
                    continue;
                if (record.Facts.Node != dial.NodeId)
                    return new FeedEnd($"{dial.Name}'s address answers as another node ({record.Facts.Node}): not read", heard, false);
                if (!heard && dial.Tls && verdict == PinVerdict.FirstUse && presented.Length > 0)
                {
                    pins().Pin(key, presented);
                    onPin("pinned");
                }
                heard = true;
                silent.Stop();
                onRecord(record);
                silent.Start();
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            _log.LogDebug(ex, "{Peer}'s health feed ended.", dial.Name);
            if (silent.Met && !ct.IsCancellationRequested)
                return new FeedEnd(string.Create(CultureInfo.InvariantCulture, $"{dial.Name} sent no health record for {DropAfter.TotalSeconds:0.###} s: its feed is dropped"), heard, false);
            return new FeedEnd($"{dial.Name}'s health feed ended: {ex.Message}", heard, false);
        }
        return new FeedEnd($"{dial.Name}'s health feed ended", heard, false);
    }

    /// <summary>The peer's record, or null for what is none: JSON whose text no string can hold (half a surrogate pair) included.</summary>
    private static HealthRecord? Read(string json)
    {
        try
        {
            return HealthJson.Parse(json);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The time a subscription has gone without a record, as the clock counts it while this node could have read one: none while
    /// the last record is still being handed on, and at most <see cref="Step"/> between two looks, so a machine that slept or a process
    /// that stood still counts one step for all of it and what the peer sent meanwhile is read before the peer is called silent. A process
    /// that runs with its thread pool behind by more than the whole quiet has no such promise: the looks come while the read waits its
    /// turn, and the peer is dropped and dialled again. Once the quiet is met the read is cut (<see cref="Token"/>).</summary>
    private sealed class RecordSilence : IDisposable
    {
        private static readonly TimeSpan Step = TimeSpan.FromSeconds(1);
        private readonly TimeProvider _time;
        private readonly TimeSpan _quiet;
        private readonly Lock _gate = new();
        private readonly CancellationTokenSource _cut = new();
        private readonly ITimer _look;
        private TimeSpan _left;
        private long _lookedTs;
        private bool _counting;

        public RecordSilence(TimeProvider time, TimeSpan quiet)
        {
            _time = time;
            _quiet = quiet;
            _look = time.CreateTimer(_ => Look(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public CancellationToken Token => _cut.Token;

        public bool Met => _cut.IsCancellationRequested;

        /// <summary>Counts the whole quiet from now.</summary>
        public void Start()
        {
            lock (_gate)
            {
                _counting = true;
                _left = _quiet;
                Await();
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                _counting = false;
                _look.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }

        private void Look()
        {
            lock (_gate)
            {
                // A look that was already on its way when the count stopped or began again counts only what passed since.
                if (!_counting)
                    return;
                var passed = _time.GetElapsedTime(_lookedTs);
                _left -= passed < Step ? passed : Step;
                if (_left > TimeSpan.Zero)
                {
                    Await();
                    return;
                }
                _counting = false;
                _ = _cut.CancelAsync();   // cancelled now; what the read's end runs is not run under this lock
            }
        }

        private void Await()
        {
            _lookedTs = _time.GetTimestamp();
            _look.Change(_left < Step ? _left : Step, Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            Stop();
            _look.Dispose();
            _cut.Dispose();
        }
    }
}
