using System.Globalization;
using PlayMap.Core.Playback;
using PlayMap.Core.Time;
using PlayMap.Media.Audio;
using PlayMap.Tests;

namespace PlayMap.Media.Tests.Audio;

/// <summary>Sound that ends before its picture: once the file has said so the output waits, silent and beside the timeline, and reads nothing more of
/// it, while every place that has sound is heard at once as ever. Every film here has two seconds of sound and six of picture unless it says otherwise,
/// and each step is at an instant the test sets.</summary>
public sealed class SoundEndTests : IDisposable
{
    private const long StepNs = 10_000_000;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-sound-end-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string At(string name) => Path.Combine(_folder.FullName, name);

    private string Film(string name, double sound = 2, int picture = 6, int hz = 440, string rate = "3M")
    {
        TestMedia.Ensure();
        string[] coded = name.EndsWith(".mkv", StringComparison.Ordinal) || name.EndsWith(".mp4", StringComparison.Ordinal)
            ? ["-c:v", "mjpeg", "-c:a", "aac"] : ["-c:v", "mpeg2video", "-b:v", rate, "-c:a", "mp2"];
        TestMedia.Run(["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"testsrc2=s=320x180:r=25:d={picture}"),
            "-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"sine={hz}:r=48000:d={sound}"), .. coded, At(name)]);
        return At(name);
    }

    /// <summary>A loopback output that plays a file, block by block.</summary>
    private sealed class Player : IDisposable
    {
        private readonly float[] _block = new float[AudioOut.BlockFrames * FfmpegAudioDecoder.Channels];

        public Player(string path, double atSeconds = 0)
        {
            Output = AudioOut.OpenLoopback(Clock);
            Decoder = new FfmpegAudioDecoder(path);
            Anchor = new TimelineAnchor(Ns(atSeconds), Clock.NowNs, 1, true);
            Output.Play(Decoder, new AnchorTimeline(() => Anchor));
        }

        public ManualClock Clock { get; } = new(5_000_000_000);

        public AudioOut Output { get; }

        public FfmpegAudioDecoder Decoder { get; }

        public TimelineAnchor Anchor { get; set; }

        /// <summary>Plays so long; the blocks of it that had sound.</summary>
        public int Play(double seconds)
        {
            var heard = 0;
            for (var i = 0; i < (int)Math.Round(seconds * 100); i++)
            {
                Output.Render(_block);
                heard += _block.AsSpan().ContainsAnyExcept(0f) ? 1 : 0;
                Clock.Advance(StepNs);
            }
            return heard;
        }

        public void Seek(double seconds) => Anchor = Anchor.Seek(Ns(seconds), Clock.NowNs);

        public void Dispose()
        {
            Output.Dispose();
            Decoder.Dispose();
        }
    }

    private static long Ns(double seconds) => (long)Math.Round(seconds * 1e9);

    [Theory]
    [InlineData("film.mpg")]
    [InlineData("film.vob")]
    [InlineData("film.ts")]
    [InlineData("film.mkv")]
    [InlineData("film.mp4")]
    public void NothingIsAskedOfTheFileOnceItsSoundHasEnded(string name)
    {
        using var player = new Player(Film(name));
        Assert.InRange(player.Play(2.5), 199, 203);
        var (read, seeks, resyncs) = (player.Decoder.BytesRead, player.Decoder.PositionSamples, player.Output.Resyncs);
        Assert.Equal(0, resyncs);
        Assert.Equal(0, player.Play(3.5));
        Assert.Equal(read, player.Decoder.BytesRead);
        Assert.Equal(seeks, player.Decoder.PositionSamples);
        Assert.Equal(resyncs, player.Output.Resyncs);
        // Silent, and still beside the timeline.
        Assert.InRange(player.Output.AudioClockNs, Ns(5.98), Ns(6));
        Assert.Equal(0, player.Output.LastErrorMs);
    }

    /// <summary>A place that gave nothing where no sound was heard to its end may have some later, in a joined file: it is asked about again, but each time
    /// after twice as long a wait.</summary>
    [Fact]
    public void AnOpeningBeyondTheEndAsksLessAndLessOften()
    {
        using var player = new Player(Film("film.mpg"), atSeconds: 2.5);
        int Asks(double seconds)
        {
            var asks = 0;
            for (var i = 0; i < (int)Math.Round(seconds * 100); i++)
            {
                var read = player.Decoder.BytesRead;
                Assert.Equal(0, player.Play(0.01));
                asks += player.Decoder.BytesRead == read ? 0 : 1;
            }
            return asks;
        }
        // At once, and then after a quarter of a second, a half, one and so on.
        Assert.Equal((1, 1, 1, 1, 1, 1), (Asks(0.2), Asks(0.3), Asks(0.5), Asks(1), Asks(2), Asks(4)));
        Assert.Equal(4, Asks(120));
        Assert.Equal(0, player.Output.Resyncs);
        // A seek is no waiting: the place it goes to is asked for at once, and then as if for the first time.
        player.Seek(300);
        Assert.Equal((1, 1), (Asks(0.2), Asks(0.3)));
        // A place that has sound is heard on the step that finds the timeline there.
        player.Seek(1);
        Assert.Equal(50, player.Play(0.5));
        Assert.Equal(1, player.Output.Resyncs);
    }

    [Theory]
    [InlineData(1.0, 50)]
    [InlineData(1.97, 3)]
    public void ASeekBackIsHeardAtOnce(double to, int blocks)
    {
        using var player = new Player(Film("film.mkv"));
        _ = player.Play(4);
        player.Seek(to);
        Assert.InRange(player.Play(0.5), blocks, blocks + 2);
        Assert.Equal(1, player.Output.Resyncs);
        _ = player.Play(2);
        // The end it knew is the end again, with no ask beyond it.
        var read = player.Decoder.BytesRead;
        Assert.Equal(0, player.Play(2));
        Assert.Equal(read, player.Decoder.BytesRead);
        Assert.Equal(1, player.Output.Resyncs);
    }

    [Fact]
    public void AStepBackWithinTheSteeringWindowIsHeardAtOnce()
    {
        TestMedia.Ensure();
        using var player = new Player(TestMedia.Clip("tone48.wav"));
        _ = player.Play(2.2);
        // Held just beyond the end, then thirty milliseconds back: no jump as a playing sound's would be, but this one waits.
        player.Anchor = player.Anchor.Seek(Ns(2.01), player.Clock.NowNs);
        Assert.Equal(0, player.Play(0.01));
        player.Seek(1.98);
        // Two blocks, and what the mix lets ring after them.
        Assert.InRange(player.Play(0.1), 2, 3);
    }

    [Fact]
    public void ALoopIsHeardEveryTime()
    {
        using var player = new Player(Film("film.mpg"));
        for (var round = 1; round <= 3; round++)
        {
            Assert.InRange(player.Play(6), 199, 203);
            Assert.Equal(round - 1, player.Output.Resyncs);
            player.Seek(0);
        }
    }

    [Fact]
    public void APauseAndARateAfterTheEndAskNothing()
    {
        using var player = new Player(Film("film.mpg"));
        _ = player.Play(2.5);
        var read = player.Decoder.BytesRead;
        player.Anchor = player.Anchor.Pause(player.Clock.NowNs);
        Assert.Equal(0, player.Play(0.5));
        player.Anchor = player.Anchor.Resume(player.Clock.NowNs);
        Assert.Equal(0, player.Play(0.5));
        player.Anchor = player.Anchor.WithRate(1.5, player.Clock.NowNs);
        Assert.Equal(0, player.Play(0.5));
        player.Anchor = player.Anchor.WithRate(4, player.Clock.NowNs);
        Assert.Equal(0, player.Play(0.1));
        player.Anchor = player.Anchor.WithRate(1, player.Clock.NowNs);
        Assert.Equal(0, player.Play(0.5));
        Assert.Equal(read, player.Decoder.BytesRead);
        Assert.Equal(0, player.Output.Resyncs);
        player.Seek(0.5);
        Assert.Equal(20, player.Play(0.2));
    }

    [Fact]
    public void ASilenceInsideTheFileIsNoEnd()
    {
        TestMedia.Ensure();
        TestMedia.Run("-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=6", "-f", "lavfi", "-i", "sine=440:r=48000:d=1", "-f", "lavfi", "-i", "sine=880:r=48000:d=1",
            "-filter_complex", "[1]apad=whole_dur=4[long];[long][2]concat=n=2:v=0:a=1[sound]", "-map", "0:v", "-map", "[sound]",
            "-c:v", "mjpeg", "-c:a", "pcm_s16le", At("quiet.mkv"));
        using var player = new Player(At("quiet.mkv"));
        var (first, hole, second) = (player.Play(1.5), player.Play(2), player.Play(2));
        Assert.InRange(first, 99, 103);
        Assert.Equal(0, hole);
        Assert.InRange(second, 99, 103);
        Assert.Equal(0, player.Output.Resyncs);
    }

    /// <summary>Two recordings in one file, each on its own clock: played from its beginning all of it is heard, and then its end is known.</summary>
    [Theory]
    [InlineData("ts")]
    [InlineData("vob")]
    [InlineData("mpg")]
    public void JoinedRecordingsAreHeardToTheirEnd(string kind)
    {
        using var player = new Player(Joined(kind, [File.ReadAllBytes(Film("one." + kind)), File.ReadAllBytes(Film("two." + kind, sound: 3, picture: 4, hz: 880))]));
        Assert.InRange(player.Play(5.5), 499, 504);
        var read = player.Decoder.BytesRead;
        Assert.Equal(0, player.Play(3));
        Assert.Equal(read, player.Decoder.BytesRead);
        player.Seek(2.5);
        Assert.InRange(player.Play(0.3), 27, 30);
    }

    /// <summary>Entered at a place that both recordings have, a joined file may be read from the last one, whose end is not the file's: what follows by the
    /// place counted from the beginning is heard all the same, soon after.</summary>
    [Theory]
    [InlineData("vob", false)]
    [InlineData("vob", true)]
    [InlineData("mpg", false)]
    [InlineData("mpg", true)]
    public void AJoinedRecordingEnteredInItsMiddleIsHeardToItsEnd(string kind, bool wasHeard)
    {
        using var player = new Player(Joined(kind, [File.ReadAllBytes(Film("one." + kind, sound: 5, picture: 5, rate: "200k")),
            File.ReadAllBytes(Film("two." + kind, sound: 3.3, hz: 1000, rate: "200k"))]), atSeconds: wasHeard ? 0 : 2);
        if (wasHeard)
        {
            Assert.InRange(player.Play(9), 825, 835);
            player.Seek(2);
        }
        // From 2 s to 8.3 s, but for the wait after the first end.
        Assert.InRange(player.Play(3), 200, 300);
        Assert.InRange(player.Play(3.3), 325, 330);
    }

    private string Joined(string kind, byte[][] parts)
    {
        File.WriteAllBytes(At("joined." + kind), [.. parts.SelectMany(p => p)]);
        return At("joined." + kind);
    }

    [Fact]
    public void AFileThatGrowsIsHeardOnceItHasMore()
    {
        var whole = File.ReadAllBytes(Film("whole.ts", sound: 6));
        var cut = whole.Length / 2 / 188 * 188;
        File.WriteAllBytes(At("grows.ts"), whole[..cut]);
        using var player = new Player(At("grows.ts"));
        var heard = player.Play(4);
        Assert.InRange(heard, 200, 380);
        Assert.Equal(0, player.Play(0.2));
        using (var more = new FileStream(At("grows.ts"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            more.Write(whole.AsSpan(cut));
        Assert.InRange(player.Play(1), 85, 100);
    }

    /// <summary>A copy under way may have its whole size from the beginning: that it is written to says there may be more.</summary>
    [Theory]
    [InlineData("copied.ts")]
    [InlineData("copied.mpg")]
    [InlineData("copied.mkv")]
    public void ACopyThatHasItsWholeSizeFromTheBeginningIsHeardOnceItHasMore(string name)
    {
        var whole = File.ReadAllBytes(Film("whole" + Path.GetExtension(name), sound: 20, picture: 20));
        Copy(name, whole, whole.Length / 4);
        using var player = new Player(At(name));
        Assert.InRange(player.Play(8), 300, 700);
        Assert.Equal(0, player.Play(1));
        Copy(name, whole, whole.Length, at: DateTime.UtcNow.AddMinutes(1));
        Assert.InRange(player.Play(1), 70, 100);
        // No wait for what comes next was counted as a jump.
        Assert.InRange(player.Output.Resyncs, 0, 1);
    }

    /// <summary>Where the system says nothing of the writing, a seek asks the file all the same.</summary>
    [Theory]
    [InlineData("copied.ts", 0)]
    [InlineData("copied.mpg", 0)]
    [InlineData("copied.mkv", 0)]
    [InlineData("copied.ts", 7)]
    [InlineData("copied.mpg", 7)]
    [InlineData("copied.mkv", 7)]
    public void ASeekIsHeardWhateverWasBelievedOfThatPlace(string name, int from)
    {
        var whole = File.ReadAllBytes(Film("whole" + Path.GetExtension(name), sound: 20, picture: 20));
        var at = DateTime.UtcNow;
        Copy(name, whole, whole.Length / 4, at);
        using var player = new Player(At(name), from);
        // By the end of it the next ask is seconds away, or none is to come.
        _ = player.Play(from == 0 ? 8 : 4.5);
        Assert.Equal(0, player.Play(1));
        Copy(name, whole, whole.Length, at);
        foreach (var to in (double[])[12, 1, 15])
        {
            player.Seek(to);
            Assert.InRange(player.Play(0.5), 49, 50);
        }
    }

    // So much of a file's bytes, in a file that is as long as the whole.
    private void Copy(string name, byte[] whole, int bytes, DateTime? at = null)
    {
        using (var copy = new FileStream(At(name), FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite))
        {
            copy.SetLength(whole.Length);
            copy.Write(whole.AsSpan(0, bytes));
        }
        if (at is { } when)
            File.SetLastWriteTimeUtc(At(name), when);
    }

    /// <summary>A read that fails is no end: the file is asked as ever, and heard as soon as it reads again.</summary>
    [Fact]
    public async Task AReadThatFailedIsAskedForUntilItIsHeardAgain()
    {
        var bytes = await File.ReadAllBytesAsync(Film("far.ts", sound: 20, picture: 20));
        await using var share = new HeldShare("far.ts", bytes) { BreaksAt = bytes.Length / 4 };
        using var player = new Player(share.Url);
        Assert.InRange(player.Play(8), 300, 600);
        Assert.Contains("cannot be read from", player.Decoder.Problem, StringComparison.Ordinal);
        Assert.Equal(0, player.Play(4));
        share.BreaksAt = int.MaxValue;
        Assert.InRange(player.Play(0.5), 40, 50);
        Assert.Equal("", player.Decoder.Problem);
    }

    [Fact]
    public void TheNullOutputStaysBesideTheTimelineAndAsksNothing()
    {
        var clock = new ManualClock(5_000_000_000);
        using var decoder = new FfmpegAudioDecoder(Film("film.mpg"));
        using var output = AudioOut.OpenNullPulled("no sound card", clock);
        var anchor = new TimelineAnchor(0, clock.NowNs, 1, true);
        output.Play(decoder, new AnchorTimeline(() => anchor));
        void Steps(int n)
        {
            for (var i = 0; i < n; i++)
            {
                output.Service();
                clock.Advance(StepNs);
            }
        }
        Steps(250);
        var (fed, read) = (output.FramesFed, decoder.BytesRead);
        Assert.InRange(fed, 96_000, 97_200);
        Steps(100);
        // A step so late that its frames are passed by a seek, twice: the first finds nothing beyond the end that was heard, the next asks nothing.
        clock.Advance(Ns(0.2));
        Steps(10);
        var once = decoder.BytesRead;
        Assert.NotEqual(read, once);
        clock.Advance(Ns(0.2));
        Steps(50);
        Assert.Equal(once, decoder.BytesRead);
        Assert.Equal(clock.NowNs - StepNs - 5_000_000_000, output.AudioClockNs);
        Assert.Equal(0, output.Resyncs);
        anchor = anchor.Seek(Ns(1), clock.NowNs);
        var before = output.FramesFed;
        Steps(21);
        Assert.Equal(20 * AudioOut.BlockFrames, output.FramesFed - before);
        Assert.Equal(1, output.Resyncs);
    }

    [Fact]
    public void TheNullOutputIsPutBesideTheTimelineAtAPlaceWithNoSound()
    {
        var clock = new ManualClock(5_000_000_000);
        using var decoder = new FfmpegAudioDecoder(Film("film.mkv"));
        using var output = AudioOut.OpenNullPulled("no sound card", clock);
        var anchor = new TimelineAnchor(0, clock.NowNs, 1, true);
        output.Play(decoder, new AnchorTimeline(() => anchor));
        void Step()
        {
            output.Service();
            Assert.Equal(anchor.MediaAt(clock.NowNs), output.AudioClockNs);
            clock.Advance(StepNs);
        }
        for (var i = 0; i < 100; i++)
            Step();
        anchor = anchor.Seek(Ns(4), clock.NowNs);
        for (var i = 0; i < 50; i++)
            Step();
        // Two moves, each too small to be a jump, and both together more than is steered away.
        anchor = anchor.Seek(anchor.MediaAt(clock.NowNs) + Ns(0.04), clock.NowNs);
        output.Service();
        clock.Advance(StepNs);
        anchor = anchor.Seek(anchor.MediaAt(clock.NowNs) + Ns(0.04), clock.NowNs);
        for (var i = 0; i < 50; i++)
            Step();
    }

    [Fact]
    public void AStepAllocatesNothingWhetherItSoundsOrWaits()
    {
        using var player = new Player(Film("film.mpg"));
        _ = player.Play(1);
        var before = Allocations.Start();
        var heard = player.Play(0.5);
        Assert.Equal(0, Allocations.Since(before));
        Assert.Equal(50, heard);
        _ = player.Play(1.5);
        before = Allocations.Start();
        heard = player.Play(1);
        Assert.Equal(0, Allocations.Since(before));
        Assert.Equal(0, heard);
    }
}
