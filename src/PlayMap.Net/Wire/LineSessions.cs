using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;
using PlayMap.Core.Bus;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Net.Commands;
using PlayMap.Net.Http;

namespace PlayMap.Net.Wire;

/// <summary>The line wire's sessions behind one door (the TCP port, or the web port's <c>/ws</c> line channel): the session table,
/// the STATE, CONTEXT and PROJECT pushes (trailing throttle, latest wins, a repeat skipped) and the once-a-second STATE while the node
/// animates. A STATE, a context or a project that faults as it is read loses itself and never another: it is logged, it is not
/// remembered as pushed, and it is asked for again once a second until it is written. Each door has its own, so a door that cannot open leaves the
/// other serving lines.</summary>
internal sealed class LineSessions : IAsyncDisposable
{
    private readonly Func<NodeSettings> _settings;
    private readonly IWireEndpoint _endpoint;
    private readonly ShowWallClock _wall;
    private readonly WireServerOptions _options;
    private readonly ILogger _log;
    private readonly string _prefix;
    private readonly CommandRunner _runner;
    private readonly ConcurrentDictionary<WireSession, Task> _sessions = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly TrailingThrottle _stateThrottle;
    private readonly TrailingThrottle _projectThrottle;
    private readonly Func<bool> _isAnimating;

    /// <summary>The door's pushes come one after another, whole: the project is pushed before STATE and its context or after them, never
    /// between. Taken before a kind's gate, and by no session's start.</summary>
    private readonly Lock _pushGate = new();

    /// <summary>One gate for each kind of push, held while a session's start of that kind or a push of it reads what it says and says it: a
    /// start waits for its own kind, and so a STATE that is slow holds up nobody's start of the context or the project. (STATE's gate is
    /// held until the context pushed with it is said, so a slow context pushed holds up STATE's starts too.)</summary>
    private readonly Lock _stateGate = new();
    private readonly Lock _contextGate = new();
    private readonly Lock _projectGate = new();
    private readonly FaultLog _stateFaults;
    private readonly FaultLog _contextFaults;
    private readonly FaultLog _projectFaults;
    private readonly FaultLog _probeFaults;

    /// <summary>A listener waits for a STATE, a context or a project that faulted (each written under its own gate).</summary>
    private volatile bool _stateOwed;
    private volatile bool _contextOwed;
    private volatile bool _projectOwed;
    private Task? _animateLoop;
    private string _lastState = "";
    private string _lastContext = "";
    private string _lastProject = "";
    private long _sessionCount;
    private long _skipped;
    private int _started;
    private int _disposed;

    /// <param name="prefix">The first letter of this door's session ids ("w" for TCP, "l" for the web port's line channel), so ids
    /// never repeat across doors.</param>
    public LineSessions(Func<NodeSettings> settings, IWireEndpoint endpoint, ShowWallClock wall, WireServerOptions options, ILogger log, string prefix)
    {
        _settings = settings;
        _endpoint = endpoint;
        _wall = wall;
        _options = options;
        _log = log;
        _prefix = prefix;
        _runner = new CommandRunner(endpoint, wall, log);
        _stateFaults = new FaultLog(log);
        _contextFaults = new FaultLog(log);
        _projectFaults = new FaultLog(log);
        _probeFaults = new FaultLog(log);
        _isAnimating = options.IsAnimating ?? (() => endpoint is INodeActivity { IsAnimating: true });
        _stateThrottle = new TrailingThrottle(options.PushThrottle, PushState, log, options.Time, _stop.Token);
        _projectThrottle = new TrailingThrottle(options.PushThrottle, PushProject, log, options.Time, _stop.Token);
    }

    public NodeSettings Settings => _settings();

    public WireServerOptions Options => _options;

    public CommandRunner Runner => _runner;

    public ShowWallClock Wall => _wall;

    public IWireEndpoint Endpoint => _endpoint;

    public ILogger Log => _log;

    public int Count => _sessions.Count;

    public long PushesSkipped => Interlocked.Read(ref _skipped);

    /// <summary>A wrong proof from an address, counted where the door counts them (the web port's lockout ledger); null = the
    /// connection's own count only.</summary>
    public Action<string>? WrongProof { get; init; }

    /// <summary>True while an address is locked out for wrong tokens (the web port's ledger); null = never.</summary>
    public Func<string, bool>? LockedOut { get; init; }

    /// <summary>Starts the pushes (once).</summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;
        _endpoint.StateChanged += OnStateChanged;
        _endpoint.ProjectChanged += OnProjectChanged;
        _animateLoop = Task.Run(() => AnimateAsync(_stop.Token), CancellationToken.None);
    }

    private void OnStateChanged(long revision) => _stateThrottle.Arm();

    /// <summary>The node's settings changed: every session tells the client table who it is now (paired or not).</summary>
    public void Refresh()
    {
        foreach (var s in _sessions.Keys)
            s.Refresh();
    }

    private void OnProjectChanged(long revision) => _projectThrottle.Arm();

    /// <summary>Runs one connection's session to its end; the channel is the caller's to dispose. The session is in the table before
    /// it reads its first line: lines it handles before its run first waits (they can, when they are in already) are refreshed and
    /// stopped as any other.</summary>
    public async Task ServeAsync(ILineChannel channel, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var id = _prefix + Interlocked.Increment(ref _sessionCount).ToString(CultureInfo.InvariantCulture);
        var session = new WireSession(this, channel, id);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _sessions[session] = ended.Task;
        try
        {
            await session.RunAsync(ct);
        }
        finally
        {
            ended.SetResult();
            _sessions.TryRemove(session, out _);
            await session.DisposeAsync();
        }
    }

    private async Task AnimateAsync(CancellationToken ct)
    {
        while (await Waits.DelayAsync(_options.AnimatingPushEvery, ct))
        {
            if (_projectOwed)
                _projectThrottle.Arm();
            try
            {
                if ((_stateOwed || _contextOwed || _isAnimating()) && HasListeners())
                    _stateThrottle.Arm();
            }
            catch (Exception ex)
            {
                // An activity probe that faults says nothing this second; the next second asks again.
                _probeFaults.Say(ex, "Whether anything moves on its own");
            }
        }
    }

    private bool HasListeners()
    {
        foreach (var s in _sessions.Keys)
            if (s.WantsState || s.WantsContext)
                return true;
        return false;
    }

    /// <summary>Runs a session's start of a push — its first line read, what it wants set, its answer and the first line said — with no
    /// push of its kind under way: nothing of the kind is pushed before the answer, and no change between the first line and the pushes
    /// is lost.</summary>
    public void Open(PushKind kind, Action start)
    {
        lock (GateOf(kind))
            start();
    }

    private Lock GateOf(PushKind kind) => kind switch
    {
        PushKind.State => _stateGate,
        PushKind.Context => _contextGate,
        PushKind.Project => _projectGate,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "a push of the door's own"),
    };

    /// <summary>A session is a listener of STATE and has none, since it faulted as it was read: the next push says it, though it be what the
    /// last one said to the others (a connection never writes the same push twice).</summary>
    public void OweState()
    {
        lock (_stateGate)
        {
            _lastState = "";
            _stateOwed = true;
        }
        _stateThrottle.Arm();
    }

    /// <summary>STATE and the context, each read under its gate and both said together, as one change's.</summary>
    private void PushState()
    {
        lock (_pushGate)
        lock (_stateGate)
        {
            var wantsState = _sessions.Keys.Any(s => s.WantsState);
            var state = wantsState ? ReadOrNull(() => _endpoint.State().Json, _stateFaults, "STATE") : null;
            _stateOwed = wantsState && state is null;
            lock (_contextGate)
            {
                var wantsContext = _sessions.Keys.Any(s => s.WantsContext);
                var context = wantsContext ? ReadOrNull(_endpoint.Context, _contextFaults, "The context") : null;
                _contextOwed = wantsContext && context is null;
                if (string.Equals(state, _lastState, StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref _skipped);
                    state = null;
                }
                if (string.Equals(context, _lastContext, StringComparison.Ordinal))
                    context = null;
                var stateLine = "STATE " + state;
                var contextLine = "CONTEXT " + context;
                foreach (var s in _sessions.Keys)
                {
                    if (state is not null && s.WantsState)
                        s.Writer.Push(PushKind.State, stateLine);
                    if (context is not null && s.WantsContext)
                        s.Writer.Push(PushKind.Context, contextLine);
                }
                _lastState = state ?? _lastState;
                _lastContext = context ?? _lastContext;
            }
        }
    }

    /// <summary>What the node says of itself for its listeners, null when it faulted, which is logged.</summary>
    private static string? ReadOrNull(Func<string> read, FaultLog faults, string what)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            faults.Say(ex, what + " for the line wire's listeners");
            return null;
        }
    }

    private void PushProject()
    {
        lock (_pushGate)
        lock (_projectGate)
        {
            var wanted = _sessions.Keys.Any(s => s.WantsProject);
            var line = wanted ? ReadOrNull(ProjectLine, _projectFaults, "The project") : null;
            _projectOwed = wanted && line is null;
            if (line is null || string.Equals(line, _lastProject, StringComparison.Ordinal))
                return;
            foreach (var s in _sessions.Keys)
                if (s.WantsProject)
                    s.Writer.Push(PushKind.Project, line);
            _lastProject = line;
        }
    }

    /// <summary>"PROJECT {"revision":N,"project":{…}}" — the push carries the revision beside the document.</summary>
    public string ProjectLine()
    {
        var (json, revision) = _endpoint.ProjectJson();
        return "PROJECT " + WireServer.ProjectEnvelope(json, revision);
    }

    /// <summary>Stops the pushes and ends every session: a WebSocket hears 1001 (the node is stopping).</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _endpoint.StateChanged -= OnStateChanged;
        _endpoint.ProjectChanged -= OnProjectChanged;
        await _stop.CancelAsync();
        foreach (var s in _sessions.Keys)
            await s.StopAsync();
        var waits = new List<Task>(_sessions.Values);
        if (_animateLoop is not null)
            waits.Add(_animateLoop);
        try
        {
            await Task.WhenAll(waits).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or System.Net.Sockets.SocketException
            or ObjectDisposedException or System.Net.WebSockets.WebSocketException)
        {
            // Closing: a connection that ends badly while the door stops is not news.
            _log.LogDebug(ex, "The line sessions stopped with a connection still closing.");
        }
        _stop.Dispose();
    }
}
