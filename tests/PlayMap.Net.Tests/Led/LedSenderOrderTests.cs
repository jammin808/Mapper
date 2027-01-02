using System.Globalization;
using System.Net;
using System.Net.Sockets;
using PlayMap.Core.Dmx;
using PlayMap.Core.Led;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Net.Control;
using PlayMap.Net.Led;
using PlayMap.Tests;

namespace PlayMap.Net.Tests.Led;

/// <summary>What is asked of the sender before its thread wakes, be it one request or many, comes out as if it had woken after each: every OFF
/// is carried out as it was asked, nothing handed in before it goes out after it, and the ON after it is an ON. The clock is moved by hand, and
/// every packet is read where it leaves.</summary>
public sealed class LedSenderOrderTests
{
    private const string One = "ln00000001";
    private const string Two = "ln00000002";

    private static string Loopback => Environment.GetEnvironmentVariable("PLAYMAP_TEST_LOOPBACK") is { Length: > 0 } a ? a : "127.0.0.1";

    /// <summary>An Art-Net endpoint that writes down what it is given: each universe's node, number and first slot; syncs and polls left out.</summary>
    private sealed class Wire : IArtNetEndpoint
    {
        private ArtNetReceived? _received;

        public event ArtNetReceived? Received
        {
            add => _received += value;
            remove => _received -= value;
        }

        public List<(int Node, int Universe, byte Value)> Sent { get; } = [];

        public IPAddress? Interface => null;

        public string? Problem => null;

        public SocketAddress AddressOf(IPEndPoint to) => to.Serialize();

        public bool Send(ReadOnlySpan<byte> packet, SocketAddress to)
        {
            if (ArtNet.TryReadDmx(packet, out var head, out var slots))
                Sent.Add((((IPEndPoint)new IPEndPoint(IPAddress.Any, 0).Create(to)).Address.GetAddressBytes()[3], head.PortAddress, slots[0]));
            return true;
        }

        /// <summary>What was sent since this was last asked, in words.</summary>
        public string Take()
        {
            var said = string.Join(' ', Sent.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Node}.{s.Universe}={s.Value}")));
            Sent.Clear();
            return said;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>A rig of two Art-Net nodes, 10.0.0.1 with universe 1 and 10.0.0.2 with universe 2, as its programs say it.</summary>
    private sealed class Rig : IAsyncDisposable
    {
        private readonly Guid _cid = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        private long _serial;
        private long _leader = 1_760_000_000_000_000_000L;

        public Rig(int mostAsks)
        {
            Sender = new LedSender(new LedSenderOptions { ArtNet = Wire, Bind = IPAddress.Parse(Loopback), Clock = Clock }) { MostAsks = mostAsks };
            Apply(One, Two);
            Sender.SetMaster(true, false);
        }

        public ManualClock Clock { get; } = new(1_000_000_000);

        public Wire Wire { get; } = new();

        public LedSender Sender { get; }

        public void Apply(params string[] nodes) => Apply(1, nodes);

        /// <summary>A program with these nodes on; the first node's universe as given.</summary>
        public void Apply(int universe, params string[] nodes)
        {
            LedNode Node(string id, int at) => new(id, id, LedProtocol.ArtNet, $"10.0.0.{at}", 0, nodes.Contains(id), 0, 0, LedSync.Latch, 510, "#FFFFFF");
            LedFixture Strip(string id, string node, int universe) => new(id, id, "builtin:rgb", LedSpace.Canvas, "cv00000001", Transform3.Identity,
                new LedLayout(LedShape.Line, 10, 1, new Vec3d(9, 0, 0), LedStart.TopLeft, false, false, []), new LedPatch(node, universe, 1), LedSampling.Point, 0,
                LedColor.Neutral, true, false, false, "#FF8800", []);
            var p = Project.CreateDefault("LED") with
            {
                Canvases = [new Canvas("cv00000001", "Wall", 1024, 64, "#000000", [])],
                Leds = new LedRig { Nodes = [Node(One, 1), Node(Two, 2)], Fixtures = [Strip("lf00000001", One, universe), Strip("lf00000002", Two, 2)] },
            };
            Plan = LedPlanBuilder.Build(p, 200, ++_serial);
            Sender.Apply(LedPrograms.Build(Plan, _cid, "test"));
        }

        public LedPlan Plan { get; private set; } = LedPlan.Empty;

        /// <summary>Hands in a frame of the newest plan, its light now.</summary>
        public void Frame(byte fill)
        {
            _leader += 1_000_000_000;
            var f = Sender.Sink.Rent(Plan.Rows.Length)!;
            Array.Fill(f.Slots, fill, 0, Plan.Rows.Length * LedPlan.SlotsPerRow);
            (f.LeaderNs, f.LightMonoNs, f.PlanSerial) = (_leader, Clock.NowNs, Plan.Serial);
            Sender.Sink.Submit(f);
        }

        /// <summary>One waking of the sender's thread, and what it sent.</summary>
        public string Pump()
        {
            Clock.Advance(1_000_000);
            Sender.Pump(Clock.NowNs);
            return Wire.Take();
        }

        public ValueTask DisposeAsync() => Sender.DisposeAsync();
    }

    /// <summary>A rig that shows 50.</summary>
    private static Rig Lit(int mostAsks = 64)
    {
        var rig = new Rig(mostAsks);
        _ = rig.Pump();
        rig.Frame(50);
        Assert.Equal("1.1=50 2.2=50", rig.Pump());
        return rig;
    }

    [Fact]
    public async Task AnOffAndTheOnAfterItAreBothCarriedOut()
    {
        await using var rig = Lit();
        rig.Frame(60);
        rig.Sender.SetMaster(false, blackFirst: true);
        rig.Sender.SetMaster(true, false);
        // The frame handed in before the OFF is not sent, nor is it after.
        Assert.Equal("1.1=0 2.2=0", rig.Pump());
        Assert.Equal("", rig.Pump());
        rig.Frame(70);
        Assert.Equal("1.1=70 2.2=70", rig.Pump());
        Assert.Equal(0, rig.Sender.Stale);
    }

    /// <summary>A frame after the ON is sent after the black frame, in the same waking too.</summary>
    [Fact]
    public async Task AFrameAfterTheOnFollowsTheBlackFrame()
    {
        await using var rig = Lit();
        rig.Frame(60);
        rig.Sender.SetMaster(false, blackFirst: true);
        rig.Frame(61);
        rig.Sender.SetMaster(true, false);
        rig.Frame(70);
        Assert.Equal("1.1=0 2.2=0 1.1=70 2.2=70", rig.Pump());
    }

    /// <summary>A frame taken and waiting for its instant as the OFF is asked is dropped with it.</summary>
    [Fact]
    public async Task AFrameThatWaitsForItsInstantIsDroppedByTheOff()
    {
        await using var rig = Lit();
        rig.Clock.Advance(-50_000_000);
        rig.Frame(60);
        rig.Clock.Advance(-50_000_000);
        Assert.Equal("", rig.Pump());
        rig.Sender.SetMaster(false, blackFirst: true);
        rig.Sender.SetMaster(true, false);
        rig.Clock.Advance(200_000_000);
        Assert.Equal("1.1=0 2.2=0", rig.Pump());
    }

    /// <summary>HOLD sends nothing, and the look that is held is never sent again: not by the ON, nor by the keep-alive after it.</summary>
    [Fact]
    public async Task WhatWasHeldIsNotSentAgainAfterTheOn()
    {
        await using var rig = Lit();
        rig.Frame(60);
        rig.Sender.SetMaster(false, blackFirst: false);
        rig.Sender.SetMaster(true, false);
        Assert.Equal("", rig.Pump());
        for (var i = 0; i < 5; i++)
        {
            rig.Clock.Advance(1_000_000_000);
            var next = rig.Sender.Pump(rig.Clock.NowNs);
            Assert.InRange(next - rig.Clock.NowNs, 50_000_000, 100_000_000);
        }
        Assert.Equal("", rig.Pump());
        rig.Frame(70);
        Assert.Equal("1.1=70 2.2=70", rig.Pump());
        rig.Clock.Advance(1_000_000_000);
        Assert.Equal("1.1=70 2.2=70", rig.Pump());
    }

    /// <summary>OFF, ON and OFF again is one black frame, and dark at the end; black where either OFF asked for it.</summary>
    [Theory]
    [InlineData(true, true, "1.1=0 2.2=0")]
    [InlineData(true, false, "1.1=0 2.2=0")]
    [InlineData(false, true, "1.1=0 2.2=0")]
    [InlineData(false, false, "")]
    public async Task TwoOffsAreOneBlackFrame(bool first, bool second, string sent)
    {
        await using var rig = Lit();
        rig.Sender.SetMaster(false, first);
        rig.Sender.SetMaster(true, false);
        rig.Sender.SetMaster(false, second);
        rig.Frame(60);
        Assert.Equal(sent, rig.Pump());
        rig.Frame(61);
        Assert.Equal("", rig.Pump());
        Assert.False(rig.Sender.Master);
    }

    /// <summary>An ON and the OFF after it while the output is off: what held its look goes dark, as it does if the thread wakes between.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOnAndAnOffWhileOffAreCarriedOut(bool wakes)
    {
        await using var rig = Lit();
        rig.Sender.SetMaster(false, blackFirst: false);
        Assert.Equal("", rig.Pump());
        rig.Sender.SetMaster(true, false);
        if (wakes)
            Assert.Equal("", rig.Pump());
        rig.Sender.SetMaster(false, blackFirst: true);
        Assert.Equal("1.1=0 2.2=0", rig.Pump());
        // An OFF while it is off is none, whatever it asks for.
        rig.Sender.SetMaster(false, blackFirst: true);
        Assert.Equal("", rig.Pump());
    }

    /// <summary>A node's OFF and ON are a stop, a program without it and one with it: it is dark for a moment and then sends again, the other node
    /// knows nothing of it.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ANodeTurnedOffAndOnSendsAgain(bool black, bool wakes)
    {
        await using var rig = Lit();
        rig.Frame(60);
        rig.Sender.StopNode(One, black);
        rig.Apply(Two);
        var sent = wakes ? rig.Pump() : "";
        rig.Apply(One, Two);
        sent += rig.Pump();
        Assert.Equal(black ? "1.1=0" : "", sent);
        rig.Frame(70);
        Assert.Equal("1.1=70 2.2=70", rig.Pump());
    }

    /// <summary>A node that holds its look and is turned on and off again before a frame came is dark then, as the OFF asked.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANodeThatHeldItsLookGoesDarkAtTheNextOff(bool wakes)
    {
        await using var rig = Lit();
        rig.Sender.StopNode(One, blackFirst: false);
        rig.Apply(Two);
        var sent = wakes ? rig.Pump() : "";
        rig.Apply(One, Two);
        sent += wakes ? rig.Pump() : "";
        Assert.Equal("", sent);
        rig.Sender.StopNode(One, blackFirst: true);
        rig.Apply(Two);
        Assert.Equal("1.1=0", rig.Pump());
    }

    /// <summary>The master's OFF with a node's HOLD on either side of it: each is done in its turn.</summary>
    [Fact]
    public async Task ANodesStopAndTheMastersKeepTheirOrder()
    {
        await using var held = Lit();
        held.Sender.StopNode(One, blackFirst: false);
        held.Apply(Two);
        held.Sender.SetMaster(false, blackFirst: true);
        held.Sender.SetMaster(true, false);
        Assert.Equal("2.2=0", held.Pump());

        await using var black = Lit();
        black.Sender.SetMaster(false, blackFirst: true);
        black.Sender.SetMaster(true, false);
        black.Sender.StopNode(One, blackFirst: false);
        black.Apply(Two);
        Assert.Equal("1.1=0 2.2=0", black.Pump());

        // While the master is off a node is stopped already: the program that drops it leaves what it holds.
        await using var off = Lit();
        off.Sender.SetMaster(false, blackFirst: false);
        off.Sender.StopNode(One, blackFirst: true);
        off.Apply(Two);
        off.Sender.SetMaster(true, false);
        Assert.Equal("", off.Pump());
        off.Frame(70);
        Assert.Equal("2.2=70", off.Pump());
    }

    /// <summary>Programs in a row are the last of them: an edit taken back before the thread wakes is seen by no node. One made while the output was
    /// on, before an OFF that holds, lets go of what it let go of.</summary>
    [Fact]
    public async Task AProgramBetweenIsCarriedOutWhereItWasAsked()
    {
        await using var back = Lit();
        back.Apply(9, One, Two);
        back.Apply(1, One, Two);
        Assert.Equal("", back.Pump());

        await using var before = Lit();
        before.Apply(9, One, Two);
        before.Sender.SetMaster(false, blackFirst: false);
        Assert.Equal("1.1=0", before.Pump());

        await using var after = Lit();
        after.Sender.SetMaster(false, blackFirst: false);
        after.Apply(9, One, Two);
        Assert.Equal("", after.Pump());
    }

    /// <summary>A sender that ends with an OFF it has not taken does what was asked: held stays held, and black is sent once.</summary>
    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "1.1=0 2.2=0")]
    public async Task AnOffJustBeforeTheEndIsCarriedOut(bool black, string sent)
    {
        var rig = Lit();
        rig.Sender.SetMaster(false, black);
        await rig.DisposeAsync();
        Assert.Equal(sent, rig.Wire.Take());
    }

    [Fact]
    public async Task ASenderThatEndsAfterAnOffAndOnLeavesNoLookUp()
    {
        var rig = Lit();
        rig.Sender.SetMaster(false, blackFirst: true);
        rig.Sender.SetMaster(true, false);
        rig.Frame(70);
        Assert.Equal("1.1=0 2.2=0 1.1=70 2.2=70", rig.Pump());
        await rig.DisposeAsync();
        Assert.Equal("1.1=0 2.2=0", rig.Wire.Take());
    }

    /// <summary>However often OFF and ON are asked for before the thread wakes, what waits for it stays few, and the rig goes black once.</summary>
    [Fact]
    public async Task ManyRequestsAreOneBlackFrame()
    {
        await using var rig = Lit();
        for (var i = 0; i < 10_000; i++)
        {
            rig.Sender.SetMaster(false, blackFirst: i == 3);
            rig.Sender.SetMaster(true, false);
        }
        Assert.InRange(rig.Sender.Waiting, 1, 80);
        Assert.Equal("1.1=0 2.2=0", rig.Pump());
        for (var i = 0; i < 1000; i++)
        {
            rig.Sender.StopNode(One, blackFirst: i == 3);
            rig.Apply(Two);
            rig.Apply(One, Two);
        }
        Assert.InRange(rig.Sender.Waiting, 1, 80);
        rig.Frame(70);
        Assert.Equal("1.1=0 1.1=70 2.2=70", rig.Pump());
        for (var i = 0; i < 1000; i++)
        {
            rig.Sender.StopNode(One, blackFirst: i == 3);
            rig.Apply(Two);
            rig.Apply(One, Two);
        }
        Assert.Equal("1.1=0", rig.Pump());
        rig.Frame(80);
        Assert.Equal("1.1=80 2.2=80", rig.Pump());
    }

    /// <summary>Random requests, as the verbs and edits make them: a sender that wakes after each, one that wakes once at the end, and one that folds
    /// what waits after every few leave every universe with the same value and have blacked the same ones.</summary>
    [Fact]
    public async Task WakingOnceComesToWhatWakingEachTimeDoes()
    {
        for (var seed = 1UL; seed <= 400; seed++)
        {
            await using var each = Lit();
            await using var once = Lit();
            await using var folds = Lit(mostAsks: 3);
            var rigs = new[] { each, once, folds };
            var sent = new[] { "", "", "" };
            var random = new Pcg32(seed);
            var (on, one, two) = (true, true, true);
            var asked = new List<string>();
            for (var i = 0; i < 2 + (int)(seed % 12); i++)
            {
                var (what, black) = (random.NextUInt() % 4, random.NextUInt() % 2 == 0);
                foreach (var rig in rigs)
                {
                    void Apply() => rig.Apply([.. one ? new[] { One } : [], .. two ? new[] { Two } : []]);
                    switch (what)
                    {
                        case 0 or 1:
                            rig.Sender.SetMaster(!on, black);
                            break;
                        case 2:
                            if (one)
                                rig.Sender.StopNode(One, black);
                            one = !one;
                            Apply();
                            one = !one;
                            break;
                        default:
                            if (two)
                                rig.Sender.StopNode(Two, black);
                            two = !two;
                            Apply();
                            two = !two;
                            break;
                    }
                }
                asked.Add(what < 2 ? (on ? "OFF" : "ON") + (on && !black ? " HOLD" : "") : $"{what - 1} {(what == 2 ? one : two ) switch { true => black ? "OFF" : "OFF HOLD", _ => "ON" }}");
                (on, one, two) = (what < 2 ? !on : on, what == 2 ? !one : one, what == 3 ? !two : two);
                sent[0] += " " + each.Pump();
            }
            (sent[1], sent[2]) = (once.Pump(), folds.Pump());
            var words = $"{seed}: {string.Join(", ", asked)}";
            string[] Blacked(string s) => [.. s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().Order(StringComparer.Ordinal)];
            Assert.True(Blacked(sent[0]).SequenceEqual(Blacked(sent[1])), $"{words}: woken each time {sent[0]}, woken once {sent[1]}");
            Assert.True(Blacked(sent[0]).SequenceEqual(Blacked(sent[2])), $"{words}: woken each time {sent[0]}, folded {sent[2]}");
            foreach (var rig in rigs)
                if (one || two)
                    rig.Frame(99);
            var last = rigs.Select(r => r.Pump()).ToArray();
            Assert.True(last[0] == last[1] && last[0] == last[2], $"{words}: a frame after is {last[0]}, {last[1]}, {last[2]}");
        }
    }

    /// <summary>A node let go of with its look up is brought back and told to go dark, among more requests than wait: it goes dark, and is not lit by
    /// what else is asked.</summary>
    [Theory]
    [InlineData("node")]
    [InlineData("master")]
    [InlineData("dropped")]
    public async Task ANodeThatHoldsItsLookGoesDarkHoweverManyRequestsWait(string off)
    {
        await using var rig = Lit();
        rig.Sender.StopNode(One, blackFirst: false);
        rig.Apply(Two);
        Assert.Equal("", rig.Pump());
        rig.Apply(One, Two);
        switch (off)
        {
            case "node":
                rig.Sender.StopNode(One, blackFirst: true);
                break;
            case "master":
                rig.Sender.SetMaster(false, blackFirst: true);
                rig.Sender.SetMaster(true, false);
                break;
            default:
                // An edit alone takes the node away, after something else was asked.
                rig.Sender.StopNode(Two, blackFirst: true);
                break;
        }
        rig.Apply(Two);
        for (var i = 0; i < 200; i++)
        {
            rig.Sender.SetMaster(false, blackFirst: false);
            rig.Sender.SetMaster(true, false);
        }
        Assert.InRange(rig.Sender.Waiting, 1, 80);
        Assert.Equal(off == "node" ? "1.1=0" : "1.1=0 2.2=0", string.Join(' ', rig.Pump().Split(' ').Order(StringComparer.Ordinal)));
        rig.Frame(70);
        Assert.Equal("2.2=70", rig.Pump());
    }

    /// <summary>The thread has taken a node's stop, and the program without it waits with more requests than are kept one by one: what becomes of the node
    /// among them, dark or sending again, and that one told to stop stays stopped, is as if the thread woke each time.</summary>
    [Theory]
    [InlineData(false, "dark")]
    [InlineData(false, "again")]
    [InlineData(false, "master")]
    [InlineData(false, "stopped")]
    [InlineData(true, "again")]
    [InlineData(true, "stopped")]
    public async Task ANodeWhoseStopIsTakenAlreadyFollowsWhatWaits(bool black, string then)
    {
        await using var rig = Lit();
        rig.Sender.StopNode(One, black);
        Assert.Equal(black ? "1.1=0" : "", rig.Pump());
        if (then is "dark" or "again")
        {
            rig.Apply(Two);
            rig.Apply(One, Two);
        }
        if (then == "dark")
        {
            rig.Sender.StopNode(One, blackFirst: true);
            rig.Apply(Two);
        }
        if (then == "master")
        {
            rig.Sender.SetMaster(false, blackFirst: false);
            rig.Sender.SetMaster(true, false);
        }
        for (var i = 0; i < 200; i++)
            rig.Sender.StopNode(Two, blackFirst: false);
        Assert.InRange(rig.Sender.Waiting, 1, 80);
        Assert.Equal(then == "dark" ? "1.1=0" : "", rig.Pump());
        rig.Frame(70);
        Assert.Equal(then is "again" or "master" ? "1.1=70" : "", rig.Pump());
    }

    /// <summary>A node that left the program while the output was off, its look held, was told to go dark by nobody: what the output is asked after that
    /// leaves it alone, however many requests wait.</summary>
    [Fact]
    public async Task ANodeThatLeftWhileTheOutputWasHeldKeepsItsLook()
    {
        await using var rig = Lit();
        rig.Sender.SetMaster(false, blackFirst: false);
        Assert.Equal("", rig.Pump());
        rig.Apply(Two);
        for (var i = 0; i < 200; i++)
        {
            rig.Sender.SetMaster(true, false);
            rig.Sender.SetMaster(false, blackFirst: true);
        }
        Assert.InRange(rig.Sender.Waiting, 1, 80);
        Assert.Equal("2.2=0", rig.Pump());
    }

    /// <summary>Random requests after nodes were let go of with their looks up and the thread has taken that: woken after each, woken once, and folded
    /// after every one or few, each universe ends at the same value.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    public async Task WhatIsHeldGoesDarkTheSameHoweverOftenTheThreadWakes(int mostAsks)
    {
        for (var seed = 1UL; seed <= 400; seed++)
        {
            await using var each = Lit();
            await using var once = Lit();
            await using var folds = Lit(mostAsks);
            var rigs = new[] { each, once, folds };
            var random = new Pcg32(seed);
            var (on, one, two) = (true, true, true);
            var asked = new List<string>();
            var shown = rigs.Select(_ => new SortedDictionary<string, string>(StringComparer.Ordinal) { ["1.1"] = "50", ["2.2"] = "50" }).ToArray();
            void Take(int rig)
            {
                foreach (var sent in rigs[rig].Pump().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Split('=')))
                    shown[rig][sent[0]] = sent[1];
            }
            for (var i = 0; i < 24; i++)
            {
                var (what, black, stops, between) = (random.NextUInt() % 4, random.NextUInt() % 2 == 0, random.NextUInt() % 4 != 0, random.NextUInt() % 2 == 0);
                if (what == 3)
                {
                    // A stop alone: the node stays in the program, and stopped.
                    var which = stops ? One : Two;
                    foreach (var rig in rigs)
                        rig.Sender.StopNode(which, black);
                    asked.Add($"{which} stops {black}");
                    Take(0);
                    continue;
                }
                var is1 = what == 1;
                var goes = what != 0 && (is1 ? one : two);
                (on, one, two) = (what == 0 ? !on : on, is1 ? !one : one, what == 2 ? !two : two);
                foreach (var rig in rigs)
                {
                    if (what == 0)
                    {
                        rig.Sender.SetMaster(on, black);
                        continue;
                    }
                    // A node goes by the verb, which stops it, or by an edit alone.
                    if (goes && stops)
                        rig.Sender.StopNode(is1 ? One : Two, black);
                    // The thread may wake between the two: it has the stop then, and the program waits.
                    if (i <= 6 && between)
                        Take(Array.IndexOf(rigs, rig));
                    rig.Apply([.. one ? new[] { One } : [], .. two ? new[] { Two } : []]);
                }
                asked.Add((what == 0 ? $"master {on} {black}" : goes ? $"{what} goes {(stops ? black : "by an edit")}" : $"{what} comes") + (i <= 6 && between ? " (woken between)" : ""));
                Take(0);
                // The first six are taken one by one by all, and of the seventh the stop may be: some of what they held waits with the thread then.
                if (i < 6)
                {
                    Take(1);
                    Take(2);
                }
            }
            Take(1);
            Take(2);
            var words = $"{seed}: {string.Join(", ", asked)}";
            Assert.True(shown[0].SequenceEqual(shown[1]), $"{words}: woken each time {string.Join(' ', shown[0])}, woken once {string.Join(' ', shown[1])}");
            Assert.True(shown[0].SequenceEqual(shown[2]), $"{words}: woken each time {string.Join(' ', shown[0])}, folded {string.Join(' ', shown[2])}");
            foreach (var rig in rigs)
                if (one || two)
                    rig.Frame(99);
            var last = rigs.Select(r => r.Pump()).ToArray();
            Assert.True(last[0] == last[1] && last[0] == last[2], $"{words}: a frame after is {last[0]}, {last[1]}, {last[2]}");
        }
    }

    /// <summary>The stream terminations of sACN go with each black frame, and the frames after it begin the stream anew.</summary>
    [Fact]
    public async Task SacnTerminatesItsStreamsBetweenAnOffAndTheOnAfterIt()
    {
        using var receiver = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 2000 };
        receiver.Bind(new IPEndPoint(IPAddress.Parse(Loopback), 0));
        var clock = new ManualClock(1_000_000_000);
        await using var sender = new LedSender(new LedSenderOptions { Bind = IPAddress.Parse(Loopback), Clock = clock });
        var program = new LedNodeProgram(One, "Node", LedProtocol.Sacn, Loopback, (IPEndPoint)receiver.LocalEndPoint!, 44_000, 0, false, 100, 0, false, 0, [1], [30], 0, "");
        sender.Apply(new LedSendProgram(1, [program], new byte[LedPlan.SlotsPerRow], Guid.NewGuid(), "test", ""));
        sender.SetMaster(true, false);
        void Frame(byte fill)
        {
            var f = sender.Sink.Rent(1)!;
            Array.Fill(f.Slots, fill, 0, LedPlan.SlotsPerRow);
            (f.LeaderNs, f.LightMonoNs, f.PlanSerial) = (fill * 1_000_000_000L, clock.NowNs, 1);
            sender.Sink.Submit(f);
        }
        Frame(50);
        sender.Pump(clock.NowNs);
        Frame(60);
        sender.SetMaster(false, blackFirst: true);
        sender.SetMaster(true, false);
        Frame(70);
        clock.Advance(1_000_000);
        sender.Pump(clock.NowNs);
        var got = new List<(byte, bool)>();
        var packet = new byte[2048];
        while (got.Count < 6)
        {
            var n = receiver.Receive(packet);
            Assert.True(Sacn.TryReadData(packet.AsSpan(0, n), out var head, out var slots));
            got.Add((slots[0], head.Terminated));
        }
        Assert.Equal([(50, false), (0, false), (0, true), (0, true), (0, true), (70, false)], got);
        Assert.Equal(0, receiver.Available);
    }

    /// <summary>A sender warm with OFFs and ONs allocates nothing to carry them out, and its ordinary waking nothing either.</summary>
    [Fact]
    public async Task CarryingOutAnOffAndAnOnAllocatesNothing()
    {
        var clock = new ManualClock(1_000_000_000);
        await using var wire = new Quiet();
        await using var sender = new LedSender(new LedSenderOptions { ArtNet = wire, Bind = IPAddress.Parse(Loopback), Clock = clock });
        sender.Apply(OneNode());
        sender.SetMaster(true, false);
        void Round(int k)
        {
            var f = sender.Sink.Rent(1)!;
            (f.LeaderNs, f.LightMonoNs, f.PlanSerial) = (k * 1_000_000_000L, clock.NowNs, 1);
            sender.Sink.Submit(f);
            sender.Pump(clock.NowNs);
            sender.SetMaster(false, blackFirst: true);
            sender.SetMaster(true, false);
            clock.Advance(1_000_000);
            sender.Pump(clock.NowNs);
            sender.Pump(clock.NowNs);
        }
        for (var k = 1; k <= 50; k++)
            Round(k);
        var before = Allocations.Start();
        for (var k = 51; k <= 500; k++)
            Round(k);
        Assert.Equal(0, Allocations.Since(before));
        Assert.Equal(500, sender.View().Nodes[0].Frames);
    }

    /// <summary>With its own thread: it is in the middle of a frame's packets while the OFF, the ON and frames before, between and after are handed in.
    /// </summary>
    [Fact]
    public async Task WhatIsAskedWhileTheThreadSendsIsCarriedOutInItsOrder()
    {
        using var inside = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        var sent = new List<byte>();
        using var done = new ManualResetEventSlim();
        await using var wire = new Quiet
        {
            Heard = value =>
            {
                lock (sent)
                    sent.Add(value);
                if (value == 50)
                {
                    inside.Set();
                    goOn.Wait(TimeSpan.FromSeconds(10));
                }
                if (value == 70)
                    done.Set();
            },
        };
        var clock = MonoClock.Instance;
        await using var sender = new LedSender(new LedSenderOptions { ArtNet = wire, Bind = IPAddress.Parse(Loopback), Clock = clock });
        sender.Apply(OneNode());
        sender.SetMaster(true, false);
        void Frame(byte fill)
        {
            var f = sender.Sink.Rent(1)!;
            Array.Fill(f.Slots, fill, 0, LedPlan.SlotsPerRow);
            (f.LeaderNs, f.LightMonoNs, f.PlanSerial) = (fill * 1_000_000_000L, clock.NowNs, 1);
            sender.Sink.Submit(f);
        }
        sender.Start();
        Frame(50);
        Assert.True(inside.Wait(TimeSpan.FromSeconds(10)));
        Frame(60);
        sender.SetMaster(false, blackFirst: true);
        Frame(61);
        sender.SetMaster(true, false);
        Frame(70);
        goOn.Set();
        Assert.True(done.Wait(TimeSpan.FromSeconds(10)));
        lock (sent)
            Assert.Equal([50, 0, 70], sent);
    }

    private static LedSendProgram OneNode() => new(1, [new LedNodeProgram(One, "Node", LedProtocol.ArtNet, "10.0.0.1",
        new IPEndPoint(IPAddress.Parse("10.0.0.1"), ArtNet.Port), 44_000, 0, true, 100, 0, false, 0, [1], [30], 0, "")], new byte[LedPlan.SlotsPerRow],
        Guid.NewGuid(), "test", "");

    private sealed class Quiet : IArtNetEndpoint
    {
        private ArtNetReceived? _received;

        public event ArtNetReceived? Received
        {
            add => _received += value;
            remove => _received -= value;
        }

        public IPAddress? Interface => null;

        public string? Problem => null;

        public SocketAddress AddressOf(IPEndPoint to) => to.Serialize();

        public Action<byte>? Heard { get; init; }

        public bool Send(ReadOnlySpan<byte> packet, SocketAddress to)
        {
            if (Heard is not null && ArtNet.TryReadDmx(packet, out _, out var slots))
                Heard(slots[0]);
            return true;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
