using PlayMap.Core.Playback;
using PlayMap.Core.Time;
using PlayMap.Media.Audio;
using PlayMap.Tests;

namespace PlayMap.Media.Tests.Audio;

/// <summary>What a step hands over sounds at the volume of that instant, however long its read took: a file that answers in a room that was silenced
/// meanwhile is not heard.</summary>
public sealed class HandOverTests : IDisposable
{
    private const long StepNs = 10_000_000;
    private const long Start = 5_000_000_000;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-hand-over-");

    public void Dispose() => _folder.Delete(recursive: true);

    /// <summary>A timeline that sets the volume as it is asked, as the air's does.</summary>
    private sealed class VolumeTimeline(AudioOut output, Func<TimelineAnchor> anchor, Func<long, float> gain) : IAudioTimeline
    {
        public TimelinePosition At(long localNs)
        {
            output.Volume = gain(localNs);
            return AnchorTimeline.Position(anchor(), localNs);
        }
    }

    private static float Peak(AudioOut output, ManualClock clock)
    {
        var block = new float[AudioOut.BlockFrames * FfmpegAudioDecoder.Channels];
        output.Render(block);
        clock.Advance(StepNs);
        return block.Max(Math.Abs);
    }

    private byte[] Tone()
    {
        TestMedia.Ensure();
        var path = Path.Combine(_folder.FullName, "tone.wav");
        TestMedia.Run("-f", "lavfi", "-i", "sine=1000:r=48000:d=20", "-af", "volume=4", "-ac", "2", path);
        return File.ReadAllBytes(path);
    }

    /// <summary>A read is held, and while it is the sound is taken down: by the timeline's own gain, by a hand on the output's volume, or by a pause.
    /// </summary>
    [Theory]
    [InlineData("gain")]
    [InlineData("volume")]
    [InlineData("pause")]
    public async Task AReadThatAnswersInASilentRoomIsNotHeard(string how)
    {
        await using var share = new HeldShare("tone.wav", Tone());
        var clock = new ManualClock(Start);
        using var decoder = new FfmpegAudioDecoder(share.Url);
        using var output = AudioOut.OpenLoopback(clock);
        var anchor = new TimelineAnchor(0, Start, 1, true);
        var silentFrom = long.MaxValue;
        IAudioTimeline timeline = how == "gain"
            ? new VolumeTimeline(output, () => anchor, at => at < Volatile.Read(ref silentFrom) ? 1 : 0)
            : new AnchorTimeline(() => anchor);
        output.Play(decoder, timeline);
        for (var i = 0; i < 20; i++)
            _ = Peak(output, clock);
        Assert.InRange(Peak(output, clock), 0.33f, 0.37f);

        // A place nothing was read of yet: the step that goes there waits.
        share.Hold();
        anchor = anchor.Seek(15_000_000_000, clock.NowNs);
        var held = Task.Run(() => Peak(output, clock));
        try
        {
            await share.Asked.WaitAsync(Limit);
            switch (how)
            {
                case "gain":
                    Volatile.Write(ref silentFrom, clock.NowNs);
                    break;
                case "volume":
                    output.Volume = 0;
                    break;
                default:
                    anchor = anchor.Pause(clock.NowNs);
                    break;
            }
            clock.Advance(5_000_000_000);
        }
        finally
        {
            share.LetGo();
        }
        Assert.Equal(0, await held.WaitAsync(Limit));
        for (var i = 0; i < 20; i++)
            Assert.Equal(0, Peak(output, clock));
    }

    /// <summary>The volume of a step's instant is that step's, not the next one's.</summary>
    [Fact]
    public void TheFirstBlockIsAtTheVolumeTheTimelineHasThen()
    {
        _ = Tone();
        var clock = new ManualClock(Start);
        using var decoder = new FfmpegAudioDecoder(Path.Combine(_folder.FullName, "tone.wav"));
        using var output = AudioOut.OpenLoopback(clock);
        var anchor = new TimelineAnchor(0, Start, 1, true);
        output.Play(decoder, new VolumeTimeline(output, () => anchor, at => at < Start + 300_000_000 ? 0.25f : 0));
        for (var i = 0; i < 30; i++)
            Assert.InRange(Peak(output, clock), 0.08f, 0.095f);
        // The mix goes to a new gain within the block it is set for.
        _ = Peak(output, clock);
        Assert.Equal(0, Peak(output, clock));
    }
}
