namespace PlayMap.Tests;

/// <summary>Threads of their own that do one thing again and again while a test does another beside them. Each has done it once by the time
/// they are handed back, so a host too busy to run them races less and never fails the test for it. One that faults ends, which the test
/// sees (<see cref="Faulted"/>) and <see cref="Stop"/> throws.</summary>
internal sealed class Racers
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);
    private readonly OwnThread[] _threads;
    private readonly ManualResetEventSlim[] _begun;
    private volatile bool _stop;

    private Racers(int count, string what, Action once)
    {
        _begun = [.. Enumerable.Range(0, count).Select(_ => new ManualResetEventSlim())];
        _threads = [.. _begun.Select(begun => OwnThread.Start(what, () => Race(once, begun)))];
        foreach (var begun in _begun)
            Assert.True(begun.Wait(Patience), $"the {what} did not begin within {Patience.TotalSeconds:0} s");
    }

    public static Racers Start(int count, string what, Action once) => new(count, what, once);

    /// <summary>One of them has ended by its fault.</summary>
    public bool Faulted => _threads.Any(t => !t.Running);

    /// <summary>Ends them, and throws on the test's thread what one of them threw.</summary>
    public void Stop()
    {
        _stop = true;
        foreach (var thread in _threads)
            thread.Join(Patience);
        foreach (var begun in _begun)
            begun.Dispose();
    }

    private void Race(Action once, ManualResetEventSlim begun)
    {
        try
        {
            once();
        }
        finally
        {
            begun.Set();
        }
        while (!_stop)
            once();
    }
}
