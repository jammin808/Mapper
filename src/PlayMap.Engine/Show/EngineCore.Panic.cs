using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;
using PlayMap.Devices.Commands;
using PlayMap.Devices.Manager;
using PlayMap.Engine.Devices;
using PlayMap.Engine.Playback;
using PlayMap.Engine.Show;
using PlayMap.Render.Engine;

namespace PlayMap.Engine;

/// <summary>PANIC, PANIC CLEAR, PANIC SET and MASTER. Every level is a fade on the show clock (<see cref="AirFade"/>), so a dropped
/// frame heals and every node fades on the same frames; the render thread reads <see cref="AirLevels"/>, built on the lane once
/// per change. A panic's transport outcome (pause, rewind, next) lands at its fade's end, at that instant on the show clock, and
/// holds whatever drives the playlist (a timecode chase lets go first); a second PANIC while a fade runs is the hard stop. PANIC is
/// never refused for a paired person. While a line that makes the room safe waits for its turn behind a slow one, the air is held for it
/// (<see cref="MakeSafe"/>): the levels say so, and nothing that decides what a line does reads it.</summary>
public sealed partial class EngineCore
{
    private const long NsPerMs = 1_000_000;
    private ImmutableArray<AirReturn> _returns = [];
    private readonly List<PanicStep> _panicSteps = [];

    /// <summary>The line of each key a panic asked for last, or will at its instant: what STATE says of the key is that line's own stage, so
    /// a line that ends once another was asked for under its key has nothing left to say. Put and taken on the lane, read by any thread.</summary>
    private readonly ConcurrentDictionary<string, PanicSend> _panicLines = new(StringComparer.Ordinal);

    /// <summary>The way each key's lines go, one behind the other. The table is the lane's; a way keeps itself.</summary>
    private readonly Dictionary<string, PanicWay> _panicWays = new(StringComparer.Ordinal);

    /// <summary>By key, what the panic in force did that <c>PANIC CLEAR</c> has to take back. The lane's.</summary>
    private readonly Dictionary<string, PanicHeld> _panicHeld = new(StringComparer.Ordinal);

    private volatile IAirLevels? _levels;

    /// <summary>The air's own levels, without the holds.</summary>
    private IAirLevels? _airLevels;
    private bool _airSettledNoted = true;
    private long _panicSeq;
    private long _showTickedNs = long.MinValue;

    /// <summary>A transport outcome waiting for its fade's end: the playlist and what happens to it.</summary>
    private sealed record PanicStep(long AtLeaderNs, string PlaylistId, PanicOutcome Outcome);

    /// <summary>A panic's own line waiting for the panic's instant (PANIC … AT), and the outputs it is for.</summary>
    private sealed record PanicLine(long AtLeaderNs, string Text, string Key, ImmutableArray<string> Outputs);

    /// <summary>What a panic did to one key, until it is taken back: kept as it was pressed, whatever the outputs are in, or the devices
    /// belong to, since.</summary>
    private sealed class PanicHeld
    {
        /// <summary>The outputs still in the panic that asked for the key's line, sent or scheduled.</summary>
        public HashSet<string> Outputs { get; } = new(StringComparer.Ordinal);

        /// <summary>A line of it was sent, whatever came of it: there is something to take back.</summary>
        public bool Went { get; set; }

        /// <summary>The line sent last; null when none was, or by the node before it was started again.</summary>
        public PanicSend? Last { get; set; }
    }

    /// <summary>One line of a panic's own and how far it has come: scheduled, waiting for the one before it, sent, or what it ended
    /// as.</summary>
    private sealed class PanicSend(WireLine? line, string stage)
    {
        private readonly TaskCompletionSource _over = new();
        private volatile string _stage = stage;

        /// <summary>The line itself; null while it only waits for its instant.</summary>
        public WireLine? Line => line;

        public string Stage
        {
            get => _stage;
            set => _stage = value;
        }

        public bool IsAnswered => _stage is not ("scheduled" or "waiting" or "sent");

        public bool IsTaken => _stage is "applied" or "accepted";

        /// <summary>The row of the line that asked for it is written, so it may go (its way's).</summary>
        public bool MayGo { get; set; }

        /// <summary>The line that might go already and whose place this one took (its way's).</summary>
        public PanicSend? Replaces { get; set; }

        /// <summary>Ends with the line. Who waits goes on from where it ended, with no further hop.</summary>
        public Task Over => _over.Task;

        public void End() => _over.TrySetResult();
    }

    /// <summary>The way of one key's lines to its projector, or to the effects. One is under way at most, and what is under way is let end:
    /// a projector that has been sent a command may carry it out whatever becomes of the connection, and one that serves one controller at a
    /// time drops the next while it does. Each line has its place at the projector's door from the moment it may go, so polls and hands' commands that
    /// come later go behind it; let in, it asks here whether it is still the newest, and if not it gives way, and is never sent.
    /// Lines are asked for on the lane, in the panics' own order; they begin and end on any thread.</summary>
    private sealed class PanicWay
    {
        private readonly Lock _gate = new();
        private PanicSend? _underWay;
        private PanicSend? _next;

        /// <summary>A panic's line in its turn on the lane: from here on it is the next of its key, and one that has not begun gives way.</summary>
        public PanicSend Ask(WireLine line)
        {
            lock (_gate)
            {
                var replaced = _next is { MayGo: true } waited ? waited : null;
                return _next = new PanicSend(line, _underWay is null ? "sent" : "waiting") { Replaces = replaced };
            }
        }

        /// <summary>The row of the line that asked for <paramref name="line"/> is written. False when a later line has taken its place.</summary>
        public bool MayGo(PanicSend line)
        {
            lock (_gate)
            {
                line.MayGo = true;
                return ReferenceEquals(_next, line);
            }
        }

        /// <summary>The end <paramref name="line"/> waits for: that of the line before it. Null when none is under way, or the line has given way.</summary>
        public Task? Before(PanicSend line)
        {
            lock (_gate)
                return ReferenceEquals(_next, line) ? _underWay?.Over : null;
        }

        /// <summary><see cref="TryBegin"/> once the line before it has ended.</summary>
        public async Task<bool> BeginAsync(PanicSend line)
        {
            while (Before(line) is { } before)
                await before.ConfigureAwait(false);
            return TryBegin(line);
        }

        /// <summary>True once for each line, and only while no later one has taken its place: from here on it is under way.</summary>
        public bool TryBegin(PanicSend line)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_next, line) || _underWay is not null)
                    return false;
                (_underWay, _next) = (line, null);
                return true;
            }
        }

        /// <summary>The line under way has ended: the one that waits for it goes.</summary>
        public void End(PanicSend line)
        {
            lock (_gate)
            {
                _underWay = null;
                if (_next is { } next)
                    next.Stage = "sent";
            }
            line.End();
        }
    }

    /// <summary>What let go of a playlist (or will, at its step's instant) so a panic's transport outcome holds: the playlist and
    /// the words.</summary>
    private sealed record PanicRelease(string PlaylistId, string Words, long AtLeaderNs, bool Done);

    /// <summary>Whatever drives a playlist's transport besides a hand (wp2-control's timecode chase) lets go of it before a panic
    /// step moves it, so the step's outcome holds whatever drives the playlist. With <paramref name="commit"/> it lets go at
    /// <paramref name="atLeaderNs"/> (its owner's STATE says so, and nothing takes it back but its own verb); without, it only names
    /// what would let go. <paramref name="words"/> stays null when nothing else drives the playlist. On the lane.</summary>
    partial void ReleaseForPanic(Playlist list, PanicOutcome outcome, long atLeaderNs, bool commit, ref string? words);

    private readonly List<PanicLine> _panicLinesDue = [];

    /// <summary>The air's levels the render thread reads now (null: every output at full, nothing held or overridden).</summary>
    internal IAirLevels? AirLevelsNow => _levels;

    /// <summary>The leader instant the lane's last tick saw: every panic step and line due by then has run (any thread).</summary>
    internal long ShowTickedNs => Volatile.Read(ref _showTickedNs);

    /// <summary>The air's sound gain at a leader instant (master × panic), from the same fades as the picture; 0 while the node's
    /// fleet role keeps what it puts out beside its outputs off (a hot backup's sound would double its primary's, a fenced node's
    /// belongs to a show it no longer holds).</summary>
    public float AirAudioGain(long leaderNs) => NetworkAir == Core.Fleet.NetworkAir.Live ? _levels?.AudioGain(leaderNs) ?? 1f : 0f;

    /// <summary>An output's picture gain at a leader instant (master × panic × degrade).</summary>
    public float AirGain(string outputId, long leaderNs) => _levels?.Gain(outputId, leaderNs) ?? 1f;

    private CommandReply Panic(VerbCall c)
    {
        var p = Store.Project;
        var (at, atError) = TakeAt(c.Args);
        if (atError is not null)
            return CommandReply.Fail(atError);
        if (ReadPanicWords(c.Args, p, true, out var outcome, out var targets, out var fadeMs) is { } error)
            return CommandReply.Fail(error);
        var now = LeaderNowNs;
        var current = _air.Panic;
        if (current is not null && current.Outputs.Any(o => now < PanicMath.SettlesAt(o)))
            return HardPanic(current, targets, c.Session, now);
        var fresh = targets.Where(o => current is null || !current.Outputs.Any(x => x.OutputId == o.Id)).ToList();
        if (fresh.Count == 0)
            return CommandReply.Fail($"already in panic since {Seconds(current!.SinceUnixMs)} ({PanicMath.Json(current.Outcome)}) — PANIC CLEAR brings the air back");

        var rules = p.Show.Rules;
        // The panic lands at its AT instant (now when none is given), PanicLeadMs ahead on the show clock, so a group's members
        // fade on the same frames. A member's panic from its sync leader carries the leader's lead in its AT: it adds none of its own.
        var lead = c.Session.Transport == LeaderTransport ? 0 : rules.PanicLeadMs;
        var start = at!.Value + lead * NsPerMs;
        var notes = new List<string>();
        var entries = new List<OutputPanicAir>();
        foreach (var o in fresh)
        {
            var plan = p.Show.Panic.FirstOrDefault(x => x.OutputId == o.Id);
            var oc = outcome ?? plan?.Outcome ?? rules.DefaultOutcome;
            var ms = fadeMs ?? plan?.FadeMs ?? rules.DefaultFadeMs;
            entries.Add(PanicEntry(o, oc, ms, plan?.SafeLook, ReturnLevel(o.Id, start), start, notes));
        }
        var panic = current is null
            ? new PanicAir(outcome ?? entries[0].Outcome, c.Session.ClientName, Services.Wall.UnixMs, now, false, [.. entries], ++_panicSeq)
            : current with { Outputs = current.Outputs.AddRange(entries), Seq = ++_panicSeq };
        _returns = [.. _returns.Where(r => !entries.Any(e => e.OutputId == r.OutputId))];
        SetAir(a => a with { Panic = panic });
        var refused = new List<string>();
        var released = Releases(p, entries, SchedulePanicSteps(p, entries, now, refused));
        notes.AddRange(released.Select(ReleaseNote));
        notes.AddRange(refused);
        RunPanicLines(p, entries, start);
        RebuildLevels();
        RaiseEvent("panic", start, w =>
        {
            w.WriteString("outcome", PanicMath.Json(panic.Outcome));
            w.WriteBoolean("hard", false);
        });
        var word = outcome is { } o1 ? PanicMath.Word(o1) : "as planned";
        return CommandReply.Success(PanicReply(panic, entries, hard: false, notes, released),
            $"PANIC {word} on {Plural(entries.Count, "output")} by {c.Session.ClientName}{(notes.Count > 0 ? " — " + string.Join("; ", notes) : "")}");
    }

    /// <summary>One output's panic from now: its level fades from where it stands to black (SAFE: to black over half the fade, then
    /// the safe look up over the other half); FREEZE holds the picture; SHUTTER and FX-OFF leave the picture and act on devices
    /// and effects; HARD is black at once.</summary>
    private static OutputPanicAir PanicEntry(Output o, PanicOutcome oc, int ms, SourceRef? safe, float from, long now, List<string> notes)
    {
        var ns = Math.Clamp(ms, 0, 10_000) * NsPerMs;
        switch (oc)
        {
            case PanicOutcome.Safe when safe is { IsNone: false } look:
                var half = ns / 2;
                return new OutputPanicAir(o.Id, oc, Fade(from, 0, now, half), look, now + half, long.MaxValue);
            case PanicOutcome.Safe:
                notes.Add($"no safe look planned on {o.Name} — black instead (PANIC SET {o.Id} SAFE SAFE <source>)");
                return new OutputPanicAir(o.Id, PanicOutcome.Black, Fade(from, 0, now, ns), null, 0, long.MaxValue);
            case PanicOutcome.Hard:
                return new OutputPanicAir(o.Id, oc, new AirFade(0, 0, now, 0), null, 0, long.MaxValue);
            case PanicOutcome.Freeze or PanicOutcome.Shutter or PanicOutcome.FxOff:
                return new OutputPanicAir(o.Id, oc, new AirFade(from, from, now, 0), null, 0, long.MaxValue);
            default:
                return new OutputPanicAir(o.Id, oc, Fade(from, 0, now, ns), null, 0, long.MaxValue);
        }
    }

    /// <summary>The second press while a fade runs: every panicked output (and any newly named) black at once, every transport
    /// they show paused now, nothing left waiting for a fade's end.</summary>
    private CommandReply HardPanic(PanicAir current, List<Output> targets, SessionInfo session, long now)
    {
        var outputs = current.Outputs.Select(o => o with { Outcome = PanicOutcome.Hard, Level = new AirFade(0, 0, now, 0), Safe = null })
            .Concat(targets.Where(t => !current.Outputs.Any(o => o.OutputId == t.Id))
                .Select(t => new OutputPanicAir(t.Id, PanicOutcome.Hard, new AirFade(0, 0, now, 0), null, 0, long.MaxValue)))
            .ToImmutableArray();
        var panic = current with { Hard = true, Outputs = outputs, Seq = ++_panicSeq };
        _panicSteps.Clear();
        foreach (var due in _panicLinesDue)
            SendSystemLine(due.Text, due.Key);
        _panicLinesDue.Clear();
        _returns = [.. _returns.Where(r => !outputs.Any(o => o.OutputId == r.OutputId))];
        SetAir(a => a with { Panic = panic });
        var refused = new List<string>();
        var released = Releases(Store.Project, outputs, SchedulePanicSteps(Store.Project, outputs, now, refused));
        var notes = released.Select(ReleaseNote).Concat(refused).ToList();
        RebuildLevels();
        RaiseEvent("panic", now, w =>
        {
            w.WriteString("outcome", "hard");
            w.WriteBoolean("hard", true);
        });
        return CommandReply.Success(PanicReply(panic, outputs, hard: true, notes, released),
            $"PANIC hard: every output black at once by {session.ClientName}{(notes.Count > 0 ? " — " + string.Join("; ", notes) : "")}");
    }

    private CommandReply PanicClear(VerbCall c)
    {
        var p = Store.Project;
        if (ReadPanicWords(c.Args, p, false, out _, out var targets, out var fadeMs) is { } error)
            return CommandReply.Fail(error);
        if (_air.Panic is not { } panic)
            return CommandReply.Fail("not in panic — the air is the show's");
        // An output taken out of the show while in panic has no name left to clear it by: clearing every output clears it too.
        var every = targets.Count == p.Outputs.Length;
        var cleared = panic.Outputs.Where(o => targets.Any(t => t.Id == o.OutputId) || (every && p.FindOutput(o.OutputId) is null)).ToList();
        if (cleared.Count == 0)
            return CommandReply.Fail($"{string.Join(", ", targets.Select(t => t.Name))} {(targets.Count == 1 ? "is" : "are")} not in panic");
        var now = LeaderNowNs;
        var ms = Math.Clamp(fadeMs ?? p.Show.Rules.DefaultFadeMs, 0, 10_000);
        var ns = ms * NsPerMs;
        var returns = new List<AirReturn>();
        foreach (var o in cleared)
        {
            var level = PanicMath.Level(o, now);
            if (o.Safe is not null && now >= o.SafeFromLeaderNs)
                returns.Add(new AirReturn(o.OutputId, Fade(level, 0, now, ns / 2), o.Safe, now + ns / 2));
            else if (level < 1f)
                returns.Add(new AirReturn(o.OutputId, Fade(level, 1, now, ns), null, 0));
        }
        var remaining = panic.Outputs.Where(o => !cleared.Contains(o)).ToImmutableArray();
        var still = remaining.IsEmpty ? null : panic with { Outputs = remaining, Seq = ++_panicSeq };
        _returns = [.. _returns.Where(r => !returns.Any(n => n.OutputId == r.OutputId)), .. returns];
        DropStepsNotShownBy(p, remaining);
        SetAir(a => a with { Panic = still });
        TakeBackPanicLines(cleared);
        RebuildLevels();
        RaiseEvent("panic.clear", now, w =>
        {
            w.WriteStartArray("outputs");
            foreach (var o in cleared)
                w.WriteStringValue(o.OutputId);
            w.WriteEndArray();
        });
        return CommandReply.Success(JsonOut(w =>
        {
            w.WriteStartObject();
            w.WriteStartArray("cleared");
            foreach (var o in cleared)
                w.WriteStringValue(o.OutputId);
            w.WriteEndArray();
            w.WriteNumber("fadeMs", ms);
            w.WriteBoolean("inPanic", still is not null);
            w.WriteEndObject();
        }), $"PANIC CLEAR on {Plural(cleared.Count, "output")} over {ms} ms by {c.Session.ClientName}");
    }

    private CommandReply PanicSet(VerbCall c)
    {
        const string Syntax = "PANIC SET <output>|ALL BLACK|RUN|REWIND|NEXT|FREEZE|SAFE|SHUTTER|FX-OFF|HARD [FADE <ms 0-10000>] [SAFE <source>]";
        var a = c.Args;
        var p = Edits.Project;
        if (a.Count < 2 || !PanicMath.TryParse(a[1], out var outcome))
            return CommandReply.Fail(Syntax);
        List<Output> outputs;
        if (a[0].Equals("ALL", StringComparison.OrdinalIgnoreCase))
            outputs = [.. p.Outputs];
        else if (ResolveOutput(a[0]) is { } one)
            outputs = [one];
        else
            return CommandReply.Fail($"no output {a[0]}");
        int? fade = null;
        SourceRef? safe = null;
        for (var i = 2; i < a.Count; i++)
        {
            if (a[i].Equals("FADE", StringComparison.OrdinalIgnoreCase) && i + 1 < a.Count
                && int.TryParse(a[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms is >= 0 and <= 10_000)
            {
                fade = ms;
                i++;
            }
            else if (a[i].Equals("SAFE", StringComparison.OrdinalIgnoreCase) && i + 1 < a.Count && SourceRef.TryParse(a[i + 1], out var look) && !look.IsNone)
            {
                if (ResolveSourceProblem(look) is { } problem)
                    return CommandReply.Fail(problem);
                safe = look;
                i++;
            }
            else
            {
                return CommandReply.Fail(Syntax);
            }
        }
        var rules = p.Show.Rules;
        var plans = p.Show.Panic;
        foreach (var o in outputs)
        {
            var old = plans.FirstOrDefault(x => x.OutputId == o.Id);
            var look = safe ?? old?.SafeLook;
            if (outcome == PanicOutcome.Safe && look is null)
                return CommandReply.Fail($"a SAFE plan names the look it shows: PANIC SET {o.Id} SAFE SAFE <source>");
            var plan = new OutputPanicPlan(o.Id, outcome, fade ?? old?.FadeMs ?? rules.DefaultFadeMs, look);
            plans = old is null ? plans.Add(plan) : plans.Replace(old, plan);
        }
        if (plans.SequenceEqual(p.Show.Panic))
            return CommandReply.Fail("already planned so");
        var who = outputs.Count == 1 ? outputs[0].Name : "every output";
        var r = Edits.Apply($"panic plan for {who}: {PanicMath.Word(outcome)}", q => q with { Show = q.Show with { Panic = plans } });
        if (!r.Changed)
            return CommandReply.Fail(r.Effect);
        return CommandReply.Success(JsonOut(w =>
        {
            w.WriteStartArray();
            foreach (var plan in plans.Where(x => outputs.Any(o => o.Id == x.OutputId)))
                WritePlan(w, plan);
            w.WriteEndArray();
        }), r.Effect);
    }

    private CommandReply Master(VerbCall c)
    {
        const string Syntax = "MASTER <0-100> [FADE <ms 0-60000>] [HERE]";
        var a = c.Args;
        if (a.Count == 0 || !double.TryParse(a[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var level) || level is < 0 or > 100)
            return CommandReply.Fail(Syntax);
        var ms = 0;
        for (var i = 1; i < a.Count; i++)
        {
            if (a[i].Equals("FADE", StringComparison.OrdinalIgnoreCase) && i + 1 < a.Count
                && int.TryParse(a[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) && f is >= 0 and <= 60_000)
            {
                ms = f;
                i++;
            }
            else if (!a[i].Equals("HERE", StringComparison.OrdinalIgnoreCase))
            {
                return CommandReply.Fail(Syntax);
            }
        }
        var now = LeaderNowNs;
        var to = (float)(level / 100.0);
        var master = _air.Master;
        if (Math.Abs(master.To - to) < 1e-6f && master.Settled(now))
            return CommandReply.Fail($"the master is already at {level.ToString("0.#", CultureInfo.InvariantCulture)}");
        var next = to >= 1f && ms == 0 ? AirFade.Full : Fade(master.At(now), to, now, ms * NsPerMs);
        SetAir(x => x with { Master = next });
        RebuildLevels();
        return CommandReply.Success(JsonOut(w =>
        {
            w.WriteStartObject();
            w.WriteNumber("master", to);
            w.WriteNumber("fadeMs", ms);
            w.WriteEndObject();
        }), $"master to {level.ToString("0.#", CultureInfo.InvariantCulture)} over {ms} ms");
    }

    /// <summary>Reads [outcome] [ON &lt;output&gt;…|ALL] [FADE &lt;ms&gt;] [HERE]: the outputs named (every output when none is), or the
    /// words that refuse the line.</summary>
    private string? ReadPanicWords(List<string> a, Project p, bool takesOutcome, out PanicOutcome? outcome, out List<Output> outputs, out int? fadeMs)
    {
        outcome = null;
        outputs = [];
        fadeMs = null;
        var named = false;
        var syntax = takesOutcome
            ? "PANIC [BLACK|RUN|REWIND|NEXT|FREEZE|SAFE|SHUTTER|FX-OFF|HARD] [ON <output>…|ALL] [FADE <ms 0-10000>] [AT +<ms>|<unix ms>] [HERE]"
            : "PANIC CLEAR [ON <output>…|ALL] [FADE <ms 0-10000>] [HERE]";
        for (var i = 0; i < a.Count; i++)
        {
            var w = a[i];
            if (takesOutcome && i == 0 && PanicMath.TryParse(w, out var oc))
            {
                outcome = oc;
            }
            else if (w.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            {
                named = false;
                outputs.Clear();
            }
            else if (w.Equals("FADE", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= a.Count || !int.TryParse(a[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) || ms is < 0 or > 10_000)
                    return "FADE takes 0 to 10000 ms";
                fadeMs = ms;
                i++;
            }
            else if (w.Equals("ON", StringComparison.OrdinalIgnoreCase))
            {
                named = true;
                while (i + 1 < a.Count && a[i + 1].ToUpperInvariant() is not ("FADE" or "HERE" or "ALL"))
                {
                    i++;
                    if (ResolveOutput(a[i]) is not { } o)
                        return $"no output {a[i]}";
                    if (!outputs.Contains(o))
                        outputs.Add(o);
                }
                if (outputs.Count == 0)
                    return syntax;
            }
            else if (!w.Equals("HERE", StringComparison.OrdinalIgnoreCase))
            {
                // HERE keeps a line to this node, which is every line while no group fan-out is set.
                return syntax;
            }
        }
        if (!named)
            outputs = [.. p.Outputs];
        return outputs.Count == 0 ? "there are no outputs on this node" : null;
    }

    /// <summary>The level an output stands at now on its way back from an earlier panic (1 when it is not returning).</summary>
    private float ReturnLevel(string outputId, long now)
    {
        foreach (var r in _returns)
        {
            if (r.OutputId == outputId)
                return r.Override(now) is not null ? 0f : r.At(now);
        }
        return 1f;
    }

    /// <summary>Each playlist an output shows waits for the most conservative transport outcome among the outputs showing it, at
    /// the latest of their fades' ends; HARD pauses now. Answers what let go of a playlist for the steps that ran now, and adds the
    /// words of any of them refused to <paramref name="refused"/>.</summary>
    private List<PanicRelease> SchedulePanicSteps(Project p, IEnumerable<OutputPanicAir> entries, long now, List<string> refused)
    {
        foreach (var e in entries)
        {
            if (PanicMath.Severity(e.Outcome) == 0 || p.FindOutput(e.OutputId) is not { } output)
                continue;
            var at = e.Level.StartLeaderNs + (e.Outcome == PanicOutcome.Hard ? 0 : e.Level.DurationNs);
            foreach (var list in PlaylistsShownBy(p, output))
            {
                var i = _panicSteps.FindIndex(s => s.PlaylistId == list);
                if (i < 0)
                    _panicSteps.Add(new PanicStep(at, list, e.Outcome));
                else
                {
                    var s = _panicSteps[i];
                    _panicSteps[i] = new PanicStep(Math.Max(s.AtLeaderNs, at),
                        list, PanicMath.Severity(e.Outcome) > PanicMath.Severity(s.Outcome) ? e.Outcome : s.Outcome);
                }
            }
        }
        var released = new List<PanicRelease>();
        RunDueSteps(now, released, refused);
        return released;
    }

    /// <summary>What lets go of the playlists a panic holds: what let go for the steps that ran now, then what will let go when each
    /// of its waiting steps comes.</summary>
    private List<PanicRelease> Releases(Project p, IEnumerable<OutputPanicAir> entries, List<PanicRelease> done)
    {
        var held = entries.Where(e => PanicMath.Severity(e.Outcome) > 0).Select(e => p.FindOutput(e.OutputId)).OfType<Output>()
            .SelectMany(o => PlaylistsShownBy(p, o)).ToHashSet(StringComparer.Ordinal);
        foreach (var s in _panicSteps)
        {
            if (!held.Contains(s.PlaylistId) || p.FindPlaylist(s.PlaylistId) is not { } list)
                continue;
            string? words = null;
            ReleaseForPanic(list, s.Outcome, s.AtLeaderNs, commit: false, ref words);
            if (words is not null)
                done.Add(new PanicRelease(list.Id, words, s.AtLeaderNs, false));
        }
        return done;
    }

    private static string ReleaseNote(PanicRelease r) => r.Done ? r.Words : "at the fade's end, " + r.Words;

    private void DropStepsNotShownBy(Project p, ImmutableArray<OutputPanicAir> remaining)
    {
        var shown = remaining.Select(o => p.FindOutput(o.OutputId)).OfType<Output>().SelectMany(o => PlaylistsShownBy(p, o)).ToHashSet(StringComparer.Ordinal);
        _panicSteps.RemoveAll(s => !shown.Contains(s.PlaylistId));
    }

    private void RunDueSteps(long now, List<PanicRelease>? released, List<string>? refused)
    {
        for (var i = 0; i < _panicSteps.Count;)
        {
            var s = _panicSteps[i];
            if (s.AtLeaderNs > now)
            {
                i++;
                continue;
            }
            _panicSteps.RemoveAt(i);
            if (RunStep(s, refused) is { } r)
                released?.Add(r);
        }
    }

    /// <summary>A transport outcome at its instant on the show clock: whatever else drives the playlist (a timecode chase) lets go
    /// first, so the outcome holds; then BLACK and HARD pause, REWIND cues the item that was on at its in-point, NEXT cues the next
    /// item. A playlist with nothing loaded is left as it is. A step the playlist refuses is never dropped: it is journalled with the
    /// refusal's words, which are added to <paramref name="refused"/> (the PANIC's own words, for a step that runs inside it). Answers
    /// what let go, if anything did.</summary>
    private PanicRelease? RunStep(PanicStep s, List<string>? refused)
    {
        var list = Store.Project.FindPlaylist(s.PlaylistId);
        if (list is null)
            return null;
        string? words = null;
        ReleaseForPanic(list, s.Outcome, s.AtLeaderNs, commit: true, ref words);
        var released = words is null ? null : new PanicRelease(list.Id, words, s.AtLeaderNs, true);
        if (released is not null)
            Journal.Add("panic", $"panic {PanicMath.Json(s.Outcome)}: {released.Words}");
        var lane = Playback.Lane(s.PlaylistId);
        if (lane is null || lane.IsIdle)
            return released;
        var (_, clip, itemId) = lane.At(s.AtLeaderNs);
        var index = itemId is null ? -1 : list.Items.IndexOfId(itemId);
        (bool Ok, string Words) done = s.Outcome switch
        {
            PanicOutcome.Rewind when index >= 0 => Playback.Cue(list, index, s.AtLeaderNs),
            PanicOutcome.Next when PlaybackLanes.StepTarget(list, lane, 1, s.AtLeaderNs) is var next and >= 0 => Playback.Cue(list, next, s.AtLeaderNs),
            _ when clip.State == TransportState.Playing => Playback.Transport(list, t => t.Pause(s.AtLeaderNs), s.AtLeaderNs),
            _ => (false, ""),
        };
        if (done.Ok)
        {
            Journal.Add("panic", $"panic {PanicMath.Json(s.Outcome)}: {done.Words}");
        }
        else if (done.Words.Length > 0)
        {
            var why = $"{list.Name} refused the panic's {PanicMath.Word(s.Outcome)}: {done.Words}";
            Journal.Add("panic", $"panic {PanicMath.Json(s.Outcome)}: {why}", ok: false);
            refused?.Add(why);
        }
        return released;
    }

    /// <summary>Every playlist an output's picture comes from: its source, a canvas's layers, a projector output's surfaces, and
    /// playlists nested in those.</summary>
    internal static HashSet<string> PlaylistsShownBy(Project p, Output o)
    {
        var lists = new HashSet<string>(StringComparer.Ordinal);
        if (o.Mode == OutputMode.Projector)
        {
            foreach (var s in p.Stage.Surfaces)
                Collect(p, s.Content.Source, lists, 0);
        }
        Collect(p, o.Source, lists, 0);
        return lists;

        static void Collect(Project p, SourceRef s, HashSet<string> into, int depth)
        {
            if (depth > 8)
                return;
            switch (s.Kind)
            {
                case SourceKind.Playlist when into.Add(s.Id) && p.FindPlaylist(s.Id) is { } list:
                    foreach (var item in list.Items)
                        Collect(p, item.Source, into, depth + 1);
                    break;
                case SourceKind.Canvas when p.FindCanvas(s.Id) is { } canvas:
                    foreach (var layer in canvas.Layers)
                        Collect(p, layer.Source, into, depth + 1);
                    break;
            }
        }
    }

    /// <summary>The lines a panic sends as the node itself, through the gate like any other: every projector linked to a SHUTTER
    /// output closes; FX-OFF bypasses every effect. Each answer is kept as that device's or the effects' stage in STATE.</summary>
    private void RunPanicLines(Project p, IEnumerable<OutputPanicAir> entries, long at)
    {
        var lines = new List<(string Key, string Text, List<string> Outputs)>();
        foreach (var e in entries)
        {
            if (e.Outcome == PanicOutcome.FxOff)
                Add(FxLineKey, "FX BYPASS ALL ON", e.OutputId);
            else
                foreach (var key in ShutterKeys(p, e))
                    Add(key, $"DEVICE SHUTTER {key} CLOSE", e.OutputId);
        }
        foreach (var (key, text, outputs) in lines)
        {
            HeldOf(key).Outputs.UnionWith(outputs);
            SendSystemLineAt(at, text, key, [.. outputs]);
        }

        void Add(string key, string text, string output)
        {
            var known = lines.Find(l => l.Key == key);
            if (known.Outputs is { } outputs)
                outputs.Add(output);
            else
                lines.Add((key, text, [output]));
        }
    }

    private PanicHeld HeldOf(string key)
    {
        if (!_panicHeld.TryGetValue(key, out var held))
            _panicHeld[key] = held = new PanicHeld();
        return held;
    }

    /// <summary>The cleared outputs need nothing any more. A key no output still in panic asked for is let go: what was sent is taken back,
    /// waiting or under way as it may be, and what only waited for its instant is dropped. A key another output asked for stays as it is.</summary>
    private void TakeBackPanicLines(List<OutputPanicAir> cleared)
    {
        for (var i = _panicLinesDue.Count - 1; i >= 0; i--)
        {
            var due = _panicLinesDue[i];
            var left = due.Outputs.RemoveAll(id => cleared.Any(o => o.OutputId == id));
            if (left.IsEmpty)
                _panicLinesDue.RemoveAt(i);
            else
                _panicLinesDue[i] = due with { Outputs = left };
        }
        foreach (var (key, held) in _panicHeld.ToList())
        {
            held.Outputs.ExceptWith(cleared.Select(o => o.OutputId));
            if (held.Outputs.Count == 0)
            {
                _panicHeld.Remove(key);
                if (held.Went)
                    SendSystemLine(key == FxLineKey ? "FX BYPASS ALL OFF" : $"DEVICE SHUTTER {key} OPEN", key);
                else
                    _panicLines.TryRemove(key, out _);
            }
            else if (!_panicLinesDue.Exists(d => d.Key == key))
            {
                // The line that waited for its instant is dropped: what there is to say of the key is what became of the one before it.
                if (held.Last is { } last)
                    _panicLines[key] = last;
                else
                    _panicLines.TryRemove(key, out _);
            }
        }
    }

    /// <summary>The key of the effects' line in a panic's lines (a device's key is its id).</summary>
    private const string FxLineKey = "fx";

    /// <summary>The keys of the lines a SHUTTER output asks for: the projectors linked to it.</summary>
    private static IEnumerable<string> ShutterKeys(Project p, OutputPanicAir e) =>
        e.Outcome == PanicOutcome.Shutter && p.FindOutput(e.OutputId) is { } o ? LinkedDevices(p, o).Select(d => d.Id) : [];

    /// <summary>The projectors a panic closed, or will, for an output: as they were linked to it then.</summary>
    private string[] ShuttersHeldFor(string outputId)
    {
        var keys = new List<string>();
        foreach (var (key, held) in _panicHeld)
        {
            if (key != FxLineKey && held.Outputs.Contains(outputId))
                keys.Add(key);
        }
        return [.. keys];
    }

    /// <summary>The projectors linked to an output: by the output itself or by the projector it drives.</summary>
    private static IEnumerable<DeviceLink> LinkedDevices(Project p, Output o) =>
        p.Stage.Devices.Where(d => d.OutputId == o.Id || (o.ProjectorId is { Length: > 0 } pj && d.ProjectorId == pj));

    /// <summary>A panic's line now, or waiting for the panic's instant on the show clock (a projector's shutter cannot be scheduled
    /// in the projector, so the node sends it when the instant comes).</summary>
    private void SendSystemLineAt(long at, string text, string key, ImmutableArray<string> outputs)
    {
        if (at <= LeaderNowNs)
        {
            SendSystemLine(text, key);
            return;
        }
        _panicLines[key] = new PanicSend(null, "scheduled");
        _panicLinesDue.Add(new PanicLine(at, text, key, outputs));
    }

    /// <summary>A panic's line in its turn on the lane: the next of its key from here on, whenever it goes. One that says the same as the
    /// one under way goes behind it all the same, for a hand's own line may stand between the two.</summary>
    private void SendSystemLine(string text, string key)
    {
        if (!WireGrammar.TryParse(text, out var line, out _))
            return;
        if (!_panicWays.TryGetValue(key, out var way))
            _panicWays[key] = way = new PanicWay();
        var asked = way.Ask(line);
        _panicLines[key] = asked;
        if (_panicHeld.TryGetValue(key, out var held))
            (held.Went, held.Last) = (true, asked);
        // A line of the node's own is journalled as it runs: sent behind the row of the PANIC that sends it, at once from the tick.
        AfterRow(() => LetPanicLineGo(way, asked));
    }

    /// <summary>The line may go now. One that gave way says so here: behind the row of its own PANIC, and behind that of the later one when it
    /// could have gone before.</summary>
    private void LetPanicLineGo(PanicWay way, PanicSend asked)
    {
        var goes = way.MayGo(asked);
        try
        {
            if (asked.Replaces is { } waited)
                GaveWay(waited);
            if (!goes)
                GaveWay(asked);
        }
        finally
        {
            if (goes)
                GoPanicLine(way, asked);
        }
    }

    private void GaveWay(PanicSend line) => Journal.Add("panic", $"{line.Line?.Raw} gave way unsent to the line a later panic asked for");

    /// <summary>The line takes its place at the projector's door here, before anything is awaited: what comes later stays behind it. Begun by the
    /// PANIC's dispatcher, off the lane, it goes from there with no further hop; from the lane (a tick, a member's air line) it leaves the lane
    /// first.</summary>
    private void GoPanicLine(PanicWay way, PanicSend line)
    {
        var place = line.Line!.Verb == "FX" ? null : Services.Devices?.Stand(line.Line.Word(2), follows: true);
        _ = _lane.IsOnLane ? Task.Run(() => SendPanicLineAsync(way, line, place), CancellationToken.None) : SendPanicLineAsync(way, line, place);
    }

    /// <summary>One line from its going to its end, which is its stage whatever befell it: it throws nothing but what a listener to STATE does.
    /// It leaves its place at the door once its row is written. The next of its key goes before anyone is told, so nothing a listener does
    /// keeps it back.</summary>
    private async Task SendPanicLineAsync(PanicWay way, PanicSend sent, DevicePlace? place)
    {
        var line = sent.Line!;
        var (begun, stopped) = (false, false);
        try
        {
            string stage;
            try
            {
                var reply = VerbCatalog.Match(line) is { } m && line.Verb != "FX"
                    ? await RunOffLaneAsync(m.Spec, MaskedAsync, [.. line.Words.Skip(m.Words)], line, SystemSession, CancellationToken.None)
                        .ConfigureAwait(false)
                    : await EffectsAsync().ConfigureAwait(false);
                stage = reply.Ok ? (reply.Applied ? "applied" : "accepted") : stopped ? NotSentStopping : "refused: " + (reply.Payload ?? "");
            }
            catch (ObjectDisposedException)
            {
                stage = NotSentStopping;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                stage = $"refused: the node faulted on this line ({ex.GetType().Name})";
            }
            // What gave way has nothing to say of the line; what failed before its turn came has it now.
            if (!begun)
                begun = await way.BeginAsync(sent).ConfigureAwait(false);
            if (!begun)
                return;
            sent.Stage = stage;
        }
        finally
        {
            if (begun)
                way.End(sent);
            place?.Dispose();
        }
        FactsChanged();

        // Nothing of the effects' line is done before its turn on the lane, so it is asked there.
        async Task<CommandReply> EffectsAsync()
        {
            while (way.Before(sent) is { } before)
                await before.ConfigureAwait(false);
            return await (await _lane.RunAsync(async () =>
            {
                begun = way.TryBegin(sent);
                return begun ? await HandleAsync(line, SystemSession, CancellationToken.None).ConfigureAwait(false) : CommandReply.NoReply();
            }).ConfigureAwait(false)).ConfigureAwait(false);
        }

        // The row of an off-lane line is written as its words are; an operations line's is masked, and this is one: a device's name or a fault
        // may carry a secret the node holds.
        async Task<CommandReply> MaskedAsync(VerbCall call)
        {
            try
            {
                var reply = await ShutterAsync(call).ConfigureAwait(false);
                return reply.Ok ? reply with { Effect = Redact(reply.Effect) } : reply with { Payload = Redact(reply.Payload) };
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && Redact(Journal.Describe(ex)) != Journal.Describe(ex))
            {
                throw new InvalidOperationException(Redact(Journal.Describe(ex)));
            }
        }

        // DEVICE SHUTTER as a hand's is (the same door, row and words), but that it goes to whatever projector the device is as its turn comes,
        // and that only then it is decided whether it is still to be sent.
        async Task<CommandReply> ShutterAsync(VerbCall call)
        {
            var isIn = place is not null && await place.EnterAsync(CancellationToken.None).ConfigureAwait(false);
            begun = await way.BeginAsync(sent).ConfigureAwait(false);
            if (!begun)
                return CommandReply.NoReply();
            if (Services.Devices is not { } devices || place is null)
                return CommandReply.Fail("projector control is not on this node");
            stopped = !isIn && devices.Manager.IsClosed;
            if (stopped)
                return CommandReply.Fail(NotSentStopping);
            if (ResolveDevice(call.Args[0]) is not { } link)
                return CommandReply.Fail($"no projector link {call.Args[0]} — DEVICE LIST names them");
            if (!isIn)
                return CommandReply.Fail($"{link.Name}: {(DeviceService.ToProjectorLink(link).Problem is { Length: > 0 } problem ? problem : place.Refusal)}");
            var closed = call.Args[1] == "CLOSE";
            var words = closed ? "shutter closed" : "shutter open";
            return FromDevice(link, words, await devices.RunAsync(place, words, (driver, ct) => driver.SetShutterAsync(closed, ct), CancellationToken.None)
                .ConfigureAwait(false));
        }
    }

    private const string NotSentStopping = "not sent: the node is stopping";

    /// <summary>The lane's panic work each tick: transport outcomes whose instant has come, returns that have settled, and one
    /// STATE move when every fade has settled (levels move without revisions while they fade).</summary>
    private void TickPanic(long now)
    {
        TickHolds();
        if (_panicSteps.Count > 0)
            RunDueSteps(now, null, null);
        for (var i = 0; i < _panicLinesDue.Count;)
        {
            var due = _panicLinesDue[i];
            if (due.AtLeaderNs > now)
            {
                i++;
                continue;
            }
            _panicLinesDue.RemoveAt(i);
            SendSystemLine(due.Text, due.Key);
        }
        if (!_returns.IsEmpty && AnyReturnSettled(now))
        {
            DropSettledReturns(now);
            RebuildLevels();
            FactsChanged();
        }
        var settled = _air.Master.Settled(now) && PanicSettled(_air.Panic, now) && _returns.IsEmpty;
        if (settled && !_airSettledNoted)
            FactsChanged();
        _airSettledNoted = settled;
    }

    // The tick's checks are loops, and the one filter that needs a closure has a method of its own: a lambda capturing the tick's
    // instant in TickPanic would be allocated at its entry by an optimised build, on every tick of the lane.

    private bool AnyReturnSettled(long now)
    {
        foreach (var r in _returns)
        {
            if (r.Settled(now))
                return true;
        }
        return false;
    }

    private void DropSettledReturns(long now) => _returns = [.. _returns.Where(r => !r.Settled(now))];

    /// <summary>True when no panic is up, or every output of the one up has reached its outcome.</summary>
    private static bool PanicSettled(PanicAir? panic, long now)
    {
        if (panic is null)
            return true;
        foreach (var o in panic.Outputs)
        {
            if (now < PanicMath.SettlesAt(o))
                return false;
        }
        return true;
    }

    /// <summary>Builds the render thread's levels from the air and the holds now (null when nothing differs from full), and the picture of
    /// the same holds that is said of them. On the lane, after every change of either; a change of the holds is said to
    /// have moved STATE only after this.</summary>
    private void RebuildLevels()
    {
        var air = _air;
        var gains = Services.OutputGains;
        IAirLevels? levels = air.Master == AirFade.Full && air.Panic is null && _returns.IsEmpty && gains is null
            ? null
            : new AirLevels(air.Master, air.Panic, _returns, gains);
        _airLevels = levels;
        _heldSaid = _holds.Count == 0 ? [] : HeldPicture();
        _levels = _holds.Count == 0 ? levels : new HeldLevels(levels, HoldsNow());
        _airSettledNoted = false;
        if (_takeDue is { } due)
        {
            _takeDue = null;
            PublishTake(due);
        }
        if (_letGoDue is { } letGo)
        {
            _letGoDue = null;
            _letGo = letGo;
        }
    }

    /// <summary>A panic put back after a restart: each output at its outcome at once (SAFE showing its look, FREEZE holding).</summary>
    private void RestorePanic(JsonElement e)
    {
        var p = Store.Project;
        var now = LeaderNowNs;
        var outputs = new List<OutputPanicAir>();
        foreach (var o in e.GetProperty("outputs").EnumerateArray())
        {
            var id = o.GetProperty("id").GetString() ?? "";
            if (p.FindOutput(id) is null || !PanicMath.TryParse(o.GetProperty("outcome").GetString() ?? "", out var oc))
                continue;
            var look = p.Show.Panic.FirstOrDefault(x => x.OutputId == id)?.SafeLook;
            outputs.Add(oc switch
            {
                PanicOutcome.Safe when look is not null => new OutputPanicAir(id, oc, new AirFade(0, 0, now, 0), look, now, long.MaxValue),
                PanicOutcome.Freeze or PanicOutcome.Shutter or PanicOutcome.FxOff => new OutputPanicAir(id, oc, AirFade.Full, null, 0, long.MaxValue),
                _ => new OutputPanicAir(id, oc == PanicOutcome.Safe ? PanicOutcome.Black : oc, new AirFade(0, 0, now, 0), null, 0, long.MaxValue),
            });
        }
        if (outputs.Count == 0)
            return;
        var outcome = PanicMath.TryParse(e.GetProperty("outcome").GetString() ?? "", out var parsed) ? parsed : outputs[0].Outcome;
        var panic = new PanicAir(outcome, e.GetProperty("by").GetString() ?? "", e.GetProperty("since").GetInt64(), now,
            e.TryGetProperty("hard", out var hard) && hard.GetBoolean(), [.. outputs], ++_panicSeq);
        // The node that went away sent its lines: the clear takes them back. What a HARD outcome had sent before it was one, the record does not say.
        foreach (var o in outputs)
        {
            string[] keys = o.Outcome == PanicOutcome.FxOff ? [FxLineKey] : [.. ShutterKeys(p, o)];
            foreach (var key in keys)
            {
                var held = HeldOf(key);
                held.Went = true;
                held.Outputs.Add(o.OutputId);
            }
        }
        SetAir(a => a with { Panic = panic });
        RebuildLevels();
        Journal.Add("recovery", $"in panic again: {Plural(outputs.Count, "output")} at {PanicMath.Json(outcome)} as when the node went away");
    }

    private string PanicReply(PanicAir panic, IEnumerable<OutputPanicAir> entries, bool hard, List<string> notes, List<PanicRelease> released) => JsonOut(w =>
    {
        w.WriteStartObject();
        w.WriteString("outcome", hard ? "hard" : PanicMath.Json(panic.Outcome));
        w.WriteBoolean("hard", hard);
        w.WriteNumber("since", panic.SinceUnixMs);
        w.WriteStartArray("outputs");
        foreach (var o in entries)
        {
            w.WriteStartObject();
            w.WriteString("id", o.OutputId);
            w.WriteString("outcome", PanicMath.Json(o.Outcome));
            w.WriteNumber("fadeMs", (o.Safe is not null ? o.Level.DurationNs * 2 : o.Level.DurationNs) / NsPerMs);
            w.WriteNumber("until", PanicMath.SettlesAt(o));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        WritePanicLines(w);
        w.WriteStartArray("released");
        foreach (var r in released)
        {
            w.WriteStartObject();
            w.WriteString("playlist", r.PlaylistId);
            w.WriteBoolean("done", r.Done);
            w.WriteNumber("atLeaderNs", r.AtLeaderNs);
            w.WriteString("words", r.Words);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (notes.Count > 0)
            w.WriteString("notes", string.Join("; ", notes));
        w.WriteEndObject();
    });

    /// <summary>What became of each line of the panic (any thread): one copy the table makes of itself in one step, so a line that comes or
    /// goes meanwhile is in it whole or not at all. LINQ asked of the table itself takes its count and its rows in two steps.</summary>
    private void WritePanicLines(Utf8JsonWriter w)
    {
        w.WriteStartArray("devices");
        foreach (var (key, line) in _panicLines.ToArray().OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            w.WriteStartObject();
            w.WriteString("id", key);
            w.WriteString("stage", line.Stage);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    /// <summary>A panic as STATE shows it (air.panic and show.panic): null, or its outcome, who, since, and each output's level now.</summary>
    internal void WritePanic(Utf8JsonWriter w, PanicAir? panic)
    {
        if (panic is null)
        {
            w.WriteNullValue();
            return;
        }
        var now = LeaderNowNs;
        w.WriteStartObject();
        w.WriteString("outcome", PanicMath.Json(panic.Outcome));
        w.WriteBoolean("hard", panic.Hard);
        w.WriteString("by", panic.By);
        w.WriteNumber("since", panic.SinceUnixMs);
        w.WriteStartArray("outputs");
        foreach (var o in panic.Outputs)
        {
            w.WriteStartObject();
            w.WriteString("id", o.OutputId);
            w.WriteString("outcome", PanicMath.Json(o.Outcome));
            w.WriteNumber("level", Math.Round(PanicMath.Level(o, now), 3));
            w.WriteBoolean("settled", now >= PanicMath.SettlesAt(o));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        WritePanicLines(w);
        w.WriteEndObject();
    }

    /// <summary>STATE.air's keys after today's: the master's fade and the panic.</summary>
    private void WriteAirShow(Utf8JsonWriter w)
    {
        var air = _snapshot.Air;
        var now = LeaderNowNs;
        w.WriteStartObject("master");
        w.WriteNumber("level", Math.Round(air.Master.At(now), 3));
        w.WriteNumber("to", air.Master.To);
        w.WriteNumber("untilLeaderNs", air.Master.Settled(now) ? 0 : air.Master.StartLeaderNs + air.Master.DurationNs);
        w.WriteEndObject();
        w.WritePropertyName("panic");
        WritePanic(w, air.Panic);
    }

    private static void WritePlan(Utf8JsonWriter w, OutputPanicPlan plan)
    {
        w.WriteStartObject();
        w.WriteString("output", plan.OutputId);
        w.WriteString("outcome", PanicMath.Json(plan.Outcome));
        w.WriteNumber("fadeMs", plan.FadeMs);
        if (plan.SafeLook is { } look)
            w.WriteString("safe", look.ToString());
        else
            w.WriteNull("safe");
        w.WriteEndObject();
    }

    /// <summary>A fade from now; with no duration the level is already there at now.</summary>
    private static AirFade Fade(float from, float to, long now, long ns) => ns <= 0 ? new AirFade(to, to, now, 0) : new AirFade(from, to, now, ns);

    private static string Plural(int n, string word) => string.Create(CultureInfo.InvariantCulture, $"{n} {word}{(n == 1 ? "" : "s")}");

    // ---- Holds: the air made safe while a make-safe line waits for its turn ------------------------------------------------------

    /// <summary>The make-safe lines heard, for the lane's next tick, each with when it was heard on the node's own clock.</summary>
    private readonly ConcurrentQueue<(HeldLine Ticket, long MonoNs)> _heardLines = new();

    /// <summary>The lines taken in that no hold is laid for yet.</summary>
    private readonly List<HeldWait> _heldWaiting = [];

    /// <summary>The lines the air is, or is still, held for: the lane's own, with their parts, read and changed by nothing else.</summary>
    private readonly List<HeldAir> _holds = [];

    /// <summary>The holds as every reader off the lane has them (STATE and the context are written on whichever thread asks): one picture,
    /// never changed once it is here. Put here with the levels that hold the same (<see cref="RebuildLevels"/>), before STATE is said to
    /// have moved for them, so a STATE kept under its new key never says the holds before it.</summary>
    private volatile HeldSaid[] _heldSaid = [];

    /// <summary>One line the air is held for, as it is said: whether its turn is over, and the parts that hold, or will.</summary>
    private sealed record HeldSaid(HeldLine Ticket, long SinceUnixMs, bool IsOver, ImmutableArray<HeldSaidPart> Parts);

    private readonly record struct HeldSaidPart(AirHold Hold, bool HasBegun);

    private readonly record struct HeldWait(HeldLine Ticket, long HeardLeaderNs);

    /// <summary>What a hold waits for once its line's turn is over: the air's own level, a panic's projectors, one projector asked by its
    /// own line, or a panic's effects.</summary>
    private enum HeldFor
    {
        Air,
        PanicShutters,
        Shutter,
        Effects,
    }

    /// <summary>An output a PANIC would leave as it already is, lit: nothing is laid over it until the air is no longer so.</summary>
    private readonly record struct HeldLater(string OutputId, PanicOutcome Outcome, int FadeMs);

    /// <summary>A part of a hold: outputs that come down, and back, together. Once let go every part covers one output.</summary>
    private sealed class HeldPart(AirHold hold, HeldFor waitsFor)
    {
        public AirHold Hold { get; set; } = hold;

        public HeldFor WaitsFor { get; } = waitsFor;

        /// <summary>Its instant has come (a PANIC's own may be long after its line is heard): from here it is said to hold the room.</summary>
        public bool HasBegun { get; set; }

        /// <summary>From when on the projectors' or the effects' answers no longer hold it, once they have all come.</summary>
        public long? AnsweredNs { get; set; }
    }

    /// <summary>A line the air is held for. <see cref="Named"/> are the outputs a PANIC takes, which the next press makes black with its own;
    /// a PANIC whose outputs all stand lit as it would leave them has no part and waits like any other.</summary>
    private sealed class HeldAir(HeldLine ticket, bool isPanic, ImmutableArray<string> named, bool every, List<HeldPart> parts, long laidMonoNs)
    {
        public HeldLine Ticket { get; } = ticket;

        public bool IsPanic { get; } = isPanic;

        public ImmutableArray<string> Named { get; } = named;

        public bool Every { get; } = every;

        public List<HeldPart> Parts { get; set; } = parts;

        public long LaidMonoNs { get; } = laidMonoNs;

        /// <summary>The outputs the air has already as the line would leave them.</summary>
        public List<HeldLater> Later { get; init; } = [];

        /// <summary>When a PANIC lands (leader time).</summary>
        public long InstantNs { get; set; }

        /// <summary>The journal says that it holds the room.</summary>
        public bool IsSaid { get; set; }

        /// <summary>When it was laid, on the node's wall clock.</summary>
        public long SinceUnixMs { get; init; }

        /// <summary>When its line's turn was seen over; null while the line waits or runs.</summary>
        public long? OverNs { get; set; }
    }

    public void Hear(HeldLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (!Stopping)
            _heardLines.Enqueue((line, Services.Mono.NowNs));
    }

    /// <summary>The holds' work each tick: the lines heard taken in, those whose turn is over let go, those that have waited long enough
    /// laid (let go first, so none is laid for a line that is over), and what is let go brought back up. A line waits from the instant it
    /// was heard, on the show's time line, and is judged against that line's now once all are taken in, never against the tick's own
    /// instant: a tick that stood still neither lays a hold early nor leaves one that is due to the next.</summary>
    private void TickHolds()
    {
        if (_holds.Count == 0 && _heldWaiting.Count == 0 && _heardLines.IsEmpty)
            return;
        while (_heardLines.TryDequeue(out var heard))
            _heldWaiting.Add(new HeldWait(heard.Ticket, Services.Clock.ToLeader(heard.MonoNs)));
        var now = LeaderNowNs;
        var changed = false;
        foreach (var h in _holds)
        {
            if (h.OverNs is null && h.Ticket.IsOver)
            {
                LetGo(h, now);
                changed = true;
            }
        }
        for (var i = 0; i < _heldWaiting.Count;)
        {
            var w = _heldWaiting[i];
            var due = w.HeardLeaderNs + MakeSafe.TurnWaitMs * NsPerMs;
            if (w.Ticket.IsWaiting && now < due)
            {
                i++;
                continue;
            }
            _heldWaiting.RemoveAt(i);
            if (w.Ticket.IsWaiting && HoldFor(w.Ticket, w.HeardLeaderNs, now) is { } hold && w.Ticket.TryLay())
            {
                _holds.Add(hold);
                changed = true;
                if (hold.Parts.Select(x => x.Hold).Where(x => HoldsAny(Store.Project, x)).ToList() is { Count: > 0 } later
                    && later.TrueForAll(x => now < x.Down.StartLeaderNs))
                    Journal.Add("hold", $"{HoldWords(later, begun: false)}: {ShownLine(hold.Ticket)} by {w.Ticket.Session.ClientName} waits for its turn");
            }
        }
        foreach (var h in _holds)
        {
            if (h.OverNs is not null)
                continue;
            changed |= LayLater(h, now);
            changed |= Begin(h, now);
        }
        changed |= BringBack(now);
        if (!changed)
            return;
        RebuildLevels();
        FactsChanged();
    }

    private static string ShownLine(HeldLine ticket) => VerbCatalog.Redacted(ticket.Line);

    private static string HoldWords(IEnumerable<AirHold> holds, bool begun = true) => (holds.All(h => h.Still), begun) switch
    {
        (true, true) => "held still",
        (false, true) => "held dark",
        (true, false) => "goes still at its own instant",
        (false, false) => "goes dark at its own instant",
    };

    /// <summary>Lays the parts of the outputs the air no longer has as the line would leave them (a way back ran before its turn).</summary>
    private bool LayLater(HeldAir h, long now)
    {
        var laid = false;
        for (var i = 0; i < h.Later.Count;)
        {
            var (id, outcome, fadeMs) = h.Later[i];
            if (IsAt(id, outcome))
            {
                i++;
                continue;
            }
            h.Later.RemoveAt(i);
            if (PanicPart([id], false, outcome, fadeMs, Math.Max(h.InstantNs, now)) is { } part)
            {
                h.Parts.Add(part);
                laid = true;
            }
        }
        return laid;
    }

    /// <summary>Marks the parts whose instant has come, and says so once.</summary>
    private bool Begin(HeldAir h, long now)
    {
        var begun = false;
        foreach (var part in h.Parts)
        {
            if (!part.HasBegun && now >= part.Hold.Down.StartLeaderNs)
                part.HasBegun = begun = true;
        }
        if (begun && !h.IsSaid && h.Parts.Where(x => x.HasBegun && HoldsAny(Store.Project, x.Hold)).Select(x => x.Hold).ToList() is { Count: > 0 } said)
        {
            h.IsSaid = true;
            Journal.Add("hold", $"{HoldWords(said)}: {ShownLine(h.Ticket)} by {h.Ticket.Session.ClientName} waits for its turn");
        }
        return begun;
    }

    /// <summary>The air has the output at a panic's outcome.</summary>
    private bool IsAt(string outputId, PanicOutcome outcome) => _air.Panic?.Outputs.Any(x => x.OutputId == outputId && x.Outcome == outcome) == true;

    /// <summary>The lane's holds as they are now, for the readers off it.</summary>
    private HeldSaid[] HeldPicture() =>
        [.. _holds.Select(h => new HeldSaid(h.Ticket, h.SinceUnixMs, h.OverNs is not null, [.. h.Parts.Select(p => new HeldSaidPart(p.Hold, p.HasBegun))]))];

    /// <summary>What the air is held for, as its readers say it (any thread): the line laid last of those that wait, or of those whose light
    /// still comes back, and what all of them together make of the outputs of <paramref name="project"/>. While none holds the room yet, the
    /// line whose own instant is still to come: due, and nothing is dark or still for it. Null when nothing holds the air or will. All of it
    /// comes of one picture of the holds, read once.</summary>
    private (HeldSaid Line, List<AirHold> Holds, int Lines, string Stage, string Words)? HeldNow(Project project)
    {
        var picture = _heldSaid;
        if (picture.Length == 0)
            return null;
        var begun = Holding(due: false);
        var lines = begun.Count > 0 ? begun : Holding(due: true);
        if (lines.Count == 0)
            return null;
        var waiting = lines.Exists(h => !h.Line.IsOver);
        var line = lines.FindLast(h => !waiting || !h.Line.IsOver).Line;
        var holds = lines.SelectMany(h => h.Holds).ToList();
        var words = HoldWords(holds, begun.Count > 0) + (waiting ? ", waiting for its turn" : ", its line has run")
            + (waiting && Services.GroupSync is { Leads: true } ? " (this node only)" : "");
        return (line, holds, lines.Count, begun.Count == 0 ? "due" : waiting ? "waiting" : "ending", words);

        List<(HeldSaid Line, List<AirHold> Holds)> Holding(bool due) =>
        [
            .. picture.Select(h => (Line: h, Holds: h.Parts.Where(p => p.HasBegun != due && HoldsAny(project, p.Hold)).Select(p => p.Hold).ToList()))
                .Where(h => h.Holds.Count > 0),
        ];
    }

    private static bool IsEvery(AirHold hold) => hold is { Others: true, Outputs.IsEmpty: true };

    /// <summary>The hold lies over an output the show has (or over every one, however many it has).</summary>
    private static bool HoldsAny(Project project, AirHold hold) => IsEvery(hold) || project.Outputs.Any(o => hold.Covers(o.Id));

    /// <summary>STATE's <c>air.held</c>, the last key of air: null while nothing holds the air for a line that waits.</summary>
    private void WriteHeld(Utf8JsonWriter w)
    {
        var project = Store.Project;
        if (HeldNow(project) is not { } held)
        {
            w.WriteNull("held");
            return;
        }
        w.WriteStartObject("held");
        w.WriteString("words", held.Words);
        w.WriteString("line", ShownLine(held.Line.Ticket));
        w.WriteString("by", held.Line.Ticket.Session.ClientName);
        w.WriteNumber("since", held.Line.SinceUnixMs);
        w.WriteNumber("lines", held.Lines);
        if (held.Holds.Any(IsEvery) || project.Outputs.All(o => held.Holds.Any(h => h.Covers(o.Id))))
        {
            w.WriteString("outputs", "all");
        }
        else
        {
            w.WriteStartArray("outputs");
            foreach (var o in project.Outputs.Where(o => held.Holds.Any(h => h.Covers(o.Id))))
                w.WriteStringValue(o.Id);
            w.WriteEndArray();
        }
        w.WriteString("kind", held.Holds.All(h => h.Still) ? "still" : "dark");
        w.WriteString("stage", held.Stage);
        w.WriteEndObject();
    }

    private AirHold[] HoldsNow() => [.. _holds.SelectMany(h => h.Parts).Select(p => p.Hold)];

    /// <summary>What the air is held at for a line, read as the hold is laid; null for a line that would not run as the show stands (not
    /// paired, a node that mirrors another, refused or sent to a person by Show Mode) or that its own words refuse.</summary>
    private HeldAir? HoldFor(HeldLine ticket, long heard, long now)
    {
        var line = ticket.Line;
        if (Stopping || !MakeSafe.Holds(line) || VerbCatalog.Match(line) is not { } m || !WouldRun(m.Spec, line, m.Words, ticket.Session))
            return null;
        var args = line.Words.Skip(m.Words).ToList();
        var start = Math.Max(heard + MakeSafe.TurnWaitMs * NsPerMs, now);
        switch (m.Spec.Name)
        {
            case "PANIC":
                return HoldForPanic(ticket, args, heard, start, now);
            case "BLACKOUT":
                return MakeSafe.IsToggle(args[0]) && _air.Blackout ? null
                    : Of(new HeldPart(AirHold.Dark([], true, start, 0, silent: false, black: true), HeldFor.Air));
            case "FREEZE":
                return MakeSafe.IsToggle(args[0]) && _air.Frozen ? null : Of(new HeldPart(AirHold.Kept([], true, start), HeldFor.Air));
            case "MASTER":
                return MasterFadeMs(args) is not { } ms ? null
                    : Of(new HeldPart(AirHold.Dark([], true, start, ms * NsPerMs, silent: true), HeldFor.Air));
            case "DEVICE SHUTTER" when ResolveDevice(args[0]) is { } device:
                var p = Store.Project;
                ImmutableArray<string> shown = [.. p.Outputs.Where(o => LinkedDevices(p, o).Any(d => d.Id == device.Id)).Select(o => o.Id)];
                return shown.IsEmpty ? null : Of(new HeldPart(AirHold.Dark(shown, false, start, 0, silent: false), HeldFor.Shutter));
            default:
                return null;
        }

        HeldAir Of(HeldPart part) => new(ticket, false, [], true, [part], Services.Mono.NowNs) { SinceUnixMs = Services.Wall.UnixMs };
    }

    /// <summary>The door and the gates a line meets, asked without running it: true when it would run now.</summary>
    private bool WouldRun(VerbSpec spec, WireLine line, int verbWords, SessionInfo session)
    {
        if (Admission(spec, line, verbWords, session) is not null || !IsAvailable(spec))
            return false;
        CommandReply? refused = null;
        GateFleet(spec, line, session, ref refused);
        return refused is null && DecideShow(spec, line, session).Verdict == ShowVerdict.Allow;
    }

    /// <summary>MASTER's fade in ms, or null when the line's words refuse it.</summary>
    private static int? MasterFadeMs(List<string> a)
    {
        var ms = 0;
        for (var i = 1; i < a.Count; i++)
        {
            if (a[i].Equals("FADE", StringComparison.OrdinalIgnoreCase) && i + 1 < a.Count
                && int.TryParse(a[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) && f is >= 0 and <= 60_000)
            {
                ms = f;
                i++;
            }
            else if (!a[i].Equals("HERE", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }
        return ms;
    }

    /// <summary>A PANIC's hold: each output it takes at its outcome's darkness or stillness, over the panic's own fade. A press while
    /// another PANIC waits, or while the panic on the air still fades, is the second press: black at once on the outputs of all of them. A
    /// name the show does not have may be one a waiting line is about to make, so it holds every output.</summary>
    private HeldAir? HoldForPanic(HeldLine ticket, List<string> args, long heard, long start, long now)
    {
        var p = Store.Project;
        var relative = args.FindIndex(w => w.Equals("AT", StringComparison.OrdinalIgnoreCase)) is var i and >= 0 && i + 1 < args.Count ? args[i + 1].StartsWith('+') : true;
        long? at;
        string? atError;
        // A PANIC's +ms, as one with no AT, counts from when it was heard: read as if at that instant, whenever its hold is laid.
        using (Services.Clock.Pin(relative ? heard : LeaderNowNs))
            (at, atError) = TakeAt(args);
        if (atError is not null)
            return null;
        var every = NamesFrom(args) < 0;
        if (ReadPanicWords(args, p, true, out var outcome, out var targets, out var fadeMs) is not null)
        {
            var (bare, names) = WithoutNames(args);
            if ((ReadPanicWords(bare, p, true, out outcome, out targets, out fadeMs) is not null && !p.Outputs.IsEmpty) || (names == 0 && !p.Outputs.IsEmpty))
                return null;
            every = true;
        }
        ImmutableArray<string> named = [.. targets.Select(o => o.Id)];
        var laid = Services.Mono.NowNs;
        var before = _holds.Where(h => h.IsPanic && !h.Ticket.IsOver).ToList();
        var fading = _air.Panic is { } current && !PanicSettled(current, now) ? current.Outputs : [];
        if (before.Count > 0 || !fading.IsEmpty)
        {
            every |= before.Any(h => h.Every);
            named = [.. named.Concat(before.SelectMany(h => h.Named)).Concat(fading.Select(o => o.OutputId)).Distinct(StringComparer.Ordinal)];
            var all = AirHold.Dark(every ? [] : named, every, start, 0, silent: true);
            return new HeldAir(ticket, true, named, every, [new HeldPart(all, HeldFor.Air)], laid) { SinceUnixMs = Services.Wall.UnixMs };
        }

        var rules = p.Show.Rules;
        var lead = ticket.Session.Transport == LeaderTransport ? 0 : rules.PanicLeadMs;
        var instant = Math.Max(start, at!.Value + lead * NsPerMs);
        var parts = new List<HeldPart>();
        var later = new List<HeldLater>();
        foreach (var o in targets)
        {
            var plan = p.Show.Panic.FirstOrDefault(x => x.OutputId == o.Id);
            var oc = outcome ?? plan?.Outcome ?? rules.DefaultOutcome;
            if (oc == PanicOutcome.Safe && plan?.SafeLook is not { IsNone: false })
                oc = PanicOutcome.Black;
            if (oc == PanicOutcome.Shutter && !LinkedDevices(p, o).Any())
                continue;
            var ms = fadeMs ?? plan?.FadeMs ?? rules.DefaultFadeMs;
            // Over an output the air has black already the hold shows nothing, and keeps it black when a way back runs first: it has no fade
            // to come down over. One that stands lit as the line would leave it is held once it no longer does.
            if (oc is PanicOutcome.Safe or PanicOutcome.Shutter or PanicOutcome.Freeze or PanicOutcome.FxOff && IsAt(o.Id, oc))
                later.Add(new HeldLater(o.Id, oc, ms));
            else if (PanicPart([o.Id], false, oc, _air.EffectiveBlackout || _airLevels?.Gain(o.Id, now) <= 0 ? 0 : ms, instant) is { } part)
                parts.Add(part);
        }
        // An output added while the line waits is taken at the default outcome: with no look planned black for SAFE, and with no projector
        // linked nothing for SHUTTER.
        if (every && PanicPart(named, true, (outcome ?? rules.DefaultOutcome) switch
            {
                PanicOutcome.Safe => PanicOutcome.Black,
                PanicOutcome.Shutter => null,
                var oc => oc,
            }, fadeMs ?? rules.DefaultFadeMs, instant) is { } others)
            parts.Add(others);
        return new HeldAir(ticket, true, named, every, parts, laid) { SinceUnixMs = Services.Wall.UnixMs, Later = later, InstantNs = instant };
    }

    /// <summary>An outcome's hold over some outputs: dark over the panic's fade (SAFE over the half its dip takes, never its look), still
    /// for the outcomes that leave the light on.</summary>
    private static HeldPart? PanicPart(ImmutableArray<string> outputs, bool others, PanicOutcome? outcome, int fadeMs, long start)
    {
        var ns = Math.Clamp(fadeMs, 0, 10_000) * NsPerMs;
        return outcome switch
        {
            null => null,
            PanicOutcome.Freeze => new HeldPart(AirHold.Kept(outputs, others, start), HeldFor.Air),
            PanicOutcome.FxOff => new HeldPart(AirHold.Kept(outputs, others, start), HeldFor.Effects),
            PanicOutcome.Shutter => new HeldPart(AirHold.Dark(outputs, others, start, ns, silent: false), HeldFor.PanicShutters),
            PanicOutcome.Safe => new HeldPart(AirHold.Dark(outputs, others, start, ns / 2, silent: true), HeldFor.Air),
            PanicOutcome.Hard => new HeldPart(AirHold.Dark(outputs, others, start, 0, silent: true), HeldFor.Air),
            _ => new HeldPart(AirHold.Dark(outputs, others, start, ns, silent: true), HeldFor.Air),
        };
    }

    /// <summary>Where a PANIC's words begin to name outputs (its ON), or -1 when it takes every one: a later ALL takes the names back.</summary>
    private static int NamesFrom(List<string> args)
    {
        var on = args.FindLastIndex(w => w.Equals("ON", StringComparison.OrdinalIgnoreCase));
        return on > args.FindLastIndex(w => w.Equals("ALL", StringComparison.OrdinalIgnoreCase)) ? on : -1;
    }

    /// <summary>A PANIC's words without the outputs they name, and how many names they had.</summary>
    private static (List<string> Bare, int Names) WithoutNames(List<string> args)
    {
        var bare = new List<string>();
        var names = 0;
        for (var i = 0; i < args.Count; i++)
        {
            if (!args[i].Equals("ON", StringComparison.OrdinalIgnoreCase))
            {
                bare.Add(args[i]);
                continue;
            }
            while (i + 1 < args.Count && args[i + 1].ToUpperInvariant() is not ("FADE" or "HERE" or "ALL"))
            {
                i++;
                names++;
            }
        }
        return (bare, names);
    }

    /// <summary>A hold whose line's turn is over: from here each output it covers comes back on its own, once the air itself is dark or
    /// still there. A part that never came down goes at once.</summary>
    private void LetGo(HeldAir h, long now)
    {
        h.OverNs = now;
        h.Later.Clear();
        var parts = new List<HeldPart>();
        foreach (var part in h.Parts.Where(x => now > x.Hold.Down.StartLeaderNs))
        {
            foreach (var o in Store.Project.Outputs.Where(o => part.Hold.Covers(o.Id)))
                parts.Add(new HeldPart(part.Hold with { Outputs = [o.Id], Others = false }, part.WaitsFor) { HasBegun = true });
        }
        if (h.IsSaid)
        {
            var ms = (Services.Mono.NowNs - h.LaidMonoNs) / NsPerMs;
            Journal.Add("hold", string.Create(CultureInfo.InvariantCulture, $"let go after {ms} ms: {ShownLine(h.Ticket)} by {h.Ticket.Session.ClientName}"));
        }
        h.Parts = parts;
    }

    /// <summary>Moves every part let go towards the air's own picture. When its light comes back is read again on every tick until it
    /// begins to, so a way back that runs meanwhile ends the wait, and a second press lengthens it.</summary>
    private bool BringBack(long now)
    {
        var changed = false;
        for (var i = 0; i < _holds.Count;)
        {
            var h = _holds[i];
            if (h.OverNs is { } over)
            {
                for (var j = 0; j < h.Parts.Count;)
                {
                    if (!BringBack(h.Parts[j], over, now, ref changed))
                    {
                        j++;
                        continue;
                    }
                    h.Parts.RemoveAt(j);
                    changed = true;
                }
                if (h.Parts.Count == 0)
                {
                    _holds.RemoveAt(i);
                    changed = true;
                    continue;
                }
            }
            i++;
        }
        return changed;
    }

    /// <summary>True when the part has nothing left to hold.</summary>
    private bool BringBack(HeldPart part, long over, long now, ref bool changed)
    {
        var hold = part.Hold;
        if (hold.IsUp(now))
            return true;
        var from = AirHoldsFrom(part, over, now);
        if (hold.Still)
            return from is null || now >= from;
        var ahead = DrawnAheadNs();
        if (hold.Up is { } up && now + ahead >= up.StartLeaderNs)
            return false;
        if (from == long.MaxValue)
            return false;
        var after = MakeSafe.ReturnAfterMs * NsPerMs + ahead;
        var soonest = now + after;
        var wanted = from is { } f ? Math.Max(soonest, f + after) : soonest;
        if (hold.Up is { } set && set.StartLeaderNs <= wanted && (from is null || set.StartLeaderNs >= from + after))
            return false;
        part.Hold = hold with { Up = new AirFade(hold.Down.At(wanted), 1, wanted, MakeSafe.ReturnMs * NsPerMs) };
        changed = true;
        return false;
    }

    /// <summary>How far ahead of the lane a frame may be drawn: the most latency an output names.</summary>
    private long DrawnAheadNs()
    {
        var ms = 0.0;
        foreach (var o in Store.Project.Outputs)
            ms = Math.Max(ms, o.LatencyMs);
        return (long)(Math.Clamp(ms, 0, 1000) * NsPerMs);
    }

    /// <summary>The instant from which the air itself holds the part's output as the part does: null when it is so already or nothing on
    /// the air will make it so (a line refused, a way back behind it), <see cref="long.MaxValue"/> while an answer is waited for.</summary>
    private long? AirHoldsFrom(HeldPart part, long over, long now)
    {
        if (part.WaitsFor == HeldFor.Shutter)
            return over + MakeSafe.ShutterBladesMs * NsPerMs;
        var id = part.Hold.Outputs[0];
        OutputPanicAir? air = null;
        foreach (var o in _air.Panic?.Outputs ?? [])
        {
            if (o.OutputId == id)
                air = o;
        }
        if (part.Hold.Still)
        {
            return air?.Outcome switch
            {
                PanicOutcome.Freeze => air.Level.StartLeaderNs,
                PanicOutcome.FxOff when part.WaitsFor == HeldFor.Effects => AnsweredFrom(part, [FxLineKey], air, over, now),
                _ => null,
            };
        }
        if (_air.EffectiveBlackout)
            return null;
        long? from = air switch
        {
            { Outcome: PanicOutcome.Safe, Safe: not null } => air.SafeFromLeaderNs,
            { Outcome: PanicOutcome.Shutter } when part.WaitsFor == HeldFor.PanicShutters => AnsweredFrom(part, ShuttersHeldFor(id), air, over, now),
            not null when PanicMath.Darkens(air.Outcome) => air.Level.StartLeaderNs + air.Level.DurationNs,
            _ => null,
        };
        if (_air.Master is { To: 0 } master)
            from = Math.Min(from ?? long.MaxValue, master.StartLeaderNs + master.DurationNs);
        return from;
    }

    /// <summary>From when on a panic's projectors, or its effects, have answered: a shutter that was taken closes a moment after its
    /// answer, one refused or not sent holds nothing. No answer is waited for longer than <see cref="MakeSafe.AnswerMs"/> past the panic's
    /// instant.</summary>
    private long AnsweredFrom(HeldPart part, string[] keys, OutputPanicAir air, long over, long now)
    {
        if (part.AnsweredNs is null && !keys.Any(k => _panicLines.TryGetValue(k, out var line) && !line.IsAnswered))
        {
            var taken = part.WaitsFor == HeldFor.PanicShutters && keys.Any(k => _panicLines.TryGetValue(k, out var line) && line.IsTaken);
            part.AnsweredNs = taken ? now + MakeSafe.ShutterBladesMs * NsPerMs : now;
        }
        return Math.Min(part.AnsweredNs ?? long.MaxValue, Math.Max(over, air.Level.StartLeaderNs) + MakeSafe.AnswerMs * NsPerMs);
    }

    // ---- The picture a freeze keeps -----------------------------------------------------------------------------------------------

    /// <summary>The freezes whose picture the render thread has not drawn yet, the oldest first, each output in one at most.</summary>
    private volatile FreezeTake[] _takes = [];

    /// <summary>What a panic froze by the change of the air under way: said to the render thread once the levels hold it.</summary>
    private FrozenTake? _takeDue;

    /// <summary>What a freeze let go of and no frame has drawn since: drawn live once more on the next frame, whatever holds it still by
    /// then, so what begins to hold it right behind the freeze's end keeps what it was let go to and never the freeze's own picture.</summary>
    private volatile FreezeTake? _letGo;

    /// <summary>The same where the change of a panic under way let go: said to the render thread once the levels have let go too.</summary>
    private FreezeTake? _letGoDue;

    /// <summary>The outputs whose picture the air's freeze keeps, or will once it is drawn, and the size it is kept at. One switched off
    /// meanwhile keeps its own; one that was off as the freeze began has none until it is on.</summary>
    private readonly Dictionary<string, (int Width, int Height)> _frozenOutputs = new(StringComparer.Ordinal);

    /// <summary>The freeze whose picture is to be drawn next (null: none). Read by the render thread before it reads the snapshot, so the
    /// snapshot it then reads is never older than the freeze. What was let go of comes behind the freezes, with the show as it is now.</summary>
    internal FreezeTake? TakeNow
    {
        get
        {
            foreach (var take in _takes)
                if (!take.IsDone)
                    return take;
            return _letGo is { IsDone: false } letGo ? letGo.Live(_snapshot, _airLevels) : null;
        }
    }

    /// <summary>What the air's freeze holds may have moved, by a change of the air or by an edit (called with both in force and published):
    /// an output it takes hold of now, one switched on or resized under it included, keeps the picture of this turn, drawn from the show as
    /// it is now however many lines run before the next frame; an output it let go of keeps none. The LED rig and the sends that follow the
    /// air keep theirs of the turn their own hold began, which is not every output's: the rig holds with the first output that is frozen, a
    /// send once no output shows the live show.</summary>
    private void FreezeMoved(AirState before, Project from)
    {
        if (!Freezes(before) && !Freezes(_air))
            return;
        var now = LeaderNowNs;
        var project = Store.Project;
        // What a panic froze at its own instant, come since the last change, keeps the picture of that instant's frame.
        foreach (var o in from.Outputs)
            if (o.Enabled && IsFrozen(before, o.Id, now))
                _frozenOutputs.TryAdd(o.Id, (o.Width, o.Height));
        var gone = _frozenOutputs.Keys.Where(id => !IsFrozen(_air, id, now)).ToList();
        foreach (var id in gone)
            _frozenOutputs.Remove(id);
        var taken = ImmutableArray.CreateBuilder<string>();
        foreach (var o in project.Outputs)
        {
            var size = (o.Width, o.Height);
            if (!o.Enabled || !IsFrozen(_air, o.Id, now) || (_frozenOutputs.TryGetValue(o.Id, out var kept) && kept == size))
                continue;
            _frozenOutputs[o.Id] = size;
            taken.Add(o.Id);
        }
        var (rig, sends) = (RigFrozen(_air, project, now), SendsFrozen(_air, project, now));
        var took = new FrozenTake(taken.ToImmutable(), null)
        {
            Rig = rig && !RigFrozen(before, from, now),
            Sends = sends && !SendsFrozen(before, from, now),
        };
        // A freeze let go of before its picture was drawn owes one still.
        var undrawn = _takes.Where(t => !t.IsDone).Select(t => t.Left(id => !IsFrozen(_air, id, now), !rig, !sends).Picture).ToList();
        _takes =
        [
            .. _takes.Where(t => !t.IsDone)
                .Select(t => t.Left(id => !taken.Contains(id) && IsFrozen(_air, id, now), rig && !took.Rig, sends && !took.Sends))
                .Where(t => !t.Picture.IsEmpty),
        ];
        LetGoOf(took, undrawn, gone, gone.Count > 0 || (!rig && RigFrozen(before, from, now)) || (!sends && SendsFrozen(before, from, now)),
            !ReferenceEquals(before.Panic, _air.Panic), now);
        if (took.IsEmpty)
            return;
        if (ReferenceEquals(before.Panic, _air.Panic))
            PublishTake(took);
        else
            _takeDue = took;
    }

    /// <summary>What is still to be drawn live since a freeze let go of it: what the change under way let go of, with what was so before and
    /// has not been drawn and what froze and was let go of undrawn, less what a freeze takes its own picture of now. An output a waiting line
    /// holds still already is not let go of: it stays as it is, as do the LED rig while any output does and the sends while every one
    /// does.</summary>
    private void LetGoOf(FrozenTake took, List<FrozenTake> undrawn, List<string> gone, bool any, bool withLevels, long now)
    {
        var before = _letGoDue ?? _letGo;
        if (before is { IsDone: false })
            undrawn.Add(before.Picture);
        else
            before = null;
        var project = Store.Project;
        var outputs = ImmutableArray.CreateBuilder<string>();
        var (held, free) = (false, false);
        foreach (var o in project.Outputs)
        {
            if (!o.Enabled)
            {
                // One that is off draws nothing: it is told to forget what it held, or draws once more if it is on by then.
                if (gone.Contains(o.Id) || undrawn.Exists(t => t.Covers(o.Id)))
                    outputs.Add(o.Id);
                continue;
            }
            var still = _holds.Exists(h => h.Parts.Exists(x => x.Hold.Still && x.Hold.Lies(now) && x.Hold.Covers(o.Id)));
            var live = !still && !IsFrozen(_air, o.Id, now);
            held |= still;
            free |= live;
            if (!took.Covers(o.Id) && (undrawn.Exists(t => t.Covers(o.Id)) || (any && live)))
                outputs.Add(o.Id);
        }
        var owed = new FrozenTake(outputs.ToImmutable(), null)
        {
            Rig = !took.Rig && (undrawn.Exists(t => t.Rig) || (any && !held && !RigFrozen(_air, project, now))),
            Sends = !took.Sends && (undrawn.Exists(t => t.Sends) || (any && free && !SendsFrozen(_air, project, now))),
        };
        // The same one while nothing of it moved, so the render thread's word that it is drawn is not lost.
        if (before is not null && owed.Rig == before.Picture.Rig && owed.Sends == before.Picture.Sends && owed.Outputs.SequenceEqual(before.Picture.Outputs))
            return;
        var next = owed.IsEmpty ? null : new FreezeTake(_snapshot, owed);
        if (withLevels || _letGoDue is not null)
            (_letGo, _letGoDue) = (null, next);
        else
            _letGo = next;
    }

    private void PublishTake(FrozenTake took) => _takes = [.. _takes, new FreezeTake(_snapshot, took with { Look = _airLevels })];

    private static bool Freezes(AirState air)
    {
        if (air.Frozen)
            return true;
        foreach (var o in air.Panic?.Outputs ?? [])
        {
            if (o.Outcome == PanicOutcome.Freeze)
                return true;
        }
        return false;
    }

    private static bool IsFrozen(AirState air, string outputId, long now) => air.Frozen || FreezeOf(air, outputId) <= now;

    /// <summary>Whether the LED fixtures bound to no output keep their colours: while any output that is on is frozen.</summary>
    private static bool RigFrozen(AirState air, Project project, long now) =>
        air.Frozen || project.Outputs.Any(o => o.Enabled && IsFrozen(air, o.Id, now));

    /// <summary>Whether a send that follows the air keeps its picture: once an output that is on is frozen and none shows the live show.
    /// With none on it holds with FREEZE.</summary>
    private static bool SendsFrozen(AirState air, Project project, long now)
    {
        var (any, held) = (false, false);
        foreach (var o in project.Outputs)
        {
            if (!o.Enabled)
                continue;
            any = true;
            if (IsFrozen(air, o.Id, now))
                held = true;
            else if ((air.PatternKind is null || !(air.PatternOutputs.IsDefaultOrEmpty || air.PatternOutputs.Contains(o.Id)))
                     && air.Panic?.Outputs.Any(x => x.OutputId == o.Id && x.Outcome == PanicOutcome.Safe) != true)
                return false;
        }
        return any ? held : air.Frozen;
    }

    /// <summary>The leader instant from which a panic freezes the output, null when none does.</summary>
    private static long? FreezeOf(AirState air, string outputId)
    {
        foreach (var o in air.Panic?.Outputs ?? [])
        {
            if (o.OutputId == outputId)
                return o.Outcome == PanicOutcome.Freeze ? o.Level.StartLeaderNs : null;
        }
        return null;
    }

    /// <summary>The holds' leader instants by a step of the show clock.</summary>
    private void RebaseHolds(long delta)
    {
        for (var i = 0; i < _heldWaiting.Count; i++)
            _heldWaiting[i] = _heldWaiting[i] with { HeardLeaderNs = _heldWaiting[i].HeardLeaderNs + delta };
        foreach (var h in _holds)
        {
            h.OverNs += delta;
            h.InstantNs += delta;
            foreach (var part in h.Parts)
            {
                part.Hold = part.Hold.Stepped(delta);
                part.AnsweredNs += delta;
            }
        }
    }
}

/// <summary>The show as a freeze met it, for the one frame that draws the picture the freeze keeps.</summary>
internal sealed class FreezeTake(EngineSnapshot snapshot, FrozenTake picture, FreezeTake? of = null)
{
    private volatile bool _done;

    public EngineSnapshot Snapshot { get; } = snapshot;

    public FrozenTake Picture { get; } = picture;

    public bool IsDone => _done;

    /// <summary>The frame is drawn (render thread).</summary>
    public void Done()
    {
        _done = true;
        of?.Done();
    }

    /// <summary>The same outputs for a frame of the show as it is now: once that is drawn, so is this.</summary>
    public FreezeTake Live(EngineSnapshot now, IAirLevels? look) => new(now, Picture with { Look = look }, this);

    /// <summary>What is left of the take: the outputs that still keep its picture, and whether the LED rig and the sends do. The same one
    /// while all do, so the render thread's word that it is drawn is not lost.</summary>
    public FreezeTake Left(Func<string, bool> keeps, bool rig, bool sends)
    {
        var left = Picture with { Outputs = Picture.Outputs.RemoveAll(id => !keeps(id)), Rig = Picture.Rig && rig, Sends = Picture.Sends && sends };
        return left.Outputs.Length == Picture.Outputs.Length && left.Rig == Picture.Rig && left.Sends == Picture.Sends ? this : new FreezeTake(Snapshot, left);
    }
}

/// <summary>The air's levels with the holds laid over them (null when the air is untouched), for what draws and sounds the air: the light
/// is the air's times the lowest hold's, so it is never lighter than either and moves without a step; the sound the same; the picture is
/// still where either holds it. Built on the lane at each change, read by plain loops that allocate nothing.</summary>
public sealed class HeldLevels : IAirLevels
{
    private readonly IAirLevels? _air;
    private readonly AirHold[] _holds;

    internal HeldLevels(IAirLevels? air, AirHold[] holds) => (_air, _holds) = (air, holds);

    public float Gain(string outputId, long leaderNs)
    {
        var level = 1f;
        foreach (ref readonly var h in _holds.AsSpan())
        {
            if (!h.Still && h.Covers(outputId))
                level = Math.Min(level, h.Level(leaderNs));
        }
        return level * (_air?.Gain(outputId, leaderNs) ?? 1f);
    }

    public SourceRef? Override(string outputId, long leaderNs) => _air?.Override(outputId, leaderNs);

    public bool Hold(string outputId, long leaderNs)
    {
        foreach (ref readonly var h in _holds.AsSpan())
        {
            if (h.Still && h.Lies(leaderNs) && h.Covers(outputId))
                return true;
        }
        return Keeps(outputId, leaderNs);
    }

    public bool Keeps(string outputId, long leaderNs) => _air?.Hold(outputId, leaderNs) ?? false;

    public float AudioGain(long leaderNs)
    {
        var level = 1f;
        foreach (ref readonly var h in _holds.AsSpan())
        {
            if (h.Silent)
                level = Math.Min(level, h.Level(leaderNs));
        }
        return level * (_air?.AudioGain(leaderNs) ?? 1f);
    }

    /// <summary>True while a hold for a blackout lies: the identify card and a scan's own frame, drawn past the gain, stay out.</summary>
    public bool IsBlack(long leaderNs)
    {
        foreach (ref readonly var h in _holds.AsSpan())
        {
            if (h.Black && h.Lies(leaderNs))
                return true;
        }
        return false;
    }
}
