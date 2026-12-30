using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PlayMap.Net.Http;

namespace PlayMap.Net.Tests;

/// <summary>A fault in the node behind <c>/ws</c> is that frame's or that line's, never the screen's: the next frame comes though nothing
/// changed since, a line is answered with the fault's receipt, and the connection is the one that was there. A fault that goes on is asked
/// about at a pace of its own, logged once and not as often as it is met, and the screen hears that what it shows may no longer be so.</summary>
public sealed class WebSocketFaultTests
{
    private static async Task<ClientWebSocket> ConnectAsync(HttpHost host)
    {
        var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri("ws://127.0.0.1:" + host.Port + "/ws"), CancellationToken.None);
        return ws;
    }

    private static HttpHostOptions Beats(double seconds, ILoggerFactory? log = null) => new() { BeatEvery = TimeSpan.FromSeconds(seconds), LoggerFactory = log };

    [Fact]
    public async Task AStateThatFaultsOnceIsTheNextFrameThoughNothingChangesAgain()
    {
        var endpoint = new FakeEndpoint();
        await using var host = await HttpHostTests.StartAsync(endpoint, TestSettings.Make(trustLoopback: true), Beats(30));
        using var ws = await ConnectAsync(host);
        Assert.Contains("\"seq\":1,", await HttpHostTests.ReceiveAsync(ws), StringComparison.Ordinal);

        endpoint.FaultStates(1);
        endpoint.Publish();
        // One change and no other, and no beat for 30 s: the frame is the sender's own second asking.
        Assert.Contains("\"seq\":2,", await HttpHostTests.ReceiveAsync(ws), StringComparison.Ordinal);
        endpoint.Publish();
        Assert.Contains("\"seq\":3,", await HttpHostTests.ReceiveAsync(ws), StringComparison.Ordinal);
        Assert.Equal(WebSocketState.Open, ws.State);
        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }

    [Theory]
    [InlineData("STATE")]
    [InlineData("CONTEXT")]
    public async Task ABareReadThatFaultsIsAnsweredAndTheConnectionStands(string read)
    {
        var endpoint = new FakeEndpoint();
        await using var host = await HttpHostTests.StartAsync(endpoint, TestSettings.Make(trustLoopback: true), Beats(30));
        using var ws = await ConnectAsync(host);
        await HttpHostTests.ReceiveAsync(ws);

        // The sender has sent its frame and asks again only at a change or a beat, so the fault staged is the line's.
        if (read == "STATE")
            endpoint.FaultStates(1);
        else
            endpoint.FaultContexts(1);
        await HttpHostTests.SendAsync(ws, $"{{\"cmd\":\"{read}\",\"id\":\"f1\"}}");
        using (var receipt = JsonDocument.Parse(await HttpHostTests.ReceiveAsync(ws)))
        {
            Assert.Equal(("receipt", "f1", false), (receipt.RootElement.GetProperty("type").GetString(), receipt.RootElement.GetProperty("id").GetString(),
                receipt.RootElement.GetProperty("ok").GetBoolean()));
            Assert.Equal("the node faulted on this line (InvalidOperationException) — fault #1, logged", receipt.RootElement.GetProperty("error").GetString());
        }
        Assert.Equal(1, host.Faults);

        await HttpHostTests.SendAsync(ws, $"{{\"cmd\":\"{read}\",\"id\":\"f2\"}}");
        using (var receipt = JsonDocument.Parse(await HttpHostTests.ReceiveAsync(ws)))
            Assert.Equal(("f2", true), (receipt.RootElement.GetProperty("id").GetString(), receipt.RootElement.GetProperty("ok").GetBoolean()));
        endpoint.Publish();
        Assert.Contains("\"seq\":2,", await HttpHostTests.ReceiveAsync(ws), StringComparison.Ordinal);
        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }

    [Fact]
    public async Task AFaultThatGoesOnIsAskedAboutAtItsOwnPaceSaidOnceAndTheScreenHearsIt()
    {
        var endpoint = new FakeEndpoint();
        var kept = new KeptLines();
        using var log = LoggerFactory.Create(b => b.AddProvider(kept));
        await using var host = await HttpHostTests.StartAsync(endpoint, TestSettings.Make(trustLoopback: true), Beats(0.4, log));
        using var ws = await ConnectAsync(host);
        Assert.Contains("\"seq\":1,", await HttpHostTests.ReceiveAsync(ws), StringComparison.Ordinal);

        endpoint.ThrowOnState = true;
        var reads = endpoint.StateReads;
        var clock = Stopwatch.StartNew();
        var changes = 0;
        while (clock.ElapsedMilliseconds < 10_000 && endpoint.StateReads - reads < 5 && ws.State == WebSocketState.Open)
        {
            endpoint.Publish();
            changes++;
            await Task.Delay(1);
        }
        reads = endpoint.StateReads - reads;
        // Five times a second and no more, however many changes came (one more for a read under way at either end).
        Assert.InRange(reads, 5, (clock.ElapsedMilliseconds / 200) + 2);
        Assert.True(changes > reads, $"{changes} changes, {reads} reads");
        // No frame can be written: the screen is told once a beat is due, by the beat that says so.
        await HttpHostTests.ReceiveUntilAsync(ws, m => m == "{\"type\":\"beat\",\"live\":false}");
        Assert.Single(kept.Warnings, w => w.StartsWith("The STATE of a screen's frame could not be read", StringComparison.Ordinal));

        endpoint.ThrowOnState = false;
        await HttpHostTests.ReceiveUntilAsync(ws, m => m.Contains($"\"seq\":{endpoint.Seq},", StringComparison.Ordinal));
        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }

    /// <summary>Whether anything moves on its own only sets how soon STATE is asked for again: a fault there takes no frame from the
    /// screen.</summary>
    [Fact]
    public async Task AnActivityProbeThatFaultsTakesNoFrameFromTheScreen()
    {
        var endpoint = new FakeEndpoint();
        var kept = new KeptLines();
        using var log = LoggerFactory.Create(b => b.AddProvider(kept));
        await using var host = await HttpHostTests.StartAsync(endpoint, TestSettings.Make(trustLoopback: true),
            Beats(0.4, log) with { IsAnimating = () => throw new InvalidOperationException("a probe's bug") });
        using var ws = await ConnectAsync(host);
        Assert.Contains("\"seq\":1,", await HttpHostTests.ReceiveAsync(ws), StringComparison.Ordinal);
        for (var seq = 2; seq <= 5; seq++)
        {
            endpoint.Publish();
            Assert.Contains($"\"seq\":{seq},", await HttpHostTests.ReceiveAsync(ws), StringComparison.Ordinal);
        }
        Assert.Single(kept.Warnings, w => w.StartsWith("Whether anything moves on its own could not be read", StringComparison.Ordinal));
        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }

    /// <summary>A screen that pings as every connector must (Show Bus 13.10) is sent a pong oftener than a beat: the pongs say the connection
    /// lives, and the beat that says the show is not known comes all the same, at every beat's time.</summary>
    [Fact]
    public async Task AScreenThatPingsHearsThatItsStateIsNotKnownWhileTheFaultGoesOn()
    {
        var endpoint = new FakeEndpoint();
        await using var host = await HttpHostTests.StartAsync(endpoint, TestSettings.Make(trustLoopback: true), Beats(0.4));
        using var ws = await ConnectAsync(host);
        Assert.Contains("\"seq\":1,", await HttpHostTests.ReceiveAsync(ws), StringComparison.Ordinal);

        endpoint.ThrowOnState = true;
        endpoint.Publish();
        var clock = Stopwatch.StartNew();
        var (beats, pongs) = (0, 0);
        while (beats < 3 && clock.ElapsedMilliseconds < 5000)
        {
            await HttpHostTests.SendAsync(ws, "{\"cmd\":\"ping\",\"t\":1}");
            string heard;
            do
            {
                heard = await HttpHostTests.ReceiveAsync(ws);
                beats += heard == "{\"type\":\"beat\",\"live\":false}" ? 1 : 0;
            }
            while (!heard.StartsWith("{\"type\":\"pong\"", StringComparison.Ordinal));
            pongs++;
            await Task.Delay(40);
        }
        Assert.True(beats == 3, $"{beats} beats that say the show is not known, {pongs} pongs, in {clock.ElapsedMilliseconds} ms");
        Assert.True(clock.ElapsedMilliseconds >= 1000, $"three beats in {clock.ElapsedMilliseconds} ms");

        endpoint.ThrowOnState = false;
        await HttpHostTests.ReceiveUntilAsync(ws, m => m.Contains($"\"seq\":{endpoint.Seq},", StringComparison.Ordinal));
        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }
}
