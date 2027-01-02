using System.Collections.Concurrent;
using System.Globalization;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Devices.Commands;
using PlayMap.Devices.Drivers;
using PlayMap.Devices.Model;
using PlayMap.Engine.Devices;

namespace PlayMap.Engine.Tests.Show;

/// <summary>Random shows over two projectors, held against a model: PANICs and their clears, now and for an instant, hands' commands, polls that fall
/// due, and edits of the devices' names, poll intervals and hosts, their removal and UNDO, while the projectors answer at once, late or not until
/// they are told to. Whatever the order: one command at a time is under way at a projector, the last command given to a device that was not
/// made another projector since is how it stands, every command is answered once, every line has one row, if a late one, and the node has every device
/// of the show. What is done is the seed's; how the threads run is not.</summary>
public sealed class ProjectorOrderTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    /// <summary>How many shows are run; PLAYMAP_ORDER_ROUNDS asks for more.</summary>
    private static int Rounds => int.TryParse(Environment.GetEnvironmentVariable("PLAYMAP_ORDER_ROUNDS"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 40;

    [Fact]
    public async Task TheLastCommandGivenStands()
    {
        for (var seed = 1; seed <= Rounds; seed++)
        {
            var show = new Show((ulong)seed);
            try
            {
                await show.RunAsync().WaitAsync(Limit);
            }
            catch (Exception ex) when (ex is TimeoutException or Xunit.Sdk.XunitException)
            {
                Assert.Fail($"seed {seed}: {ex.Message}\n{string.Join('\n', show.Steps)}\n-- journal\n{show.Journal}");
            }
            finally
            {
                await show.DisposeAsync();
            }
        }
    }

    /// <summary>The projectors, by their addresses: how each stands and how many commands it has under way.</summary>
    private sealed class Room(ulong seed) : IProjectorDriverFactory
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, (bool? Closed, int UnderWay)> _at = new(StringComparer.Ordinal);
        private readonly ConcurrentQueue<string> _overlaps = new();
        private Pcg32 _random = new(seed, 7);
        private TaskCompletionSource _answers = Done();

        public IReadOnlyCollection<string> Overlaps => _overlaps;

        public bool? Closed(string host)
        {
            lock (_gate)
                return _at.GetValueOrDefault(host).Closed;
        }

        /// <summary>From here on no projector answers, or all do.</summary>
        public void Answer(bool answers)
        {
            TaskCompletionSource before;
            lock (_gate)
            {
                before = _answers;
                if (answers == before.Task.IsCompleted)
                    return;
                _answers = answers ? Done() : new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            before.TrySetResult();
        }

        public IProjectorDriver Create(ProjectorLink link) => new Driver(link, this);

        /// <summary>The row of a projector's line is written at once or some milliseconds late.</summary>
        public Task HoldRow(WireLine line)
        {
            if (line.Verb != "DEVICE")
                return Task.CompletedTask;
            int late;
            lock (_gate)
                late = _random.NextInt(6);
            return late > 2 ? Task.Delay(late) : Task.CompletedTask;
        }

        private static TaskCompletionSource Done()
        {
            var done = new TaskCompletionSource();
            done.SetResult();
            return done;
        }

        private async Task CarryOutAsync(string host, bool? closed, CancellationToken ct)
        {
            Task answers;
            int late;
            lock (_gate)
            {
                var (now, underWay) = _at.GetValueOrDefault(host);
                if (underWay > 0)
                    _overlaps.Enqueue(host);
                _at[host] = (now, underWay + 1);
                (answers, late) = (_answers.Task, _random.NextInt(4));
            }
            try
            {
                await answers.WaitAsync(ct);
                if (late > 1)
                    await Task.Delay(late - 1, ct);
            }
            finally
            {
                lock (_gate)
                    _at[host] = (closed ?? _at[host].Closed, _at[host].UnderWay - 1);
            }
        }

        private sealed class Driver(ProjectorLink link, Room room) : ProjectorDriverBase(link, new InMemoryCredentialStore(), DeviceLog.None, DriverTimings.Fast)
        {
            public override ProjectorProtocol Protocol => ProjectorProtocol.PjLink;

            public override DriverProvenance Provenance => DriverProvenance.VendorDocument;

            public override ProjectorCapabilities Capabilities => ProjectorCapabilities.Shutter | ProjectorCapabilities.Status;

            protected override Task<CommandResult> ConnectCoreAsync(CancellationToken ct) => Task.FromResult(CommandResult.Observed("connect", "ok"));

            protected override Task<CommandResult> RawCoreAsync(string line, CancellationToken ct) => NotPublished("raw lines");

            protected override async Task<CommandResult> ShutterCoreAsync(bool closed, CancellationToken ct)
            {
                await room.CarryOutAsync(Link.Host, closed, ct);
                return CommandResult.Observed("shutter", closed ? "closed" : "open");
            }

            protected override async Task<DriverReading> StatusCoreAsync(CancellationToken ct)
            {
                await room.CarryOutAsync(Link.Host, null, ct);
                return new DriverReading(CommandResult.Observed("status", "on"), Blank());
            }

            public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>One random show and the model of it. op_1 shows dv_1; op_2 shows dv_1 and dv_2.</summary>
    private sealed class Show : IAsyncDisposable
    {
        private static readonly string[] Devices = ["dv_1", "dv_2"];

        private readonly Room _room;
        private readonly ManualClock _clock = new(5_000_000_000);
        private readonly DeviceService _service;
        private readonly IAsyncDisposable _attached;
        private readonly ShowRig _rig;
        private readonly List<(string Line, Task<CommandReply> Reply)> _hands = [];
        private readonly Dictionary<string, int> _lines = new(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> _last = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _hosts = new(StringComparer.Ordinal);

        // The model of the panic: who is in it and from when, whom each key's line is for, what went, and what waits for its instant.
        private readonly Dictionary<string, long> _panic = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _for = new(StringComparer.Ordinal);
        private readonly HashSet<string> _went = new(StringComparer.Ordinal);
        private readonly List<(long At, string Key, HashSet<string> For)> _due = [];
        private Pcg32 _random;
        private bool _isOver;

        public Show(ulong seed)
        {
            _random = new Pcg32(seed);
            _room = new Room(seed);
            _service = new DeviceService(new InMemoryCredentialStore(), _clock, new DeviceServiceOptions { PjLinkUdpPort = -1, Drivers = _room });
            var project = ShowRig.OneScreen().WithStage(s => s with
            {
                Devices =
                [
                    new DeviceLink("dv_1", "Box", "pjlink", "10.0.1.1", 1, "", "pj_1", "op_1", 0, false),
                    new DeviceLink("dv_2", "Other", "pjlink", "10.0.2.1", 1, "", "", "op_2", 0, false),
                ],
            });
            project = project with { Outputs = [project.Outputs[0], project.Outputs[0] with { Id = "op_2", Name = "Two", ProjectorId = "pj_1" }] };
            _rig = new ShowRig(project, s => s with { Devices = _service });
            _rig.Engine.RowHeldForTests = (line, _) => _room.HoldRow(line);
            _attached = _service.Attach(_rig.Engine);
            NoteHosts();
        }

        public List<string> Steps { get; } = [];

        public string Journal => string.Join('\n', _rig.Engine.Journal.Recent(200).Select(r => $"{r.Kind} {r.Who} {r.Line} · {r.Text}"));

        private long Now => _rig.Now;

        public async Task RunAsync()
        {
            for (var steps = 15 + _random.NextInt(15); steps > 0; steps--)
                await StepAsync();
            if (_random.NextInt(4) == 0)
            {
                // The node stops with whatever waits, is under way or is scheduled.
                Steps.Add("stop");
                await EndAsync();
                await AnsweredAsync();
                return;
            }
            _room.Answer(true);
            await AdvanceAsync(1000);
            await AnsweredAsync();
            foreach (var device in Devices)
                Assert.Equal(_hosts[device], _service.Manager.Driver(device)?.Link.Host ?? "");
            foreach (var (device, closed) in _last)
                Assert.True(_room.Closed(_hosts[device]) == closed, $"{device} stands {(closed ? "open" : "closed")}, and the last command given closed it: {closed}");
        }

        private async Task StepAsync()
        {
            var device = Devices[_random.NextInt(2)];
            var output = _random.NextInt(3) switch { 0 => " ON op_1", 1 => " ON op_2", _ => "" };
            switch (_random.NextInt(15))
            {
                case 0 or 1 or 2:
                    await PanicAsync(output, _random.NextInt(3) == 0 ? 50 : 0);
                    break;
                case 3 or 4 or 5:
                    await ClearAsync(output);
                    break;
                case 6 or 7 or 8:
                    Hand(device, _random.NextInt(2) == 0);
                    break;
                case 9:
                    Steps.Add("polls fall due");
                    await AdvanceAsync(60_000);
                    break;
                case 10:
                    await EditAsync(_random.NextInt(5) switch
                    {
                        0 => "UNDO",
                        1 => $"SET {device} pollIntervalMs {(1000 + _random.NextInt(5) * 1000).ToString(CultureInfo.InvariantCulture)}",
                        2 => $"SET {device} host \"10.0.{device[^1]}.{(1 + _random.NextInt(2)).ToString(CultureInfo.InvariantCulture)}\"",
                        3 => "DEVICE REMOVE " + device,
                        _ => $"SET {device} name \"Box {Steps.Count.ToString(CultureInfo.InvariantCulture)}\"",
                    });
                    break;
                case 11:
                    var answers = _random.NextInt(2) == 0;
                    Steps.Add(answers ? "the projectors answer" : "no projector answers");
                    _room.Answer(answers);
                    break;
                case 12:
                    await AdvanceAsync(30);
                    break;
                case 13:
                    // Out of the show and back while whoever waited is still told of it.
                    await EditAsync("DEVICE REMOVE " + device);
                    _room.Answer(true);
                    await Task.Delay(_random.NextInt(4));
                    await EditAsync("UNDO");
                    break;
                default:
                    await Task.Delay(_random.NextInt(3));
                    break;
            }
        }

        private async Task EditAsync(string line)
        {
            Steps.Add(line);
            await _rig.Run(line);
            NoteHosts();
        }

        /// <summary>A device that is another projector now, or none, or a projector again, stands as nobody has said.</summary>
        private void NoteHosts()
        {
            foreach (var device in Devices)
            {
                var host = _rig.Engine.Store.Project.FindDevice(device)?.Host ?? "";
                if (_hosts.GetValueOrDefault(device) != host)
                    _last.Remove(device);
                _hosts[device] = host;
            }
        }

        private void Hand(string device, bool closed)
        {
            var line = $"DEVICE SHUTTER {device} {(closed ? "CLOSE" : "OPEN")}";
            Steps.Add(line);
            _hands.Add((line, _rig.Run(line)));
            Given(device, closed);
        }

        private void Given(string device, bool closed)
        {
            if (_hosts[device].Length > 0)
                _last[device] = closed;
        }

        /// <summary>A line of the node's own.</summary>
        private void Line(string device, bool closed)
        {
            var line = $"DEVICE SHUTTER {device} {(closed ? "CLOSE" : "OPEN")}";
            _lines[line] = _lines.GetValueOrDefault(line) + 1;
            Given(device, closed);
        }

        private static string[] Named(string output) => output.Length == 0 ? ["op_1", "op_2"] : [output[^4..]];

        private async Task PanicAsync(string output, int after)
        {
            var line = $"PANIC SHUTTER{output}{(after > 0 ? " AT +" + after.ToString(CultureInfo.InvariantCulture) : "")}";
            Steps.Add(line);
            var fresh = Named(output).Where(o => !_panic.ContainsKey(o)).ToList();
            var isHard = _panic.Values.Any(from => from > Now);
            var at = Now + after * 1_000_000L;
            var reply = await _rig.Run(line);
            Assert.True(reply.Ok == (isHard || fresh.Count > 0), $"{line} → {reply.Payload}");
            if (!reply.Ok)
                return;
            foreach (var o in fresh)
                _panic[o] = isHard ? Now : at;
            if (isHard)
            {
                foreach (var o in _panic.Keys.ToList())
                    _panic[o] = Now;
                Go(long.MaxValue);
                return;
            }
            var asked = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var o in fresh)
            {
                foreach (var key in (o == "op_1" ? ["dv_1"] : Devices).Where(d => _hosts[d].Length > 0))
                {
                    if (!asked.TryGetValue(key, out var who))
                        asked[key] = who = new HashSet<string>(StringComparer.Ordinal);
                    who.Add(o);
                }
            }
            foreach (var (key, who) in asked)
            {
                if (!_for.TryGetValue(key, out var all))
                    _for[key] = all = new HashSet<string>(StringComparer.Ordinal);
                all.UnionWith(who);
                _due.Add((at, key, who));
            }
            Go(Now);
        }

        /// <summary>The lines whose instant has come go.</summary>
        private void Go(long now)
        {
            foreach (var due in _due.Where(d => d.At <= now).ToList())
            {
                _due.Remove(due);
                _went.Add(due.Key);
                Line(due.Key, true);
            }
        }

        private async Task ClearAsync(string output)
        {
            var line = "PANIC CLEAR" + output;
            Steps.Add(line);
            var cleared = Named(output).Where(_panic.ContainsKey).ToList();
            var reply = await _rig.Run(line);
            Assert.True(reply.Ok == cleared.Count > 0, $"{line} → {reply.Payload}");
            foreach (var o in cleared)
                _panic.Remove(o);
            foreach (var (_, _, who) in _due)
                who.ExceptWith(cleared);
            _due.RemoveAll(d => d.For.Count == 0);
            foreach (var (key, who) in _for.ToList())
            {
                who.ExceptWith(cleared);
                if (who.Count > 0)
                    continue;
                _for.Remove(key);
                if (_went.Remove(key))
                    Line(key, false);
            }
        }

        private async Task AdvanceAsync(double ms)
        {
            _clock.AdvanceMs(ms);
            _rig.Advance(ms);
            await _rig.Ticked();
            Go(Now);
        }

        /// <summary>Every command given is answered, once, and has its one row; every line of the node's own has one, as sent, as refused or as given
        /// way; no stage is left open; no two commands were under way at one projector.</summary>
        private async Task AnsweredAsync()
        {
            foreach (var (line, reply) in _hands)
            {
                var answer = await reply.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(answer.Payload is { Length: > 0 }, line + " was not answered");
                Assert.DoesNotContain("faulted", answer.Payload, StringComparison.Ordinal);
            }
            foreach (var line in Devices.SelectMany(d => new[] { $"DEVICE SHUTTER {d} OPEN", $"DEVICE SHUTTER {d} CLOSE" }))
            {
                var (byHand, own) = (_hands.Count(h => h.Line == line), _lines.GetValueOrDefault(line));
                Assert.True(await ShowRig.Eventually(() => Rows(line) == (byHand, own)), $"{line}: {Rows(line)} rows, and {(byHand, own)} given");
            }
            Assert.True(await ShowRig.Eventually(() => Stages().All(s => s is not ("waiting" or "sent"))), "a stage is left open: " + string.Join(", ", Stages()));
            Assert.Empty(_room.Overlaps);

            (int ByHand, int Own) Rows(string line)
            {
                var rows = _rig.Engine.Journal.Recent(200);
                return (rows.Count(r => r.Line == line && r.Who != "PlayMap"),
                    rows.Count(r => (r.Line == line && r.Who == "PlayMap") || (r.Kind == "panic" && r.Text.StartsWith(line + " gave way", StringComparison.Ordinal))));
            }
        }

        private List<string> Stages() => _rig.State().GetProperty("air").GetProperty("panic") is { ValueKind: System.Text.Json.JsonValueKind.Object } panic
            ? [.. panic.GetProperty("devices").EnumerateArray().Select(d => d.GetProperty("stage").GetString()!)] : [];

        private async Task EndAsync()
        {
            if (_isOver)
                return;
            _isOver = true;
            await _attached.DisposeAsync();
            await _service.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            await _rig.DisposeAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await EndAsync();
            _room.Answer(true);
        }
    }
}
