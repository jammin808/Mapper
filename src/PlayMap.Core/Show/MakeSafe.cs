using System.Collections.Immutable;
using System.Globalization;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;

namespace PlayMap.Core.Show;

/// <summary>Which lines make the room safe. Every line runs once, in its turn, in the order its sender sent it; while one of these waits
/// for a slow line before it, the node lays a hold over the air (<see cref="AirHold"/>) that makes the room at least as dark, or as still,
/// as the line will. A hold is read by what draws and sounds the air, never by what decides what a line does.</summary>
public static class MakeSafe
{
    /// <summary>How long a make-safe line waits for its turn before the hold is laid: a burst that has run by then never blinks, and a
    /// press behind a slow line is not felt as late.</summary>
    public const int TurnWaitMs = 100;

    /// <summary>The most lines of one reader (a connection, or all control input together) that hold the air at a time. One past it lays
    /// nothing and runs in its turn, but a line that darkens takes the place of the oldest that only keeps the picture (<see
    /// cref="Stills"/>).</summary>
    public const int MostHeld = 16;

    /// <summary>How long the light takes to come back once a hold is let go over an air that is not dark itself.</summary>
    public const int ReturnMs = 500;

    /// <summary>How long a hold stays past the instant the air itself is dark, so the frames drawn ahead of the lane are dark too.</summary>
    public const int ReturnAfterMs = 100;

    /// <summary>How long a hold over a projector's picture stays once the projector has answered that its shutter is closed: the answer
    /// says what the blades were asked, not that they have closed. A guess until it is measured (docs/round3/PLAN.md §7).</summary>
    public const int ShutterBladesMs = 1000;

    /// <summary>The longest a hold waits for a panic's projectors or its effects to answer after its line's turn.</summary>
    public const int AnswerMs = 30_000;

    /// <summary>True for a line the air may be held for while it waits: PANIC in every form but CLEAR and SET, BLACKOUT and FREEZE to on or
    /// toggled, MASTER 0, a projector's shutter closed. What fires one of these at second hand (a cue, a macro, an approval, an injected
    /// input) is none of them, nor is a Patterns desk's own unanswered fact (BLACKOUT 1).</summary>
    public static bool Holds(WireLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (VerbCatalog.Match(line) is not { } m)
            return false;
        var word = line.Word(m.Words);
        return m.Spec.Name switch
        {
            "PANIC" => word.Length == 0 || word.ToUpperInvariant() is "ON" or "ALL" or "FADE" or "AT" or "HERE" || PanicMath.TryParse(word, out _),
            "BLACKOUT" => (IsOn(word) || IsToggle(word)) && !IsPatternsBlack(line),
            "FREEZE" => IsOn(word) || IsToggle(word),
            "MASTER" => double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var level) && level == 0,
            "DEVICE SHUTTER" => line.Word(m.Words + 1).ToUpperInvariant() is "CLOSE" or "CLOSED",
            _ => false,
        };
    }

    /// <summary>True for a line that keeps the picture as it is and leaves the light on, by its own words: FREEZE, PANIC FREEZE, PANIC
    /// FX-OFF.</summary>
    public static bool Stills(WireLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (VerbCatalog.Match(line) is not { } m)
            return false;
        return m.Spec.Name switch
        {
            "FREEZE" => true,
            "PANIC" => PanicMath.TryParse(line.Word(m.Words), out var outcome) && outcome is PanicOutcome.Freeze or PanicOutcome.FxOff,
            _ => false,
        };
    }

    /// <summary>A switch's word for the other way round.</summary>
    public static bool IsToggle(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return word.Equals("TOGGLE", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOn(string word) => word.ToUpperInvariant() is "ON" or "TRUE" or "1";

    /// <summary>A Patterns desk's black as it tells it (no request id): a fact, held apart from the node's own blackout.</summary>
    private static bool IsPatternsBlack(WireLine line) => line is { RequestId: null, Verb: "BLACKOUT", Count: 2 } && line.Word(1) == "1";
}

/// <summary>A make-safe line's ticket, from being heard until its turn is over. Its reader begins it and lets it go; the node's lane lays
/// the hold. A hold not laid before the turn begins is never laid, and one laid stays until the ticket is let go, which its reader does in
/// a <c>finally</c> however the turn ended. Every step is one interlocked word, so the lane and the reader need no lock and nothing is
/// posted that could be lost.</summary>
public sealed class HeldLine : IDisposable
{
    private const int Heard = 0;
    private const int Begun = 1;
    private const int Laid = 2;
    private const int Over = 3;

    private readonly HeldTickets? _of;
    private int _state;

    /// <summary>A ticket of no reader's count (a test that hears a line by hand).</summary>
    public HeldLine(WireLine line, SessionInfo session)
        : this(line, session, null)
    {
    }

    internal HeldLine(WireLine line, SessionInfo session, HeldTickets? of)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(session);
        (Line, Session, _of) = (line, session, of);
    }

    public WireLine Line { get; }

    public SessionInfo Session { get; }

    /// <summary>The line's turn is over, or it will never have one.</summary>
    public bool IsOver => Volatile.Read(ref _state) == Over;

    /// <summary>The line still waits for its turn and nothing holds the air for it yet.</summary>
    public bool IsWaiting => Volatile.Read(ref _state) == Heard;

    /// <summary>True for the ticket of this line, not over yet.</summary>
    public bool IsHeardAs(WireLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return !IsOver && string.Equals(Line.Raw, line.Raw, StringComparison.Ordinal);
    }

    /// <summary>The line's turn begins: a hold not laid by now is not laid.</summary>
    public void Begin() => Interlocked.CompareExchange(ref _state, Begun, Heard);

    /// <summary>True when the hold may be laid: the line still waited for its turn.</summary>
    public bool TryLay() => Interlocked.CompareExchange(ref _state, Laid, Heard) == Heard;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _state, Over) != Over)
            _of?.Left(this);
    }
}

/// <summary>One reader's tickets: at most so many open at a time, the darkening ones before the stilling, and none once the reader has
/// ended.</summary>
public sealed class HeldTickets(int most = MakeSafe.MostHeld) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly List<HeldLine> _open = [];
    private bool _ended;

    /// <summary>The tickets not over yet.</summary>
    public int Open
    {
        get
        {
            lock (_gate)
                return _open.Count;
        }
    }

    /// <summary>A ticket for a line heard while another of its reader's still runs or waits; null for a line that holds nothing, past the
    /// reader's most, and once the reader has ended. A line that darkens is past the most only when nothing but such lines are open: until
    /// then the oldest stilling one's ticket is let go for it, its line running in its turn as ever.</summary>
    public HeldLine? Hear(WireLine line, SessionInfo session)
    {
        if (!MakeSafe.Holds(line))
            return null;
        HeldLine? gives = null;
        HeldLine ticket;
        lock (_gate)
        {
            if (_ended)
                return null;
            if (_open.Count >= most)
            {
                gives = MakeSafe.Stills(line) ? null : _open.Find(t => MakeSafe.Stills(t.Line));
                if (gives is null)
                    return null;
                _open.Remove(gives);
            }
            ticket = new HeldLine(line, session, this);
            _open.Add(ticket);
        }
        gives?.Dispose();
        return ticket;
    }

    internal void Left(HeldLine ticket)
    {
        lock (_gate)
            _open.Remove(ticket);
    }

    /// <summary>The reader has ended: what it still holds is let go.</summary>
    public void Dispose()
    {
        HeldLine[] open;
        lock (_gate)
        {
            _ended = true;
            open = [.. _open];
        }
        foreach (var ticket in open)
            ticket.Dispose();
    }
}

/// <summary>What a hold does to the outputs it covers, a pure function of show time: a level that comes down (and, once let go, up again),
/// or a stillness.</summary>
/// <param name="Outputs">The outputs it covers or, with <paramref name="Others"/>, the only ones it does not: an output added while it lies
/// is covered then.</param>
/// <param name="Down">The level coming down from the hold's start; a stillness has the start alone.</param>
/// <param name="Up">The level coming back once the hold is let go; null while it stays.</param>
/// <param name="Still">The picture is kept as it is.</param>
/// <param name="Silent">The sound follows the level.</param>
/// <param name="Black">It stands for a blackout, under which nothing is drawn over the picture either.</param>
public readonly record struct AirHold(ImmutableArray<string> Outputs, bool Others, AirFade Down, AirFade? Up, bool Still, bool Silent, bool Black)
{
    public static AirHold Dark(ImmutableArray<string> outputs, bool others, long startNs, long fadeNs, bool silent, bool black = false) =>
        new(outputs, others, new AirFade(1, 0, startNs, Math.Max(0, fadeNs)), null, false, silent, black);

    public static AirHold Kept(ImmutableArray<string> outputs, bool others, long startNs) =>
        new(outputs, others, new AirFade(1, 1, startNs, 0), null, true, false, false);

    public bool Covers(string outputId)
    {
        foreach (var id in Outputs)
        {
            if (string.Equals(id, outputId, StringComparison.Ordinal))
                return !Others;
        }
        return Others;
    }

    public float Level(long leaderNs) => Up is { } up && leaderNs >= up.StartLeaderNs ? up.At(leaderNs) : Down.At(leaderNs);

    /// <summary>From its start on, until it is up again.</summary>
    public bool Lies(long leaderNs) => leaderNs > Down.StartLeaderNs && !IsUp(leaderNs);

    /// <summary>Let go, and the light back.</summary>
    public bool IsUp(long leaderNs) => Up is { } up && up.Settled(leaderNs);

    /// <summary>The hold with its instants moved by a step of the show clock.</summary>
    public AirHold Stepped(long deltaNs) => this with
    {
        Down = Down with { StartLeaderNs = Down.StartLeaderNs + deltaNs },
        Up = Up is { } up ? up with { StartLeaderNs = up.StartLeaderNs + deltaNs } : null,
    };
}
