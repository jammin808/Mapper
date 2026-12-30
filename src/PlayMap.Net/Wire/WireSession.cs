using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using PlayMap.Core.Bus;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;
using PlayMap.Net.Commands;
using PlayMap.Net.Companion;
using PlayMap.Net.Http;

namespace PlayMap.Net.Wire;

/// <summary>One connection's life on the line wire (docs/WIRE.md "A connection's life"). Lines run one
/// at a time and are answered in the order they came; the session's writer is its only voice. While a paired peer's line runs the
/// session reads on (<see cref="LineTurns{T}"/>), so the node hears a make-safe line that waits and holds the air for it
/// (<see cref="MakeSafe"/>), and a PING that carries a request id is answered at once, so the peer's link does not drop behind a slow
/// line. When the connection is lost what was heard still runs, in its order; a door the node closes itself runs nothing more.
/// Pairing is the connection's: a proof answers this connection's nonce, a nonce answers one proof, and the token
/// a proof matched is compared with the node's token on every verb (a new token unpairs at once). On every channel the greeting
/// STATE is the node's, said once a connection and only to a paired one: it is owed from HELLO and said at the first of these — at
/// once when the connection is paired and no line of it waits behind its HELLO, right after "OK paired" or "OK open", or right before
/// the answer to the first line of a paired connection that is not a handshake word (HELLO, NONCE, AUTH, AUTH-PROOF, PING, LINK's two
/// forms) — so a dialler that discards what it hears before its handshake ends (Show Bus 1.3 §13.6.3) has nothing to discard, and
/// nothing is pushed to a connection that has not been greeted. A greeting whose STATE faults as it is written is no second answer to
/// the line it follows: the connection is greeted all the same, and its STATE is the next push that can be written. Whether a line waits behind HELLO is read as the next read is asked,
/// never waited for (a line the session skips unanswered, blank or a peer's own answer, is no line): a dialler whose next line is
/// not in yet is greeted as a listener is. On the web port's line channel (a
/// WebSocket) nothing but NONCE, HELLO, AUTH-PROOF and PING is answered until it pairs, plain AUTH is never taken, and wrong proofs
/// count against the address in the web port's ledger. On TCP, plain AUTH from another machine is refused, and when it carries the
/// node's own token it is reported as seen in clear.</summary>
internal sealed class WireSession : IAsyncDisposable
{
    private static readonly TimeSpan LastWordWait = TimeSpan.FromSeconds(2);

    /// <summary>A connection's greeting: not asked (no HELLO yet), owed from HELLO, owed to a dialler whose handshake came behind its
    /// HELLO (so it waits for the handshake's end), or said.</summary>
    private enum Greeting
    {
        None,
        Owed,
        Dialling,
        Said,
    }

    /// <summary>The desk's HELLO name: the desk role needs more than the name (<see cref="IsDesk"/>).</summary>
    public const string DeskName = "PlayMapDesk";

    /// <summary>The verbs a WebSocket line channel answers before it pairs (plain AUTH only to say it takes proofs): everything else
    /// waits for the proof.</summary>
    private static readonly HashSet<string> BeforePairing = new(StringComparer.Ordinal) { "NONCE", "HELLO", "AUTH-PROOF", "AUTH", "PING" };

    private readonly LineSessions _server;
    private readonly ILineChannel _channel;
    private readonly IPAddress? _remote;
    private readonly string _address;
    private readonly bool _loopback;
    private readonly string _id;
    private readonly bool _strict;
    private string _nonce = Pairing.NewNonce();
    private string _helloName = "";
    private volatile bool _saidHello;

    /// <summary>Where this connection's greeting STATE stands (the session's own thread only).</summary>
    private Greeting _greeting;

    /// <summary>A HELLO that made the greeting owed was just answered: the next read says whether a line waits behind it.</summary>
    private bool _afterHello;

    private volatile bool _registered;
    private readonly Lock _registerGate = new();

    /// <summary>The client table has heard this session is gone (under the register lock): nothing registers it again.</summary>
    private bool _gone;
    private string? _pairedToken;
    private int _wrong;
    private bool _close;
    private int _closeCode = 1000;
    private volatile bool _wantsState;
    private volatile bool _wantsContext;
    private volatile bool _wantsProject;
    private readonly TopicSubscriptions _topics = new();
    private readonly LineTurns<Turn> _turns;

    /// <summary>A line read; <paramref name="refusal"/> answers one the grammar refuses. With neither it is one the session skips
    /// unanswered: a blank one, or a peer's own answer, which is never a command (answering it would be matched to its next line).</summary>
    private sealed class Turn(WireLine? line, string? refusal, long readAtUnixMs, int chars) : LineTurn(line, readAtUnixMs, chars)
    {
        public string? Refusal => refusal;

        public bool IsSkipped => Line is null && refusal is null;
    }

    public WireSession(LineSessions server, ILineChannel channel, string id)
    {
        _server = server;
        _channel = channel;
        _remote = channel.Remote;
        _address = NetAddress.Text(_remote);
        _loopback = NetAddress.IsLoopback(_remote);
        _id = id;
        _strict = channel.Kind == "ws";
        var limits = server.Options.Limits;
        Writer = new LineWriter(channel.Output, limits.MaxQueuedReplies, TimeSpan.FromSeconds(limits.WriteSeconds), channel.Abort);
        _turns = new LineTurns<Turn>(ReadAsync, AnswersNow, RunLineAsync, server.Endpoint.Hear, Info, limits);
    }

    public LineWriter Writer { get; }

    public bool WantsState => _wantsState;

    public bool WantsContext => _wantsContext;

    public bool WantsProject => _wantsProject;

    /// <summary>May run a mutating verb now: the node asks no token, the peer is trusted, or the token it proved is
    /// the node's token now.</summary>
    private bool Paired
    {
        get
        {
            var settings = _server.Settings;
            var token = Pairing.Normalise(settings.Token);
            return token.Length == 0
                || NetAddress.IsTrusted(_remote, settings)
                || (_pairedToken is not null && string.Equals(_pairedToken, token, StringComparison.Ordinal));
        }
    }

    /// <summary>Who this is for the command router and the journal. A name is a claim, and a claim only narrows: "Companion:…"
    /// is a controller; "Stagewatch" is Stagewatch's VT link; an address on the trusted list that never said hello is a Patterns
    /// "Lines" device; "PlayMapDesk" is the desk only when <see cref="IsDesk"/> holds; anything else is the door's own transport.</summary>
    private SessionInfo Info()
    {
        var transport = _helloName switch
        {
            DeskName when IsDesk() => "desk",
            "Stagewatch" => "stagewatch",
            var n when IsCompanionName(n) => "companion",
            _ when !_saidHello && NetAddress.IsListed(_remote, _server.Settings) => "patterns-device",
            _ => _strict ? "ws" : "wire",
        };
        return new SessionInfo(_id, transport, _address, _loopback, _helloName, Paired);
    }

    /// <summary>"Companion" or "Companion:&lt;label&gt;".</summary>
    public static bool IsCompanionName(string name) =>
        name == "Companion" || name.StartsWith("Companion:", StringComparison.Ordinal);

    /// <summary>The desk is the operator, so its role comes from what a client cannot simply claim: the HELLO name on the TCP wire
    /// (never the web port), and the node's token proved on this connection (AUTH-PROOF, or plain AUTH from this machine) — trust
    /// of an address alone never makes a desk — from this machine or from an address the node lists as a desk
    /// (<see cref="CompanionSettings.DeskAddresses"/>). A node that asks no token has no secret to prove, so there only this
    /// machine's desk is the desk.</summary>
    private bool IsDesk()
    {
        if (_strict || _helloName != DeskName)
            return false;
        var settings = _server.Settings;
        var token = Pairing.Normalise(settings.Token);
        if (token.Length == 0)
            return _loopback;
        return ProvedToken() && (_loopback || IsDeskAddress(_remote, settings));
    }

    /// <summary>The node's token now was proved on this connection (trust of the address is not proof).</summary>
    private bool ProvedToken()
    {
        var token = Pairing.Normalise(_server.Settings.Token);
        return token.Length > 0 && _pairedToken is not null && string.Equals(_pairedToken, token, StringComparison.Ordinal);
    }

    private static bool IsDeskAddress(IPAddress? remote, NodeSettings settings)
    {
        if (remote is null || settings.Companion.DeskAddresses.IsDefaultOrEmpty)
            return false;
        var a = NetAddress.Normal(remote);
        foreach (var t in settings.Companion.DeskAddresses)
            if (IPAddress.TryParse(t.Trim(), out var desk) && NetAddress.Normal(desk).Equals(a))
                return true;
        return false;
    }

    /// <summary>Tells the node's client table who this is now (after HELLO, and after pairing changes what it may do).</summary>
    private void Register()
    {
        if (_server.Endpoint is not IClientRegistry registry)
            return;
        // The session's own thread and a settings refresh can register at once: one at a time, each reading the settings as they are
        // when it tells the table, so the last told is the newest. A refresh that took the session from the door's table as it ended
        // comes after its going, and tells the table nothing.
        lock (_registerGate)
        {
            if (!_saidHello || _gone)
                return;
            registry.Hello(Info(), _channel.Kind);
            _registered = true;
        }
    }

    /// <summary>The node's settings changed (a new token unpairs, a desk address is listed or not): the client table hears who this
    /// session is now, so STATE never shows a pairing the session no longer has.</summary>
    public void Refresh()
    {
        if (_registered)
            Register();
    }

    public void Abort() => _channel.Abort();

    /// <summary>The door is stopping: a WebSocket hears 1001, a TCP connection is cut.</summary>
    public async Task StopAsync()
    {
        await _channel.CloseAsync(1001, "the node is stopping");
        if (!_strict)
            _channel.Abort();   // TCP has no close words: the reader wakes on the cut
    }

    public async Task RunAsync(CancellationToken ct)
    {
        if (!Paired)
            Writer.Say("NONCE " + _nonce);
        while (!_close && (!_turns.IsEmpty || (!ct.IsCancellationRequested && !Writer.Closed)))
        {
            if (Writer.Closed)
                _turns.Lose();   // nobody is left to answer: what was heard runs, and no more is read
            var behindHello = _afterHello;
            _afterHello = false;
            if (behindHello && _turns.IsQuiet(ct))
            {
                behindHello = false;
                GreetIfPaired();   // nothing waits behind HELLO: a listener, greeted now
            }
            // The answers of lines that waited can all be ready at once: they are said as the peer reads them.
            if (!_turns.IsEmpty)
                await _turns.WhileReadingAsync(Writer.RoomAsync(), ct);
            Turn? turn;
            try
            {
                turn = await _turns.NextAsync(ct);
            }
            catch (InvalidDataException ex)
            {
                // A line that never ends is not a command: said once, and the door closed.
                Writer.Say(WireGrammar.Err(null, ex.Message + " — the wire's lines are commands, and this one was not; closed"));
                turn = null;
            }
            if (turn is null)
            {
                await Writer.FlushAsync(LastWordWait);   // a peer that closed its side may still read its last answers
                return;
            }
            if (turn.IsSkipped)
                Skipped(behindHello);
            else
                await HandleAsync(turn, ct);
        }
        if (_close)
        {
            await Writer.FlushAsync(LastWordWait);
            await _channel.CloseAsync(_closeCode, "closed");
        }
    }

    private async Task<Turn?> ReadAsync(CancellationToken ct)
    {
        if (await _channel.ReadLineAsync(ct) is not { } raw)
            return null;
        var readAt = _server.Wall.UnixMs;
        if (string.IsNullOrWhiteSpace(raw) || IsPeerReply(raw.TrimStart()))
            return new Turn(null, null, readAt, raw.Length);
        if (!WireGrammar.TryParse(raw, out var line, out var error))
            return new Turn(null, WireGrammar.Err(error!.RequestId, error.Reason), readAt, raw.Length);
        return new Turn(line.Verb is "OK" or "ERR" or "ERROR" ? null : line, null, readAt, raw.Length);
    }

    private bool AnswersNow(Turn turn)
    {
        if (turn.Line is { Verb: "PING", RequestId: { } id } ping)
            Ping(ping, id, turn.ReadAtUnixMs);
        else
            return turn.IsSkipped;
        return true;
    }

    /// <summary>A line through the node's one gate as this connection's session now; Patterns' fact goes past the command path.</summary>
    private async Task<CommandReply> RunLineAsync(Turn turn, CancellationToken ct)
    {
        var session = Info();
        return FactLines.IsFact(turn.Line!) ? await _server.Runner.HandleGuardedAsync(turn.Line!, session, ct)
            : await _server.Runner.RunAsync(turn.Line!, session, ct, turn.ReadAtUnixMs);
    }

    private async Task HandleAsync(Turn turn, CancellationToken ct)
    {
        if (turn.Line is not { } line)
        {
            GreetIfPaired();   // a line that is not one is no handshake word
            Writer.Say(turn.Refusal!);
            return;
        }
        if (_greeting is Greeting.Owed or Greeting.Dialling)
        {
            if (!IsHandshake(line))
                GreetIfPaired();   // the handshake is over: the greeting comes before this line's answer
            else if (_greeting == Greeting.Owed)
                _greeting = Greeting.Dialling;
        }
        if (FactLines.IsFact(line))
        {
            // A fact is taken in from a paired peer and never answered, whatever the endpoint makes of it.
            if (Paired)
                await _turns.AnswerAsync(turn, ct);
            return;
        }
        var id = line.RequestId;
        if (_strict && !Paired && !BeforePairing.Contains(line.Verb))
        {
            // The web port's line channel skips the web's token check, so until it pairs it answers only what pairing needs.
            Writer.Say(WireGrammar.Err(id, WireWords.NotPaired));
            return;
        }
        try
        {
            if (!HandleSession(line, id, turn.ReadAtUnixMs))
            {
                var reply = await _turns.AnswerAsync(turn, ct);
                if (reply is not null && CommandRunner.WireLineFor(id, reply) is { } text)
                    Writer.Say(text);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A session verb that faults (the endpoint's STATE threw under SUBSCRIBE) is that line's, as any verb's is: it faulted before
            // its answer was said, so this is its one answer.
            Writer.Say(CommandRunner.WireLineFor(id, _server.Runner.Fault(ex, Info()))!);
        }
    }

    /// <summary>The verbs the connection answers itself; false for everything the command path runs.</summary>
    private bool HandleSession(WireLine line, string? id, long readAt)
    {
        switch (line.Verb)
        {
            case "PING":
                Ping(line, id, readAt);
                return true;
            case "NONCE":
                _nonce = Pairing.NewNonce();
                Writer.Say(WireGrammar.Ok(id, _nonce));
                return true;
            case "HELLO":
                _helloName = Pairing.HelloName(line.RestAfter(1));
                _saidHello = true;
                Writer.Say(WireGrammar.Ok(id));
                if (_greeting == Greeting.None)
                {
                    // The greeting is owed from the first HELLO and said once (see the class comment for when).
                    _greeting = Greeting.Owed;
                    _afterHello = true;
                }
                if (!_strict && _helloName == DeskName && Paired && !ProvedToken() && Pairing.Normalise(_server.Settings.Token).Length > 0)
                {
                    // Trusted by address, so no NONCE came at connect; the desk role needs the token proved, so it is asked for now
                    // (the desk proves at once instead of waiting to fall back on plain AUTH).
                    Writer.Say("NONCE " + _nonce);
                }
                Register();
                return true;
            case "AUTH-PROOF":
                Authenticate(line, id, proof: true);
                return true;
            case "AUTH":
                Authenticate(line, id, proof: false);
                return true;
            case "SUBSCRIBE":
                Subscribe(line, id);
                return true;
            default:
                return false;
        }
    }

    private static bool IsPeerReply(string t) =>
        Starts(t, "OK") || Starts(t, "ERR") || Starts(t, "ERROR");

    private static bool Starts(string t, string word) =>
        t.StartsWith(word, StringComparison.Ordinal) && (t.Length == word.Length || t[word.Length] == ' ');

    /// <summary>"OK PONG t1 t2 t3": t2 when the line was read, t3 stamped by the writer as the answer leaves.</summary>
    private void Ping(WireLine line, string? id, long readAt)
    {
        if (!CommandRunner.TryStamp(line.Word(1), out var t1))
        {
            Writer.Say(WireGrammar.Ok(id, "PONG"));
            return;
        }
        var wall = _server.Wall;
        Writer.Say(() => WireGrammar.Ok(id, CommandRunner.PongWords(t1, readAt, wall.UnixMs)));
    }

    private void Authenticate(WireLine line, string? id, bool proof)
    {
        var token = Pairing.Normalise(_server.Settings.Token);
        if (token.Length == 0)
        {
            AnswerAndGreet(WireGrammar.Ok(id, WireWords.Open));
            return;
        }
        if (_server.LockedOut?.Invoke(_address) == true)
        {
            // The address spent its wrong tokens on this door: the proof is not even looked at.
            Writer.Say(WireGrammar.Err(id, WireWords.TooManyWrongTokens + " — closed"));
            _closeCode = WebSocketLineChannel.WrongProofsClose;
            _close = true;
            return;
        }
        bool right;
        if (proof)
        {
            right = Pairing.Verify(token, _nonce, _helloName, line.Word(1));
            _nonce = Pairing.NewNonce();   // a nonce answers one proof, right or wrong
        }
        else
        {
            if (_strict || !(_loopback && _server.Options.PlainAuthOnLoopback))
            {
                // Plain AUTH from another machine is refused; when it carries the node's own token on TCP, the node is told, because the
                // token crossed the network in clear.
                if (!_strict && _server.Options.SeenInClear is { } seen && ClearSighting.IsNodeToken(line.RestAfter(1), _server.Settings))
                    seen(new ClearSighting(_address, ClearSighting.Wire));
                Writer.Say(WireGrammar.Err(id, WireWords.UseProof));
                return;
            }
            right = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(Pairing.Normalise(line.RestAfter(1))));
        }
        if (right)
        {
            _pairedToken = token;
            _wrong = 0;
            AnswerAndGreet(WireGrammar.Ok(id, WireWords.Paired));
            Register();
            return;
        }
        _server.WrongProof?.Invoke(_address);
        if (++_wrong >= _server.Options.Limits.WrongProofsBeforeClose)
        {
            Writer.Say(WireGrammar.Err(id, WireWords.WrongToken + " — closed"));
            _closeCode = WebSocketLineChannel.WrongProofsClose;
            _close = true;
            _server.Log.LogWarning("The line wire closed a connection from {Address} after {Count} wrong tokens.", _address, _wrong);
            return;
        }
        Writer.Say(WireGrammar.Err(id, WireWords.WrongToken));
        if (proof && !Paired)
            Writer.Say("NONCE " + _nonce);
    }

    /// <summary>The answer of a line that pairs (null when nothing is to be answered), then the greeting STATE a HELLO made owed, if it still
    /// is: said once, and from here on the connection hears STATE's pushes. STATE is read before anything is said. One that faults takes
    /// nothing from the answer, which is as true without it: the fault is counted and logged, and STATE comes as a push.</summary>
    private void AnswerAndGreet(string? answer)
    {
        if (_greeting is not (Greeting.Owed or Greeting.Dialling))
        {
            if (answer is not null)
                Writer.Say(answer);
            return;
        }
        _greeting = Greeting.Said;
        _server.Open(PushKind.State, () =>
        {
            string? state = null;
            try
            {
                state = "STATE " + _server.Endpoint.State().Json;
            }
            catch (Exception ex)
            {
                _server.Runner.Fault(ex, Info());
            }
            _wantsState = true;
            if (answer is not null)
                Writer.Say(answer);
            if (state is not null)
                Writer.SayPush(PushKind.State, state);
            else
                _server.OweState();
        });
    }

    /// <summary>The greeting, said now if it is owed and the connection is paired.</summary>
    private void GreetIfPaired()
    {
        if (Paired)
            AnswerAndGreet(null);
    }

    /// <summary>A subscription begun: what it pushes is read before its OK, so one that faults has said nothing and changed nothing, and its
    /// one answer is the fault; then it is wanted, and the OK and the first push are said with none between them.</summary>
    private void Begin(string? id, string words, PushKind kind, Func<string> first, Action want) => _server.Open(kind, () =>
    {
        var line = first();
        want();
        Writer.Say(WireGrammar.Ok(id, words));
        Writer.SayPush(kind, line);
    });

    /// <summary>A line skipped unanswered right behind an owed HELLO leaves the question of a listener open for the next read.</summary>
    private void Skipped(bool behindHello)
    {
        if (behindHello && _greeting == Greeting.Owed)
            _afterHello = true;
    }

    /// <summary>A word of the handshake a dialler may say between its HELLO and the end of its pairing: HELLO, NONCE, AUTH,
    /// AUTH-PROOF, PING, and LINK in 13.6.4's two forms (<c>LINK &lt;offer&gt; …</c>, <c>LINK PROOF …</c>), never the node's own
    /// <c>LINK STAGEWATCH</c> or <c>LINK PATTERNS</c>.</summary>
    private static bool IsHandshake(WireLine line) => line.Verb switch
    {
        "HELLO" or "NONCE" or "AUTH" or "AUTH-PROOF" or "PING" => true,
        "LINK" => line.WordUpper(1) == "PROOF" || (line.Word(1).Length > 0 && line.Word(1).All(char.IsAsciiDigit)),
        _ => false,
    };

    private void Subscribe(WireLine line, string? id)
    {
        switch (line.WordUpper(1))
        {
            case "STATE":
                Begin(id, "subscribed state", PushKind.State, () => "STATE " + _server.Endpoint.State().Json, () => _wantsState = true);
                return;
            case "CONTEXT":
                Begin(id, "subscribed context", PushKind.Context, () => "CONTEXT " + _server.Endpoint.Context(), () => _wantsContext = true);
                return;
            case "PROJECT":
                Begin(id, "subscribed project", PushKind.Project, _server.ProjectLine, () => _wantsProject = true);
                return;
            case "OFF":
                _wantsState = false;
                _wantsContext = false;
                _wantsProject = false;
                _topics.Dispose();
                Writer.Say(WireGrammar.Ok(id, "pushes off"));
                return;
            case "":
                Writer.Say(WireGrammar.Err(id, WireWords.Subscribe));
                return;
            default:
                // A package's topic (INDEX, EVENTS, ANCHORS …), asked of the endpoint.
                Writer.Say(_topics.TryOpen(_server.Endpoint, line.Word(1), line.Words.Skip(2).ToList(), Info(), t => new WireTopicSink(Writer, t), out var words)
                    ? WireGrammar.Ok(id, "subscribed " + words.ToLowerInvariant())
                    : WireGrammar.Err(id, words));
                _topics.Release();
                return;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _turns.Dispose();
        _topics.Dispose();
        // Under the register lock: a registration under way ends before the table hears the session is gone, and none comes after.
        lock (_registerGate)
        {
            _gone = true;
            if (_registered && _server.Endpoint is IClientRegistry registry)
                registry.Gone(_id);
        }
        await Writer.DisposeAsync();
    }
}
