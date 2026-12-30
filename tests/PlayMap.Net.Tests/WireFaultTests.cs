using System.Diagnostics;
using PlayMap.Core.Bus;
using PlayMap.Core.Wire;
using PlayMap.Net.Wire;

namespace PlayMap.Net.Tests;

/// <summary>A fault in the node as the line wire reads its STATE, its context or its project: a line is answered once, by its OK or by its
/// fault and never by both; a subscription that faulted has changed nothing; a connection whose greeting faulted is a listener like any
/// other and hears its STATE as a push; and of a STATE and a context pushed together one that faults takes nothing from the other, is
/// asked for again though nothing changes, and is never taken for pushed.</summary>
public sealed class WireFaultTests
{
    private static readonly WireServerOptions Remote = new() { PlainAuthOnLoopback = false };

    private static WireServer Start(FakeEndpoint endpoint, NodeSettings? settings = null, WireServerOptions? options = null, KeptLines? log = null)
    {
        var server = new WireServer(settings ?? TestSettings.Make(trustLoopback: true), endpoint, TestSettings.Wall(), options ?? Remote, log);
        server.Start();
        return server;
    }

    private static void AssertState(long seq, string? line) =>
        Assert.StartsWith($"STATE {{\"v\":1,\"seq\":{seq},", line, StringComparison.Ordinal);

    [Fact]
    public async Task AListenerWhoseGreetingFaultsIsAnsweredOnceAndHearsItsStateThoughNothingChanges()
    {
        var endpoint = new FakeEndpoint();
        await using var server = Start(endpoint);
        await using var heard = await LineClient.ConnectAsync(server.Port);
        Assert.Equal("OK", await heard.AskAsync("HELLO Lines"));
        AssertState(1, await heard.ReadAsync());

        endpoint.FaultStates(1);
        await using var c = await LineClient.ConnectAsync(server.Port);
        await c.SendAsync("@h HELLO Stagewatch");
        Assert.Equal("OK @h", await c.ReadAsync());
        AssertState(1, await c.ReadAsync());
        Assert.Equal(1, server.Faults);

        // It is a listener from there on, and the one that had that STATE hears nothing of it twice.
        endpoint.Publish();
        AssertState(2, await c.ReadAsync());
        AssertState(2, await heard.ReadAsync());
    }

    [Fact]
    public async Task ADiallerWhoseGreetingFaultsBehindItsProofIsPairedAndHearsItsState()
    {
        var endpoint = new FakeEndpoint();
        await using var server = Start(endpoint, TestSettings.Make(trustLoopback: false));
        await using var c = await LineClient.ConnectAsync(server.Port);
        var nonce = (await c.ReadAsync())![6..];
        Assert.Equal("OK @h", await c.AskAsync("@h HELLO Stagewatch"));
        endpoint.FaultStates(1);
        await c.SendAsync("@a AUTH-PROOF " + Pairing.Proof(TestSettings.Token, nonce, "Stagewatch"));
        Assert.Equal("OK @a paired", await c.ReadAsync());
        AssertState(1, await c.ReadAsync());
        Assert.Equal("OK @b", await c.AskAsync("@b BLACKOUT ON"));
        AssertState(2, c.Pushes.Count > 0 ? c.Pushes[0] : await c.ReadAsync());
    }

    /// <summary>The greeting said right before a line's answer: the line is answered as ever, once, and no line of its id or of HELLO's says
    /// the fault.</summary>
    [Fact]
    public async Task AGreetingThatFaultsBeforeALinesAnswerTakesNothingFromIt()
    {
        var endpoint = new FakeEndpoint();
        await using var server = Start(endpoint);
        await using var c = await LineClient.ConnectAsync(server.Port);
        endpoint.FaultStates(1);
        await c.SendAsync("@h HELLO Stagewatch\n@p PING 1\n@l PLAYLIST LIST");
        Assert.Equal("OK @h", await c.ReadAsync());
        var rest = new List<string>();
        while (rest.Count < 3)
            rest.Add(await c.ReadAsync() ?? "closed");
        Assert.Single(rest, l => l.StartsWith("OK @p PONG 1 ", StringComparison.Ordinal));
        Assert.Single(rest, l => l == "OK @l []");
        Assert.Single(rest, l => l.StartsWith("STATE {", StringComparison.Ordinal));
        Assert.Equal(1, server.Faults);
    }

    [Theory]
    [InlineData("STATE")]
    [InlineData("CONTEXT")]
    [InlineData("PROJECT")]
    public async Task ASubscriptionThatFaultsIsAnsweredOnceAndChangesNothing(string topic)
    {
        var endpoint = new FakeEndpoint();
        await using var server = Start(endpoint);
        await using var c = await LineClient.ConnectAsync(server.Port);
        endpoint.FaultStates(topic == "STATE" ? 1 : 0);
        endpoint.FaultContexts(topic == "CONTEXT" ? 1 : 0);
        endpoint.FaultProjects(topic == "PROJECT" ? 1 : 0);
        await c.SendAsync("@s SUBSCRIBE " + topic);
        Assert.Equal("ERR @s the node faulted on this line (InvalidOperationException) — fault #1, logged", await c.ReadAsync());

        // Refused is not subscribed: no push of a change made since, and the next line heard is the next line's answer.
        endpoint.Publish(() => endpoint.Headline = "moved");
        endpoint.RenameProject("Show 2");
        Assert.Null(await c.TryReadAsync(500));
        await c.SendAsync("@t SUBSCRIBE " + topic);
        Assert.Equal("OK @t subscribed " + topic.ToLowerInvariant(), await c.ReadAsync());
        Assert.StartsWith(topic + " {", await c.ReadAsync(), StringComparison.Ordinal);
    }

    /// <summary>A change that comes while a listener's first STATE is being read is neither pushed before the answer nor lost: the door's
    /// pushes wait for the listener's start, and the push that waited is the change.</summary>
    [Theory]
    [InlineData("@s HELLO Stagewatch", "OK @s")]
    [InlineData("@s SUBSCRIBE STATE", "OK @s subscribed state")]
    public async Task AChangeWhileTheFirstStateIsReadIsPushedAfterItAndNeverLost(string line, string answer)
    {
        var endpoint = new FakeEndpoint();
        // No window: the push runs on the thread that publishes, so it is over (or waits for the listener's start) when the read goes on.
        await using var server = Start(endpoint, options: Remote with { PushThrottle = TimeSpan.Zero });
        await using var c = await LineClient.ConnectAsync(server.Port);
        var published = Task.CompletedTask;
        endpoint.DuringState = () =>
        {
            endpoint.DuringState = null;
            published = Task.Run(() => endpoint.Publish());
            SpinWait.SpinUntil(() => published.IsCompleted, 200);
        };
        await c.SendAsync(line);
        Assert.Equal(answer, await c.ReadAsync());
        AssertState(1, await c.ReadAsync());
        AssertState(2, await c.ReadAsync());
        await published;
    }

    /// <summary>A STATE that is long in the writing holds up who asks for STATE, and nobody else: another client's subscriptions of the other
    /// kinds are answered, their pushes come, and its PING is.</summary>
    [Fact]
    public async Task ASlowGreetingHoldsUpNobodysOtherSubscription()
    {
        var endpoint = new FakeEndpoint();
        await using var server = Start(endpoint, options: Remote with { PushThrottle = TimeSpan.FromMilliseconds(1) });
        await using var slow = await LineClient.ConnectAsync(server.Port);
        await using var other = await LineClient.ConnectAsync(server.Port);
        using var reading = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        endpoint.DuringState = () =>
        {
            reading.Set();
            go.Wait(TimeSpan.FromSeconds(30));
        };
        try
        {
            await slow.SendAsync("@h HELLO Lines");
            Assert.Equal("OK @h", await slow.ReadAsync());
            Assert.True(reading.Wait(TimeSpan.FromSeconds(10)), "the greeting reads no STATE");

            await other.SendAsync("@p SUBSCRIBE PROJECT\n@c SUBSCRIBE CONTEXT\n@g PING");
            Assert.Equal("OK @p subscribed project", await other.ReplyAsync());
            Assert.Equal("OK @c subscribed context", await other.ReplyAsync());
            Assert.Equal("OK @g PONG", await other.ReplyAsync());
            endpoint.RenameProject("Show 2");
            await other.SendAsync("@i PING");
            while (!other.Pushes.Any(p => p.Contains("Show 2", StringComparison.Ordinal)))
            {
                if (await other.ReadAsync() is { } line)
                    other.Pushes.Add(line);
            }
        }
        finally
        {
            go.Set();
        }
        AssertState(1, await slow.ReadAsync());
    }

    /// <summary>One change's three pushes reach a listener of all three in the door's order, however long one is in the writing: STATE and the
    /// context are said together, and the project comes before both or after both, never between.</summary>
    [Theory]
    [InlineData("STATE")]
    [InlineData("CONTEXT")]
    public async Task AProjectNeverComesBetweenAStateAndItsContext(string slow)
    {
        var endpoint = new FakeEndpoint();
        await using var server = Start(endpoint, options: Remote with { PushThrottle = TimeSpan.FromMilliseconds(1) });
        await using var c = await ListenerAsync(server);
        Assert.Equal("OK subscribed project", await c.AskAsync("SUBSCRIBE PROJECT"));
        Assert.StartsWith("PROJECT {", await c.ReadAsync(), StringComparison.Ordinal);
        using var reading = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        Action hold = () =>
        {
            reading.Set();
            go.Wait(TimeSpan.FromSeconds(30));
        };
        endpoint.DuringState = slow == "STATE" ? hold : null;
        endpoint.DuringContext = slow == "CONTEXT" ? hold : null;
        try
        {
            endpoint.Publish(() => endpoint.Headline = "moved");
            Assert.True(reading.Wait(TimeSpan.FromSeconds(10)), "the push reads no " + slow);
            endpoint.RenameProject("Show 2");
            Assert.Null(await c.TryReadAsync(300));
        }
        finally
        {
            go.Set();
        }
        AssertState(2, await c.ReadAsync());
        Assert.StartsWith("CONTEXT {", await c.ReadAsync(), StringComparison.Ordinal);
        Assert.StartsWith("PROJECT {", await c.ReadAsync(), StringComparison.Ordinal);
    }

    /// <summary>A pairing is true whether or not STATE can be read: its answer waits for no STATE, and the greeting follows it.</summary>
    [Fact]
    public async Task APairingIsAnsweredWhileItsGreetingIsStillInTheWriting()
    {
        var endpoint = new FakeEndpoint();
        await using var server = Start(endpoint, TestSettings.Make(trustLoopback: false));
        await using var c = await LineClient.ConnectAsync(server.Port);
        var nonce = (await c.ReadAsync())![6..];
        Assert.Equal("OK @h", await c.AskAsync("@h HELLO Stagewatch"));
        using var go = new ManualResetEventSlim();
        endpoint.DuringState = () => go.Wait(TimeSpan.FromSeconds(30));
        try
        {
            await c.SendAsync("@a AUTH-PROOF " + Pairing.Proof(TestSettings.Token, nonce, "Stagewatch"));
            Assert.Equal("OK @a paired", await c.ReadAsync());
        }
        finally
        {
            go.Set();
        }
        AssertState(1, await c.ReadAsync());
    }

    /// <summary>A listener of both, its pushes on a clock the test moves; what it heard as it subscribed is behind it.</summary>
    private static async Task<LineClient> ListenerAsync(WireServer server)
    {
        var c = await LineClient.ConnectAsync(server.Port);
        Assert.Equal("OK", await c.AskAsync("HELLO Stagewatch"));
        AssertState(1, await c.ReadAsync());
        Assert.Equal("OK subscribed context", await c.AskAsync("SUBSCRIBE CONTEXT"));
        Assert.StartsWith("CONTEXT {", await c.ReadAsync(), StringComparison.Ordinal);
        return c;
    }

    private static async Task PushAsync(ManualTime time, TimeSpan window)
    {
        Assert.True(await Eventually.TrueAsync(() => time.Waiting >= 1), "no push window stands");
        time.Advance(window);
    }

    [Fact]
    public async Task AContextThatFaultsLosesNoStateAndIsPushedByItself()
    {
        var endpoint = new FakeEndpoint();
        var time = new ManualTime();
        await using var server = Start(endpoint, options: Remote with { Time = time });
        await using var c = await ListenerAsync(server);

        endpoint.FaultContexts(1);
        endpoint.Publish(() => endpoint.Headline = "moved");
        await PushAsync(time, Remote.PushThrottle);
        AssertState(2, await c.ReadAsync());
        // Nothing changes again: the context that faulted is asked for by the door itself.
        await PushAsync(time, Remote.PushThrottle);
        Assert.Contains("\"headline\":\"moved\"", await c.ReadAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStateThatFaultsLosesNoContextAndIsPushedByItself()
    {
        var endpoint = new FakeEndpoint();
        var time = new ManualTime();
        await using var server = Start(endpoint, options: Remote with { Time = time });
        await using var c = await ListenerAsync(server);

        endpoint.FaultStates(1);
        endpoint.Publish(() => endpoint.Headline = "moved");
        await PushAsync(time, Remote.PushThrottle);
        Assert.Contains("\"headline\":\"moved\"", await c.ReadAsync(), StringComparison.Ordinal);
        await PushAsync(time, Remote.PushThrottle);
        AssertState(2, await c.ReadAsync());
    }

    [Fact]
    public async Task AProjectThatFaultsIsPushedByItself()
    {
        var endpoint = new FakeEndpoint();
        var log = new KeptLines();
        await using var server = Start(endpoint, options: Remote with { PushThrottle = TimeSpan.FromMilliseconds(1), AnimatingPushEvery = TimeSpan.FromMilliseconds(100) }, log: log);
        await using var c = await LineClient.ConnectAsync(server.Port);
        Assert.Equal("OK subscribed project", await c.AskAsync("SUBSCRIBE PROJECT"));
        Assert.StartsWith("PROJECT {", await c.ReadAsync(), StringComparison.Ordinal);

        // Two askings fault, and nothing changes again: the door asks by itself until the project is read.
        endpoint.FaultProjects(2);
        endpoint.RenameProject("Show 2");
        Assert.Contains("\"Show 2\"", await c.ReadAsync(), StringComparison.Ordinal);
        Assert.Single(log.Warnings, w => w.StartsWith("The project for the line wire's listeners could not be read", StringComparison.Ordinal));
        Assert.Null(await c.TryReadAsync(400));
    }

    [Fact]
    public async Task AFaultThatGoesOnIsAskedAboutAtTheAnimatingPaceAndSaidOnce()
    {
        var endpoint = new FakeEndpoint();
        var log = new KeptLines();
        await using var server = Start(endpoint, options: Remote with { PushThrottle = TimeSpan.FromMilliseconds(1), AnimatingPushEvery = TimeSpan.FromMilliseconds(100) }, log: log);
        await using var c = await ListenerAsync(server);
        endpoint.ThrowOnState = true;
        var reads = endpoint.StateReads;
        endpoint.Publish();
        var clock = Stopwatch.StartNew();
        Assert.True(await Eventually.TrueAsync(() => endpoint.StateReads - reads >= 5), "asked again though nothing changes");
        reads = endpoint.StateReads - reads;
        Assert.InRange(reads, 5, (clock.ElapsedMilliseconds / 100) + 2);
        Assert.Single(log.Warnings, w => w.StartsWith("STATE for the line wire's listeners could not be read", StringComparison.Ordinal));
        endpoint.ThrowOnState = false;
        AssertState(2, await c.ReadAsync());
        // Written, so it is asked for no more.
        await Task.Delay(150);
        reads = endpoint.StateReads;
        Assert.Null(await c.TryReadAsync(400));
        Assert.InRange(endpoint.StateReads - reads, 0, 1);
    }

    [Fact]
    public async Task AnActivityProbeThatGoesOnFaultingIsAskedOnAndSaidOnce()
    {
        var endpoint = new FakeEndpoint();
        var log = new KeptLines();
        var asked = 0;
        bool Probe()
        {
            Interlocked.Increment(ref asked);
            throw new InvalidOperationException("the probe faults");
        }

        await using var server = Start(endpoint, options: Remote with { IsAnimating = Probe, AnimatingPushEvery = TimeSpan.FromMilliseconds(20) }, log: log);
        Assert.True(await Eventually.TrueAsync(() => Volatile.Read(ref asked) >= 5), "the probe is asked again");
        Assert.Single(log.Warnings);
    }
}
