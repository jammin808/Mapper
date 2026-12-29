using System.Collections.Immutable;
using PlayMap.Core;
using PlayMap.Core.Bus;
using PlayMap.Core.Model;
using PlayMap.Core.Show;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Playback;

namespace PlayMap.Engine;

/// <summary>What the audience-facing switches say. Checked before any content code runs: blackout wins over
/// everything, then a pattern override, then the show.</summary>
public sealed record AirState(
    bool Blackout,
    bool Frozen,
    /// <summary>A test pattern over outputs ("pattern.grid"); null = the show.</summary>
    string? PatternKind,
    /// <summary>The outputs the pattern covers; empty = all.</summary>
    ImmutableArray<string> PatternOutputs,
    /// <summary>Show each output's name and number until this leader instant (0 = off).</summary>
    long IdentifyUntilLeaderNs,
    /// <summary>A Patterns desk's blackout fact (from its Interactive fact lines or its STATE).</summary>
    bool PatternsBlackout,
    bool FollowPatternsBlackout,
    long Revision)
{
    public static readonly AirState Initial = new(false, false, null, [], 0, false, true, 0);

    public bool EffectiveBlackout => Blackout || (FollowPatternsBlackout && PatternsBlackout);

    public bool PatternCovers(string outputId) =>
        PatternKind is not null && (PatternOutputs.IsDefaultOrEmpty || PatternOutputs.Contains(outputId, StringComparer.Ordinal));

    /// <summary>The grand master over every output (wp2-show).</summary>
    public AirFade Master { get; init; } = AirFade.Full;

    /// <summary>A panic in force, or null (wp2-show).</summary>
    public PanicAir? Panic { get; init; }

    /// <summary>The edit overlay on the wall (wp2-wall).</summary>
    public OverlayState Overlay { get; init; } = OverlayState.Off;
}

/// <summary>Everything the render thread needs for one frame, published as one immutable value.</summary>
public sealed record EngineSnapshot(ProjectSnapshot Project, PlaybackSnapshot Playback, AirState Air)
{
    /// <summary>The blind draft, for the desk's draft view only (never an output) (wp2-blind).</summary>
    public ProjectSnapshot? Draft { get; init; }

    /// <summary>A blind commit scheduled at a leader instant: the render thread draws its root from that frame on (wp2-blind).</summary>
    public PendingCommit? Pending { get; init; }
}

/// <summary>A blind commit waiting for its boundary: the root it publishes, the leader instant it takes effect, its label and how
/// many changes it carries.</summary>
public sealed record PendingCommit(Project Root, long EffectiveLeaderNs, string Label, int Changes);

/// <summary>Actions the engine asks of the network edge (verbs that change links and sync).</summary>
public interface INetworkControl
{
    Task<string> LinkPatternsAsync(string? host, string? token, CancellationToken ct);

    Task<string> LinkStagewatchAsync(string? host, string? key, CancellationToken ct);

    Task<string> LeadAsync(string group, CancellationToken ct);

    Task<string> FollowAsync(string group, string nodeId, CancellationToken ct);

    /// <summary>Starts pulling missing media from peers: journals what was queued, the fetch's accepted row, before any row of its
    /// pulls (a peer can end them at once), and answers it; a fetch that cannot start throws, and starts no pull.</summary>
    Task<string> FetchAsync(IReadOnlyList<MediaItem> items, string? fromNode, CancellationToken ct);
}

/// <summary>The services an engine is built from. Every edge is a seam: a headless node or a test passes
/// fakes, the real exe passes the modules. Partial: a module's later services are init properties in their
/// own file, so adding one never moves the positional ones.</summary>
public sealed partial record EngineServices(
    NodeSettings Settings,
    IMonoClock Mono,
    ShowWallClock Wall,
    NetworkClock Clock,
    IMediaBackend? Media,
    IOutputBackend Outputs,
    IScanBackend Scan,
    INetworkView Network,
    INetworkControl? NetworkControl,
    string? JournalPath,
    string? ProjectFolder)
{
    /// <summary>The build this node reports: its product version as STATE's "version" (the same for every build of a release), its
    /// whole build identity as HEALTH's "build" and in the context's machine item and the journal's start line.</summary>
    public BuildInfo Build { get; init; } = BuildInfo.Current;

    public static EngineServices ForTests(IMonoClock? mono = null)
    {
        var m = mono ?? new ManualClock(1_000_000_000);
        var wall = new ShowWallClock(m, 1_760_000_000_000);
        return new EngineServices(NodeSettings.CreateDefault("Test node") with { NodeId = "0badc0de", Token = "" }, m, wall,
            new NetworkClock(m), null, NullBackends.Instance, NullBackends.Instance, NullBackends.Instance, null, null, null);
    }
}

/// <summary>The node. One instance per engine process: the project's single writer, the playlists'
/// transports, the air, the journal — and the <see cref="IWireEndpoint"/> every transport hands its lines to.
/// All state is written on the <see cref="ControlLane"/>; readers take <see cref="Snapshot"/>.</summary>
public sealed partial class EngineCore : IWireEndpoint, IAsyncDisposable
{
    private readonly ControlLane _lane = new();
    private readonly Timer _ticker;
    private readonly Lock _stateGate = new();
    private volatile EngineSnapshot _snapshot;
    private AirState _air = AirState.Initial;
    private long _factsRevision;
    private long _motion;
    private long _movedAtNs = long.MinValue;
    private ((long State, long Quantum, long Motion) Key, string Json) _stateCache = ((-1, 0, 0), "");
    private readonly StateParts _stateParts;
    private StateWriteTime? _lastStateWrite;
    private double _longestStateMs;
    private string? _projectPath;
    private bool _dirty;
    private int _stopping;

    /// <summary>The store this line's document edits go to while it runs on the lane (a session's blind draft), else null.</summary>
    private ProjectStore? _lineStore;

    /// <summary>Who the line running on the lane is from (its session's name), else null: the node's own work.</summary>
    private string? _lineWho;

    public EngineCore(EngineServices services, Project? project = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
        _stateParts = new StateParts(services.Mono);
        // The undo window counts on the node's clock, as the control gestures that close inside it do; each step records who made it
        // (the line's session, else the node) and when on the show's wall clock.
        Store = new ProjectStore(project ?? Project.CreateDefault(services.Settings.Name), () => services.Mono.NowNs / 1_000_000)
        {
            Who = EditorNow,
            WallMs = () => services.Wall.UnixMs,
        };
        Journal = new Journal(services.JournalPath, () => services.Wall.UnixMs);
        Playback = new PlaybackLanes(MediaDurationNs);
        Playback.Reconcile(Store.Project);
        _snapshot = new EngineSnapshot(Store.Current, Playback.Snapshot, _air);
        Store.Changed += OnProjectChanged;
        var lastPlayback = Playback.Snapshot;
        Playback.Changed += snap =>
        {
            var before = lastPlayback;
            lastPlayback = snap;
            Republish();
            PublishAnchors(before, snap);
            RaiseItemEvents(before, snap);
        };
        _lane.Faulted += ex => Journal.Add("fault", Journal.Describe(ex), ok: false);
        RouteModules();
        _ticker = new Timer(_ => _lane.Post(Tick), null, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10));
    }

    public EngineServices Services { get; }

    public ProjectStore Store { get; }

    /// <summary>Where this line's document edits go: the session's blind draft while it edits blind, else the live store. Set and
    /// cleared inside the router on the lane only; transport, air, show state and runtime facts use <see cref="Store"/>.</summary>
    internal ProjectStore Edits => _lineStore ?? Store;

    /// <summary>Who an edit applied now is by, as its undo step records it: the line's session on the lane, else the node itself.</summary>
    private string EditorNow() => _lineWho ?? SystemSession.ClientName;

    /// <summary>On the lane: <paramref name="run"/> with <see cref="EditorNow"/> naming <paramref name="session"/> for its length.</summary>
    private T By<T>(SessionInfo session, Func<T> run)
    {
        var outer = _lineWho;
        _lineWho = session.ClientName;
        try
        {
            return run();
        }
        finally
        {
            _lineWho = outer;
        }
    }

    /// <summary>An off-lane verb's document edit: posted to the lane, applied to the session's blind draft or the live store, answered
    /// with the store's own result (refusals included). An edit whose turn on the lane comes once the node has begun to stop is
    /// refused with <see cref="StoppingWords"/> and changes nothing, unless it is the node's own.</summary>
    public Task<EditResult> EditAsync(SessionInfo session, string label, Func<Project, Project> edit, string? coalesceKey = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        return _lane.RunAsync(() => RefusedAsStopping(session)
            ? EditResult.Refused(StoppingWords, Store.Current.Revision)
            : By(session, () => (DraftOf(session) ?? Store).Apply(label, edit, coalesceKey)));
    }

    /// <summary>On the lane, for a line answered off it: the store its document edits go to (the session's blind draft, else live).
    /// Once the node has begun to stop there is none for a line from outside the node: the line passed the door before the stop, but
    /// its edit waited for the lane, and it is refused with <see cref="StoppingWords"/> there.</summary>
    private ProjectStore EditsFor(SessionInfo session) =>
        RefusedAsStopping(session) ? throw new EditRefusedException(StoppingWords) : DraftOf(session) ?? Store;

    /// <summary>An off-lane line's answer once the node has begun to stop.</summary>
    private static CommandReply StoppedReply() => CommandReply.Fail(StoppingWords);

    /// <summary>An off-lane edit's refusal once the node has begun to stop.</summary>
    private EditResult StoppedEdit() => EditResult.Refused(StoppingWords, Store.Current.Revision);

    /// <summary>The blind draft a session's document edits go to, or null for the live store: the show's (wp2-blind), or a test's
    /// stand-in for it.</summary>
    private ProjectStore? DraftOf(SessionInfo session) => DraftForTests?.Invoke(session) ?? BlindStoreFor(session);

    /// <summary>A test's stand-in for the show's blind draft: the store a session's document edits go to, on the lane and off it,
    /// through the same router (null in a running node, where the show's gate decides).</summary>
    internal Func<SessionInfo, ProjectStore?>? DraftForTests { get; set; }

    /// <summary>A test's hold on a line's row: awaited by the line's dispatcher once the line is answered and just before it writes the
    /// line's row (a member's air line, answered and written within one turn of the lane, has none), with whether the line holds
    /// work behind that row (<see cref="AfterRow"/>), so a test can make the row as late as a busy machine makes it and read what
    /// reaches the journal first. A hold that throws loses the row and none of the line's held work: the dispatcher still takes it.
    /// Null in a running node.</summary>
    internal Func<WireLine, bool, Task>? RowHeldForTests { get; set; }

    /// <summary>On the lane, an off-lane verb's document edit with <see cref="Edits"/> on the session's store for its length, so the
    /// handler reads what it checks and writes its edit in one store (the session's blind draft, else live). Once the node has begun to
    /// stop it runs nothing for a line from outside the node and answers <paramref name="stopped"/>'s refusal with
    /// <see cref="StoppingWords"/>.</summary>
    private T EditsInto<T>(SessionInfo session, Func<T> handler, Func<T> stopped)
    {
        if (RefusedAsStopping(session))
            return stopped();
        _lineStore = DraftOf(session);
        try
        {
            return By(session, handler);
        }
        finally
        {
            _lineStore = null;
        }
    }

    public PlaybackLanes Playback { get; }

    public Journal Journal { get; }

    public ControlLane Lane => _lane;

    /// <summary>The frame's inputs for the render thread: lock-free, never torn.</summary>
    public EngineSnapshot Snapshot => _snapshot;

    public AirState Air => _air;

    /// <summary>The leader's clock now (this node's own when it leads nothing).</summary>
    public long LeaderNowNs => Services.Clock.NowNs;

    public string? ProjectPath => _projectPath;

    public bool Dirty => _dirty;

    public event Action<long>? StateChanged;

    public event Action<long>? ProjectChanged;

    /// <summary>True while any playlist plays (the wire pushes STATE at least every second then).</summary>
    public bool IsAnimating => Playback.Snapshot.Playlists.Values.Any(p => p.Clip.State == Core.Playback.TransportState.Playing);

    /// <summary>What every line hears once the node has begun to stop (<see cref="BeginStop"/>).</summary>
    internal const string StoppingWords = "the node is stopping — it takes no more lines";

    /// <summary>True once the node has begun to stop: no line from outside the node runs on it from then on.</summary>
    internal bool Stopping => Volatile.Read(ref _stopping) != 0;

    /// <summary>The node stops taking lines. From this call on, every line that enters — through <see cref="HandleAsync"/> (the wire,
    /// the web port, MCP, OSC, the assistant, an approval) or fired by a binding (<see cref="RunBindingLineAsync"/>) — and every line
    /// still waiting for the lane is refused with <see cref="StoppingWords"/>. The host calls it as it begins to stop, before it closes
    /// any door or part, so no line source it closes later (a binding, an OSC socket, a link) can start work on a part it has closed
    /// already. The node's own work still runs: its own lines (<see cref="SystemSession"/>: a panic's shutters and effects, sent on
    /// the panic's instant while the projector links are still open — a panic put back after a restart takes its shutters as
    /// closed), and its last work (the recovery record, the journal), which goes to the lane and the journal directly, never as a
    /// line. Thread-safe; a second call changes nothing.</summary>
    internal void BeginStop() => Interlocked.Exchange(ref _stopping, 1);

    /// <summary>True when a line from this session is refused because the node has begun to stop: any line but the node's own.</summary>
    private bool RefusedAsStopping(SessionInfo session) =>
        Stopping && !string.Equals(session.Transport, SystemSession.Transport, StringComparison.Ordinal);

    /// <summary>A line that arrived once the node began to stop: refused with the words, and journalled as any refusal of its verb is
    /// (when <paramref name="journal"/>: a binding's gesture is journalled by its owner, once) — an operations line with every
    /// secret the node holds masked, as <see cref="RunOpsAsync"/> keeps it.</summary>
    private CommandReply RefusedStopping(WireLine line, SessionInfo session, bool journal)
    {
        if (journal && VerbCatalog.Match(line) is { } m && IsJournalled(m.Spec))
        {
            var shown = IsOpsVerb(m.Spec) && !_routes.TryOffLane(m.Spec.Name, out _) ? OpsShown(m.Spec, line) : VerbCatalog.Redacted(line);
            Journal.Add("refused", StoppingWords, session.ClientName, shown, false);
        }
        return CommandReply.Fail(StoppingWords);
    }

    /// <summary>Network facts and output health changed (the edges call this; STATE's revision moves).</summary>
    public void FactsChanged()
    {
        Interlocked.Increment(ref _factsRevision);
        StateChanged?.Invoke(StateKey());
    }

    /// <summary>Something STATE shows moved with time outside the project, the playback and the air (a rolling source's frame, a
    /// chase's code): STATE is written afresh on its next read, and its revision stays where it is, so pushes do not rise to that
    /// rate; the transports count the node as animating a while after (<see cref="PlayMap.Net.INodeActivity.IsAnimating"/>), so
    /// its listeners hear it at least once a second. Called on the lane's tick only when what is shown moved, so STATE is not
    /// written again while it stands still.</summary>
    private void Moved()
    {
        Interlocked.Increment(ref _motion);
        Volatile.Write(ref _movedAtNs, Services.Mono.NowNs);
    }

    public ValueTask<CommandReply> HandleAsync(WireLine line, SessionInfo session, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(session);
        if (ct.IsCancellationRequested)
            return ValueTask.FromResult(CommandReply.Fail("cancelled"));
        if (RefusedAsStopping(session))
            return ValueTask.FromResult(RefusedStopping(line, session, journal: true));
        // A shown copy (its secret words replaced by the marker) stands for a line kept elsewhere: it never runs.
        if (VerbCatalog.IsShownCopy(line))
            return ValueTask.FromResult(CommandReply.Fail("this is a shown copy — its secret words were kept back where it was shown; "
                + "the line runs only from the record that holds them (APPROVE its proposal)"));
        if (TryOffLane(line, session, ct, out var offLane))
            return new ValueTask<CommandReply>(offLane);
        if (TryOps(line, session, ct, out var ops))
            return new ValueTask<CommandReply>(ops);
        return new ValueTask<CommandReply>(HandleOnLaneAsync(line, session, ct));
    }

    /// <summary>True with the answer under way when a package answers the line's verb off the lane.</summary>
    private bool TryOffLane(WireLine line, SessionInfo session, CancellationToken ct, out Task<CommandReply> reply)
    {
        if (VerbCatalog.Match(line) is not { } m || !_routes.TryOffLane(m.Spec.Name, out var handler))
        {
            reply = Task.FromResult(CommandReply.Fail("not answered off the lane"));
            return false;
        }
        reply = RunOffLaneAsync(m.Spec, handler, line.Words.Skip(m.Words).ToList(), line, session, ct);
        return true;
    }

    /// <summary>A package's off-lane verb: the door (pairing, the node-to-node rule, a quoted path read as typed) and the show's gate
    /// (reading published state) first, then its handler; faults and the journal follow the router's rules. Its document edits go
    /// through <see cref="EditAsync"/>.</summary>
    private async Task<CommandReply> RunOffLaneAsync(VerbSpec spec, Func<VerbCall, Task<CommandReply>> handler, List<string> args, WireLine line,
        SessionInfo session, CancellationToken ct)
    {
        CommandReply reply;
        Exception? fault = null;
        var call = new VerbCall(spec, args, line, session, ct);
        try
        {
            reply = Admission(spec, line, line.Count - args.Count, session) ?? Gate(spec, line, session, call) ?? await handler(call).ConfigureAwait(false);
        }
        catch (EditRefusedException refused)
        {
            reply = CommandReply.Fail(refused.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            reply = CommandReply.Fail("cancelled — whether it took effect is not known; check STATE");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            fault = ex;
            reply = CommandReply.Fail($"the node faulted on this line ({ex.GetType().Name}) — logged");
        }
        try
        {
            if (RowHeldForTests is { } hold)
                await hold(line, call.HoldsAfterRow).ConfigureAwait(false);
            if (fault is not null)
                Journal.Add("fault", $"{spec.Name}: {Journal.Describe(fault)}", session.ClientName, VerbCatalog.Redacted(line), false);
            else if (!reply.Silent && IsJournalled(spec))
                Journal.Add(reply.Ok ? "verb" : "refused", reply.Ok ? (reply.Effect.Length > 0 ? reply.Effect : VerbCatalog.Redacted(line)) : reply.Payload ?? "refused",
                    session.ClientName, VerbCatalog.Redacted(line), reply.Ok);
        }
        finally
        {
            BeginAfterRow(call.TakeAfterRow());
        }
        return reply;
    }

    /// <summary>The show's gate for a line answered off the lane: its refusal, or null to run it (an off-lane handler sends its edits to
    /// the session's draft itself, through <see cref="EditAsync"/>). What the gate leaves running (a proposal offered to an approval
    /// desk) goes behind the line's row through <paramref name="call"/>.</summary>
    private CommandReply? Gate(VerbSpec spec, WireLine line, SessionInfo session, VerbCall call)
    {
        CommandReply? refused = null;
        ProjectStore? lineStore = null;
        GateFleet(spec, line, session, ref refused);
        if (refused is null)
            GateLine(spec, line, session, call, ref refused, ref lineStore);
        return refused;
    }

    private async Task<CommandReply> HandleOnLaneAsync(WireLine line, SessionInfo session, CancellationToken ct)
    {
        LineTurn turn;
        try
        {
            turn = await _lane.RunAsync(() => RouteBehindRow(line, session, ct)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The lane took no more work (the node is closing): nothing of the line ran.
            turn = new LineTurn(null, ex, null);
        }
        try
        {
            if (RowHeldForTests is { } hold)
                await hold(line, turn.HoldsWork).ConfigureAwait(false);
            if (turn.Reply is not { } written)
                Journal.Add("fault", $"{line.Verb}: {Journal.Describe(turn.Fault!)}", session.ClientName, VerbCatalog.Redacted(line), false);
            else if (!written.Silent && IsJournalled(line))
                Journal.Add(written.Ok ? "verb" : "refused", written.Ok ? (written.Effect.Length > 0 ? written.Effect : VerbCatalog.Redacted(line)) : written.Payload ?? "refused",
                    session.ClientName, VerbCatalog.Redacted(line), written.Ok);
        }
        finally
        {
            BeginAfterRow(turn.TakeWork());
        }
        return turn.Reply ?? CommandReply.Fail($"the node faulted on this line ({turn.Fault!.GetType().Name}) — logged");
    }

    /// <summary>A line's turn on the lane: its reply, or (null) the fault its handler threw, the work its handler began behind its
    /// row (<see cref="AfterRow"/>), null when it began none, and the call a package's lane handler took (null for the router's own
    /// verbs), whose work handed over through it, by the handler or after the answer by work it left running, also waits for the
    /// row.</summary>
    private readonly record struct LineTurn(CommandReply? Reply, Exception? Fault, Action? AfterRow, VerbCall? Call = null)
    {
        /// <summary>True while work is held behind the line's row, not yet taken by its dispatcher.</summary>
        public bool HoldsWork => AfterRow is not null || Call is { HoldsAfterRow: true };

        /// <summary>The work held behind the line's row, taken once by its dispatcher once it has written the row (null when there is
        /// none); work handed to the call after that begins at once.</summary>
        public Action? TakeWork() => AfterRow + Call?.TakeAfterRow();
    }

    /// <summary>True while a line's handler runs on the lane (<see cref="RouteBehindRow"/>): <see cref="AfterRow"/> then holds the work it
    /// begins for the line's dispatcher. On the lane only.</summary>
    private bool _lineTurn;

    /// <summary>The work the line running on the lane began behind its row, null while it began none. On the lane only.</summary>
    private Action? _afterRow;

    /// <summary>The call the package's lane handler of the line running on the lane took, null for the router's own verbs. On the
    /// lane only.</summary>
    private VerbCall? _lineCall;

    /// <summary>The router on the lane for one line, the work its handler begins through <see cref="AfterRow"/>, and the call a
    /// package's lane handler took, held for the line's dispatcher. A handler refusing a word it cannot take
    /// (<see cref="EditRefusedException"/>) is a refusal like any other; any other throw is the line's fault. Either way the work it
    /// began before it threw, and its call, are handed back with it.</summary>
    private LineTurn RouteBehindRow(WireLine line, SessionInfo session, CancellationToken ct)
    {
        var (outerTurn, outerAfter, outerCall) = (_lineTurn, _afterRow, _lineCall);
        (_lineTurn, _afterRow, _lineCall) = (true, null, null);
        try
        {
            var reply = Route(line, session, ct);
            return new LineTurn(reply, null, _afterRow, _lineCall);
        }
        catch (EditRefusedException refused)
        {
            return new LineTurn(CommandReply.Fail(refused.Message), null, _afterRow, _lineCall);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new LineTurn(null, ex, _afterRow, _lineCall);
        }
        finally
        {
            (_lineTurn, _afterRow, _lineCall) = (outerTurn, outerAfter, outerCall);
        }
    }

    /// <summary>Begins work a line's handler or the show's gate starts and leaves running (a pull, a scan, a survey's import, a media
    /// import, a solve, a preflight's run, the node's own lines, hooks behind an answer, a takeover, a proposal's offer to a desk) once
    /// the line's own row is in the journal, so in the journal and in the context's recent rows
    /// every row of that work follows the row of the verb that began it (sent → accepted → applied → observed). In a line's turn on the
    /// lane the start is held for the line's dispatcher, which runs it once it has written the line's row — whatever that row says, a
    /// refusal or a fault too — or at once when the line writes none, on the dispatcher's thread and before the line is answered: a start
    /// only begins work that runs off the lane and touches none of the lane's state. Anywhere else (a tick, the node's own work) it runs
    /// at once. A handler answered off the lane hands its work to <see cref="VerbCall.AfterRow"/>, and its lane part to
    /// <see cref="ForLine"/>.</summary>
    internal void AfterRow(Action start)
    {
        ArgumentNullException.ThrowIfNull(start);
        if (_lane.IsOnLane && _lineTurn)
            _afterRow += start;
        else
            start();
    }

    /// <summary>On the lane, the lane part of a line answered off it: the work it begins through <see cref="AfterRow"/> goes behind that
    /// line's row with its handler's own.</summary>
    private T ForLine<T>(VerbCall call, Func<T> work)
    {
        var (outerTurn, outerAfter) = (_lineTurn, _afterRow);
        (_lineTurn, _afterRow) = (true, null);
        try
        {
            return work();
        }
        finally
        {
            if (_afterRow is { } held)
                call.AfterRow(held);
            (_lineTurn, _afterRow) = (outerTurn, outerAfter);
        }
    }

    /// <summary>The work a line began behind its row, begun by its dispatcher once the row is written (in a <c>finally</c>, so a row
    /// that throws, or a test's hold on it, loses none of it): each start on its own, so one that throws is the node's fault,
    /// journalled, and the others still begin.</summary>
    private void BeginAfterRow(Action? held)
    {
        if (held is null)
            return;
        foreach (var start in held.GetInvocationList())
        {
            try
            {
                ((Action)start)();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Journal.Add("fault", "work a line began: " + Journal.Describe(ex), ok: false);
            }
        }
    }

    private static bool IsJournalled(WireLine line) =>
        VerbCatalog.Match(line) is { } m && IsJournalled(m.Spec);

    /// <summary>A verb that changes something is journalled, except an ephemeral one (cursors, focus, selection); a gesture is
    /// journalled by its owner once per gesture.</summary>
    private static bool IsJournalled(VerbSpec spec) => spec.Mutates && !spec.Ephemeral;

    public (string Json, long Revision) State()
    {
        var key = StateKey();
        // Positions move with time while anything plays: the cache then also keys on a 20 ms quantum of the
        // leader's clock, so a reader never gets a position older than one frame at 50 Hz. What moves on its own
        // with nothing playing (a rolling timecode) keys it through Moved, once per change of what it shows.
        var quantum = IsAnimating || _air.IdentifyUntilLeaderNs != 0 ? LeaderNowNs / 20_000_000 : long.MinValue;
        var cacheKey = (key, quantum, Interlocked.Read(ref _motion));
        StateWriteTime? longest = null;
        string json;
        lock (_stateGate)
        {
            if (_stateCache.Key != cacheKey)
            {
                var written = StateWriter.Write(this, _stateParts);
                var took = _stateParts.End();
                // The first write is STATE's first build (every writer run once), which the host says where it says the node is up:
                // it is not journalled here, nor is it the measure the writes after it are held to.
                if (_lastStateWrite is not null && took.Ms >= SlowStateMs && took.Ms > _longestStateMs)
                {
                    _longestStateMs = took.Ms;
                    longest = took;
                }
                _lastStateWrite = took;
                _stateCache = (cacheKey, written);
            }
            json = _stateCache.Json;
        }
        // Journalled outside STATE's gate, so a row's listeners never wait on a write or write STATE inside one; a fact, not a refusal
        // or a fault (the write ended), so the context's recent rows carry its words as written.
        if (longest is { } slow)
            Journal.Add("node", "STATE took " + slow.Words + " to write, the longest since its first");
        return (json, key);
    }

    /// <summary>A STATE write after the first this long or longer (ms, on the engine's clock), when it is the longest since the first, is
    /// journalled with the part that took longest and how much of it its thread worked, so a slow STATE names where it went however
    /// rarely it comes.</summary>
    public const double SlowStateMs = 1000;

    /// <summary>How long the last STATE write took and its slowest part (null before STATE is first written).</summary>
    public StateWriteTime? LastStateWrite
    {
        get
        {
            lock (_stateGate)
                return _lastStateWrite;
        }
    }

    public string Context() => ContextBuilder.Build(this).ToJson();

    public (string Json, long Revision) ProjectJson()
    {
        var snap = Store.Current;
        return (Core.Model.ProjectJson.SerializeEntity(snap.Project), snap.Revision);
    }

    /// <summary>One number that moves when anything STATE shows moves.</summary>
    public long StateKey() =>
        Store.Current.Revision * 1_000_003 + Playback.Snapshot.Revision * 10_007 + _air.Revision * 101 + Interlocked.Read(ref _factsRevision);

    private void OnProjectChanged(ProjectSnapshot snap)
    {
        // Runs on whichever thread applied the edit — always the lane, the store's only caller.
        _dirty = true;
        var from = _snapshot.Project.Project;
        Playback.Reconcile(snap.Project);
        Playback.Follow(snap.Project, LeaderNowNs);
        Republish();
        FreezeMoved(_air, from);
        ProjectChanged?.Invoke(snap.Revision);
    }

    /// <summary>One change of the air, published. <paramref name="stepped"/>: only its instants moved, with the show clock, so what it froze
    /// stays as it was.</summary>
    private void SetAir(Func<AirState, AirState> edit, bool stepped = false)
    {
        var next = edit(_air);
        if (next == _air)
            return;
        var before = _air;
        _air = next with { Revision = _air.Revision + 1 };
        Republish();
        if (!stepped)
            FreezeMoved(before, Store.Project);
        RaiseAirEvents(before, _air);
    }

    private void Republish()
    {
        var snapshot = new EngineSnapshot(Store.Current, Playback.Snapshot, _air);
        SnapshotShow(ref snapshot);
        _snapshot = snapshot;
        StateChanged?.Invoke(StateKey());
    }

    private void Tick()
    {
        var now = LeaderNowNs;
        AimPlayback(now);
        Playback.Tick(Store.Project, now);
        if (_air.IdentifyUntilLeaderNs != 0 && now >= _air.IdentifyUntilLeaderNs)
            SetAir(a => a with { IdentifyUntilLeaderNs = 0 });
        ExpireViews();
        TickModules(now);
    }

    private long MediaDurationNs(string mediaId) => (Store.Project.FindMedia(mediaId) ?? _blind?.Commit?.Root.FindMedia(mediaId))?.Info.DurationNs ?? 0;

    public async ValueTask DisposeAsync()
    {
        BeginStop();
        StopSolving();
        CancelSurvey();
        CancelStills();
        await _ticker.DisposeAsync().ConfigureAwait(false);
        _lane.Dispose();
        await EndSurveyAsync().ConfigureAwait(false);
        await EndPackagesAsync().ConfigureAwait(false);
        await EndStillsAsync().ConfigureAwait(false);
        await Journal.DisposeAsync().ConfigureAwait(false);
    }
}
