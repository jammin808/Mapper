using PlayMap.Core.Bus;
using PlayMap.Core.Wire;
using PlayMap.Net.Wire;

namespace PlayMap.Net.Tests;

/// <summary>A fault in the node as the line wire reads its STATE, its context or its project: a line is answered once, by its OK or by its
/// fault and never by both; a subscription that faulted has changed nothing; and a connection whose greeting faulted is a listener like any
/// other and hears its STATE as a push.</summary>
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
}
