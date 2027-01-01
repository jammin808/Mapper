using System.Collections.Immutable;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PlayMap.Assistant;
using PlayMap.Core.Bus;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Show;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Devices.Tests.Simulators;
using PlayMap.Engine.Tests.Fleet;
using PlayMap.Engine.Tests.Host;
using PlayMap.Engine.Tests.Sync;
using PlayMap.Net;
using PlayMap.Net.Wire;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Show;

/// <summary>Bursts behind a slow line, over a real line wire and a real engine, beside a twin node that is sent the same lines one at a time,
/// each answered before the next: the whole node ends the same, line for line, and until the turn comes the room is at least as dark, or as
/// still, as the make-safe lines that wait ask. The slow line is held on a gate and the show clock moves by hand, so nothing depends on how
/// the threads run.</summary>
public sealed partial class HeldTurnTests(ITestOutputHelper output)
{
    private const string Slow = "SYNC APPLY";

    /// <summary>Answered as it is read: once it is, the node has heard everything sent before it.</summary>
    private const string AllRead = "@z PING 1";

    /// <summary>An engine's line wire on a free loopback port, and a gate that holds the answer of the slow line.</summary>
    private sealed class Node : IAsyncDisposable
    {
        private readonly WireServer _wire;
        private readonly LineClient _client;
        private readonly Gate _gate;

        private Node(EngineCore engine, WireServer wire, LineClient client, Gate gate) => (Engine, _wire, _client, _gate) = (engine, wire, client, gate);

        public EngineCore Engine { get; }

        public static async Task<Node> StartAsync(EngineCore engine)
        {
            var gate = new Gate();
            engine.RowHeldForTests = (line, _) => line.Raw.Contains(Slow, StringComparison.Ordinal) ? gate.WaitAsync() : Task.CompletedTask;
            var wire = new WireServer(engine.Services.Settings with { Bind = "127.0.0.1", TrustLoopback = true }, engine, engine.Services.Wall, new WireServerOptions { Port = 0 });
            wire.Start();
            return new Node(engine, wire, await LineClient.ConnectAsync(wire.Port), gate);
        }

        /// <summary>The slow line runs and is held, and every line has been heard behind it.</summary>
        public async Task BehindAsync(IEnumerable<string> lines)
        {
            _gate.Close();
            await _client.SendAsync(Slow);
            await _gate.Reached;
            await _client.SendAsync(string.Join('\n', lines) + "\n" + AllRead);
            Assert.StartsWith("OK @z PONG", await _client.ReplyAsync(), StringComparison.Ordinal);
        }

        /// <summary>The gate opens: the answers of the slow line and of the lines behind it.</summary>
        public async Task<List<string>> AnswersAsync(int lines)
        {
            _gate.Open();
            var answers = new List<string>();
            for (var i = 0; i < 1 + lines; i++)
                answers.Add(await _client.ReplyAsync() ?? "the connection ended");
            return answers;
        }

        /// <summary>The lines in one write, with nothing slow before them.</summary>
        public async Task<List<string>> BurstAsync(IReadOnlyCollection<string> lines)
        {
            _gate.Open();
            await _client.SendAsync(string.Join('\n', lines));
            var answers = new List<string>();
            for (var i = 0; i < lines.Count; i++)
                answers.Add(await _client.ReplyAsync() ?? "the connection ended");
            return answers;
        }

        /// <summary>The lines one by one, each answered before the next is sent.</summary>
        public async Task<List<string>> InOrderAsync(IEnumerable<string> lines)
        {
            _gate.Open();
            var answers = new List<string>();
            foreach (var line in lines)
                answers.Add(await _client.AskAsync(line) ?? "the connection ended");
            return answers;
        }

        public async ValueTask DisposeAsync()
        {
            _gate.Open();
            await _client.DisposeAsync();
            await _wire.DisposeAsync();
        }
    }

    private sealed class Gate
    {
        private TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public Task WaitAsync()
        {
            _reached.TrySetResult();
            return _open.Task;
        }

        public void Close()
        {
            _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public void Open() => _open.TrySetResult();
    }

    /// <summary>Two outputs, One and Two, each showing a playlist of its own that plays.</summary>
    private static async Task<ShowRig> TwoAsync()
    {
        var p = Project.CreateDefault("Two");
        var gen = p.Generators[0];
        Playlist List(string id) => new(id, id, [.. new[] { "1", "2", "3" }.Select(n => PlaylistItem.For(id + n, SourceRef.Generator(gen.Id), id + n) with { DurationNs = 100_000_000_000_000 })], true, null);
        var rig = new ShowRig(p with
        {
            Playlists = [List("pl_a"), List("pl_b")],
            Outputs =
            [
                p.Outputs[0] with { Name = "One", Mode = OutputMode.Source, Source = SourceRef.Playlist("pl_a") },
                p.Outputs[0] with { Id = "op_2", Name = "Two", Mode = OutputMode.Source, Source = SourceRef.Playlist("pl_b") },
            ],
        });
        await rig.Ok("PLAYLIST GO pl_a");
        await rig.Ok("PLAYLIST GO pl_b");
        return rig;
    }

    [GeneratedRegex("\\b[a-z]{2}[0-9a-f]{8}\\b")]
    private static partial Regex MadeId();

    /// <summary>Ids the node made are random: each is named by the place it is first seen at.</summary>
    private static string Named(string text)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        return MadeId().Replace(text, m =>
        {
            if (!seen.TryGetValue(m.Value, out var name))
            {
                name = m.Value[..2] + "#" + seen.Count.ToString(CultureInfo.InvariantCulture);
                seen.Add(m.Value, name);
            }
            return name;
        });
    }

    [GeneratedRegex("\"id\":\"fx\",\"stage\":\"[^\"]*\"")]
    private static partial Regex EffectsStage();

    /// <summary>An answer with the ids named. How far the effects' own line has come is left out: a PANIC sends it beside the connection's
    /// lines, so the next answer may find it sent or done.</summary>
    private static string Answered(string text) => EffectsStage().Replace(Named(text), "\"id\":\"fx\"");

    /// <summary>The whole node: the air with every instant in it, the lists, the effects, the show, the project and its undo and redo
    /// steps. What waits for its turn is no part of it: <c>air.held</c> says that apart, and is left out.</summary>
    private static string Whole(EngineCore engine)
    {
        var text = new StringBuilder();
        text.AppendLine(JsonSerializer.Serialize(engine.Air));
        var state = JsonNode.Parse(engine.State().Json)!.AsObject();
        state["air"]!.AsObject().Remove("held");
        foreach (var key in new[] { "air", "video", "playlists", "outputs", "fx", "show" })
            text.Append(key).Append(' ').AppendLine(state[key]?.ToJsonString() ?? "null");
        foreach (var list in engine.Store.Project.Playlists)
            text.Append(list.Id).Append(' ').AppendLine(JsonSerializer.Serialize(engine.Playback.Lane(list.Id)?.Clip) + " " + (engine.Playback.Lane(list.Id)?.ItemId ?? "-"));
        text.AppendLine(ProjectJson(engine));
        foreach (var step in engine.Store.Steps)
            text.Append(step.Number).Append(' ').Append(step.Label).Append(' ').AppendLine(step.Who);
        text.Append("undo ").Append(engine.Store.CanUndo).Append(" redo ").Append(engine.Store.RedoLabel ?? "-");
        return Named(text.ToString());
    }

    private static string ProjectJson(EngineCore engine) => engine.ProjectJson().Json;

    private static async Task Pass(double ms, params ShowRig[] rigs)
    {
        foreach (var rig in rigs)
            rig.Advance(ms);
        foreach (var rig in rigs)
            await rig.Ticked();
    }

    private static async Task SameAsync(ShowRig strict, ShowRig other)
    {
        // A panic's effects are bypassed by a line of its own: both have had its answer.
        foreach (var rig in new[] { strict, other })
            Assert.True(await ShowRig.Eventually(() => rig.Engine.State().Json is var json && !json.Contains("\"stage\":\"sent\"", StringComparison.Ordinal)
                && !json.Contains("\"stage\":\"waiting\"", StringComparison.Ordinal)));
        var (a, b) = (Whole(strict.Engine).Split('\n'), Whole(other.Engine).Split('\n'));
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
            Assert.Equal(i < a.Length ? a[i] : "", i < b.Length ? b[i] : "");
    }

    /// <summary>What an output shows now: "dark", "still" or "lit"; one that is off is dark.</summary>
    private static string Shows(EngineCore engine, string id)
    {
        if (engine.Air.EffectiveBlackout || engine.Store.Project.FindOutput(id) is not { Enabled: true } || engine.AirGain(id, engine.LeaderNowNs) == 0)
            return "dark";
        return engine.Air.Frozen || engine.AirLevelsNow?.Hold(id, engine.LeaderNowNs) == true ? "still" : "lit";
    }

    /// <summary>Every burst of the hold's own table (docs/WIRE.md): the end is strict order's, the room meanwhile what the row says of
    /// outputs One and Two.</summary>
    [Theory]
    [InlineData("", "PANIC", "dark dark")]
    [InlineData("", "PANIC;PANIC", "dark dark")]
    [InlineData("PANIC SET ALL SAFE SAFE color:#FF0000;PANIC", "PANIC CLEAR;PANIC;PANIC", "dark dark")]
    [InlineData("", "BLACKOUT ON;BLACKOUT OFF", "dark dark")]
    [InlineData("", "BLACKOUT TOGGLE;BLACKOUT TOGGLE", "dark dark")]
    [InlineData("", "MASTER 0;MASTER 100 FADE 100", "dark dark")]
    [InlineData("PANIC SET op_1 SAFE SAFE color:#FF0000", "SET op_1 name Left;PANIC ON Left;PANIC ON Left", "dark dark")]
    [InlineData("", "PANIC ON One;SET op_1 name Left;PANIC ON Left", "dark dark")]
    [InlineData("SET op_1 name Left", "PANIC ON One;SET op_1 name One;PANIC ON One", "dark dark")]
    [InlineData("PANIC ON op_1", "SET op_1 name Left;PANIC ON Left", "dark dark")]
    [InlineData("", "ADD output {\"name\":\"Nine\"};PANIC;PANIC ON Nine", "dark dark")]
    [InlineData("", "PANIC;ADD output {\"name\":\"Nine\"};PANIC SHUTTER", "dark dark")]
    [InlineData("", "PANIC;ADD output {\"name\":\"Nine\"};PANIC FREEZE", "dark dark")]
    [InlineData("", "ADD output {\"name\":\"Nine\"};SET op_1 name Left;PANIC ON Left;PANIC SET ALL FREEZE;PANIC", "dark dark")]
    [InlineData("", "OUTPUT ENABLE op_1 OFF;PANIC SET ALL FREEZE;UNDO", "lit lit")]
    [InlineData("FX ADD op_1 fx.invert", "OUTPUT ENABLE op_1 OFF;PANIC FX-OFF;UNDO", "still still")]
    [InlineData("FX ADD op_1 fx.invert;OUTPUT ENABLE op_1 OFF;UNDO", "REDO;PANIC FX-OFF", "still still")]
    [InlineData("FX ADD op_1 fx.invert", "OUTPUT ENABLE op_1 OFF;PANIC FX-OFF AT +500;UNDO", "still still")]
    [InlineData("FX ADD op_1 fx.invert", "PANIC FX-OFF;UNDO", "still still")]
    [InlineData("FX ADD op_1 fx.invert", "PANIC FX-OFF;FX BYPASS ALL OFF", "still still")]
    [InlineData("FX ADD op_1 fx.invert", "PANIC FX-OFF;PANIC CLEAR;FX ADD op_2 fx.invert;PANIC FX-OFF", "dark dark")]
    [InlineData("", "FX ADD op_2 fx.invert;REMOVE op_1;PANIC FX-OFF ON op_1", "still lit")]
    [InlineData("", "PROJECT NEW Other;PANIC", "dark dark")]
    [InlineData("PANIC SET ALL NEXT;PANIC", "PANIC", "dark dark")]
    [InlineData("PANIC SET ALL NEXT", "PANIC;PANIC", "dark dark")]
    [InlineData("", "REMOVE op_1;PANIC NEXT ON 1", "dark lit")]
    [InlineData("", "MOVE op_2 0;PANIC NEXT", "dark dark")]
    [InlineData("", "PANIC NEXT;PANIC CLEAR;PANIC NEXT ON 1", "dark dark")]
    [InlineData("PANIC SET ALL FREEZE", "PANIC;PANIC CLEAR;PANIC BLACK", "dark dark")]
    [InlineData("MASTER 0", "MASTER 100;PANIC ON op_2", "dark dark")]
    [InlineData("BLACKOUT ON", "BLACKOUT OFF;PANIC FX-OFF", "dark dark")]
    [InlineData("", "PANIC FREEZE ON op_1;PLAYLIST GO pl_a pl_a2", "still lit")]
    [InlineData("", "FREEZE ON;FREEZE OFF", "still still")]
    [InlineData("SHOW ARM", "SHOW DISARM;PANIC SET ALL BLACK;PANIC", "dark dark")]
    public async Task ABurstEndsAsStrictOrderEndsItAndTheRoomIsSafeMeanwhile(string found, string burst, string meanwhile)
    {
        var lines = burst.Split(';');
        await using var slow = await TwoAsync();
        await using var strict = await TwoAsync();
        foreach (var line in found.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            await slow.Ok(line);
            await strict.Ok(line);
        }
        await Pass(20_000, slow, strict);
        await using var node = await Node.StartAsync(slow.Engine);
        await using var twin = await Node.StartAsync(strict.Engine);
        await SameAsync(strict, slow);

        var before = Whole(slow.Engine);
        await node.BehindAsync(lines);
        var expected = await twin.InOrderAsync([Slow]);
        await Pass(1, slow, strict);
        await Pass(MakeSafe.TurnWaitMs, slow, strict);
        await Pass(9_000, slow, strict);
        Assert.Equal(meanwhile, Shows(slow.Engine, "op_1") + " " + Shows(slow.Engine, "op_2"));
        Assert.Equal(before.Split('\n')[0], Whole(slow.Engine).Split('\n')[0]);

        var answers = await node.AnswersAsync(lines.Length);
        expected.AddRange(await twin.InOrderAsync(lines));
        output.WriteLine(string.Join('\n', answers));
        Assert.Equal(Answered(string.Join('\n', expected)), Answered(string.Join('\n', answers)));
        await SameAsync(strict, slow);
        await Pass(1, slow, strict);
        await Pass(20_000, slow, strict);
        await Pass(20_000, slow, strict);
        await SameAsync(strict, slow);
        foreach (var o in strict.Engine.Store.Project.Outputs)
        {
            Assert.Equal(Shows(strict.Engine, o.Id), Shows(slow.Engine, slow.Engine.Store.Project.Outputs[strict.Engine.Store.Project.Outputs.IndexOf(o)].Id));
            Assert.Equal(strict.Engine.AirGain(o.Id, strict.Now), slow.Engine.AirGain(slow.Engine.Store.Project.Outputs[strict.Engine.Store.Project.Outputs.IndexOf(o)].Id, slow.Now));
        }
        Assert.Equal(strict.Engine.AirAudioGain(strict.Now), slow.Engine.AirAudioGain(slow.Now));
        AssertAllLetGo(slow.Engine);
    }

    /// <summary>Nothing is held any more, and every hold the journal still has the start of has its end there too (it keeps the last rows
    /// only, so an end may have outlived its start).</summary>
    private static void AssertAllLetGo(EngineCore engine)
    {
        Assert.IsNotType<HeldLevels>(engine.AirLevelsNow);
        var rows = engine.Journal.Recent(500).Where(r => r.Kind == "hold").Select(r => r.Text).ToList();
        Assert.InRange(rows.Count(r => r.StartsWith("held ", StringComparison.Ordinal)), 0, rows.Count(r => r.StartsWith("let go ", StringComparison.Ordinal)));
    }

    /// <summary>A burst with nothing slow in it is through before a hold could be laid: a blackout and its way back never blink.</summary>
    [Fact]
    public async Task ABurstWithNothingSlowBeforeItLaysNoHold()
    {
        await using var rig = await TwoAsync();
        await using var node = await Node.StartAsync(rig.Engine);
        string[] lines = ["BLACKOUT ON", .. Enumerable.Repeat("PLAYLIST LIST", 300), "BLACKOUT OFF"];
        Assert.All(await node.BurstAsync(lines), a => Assert.StartsWith("OK", a, StringComparison.Ordinal));
        await Pass(1, rig);
        await Pass(1_000, rig);
        Assert.Equal("lit lit", Shows(rig.Engine, "op_1") + " " + Shows(rig.Engine, "op_2"));
        Assert.DoesNotContain(rig.Engine.Journal.Recent(500), r => r.Kind == "hold");
    }

    private static readonly string[] Vocabulary =
    [
        "PANIC", "PANIC", "PANIC", "PANIC BLACK", "PANIC HARD", "PANIC FREEZE", "PANIC FX-OFF", "PANIC ON op_1", "PANIC ON Left", "PANIC BLACK ON Two FADE 800",
        "PANIC NEXT", "PANIC RUN ON op_1", "PANIC REWIND", "PANIC SAFE", "PANIC FADE 0", "PANIC AT +300", "PANIC NEXT ON 1", "PANIC CLEAR", "PANIC CLEAR", "PANIC CLEAR ON op_1",
        "PANIC CLEAR FADE 0", "PANIC SET ALL FREEZE", "PANIC SET op_1 FX-OFF", "PANIC SET ALL BLACK", "PANIC SET ALL SAFE SAFE color:#FF0000", "PANIC SET ALL NEXT",
        "BLACKOUT ON", "BLACKOUT OFF", "BLACKOUT OFF", "BLACKOUT TOGGLE", "MASTER 0", "MASTER 100", "MASTER 100 FADE 500", "MASTER 0 FADE 500", "MASTER 40",
        "FREEZE ON", "FREEZE OFF", "FREEZE OFF", "FREEZE TOGGLE", "SET op_1 name Left", "SET op_1 name One", "SET op_2 name Left", "SET op_2 name Two",
        "ADD output {\"id\":\"op_9\",\"name\":\"Nine\"}", "REMOVE op_9", "PANIC ON Nine", "PANIC ON nobody", "MOVE op_2 0", "UNDO", "UNDO", "REDO",
        "FX ADD op_1 fx.invert", "FX BYPASS ALL ON", "FX BYPASS ALL OFF", "OUTPUT ENABLE op_1 OFF", "OUTPUT ENABLE op_1 ON", "PLAYLIST GO pl_a", "PLAYLIST GO pl_b pl_b2",
        "VIDEO PAUSE ON pl_a", "PLAYLIST LIST", "BLIND ON", "BLIND COMMIT", "SHOW ARM", "SHOW DISARM",
    ];

    /// <summary>Bursts drawn from a fixed seed, each sent three ways: behind a slow line, in one write with nothing slow, and one line at a
    /// time. After every burst the three nodes are the same, and while the first waits no output shows more than any of its make-safe lines
    /// would leave it.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task GeneratedBurstsEndAsStrictOrderEndsThemWithAndWithoutASlowLine(int seed)
    {
        var random = new Pcg32((ulong)seed);
        await using var slow = await TwoAsync();
        await using var quick = await TwoAsync();
        await using var strict = await TwoAsync();
        await using var a = await Node.StartAsync(slow.Engine);
        await using var b = await Node.StartAsync(quick.Engine);
        await using var c = await Node.StartAsync(strict.Engine);
        var held = 0;
        for (var burst = 0; burst < 40; burst++)
        {
            var lines = Enumerable.Range(0, 1 + random.NextInt(9)).Select(_ => Vocabulary[random.NextInt(Vocabulary.Length)]).ToArray();
            output.WriteLine($"{burst}: {string.Join("; ", lines)}");
            await a.BehindAsync(lines);
            Assert.Equal(await b.InOrderAsync([Slow]), await c.InOrderAsync([Slow]));
            var wait = MakeSafe.TurnWaitMs + random.NextInt(250);
            await Pass(1, slow, quick, strict);
            await Pass(wait, slow, quick, strict);
            await Pass(9_000, slow, quick, strict);
            foreach (var line in lines.Where(l => WireGrammar.TryParse(l, out var parsed, out _) && MakeSafe.Holds(parsed)).Take(MakeSafe.MostHeld))
            {
                held++;
                AssertAtLeast(slow.Engine, line);
            }

            var answers = await a.AnswersAsync(lines.Length);
            var expected = await c.InOrderAsync(lines);
            AssertSameAnswers(lines, expected, [.. answers.Skip(1)]);
            AssertSameAnswers(lines, expected, await b.BurstAsync(lines));
            await SameAsync(strict, slow);
            await SameAsync(strict, quick);
            Assert.DoesNotContain(quick.Engine.Journal.Recent(200), r => r.Kind == "hold");
            await Pass(1, slow, quick, strict);
            await Pass(1 + random.NextInt(12_000), slow, quick, strict);
        }
        await Pass(20_000, slow, quick, strict);
        await Pass(20_000, slow, quick, strict);
        await SameAsync(strict, slow);
        await SameAsync(strict, quick);
        foreach (var o in strict.Engine.Store.Project.Outputs)
            Assert.Equal((Shows(strict.Engine, o.Id), strict.Engine.AirGain(o.Id, strict.Now)), (Shows(slow.Engine, o.Id), slow.Engine.AirGain(o.Id, slow.Now)));
        AssertAllLetGo(slow.Engine);
        Assert.DoesNotContain(quick.Engine.Journal.Recent(500), r => r.Kind == "hold");
        Assert.InRange(held, 40, int.MaxValue);
    }

    private static void AssertSameAnswers(string[] lines, IReadOnlyList<string> expected, IReadOnlyList<string> answers)
    {
        Assert.Equal(lines.Length, expected.Count);
        Assert.Equal(lines.Length, answers.Count);
        for (var i = 0; i < lines.Length; i++)
            Assert.True(Answered(expected[i]) == Answered(answers[i]), $"{lines[i]} answered\n{answers[i]}\nand in strict order\n{expected[i]}");
    }

    private static PanicOutcome Outcome(string[] words, Project project, string id) =>
        words.Length > 1 && PanicMath.TryParse(words[1], out var named) ? named
        : project.Show.Panic.FirstOrDefault(p => p.OutputId == id)?.Outcome ?? project.Show.Rules.DefaultOutcome;

    /// <summary>The outputs a waiting line names (all of them when it names none, or one the node does not know) are dark, or still where the
    /// line leaves a picture.</summary>
    private static void AssertAtLeast(EngineCore engine, string line)
    {
        var words = line.Split(' ');
        var named = words is ["PANIC", .., _, "FADE", _] or ["PANIC", .., "ON", _] ? words[Array.IndexOf(words, "ON") + 1] : null;
        var project = engine.Store.Project;
        var one = named is null ? null : project.Outputs.FirstOrDefault(o => o.Id == named || o.Name == named)
            ?? (int.TryParse(named, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? project.Outputs.ElementAtOrDefault(n - 1) : null);
        foreach (var o in one is null ? project.Outputs : [one])
        {
            var shows = Shows(engine, o.Id);
            if (words[0] == "PANIC" && engine.Air.Panic?.Outputs.FirstOrDefault(x => x.OutputId == o.Id) is { } already && already.Outcome == Outcome(words, project, o.Id))
                continue;   // at that outcome already: the line has nothing to ask of it
            var picture = words[0] == "FREEZE" || (words[0] == "PANIC" && words.Length > 1 && words[1] is "FREEZE" or "FX-OFF");
            var planned = words[0] == "PANIC" && (words.Length == 1 || words[1] is "ON" or "FADE" or "AT")
                && project.Show.Panic.FirstOrDefault(p => p.OutputId == o.Id)?.Outcome is PanicOutcome.Freeze or PanicOutcome.FxOff;
            // A toggle asks for what it would change: one that would light the room asks for nothing.
            var lights = line is "BLACKOUT TOGGLE" && engine.Air.Blackout || line is "FREEZE TOGGLE" && engine.Air.Frozen;
            Assert.True(shows == "dark" || (picture || planned) && shows == "still" || lights, $"{o.Id} is {shows} while {line} waits");
        }
    }

    /// <summary>A member of a sync group hears a leader's line as it runs, never while it waits, and ends as strict order ends it.</summary>
    [Theory]
    [InlineData("PANIC", "PANIC CLEAR", "PANIC CLEAR;PANIC")]
    [InlineData("BLACKOUT ON", "BLACKOUT OFF", "BLACKOUT OFF;BLACKOUT ON")]
    [InlineData("MASTER 0", "MASTER 100", "MASTER 100;MASTER 0")]
    public async Task AMemberIsNotHeldAndIsDarkAfterItsLeadersTurn(string dark, string there, string script)
    {
        var clock = new ManualClock(1_000 * SyncRig.Second);
        await using var leader = await SyncRig.StartAsync("FOH", SyncRig.LeaderId, clock);
        await using var member = await SyncRig.StartAsync("Stage", SyncRig.FollowerId, clock);
        await SyncRig.OpenShowAsync(leader);
        await SyncRig.OpenShowAsync(member);
        await SyncRig.GroupAsync(leader, member);
        await leader.OkAsync(dark);
        Assert.True(await Eventually.TrueAsync(() =>
        {
            clock.Advance(SyncRig.Second);
            return Shows(member.Engine, "op_1") == "dark";
        }), "the member never went dark");
        await member.OkAsync(there);
        clock.Advance(20 * SyncRig.Second);
        Assert.Equal(("dark", "lit"), (Shows(leader.Engine, "op_1"), Shows(member.Engine, "op_1")));
        var air = member.Engine.Air;
        await using var node = await Node.StartAsync(leader.Engine);
        await node.BehindAsync(script.Split(';'));
        for (var i = 0; i < 3; i++)
        {
            clock.Advance(SyncRig.Second);
            var now = leader.Engine.LeaderNowNs;
            Assert.True(await Eventually.TrueAsync(() => leader.Engine.ShowTickedNs >= now), "the lane did not tick");
        }
        Assert.Same(air, member.Engine.Air);
        Assert.Equal("lit", Shows(member.Engine, "op_1"));
        output.WriteLine(string.Join('\n', await node.AnswersAsync(script.Split(';').Length)));
        Assert.True(await Eventually.TrueAsync(() =>
        {
            clock.Advance(SyncRig.Second);
            return Shows(member.Engine, "op_1") == "dark";
        }), "the member stayed lit");
        Assert.Equal("dark", Shows(leader.Engine, "op_1"));
    }

    /// <summary>What fires a PANIC at second hand has its turn like any line and once: a press of a bound pad and an approved proposal, before
    /// and after a PANIC.</summary>
    [Theory]
    [InlineData("PANIC;APPROVE ap", PanicOutcome.Hard)]
    [InlineData("APPROVE ap;PANIC", PanicOutcome.Hard)]
    [InlineData("PANIC;CONTROL INJECT MIDI NOTE 1 100 127", PanicOutcome.Hard)]
    [InlineData("CONTROL INJECT MIDI NOTE 1 100 127;PLAYLIST LIST", PanicOutcome.Black)]
    public async Task APanicAtSecondHandIsOnePressInItsTurn(string burst, PanicOutcome ends)
    {
        var clock = new ManualClock(5_000_000_000);
        var rig = new OpsRig(clock: clock);
        try
        {
            await rig.Ok("BIND ADD MIDI NOTE 1 100 TO PANIC");
            Assert.True(WireGrammar.TryParse("PANIC", out var line, out _));
            var id = rig.Assistant.Queue.Add(new ProposalDraft("PANIC", VerbCatalog.Match(line)!.Value.Spec, "asked", "the assistant", "c1", "c1/1", 0)).Id;
            var lines = burst.Replace("APPROVE ap", "APPROVE " + id, StringComparison.Ordinal).Split(';');
            await using var node = await Node.StartAsync(rig.Engine);
            await node.BehindAsync(lines);
            for (var i = 0; i < 3; i++)
            {
                clock.AdvanceMs(1_000);
                var now = rig.Engine.LeaderNowNs;
                Assert.True(await OpsRig.Eventually(() => rig.Engine.ShowTickedNs >= now), "the lane did not tick");
            }
            Assert.Null(rig.Engine.Air.Panic);
            // At second hand it holds nothing: only a PANIC on the connection itself does.
            Assert.Equal(lines.Contains("PANIC") ? "dark" : "lit", Shows(rig.Engine, "op_1"));
            output.WriteLine(string.Join('\n', await node.AnswersAsync(lines.Length)));
            Assert.True(await OpsRig.Eventually(() => rig.Engine.Air.Panic?.Outputs.All(o => o.Outcome == ends) == true), rig.Engine.Air.Panic?.Outcome.ToString() ?? "no panic");
        }
        finally
        {
            await rig.DisposeAsync();
            rig.DeleteFolder();
        }
    }

    /// <summary>A peer that is not paired holds nothing, however much it sends.</summary>
    [Fact]
    public async Task APeerThatIsNotPairedHoldsNothing()
    {
        await using var rig = await TwoAsync();
        var settings = rig.Engine.Services.Settings with { Bind = "127.0.0.1", TrustLoopback = false, Token = "token-of-the-node" };
        await using var wire = new WireServer(settings, rig.Engine, rig.Engine.Services.Wall, new WireServerOptions { Port = 0 });
        wire.Start();
        await using var c = await LineClient.ConnectAsync(wire.Port);
        await c.SendAsync(string.Join('\n', Enumerable.Repeat("PANIC", 2_000)));
        await Pass(1, rig);
        await Pass(1_000, rig);
        Assert.Null(rig.Engine.AirLevelsNow);
        Assert.Null(rig.Engine.Air.Panic);
    }

    /// <summary>A hot backup mirrors its primary: a line it would refuse holds nothing there, and one it takes does.</summary>
    [Fact]
    public async Task OnAHotBackupOnlyALineItWouldRunHoldsTheAir()
    {
        var clock = new ManualClock(1_000 * SyncRig.Second);
        var time = new ManualTime();
        await using var primary = await BackupRig.StartAsync("FOH-A", BackupRig.PrimaryId, clock, time);
        await using var backup = await BackupRig.StartAsync("FOH-B", BackupRig.BackupId, clock, time);
        await SyncRig.OpenShowAsync(primary);
        await primary.OkAsync("SYNC LEAD show");
        await BackupRig.MeetAsync(primary, backup);
        await BackupRig.BackUpAsync(primary, backup);
        var held = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var text in new[] { "MASTER 0", "FREEZE ON", "PANIC FADE 0" })
        {
            Assert.True(WireGrammar.TryParse(text, out var line, out _));
            using var ticket = new HeldLine(line, SessionInfo.Desk("test"));
            backup.Engine.Hear(ticket);
            foreach (var ms in new[] { 1, MakeSafe.TurnWaitMs + 1, 1 })
                await TickAsync(backup.Engine, clock, ms);
            held[text] = Shows(backup.Engine, "op_1") != "lit";
            ticket.Dispose();
            foreach (var ms in new[] { 1, 1, 2_000, 1 })
                await TickAsync(backup.Engine, clock, ms);
        }
        Assert.Equal(new Dictionary<string, bool> { ["MASTER 0"] = false, ["FREEZE ON"] = false, ["PANIC FADE 0"] = true }, held);
        Assert.False((await backup.RunAsync("MASTER 0")).Ok);
        Assert.False((await backup.RunAsync("FREEZE ON")).Ok);
    }

    private static async Task TickAsync(EngineCore engine, ManualClock clock, double ms)
    {
        clock.AdvanceMs(ms);
        var now = engine.LeaderNowNs;
        Assert.True(await Eventually.TrueAsync(() => engine.ShowTickedNs >= now), "the lane did not tick");
    }

    /// <summary>Both of the node's own doors, as the host opens them, tell the engine itself of what they hear: an endpoint between that
    /// does not hand it on would hold nothing and say nothing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHostsOwnDoorsTellTheEngine(bool web)
    {
        await using var rig = await HostRig.StartAsync();
        var gate = new Gate();
        gate.Close();
        rig.Engine.RowHeldForTests = (line, _) => line.Raw.Contains(Slow, StringComparison.Ordinal) ? gate.WaitAsync() : Task.CompletedTask;
        try
        {
            if (web)
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(new Uri(string.Create(CultureInfo.InvariantCulture, $"ws://127.0.0.1:{rig.Network.HttpPort}/ws")), CancellationToken.None);
                foreach (var message in new[] { "{\"cmd\":\"" + Slow + "\",\"id\":\"s\"}", "{\"cmd\":\"PANIC FADE 0\",\"id\":\"p\"}" })
                    await ws.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, CancellationToken.None);
                await DarkThenDoneAsync(rig.Engine, gate);
            }
            else
            {
                await using var c = await rig.WireAsync();
                await c.SendAsync(Slow + "\nPANIC FADE 0");
                await DarkThenDoneAsync(rig.Engine, gate);
            }
        }
        finally
        {
            gate.Open();
        }
    }

    private static async Task DarkThenDoneAsync(EngineCore engine, Gate gate)
    {
        var output = engine.Store.Project.Outputs[0].Id;
        Assert.True(await Eventually.TrueAsync(() => Shows(engine, output) == "dark"), "the PANIC that waits held nothing");
        Assert.Null(engine.Air.Panic);
        gate.Open();
        Assert.True(await Eventually.TrueAsync(() => engine.Air.Panic is not null), "the PANIC had no turn");
    }
}
