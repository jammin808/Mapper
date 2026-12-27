namespace PlayMap.Engine.Tests;

/// <summary>The lane as it closes: work still running when the wait for it ends finds what it reads on to still there, and nobody who waits is
/// left without an answer.</summary>
public sealed class ControlLaneTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task WorkHeldPastTheCloseEndsAndSoDoesItsThread()
    {
        using var held = new ManualResetEventSlim();
        using var began = new ManualResetEventSlim();
        var lane = new ControlLane("held");
        Thread? thread = null;
        var running = lane.RunAsync(() =>
        {
            thread = Thread.CurrentThread;
            began.Set();
            return held.Wait(Long);
        });
        Assert.True(began.Wait(Long));
        var ran = false;
        var waiting = lane.RunAsync(() => ran = true);
        lane.Dispose();
        Assert.False(running.IsCompleted);
        // What waited behind it is refused, and so is what is posted now.
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting.WaitAsync(Long));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => lane.RunAsync(() => 1).WaitAsync(Long));
        lane.Post(() => ran = true);

        held.Set();
        Assert.True(await running.WaitAsync(Long));
        Assert.True(thread!.Join(Long));
        Assert.False(ran);
        // The thread has ended: what it read is let go by a close that finds it so.
        lane.Dispose();
        Assert.Throws<ObjectDisposedException>(lane.Dispose);
    }

    [Fact]
    public async Task WhatWaitsBehindWorkThatEndsWithTheCloseIsAnsweredToo()
    {
        using var began = new ManualResetEventSlim();
        var lane = new ControlLane("ending");
        var running = lane.RunAsync(() =>
        {
            began.Set();
            Thread.Sleep(200);
            return 1;
        });
        Assert.True(began.Wait(Long));
        var waiting = Enumerable.Range(0, 50).Select(i => lane.RunAsync(() => i)).ToArray();
        lane.Dispose();
        Assert.Equal(1, await running.WaitAsync(Long));
        foreach (var w in waiting)
            await Assert.ThrowsAsync<ObjectDisposedException>(() => w.WaitAsync(Long));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => lane.RunAsync(() => 1));
        Assert.Throws<ObjectDisposedException>(lane.Dispose);
    }

    [Fact]
    public async Task ACloseFromTheLaneItselfWaitsForNothingAndItsThreadEnds()
    {
        var lane = new ControlLane("own");
        Thread? thread = null;
        await lane.RunAsync(() =>
        {
            thread = Thread.CurrentThread;
            lane.Dispose();
        }).WaitAsync(Long);
        Assert.True(thread!.Join(Long));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => lane.RunAsync(() => 1));
    }

    /// <summary>However a close and a post meet, the post is run or refused.</summary>
    [Fact]
    public async Task EveryPostThatMeetsTheCloseIsRunOrRefused()
    {
        for (var round = 0; round < 50; round++)
        {
            var lane = new ControlLane("racing");
            var posts = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
            {
                for (var i = 0; ; i++)
                {
                    try
                    {
                        Assert.Equal(i, await lane.RunAsync(() => i).WaitAsync(Long));
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                }
            })).ToArray();
            await Task.Yield();
            lane.Dispose();
            await Task.WhenAll(posts);
        }
    }
}
