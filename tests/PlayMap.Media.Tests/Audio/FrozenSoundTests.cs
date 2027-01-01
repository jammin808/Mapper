using PlayMap.Core.Machine;
using PlayMap.Core.Playback;
using PlayMap.Core.Time;
using PlayMap.Media.Audio;
using PlayMap.Tests;

namespace PlayMap.Media.Tests.Audio;

/// <summary>A sound file on a share that stops answering holds the thread that reads it and nothing else: no call on the output waits for it, what
/// plays next is heard as if it had never been, and the file is closed once, by whoever reads it, when the read has returned. The share holds its answer
/// until the test lets it go, and every call has a limit, so an output that waits for the file fails here and does not hang.</summary>
public sealed class FrozenSoundTests : IDisposable
{
    private const long StepNs = 10_000_000;
    private const int Block = AudioOut.BlockFrames * FfmpegAudioDecoder.Channels;
    private const long Far = 15_000_000_000;

    /// <summary>Far longer than any call needs that waits for no file.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-frozen-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string Tone(string name, int hz, int seconds)
    {
        var path = Path.Combine(_folder.FullName, name);
        TestMedia.Run("-f", "lavfi", "-i", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"sine={hz}:r=48000:d={seconds}"), "-ac", "2", path);
        return path;
    }

    private HeldShare Share() => new("before.wav", File.ReadAllBytes(Tone("before.wav", 300, 20)));

    private static Task Within(Action call) => Task.Run(call).WaitAsync(Limit);

    private static void Until(Func<bool> so, string what)
    {
        var given = MonoClock.Instance.NowNs + 20_000_000_000;
        while (!so())
        {
            Assert.True(MonoClock.Instance.NowNs < given, what);
            Thread.Sleep(1);
        }
    }

    private static AnchorTimeline From(long mediaNs, IMonoClock clock)
    {
        var anchor = new TimelineAnchor(mediaNs, clock.NowNs, 1, true);
        return new AnchorTimeline(() => anchor);
    }

    [Fact]
    public async Task TheNextSoundPlaysThoughTheOneBeforeDoesNotAnswer()
    {
        TestMedia.Ensure();
        await using var share = Share();
        var clock = new ManualClock(5_000_000_000);
        using var before = new FfmpegAudioDecoder(share.Url);
        using var next = new FfmpegAudioDecoder(TestMedia.Clip("tone48.wav"));
        var output = AudioOut.OpenNull("tests have no sound card", clock);
        try
        {
            share.Hold();
            output.Play(before, From(Far, clock));
            await share.Asked.WaitAsync(Limit);
            await Within(() =>
            {
                output.Volume = 0.5f;
                _ = output.Volume;
                _ = output.Pitch;
                _ = output.LastErrorMs;
                _ = output.AudioClockNs;
                output.Stop();
                output.Play(next, From(0, clock));
            });
            await Within(() => Until(() => output.AudioClockNs == 0, "the next sound did not begin"));
            for (var i = 1; i <= 50; i++)
            {
                clock.Advance(StepNs);
                var (fed, now) = (i * (long)AudioOut.BlockFrames, i);
                await Within(() => Until(() => output.FramesFed >= fed, $"the next sound was not heard at step {now}"));
            }
            Assert.Equal(50 * AudioOut.BlockFrames, output.FramesFed);
            Assert.Equal(50 * StepNs, output.AudioClockNs);
            Assert.Equal(0, output.Resyncs);
            share.LetGo();
            await Within(before.Dispose);
            await before.Closed.WaitAsync(Limit);
            // What the read gave once it returned went nowhere.
            Assert.Equal(50 * AudioOut.BlockFrames, output.FramesFed);
        }
        finally
        {
            share.LetGo();
            output.Dispose();
        }
    }

    [Fact]
    public async Task WhatIsHeardNextIsWhatItWouldBeWithoutTheFrozenOne()
    {
        TestMedia.Ensure();
        await using var share = Share();
        var (clock, other) = (new ManualClock(5_000_000_000), new ManualClock(5_000_000_000));
        using var before = new FfmpegAudioDecoder(share.Url);
        using var next = new FfmpegAudioDecoder(TestMedia.Clip("tone48.wav"));
        using var same = new FfmpegAudioDecoder(TestMedia.Clip("tone48.wav"));
        using var reference = AudioOut.OpenLoopback(other);
        var output = AudioOut.OpenLoopback(clock);
        var held = Task.CompletedTask;
        try
        {
            share.Hold();
            output.Play(before, From(Far, clock));
            held = Task.Run(() => output.Render(new float[Block]));
            await share.Asked.WaitAsync(Limit);
            await Within(() =>
            {
                output.Stop();
                output.Play(next, From(0, clock));
            });
            reference.Play(same, From(0, other));
            var loudest = 0f;
            async Task Same(int blocks)
            {
                for (var i = 0; i < blocks; i++)
                {
                    var (heard, expected) = (new float[Block], new float[Block]);
                    await Within(() => output.Render(heard));
                    reference.Render(expected);
                    Assert.Equal(expected, heard);
                    loudest = Math.Max(loudest, heard.Max());
                    clock.Advance(StepNs);
                    other.Advance(StepNs);
                }
            }
            await Same(50);
            Assert.InRange(loudest, 0.05f, 1f);
            share.LetGo();
            // The held render mixes its one block once its read is over; the file's sound is in none of it, nor in what follows.
            await held.WaitAsync(Limit);
            reference.Pull(new float[Block]);
            await Same(50);
            Assert.Equal(reference.FramesFed, output.FramesFed);
        }
        finally
        {
            share.LetGo();
            await held.WaitAsync(Limit);
            output.Dispose();
        }
    }

    [Fact]
    public async Task AFrozenFileIsClosedOnceItsReadReturnsAndNotBefore()
    {
        TestMedia.Ensure();
        await using var share = Share();
        var clock = new ManualClock(5_000_000_000);
        var before = new FfmpegAudioDecoder(share.Url);
        var output = AudioOut.OpenNull("tests have no sound card", clock);
        try
        {
            share.Hold();
            Assert.Equal(-1, output.ReadingSinceNs);
            output.Play(before, From(Far, clock));
            await share.Asked.WaitAsync(Limit);
            Assert.Equal(5_000_000_000, output.ReadingSinceNs);
            await Within(() =>
            {
                before.Dispose();
                before.Dispose();
                output.Stop();
            });
            Assert.Equal(-1, output.ReadingSinceNs);
            Assert.False(before.Closed.IsCompleted, "the file was closed under a read");
            share.LetGo();
            await before.Closed.WaitAsync(Limit);
        }
        finally
        {
            share.LetGo();
            output.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOutputEndsThoughAFileDoesNotAnswer(bool loopback)
    {
        TestMedia.Ensure();
        await using var share = Share();
        var clock = new ManualClock(5_000_000_000);
        var before = new FfmpegAudioDecoder(share.Url);
        var output = loopback ? AudioOut.OpenLoopback(clock) : AudioOut.OpenNull("tests have no sound card", clock);
        var held = Task.CompletedTask;
        try
        {
            share.Hold();
            output.Play(before, From(Far, clock));
            if (loopback)
                held = Task.Run(() => output.Render(new float[Block]));
            await share.Asked.WaitAsync(Limit);
            await Within(output.Dispose);
            await Within(before.Dispose);
            Assert.False(before.Closed.IsCompleted, "the file was closed under a read");
            share.LetGo();
            await before.Closed.WaitAsync(Limit);
            if (loopback)
                await Assert.ThrowsAsync<ObjectDisposedException>(() => held.WaitAsync(Limit));
        }
        finally
        {
            share.LetGo();
            await Within(output.Dispose);
        }
    }

    /// <summary>The wait for a read at the output's end is for one of a file that answers.</summary>
    [Fact]
    public async Task AReadThatHasNotAnsweredForLongIsNotWaitedForAtTheEnd()
    {
        TestMedia.Ensure();
        await using var share = Share();
        var clock = new ManualClock(5_000_000_000);
        using var before = new FfmpegAudioDecoder(share.Url);
        var output = AudioOut.OpenNull("tests have no sound card", clock);
        try
        {
            share.Hold();
            output.Play(before, From(Far, clock));
            await share.Asked.WaitAsync(Limit);
            clock.Advance(1_100_000_000);
            var began = MonoClock.Instance.NowNs;
            await Within(output.Dispose);
            Assert.InRange(MonoClock.Instance.NowNs - began, 0, 999_000_000);
        }
        finally
        {
            share.LetGo();
            output.Dispose();
        }
    }

    [Fact]
    public async Task TheSameSoundPlayedAgainIsHeardOnceItAnswers()
    {
        TestMedia.Ensure();
        await using var share = Share();
        var clock = new ManualClock(5_000_000_000);
        using var decoder = new FfmpegAudioDecoder(share.Url);
        var output = AudioOut.OpenNull("tests have no sound card", clock);
        try
        {
            share.Hold();
            output.Play(decoder, From(Far, clock));
            await share.Asked.WaitAsync(Limit);
            await Within(() => output.Play(decoder, From(1_000_000_000, clock)));
            clock.Advance(StepNs);
            share.LetGo();
            await Within(() => Until(() =>
            {
                clock.Advance(StepNs);
                return output.FramesFed > 0;
            }, "it was not heard again"));
            Assert.InRange(output.AudioClockNs, 1_000_000_000, 14_000_000_000);
        }
        finally
        {
            share.LetGo();
            output.Dispose();
        }
    }

    [Fact]
    public async Task TheThreadLeftInAFileEndsWithItsRead()
    {
        TestMedia.Ensure();
        await using var share = Share();
        var clock = new ManualClock(5_000_000_000);
        using var before = new FfmpegAudioDecoder(share.Url);
        using var next = new FfmpegAudioDecoder(TestMedia.Clip("tone48.wav"));
        var (made, ended) = (0, 0);
        var output = AudioOut.OpenNullPaced("tests have no sound card", clock, MonoClock.Instance, () =>
        {
            Interlocked.Increment(ref made);
            return new Counted(ThreadClaims.CreateTimer(MonoClock.Instance), () => Interlocked.Increment(ref ended));
        });
        try
        {
            share.Hold();
            output.Play(before, From(Far, clock));
            await share.Asked.WaitAsync(Limit);
            await Within(() => output.Play(next, From(0, clock)));
            Until(() => Volatile.Read(ref made) == 2, "no thread serves the output");
            Assert.Equal(0, Volatile.Read(ref ended));
            share.LetGo();
            Until(() => Volatile.Read(ref ended) == 1, "the thread left behind did not end");
            // A sound that answers leaves no thread behind.
            output.Stop();
            Assert.Equal(2, Volatile.Read(ref made));
        }
        finally
        {
            share.LetGo();
            output.Dispose();
        }
        Assert.Equal(2, Volatile.Read(ref ended));
    }

    [Fact]
    public async Task AnInterruptEndsAWaitForTheNetwork()
    {
        TestMedia.Ensure();
        await using var share = Share();
        var clock = new ManualClock(5_000_000_000);
        var before = new FfmpegAudioDecoder(share.Url);
        var output = AudioOut.OpenNull("tests have no sound card", clock);
        try
        {
            share.Hold();
            output.Play(before, From(Far, clock));
            await share.Asked.WaitAsync(Limit);
            await Within(() =>
            {
                before.Interrupt();
                before.Dispose();
            });
            // The share still does not answer.
            await before.Closed.WaitAsync(Limit);
            Assert.False(share.IsLetGo);
            // Nothing is left of it to interrupt.
            before.Interrupt();
        }
        finally
        {
            share.LetGo();
            output.Dispose();
        }
    }

    private sealed class Counted(IDeadlineTimer timer, Action ended) : IDeadlineTimer
    {
        public double LateP99Us => timer.LateP99Us;

        public bool WaitUntil(long monoNs, WaitHandle? cancel = null) => timer.WaitUntil(monoNs, cancel);

        public void Dispose()
        {
            timer.Dispose();
            ended();
        }
    }
}
