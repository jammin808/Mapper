using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Bus;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;
using PlayMap.Net.Commands;
using PlayMap.Net.Companion;
using PlayMap.Net.Http;
using PlayMap.Net.Wire;

namespace PlayMap.Net.Tests;

/// <summary>What a connection sends while one of its lines runs: it is read, every line runs once in the order they came and is answered in
/// that order, and the node hears each make-safe line that waits until its turn is over. The lines are in at once and the first is held on
/// a gate, so what is read, heard and run does not depend on how the threads run.</summary>
public sealed class LineTurnsTests
{
    /// <summary>A node that keeps what ran and what it heard, in their order, and holds the lines it is told to.</summary>
    private sealed class Room : IWireEndpoint
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<string> Ran { get; } = new();

        /// <summary>The make-safe lines heard behind another.</summary>
        public ConcurrentQueue<HeldLine> Tickets { get; } = new();

        /// <summary>What was heard and is not over.</summary>
        public string[] Open => [.. Tickets.Where(t => !t.IsOver).Select(t => string.Join(' ', t.Line.Words))];

        /// <summary>The lines whose own stop had been asked for before they began.</summary>
        public ConcurrentQueue<string> BegunCancelled { get; } = new();

        public HashSet<string> Holds { get; } = new(StringComparer.Ordinal) { "SYNC APPLY" };

        public Action<string>? OnRun { get; set; }

        public void Release() => _gate.TrySetResult();

        public async ValueTask<CommandReply> HandleAsync(WireLine line, SessionInfo session, CancellationToken ct)
        {
            var text = string.Join(' ', line.Words);
            Ran.Enqueue(text);
            if (ct.IsCancellationRequested)
                BegunCancelled.Enqueue(text);
            OnRun?.Invoke(text);
            if (Holds.Contains(text))
                await _gate.Task.WaitAsync(ct);
            return FactLines.IsFact(line) ? CommandReply.NoReply("fact")
                : CommandReply.Success("did " + text, text);
        }

        public void Hear(HeldLine line) => Tickets.Enqueue(line);

        public (string Json, long Revision) State() => ("{\"v\":1,\"seq\":1}", 1);

        public string Context() => "{\"v\":1}";

        public (string Json, long Revision) ProjectJson() => ("{}", 1);

        public event Action<long>? StateChanged
        {
            add
            {
                // This room never changes on its own.
            }
            remove
            {
                // Nothing was kept.
            }
        }

        public event Action<long>? ProjectChanged
        {
            add
            {
                // This room never changes on its own.
            }
            remove
            {
                // Nothing was kept.
            }
        }
    }

    /// <summary>A line channel whose lines are in before the session asks for them, and that ends after the last.</summary>
    private sealed class Script(params string[] lines) : ILineChannel
    {
        private readonly Queue<string> _lines = new(lines);
        private readonly MemoryStream _said = new();

        public int Reads { get; private set; }

        public string Kind => "tcp";

        public IPAddress? Remote => IPAddress.Parse("10.0.0.7");

        public Stream Output => _said;

        /// <summary>The node's answers in the order it said them (pushes left out), once the session has ended.</summary>
        public string[] Answers => [.. Encoding.UTF8.GetString(_said.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.StartsWith("OK", StringComparison.Ordinal) || l.StartsWith("ERR", StringComparison.Ordinal))];

        public ValueTask<string?> ReadLineAsync(CancellationToken ct)
        {
            Reads++;
            return ValueTask.FromResult(_lines.TryDequeue(out var line) ? line : null);
        }

        public Task CloseAsync(int code, string words) => Task.CompletedTask;

        public void Abort()
        {
            // Nothing waits on a read: every line is in, and then the end.
        }

        public ValueTask DisposeAsync() => _said.DisposeAsync();
    }

    private static LineSessions Sessions(Room room, Func<NodeSettings>? settings = null, WireLimits? limits = null) =>
        new(settings ?? (() => TestSettings.Make(token: "")), room, TestSettings.Wall(), new WireServerOptions { Port = 0, Limits = limits ?? WireLimits.Default }, NullLogger.Instance, "t");

    /// <summary>Runs a connection that sends <paramref name="lines"/>, the first of them held until every line was read: what was heard and
    /// not over while it was held, what ran in the end, and the answers.</summary>
    private static async Task<(string[] Heard, string[] Ran, string[] Answers)> PlayAsync(Room room, params string[] lines)
    {
        await using var sessions = Sessions(room);
        await using var script = new Script(lines);
        var serve = sessions.ServeAsync(script, CancellationToken.None);
        Assert.Single(room.Ran);
        var heard = room.Open;
        room.Release();
        await serve.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Empty(room.Open);
        return (heard, [.. room.Ran], script.Answers);
    }

    /// <summary>Nothing of a burst runs early, twice, or is dropped, whatever slow line it stands behind; what makes the room safe is heard
    /// while it waits, each on its own.</summary>
    [Theory]
    [InlineData("SYNC APPLY")]
    [InlineData("PLAYLIST LIST")]
    public async Task ABurstRunsInStrictOrderEachLineOnceAndItsMakeSafeLinesAreHeard(string first)
    {
        string[] rest = ["PANIC", "PANIC CLEAR", "BLACKOUT OFF", "MASTER 0", "MASTER 100 FADE 3000", "DEVICE SHUTTER Pa CLOSE", "PANIC SET ALL FREEZE", "PANIC", "PANIC", "BLACKOUT TOGGLE", "FREEZE ON"];
        var room = new Room();
        room.Holds.Add(first);
        var (heard, ran, answers) = await PlayAsync(room, [first, .. rest]);
        Assert.Equal(["PANIC", "MASTER 0", "DEVICE SHUTTER Pa CLOSE", "PANIC", "PANIC", "BLACKOUT TOGGLE", "FREEZE ON"], heard);
        Assert.Equal([first, .. rest], ran);
        Assert.Equal(ran.Select(l => "OK did " + l), answers);
    }

    /// <summary>A line's ticket is begun as its turn begins and over as its turn is, so a hold is never laid for a line that runs and never
    /// outlives it.</summary>
    [Fact]
    public async Task ATicketIsBegunWithItsTurnAndOverWithIt()
    {
        var room = new Room();
        var seen = new List<(string Line, bool Waiting, bool Over)>();
        room.OnRun = text => seen.AddRange(room.Tickets.Select(t => (text + " / " + t.Line.Words[^1], t.IsWaiting, t.IsOver)));
        await PlayAsync(room, "SYNC APPLY", "MASTER 0", "PANIC");
        Assert.Equal([("MASTER 0 / 0", false, false), ("MASTER 0 / PANIC", true, false), ("PANIC / 0", false, true), ("PANIC / PANIC", false, false)], seen);
    }

    /// <summary>A make-safe line that waits for nothing is never heard: it runs.</summary>
    [Fact]
    public async Task ALineWithNothingBeforeItIsNotHeard()
    {
        var room = new Room();
        await using var sessions = Sessions(room);
        await using var script = new Script("PANIC");
        await sessions.ServeAsync(script, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(["PANIC"], room.Ran);
        Assert.Empty(room.Tickets);
    }

    [Fact]
    public async Task APeerThatNumbersNothingReadsEveryAnswerInTheOrderOfItsLines()
    {
        var (_, ran, answers) = await PlayAsync(new Room(), "SYNC APPLY", "BLACKOUT OFF", "PING 5", "nonsense \"", "BLACKOUT ON", "PLAYLIST LIST");
        Assert.Equal(["SYNC APPLY", "BLACKOUT OFF", "BLACKOUT ON", "PLAYLIST LIST"], ran);
        Assert.Equal(6, answers.Length);
        Assert.Equal("OK did SYNC APPLY", answers[0]);
        Assert.Equal("OK did BLACKOUT OFF", answers[1]);
        Assert.StartsWith("OK PONG 5 ", answers[2], StringComparison.Ordinal);
        Assert.StartsWith("ERR ", answers[3], StringComparison.Ordinal);
        Assert.Equal("OK did BLACKOUT ON", answers[4]);
        Assert.Equal("OK did PLAYLIST LIST", answers[5]);
    }

    [Fact]
    public async Task ANumberedPingIsAnsweredAtOnceAndNothingElseIsOutOfItsPlace()
    {
        var (_, _, answers) = await PlayAsync(new Room(), "@s SYNC APPLY", "@a PLAYLIST LIST", "@k PING 5", "@b PLAYLIST LIST");
        Assert.StartsWith("OK @k PONG 5 ", answers[0], StringComparison.Ordinal);
        Assert.Equal(["OK @s did SYNC APPLY", "OK @a did PLAYLIST LIST", "OK @b did PLAYLIST LIST"], answers[1..]);
    }

    /// <summary>Patterns' blackout is what that desk says of itself: it moves no light of this node's, so it is not heard, keeps its order
    /// and is never answered.</summary>
    [Fact]
    public async Task PatternsFactsKeepTheirOrderAndAreNotHeard()
    {
        var (heard, ran, answers) = await PlayAsync(new Room(), "@s SYNC APPLY", "LIVE 1", "BLACKOUT 0", "BLACKOUT 1", "LIVE 0");
        Assert.Empty(heard);
        Assert.Equal(["SYNC APPLY", "LIVE 1", "BLACKOUT 0", "BLACKOUT 1", "LIVE 0"], ran);
        Assert.Equal(["OK @s did SYNC APPLY"], answers);
    }

    /// <summary>A line that faults ends its own turn only.</summary>
    [Fact]
    public async Task ALineThatFaultsLetsItsTicketGoAndTheNextRuns()
    {
        var room = new Room { OnRun = text => _ = text == "PANIC" ? throw new InvalidOperationException("broken") : 0 };
        var (heard, ran, answers) = await PlayAsync(room, "@s SYNC APPLY", "@p PANIC", "@b BLACKOUT ON");
        Assert.Equal(["PANIC", "BLACKOUT ON"], heard);
        Assert.Equal(["SYNC APPLY", "PANIC", "BLACKOUT ON"], ran);
        Assert.StartsWith("ERR @p ", answers[1], StringComparison.Ordinal);
        Assert.Equal("OK @b did BLACKOUT ON", answers[2]);
    }

    /// <summary>A flood of make-safe lines holds the air as one connection may; the rest run in their turns.</summary>
    [Fact]
    public async Task AFloodOfMakeSafeLinesIsHeardAsOneConnectionMayAndAllOfItRuns()
    {
        const int Each = 12_000;
        var room = new Room();
        var (heard, ran, answers) = await PlayAsync(room, ["SYNC APPLY", .. Enumerable.Range(0, Each).Select(i => string.Create(CultureInfo.InvariantCulture, $"DEVICE SHUTTER pj_{i} CLOSE"))]);
        Assert.Equal(MakeSafe.MostHeld, heard.Length);
        Assert.Equal(1 + Each, ran.Length);
        Assert.Equal(1 + Each, answers.Length);
        Assert.Equal("OK did DEVICE SHUTTER pj_11999 CLOSE", answers[^1]);
    }

    /// <summary>A peer that has not paired is read one line at a time, and its PANIC is refused as on an idle connection.</summary>
    [Fact]
    public async Task APeerThatIsNotPairedIsHeardForNothing()
    {
        var room = new Room();
        room.Holds.Add("PLAYLIST LIST");
        await using var sessions = Sessions(room, () => TestSettings.Make());
        await using var script = new Script("@s PLAYLIST LIST", "@k PING 5", "@p PANIC");
        var serve = sessions.ServeAsync(script, CancellationToken.None);
        Assert.Equal(1, script.Reads);
        room.Release();
        await serve.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Empty(room.Tickets);
        Assert.Equal(["PLAYLIST LIST"], room.Ran);
        Assert.Equal("OK @s did PLAYLIST LIST", script.Answers[0]);
        Assert.Equal("ERR @p " + WireWords.NotPaired, script.Answers[2]);
    }

    /// <summary>The right to command is read as a line starts: a node whose token changed while a line ran takes no PANIC of a peer that
    /// proved the old one.</summary>
    [Fact]
    public async Task APeerUnpairedWhileItsLineRunsIsHeardForNothing()
    {
        var room = new Room();
        var settings = TestSettings.Make(token: "");
        room.OnRun = _ => settings = TestSettings.Make();
        await using var sessions = Sessions(room, () => settings);
        await using var script = new Script("@s SYNC APPLY", "@p PANIC");
        var serve = sessions.ServeAsync(script, CancellationToken.None);
        room.Release();
        await serve.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Empty(room.Tickets);
        Assert.Equal(["SYNC APPLY"], room.Ran);
        Assert.Equal(["OK @s did SYNC APPLY", "ERR @p " + WireWords.NotPaired], script.Answers);
    }

    /// <summary>A PANIC heard while its peer was paired is refused at its turn when the token has changed meanwhile, and its hold goes.</summary>
    [Fact]
    public async Task AHeldLineOfAPeerUnpairedMeanwhileIsRefusedAtItsTurn()
    {
        var room = new Room();
        var settings = TestSettings.Make(token: "");
        await using var sessions = Sessions(room, () => settings);
        await using var script = new Script("@s SYNC APPLY", "@p PANIC");
        var serve = sessions.ServeAsync(script, CancellationToken.None);
        Assert.Equal(["PANIC"], room.Open);
        settings = TestSettings.Make();
        room.Release();
        await serve.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Empty(room.Open);
        Assert.Equal(["SYNC APPLY"], room.Ran);
        Assert.Equal("ERR @p " + WireWords.NotPaired, script.Answers[1]);
    }

    [Theory]
    [InlineData(8, 1_000_000)]
    [InlineData(1_000, 8 * 13)]
    public async Task WhatWaitsIsBoundedAndNothingOfItIsLost(int lines, int chars)
    {
        var room = new Room();
        await using var sessions = Sessions(room, limits: WireLimits.Default with { MaxWaitingLines = lines, MaxWaitingChars = chars });
        await using var script = new Script([.. Enumerable.Repeat("SYNC APPLY", 1), .. Enumerable.Repeat("PLAYLIST LIST", 40), "PANIC"]);
        var serve = sessions.ServeAsync(script, CancellationToken.None);
        Assert.Equal(9, script.Reads);
        room.Release();
        await serve.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(42, script.Answers.Length);
        Assert.Equal("OK did PANIC", script.Answers[^1]);
    }

    /// <summary>A peer that closes its side after its last line has every line it sent run and answered.</summary>
    [Fact]
    public async Task LinesThatWaitWhenThePeerClosesItsSideAreRunAndAnsweredAndAFloodOfAnswersCutsNobody()
    {
        const int Waiting = 3000;
        var room = new Room();
        await using var server = new WireServer(TestSettings.Make(trustLoopback: true), room, TestSettings.Wall(), new WireServerOptions { Port = 0 });
        server.Start();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
        var text = new StringBuilder("SYNC APPLY\n");
        for (var i = 0; i < Waiting; i++)
            text.Append(CultureInfo.InvariantCulture, $"@a{i} BLACKOUT OFF\n");
        text.Append("@p BLACKOUT ON\n");
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text.ToString()));
        tcp.Client.Shutdown(SocketShutdown.Send);
        Assert.True(await Eventually.TrueAsync(() => room.Open is ["BLACKOUT ON"], 30_000));
        room.Release();
        using var reader = new StreamReader(stream);
        var all = (await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(30))).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(Waiting + 2, room.Ran.Count);
        Assert.Equal(Waiting + 2, all.Length);
        Assert.Equal("OK did SYNC APPLY", all[0]);
        for (var i = 0; i < Waiting; i++)
            Assert.Equal($"OK @a{i.ToString(CultureInfo.InvariantCulture)} did BLACKOUT OFF", all[i + 1]);
        Assert.Equal("OK @p did BLACKOUT ON", all[^1]);
    }

    /// <summary>The web port's line channel: a peer that closes while lines wait reads their answers before the node's own close.</summary>
    [Fact]
    public async Task OnTheWebPortsLineChannelAPanicIsHeardAndTheAnswersComeBeforeTheClose()
    {
        var room = new Room();
        await using var host = new HttpHost(TestSettings.Make(trustLoopback: true), room, TestSettings.Wall(), new HttpHostOptions { Port = 0, BeatEvery = TimeSpan.FromSeconds(30) });
        await host.StartAsync();
        using var ws = new ClientWebSocket();
        ws.Options.AddSubProtocol(WebSocketLineChannel.SubProtocol);
        await ws.ConnectAsync(new Uri("ws://127.0.0.1:" + host.Port + "/ws"), CancellationToken.None);
        foreach (var line in new[] { "@s SYNC APPLY", "@a BLACKOUT OFF", "@b BLACKOUT ON", "@p PANIC" })
            await ws.SendAsync(Encoding.UTF8.GetBytes(line), WebSocketMessageType.Text, true, CancellationToken.None);
        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        Assert.True(await Eventually.TrueAsync(() => room.Open is ["BLACKOUT ON", "PANIC"], 30_000));
        room.Release();
        var lines = await ToCloseAsync(ws);
        Assert.Equal(["OK @s did SYNC APPLY", "OK @a did BLACKOUT OFF", "OK @b did BLACKOUT ON", "OK @p did PANIC"], lines);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, ws.CloseStatus);
    }

    /// <summary>The screens' own socket: the same rule, each receipt in its message's place.</summary>
    [Fact]
    public async Task OnAScreensWebSocketAPanicIsHeardAndEveryMessageIsAnsweredInItsPlace()
    {
        var room = new Room();
        await using var host = new HttpHost(TestSettings.Make(trustLoopback: true), room, TestSettings.Wall(), new HttpHostOptions { Port = 0, BeatEvery = TimeSpan.FromSeconds(30) });
        await host.StartAsync();
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri("ws://127.0.0.1:" + host.Port + "/ws"), CancellationToken.None);
        foreach (var message in new[]
                 {
                     "{\"cmd\":\"SYNC APPLY\",\"id\":\"s\"}", "{\"cmd\":\"BLACKOUT OFF\",\"id\":\"a\"}", "{\"cmd\":\"ping\",\"t\":5}", "{\"nothing\":1}",
                     "{\"cmd\":\"BLACKOUT ON\",\"id\":\"o\"}", "{\"cmd\":\"PANIC\",\"id\":\"p\"}", "{\"cmd\":\"BLACKOUT OFF\",\"id\":\"b\"}",
                 })
            await ws.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, CancellationToken.None);
        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        Assert.True(await Eventually.TrueAsync(() => room.Open is ["BLACKOUT ON", "PANIC"], 30_000));
        room.Release();
        var said = (await ToCloseAsync(ws)).Where(m => !m.StartsWith("{\"type\":\"state\"", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["SYNC APPLY", "BLACKOUT OFF", "BLACKOUT ON", "PANIC", "BLACKOUT OFF"], room.Ran);
        Assert.Equal(["s", "a", "pong", "error", "o", "p", "b"], said.Select(Named));
    }

    /// <summary>A connection that is reset, or never reads its answers, while a PANIC waits: the line that runs on is the PANIC, in its turn,
    /// and nothing is left held.</summary>
    [Fact]
    public async Task OnTcpAResetPeersPanicStillRunsInItsTurn()
    {
        var room = new Room();
        await using var server = new WireServer(TestSettings.Make(trustLoopback: true), room, TestSettings.Wall(), new WireServerOptions { Port = 0 });
        server.Start();
        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
            await tcp.GetStream().WriteAsync("SYNC APPLY\nPLAYLIST LIST\nPANIC\n"u8.ToArray());
            Assert.True(await Eventually.TrueAsync(() => room.Open is ["PANIC"], 30_000));
            tcp.LingerState = new LingerOption(true, 0);
        }
        room.Release();
        Assert.True(await Eventually.TrueAsync(() => room.Open.Length == 0, 30_000));
        Assert.Equal(["SYNC APPLY", "PLAYLIST LIST", "PANIC"], room.Ran);
    }

    /// <summary>On a WebSocket of either kind the slow line is cancelled with the socket, as it always was, so what waited has its turn at
    /// once though the gate stays shut, and runs to its end: the loss cancels nothing that begins after it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnAWebSocketThatIsLostTheSlowLineIsCancelledAndThePanicRunsAtOnce(bool lines)
    {
        var room = new Room();
        await using var host = new HttpHost(TestSettings.Make(trustLoopback: true), room, TestSettings.Wall(), new HttpHostOptions { Port = 0, BeatEvery = TimeSpan.FromSeconds(30) });
        await host.StartAsync();
        using (var ws = await SendAsync(host.Port, lines, "SYNC APPLY", "PLAYLIST LIST", "PANIC"))
        {
            Assert.True(await Eventually.TrueAsync(() => room.Open is ["PANIC"], 30_000));
            ws.Abort();
        }
        Assert.True(await Eventually.TrueAsync(() => room.Ran.Contains("PANIC") && room.Open.Length == 0, 30_000));
        Assert.Equal(["SYNC APPLY", "PLAYLIST LIST", "PANIC"], room.Ran);
        Assert.Empty(room.BegunCancelled);
    }

    /// <summary>The web port stops while lines wait, the second of them slow too and begun after the loss: the stop is over within the web
    /// host's own bound.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASlowLineBegunAfterTheLossDoesNotHoldTheStopPastItsBound(bool lines)
    {
        var room = new Room();
        room.Holds.Add("PLAYLIST LIST");
        var host = new HttpHost(TestSettings.Make(trustLoopback: true), room, TestSettings.Wall(), new HttpHostOptions { Port = 0, BeatEvery = TimeSpan.FromSeconds(30) });
        await host.StartAsync();
        using var ws = await SendAsync(host.Port, lines, "SYNC APPLY", "PLAYLIST LIST", "PANIC");
        Assert.True(await Eventually.TrueAsync(() => room.Open is ["PANIC"], 30_000));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.InRange(stopwatch.Elapsed.TotalSeconds, 0, 12);
        room.Release();
        Assert.True(await Eventually.TrueAsync(() => room.Open.Length == 0, 30_000));
    }

    private static async Task<ClientWebSocket> SendAsync(int port, bool lines, params string[] sent)
    {
        var ws = new ClientWebSocket();
        if (lines)
            ws.Options.AddSubProtocol(WebSocketLineChannel.SubProtocol);
        await ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/ws"), CancellationToken.None);
        foreach (var line in sent)
            await ws.SendAsync(Encoding.UTF8.GetBytes(lines ? line : "{\"cmd\":\"" + line + "\"}"), WebSocketMessageType.Text, true, CancellationToken.None);
        return ws;
    }

    private static string Named(string message)
    {
        using var doc = JsonDocument.Parse(message);
        return doc.RootElement.TryGetProperty("id", out var id) ? id.GetString()! : doc.RootElement.GetProperty("type").GetString()!;
    }

    private static async Task<List<string>> ToCloseAsync(ClientWebSocket ws)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var said = new List<string>();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var count = 0;
            ValueWebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buffer.AsMemory(count), deadline.Token);
                count += r.Count;
            }
            while (!r.EndOfMessage);
            if (r.MessageType == WebSocketMessageType.Close)
                return said;
            said.Add(Encoding.UTF8.GetString(buffer, 0, count));
        }
    }
}
