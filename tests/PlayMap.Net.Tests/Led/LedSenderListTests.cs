using System.Globalization;
using System.Net;
using PlayMap.Core.Dmx;
using PlayMap.Core.Led;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Net.Control;
using PlayMap.Net.Led;

namespace PlayMap.Net.Tests.Led;

/// <summary>Lists of requests that wait for the sender's thread: a list is carried out in its order, and one that is too long begins the rig anew with
/// what was asked for in the end. The clock is moved by hand, and what each universe shows is read where its packets leave.</summary>
public sealed class LedSenderListTests
{
    private const string One = "one";
    private const string Two = "two";

    private static IPAddress Loopback => IPAddress.Parse(Environment.GetEnvironmentVariable("PLAYMAP_TEST_LOOPBACK") is { Length: > 0 } a ? a : "127.0.0.1");

    /// <summary>A node of a program: its id, the last part of its address, and its universes.</summary>
    private sealed record Spot(string Id, int At, params int[] Universes)
    {
        public bool Same(Spot other) => Id == other.Id && At == other.At;
    }

    private sealed record Plan(long Serial, bool Refused, params Spot[] Nodes)
    {
        public int Rows => Nodes.Sum(n => n.Universes.Length);

        public Spot? Find(string id) => Nodes.FirstOrDefault(n => n.Id == id);

        public bool LetsNoneGo(Plan next) => Nodes.All(n => next.Find(n.Id) is { } at && at.Same(n));

        /// <summary>The program of it. The second slot of every row, black or not, says which universe it is for.</summary>
        public LedSendProgram Program()
        {
            var row = 0;
            var nodes = new List<LedNodeProgram>();
            foreach (var n in Nodes)
            {
                var ip = string.Create(CultureInfo.InvariantCulture, $"10.0.0.{n.At}");
                nodes.Add(new LedNodeProgram(n.Id, n.Id, LedProtocol.ArtNet, ip, new IPEndPoint(IPAddress.Parse(ip), ArtNet.Port), 44_000, 0, true, 100, 0, false,
                    row, [.. n.Universes], [.. n.Universes.Select(_ => 30)], 0, ""));
                row += n.Universes.Length;
            }
            return new LedSendProgram(Serial, [.. nodes], Slots(0), Guid.Empty, "test", Refused ? "more than the line carries" : "");
        }

        public byte[] Slots(byte value)
        {
            var slots = new byte[Rows * LedPlan.SlotsPerRow];
            foreach (var (u, row) in Nodes.SelectMany(n => n.Universes).Select((u, row) => (u, row)))
                (slots[row * LedPlan.SlotsPerRow], slots[row * LedPlan.SlotsPerRow + 1]) = (value, (byte)u);
            return slots;
        }
    }

    /// <summary>A sender whose thread is the test, and what every universe shows that it has sent to.</summary>
    private sealed class Rig : IArtNetEndpoint
    {
        private ArtNetReceived? _received;
        private long _leader = 1_760_000_000_000_000_000L;

        public Rig(int? mostAsks = null)
        {
            var options = new LedSenderOptions { ArtNet = this, Bind = Loopback, Clock = Clock };
            Sender = mostAsks is { } most ? new LedSender(options) { MostAsks = most } : new LedSender(options);
        }

        public event ArtNetReceived? Received
        {
            add => _received += value;
            remove => _received -= value;
        }

        public ManualClock Clock { get; } = new(1_000_000_000);

        public LedSender Sender { get; }

        /// <summary>What was sent since this was last emptied: the node's address, the universe and the first slot.</summary>
        public List<(int At, int Universe, byte Value)> Sent { get; } = [];

        /// <summary>The universes that are lit, each with what it shows.</summary>
        public SortedDictionary<(int At, int Universe), byte> Lit { get; } = [];

        public IPAddress? Interface => null;

        public string? Problem => null;

        public SocketAddress AddressOf(IPEndPoint to) => to.Serialize();

        public bool Send(ReadOnlySpan<byte> packet, SocketAddress to)
        {
            if (!ArtNet.TryReadDmx(packet, out var head, out var slots))
                return true;
            Assert.Equal(head.PortAddress, slots[1]);
            var at = ((IPEndPoint)new IPEndPoint(IPAddress.Any, 0).Create(to)).Address.GetAddressBytes()[3];
            Sent.Add((at, head.PortAddress, slots[0]));
            if (slots[0] == 0)
                Lit.Remove((at, head.PortAddress));
            else
                Lit[(at, head.PortAddress)] = slots[0];
            return true;
        }

        public void Apply(Plan plan) => Sender.Apply(plan.Program());

        public void Frame(Plan plan, byte value)
        {
            _leader += 1_000_000_000;
            var f = Sender.Sink.Rent(plan.Rows)!;
            plan.Slots(value).CopyTo(f.Slots, 0);
            (f.LeaderNs, f.LightMonoNs, f.PlanSerial) = (_leader, Clock.NowNs, plan.Serial);
            Sender.Sink.Submit(f);
        }

        /// <summary>One waking of the sender's thread, and what it sent, in words.</summary>
        public string Pump(long after = 1_000)
        {
            Sent.Clear();
            Clock.Advance(after);
            Sender.Pump(Clock.NowNs);
            return Words(Sent.Select(s => ((s.At, s.Universe), s.Value)));
        }

        public static string Words(IEnumerable<((int At, int Universe) Key, byte Value)> shown) =>
            string.Join(' ', shown.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Key.At}.{s.Key.Universe}={s.Value}")));

        public ValueTask DisposeAsync() => Sender.DisposeAsync();
    }

    private static readonly Spot Right = new(Two, 2, 2);

    /// <summary>A rig of two nodes that shows 50, of a program with the serial 1.</summary>
    private static Rig Lit(Plan plan, int? mostAsks = null)
    {
        var rig = new Rig(mostAsks);
        rig.Apply(plan);
        rig.Sender.SetMaster(true, false);
        _ = rig.Pump();
        rig.Frame(plan, 50);
        _ = rig.Pump();
        Assert.Equal(plan.Rows, rig.Lit.Count);
        return rig;
    }

    /// <summary>A node is taken out and put back, time after time, by edits alone: none of these requests stands for another.</summary>
    private static Plan Flood(Rig rig, int times, long serial, params Spot[] nodes)
    {
        var plan = new Plan(serial, false, nodes);
        for (var i = 0; i < times; i++)
        {
            rig.Apply(new Plan(++serial, false, Right));
            plan = new Plan(++serial, false, nodes);
            rig.Apply(plan);
        }
        return plan;
    }

    /// <summary>A node that holds its look comes back with two universes, is turned off and comes back with one, or with a plan that is refused, however
    /// many requests follow: it goes dark, nothing is read beyond its rows, and a frame after all of it is sent where it may be.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 80)]
    [InlineData(false, 400)]
    [InlineData(true, 0)]
    [InlineData(true, 80)]
    [InlineData(true, 400)]
    public async Task ANodeThatComesBackWithOtherUniversesGoesDark(bool refused, int more)
    {
        await using var rig = Lit(new Plan(1, false, Right, new Spot(One, 1, 1)));
        rig.Sender.StopNode(One, blackFirst: false);
        rig.Apply(new Plan(2, false, Right));
        Assert.Equal("", rig.Pump());
        rig.Apply(new Plan(3, false, Right, new Spot(One, 1, 1, 3)));
        rig.Sender.StopNode(One, blackFirst: true);
        rig.Apply(new Plan(4, false, Right));
        var last = new Plan(5, refused, Right, refused ? new Spot(One, 1, 1, 3) : new Spot(One, 1, 1));
        rig.Apply(last);
        for (var i = 0; i < more; i++)
        {
            rig.Sender.StopNode(Two, blackFirst: false);
            rig.Apply(new Plan(6 + i * 2, refused, [.. last.Nodes.Skip(1)]));
            last = last with { Serial = 7 + i * 2 };
            rig.Apply(last);
        }
        _ = rig.Pump();
        Assert.DoesNotContain((1, 1), rig.Lit.Keys);
        rig.Frame(last, 70);
        Assert.Equal(refused ? "" : "2.2=70 1.1=70", rig.Pump());
    }

    /// <summary>Requests past the most that wait are one: all that has a look up goes dark, a node that was let go of holding it long before and one told
    /// to hold it among them too, each by the black of the program its rows belong to, and the rig begins with what was asked for in the end.</summary>
    [Fact]
    public async Task TooLongAListBeginsTheRigAnew()
    {
        var gone = new Spot("gone", 3, 31, 32);
        await using var rig = Lit(new Plan(1, false, Right, new Spot(One, 1, 1), gone));
        rig.Sender.StopNode("gone", blackFirst: false);
        rig.Apply(new Plan(2, false, Right, new Spot(One, 1, 1)));
        Assert.Equal("", rig.Pump());
        rig.Sender.StopNode(Two, blackFirst: false);
        var last = Flood(rig, 400, 10, new Spot(Two, 2, 2), new Spot(One, 1, 1));
        Assert.InRange(rig.Sender.Waiting, 1, 256);
        Assert.Equal("1.1=0 2.2=0 3.31=0 3.32=0", Ordered(rig.Pump()));
        Assert.Equal("", rig.Pump());
        // The node that was told to stop was never let go of since: it stays off.
        rig.Frame(last, 70);
        Assert.Equal("1.1=70", rig.Pump());
        Assert.Equal(("off", "sending"), (rig.Sender.View().Nodes[0].State, rig.Sender.View().Nodes[1].State));
        rig.Sender.SetMaster(false, blackFirst: false);
        rig.Sender.SetMaster(true, blackFirst: false);
        rig.Frame(last, 80);
        Assert.Equal("1.1=80 2.2=80", Ordered(rig.Pump()));
    }

    /// <summary>A list of no more than the most keeps every look that is to be held.</summary>
    [Fact]
    public async Task AListThatIsNotTooLongKeepsWhatIsHeld()
    {
        await using var rig = Lit(new Plan(1, false, Right, new Spot(One, 1, 1)));
        rig.Sender.StopNode(Two, blackFirst: false);
        _ = Flood(rig, 127, 10, new Spot(Two, 2, 2), new Spot(One, 1, 1));
        Assert.Equal(255, rig.Sender.Waiting);
        Assert.Equal("1.1=0", rig.Pump());
        Assert.Equal([(2, 2)], rig.Lit.Keys);
    }

    /// <summary>As many requests once more, and the master off at the last: still one black frame, and nothing is lit.</summary>
    [Fact]
    public async Task AListTooLongTwiceOverIsOneBlackFrame()
    {
        await using var rig = Lit(new Plan(1, false, Right, new Spot(One, 1, 1)));
        var last = Flood(rig, 1000, 10, Right, new Spot(One, 1, 1));
        rig.Sender.SetMaster(false, blackFirst: false);
        last = Flood(rig, 1000, last.Serial, Right, new Spot(One, 1, 1));
        rig.Frame(last, 70);
        Assert.InRange(rig.Sender.Waiting, 1, 256);
        Assert.Equal("1.1=0 2.2=0", Ordered(rig.Pump()));
        Assert.False(rig.Sender.Master);
        rig.Sender.SetMaster(true, false);
        rig.Frame(last, 80);
        Assert.Equal("1.1=80 2.2=80", Ordered(rig.Pump()));
    }

    /// <summary>A request that changes nothing does not wait, and OFF and ON over and over are one of each more.</summary>
    [Fact]
    public async Task ARepeatedRequestDoesNotWait()
    {
        await using var rig = Lit(new Plan(1, false, Right, new Spot(One, 1, 1)));
        for (var i = 0; i < 1000; i++)
        {
            rig.Sender.SetMaster(false, blackFirst: i == 500);
            rig.Sender.SetMaster(false, blackFirst: true);
            rig.Sender.SetMaster(true, false);
        }
        Assert.InRange(rig.Sender.Waiting, 2, 4);
        Assert.Equal("1.1=0 2.2=0", Ordered(rig.Pump()));
        for (var i = 0; i < 1000; i++)
            rig.Sender.StopNode(One, blackFirst: i > 0);
        Assert.Equal(1, rig.Sender.Waiting);
    }

    /// <summary>A node that was turned off is not reached by the OFF of them all, but by the one after the next ON: that is no repeat of the first.</summary>
    [Fact]
    public async Task TheOffAfterAnOnReachesANodeThatWasOff()
    {
        await using var rig = Lit(new Plan(1, false, Right, new Spot(One, 1, 1)));
        rig.Sender.StopNode(One, blackFirst: false);
        rig.Sender.SetMaster(false, blackFirst: true);
        rig.Sender.SetMaster(true, false);
        rig.Sender.SetMaster(false, blackFirst: true);
        Assert.Equal("2.2=0 1.1=0", rig.Pump());
    }

    /// <summary>A universe that holds its look and that its node lost and has again goes dark with the node, though the node was blacked without it in the
    /// same waking.</summary>
    [Fact]
    public async Task AUniverseThatCameBackGoesDarkWithItsNode()
    {
        await using var rig = Lit(new Plan(1, false, Right, new Spot(One, 1, 1, 3)));
        rig.Sender.StopNode(One, blackFirst: false);
        rig.Apply(new Plan(2, false, Right, new Spot(One, 1, 1)));
        rig.Sender.SetMaster(false, blackFirst: true);
        rig.Sender.SetMaster(true, false);
        rig.Sender.SetMaster(false, blackFirst: true);
        rig.Apply(new Plan(3, false, Right, new Spot(One, 1, 1, 3)));
        rig.Sender.SetMaster(true, false);
        rig.Sender.SetMaster(false, blackFirst: true);
        _ = rig.Pump();
        Assert.Empty(rig.Lit);
    }

    /// <summary>A plan that was refused and is no more begins with its next frame: the look from before the refusal is not sent again.</summary>
    [Fact]
    public async Task ALookFromBeforeARefusalIsNotSentAgain()
    {
        var spots = new[] { Right, new Spot(One, 1, 1) };
        await using var rig = Lit(new Plan(1, false, spots));
        rig.Apply(new Plan(2, true, spots));
        Assert.Equal("2.2=0 1.1=0", rig.Pump());
        Assert.Equal("", rig.Pump(after: 2_000_000_000));
        rig.Apply(new Plan(3, false, spots));
        _ = rig.Pump();
        Assert.Empty(rig.Lit);
        rig.Frame(new Plan(3, false, spots), 70);
        Assert.Equal("2.2=70 1.1=70", rig.Pump());
    }

    /// <summary>A sender that went silent with its looks up, as a hot backup does on universes that are its primary's, sends nothing however many edits
    /// follow before its thread wakes; and it begins again from there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASenderThatIsSilentStaysSoHoweverManyEditsFollow(bool woken)
    {
        await using var rig = Lit(new Plan(1, false, Right, new Spot(One, 1, 1)));
        rig.Sender.SetMaster(false, blackFirst: false);
        if (woken)
            Assert.Equal("", rig.Pump());
        var last = Flood(rig, 400, 10, Right, new Spot(One, 1, 1));
        Assert.InRange(rig.Sender.Waiting, 1, 2);
        Assert.Equal("", rig.Pump());
        Assert.Equal([(1, 1), (2, 2)], rig.Lit.Keys);
        rig.Sender.SetMaster(true, false);
        Assert.Equal("", rig.Pump());
        rig.Frame(last, 80);
        Assert.Equal("2.2=80 1.1=80", rig.Pump());
    }

    /// <summary>A node that held its look and is back goes dark with a plan that is refused, whether or not the thread woke in between.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ANodeThatIsBackGoesDarkWithAPlanThatIsRefused(bool refusedBefore, bool woken)
    {
        var spots = new[] { Right, new Spot(One, 1, 1) };
        await using var rig = Lit(new Plan(1, false, spots));
        rig.Sender.StopNode(One, blackFirst: false);
        rig.Apply(new Plan(2, false, Right));
        Assert.Equal("", rig.Pump());
        if (refusedBefore)
        {
            rig.Apply(new Plan(3, true, spots));
            _ = rig.Pump();
        }
        rig.Apply(new Plan(4, false, spots));
        if (woken)
            _ = rig.Pump();
        rig.Apply(new Plan(5, true, spots));
        _ = rig.Pump();
        Assert.Empty(rig.Lit);
    }

    /// <summary>A node that held its look and is back with its universes goes dark on the one it then loses, whether or not the thread woke in between.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANodeThatIsBackGoesDarkOnAUniverseItThenLoses(bool woken)
    {
        await using var rig = Lit(new Plan(1, false, Right, new Spot(One, 1, 1, 3)));
        rig.Sender.StopNode(One, blackFirst: false);
        rig.Apply(new Plan(2, false, Right));
        Assert.Equal("", rig.Pump());
        rig.Apply(new Plan(3, false, Right, new Spot(One, 1, 1, 3)));
        if (woken)
            _ = rig.Pump();
        rig.Apply(new Plan(4, false, Right, new Spot(One, 1, 1)));
        _ = rig.Pump();
        Assert.Equal([(1, 1), (2, 2)], rig.Lit.Keys);
    }

    private static string Ordered(string sent) => string.Join(' ', sent.Split(' ').Order(StringComparer.Ordinal));

    /// <summary>What each universe is to show, said apart from the sender: the requests that wait are carried out one by one on a list of what is lit.</summary>
    private sealed class Model
    {
        private sealed record Known(Spot Spot)
        {
            /// <summary>It was sent something at this address, so that a black frame is for it.</summary>
            public bool Sent { get; set; }

            /// <summary>It was blacked since its last frame, with every universe it has.</summary>
            public bool Dark { get; set; }

            public bool Off { get; set; }
        }

        private sealed record Request(Plan? Plan, string? Node, bool On, bool Black);

        private readonly List<Request> _waits = [];
        private Dictionary<string, Known> _nodes = [];
        private readonly Dictionary<string, Known> _held = [];
        private Plan _plan = new(0, false);
        private bool _on;
        private (Plan Plan, byte Value)? _frame;

        public Plan Asked { get; private set; } = new(0, false);

        public bool Master { get; private set; }

        /// <summary>The nodes that were turned off one by one and stay so.</summary>
        public HashSet<string> Off { get; } = [];

        public SortedDictionary<(int At, int Universe), byte> Lit { get; } = [];

        /// <summary>Universes that an edit took from a node, or a node from them, while they held a look: no request names them.</summary>
        public HashSet<(int At, int Universe)> Lost { get; } = [];

        /// <summary>What is sent to now.</summary>
        public IEnumerable<(int At, int Universe)> Sending =>
            !Master || Asked.Refused ? [] : Asked.Nodes.Where(n => !Off.Contains(n.Id)).SelectMany(n => n.Universes.Select(u => (n.At, u)));

        public void Apply(Plan plan)
        {
            Off.RemoveWhere(id => plan.Find(id) is not { } at || !at.Same(Asked.Find(id)!));
            Asked = plan;
            _waits.Add(new Request(plan, null, false, false));
        }

        public void SetMaster(bool on, bool black)
        {
            if (on == Master)
                return;
            Master = on;
            Off.Clear();
            _frame = null;
            _waits.Add(new Request(null, null, on, black));
        }

        public void StopNode(string id, bool black)
        {
            if (!Master || Asked.Find(id) is null || !Off.Add(id))
                return;
            _frame = null;
            _waits.Add(new Request(null, id, false, black));
        }

        public void Frame(Plan plan, byte value) => _frame = (plan, value);

        public void Wake()
        {
            for (var i = 0; i < _waits.Count; i++)
            {
                var (plan, node, on, black) = _waits[i];
                if (plan is not null)
                {
                    // A program that the next replaces before anything else was asked is seen by nobody while the output is off; while it is on, where
                    // neither lets go of a node, the first brings none and the next does not begin to refuse.
                    var unseen = i + 1 < _waits.Count && _waits[i + 1].Plan is { } next
                        && (!_on || (_plan.LetsNoneGo(plan) && plan.LetsNoneGo(_plan) && plan.LetsNoneGo(next) && (plan.Refused || !next.Refused)));
                    if (!unseen)
                        Take(plan);
                }
                else if (node is not null)
                {
                    Stop(_nodes[node], black);
                    _nodes[node].Off = true;
                }
                else
                {
                    foreach (var n in _nodes.Values)
                    {
                        if (!on && !n.Off)
                            Stop(n, black);
                        n.Off = false;
                    }
                    _on = on;
                }
            }
            _waits.Clear();
            if (_frame is var (of, value) && of.Serial == _plan.Serial && _on && !_plan.Refused)
            {
                foreach (var n in _nodes.Values.Where(n => !n.Off))
                {
                    foreach (var u in n.Spot.Universes)
                    {
                        Lit[(n.Spot.At, u)] = value;
                        Lost.Remove((n.Spot.At, u));
                    }
                    (n.Sent, n.Dark) = (true, false);
                }
            }
            _frame = null;
        }

        private void Stop(Known n, bool black)
        {
            if (!black || !n.Sent)
                return;
            foreach (var u in n.Spot.Universes)
                Lit.Remove((n.Spot.At, u));
            n.Dark = true;
        }

        private void Take(Plan plan)
        {
            var next = new Dictionary<string, Known>();
            foreach (var n in _nodes.Values)
            {
                var stays = plan.Find(n.Spot.Id) is { } at && at.Same(n.Spot) ? at : null;
                var sends = _on && !n.Off && !_plan.Refused;
                if (sends && (stays is null || plan.Refused))
                    Stop(n, true);
                foreach (var u in n.Spot.Universes.Where(u => stays is null || !stays.Universes.Contains(u)))
                {
                    if (sends && n.Sent)
                        Lit.Remove((n.Spot.At, u));
                    else if (!sends && plan.Find(n.Spot.Id) is not null && Lit.ContainsKey((n.Spot.At, u)))
                        Lost.Add((n.Spot.At, u));
                }
                if (plan.Find(n.Spot.Id) is null && n is { Sent: true, Dark: false })
                    _held[n.Spot.Id] = n;
            }
            foreach (var spot in plan.Nodes)
            {
                _ = _held.Remove(spot.Id, out var held);
                var was = _nodes.GetValueOrDefault(spot.Id) ?? held;
                if (held is not null)
                    foreach (var u in held.Spot.Universes.Where(u => !held.Spot.Same(spot) || !spot.Universes.Contains(u)))
                        if (Lit.ContainsKey((held.Spot.At, u)))
                            Lost.Add((held.Spot.At, u));
                next[spot.Id] = was is null || !was.Spot.Same(spot) ? new Known(spot) : new Known(spot)
                {
                    Sent = was.Sent,
                    Dark = was.Dark && spot.Universes.All(u => was.Spot.Universes.Contains(u)),
                    Off = was.Off && was != held,
                };
            }
            (_nodes, _plan) = (next, plan);
        }
    }

    /// <summary>A random list of what verbs and edits ask for, given to a sender and to the model alike, the thread woken at random points: between a
    /// node's stop and the program without it too. Answers the last program.</summary>
    private static Plan Script(Pcg32 random, Rig rig, Model model, int requests, int wakesIn, List<string> said)
    {
        uint Of(uint n) => random.NextUInt() % n;
        var at = new[] { 1, 2, 3 };
        var has = new[] { 2, 0, 1 };
        var there = new[] { true, true, true };
        var first = 0;
        var refused = false;
        var framed = false;
        var (serial, value) = (0L, (byte)1);
        Plan plan = new(0, false);
        void Wake()
        {
            if (Of(100) >= wakesIn)
                return;
            _ = rig.Pump();
            model.Wake();
            framed = false;
            said.Add("(woken)");
        }
        void Apply()
        {
            Spot Of(int i) => new($"n{i}", at[i], has[i] switch { 0 => [i * 10 + 1], 1 => [i * 10 + 2], _ => [i * 10 + 1, i * 10 + 2] });
            plan = new Plan(++serial, refused, [.. new[] { 0, 1, 2 }.Select(i => (i + first) % 3).Where(i => there[i]).Select(Of)]);
            rig.Apply(plan);
            model.Apply(plan);
            said.Add($"{(refused ? "refused " : "")}[{string.Join(", ", plan.Nodes.Select(n => $"{n.Id} at {n.At}: {string.Join('+', n.Universes)}"))}]");
        }
        void Master(bool on, bool black)
        {
            rig.Sender.SetMaster(on, black);
            model.SetMaster(on, black);
            said.Add(on ? "ON" : black ? "OFF" : "OFF HOLD");
        }
        void Stop(int i, bool black)
        {
            rig.Sender.StopNode($"n{i}", black);
            model.StopNode($"n{i}", black);
            said.Add($"n{i} {(black ? "OFF" : "OFF HOLD")}");
        }
        Apply();
        Master(true, false);
        for (var k = 0; k < requests; k++)
        {
            var i = (int)Of(3);
            var black = Of(2) == 0;
            switch (Of(12))
            {
                case 0 or 1:
                    Master(!model.Master, black);
                    break;
                case 2:
                    // Over and over, or what is so already.
                    Master(Of(2) == 0, black);
                    Master(Of(2) == 0, !black);
                    break;
                case 3 or 4:
                    if (there[i])
                        Stop(i, black);
                    Wake();
                    there[i] = !there[i];
                    Apply();
                    break;
                case 5:
                    Stop(i, black);
                    break;
                case 6:
                    there[i] = !there[i];
                    Apply();
                    break;
                case 7:
                    has[i] = (int)Of(3);
                    first = (int)Of(3);
                    Apply();
                    break;
                case 8:
                    at[i] = at[i] > 10 ? i + 1 : i + 11;
                    Apply();
                    break;
                case 9:
                    refused = !refused && Of(2) == 0;
                    Apply();
                    break;
                default:
                    if (framed || plan.Rows == 0)
                        break;
                    framed = true;
                    rig.Frame(plan, ++value);
                    model.Frame(plan, value);
                    said.Add($"frame {value}");
                    break;
            }
            Wake();
        }
        _ = rig.Pump();
        model.Wake();
        return plan;
    }

    private static string Shown(SortedDictionary<(int At, int Universe), byte> lit) => Rig.Words(lit.Select(l => (l.Key, l.Value)));

    /// <summary>However seldom the thread wakes, every universe shows at the end what the requests, carried out one by one, come to.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(40)]
    [InlineData(100)]
    public async Task AListIsCarriedOutInItsOrder(int wakesIn)
    {
        var held = 0;
        for (var seed = 1UL; seed <= 900; seed++)
        {
            await using var rig = new Rig();
            var (model, said) = (new Model(), new List<string>());
            var plan = Script(new Pcg32(seed * 7919 + (ulong)wakesIn), rig, model, 2 + (int)(seed % 60), wakesIn, said);
            var words = $"{seed}: {string.Join(", ", said)}";
            Assert.True(Shown(model.Lit) == Shown(rig.Lit), $"{words}: {Shown(rig.Lit)} and not {Shown(model.Lit)}");
            held += model.Lit.Count > 0 && !model.Master ? 1 : 0;
            Ends(rig, model, plan, words);
        }
        // Frames are sent only as the thread wakes: of lists woken once at the end none holds a look.
        Assert.InRange(held, wakesIn == 0 ? 0 : 10, 900);
    }

    /// <summary>Where only a few may wait the list is carried out in part: the program, the master and the nodes that are off are those asked for in the
    /// end all the same, and nothing is lit that would be dark with the list whole, but for a look nobody had any more.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 30)]
    [InlineData(2, 15)]
    [InlineData(4, 15)]
    [InlineData(9, 5)]
    public async Task TooLongAListEndsAsAsked(int most, int wakesIn)
    {
        for (var seed = 1UL; seed <= 600; seed++)
        {
            await using var rig = new Rig(most);
            var (model, said) = (new Model(), new List<string>());
            var plan = Script(new Pcg32(seed * 104729 + (ulong)(most * 100 + wakesIn)), rig, model, 2 + (int)(seed % 60), wakesIn, said);
            var words = $"{seed}: {string.Join(", ", said)}";
            var wrong = rig.Lit.Keys.Where(k => !model.Lit.ContainsKey(k) && !model.Lost.Contains(k)).ToList();
            Assert.True(wrong.Count == 0, $"{words}: {string.Join(' ', wrong)} is lit, and {Shown(model.Lit)} is to be");
            Ends(rig, model, plan, words);
        }
    }

    /// <summary>A frame after everything goes to every universe that is on, and to no other.</summary>
    private static void Ends(Rig rig, Model model, Plan plan, string words)
    {
        Assert.Equal(model.Master, rig.Sender.Master);
        if (plan.Rows == 0)
            return;
        rig.Frame(plan, 250);
        _ = rig.Pump();
        var sent = rig.Sent.Select(s => ((s.At, s.Universe), s.Value)).Order();
        var due = model.Sending.Select(k => (k, (byte)250)).Order();
        Assert.True(Rig.Words(due) == Rig.Words(sent), $"{words}: a frame after is {Rig.Words(sent)} and not {Rig.Words(due)}");
    }
}
