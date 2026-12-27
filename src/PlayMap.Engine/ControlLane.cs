using System.Collections.Concurrent;

namespace PlayMap.Engine;

/// <summary>The engine's single writer: one dedicated thread runs every command, edit and tick in order,
/// so the playback lanes, the air state and the project are only ever written from one place. Callers on any
/// thread post work and await its result; the render thread never waits on it (it reads published
/// snapshots).</summary>
public sealed class ControlLane : IDisposable
{
    private readonly BlockingCollection<Item> _queue = new(new ConcurrentQueue<Item>());
    private readonly Thread _thread;
    private readonly CancellationTokenSource _stop = new();
    private int _managedThreadId;

    /// <summary>Queued work, and what tells the one who waits for it that the lane closed before it ran.</summary>
    private readonly record struct Item(Action Work, Action? Refuse = null);

    public ControlLane(string name = "PlayMap control")
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = name, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>True on the lane's own thread (work posted from there runs inline, never deadlocks).</summary>
    public bool IsOnLane => Environment.CurrentManagedThreadId == Volatile.Read(ref _managedThreadId);

    /// <summary>Faults that escaped a work item (logged by the owner; the lane keeps running).</summary>
    public event Action<Exception>? Faulted;

    public Task<T> RunAsync<T>(Func<T> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (IsOnLane)
        {
            try
            {
                return Task.FromResult(work());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return Task.FromException<T>(ex);
            }
        }
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Refuse() => tcs.SetException(new ObjectDisposedException(nameof(ControlLane)));
        var posted = TryAdd(new Item(() =>
        {
            try
            {
                tcs.SetResult(work());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                tcs.SetException(ex);
            }
        }, Refuse));
        if (!posted)
            Refuse();
        return tcs.Task;
    }

    public Task RunAsync(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        return RunAsync(() =>
        {
            work();
            return true;
        });
    }

    /// <summary>Posts work without waiting (ticks, network facts).</summary>
    public void Post(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        TryAdd(new Item(work));
    }

    private bool TryAdd(Item item)
    {
        try
        {
            return _queue.TryAdd(item);
        }
        catch (InvalidOperationException)
        {
            // Added after the lane was stopped or disposed: the work is refused, the caller's task says so.
            return false;
        }
    }

    private void Loop()
    {
        using var claim = Core.Machine.ThreadClaims.Claim(Core.Machine.ThreadRole.Control);
        Volatile.Write(ref _managedThreadId, Environment.CurrentManagedThreadId);
        try
        {
            foreach (var item in _queue.GetConsumingEnumerable(_stop.Token))
            {
                try
                {
                    item.Work();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Faulted?.Invoke(ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped. An item this thread was about to take is one that Dispose may not have found in the queue.
            RefuseWaiting();
        }
    }

    private void RefuseWaiting()
    {
        while (_queue.TryTake(out var left))
            left.Refuse?.Invoke();
    }

    /// <summary>Closes the lane: nothing more is taken, what waits is refused, and the work that is running is waited for a short while.
    /// The thread reads the queue and the stop source until it ends, so a lane whose thread is still running (its work holds on, or it is the
    /// one that closes the lane) leaves them undisposed; they hold nothing but memory.</summary>
    public void Dispose()
    {
        _queue.CompleteAdding();
        _stop.Cancel();
        RefuseWaiting();
        if (IsOnLane || !_thread.Join(TimeSpan.FromSeconds(2)))
            return;
        _stop.Dispose();
        _queue.Dispose();
    }
}
