using System.Diagnostics.CodeAnalysis;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;

namespace PlayMap.Net.Commands;

/// <summary>One thing a connection sent: the line it carries (null when it is no line to run), when it was read and how long it was.</summary>
internal abstract class LineTurn(WireLine? line, long readAtUnixMs, int chars)
{
    public WireLine? Line => line;

    /// <summary>When the transport read it (a PING's t2).</summary>
    public long ReadAtUnixMs => readAtUnixMs;

    public int Chars => chars;

    /// <summary>The ticket of a make-safe line read while others run or wait: over once its turn is, whether it ran or not.</summary>
    public HeldLine? Ticket { get; set; }
}

/// <summary>What a connection sends, read while its lines run: every line runs once, one at a time, in the order they came, and is
/// answered in that order. Reading ahead makes nothing run early: it lets the node hear a make-safe line that waits, and hold the air for it
/// (<see cref="HeldLine"/>). What waits is bounded: past the limit no more is read until a line is answered. When the connection is lost
/// what was heard still runs, in its order. Used by its session's one flow only, which disposes it at the session's end.</summary>
/// <param name="read">Reads the next thing sent; null at the connection's end.</param>
/// <param name="answersNow">Whether something read behind others was answered at once, or is nothing to answer: it waits for no turn.</param>
/// <param name="run">Runs a line through the connection's own gate.</param>
/// <param name="hear">Tells the node of a make-safe line that waits.</param>
/// <param name="session">Who the connection is now.</param>
/// <param name="limits">How much may wait. A peer that is not paired has nothing read ahead.</param>
internal sealed class LineTurns<T>(Func<CancellationToken, Task<T?>> read, Func<T, bool> answersNow,
    Func<T, CancellationToken, Task<CommandReply>> run, Action<HeldLine> hear, Func<SessionInfo> session, WireLimits limits) : IDisposable
    where T : LineTurn
{
    private readonly Queue<T> _waiting = new();
    private readonly HeldTickets _tickets = new();
    private long _chars;
    private bool _lost;
    private T? _turn;

    /// <summary>The read under way or not yet taken in, at most one; its end (null, or a fault) stays for the turn it comes to.</summary>
    private Task<T?>? _reading;

    public bool IsEmpty => _waiting.Count == 0;

    /// <summary>The make-safe lines heard whose turns are not over.</summary>
    public int Held => _tickets.Open;

    /// <summary>True when nothing sent is in yet: nothing waits, and the read under way (started here) has not ended.</summary>
    public bool IsQuiet(CancellationToken ct) => _waiting.Count == 0 && !(_reading ??= read(ct)).IsCompleted;

    /// <summary>The next thing sent, once the one before it is answered; null at the connection's end.</summary>
    public async Task<T?> NextAsync(CancellationToken ct)
    {
        _turn?.Ticket?.Dispose();   // answered without being run: its turn is over all the same
        _turn = null;
        // What has arrived already is taken in first, so a make-safe line in it is heard now.
        while (_waiting.Count > 0 && ReadsOn(ct) && _reading.IsCompleted)
        {
            if (!await TakeInAsync(ct))
                break;
        }
        if (_waiting.TryDequeue(out var next))
        {
            _chars -= next.Chars;
        }
        else
        {
            if (_lost)
                return null;
            next = await (_reading ??= read(ct));
            _reading = null;
        }
        _turn = next;
        return next;
    }

    /// <summary>The answer of a line whose turn has come; the connection is read meanwhile. A line begun while the connection stands runs
    /// on <paramref name="ct"/>, and is null when it was cancelled with it: there is nobody to answer. One begun after the connection was
    /// lost runs to its end.</summary>
    public async Task<CommandReply?> AnswerAsync(T turn, CancellationToken ct)
    {
        turn.Ticket?.Begin();
        try
        {
            var answer = run(turn, IsLost(ct) ? CancellationToken.None : ct);
            await WhileReadingAsync(answer, ct);
            return await answer;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            turn.Ticket?.Dispose();
        }
    }

    /// <summary>Waits for <paramref name="task"/>, never throwing its fault, and reads the connection meanwhile.</summary>
    public async Task WhileReadingAsync(Task task, CancellationToken ct)
    {
        while (!task.IsCompleted && ReadsOn(ct))
        {
            if (await Task.WhenAny(task, _reading) == _reading && !await TakeInAsync(ct))
                break;
        }
        await Task.WhenAny(task);
    }

    /// <summary>The connection is lost, whatever its reader still waits for: what was heard is run, and nothing more is read.</summary>
    public void Lose() => _lost = true;

    /// <summary>The session has ended: every line of it still held for is let go, and a read left under way is seen to its end.</summary>
    public void Dispose()
    {
        _tickets.Dispose();
        if (_reading is { } last)
            _ = SeenAsync(last);
    }

    /// <summary>Waits for a read to end, and takes its fault if it has one.</summary>
    private static async Task SeenAsync(Task last)
    {
        await Task.WhenAny(last);
        _ = last.Exception;
    }

    /// <summary>Lost, cancelled, or read to its end.</summary>
    private bool IsLost(CancellationToken ct) => _lost || ct.IsCancellationRequested
        || _reading is { IsCompleted: true, IsCompletedSuccessfully: false } or { IsCompletedSuccessfully: true, Result: null };

    [MemberNotNullWhen(true, nameof(_reading))]
    private bool ReadsOn(CancellationToken ct)
    {
        if (_waiting.Count >= limits.MaxWaitingLines || _chars >= limits.MaxWaitingChars || _lost || !session().Paired)
            return false;
        _reading ??= read(ct);
        return true;
    }

    /// <summary>Takes in what was read behind others; false at the connection's end.</summary>
    private async Task<bool> TakeInAsync(CancellationToken ct)
    {
        if (!_reading!.IsCompletedSuccessfully || await _reading is not { } next)
            return false;
        _reading = null;
        if (answersNow(next))
            return true;
        if (next.Line is { } line && _tickets.Hear(line, session()) is { } ticket)
        {
            next.Ticket = ticket;
            hear(ticket);
        }
        _waiting.Enqueue(next);
        _chars += next.Chars;
        return true;
    }
}
