using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PlayMap.Core.Wire;
using PlayMap.Net.Commands;

namespace PlayMap.Net.Http;

/// <summary>One screen or client on <c>/ws</c> (Show Bus §3–§5): state frames <c>{"type":"state",…}</c> (STATE with
/// its v, seq and id) at once and on every change, latest-wins — a slow reader gets the newest, never a backlog; at
/// least one frame or beat every 2 s, <c>{"type":"beat","live":false}</c> (and no frame) while the node's show thread
/// is stuck; <c>{"cmd":"…","id":"a1"}</c> runs a line and answers its receipt; <c>{"cmd":"ping","t":…}</c> answers a
/// pong with t2 at read and t3 at send. Messages are answered in the order they came, one at a time; while one runs the session reads
/// on (<see cref="LineTurns{T}"/>), so the node hears a make-safe line that waits. When the socket is lost the line that runs is
/// cancelled with it, and what was heard behind it still runs, in its order. One sender at a time on the socket. A fault in the node is
/// that frame's or that line's, never the screen's: a STATE that cannot be written is logged and asked for again
/// <see cref="FaultRest"/> later, the screen hears <c>live:false</c> once a beat is due and at every beat's time with none written, whatever
/// else it is sent meanwhile (what it shows is no longer known to be so, and a pong does not say so), and a line that faults answers a
/// receipt that says so.</summary>
internal sealed class WebSocketSession(
    WebSocket socket,
    CommandRunner runner,
    ChangeSignal changes,
    Func<bool> isAnimating,
    Func<bool> isLive,
    SessionInfo session,
    TimeSpan beatEvery,
    ILogger log) : IDisposable
{
    private const int MaxMessageBytes = 64 * 1024;

    /// <summary>How long a screen whose STATE faulted waits before it asks again, whatever changes meanwhile.</summary>
    private static readonly TimeSpan FaultRest = TimeSpan.FromMilliseconds(200);
    private static readonly byte[] Beat = "{\"type\":\"beat\"}"u8.ToArray();
    private static readonly byte[] StuckBeat = "{\"type\":\"beat\",\"live\":false}"u8.ToArray();
    private readonly SemaphoreSlim _send = new(1, 1);
    private readonly TopicSubscriptions _topics = new();
    private readonly PushQueue _pushes = new();
    private readonly FaultLog _faults = new(log);
    private readonly FaultLog _probeFaults = new(log);
    private long _lastSentAt = Stopwatch.GetTimestamp();
    private readonly byte[] _buffer = new byte[MaxMessageBytes];

    /// <summary>What the socket closes with once what waited has been answered.</summary>
    private (WebSocketCloseStatus Code, string Words) _ending = (WebSocketCloseStatus.NormalClosure, "bye");

    /// <summary>A message in its turn: a line to run with its request id, or the answer it has whatever runs.</summary>
    private sealed class Message(WireLine? line, string? id, Func<byte[]>? answer, long readAtUnixMs, int chars) : LineTurn(line, readAtUnixMs, chars)
    {
        public string? Id => id;

        public Func<byte[]>? Answer => answer;
    }

    /// <summary>A peer that has said it is closing still hears the answers of what it sent before.</summary>
    private bool CanSend => socket.State is WebSocketState.Open or WebSocketState.CloseReceived;

    public async Task RunAsync(CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var sender = SendLoopAsync(linked.Token);
            var receiver = ReceiveLoopAsync(linked.Token);
            var pump = PushLoopAsync(linked.Token);
            await Task.WhenAny(sender, receiver, pump);
            await linked.CancelAsync();
            try
            {
                await Task.WhenAll(sender, receiver, pump);
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
            {
                // One side ended the conversation; the other's end is expected.
                log.LogDebug(ex, "A WebSocket loop ended with its peer.");
            }
            if (CanSend)
            {
                using var bye = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await socket.CloseOutputAsync(_ending.Code, _ending.Words, bye.Token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
        {
            // A screen that went away mid-close: nothing more to say to it.
            log.LogDebug(ex, "A WebSocket closed abruptly.");
        }
    }

    public void Dispose()
    {
        _topics.Dispose();
        _pushes.Dispose();
        _send.Dispose();
    }

    /// <summary>The package topics' lines this screen subscribed to, as push frames, in order.</summary>
    private async Task PushLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && CanSend)
        {
            await _pushes.WaitAsync(ct);
            foreach (var frame in _pushes.Drain())
                await SendAsync(frame, ct);
        }
    }

    private async Task SendLoopAsync(CancellationToken ct)
    {
        string? last = null;
        long? unsaidFrom = null;   // since when no STATE could be written and the screen has not been told
        while (!ct.IsCancellationRequested && CanSend)
        {
            var next = changes.Next;
            if (ReadNode() is not var (json, animating))
            {
                unsaidFrom ??= Stopwatch.GetTimestamp();
                if (IsBeatDue || Stopwatch.GetElapsedTime(unsaidFrom.Value) >= beatEvery)
                {
                    await SendAsync(StuckBeat, ct);
                    last = null;
                    unsaidFrom = Stopwatch.GetTimestamp();
                }
                await Task.Delay(FaultRest, ct);
                continue;
            }
            unsaidFrom = null;
            if (json is null)
            {
                // The show thread is stuck: its STATE is a frozen time, so no frame — a beat that says so.
                await SendAsync(StuckBeat, ct);
                last = null;
                await changes.WaitAsync(next, beatEvery, ct);
                continue;
            }
            if (!string.Equals(json, last, StringComparison.Ordinal))
            {
                await SendAsync(Encoding.UTF8.GetBytes(Frame(json)), ct);
                last = json;
            }
            var wait = animating ? TimeSpan.FromMilliseconds(Math.Min(1000, beatEvery.TotalMilliseconds)) : beatEvery;
            var changed = await changes.WaitAsync(next, wait, ct);
            if (!changed && IsBeatDue)
                await SendAsync(Beat, ct);
        }
    }

    private bool IsBeatDue => Stopwatch.GetElapsedTime(Volatile.Read(ref _lastSentAt)) >= beatEvery - TimeSpan.FromMilliseconds(50);

    /// <summary>What the node says of itself now: STATE (null while its show thread is stuck) and whether anything moves on its own; null
    /// when it faulted, which is logged.</summary>
    private (string? Json, bool Animating)? ReadNode()
    {
        string json;
        try
        {
            if (!isLive())
                return (null, false);
            json = runner.Endpoint.State().Json;
        }
        catch (Exception ex)
        {
            _faults.Say(ex, "The STATE of a screen's frame");
            return null;
        }
        return (json, IsAnimating());
    }

    /// <summary>Whether anything moves on its own, so STATE is asked for oftener. A probe that faults says nothing of that and takes nothing from
    /// the STATE read before it.</summary>
    private bool IsAnimating()
    {
        try
        {
            return isAnimating();
        }
        catch (Exception ex)
        {
            _probeFaults.Say(ex, "Whether anything moves on its own");
            return false;
        }
    }

    /// <summary>{"type":"state", then STATE's own keys (v, seq, id first).</summary>
    public static string Frame(string stateJson) =>
        stateJson.StartsWith('{') && stateJson.Length > 2 ? "{\"type\":\"state\"," + stateJson[1..] : "{\"type\":\"state\"}";

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        using var turns = new LineTurns<Message>(ReadAsync, _ => false,
            RunLineAsync,
            runner.Endpoint.Hear, () => session, WireLimits.Default);
        while (!turns.IsEmpty || (!ct.IsCancellationRequested && CanSend))
        {
            if (!CanSend)
                turns.Lose();
            if (await turns.NextAsync(ct) is not { } message)
                return;
            if (await HandleAsync(message, turns, ct) is { } reply)
                await AnswerAsync(reply, turns, ct);
        }
    }

    /// <summary>A line through the node's one gate; a fault behind it is its answer, and the screen's connection stands.</summary>
    private async Task<CommandReply> RunLineAsync(Message message, CancellationToken ct)
    {
        try
        {
            return await runner.RunAsync(message.Line!, session, ct, message.ReadAtUnixMs);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return runner.Fault(ex, session);
        }
    }

    /// <summary>Sends an answer. A socket that no longer takes one is lost, and the answers after it have nobody to go to: the lines still
    /// run.</summary>
    private async Task AnswerAsync(byte[] reply, LineTurns<Message> turns, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || !CanSend)
            return;
        try
        {
            await SendAsync(reply, ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
        {
            turns.Lose();
            log.LogDebug(ex, "A WebSocket was lost before its answer.");
        }
    }

    /// <summary>The next message, null at the conversation's end. One that is no text is passed over.</summary>
    private async Task<Message?> ReadAsync(CancellationToken ct)
    {
        while (true)
        {
            var count = 0;
            ValueWebSocketReceiveResult r;
            do
            {
                if (count >= _buffer.Length)
                {
                    _ending = (WebSocketCloseStatus.MessageTooBig, "a message past 64 KiB");
                    return null;
                }
                r = await socket.ReceiveAsync(_buffer.AsMemory(count), ct);
                if (r.MessageType == WebSocketMessageType.Close)
                    return null;
                count += r.Count;
            }
            while (!r.EndOfMessage);
            if (r.MessageType == WebSocketMessageType.Text)
                return Read(_buffer.AsMemory(0, count), runner.Wall.UnixMs);
        }
    }

    private Message Read(ReadOnlyMemory<byte> message, long readAt)
    {
        Message Answered(Func<byte[]> answer) => new(null, null, answer, readAt, message.Length);
        string? verb;
        string? id;
        long? t1;
        var args = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Answered(() => Error("a message is a JSON object: {\"cmd\":\"VIDEO SEEK 83\",\"id\":\"a1\"}"));
            verb = JsonText.Str(root, "cmd");
            id = JsonText.Str(root, "id") is { Length: > 0 } raw && WireGrammar.IsRequestId(raw) ? raw : null;
            t1 = root.TryGetProperty("t", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt64(out var v) ? v : null;
            if (root.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array)
                foreach (var e in a.EnumerateArray())
                    args.Add(e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.GetRawText());
        }
        catch (JsonException)
        {
            return Answered(() => Error("bad JSON"));
        }
        if (string.IsNullOrWhiteSpace(verb))
            return Answered(() => Error("missing cmd"));
        if (verb == "ping")
        {
            if (t1 is not { } t)
                return Answered(() => "{\"type\":\"pong\"}"u8.ToArray());
            return Answered(() => Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
                $"{{\"type\":\"pong\",\"t\":{t},\"t2\":{readAt},\"t3\":{runner.Wall.UnixMs}}}")));
        }
        var text = args.Count == 0 ? verb : verb + " " + WireGrammar.Join(args);
        if (!WireGrammar.TryParse(text, out var line, out var error))
            return Answered(() => Encoding.UTF8.GetBytes(CommandRunner.ReceiptJson(id, CommandReply.Fail(error!.Reason))));
        return new Message(line, id ?? line.RequestId, null, readAt, message.Length);
    }

    private async Task<byte[]?> HandleAsync(Message message, LineTurns<Message> turns, CancellationToken ct)
    {
        if (message.Line is not { } line)
            return message.Answer!();
        if (line.Verb == "SUBSCRIBE" && line.Count > 1 && Subscribe(line) is { } subscribed)
        {
            // The receipt first, then what the topic said while it opened.
            await AnswerAsync(Encoding.UTF8.GetBytes(CommandRunner.ReceiptJson(message.Id, subscribed)), turns, ct);
            _topics.Release();
            return null;
        }
        if (line.Verb is "HELLO" or "NONCE" or "AUTH" or "AUTH-PROOF" or "SUBSCRIBE")
            return Encoding.UTF8.GetBytes(CommandRunner.ReceiptJson(message.Id, CommandReply.Fail(WireWords.WireOnly)));
        if (await turns.AnswerAsync(message, ct) is not { } reply)
            return null;
        return Encoding.UTF8.GetBytes(CommandRunner.ReceiptJson(message.Id, reply));
    }

    /// <summary>SUBSCRIBE of a package's topic (STATE reaches every screen already): opened through the endpoint's topics, or OFF to
    /// end them. Null for the session's own topics, which stay the wire's.</summary>
    private CommandReply? Subscribe(WireLine line)
    {
        var topic = line.Word(1);
        if (topic.Equals("OFF", StringComparison.OrdinalIgnoreCase))
        {
            _topics.Dispose();
            return CommandReply.Success(effect: "topics off");
        }
        if (TopicSubscriptions.IsOwn(topic))
            return null;
        try
        {
            // The topic's owner decides who may open it (a paired-only topic refuses an unpaired screen with words).
            return _topics.TryOpen(runner.Endpoint, topic, line.Words.Skip(2).ToList(), session, _pushes.SinkFor, out var words)
                ? CommandReply.Success(effect: "subscribed " + words.ToLowerInvariant())
                : CommandReply.Fail(words);
        }
        catch (Exception ex)
        {
            return runner.Fault(ex, session);
        }
    }

    private static byte[] Error(string words) => JsonText.WriteBytes(w =>
    {
        w.WriteStartObject();
        w.WriteString("type", "error");
        w.WriteString("error", words);
        w.WriteEndObject();
    });

    private async Task SendAsync(byte[] bytes, CancellationToken ct)
    {
        await _send.WaitAsync(ct);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, deadline.Token);
            Volatile.Write(ref _lastSentAt, Stopwatch.GetTimestamp());
        }
        finally
        {
            _send.Release();
        }
    }
}

/// <summary>The log of a fault that can come back many times a second: the first is said at once, and while it goes on one line every
/// <see cref="Every"/> says how many there were. One thread at a time.</summary>
internal sealed class FaultLog(ILogger log, TimeProvider? time = null)
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long? _saidAt;
    private long _unsaid;

    /// <param name="what">What faulted, never what it held.</param>
    public void Say(Exception ex, string what)
    {
        _unsaid++;
        if (_saidAt is { } at && _time.GetElapsedTime(at) < Every)
            return;
        log.LogWarning(ex, "{What} could not be read (faults since this was last said: {Count}); it is asked for again.", what, _unsaid);
        _saidAt = _time.GetTimestamp();
        _unsaid = 0;
    }
}

/// <summary>Body reading with a ceiling: a command is a line, not an upload.</summary>
internal static class Bodies
{
    public static async Task<string?> ReadLineAsync(Stream body, int maxBytes, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(maxBytes + 1);
        try
        {
            var total = 0;
            while (total <= maxBytes)
            {
                var n = await body.ReadAsync(buffer.AsMemory(total, maxBytes + 1 - total), ct);
                if (n == 0)
                    break;
                total += n;
            }
            return total > maxBytes ? null : Encoding.UTF8.GetString(buffer, 0, total);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
