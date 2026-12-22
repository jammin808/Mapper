using System.Diagnostics;
using PlayMap.Core.Fleet;
using PlayMap.Core.Machine;
using PlayMap.Core.Model;

namespace PlayMap.Engine.Tests.Rendering;

/// <summary>The heartbeat as the render thread writes it: each frame's own record, written while every worker of the thread pool is held,
/// and a last one naming no phase as the loop ends.</summary>
[Collection("render host")]
public sealed class HeartbeatHostTests
{
    /// <summary>The supervisor's silent time: a record that stands still this long reads as an engine that draws nothing.</summary>
    private static readonly TimeSpan Silent = TimeSpan.FromSeconds(10);

    private static EngineBeatRecord Read(EngineBeatMemory memory)
    {
        for (var i = 0; i < 1000; i++)
        {
            if (EngineBeat.TryRead(memory.Words, out var r))
                return r;
            Thread.Sleep(1);
        }
        throw new InvalidOperationException("no heartbeat was read");
    }

    [Fact]
    public async Task EveryFrameWritesTheRecordAndTheLoopsEndNamesNoPhase()
    {
        // The parts end one by one here: the record is read after the render thread has gone.
        var rig = HostRig.Start(Project.CreateDefault("Beat"));
        using var beat = rig.Beat;
        await using var engine = rig.Engine;
        await rig.Host.FramesAsync(3).WaitAsync(HostRig.Patience);
        var first = Read(rig.Beat);
        Assert.Equal(Environment.ProcessId, first.Pid);
        Assert.Equal(GpuPhase.Running, first.Phase);
        Assert.Equal(0, first.OpenOutputs);   // headless: no window, so nothing that could freeze
        await rig.Host.FramesAsync(5).WaitAsync(HostRig.Patience);
        var later = Read(rig.Beat);
        Assert.True(later.Frames >= first.Frames + 5, $"{first.Frames} then {later.Frames}");
        Assert.True(later.Stamp > first.Stamp);

        await rig.Host.DisposeAsync();
        var ended = Read(rig.Beat);
        Assert.Equal(GpuPhase.Unknown, ended.Phase);
        Assert.True(ended.Frames >= later.Frames);
    }

    [Fact]
    public async Task WithEveryPoolWorkerHeldTheRecordStillAdvances()
    {
        await using var rig = HostRig.Start(Project.CreateDefault("Held pool"));
        await rig.Host.FramesAsync(3).WaitAsync(HostRig.Patience);
        // The watching runs on a thread of its own: this test's awaits need the pool it holds.
        var done = new TaskCompletionSource<(long Drawn, TimeSpan Still, bool Held)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new Thread(() =>
        {
            using var release = new ManualResetEventSlim(false);
            const int holders = 512;
            using var gone = new CountdownEvent(holders);
            var canary = 0;
            try
            {
                // More holders than workers, first in first out: a worker the pool adds meets another of them, never the canary behind.
                for (var i = 0; i < holders; i++)
                    ThreadPool.UnsafeQueueUserWorkItem(_ =>
                    {
                        release.Wait();
                        gone.Signal();
                    }, null);
                ThreadPool.UnsafeQueueUserWorkItem(_ => Interlocked.Increment(ref canary), null);
                Thread.Sleep(200);
                // Judged as the supervisor judges it: at least 2 s of hold, and never 10 s without a new record. How many frames a loaded
                // machine draws in that time is not the subject.
                var held2s = Stopwatch.StartNew();
                var sinceNew = Stopwatch.StartNew();
                var still = TimeSpan.Zero;
                var first = Read(rig.Beat).Frames;
                var last = first;
                while (still < Silent && (held2s.Elapsed < TimeSpan.FromSeconds(2) || last < first + 10))
                {
                    Thread.Sleep(10);
                    var now = Read(rig.Beat).Frames;
                    if (now != last)
                        sinceNew.Restart();
                    else if (sinceNew.Elapsed > still)
                        still = sinceNew.Elapsed;
                    last = now;
                }
                var held = Volatile.Read(ref canary) == 0;
                release.Set();
                gone.Wait();
                done.SetResult((last - first, still, held));
            }
            catch (Exception ex)
            {
                release.Set();
                gone.Wait();
                done.SetException(ex);
            }
        }) { IsBackground = true };
        watcher.Start();
        var (drawn, longest, held) = await done.Task.WaitAsync(HostRig.Patience);
        Assert.True(held, "the pool ran the work queued behind its holders: it was not held");
        Assert.True(longest < Silent, $"the heartbeat stood still for {longest.TotalSeconds:0.0} s while the pool was held, {drawn} frames after it was");
    }
}
