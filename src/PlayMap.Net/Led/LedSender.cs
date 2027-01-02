using System.Globalization;
using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using PlayMap.Core.Dmx;
using PlayMap.Core.Led;
using PlayMap.Core.Machine;
using PlayMap.Core.Model;
using PlayMap.Core.Threading;
using PlayMap.Core.Time;

namespace PlayMap.Net.Led;

/// <summary>How the sender is made: the shared Art-Net socket (null = no Art-Net on this node), the address the sACN and DDP socket
/// binds (null = any), the multicast TTL, the clock it schedules on and the deadline timer its thread waits on.</summary>
public sealed record LedSenderOptions
{
    public IArtNetEndpoint? ArtNet { get; init; }

    public IPAddress? Bind { get; init; }

    public int MulticastTtl { get; init; } = 1;

    public IMonoClock Clock { get; init; } = MonoClock.Instance;

    /// <summary>Makes the send thread's deadline timer, for waits on <see cref="Clock"/>, on that thread as it starts (the thread
    /// disposes it); null: <see cref="ThreadClaims.CreateTimer"/> on <see cref="Clock"/>.</summary>
    public Func<IDeadlineTimer>? Timer { get; init; }

    /// <summary>A universe not sent for this long is sent again with its last payload (Art-Net recommends 800–1000 ms).</summary>
    public long KeepAliveNs { get; init; } = 900_000_000;

    /// <summary>How often an Art-Net node is polled (directed) while output runs.</summary>
    public long PollNs { get; init; } = 3_000_000_000;

    /// <summary>A node that answered polls and then stayed silent this long is unreachable.</summary>
    public long SilentNs { get; init; } = 10_000_000_000;
}

/// <summary>The only writer of LED sockets. Frames from the render thread are decimated per node on the leader-time grid
/// (floor(leader seconds × rate) changes), held until their emission instant (the light's monotonic instant less the node's latency),
/// then sent as one burst of every universe followed by the latch (ArtSync, the sACN synchronization packet, or the DDP push flag on
/// the device's last packet). A universe not sent for 900 ms is sent again with its last payload. The work is done by
/// <see cref="Pump"/>, which a test drives on a hand-moved clock; <see cref="Start"/> runs it on its own thread, waiting on its deadline
/// timer (<see cref="LedSenderOptions.Timer"/>) until a millisecond before the next instant, woken early by whatever hands it work, and
/// spinning the rest. Once warm the send path allocates nothing: packets are written into per-node buffers and sent to cached socket
/// addresses.
///
/// What is asked of the sender, a program, the master, a node's stop, is carried out in the order it was asked: an OFF and the ON after it are
/// an OFF and then an ON, however close. A node is blacked once for all the OFFs that one waking takes, since nothing is sent to it between
/// them. No frame handed in before an OFF is sent after it. Only where more requests wait than <see cref="MostAsks"/> are they not gone through:
/// every look that is up goes dark, a held one too, and the rig begins anew with what was asked for in the end.</summary>
public sealed class LedSender : ILedOutput
{
    private const int Ring = 256;

    /// <summary>The last part of a wait before an instant that the send thread spins rather than waits (ns), so a frame leaves at its
    /// instant whatever timer the thread waits on.</summary>
    private const long SpinNs = 1_000_000;

    private sealed class NodeRun
    {
        public required LedNodeProgram Program;
        /// <summary>The program its rows belong to: its black frame is read there.</summary>
        public required LedSendProgram By;
        public byte[] Pending = [];
        public byte[] DdpScratch = [];
        /// <summary>A copy of what was last sent, for LED MONITOR (read and written under the sender's gate).</summary>
        public byte[] Shown = [];
        public long ShownLeader;
        public byte[] Last = [];
        public bool HasPending;
        public long Due;
        public long PendingLeader;
        public long LastStep = long.MinValue;
        public long LastLeader;
        public long[] RowSent = [];
        public byte[] RowSeq = [];
        public byte SyncSeq;
        public byte DdpSeq;
        public bool Stopped;
        public bool EverSent;
        /// <summary>It was stopped as it was, with no black frame: what was last sent to it is from before that stop and is not sent again.</summary>
        public bool Held;
        /// <summary>The waking (<see cref="_waking"/>) in which it was blacked, until something else is sent to it or it has a universe more; 0: it
        /// may have a look up.</summary>
        public long BlackedIn;
        public SocketAddress? Address;
        public SocketAddress?[] RowAddress = [];
        public SocketAddress? SyncAddress;
        public readonly byte[] Packet = new byte[Ddp.HeaderLength + Ddp.MaxData + 16];
        public readonly long[] SentAt = new long[Ring];
        public readonly double[] LateMs = new double[Ring];
        public int SentHead;
        public long Frames;
        public long Packets;
        public long FailedAt = long.MinValue;
        public string FailWords = "";
        public long NextPoll;
        public LedNodeSeen? Seen;
    }

    private readonly LedSenderOptions _options;
    private readonly LedFramePool _pool = new();
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Socket _socket;
    private readonly byte[] _poll = new byte[LedArtNet.PollLength];
    private Dictionary<string, NodeRun> _nodes = new(StringComparer.Ordinal);
    // The send thread's own: nodes the program no longer has that were stopped with their look up.
    private const int MostHolding = 256;
    private readonly Dictionary<string, NodeRun> _holding = new(StringComparer.Ordinal);
    // The send thread's own: the program it sends and whether it sends, as last applied (TakeControl).
    private LedSendProgram _program = LedSendProgram.Empty;
    private bool _sending;
    // What was last asked, under the gate. Readers are told this, from the moment it is asked and while the send thread carries it out (a
    // stop sends black frames first), so nothing asked off is said on again.
    private LedSendProgram _asked = LedSendProgram.Empty;
    private bool _master;
    // The nodes of that program that were stopped one by one and are to stay so, while the master is on.
    private readonly List<string> _off = [];
    // The program asked for before that one.
    private LedSendProgram _askedBefore = LedSendProgram.Empty;
    // What the send thread has yet to take, in the order it was asked, under the gate.
    private List<Ask> _asks = [];
    // The send thread's own: what it took and carries out, and how many times it took something.
    private List<Ask> _taken = [];
    private long _waking;
    private long _stale;
    private Thread? _thread;
    private volatile bool _disposed;
    private readonly Dictionary<string, LedNodeSeen> _seen = new(StringComparer.Ordinal);

    public LedSender(LedSenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        var bind = options.Bind ?? IPAddress.Any;
        _socket = new Socket(bind.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { Blocking = false, EnableBroadcast = true };
        _socket.Bind(new IPEndPoint(bind, 0));
        _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, Math.Clamp(options.MulticastTtl, 1, 255));
        _pool.Submitted = () => _wake.Set();
        LedArtNet.WritePoll(_poll);
        // The sender's thread takes the gate on its deadlines while verbs and readers take it too: a first wait allocates nothing.
        LockWaits.Prepare(_gate);
    }

    private bool _listening;

    /// <summary>Hears ArtPollReplies from the moment Art-Net is first sent: subscribing opens the shared socket, which only a
    /// consumer that needs it may do.</summary>
    private void Listen()
    {
        if (_listening || _options.ArtNet is not { } art)
            return;
        _listening = true;
        art.Received += OnArtNet;
    }

    public ILedFrameSink Sink => _pool;

    /// <summary>Frames the render thread handed that a newer one replaced before they were sent, or that came for an older plan.</summary>
    public long Stale => Interlocked.Read(ref _stale);

    public bool Master
    {
        get
        {
            lock (_gate)
                return _master;
        }
    }

    /// <summary>One request: a program, a node's stop, or else the master. One with <paramref name="Anew"/> stands for all before it: whatever has a look
    /// up goes dark, and the sender begins with the program, the master and these nodes stopped.</summary>
    private readonly record struct Ask(LedSendProgram? Program, string? Node, bool On, bool Black, string[]? Anew = null)
    {
        public bool IsMaster(bool on) => Program is null && Node is null && On == on;
    }

    /// <summary>How many requests may wait for the send thread one by one.</summary>
    internal int MostAsks { get; init; } = 256;

    /// <summary>How many requests wait for the send thread.</summary>
    internal int Waiting
    {
        get
        {
            lock (_gate)
                return _asks.Count;
        }
    }

    public void Apply(LedSendProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        lock (_gate)
        {
            // Of two programs in a row the later does for both: while the master is off any, for nothing is sent at either.
            var later = _asks.Count > 0 && _asks[^1] is { Program: not null, Anew: null } && (!_master || DoesForBoth(_askedBefore, _asked, program));
            // A node stays stopped for as long as each program has it, at the same target.
            for (var i = _off.Count - 1; i >= 0; i--)
                if (Find(_asked, _off[i]) is not { } stopped || !Has(program, stopped))
                    _off.RemoveAt(i);
            if (!later)
                _askedBefore = _asked;
            _asked = program;
            var ask = new Ask(program, null, false, false);
            if (later)
                _asks[^1] = ask;
            else
                AddLocked(ask);
        }
        _wake.Set();
    }

    public void SetMaster(bool on, bool blackFirst)
    {
        lock (_gate)
        {
            if (on != _master)
            {
                DropFrames();
                _master = on;
                _off.Clear();
                // An ON, an OFF and an ON in a row leave every node on with nothing sent to it since: one OFF more is that OFF again, black where either is.
                if (!on && _asks.Count > 2 && _asks[^1].IsMaster(true) && _asks[^2].IsMaster(false) && _asks[^3].IsMaster(true))
                {
                    _asks[^2] = new Ask(null, null, false, blackFirst || _asks[^2].Black);
                    _asks.RemoveAt(_asks.Count - 1);
                }
                else
                {
                    AddLocked(new Ask(null, null, on, blackFirst));
                }
            }
        }
        _wake.Set();
    }

    public void StopNode(string nodeId, bool blackFirst)
    {
        lock (_gate)
        {
            // While the master is off every node is stopped already, as one is that was stopped before.
            if (_master && Find(_asked, nodeId) is not null && !_off.Contains(nodeId))
            {
                DropFrames();
                _off.Add(nodeId);
                AddLocked(new Ask(null, nodeId, false, blackFirst));
            }
        }
        _wake.Set();
    }

    /// <summary>The frames handed in so far are from before a stop, or from while the output was off: none of them is sent. Under the gate, as
    /// the send thread takes them (<see cref="NextFrame"/>).</summary>
    private void DropFrames()
    {
        while (_pool.Take() is { } frame)
            _pool.Return(frame);
    }

    private static LedNodeProgram? Find(LedSendProgram program, string node)
    {
        foreach (var p in program.Nodes)
            if (p.Id == node)
                return p;
        return null;
    }

    /// <summary>Whether a program has a node at the same target.</summary>
    private static bool Has(LedSendProgram program, LedNodeProgram node) => Find(program, node.Id) is { } p && SameNode(p, node);

    /// <summary>Whether a program that waits may go uncarried for the next: it has the nodes of the one before, no fewer, for one let go of is stopped,
    /// and no more, for one that is back may have its look up; and the next lets none go and does not begin to refuse, which makes them dark.</summary>
    private static bool DoesForBoth(LedSendProgram before, LedSendProgram waits, LedSendProgram next) =>
        LetsNoneGo(before, waits) && LetsNoneGo(waits, before) && LetsNoneGo(waits, next) && (next.Refused.Length == 0 || waits.Refused.Length > 0);

    private static bool LetsNoneGo(LedSendProgram before, LedSendProgram program)
    {
        foreach (var p in before.Nodes)
            if (!Has(program, p))
                return false;
        return true;
    }

    /// <summary>One request more, which what was last asked has in it already. Past the most that wait, that is all there is to carry out.</summary>
    private void AddLocked(in Ask ask)
    {
        if (_asks.Count < MostAsks)
        {
            _asks.Add(ask);
            return;
        }
        _asks.Clear();
        _asks.Add(new Ask(_asked, null, _master, false, [.. _off]));
    }

    /// <summary>Starts the send thread (a node; tests call <see cref="Pump"/> themselves instead).</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_thread is not null || _disposed)
                return;
            _thread = new Thread(Run) { IsBackground = true, Name = "PlayMap led-send", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
    }

    private void Run()
    {
        using var claim = Core.Machine.ThreadClaims.Claim(Core.Machine.ThreadRole.Led);
        var clock = _options.Clock;
        using var timer = _options.Timer?.Invoke() ?? ThreadClaims.CreateTimer(clock);
        while (!_disposed)
        {
            var next = Pump(clock.NowNs);
            if (next - clock.NowNs > SpinNs)
            {
                // A program, a master change, a stop, a frame or the end wakes the wait early (false): the next pump takes it.
                _ = timer.WaitUntil(next - SpinNs, _wake);
                continue;
            }
            var spin = new SpinWait();
            while (!_disposed && clock.NowNs < next)
                spin.SpinOnce(-1);
        }
    }

    /// <summary>Does every send due at <paramref name="now"/> (monotonic ns): applies a new program or master change, takes the
    /// render thread's frames, sends what is due, keeps idle universes alive and polls Art-Net nodes. Answers the next instant
    /// work is due.</summary>
    public long Pump(long now)
    {
        TakeControl(now);
        while (NextFrame() is { } frame)
        {
            Accept(frame);
            _pool.Return(frame);
        }
        var next = now + 100_000_000;
        var on = _sending && _program.Refused.Length == 0;
        foreach (var run in _nodes.Values)
        {
            if (!on || run.Stopped || run.Program.Universes.IsEmpty)
            {
                run.HasPending = false;
                continue;
            }
            if (run.HasPending)
            {
                if (run.Due <= now)
                {
                    (run.Pending, run.Last) = (run.Last, run.Pending);
                    run.HasPending = false;
                    run.LastLeader = run.PendingLeader;
                    SendAll(run, now, run.Last);
                    run.LateMs[run.SentHead] = Math.Max(0, now - run.Due) / 1e6;
                    run.SentAt[run.SentHead] = now;
                    run.SentHead = (run.SentHead + 1) % Ring;
                    run.Frames++;
                }
                else
                {
                    next = Math.Min(next, run.Due);
                }
            }
            if (run.EverSent && !run.Held)
            {
                var oldest = long.MaxValue;
                foreach (var t in run.RowSent)
                    oldest = Math.Min(oldest, t);
                if (oldest + _options.KeepAliveNs <= now)
                    KeepAlive(run, now);
                foreach (var t in run.RowSent)
                    next = Math.Min(next, t + _options.KeepAliveNs);
            }
            if (run.Program.Protocol == LedProtocol.ArtNet && _options.ArtNet is { } art && run.Address is { } to)
            {
                Listen();
                if (now >= run.NextPoll)
                {
                    art.Send(_poll, to);
                    run.NextPoll = now + _options.PollNs;
                }
                next = Math.Min(next, run.NextPoll);
            }
        }
        return Math.Max(next, now);
    }

    /// <summary>The next frame handed in, while nothing asked waits: what is asked meanwhile is carried out before any frame after it is taken.
    /// </summary>
    private LedFrame? NextFrame()
    {
        lock (_gate)
            return _asks.Count == 0 ? _pool.Take() : null;
    }

    /// <summary>Carries out what was asked, in its order (black frames and terminations go out now).</summary>
    private void TakeControl(long now)
    {
        lock (_gate)
        {
            if (_asks.Count == 0)
                return;
            (_asks, _taken) = (_taken, _asks);
        }
        _waking++;
        foreach (var ask in _taken)
        {
            if (ask is { Anew: { } off, Program: { } last })
            {
                BeginAnew(last, ask.On, off, now);
            }
            // A node stopped and then dropped by the program that follows (LED OUTPUT OFF <node>) keeps its HOLD.
            else if (ask.Node is { } node)
            {
                if (_nodes.TryGetValue(node, out var run) && !run.Stopped)
                    Stop(run, ask.Black, now);
            }
            else if (ask.Program is { } program)
            {
                Swap(program, now);
            }
            else
            {
                Switch(ask.On, ask.Black, now);
            }
        }
        _taken.Clear();
    }

    /// <summary>Makes dark whatever has a look up, held or not, and begins with a program, the master and the nodes that stay stopped, as if nothing
    /// had been asked before.</summary>
    private void BeginAnew(LedSendProgram program, bool on, string[] off, long now)
    {
        foreach (var run in _nodes.Values)
            if (run.BlackedIn == 0)
                Blank(run, now);
        foreach (var run in _holding.Values)
            Blank(run, now);
        _holding.Clear();
        _sending = false;
        Swap(program, now);
        Switch(on, false, now);
        foreach (var node in off)
            if (_nodes.TryGetValue(node, out var run))
                run.Stopped = true;
    }

    private void Switch(bool on, bool black, long now)
    {
        if (on == _sending)
            return;
        if (!on)
            foreach (var run in _nodes.Values)
                if (!run.Stopped)
                    Stop(run, black, now);
        _sending = on;
        foreach (var run in _nodes.Values)
        {
            run.Stopped = !on;
            run.LastStep = long.MinValue;
        }
    }

    private void Swap(LedSendProgram program, long now)
    {
        // What leaves the air is blacked, never left holding its last look: a node dropped or moved to another target, a node
        // whose universes the new program no longer has, every node when the bandwidth guard starts refusing. A node goes on from there: what it
        // was sent before is not sent again.
        var refusing = program.Refused.Length > 0 && _program.Refused.Length == 0;
        foreach (var (id, old) in _nodes)
        {
            if (old.Stopped || !old.EverSent || !_sending || _program.Refused.Length > 0)
                continue;
            if (Find(program, id) is not { } kept || !SameNode(old.Program, kept))
                Stop(old, true, now);
            else if (refusing || old.Program.Protocol == LedProtocol.Ddp && !old.Program.Universes.SequenceEqual(kept.Universes))
                Blank(old, now);
            else
                for (var r = 0; r < old.Program.Universes.Length; r++)
                    if (!kept.Universes.Contains(old.Program.Universes[r]))
                        BlankRow(old, r);
        }
        var next = new Dictionary<string, NodeRun>(StringComparer.Ordinal);
        foreach (var p in program.Nodes)
        {
            var runs = _nodes.TryGetValue(p.Id, out var old);
            var run = Follow(program, p, runs ? old : Unheld(p), now);
            run.Stopped = !_sending || (runs && old!.Stopped && SameNode(old.Program, p));
            run.LastStep = runs ? old!.LastStep : long.MinValue;
            next[p.Id] = run;
        }
        foreach (var (id, old) in _nodes)
            if (old is { EverSent: true, BlackedIn: 0 } && !next.ContainsKey(id) && _holding.Count < MostHolding)
                _holding[id] = old;
        _nodes = next;
        _program = program;
    }

    /// <summary>A node that was let go of holding its look, and is there again, has that look up: what is asked of it next counts for it.</summary>
    private NodeRun? Unheld(LedNodeProgram p) => _holding.Remove(p.Id, out var held) && SameNode(held.Program, p) ? held : null;

    /// <summary>A node as a program has it from now on; where it is the one it was, its sequence numbers and last payload carry over.</summary>
    private NodeRun Follow(LedSendProgram by, LedNodeProgram p, NodeRun? old, long now)
    {
        var rows = p.Universes.Length;
        var run = new NodeRun
        {
            Program = p,
            By = by,
            Pending = new byte[rows * LedPlan.SlotsPerRow],
            Last = new byte[rows * LedPlan.SlotsPerRow],
            RowSent = new long[rows],
            RowSeq = new byte[rows],
            RowAddress = new SocketAddress?[rows],
            Shown = new byte[rows * LedPlan.SlotsPerRow],
            Seen = old?.Seen,
            NextPoll = now,
        };
        Address(run);
        if (old is null || !SameNode(old.Program, p))
            return run;
        run.BlackedIn = old.BlackedIn;
        for (var r = 0; r < rows; r++)
        {
            var o = old.Program.Universes.IndexOf(p.Universes[r]);
            if (o < 0)
            {
                // A universe new to the node waits for its first frame, not for a keep-alive of nothing; the black frame so far was not for it.
                run.RowSent[r] = now;
                run.BlackedIn = 0;
                continue;
            }
            old.Last.AsSpan(o * LedPlan.SlotsPerRow, LedPlan.SlotsPerRow).CopyTo(run.Last.AsSpan(r * LedPlan.SlotsPerRow));
            run.RowSeq[r] = old.RowSeq[o];
            run.RowSent[r] = old.RowSent[o];
        }
        run.EverSent = old.EverSent;
        run.Held = old.Held;
        run.SyncSeq = old.SyncSeq;
        run.DdpSeq = old.DdpSeq;
        run.LastLeader = old.LastLeader;
        run.Frames = old.Frames;
        run.Packets = old.Packets;
        Array.Copy(old.SentAt, run.SentAt, Ring);
        Array.Copy(old.LateMs, run.LateMs, Ring);
        run.SentHead = old.SentHead;
        return run;
    }

    private static bool SameNode(LedNodeProgram a, LedNodeProgram b) =>
        a.Protocol == b.Protocol && Equals(a.Target, b.Target) && a.Multicast == b.Multicast;

    /// <summary>The cached socket addresses of a node: its own, each universe's multicast group (sACN), and the sync universe's.</summary>
    private void Address(NodeRun run)
    {
        var p = run.Program;
        if (p.Target is { } t)
            run.Address = p.Protocol == LedProtocol.ArtNet && _options.ArtNet is { } art ? art.AddressOf(t) : t.Serialize();
        if (p.Protocol != LedProtocol.Sacn)
            return;
        for (var r = 0; r < p.Universes.Length; r++)
            run.RowAddress[r] = p.Multicast ? new IPEndPoint(Sacn.GroupOf(p.Universes[r]), Sacn.Port).Serialize() : run.Address;
        if (p.SacnSyncUniverse > 0)
            run.SyncAddress = p.Multicast ? new IPEndPoint(Sacn.GroupOf(p.SacnSyncUniverse), Sacn.Port).Serialize() : run.Address;
    }

    /// <summary>Copies a frame's rows into each node that sends it (its leader step moved), due at the light less the node's
    /// latency. A frame of another plan is dropped.</summary>
    private void Accept(LedFrame frame)
    {
        if (frame.PlanSerial != _program.Serial)
        {
            Interlocked.Increment(ref _stale);
            return;
        }
        foreach (var run in _nodes.Values)
        {
            var p = run.Program;
            if (run.Stopped || p.Universes.IsEmpty || frame.Rows < p.FirstRow + p.Universes.Length)
                continue;
            var step = LedPrograms.StepOf(frame.LeaderNs, p.RateMilliHz);
            if (step == run.LastStep)
                continue;
            run.LastStep = step;
            if (run.HasPending)
                Interlocked.Increment(ref _stale);
            frame.Slots.AsSpan(p.FirstRow * LedPlan.SlotsPerRow, p.Universes.Length * LedPlan.SlotsPerRow).CopyTo(run.Pending);
            run.HasPending = true;
            run.Due = frame.LightMonoNs - p.LatencyNs;
            run.PendingLeader = frame.LeaderNs;
        }
    }

    private void Stop(NodeRun run, bool black, long now)
    {
        if (!black)
            run.Held = true;
        else if (run.BlackedIn != _waking)
            Blank(run, now);
        run.Stopped = true;
        run.HasPending = false;
    }

    /// <summary>The node's black frame (its own program's: colour and dimmer slots 0, constants kept), latched; sACN then
    /// terminates each universe three times.</summary>
    private void Blank(NodeRun run, long now)
    {
        if (!run.EverSent)
            return;
        run.By.Black.AsSpan(run.Program.FirstRow * LedPlan.SlotsPerRow, run.Program.Universes.Length * LedPlan.SlotsPerRow).CopyTo(run.Last);
        SendAll(run, now, run.Last);
        if (run.Program.Protocol == LedProtocol.Sacn)
            for (var k = 0; k < 3; k++)
                for (var r = 0; r < run.Program.Universes.Length; r++)
                    SendSacn(run, r, run.Last, terminated: true);
        run.BlackedIn = _waking;
    }

    /// <summary>One universe a node leaves: its black row, latched (sACN: terminated three times).</summary>
    private void BlankRow(NodeRun run, int r)
    {
        run.By.Black.AsSpan((run.Program.FirstRow + r) * LedPlan.SlotsPerRow, LedPlan.SlotsPerRow).CopyTo(run.Last.AsSpan(r * LedPlan.SlotsPerRow));
        if (run.Program.Protocol == LedProtocol.ArtNet)
        {
            SendArtDmx(run, r, run.Last);
            if (run.Program.Latch)
                SendArtSync(run);
            return;
        }
        SendSacn(run, r, run.Last, terminated: false);
        for (var k = 0; k < 3; k++)
            SendSacn(run, r, run.Last, terminated: true);
    }

    /// <summary>Every universe of the node back to back, then the latch.</summary>
    private void SendAll(NodeRun run, long now, byte[] payload)
    {
        var p = run.Program;
        switch (p.Protocol)
        {
            case LedProtocol.ArtNet:
                for (var r = 0; r < p.Universes.Length; r++)
                    SendArtDmx(run, r, payload);
                if (p.Latch)
                    SendArtSync(run);
                break;
            case LedProtocol.Sacn:
                for (var r = 0; r < p.Universes.Length; r++)
                    SendSacn(run, r, payload, terminated: false);
                if (p.Latch && p.SacnSyncUniverse > 0)
                    SendSacnSync(run);
                break;
            default:
                SendDdp(run, payload);
                break;
        }
        for (var r = 0; r < p.Universes.Length; r++)
            run.RowSent[r] = now;
        run.EverSent = true;
        run.Held = false;
        run.BlackedIn = 0;
        lock (_gate)
        {
            payload.AsSpan(0, Math.Min(payload.Length, run.Shown.Length)).CopyTo(run.Shown);
            run.ShownLeader = run.LastLeader;
        }
    }

    private void KeepAlive(NodeRun run, long now)
    {
        // The whole node again with its last payload (and its latch, so nodes in sync mode stay in it).
        SendAll(run, now, run.Last);
    }

    private void SendArtDmx(NodeRun run, int r, byte[] payload)
    {
        if (_options.ArtNet is not { } art || run.Address is not { } to)
        {
            Fail(run, _options.ArtNet is null ? "this node has no Art-Net socket" : run.Program.Why);
            return;
        }
        run.RowSeq[r] = (byte)(run.RowSeq[r] == 255 ? 1 : run.RowSeq[r] + 1);
        var seq = run.RowSeq[r];
        var n = ArtNet.WriteDmx(run.Packet, seq, run.Program.Universes[r], payload.AsSpan(r * LedPlan.SlotsPerRow, Math.Max(2, run.Program.Used[r])));
        Count(run, art.Send(run.Packet.AsSpan(0, n), to), art.Problem);
    }

    private void SendArtSync(NodeRun run)
    {
        if (_options.ArtNet is not { } art || run.Address is not { } to)
            return;
        var n = ArtNet.WriteSync(run.Packet);
        Count(run, art.Send(run.Packet.AsSpan(0, n), to), art.Problem);
    }

    private void SendSacn(NodeRun run, int r, byte[] payload, bool terminated)
    {
        var p = run.Program;
        if (run.RowAddress[r] is not { } to)
        {
            Fail(run, p.Why);
            return;
        }
        run.RowSeq[r] = unchecked((byte)(run.RowSeq[r] + 1));
        var seq = run.RowSeq[r];
        var header = new SacnData(run.By.Cid, run.By.SourceName, p.SacnPriority, p.Latch ? p.SacnSyncUniverse : 0, seq, false, terminated, false,
            p.Universes[r], 0, p.Used[r]);
        var n = Sacn.WriteData(run.Packet, header, payload.AsSpan(r * LedPlan.SlotsPerRow, p.Used[r]));
        Count(run, SendTo(run.Packet.AsSpan(0, n), to), null);
    }

    private void SendSacnSync(NodeRun run)
    {
        if (run.SyncAddress is not { } to)
            return;
        run.SyncSeq = unchecked((byte)(run.SyncSeq + 1));
        var n = Sacn.WriteSync(run.Packet, new SacnSync(run.By.Cid, run.SyncSeq, run.Program.SacnSyncUniverse));
        Count(run, SendTo(run.Packet.AsSpan(0, n), to), null);
    }

    /// <summary>The device's buffer (its rows' bytes up to the last used) in packets of at most 1440 bytes; the last carries push.</summary>
    private void SendDdp(NodeRun run, byte[] payload)
    {
        var p = run.Program;
        if (run.Address is not { } to)
        {
            Fail(run, p.Why);
            return;
        }
        var bytes = 0;
        for (var r = 0; r < p.Universes.Length; r++)
            if (p.Used[r] > 0)
                bytes = Math.Max(bytes, p.Universes[r] * LedPlan.SlotsPerRow + p.Used[r]);
        var data = DdpBuffer(run, payload, bytes);
        for (var offset = 0; offset < bytes; offset += Ddp.MaxData)
        {
            var len = Math.Min(Ddp.MaxData, bytes - offset);
            run.DdpSeq = (byte)(run.DdpSeq % 15 + 1);
            // The push flag on the device's last packet latches the frame.
            var last = offset + len >= bytes;
            var n = Ddp.Write(run.Packet, last, run.DdpSeq, p.DdpType, offset, data.Slice(offset, len));
            Count(run, SendTo(run.Packet.AsSpan(0, n), to), null);
        }
    }

    /// <summary>The device's buffer: rows are its consecutive 512-byte blocks (a block not in the plan reads as zeros).</summary>
    private static ReadOnlySpan<byte> DdpBuffer(NodeRun run, byte[] payload, int bytes)
    {
        var p = run.Program;
        // Rows are consecutive blocks from 0 in the common case: the payload is the buffer as it stands.
        var contiguous = true;
        for (var r = 0; r < p.Universes.Length; r++)
            contiguous &= p.Universes[r] == r;
        if (contiguous)
            return payload.AsSpan(0, bytes);
        if (run.DdpScratch.Length < bytes)
            run.DdpScratch = new byte[bytes];
        var buffer = run.DdpScratch;
        Array.Clear(buffer, 0, bytes);
        for (var r = 0; r < p.Universes.Length; r++)
            payload.AsSpan(r * LedPlan.SlotsPerRow, p.Used[r]).CopyTo(buffer.AsSpan(p.Universes[r] * LedPlan.SlotsPerRow));
        return buffer.AsSpan(0, bytes);
    }

    private bool SendTo(ReadOnlySpan<byte> packet, SocketAddress to)
    {
        try
        {
            _socket.SendTo(packet, SocketFlags.None, to);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private void Count(NodeRun run, bool ok, string? problem)
    {
        if (ok)
        {
            run.Packets++;
            return;
        }
        Fail(run, problem ?? "the network refused the packet");
    }

    private void Fail(NodeRun run, string words)
    {
        run.FailedAt = _options.Clock.NowNs;
        run.FailWords = words.Length > 0 ? words : "the network refused the packet";
    }

    private void OnArtNet(ReadOnlySpan<byte> packet, SocketAddress from)
    {
        if (ArtNet.OpOf(packet) != ArtOp.PollReply || !LedArtNet.TryReadReply(packet, out var reply, out _))
            return;
        // Keyed by where the reply came from (what the node is patched at), and by the address it reports for itself.
        var source = ((IPEndPoint)new IPEndPoint(IPAddress.Any, 0).Create(from)).Address.ToString();
        var seen = new LedNodeSeen("artnet", source, reply.ShortName, reply.LongName, reply.Universes, reply.RefreshHz, reply.Mac,
            _options.Clock.NowNs);
        lock (_gate)
        {
            _seen[source] = seen;
            _seen[reply.Address] = seen;
        }
    }

    public LedOutputView View()
    {
        var now = _options.Clock.NowNs;
        var nodes = ImmutableArray.CreateBuilder<LedNodeView>();
        Dictionary<string, LedNodeSeen> seen;
        bool master;
        LedSendProgram program;
        lock (_gate)
        {
            seen = new Dictionary<string, LedNodeSeen>(_seen, StringComparer.Ordinal);
            master = _master;
            program = _asked;
        }
        var runs = _nodes;
        foreach (var p in program.Nodes)
        {
            runs.TryGetValue(p.Id, out var run);
            seen.TryGetValue(p.Host, out var heard);
            var (fps, late) = run is null ? (0, 0) : Rates(run, now);
            var state = StateOf(p, run, heard, master, program, now, late);
            var why = state switch
            {
                "off" when !master => "this machine does not send LED data — LED OUTPUT ON",
                "off" => "stopped — LED OUTPUT ON " + p.Id,
                "refused" => program.Refused,
                "idle" when p.Universes.IsEmpty => p.Why.Length > 0 ? p.Why : "nothing is patched to it",
                "idle" => "no frame has been sent to it yet",
                "unreachable" when p.Target is null && !p.Multicast => p.Why,
                "unreachable" when run is not null && run.FailedAt > now - 2_000_000_000 => run.FailWords,
                "unreachable" => $"silent to ArtPoll for {(now - heard!.SeenMonoNs) / 1_000_000_000} s after it had answered",
                "late" => string.Create(CultureInfo.InvariantCulture, $"frames leave {late:0.0} ms after their instant"),
                _ => "",
            };
            nodes.Add(new LedNodeView(p.Id, state, fps, p.Universes.Length, late, run?.LastLeader ?? 0, heard, why, run?.Frames ?? 0, run?.Packets ?? 0));
        }
        return new LedOutputView(master, nodes.ToImmutable(), _pool.Dropped + _pool.Skipped, Stale);
    }

    /// <summary>A node's state word, from what the sender observed.</summary>
    private string StateOf(LedNodeProgram p, NodeRun? run, LedNodeSeen? heard, bool master, LedSendProgram program, long now, double late)
    {
        if (!master)
            return "off";
        if (program.Refused.Length > 0)
            return "refused";
        if (p.Universes.IsEmpty)
            return "idle";
        if (run is { Stopped: true })
            return "off";
        if ((p.Target is null && !p.Multicast) || (run is not null && run.FailedAt > now - 2_000_000_000)
            || (heard is not null && now - heard.SeenMonoNs > _options.SilentNs))
            return "unreachable";
        if (run is null || run.Frames == 0)
            return "idle";
        return late > 1000.0 / 60 ? "late" : "sending";
    }

    /// <summary>A number that moves exactly when something STATE shows about the nodes moves (each node's state word, frames a
    /// second, lateness, how long ago it answered, to STATE's precision); allocation-free, for the engine's tick.</summary>
    public int Shown()
    {
        var now = _options.Clock.NowNs;
        var hash = new HashCode();
        lock (_gate)
        {
            var master = _master;
            var program = _asked;
            hash.Add(master);
            foreach (var p in program.Nodes)
            {
                _nodes.TryGetValue(p.Id, out var run);
                _seen.TryGetValue(p.Host, out var heard);
                var (fps, late) = run is null ? (0, 0) : Rates(run, now);
                hash.Add(StateOf(p, run, heard, master, program, now, late));
                hash.Add(Math.Round(fps, 2));
                hash.Add(Math.Round(late, 3));
                hash.Add(heard is null ? -1 : (now - heard.SeenMonoNs) / 100_000_000);
            }
        }
        return hash.ToHashCode();
    }

    /// <summary>Frames a second over the last two seconds, and the 95th percentile of their lateness, ms (allocation-free).</summary>
    private static (double Fps, double LateP95) Rates(NodeRun run, long now)
    {
        Span<double> late = stackalloc double[Ring];
        var n = 0;
        for (var i = 0; i < Ring; i++)
            if (run.SentAt[i] != 0 && run.SentAt[i] > now - 2_000_000_000)
                late[n++] = run.LateMs[i];
        if (n == 0)
            return (0, 0);
        var used = late[..n];
        used.Sort();
        return (n / 2.0, used[(int)Math.Ceiling(n * 0.95) - 1]);
    }

    public bool TryMonitor(string nodeId, int universe, Span<byte> slots, out long leaderNs)
    {
        leaderNs = 0;
        if (!_nodes.TryGetValue(nodeId, out var run) || !run.EverSent)
            return false;
        var r = run.Program.Universes.IndexOf(universe);
        if (r < 0)
            return false;
        lock (_gate)
        {
            run.Shown.AsSpan(r * LedPlan.SlotsPerRow, LedPlan.SlotsPerRow).CopyTo(slots);
            leaderNs = run.ShownLeader;
        }
        return true;
    }

    /// <summary>What the node at an address said in its last ArtPollReply, or null.</summary>
    public LedNodeSeen? SeenAt(string host)
    {
        lock (_gate)
            return _seen.TryGetValue(host, out var s) ? s : null;
    }

    /// <summary>A node that stops leaves its rig dark, as LED OUTPUT OFF does: every node still sending gets one black frame (and
    /// sACN three terminations) before the sockets close. The sink refuses from the first moment, so a render thread still drawing
    /// neither throws nor wakes a disposed sender.</summary>
    public async ValueTask DisposeAsync()
    {
        _pool.Close();
        Thread? thread;
        lock (_gate)
        {
            _disposed = true;
            thread = _thread;
        }
        _wake.Set();
        // What was asked and not yet taken is carried out first: a node asked to stop as it is stays so.
        if (thread is null || await Task.Run(() => thread.Join(TimeSpan.FromSeconds(2))).ConfigureAwait(false))
            TakeControl(_options.Clock.NowNs);
        if (_sending && _program.Refused.Length == 0)
        {
            var now = _options.Clock.NowNs;
            foreach (var run in _nodes.Values)
                if (!run.Stopped)
                    Stop(run, true, now);
        }
        if (_listening && _options.ArtNet is { } art)
            art.Received -= OnArtNet;
        _socket.Dispose();
        _wake.Dispose();
    }
}
