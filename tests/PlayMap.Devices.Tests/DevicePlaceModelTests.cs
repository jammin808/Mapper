using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Devices.Commands;
using PlayMap.Devices.Drivers;
using PlayMap.Devices.Manager;
using PlayMap.Devices.Model;

namespace PlayMap.Devices.Tests;

/// <summary>Random places at one device's doors, held against a model: places taken, asked for their turn and left in any order, also long after they
/// were sent away, while the device is renamed, set to another projector and back, taken out and put back. Every step is the test's own and ends before the
/// next, so a seed is always the same run.</summary>
public sealed class DevicePlaceModelTests
{
    private const string Id = "dv00000001";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly string[] Hosts = ["10.0.0.1", "10.0.0.2"];

    [Fact]
    public async Task OneAtATimeIsLetInInOrderWheneverThePlacesAreLeft()
    {
        for (var seed = 1UL; seed <= 400; seed++)
        {
            await using var run = new Run(seed);
            try
            {
                await run.PlayAsync();
            }
            catch (Exception ex) when (ex is TimeoutException or Xunit.Sdk.XunitException)
            {
                Assert.Fail($"seed {seed}: {ex.Message}\n{string.Join('\n', run.Steps)}");
            }
        }
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly FakeFactory _drivers = new(_ => new FakeDriver());
        private readonly DeviceManager _manager;

        /// <summary>The places nobody has left yet, in the order they were taken.</summary>
        private readonly List<Held> _held = [];

        private Pcg32 _random;
        private ProjectorLink? _link;
        private int _taken;

        public Run(ulong seed)
        {
            _random = new Pcg32(seed);
            _manager = new DeviceManager(_drivers, new ManualClock(), DeviceLog.None);
            Set(Link(Hosts[0], 0));
        }

        public List<string> Steps { get; } = [];

        public async Task PlayAsync()
        {
            for (var step = 0; step < 40; step++)
            {
                await StepAsync(step);
                Assert.Equal(_link is not null, _manager.State(Id) is not null);
                Assert.Equal(_link, _manager.Driver(Id)?.Link);
            }
            // Nobody waits for ever: as the ones let in leave, each of the others is let in or sent away.
            while (_held.Count > 0)
            {
                await AskAsync();
                Assert.NotEqual(0, _held.RemoveAll(static h =>
                {
                    if (h.In is not null)
                        h.Place.Dispose();
                    return h.In is not null;
                }));
            }
            Assert.Equal(_link, _manager.Driver(Id)?.Link);
            await _manager.DisposeAsync().AsTask().WaitAsync(Limit, CancellationToken.None);
            Assert.All(_drivers.Drivers, static d => Assert.Equal(1, d.Closes));
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var held in _held)
                held.Place.Dispose();
            await _manager.DisposeAsync();
        }

        private async Task StepAsync(int step)
        {
            switch (_random.NextInt(10))
            {
                case 0 or 1 or 2:
                    var follows = _random.NextInt(2) == 0;
                    Steps.Add($"{++_taken} stands{(follows ? ", follows" : "")}");
                    _held.Add(new Held(_manager.Stand(Id, follows), _taken, follows ? "" : _link?.Host ?? "nowhere"));
                    break;
                case 3 or 4 or 5 when _held.Count > 0:
                    var left = _held[_random.NextInt(_held.Count)];
                    Steps.Add(left.Number + " leaves");
                    _held.Remove(left);
                    left.Place.Dispose();
                    break;
                case 6:
                    Set(null);
                    break;
                case 7:
                    Set(Link(Hosts[_random.NextInt(2)], step));
                    break;
                default:
                    await AskAsync();
                    break;
            }
        }

        private static ProjectorLink Link(string host, int name) => TestSupport.Link(ProjectorProtocol.PjLink, 1) with { Id = Id, Host = host, Name = "Box " + name };

        private void Set(ProjectorLink? link)
        {
            Steps.Add(link is null ? "taken out" : $"{link.Name} at {link.Host}");
            _link = link;
            _manager.SetLinks(link is null ? [] : [link]);
        }

        /// <summary>Asks everyone in their order whether it is their turn. One is let in only to the projector the device is now, behind nobody who still
        /// waits, and while nobody else is at that projector.</summary>
        private async Task AskAsync()
        {
            Steps.Add("asked");
            var waits = 0;
            foreach (var held in _held.Where(static h => h.In is null))
            {
                // A turn that has come is said at once; one that has not ends with the token.
                var turn = held.Place.EnterAsync(new CancellationToken(true));
                Assert.True(turn.IsCompleted);
                if (turn.IsCanceled)
                {
                    waits++;
                    continue;
                }
                var host = "";
                if (await turn)
                {
                    await held.Place.RunAsync((d, _) =>
                    {
                        host = d.Link.Host;
                        return Task.FromResult(CommandResult.Observed("host", "read"));
                    }, CancellationToken.None).WaitAsync(Limit, CancellationToken.None);
                    Steps.Add($"{held.Number} is in at {host}");
                    Assert.Equal(_link?.Host, host);
                    Assert.True(held.GivenFor.Length == 0 || held.GivenFor == host, $"{held.Number} was given for {held.GivenFor}");
                    Assert.Equal(0, waits);
                    Assert.DoesNotContain(_held, h => h.In == host);
                    Assert.False(held.GivenFor.Length == 0 && _held.Exists(static h => h.In is { Length: > 0 } && h.GivenFor.Length == 0), "two that follow the device are in");
                }
                else
                {
                    Steps.Add($"{held.Number} is sent away: {held.Place.Refusal}");
                    Assert.NotEmpty(held.Place.Refusal);
                }
                held.In = host;
            }
        }
    }

    /// <param name="GivenFor">The host of the projector it was taken for; empty when it follows the device.</param>
    private sealed record Held(DevicePlace Place, int Number, string GivenFor)
    {
        /// <summary>Null until it is told; then the host it was let in to, or empty when it was sent away.</summary>
        public string? In { get; set; }
    }
}
