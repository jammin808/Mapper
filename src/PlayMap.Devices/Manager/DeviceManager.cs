using System.Collections.Immutable;
using System.Net;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Devices.Commands;
using PlayMap.Devices.Drivers;
using PlayMap.Devices.Drivers.PjLink;
using PlayMap.Devices.Model;

namespace PlayMap.Devices.Manager;

/// <summary>How the manager paces itself. Liveness follows the Show Bus's shape (stale after a few missed beats,
/// gone after more) scaled to each link's poll interval, never quicker than the Show Bus's own thresholds.</summary>
public sealed record DeviceManagerOptions
{
    /// <summary>How often the loop looks for due polls and re-judges liveness.</summary>
    public int TickMs { get; init; } = 250;

    /// <summary>Silent this many poll intervals = stale (amber).</summary>
    public double StalePolls { get; init; } = 2.5;

    /// <summary>Silent this many poll intervals = gone (red).</summary>
    public double GonePolls { get; init; } = 5;

    /// <summary>The longest wait between polls of a projector that keeps failing.</summary>
    public int MaxBackoffMs { get; init; } = 60_000;

    /// <summary>Lens positions are read on the first answer and then every this many polls (they change only
    /// when someone drives the lens).</summary>
    public int LensEveryPolls { get; init; } = 6;
}

public sealed class DeviceStateChangedEventArgs(DeviceState previous, DeviceState current) : EventArgs
{
    public DeviceState Previous { get; } = previous;

    public DeviceState Current { get; } = current;
}

/// <summary>
/// A place at a projector's door, taken as a command is given (<see cref="DeviceManager.Stand"/>): strictly in that order one after the
/// other is let in, and has the projector to itself until it leaves. The place outlives the driver behind the door: whoever is let in is
/// given the one that is there by then. Whoever took a place leaves it (<see cref="Dispose"/>), let in or not.
/// </summary>
public sealed class DevicePlace : IDisposable
{
    private readonly DeviceManager _manager;
    private TaskCompletionSource<bool> _turn = NewTurn();

    internal DevicePlace(DeviceManager manager, string linkId, DevicePlaceKind kind, long number)
    {
        _manager = manager;
        LinkId = linkId;
        Kind = kind;
        Number = number;
    }

    public string LinkId { get; }

    /// <summary>Why it was not let in, once <see cref="EnterAsync"/> says so.</summary>
    public string Refusal { get; private set; } = "";

    /// <summary>Waits for the turn. True: the projector the device is now is this place's alone until it leaves, and an edit of the device
    /// changes that no more. False: it never will be let in, and <see cref="Refusal"/> says why.</summary>
    public async Task<bool> EnterAsync(CancellationToken ct)
    {
        while (await Volatile.Read(ref _turn).Task.WaitAsync(ct).ConfigureAwait(false))
        {
            // An edit that came between the two has put the place back where it waits.
            if (_manager.Begin(this))
                return true;
        }
        return false;
    }

    internal DevicePlaceKind Kind { get; }

    /// <summary>Which place it is of all that were taken: a place that goes to another door keeps its order there.</summary>
    internal long Number { get; }

    // What follows is the manager's, read and written under its lock.

    /// <summary>The door it waits at or is inside of; null once it was sent away. A place has a door only while that door has the place, and the
    /// device of such a door is the one the manager has.</summary>
    internal DeviceManager.Door? Door { get; set; }

    /// <summary>Where it stands in the door's queue; null once it was let in or sent away.</summary>
    internal LinkedListNode<DevicePlace>? Node { get; set; }

    /// <summary>The link and driver it was let in to.</summary>
    internal DeviceManager.Entry? Entry { get; set; }

    internal bool IsLeft { get; set; }

    /// <summary>Whoever has the place knows that it was let in: until then an edit puts it back.</summary>
    internal bool HasBegun { get; set; }

    /// <summary>A command went to the projector, so its state is read next.</summary>
    internal bool HasCommanded { get; set; }

    internal void LetIn(DeviceManager.Entry entry)
    {
        Entry = entry;
        _turn.TrySetResult(true);
    }

    internal void PutBack()
    {
        Entry = null;
        Volatile.Write(ref _turn, NewTurn());
    }

    internal void SendAway(string why)
    {
        (Door, Node) = (null, null);
        Refusal = why;
        _turn.TrySetResult(false);
    }

    /// <summary>One command once the place is let in, and the projector's answer; a refusal when it never is. What the command throws is
    /// thrown here. A command under way as the manager closes is answered as sent, and left to end by itself.</summary>
    public async Task<CommandResult> RunAsync(Func<IProjectorDriver, CancellationToken, Task<CommandResult>> command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        HasCommanded = true;
        return await AskAsync(command, static why => CommandResult.Refused("command", why),
            static () => CommandResult.Sent("command", "sent, but the node stopped before the projector answered — it may have acted"), ct).ConfigureAwait(false);
    }

    internal async Task<T> AskAsync<T>(Func<IProjectorDriver, CancellationToken, Task<T>> ask, Func<string, T> refused, Func<T> unanswered, CancellationToken ct)
    {
        if (!await EnterAsync(ct).ConfigureAwait(false))
            return refused(Refusal);
        var asked = ask(Entry!.Driver, ct);
        try
        {
            return await asked.WaitAsync(_manager.Closing).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_manager.Closing.IsCancellationRequested)
        {
            // An answer that came just as the manager closed is the answer.
            if (asked.IsCompleted)
                return await asked.ConfigureAwait(false);
            Entry.Unanswered = asked;
            return unanswered();
        }
    }

    public void Dispose() => _manager.Leave(this);

    private static TaskCompletionSource<bool> NewTurn() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

internal enum DevicePlaceKind
{
    /// <summary>A command or a read for the projector the device is as it is given: for no other one.</summary>
    Given,

    /// <summary>A command for the device whatever projector that is when its turn comes. Of these one is under way at a time, whichever
    /// projectors they went to.</summary>
    Follows,

    /// <summary>A status poll of one link: an edit makes it idle.</summary>
    Poll,
}

/// <summary>
/// Every projector link, polled: a staggered schedule (default every 10 s), never more than one command in flight
/// per projector (polls and the engine's commands go through one door, <see cref="DevicePlace"/>, in the order they were given),
/// back-off while a projector does not answer, liveness judged from silence (live → stale → gone, as Show Bus peers are), and an
/// event whenever a projector's facts change. An edit of a link never waits: the door stays, with everyone at it, while it leads to
/// the same projector, and gets the new link's driver; the old driver is closed once nobody uses it. PJLink class 2 notifications
/// fold in as they arrive. Thread-safe; the engine owns one.
/// </summary>
public sealed class DeviceManager : IAsyncDisposable
{
    private const string TakenOut = "not sent: the device was taken out of the show while this waited";
    private const string MovedOn = "not sent: the device was set to another projector while this waited for the one before";
    private const string Stopping = "not sent: the node is stopping";

    private readonly IProjectorDriverFactory _drivers;
    private readonly IMonoClock _clock;
    private readonly IDeviceLog _log;
    private readonly DeviceManagerOptions _options;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Device> _devices = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _allLeft = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The drivers that are being closed.</summary>
    private readonly List<Task> _closings = [];

    private long _placesTaken;
    private int _placesHeld;
    private bool _closed;
    private Task? _loop;
    private PjLinkUdp? _notices;

    public DeviceManager(IProjectorDriverFactory drivers, IMonoClock clock, IDeviceLog log, DeviceManagerOptions? options = null)
    {
        _drivers = drivers;
        _clock = clock;
        _log = log;
        _options = options ?? new DeviceManagerOptions();
        Closing = _stop.Token;
    }

    /// <summary>Cancelled as the manager closes.</summary>
    internal CancellationToken Closing { get; }

    /// <summary>The manager is closing, or closed: nobody is let in any more.</summary>
    public bool IsClosed
    {
        get
        {
            lock (_gate)
                return _closed;
        }
    }

    /// <summary>Raised (on the polling thread) when a projector's facts change; never for a poll that changed nothing.</summary>
    public event EventHandler<DeviceStateChangedEventArgs>? StateChanged;

    /// <summary>Every link's state, in link order.</summary>
    public ImmutableArray<DeviceState> States
    {
        get
        {
            lock (_gate)
                return Entries().OrderBy(e => e.Order).Select(e => e.State).ToImmutableArray();
        }
    }

    public DeviceState? State(string linkId)
    {
        lock (_gate)
            return EntryOf(linkId)?.State;
    }

    /// <summary>The driver for a link (its capabilities and caveats for the desk); commands go through <see cref="RunAsync"/>.</summary>
    public IProjectorDriver? Driver(string linkId)
    {
        lock (_gate)
            return EntryOf(linkId)?.Driver;
    }

    private Entry? EntryOf(string linkId) => _devices.GetValueOrDefault(linkId)?.Door?.Entry;

    private IEnumerable<Entry> Entries() => _devices.Values.Select(d => d.Door?.Entry).OfType<Entry>();

    /// <summary>Makes the managed links these, at once: new ones are added (staggered across a poll interval), changed ones get a new driver
    /// and start over, missing ones are dropped. Who uses the driver of before ends with it. Who waits is given the new one where that
    /// leads to the same projector. Where it does not, or the device is gone, a command given for the projector before is answered that
    /// it was not sent; one that follows the device goes with it, and waits out its turn for a device that may come back.</summary>
    public void SetLinks(IReadOnlyList<ProjectorLink> links)
    {
        ArgumentNullException.ThrowIfNull(links);
        lock (_gate)
        {
            if (_closed)
                return;
            var now = _clock.NowNs;
            var keep = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < links.Count; i++)
            {
                var link = links[i];
                keep.Add(link.Id);
                if (EntryOf(link.Id) is { } existing)
                {
                    existing.Order = i;
                    if (existing.Link == link)
                        continue;
                }
                var seed = StableHash(link.Id);
                var interval = link.EffectivePollMs * Durations.NsPerMs;
                PutInPlace(new Entry(link, _drivers.Create(link), new DeviceState { LinkId = link.Id }, seed)
                {
                    Order = i,
                    AddedNs = now,
                    // Staggered: each link's first poll at a fixed point of its interval, so a rig of twenty projectors
                    // does not knock on every door in the same tick.
                    NextPollNs = now + (long)(seed % 1000 / 1000.0 * interval / 4),
                });
            }
            foreach (var device in _devices.Values.Where(d => d.Door is not null && !keep.Contains(d.Id)).ToList())
            {
                ShutDoor(device, TakenOut);
                Settle(device);
            }
        }
    }

    /// <summary><see cref="SetLinks"/>, for a caller that awaits: it is done as this returns.</summary>
    public Task SetLinksAsync(IReadOnlyList<ProjectorLink> links)
    {
        SetLinks(links);
        return Task.CompletedTask;
    }

    /// <summary>Takes a place at the device's door, before anything is awaited: what is given later stays behind it. One that
    /// <paramref name="follows"/> goes with the device to whatever projector it is when its turn comes; any other is for the projector the
    /// device is now. Whoever calls leaves the place.</summary>
    public DevicePlace Stand(string linkId, bool follows = false)
    {
        lock (_gate)
        {
            var place = NewPlace(linkId, follows ? DevicePlaceKind.Follows : DevicePlaceKind.Given);
            var device = _devices.GetValueOrDefault(linkId);
            // A device that is gone may be back by the turn of who follows it, as long as somebody still is at a door of it.
            var door = device?.Door ?? (follows ? device?.Before.LastOrDefault() : null);
            if (_closed)
                place.SendAway(Stopping);
            else if (door is null)
                place.SendAway(NoLink(linkId));
            else
                Join(door, place);
            return place;
        }
    }

    // ---- the doors: everything here under the lock ----

    private static string NoLink(string linkId) => $"No projector link '{linkId}'.";

    /// <summary>Both links reach one projector, by the same words: what differs is what the node calls it, which output it belongs to, how
    /// often it is read or with what credential it is asked.</summary>
    private static bool LeadsToTheSame(ProjectorLink a, ProjectorLink b) =>
        a.Protocol == b.Protocol && a.EffectivePort == b.EffectivePort && a.Host.Equals(b.Host, StringComparison.OrdinalIgnoreCase);

    private DevicePlace NewPlace(string linkId, DevicePlaceKind kind)
    {
        _placesHeld++;
        return new DevicePlace(this, linkId, kind, ++_placesTaken);
    }

    private void Join(Door door, DevicePlace place)
    {
        Queue(door, place);
        LetIn(door);
    }

    /// <summary>Puts a place into the door's queue where its number has it.</summary>
    private static void Queue(Door door, DevicePlace place)
    {
        var before = door.Waiting.Last;
        while (before is not null && before.Value.Number > place.Number)
            before = before.Previous;
        place.Door = door;
        place.Node = before is null ? door.Waiting.AddFirst(place) : door.Waiting.AddAfter(before, place);
    }

    /// <summary>Lets in the first who waits once nobody is inside. What follows the device waits there for the one of its kind that is
    /// still under way at another door, and keeps its place meanwhile.</summary>
    private static void LetIn(Door door)
    {
        var device = door.Device;
        while (door.Inside is null && door.Waiting.First is { Value: var first })
        {
            var follows = first.Kind == DevicePlaceKind.Follows;
            if (follows && device.Following is not null)
                return;
            door.Waiting.RemoveFirst();
            first.Node = null;
            if (follows && !ReferenceEquals(device.Door, door))
            {
                first.SendAway(NoLink(device.Id));
                continue;
            }
            door.Inside = first;
            if (follows)
                device.Following = first;
            first.LetIn(door.Entry);
        }
    }

    /// <summary>A new link's driver in place: at the door that leads to its projector already, which may be one the device has left with
    /// somebody still inside, or at a door of its own.</summary>
    private void PutInPlace(Entry entry)
    {
        if (!_devices.TryGetValue(entry.Link.Id, out var device))
            _devices[entry.Link.Id] = device = new Device(entry.Link.Id);
        var door = device.Door is { } at && LeadsToTheSame(at.Entry.Link, entry.Link) ? at
            : device.Before.Find(d => LeadsToTheSame(d.Entry.Link, entry.Link));
        if (device.Door is { } left && !ReferenceEquals(left, door))
            ShutDoor(device, MovedOn);
        if (door is null)
        {
            door = new Door(device, entry);
        }
        else
        {
            var before = door.Entry;
            PutBack(door);
            door.Entry = entry;
            SendAway(door, static p => p.Kind == DevicePlaceKind.Poll, "");
            if (!ReferenceEquals(door.Inside?.Entry, before))
                Close(before);
            device.Before.Remove(door);
        }
        device.Door = door;
        foreach (var other in device.Before)
        {
            foreach (var place in other.Waiting.Where(p => p.Kind == DevicePlaceKind.Follows).ToList())
            {
                other.Waiting.Remove(place);
                Queue(door, place);
            }
        }
        Settle(device);
    }

    /// <summary>The device leads here no more. A poll under way is let go of, and what was given for this projector is sent away;
    /// what follows the device stays until that has a door again.</summary>
    private static void ShutDoor(Device device, string why)
    {
        if (device.Door is not { } door)
            return;
        device.Door = null;
        device.Before.Add(door);
        PutBack(door);
        _ = door.Entry.Gone.CancelAsync();
        // The one inside may have been let in to a link of before an edit that led to the same projector.
        if (door.Inside?.Entry is { } inside && !ReferenceEquals(inside, door.Entry))
            _ = inside.Gone.CancelAsync();
        SendAway(door, static p => p.Kind != DevicePlaceKind.Follows, why);
    }

    /// <summary>Who was let in and has not begun waits again, first: what it was let in to has changed.</summary>
    private static void PutBack(Door door)
    {
        if (door.Inside is not { HasBegun: false } place)
            return;
        door.Inside = null;
        if (ReferenceEquals(door.Device.Following, place))
            door.Device.Following = null;
        place.PutBack();
        Queue(door, place);
    }

    private static void SendAway(Door door, Func<DevicePlace, bool> whom, string why)
    {
        for (var node = door.Waiting.First; node is not null;)
        {
            var (place, next) = (node.Value, node.Next);
            if (whom(place))
            {
                door.Waiting.Remove(node);
                place.SendAway(why);
            }
            node = next;
        }
    }

    /// <summary>Lets in who may come in now, and forgets the doors nobody is at any more.</summary>
    private void Settle(Device device)
    {
        if (device.Door is { } now)
            LetIn(now);
        for (var i = device.Before.Count - 1; i >= 0; i--)
        {
            var door = device.Before[i];
            LetIn(door);
            if (door.Inside is not null || door.Waiting.Count > 0)
                continue;
            device.Before.RemoveAt(i);
            Close(door.Entry);
        }
        if (device.Door is null && device.Before.Count == 0)
            _devices.Remove(device.Id);
    }

    internal bool Begin(DevicePlace place)
    {
        lock (_gate)
            return place.HasBegun = place.Door is { } door && ReferenceEquals(door.Inside, place);
    }

    /// <summary>The place is given up: who waits behind it may come in.</summary>
    internal void Leave(DevicePlace place)
    {
        lock (_gate)
        {
            if (place.IsLeft)
                return;
            place.IsLeft = true;
            if (place.Door is { } door)
            {
                var device = door.Device;
                if (place.Node is { } node)
                {
                    door.Waiting.Remove(node);
                    place.SendAway("");
                }
                if (ReferenceEquals(door.Inside, place))
                {
                    door.Inside = null;
                    if (!ReferenceEquals(door.Entry, place.Entry))
                        Close(place.Entry!);
                    // The published state follows the command.
                    if (place is { HasBegun: true, HasCommanded: true } && ReferenceEquals(device.Door, door))
                        door.Entry.NextPollNs = Math.Min(door.Entry.NextPollNs, _clock.NowNs);
                }
                if (ReferenceEquals(device.Following, place))
                    device.Following = null;
                Settle(device);
            }
            if (--_placesHeld == 0 && _closed)
                _allLeft.TrySetResult();
        }
    }

    /// <summary>Closes a driver nobody uses any more, outside the lock. One that still has a command nobody waits for is closed as that ends,
    /// and the manager's own end does not wait for it.</summary>
    private void Close(Entry entry)
    {
        var closing = Task.Run(() => CloseAsync(entry), CancellationToken.None);
        _closings.RemoveAll(static t => t.IsCompleted);
        if (entry.Unanswered is null)
            _closings.Add(closing);
    }

    private async Task CloseAsync(Entry entry)
    {
        if (entry.Unanswered is { } unanswered)
            await unanswered.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        try
        {
            await entry.Driver.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The link it served is gone already: what is left to do is to say so.
            _log.Write($"{entry.Link.Id} {entry.Link.Name}: its driver did not close — {ex.Message}");
        }
        entry.Gone.Dispose();
    }

    /// <summary>Starts the background loop (polls and liveness every tick).</summary>
    public void Start()
    {
        lock (_gate)
            _loop ??= Task.Run(() => LoopAsync(_stop.Token), CancellationToken.None);
    }

    /// <summary>
    /// Runs one command on a projector through its door — after any poll or command that came before it — and asks for a
    /// poll right after, so the published state follows the command. Refused when the link is unknown. The place is taken before
    /// this returns to who called.
    /// </summary>
    public async Task<CommandResult> RunAsync(string linkId, Func<IProjectorDriver, CancellationToken, Task<CommandResult>> command, CancellationToken ct)
    {
        using var place = Stand(linkId);
        return await place.RunAsync(command, ct).ConfigureAwait(false);
    }

    /// <summary>A read through the door (lens, status on demand).</summary>
    public async Task<DriverReading> ReadAsync(string linkId, Func<IProjectorDriver, CancellationToken, Task<DriverReading>> read, CancellationToken ct)
    {
        using var place = Stand(linkId);
        var reading = await place.AskAsync(read, static why => new DriverReading(CommandResult.Refused("read", why), null),
            static () => new DriverReading(CommandResult.Sent("read", "asked, but the node stopped before the projector answered"), null), ct).ConfigureAwait(false);
        if (reading.State is { } s && reading.Reached)
            Publish(place.Entry!, cur => cur.Merge(s) with { Online = true, LastSeenMonoNs = _clock.NowNs, LastProblem = "", Liveness = DeviceLiveness.Live });
        return reading;
    }

    /// <summary>One pass: polls every link that is due (each behind its own door) and waits for them, then re-judges
    /// liveness. The loop calls it every tick; tests call it with a manual clock.</summary>
    public async Task PollDueAsync(CancellationToken ct)
    {
        await Task.WhenAll(PlacesOfDuePolls().Select(p => PollOneAsync(p.Entry, p.Place, ct))).ConfigureAwait(false);
        JudgeLiveness();
    }

    private List<(Entry Entry, DevicePlace Place)> PlacesOfDuePolls()
    {
        var due = new List<(Entry, DevicePlace)>();
        lock (_gate)
        {
            var now = _clock.NowNs;
            foreach (var device in _devices.Values)
            {
                if (device.Door is not { } door || door.Entry.Polling || door.Entry.NextPollNs > now)
                    continue;
                door.Entry.Polling = true;
                var place = NewPlace(device.Id, DevicePlaceKind.Poll);
                due.Add((door.Entry, place));
                Join(door, place);
            }
        }
        return due;
    }

    /// <summary>Re-judges every link's liveness from its silence; raises changes.</summary>
    public void JudgeLiveness()
    {
        List<Entry> all;
        lock (_gate)
            all = Entries().ToList();
        var now = _clock.NowNs;
        foreach (var e in all)
            Publish(e, cur => cur with { Liveness = LivenessOf(e, cur, now) });
    }

    private DeviceLiveness LivenessOf(Entry e, DeviceState s, long now)
    {
        if (!e.Attempted)
            return DeviceLiveness.Unknown;
        if (e.RefusedOnly)
            return DeviceLiveness.Unknown;
        var since = s.LastSeenMonoNs > 0 ? s.LastSeenMonoNs : e.AddedNs;
        var silentMs = (now - since) / (double)Durations.NsPerMs;
        var poll = e.Link.EffectivePollMs;
        var staleMs = Math.Max(Core.Bus.ShowBusConstants.StaleMs, _options.StalePolls * poll);
        var goneMs = Math.Max(Core.Bus.ShowBusConstants.GoneMs, _options.GonePolls * poll);
        if (s.LastSeenMonoNs == 0)
            return silentMs < goneMs ? DeviceLiveness.Stale : DeviceLiveness.Gone;
        return silentMs < staleMs ? DeviceLiveness.Live : silentMs < goneMs ? DeviceLiveness.Stale : DeviceLiveness.Gone;
    }

    private async Task PollOneAsync(Entry e, DevicePlace place, CancellationToken stop)
    {
        try
        {
            if (!await place.EnterAsync(stop).ConfigureAwait(false))
                return;
            using var ends = CancellationTokenSource.CreateLinkedTokenSource(stop, e.Gone.Token);
            var ct = ends.Token;
            var reading = await e.Driver.ReadStatusAsync(ct).ConfigureAwait(false);
            var now = _clock.NowNs;
            if (reading.Result.Stage == CommandStage.Refused)
            {
                // A gated driver (unverified, not allowed): nothing is known, nothing failed.
                e.Attempted = true;
                e.RefusedOnly = true;
                ScheduleNext(e, now, failed: false);
                Publish(e, cur => cur with { Online = false, LastProblem = reading.Result.Words, Liveness = DeviceLiveness.Unknown });
                return;
            }
            e.RefusedOnly = false;
            e.Attempted = true;
            if (reading.Reached && reading.State is { } s)
            {
                e.Failures = 0;
                e.Polls++;
                var lens = LensPositions.Unknown;
                var wantLens = (e.Driver.Capabilities & ProjectorCapabilities.LensPositionRead) != 0
                    && ((e.Driver.Unverified & ProjectorCapabilities.LensPositionRead) == 0 || e.Link.AllowUnverified)
                    && (e.Polls == 1 || e.Polls % Math.Max(1, _options.LensEveryPolls) == 0);
                if (wantLens)
                {
                    var lensReading = await e.Driver.ReadLensAsync(ct).ConfigureAwait(false);
                    if (lensReading.State is { } ls)
                        lens = ls.Lens;
                }
                ScheduleNext(e, now, failed: false);
                var reached = s with { Lens = lens };
                Publish(e, cur => cur.Merge(reached) with
                {
                    Online = true,
                    LastSeenMonoNs = now,
                    LastProblem = "",
                    Liveness = DeviceLiveness.Live,
                });
            }
            else
            {
                e.Failures++;
                ScheduleNext(e, now, failed: true);
                Publish(e, cur => cur with { Online = false, LastProblem = reading.Result.Words, Liveness = LivenessOf(e, cur, now) });
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested || e.IsGone)
        {
            // Shutting down, or the device leads elsewhere by now: nobody asks for the answer.
        }
        catch (Exception ex)
        {
            // A poll never throws through the loop; the failure is the link's problem in words.
            Publish(e, cur => cur with { Online = false, LastProblem = "poll failed — " + ex.Message });
        }
        finally
        {
            lock (_gate)
                e.Polling = false;
            place.Dispose();
        }
    }

    /// <summary>The next poll: one interval after an answer; after a failure, doubling from one interval to the cap,
    /// with ±10 % deterministic jitter so a rig that lost power together does not come back in lockstep.</summary>
    private void ScheduleNext(Entry e, long now, bool failed)
    {
        var interval = (double)e.Link.EffectivePollMs;
        var ms = failed ? Math.Min(Math.Max(interval, _options.MaxBackoffMs), interval * Math.Pow(2, Math.Min(e.Failures - 1, 10))) : interval;
        var jitter = 0.9 + 0.2 * e.NextJitter();
        lock (_gate)
            e.NextPollNs = now + (long)(ms * jitter * Durations.NsPerMs);
    }

    private void Publish(Entry e, Func<DeviceState, DeviceState> change)
    {
        DeviceState before;
        DeviceState after;
        lock (_gate)
        {
            if (!ReferenceEquals(EntryOf(e.Link.Id), e))
                return;
            before = e.State;
            after = change(before);
            e.State = after;
        }
        if (before.SameFacts(after))
            return;
        _log.Write($"{e.Link.Id} {e.Link.Name}: {after.Headline()} [{Core.Bus.ShowContext.LightWord(after.Light)}]");
        try
        {
            StateChanged?.Invoke(this, new DeviceStateChangedEventArgs(before, after));
        }
        catch (Exception ex)
        {
            // A subscriber's fault must not stop polling; it is logged as one line.
            _log.Write("device state handler failed — " + ex.Message);
        }
    }

    // ---- PJLink class 2 notifications ----

    /// <summary>Listens for PJLink class 2 notifications on <paramref name="udp"/> (normally UDP 4352): a link-up polls
    /// that projector now; a power, input or error notice is folded into its state as the projector's own report.</summary>
    public void AttachNotifications(PjLinkUdp udp)
    {
        lock (_gate)
        {
            if (_notices is not null)
                _notices.Noticed -= OnNotice;
            _notices = udp;
        }
        udp.Noticed += OnNotice;
        udp.Start();
    }

    private void OnNotice(object? sender, PjLinkNoticeEventArgs e)
    {
        List<Entry> matching;
        lock (_gate)
            matching = Entries().Where(x => HostMatches(x.Link.Host, e.From.Address)).ToList();
        var now = _clock.NowNs;
        foreach (var entry in matching)
        {
            switch (e.Notice.Kind)
            {
                case PjLinkNoticeKind.LinkUp:
                    lock (_gate)
                        entry.NextPollNs = now;
                    break;
                case PjLinkNoticeKind.Power:
                    Publish(entry, cur => cur with { Power = PjLinkProtocol.Power(e.Notice.Value), LastSeenMonoNs = now, Online = true, Liveness = DeviceLiveness.Live });
                    break;
                case PjLinkNoticeKind.Input:
                    Publish(entry, cur => cur with { Input = e.Notice.Value, LastSeenMonoNs = now, Online = true, Liveness = DeviceLiveness.Live });
                    break;
                case PjLinkNoticeKind.Errors when PjLinkProtocol.Faults(e.Notice.Value) is { } faults:
                    Publish(entry, cur => cur with { Faults = faults, FaultsRead = true, LastSeenMonoNs = now, Online = true, Liveness = DeviceLiveness.Live });
                    break;
                default:
                    break;
            }
        }
    }

    private static bool HostMatches(string host, IPAddress from) =>
        IPAddress.TryParse(host, out var a) ? a.Equals(from) || (a.IsIPv4MappedToIPv6 && a.MapToIPv4().Equals(from)) : false;

    // ---- the loop ----

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // Each projector polls on its own; a slow one never holds up the others' ticks.
            foreach (var (entry, place) in PlacesOfDuePolls())
                _ = PollOneAsync(entry, place, ct);
            JudgeLiveness();
            try
            {
                await Task.Delay(_options.TickMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static ulong StableHash(string s)
    {
        // FNV-1a: the same link id staggers and jitters the same way in every run.
        var h = 14695981039346656037UL;
        foreach (var c in s)
        {
            h ^= c;
            h *= 1099511628211UL;
        }
        return h;
    }

    /// <summary>Closes every door at once: who waits is told that the node is stopping, a command under way is answered as sent, a poll is let
    /// go of. It ends once everyone has left, so whoever holds a place until its journal row is written has written it.</summary>
    public async ValueTask DisposeAsync()
    {
        Task? loop;
        PjLinkUdp? notices;
        lock (_gate)
        {
            if (_closed)
                return;
            _closed = true;
            (loop, notices, _notices) = (_loop, _notices, null);
            foreach (var device in _devices.Values.ToList())
            {
                ShutDoor(device, Stopping);
                foreach (var door in device.Before)
                    SendAway(door, static _ => true, Stopping);
                Settle(device);
            }
            if (_placesHeld == 0)
                _allLeft.TrySetResult();
        }
        await _stop.CancelAsync().ConfigureAwait(false);
        if (notices is not null)
            notices.Noticed -= OnNotice;
        if (loop is not null)
            await loop.ConfigureAwait(false);
        await _allLeft.Task.ConfigureAwait(false);
        Task[] closings;
        lock (_gate)
            closings = [.. _closings];
        await Task.WhenAll(closings).ConfigureAwait(false);
        _stop.Dispose();
    }

    /// <summary>A link's id and its doors: the one that leads to its projector now, and those it has left with somebody still at them.</summary>
    internal sealed class Device(string id)
    {
        public string Id { get; } = id;

        /// <summary>Null while the show has no such link.</summary>
        public Door? Door { get; set; }

        public List<Door> Before { get; } = [];

        /// <summary>The one place of those that follow the device that is let in, at whichever door.</summary>
        public DevicePlace? Following { get; set; }
    }

    /// <summary>The one way to one projector: who is inside, and who waits in the order they came. An edit that leads to the same projector
    /// changes only the link and driver behind it.</summary>
    internal sealed class Door(Device device, Entry entry)
    {
        public Device Device { get; } = device;

        public Entry Entry { get; set; } = entry;

        public DevicePlace? Inside { get; set; }

        public LinkedList<DevicePlace> Waiting { get; } = [];
    }

    internal sealed class Entry(ProjectorLink link, IProjectorDriver driver, DeviceState state, ulong seed)
    {
        private Pcg32 _jitter = new(seed);

        public ProjectorLink Link { get; } = link;

        public IProjectorDriver Driver { get; } = driver;

        /// <summary>Cancelled as the device leads elsewhere, or is gone.</summary>
        public CancellationTokenSource Gone { get; } = new();

        public bool IsGone => Gone.IsCancellationRequested;

        /// <summary>A command the manager's end did not wait for: the driver is in use until it ends.</summary>
        public Task? Unanswered { get; set; }

        public DeviceState State { get; set; } = state;

        public int Order { get; set; }

        public long AddedNs { get; init; }

        public long NextPollNs { get; set; }

        public int Failures { get; set; }

        public int Polls { get; set; }

        public bool Polling { get; set; }

        public bool Attempted { get; set; }

        public bool RefusedOnly { get; set; }

        public double NextJitter() => _jitter.NextDouble();
    }
}
