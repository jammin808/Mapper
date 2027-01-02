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
    internal sealed class Player : IDisposable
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

    /// <summary>A share that reads quickly and takes so long over every ask for a file by its path. Answers how many asks there were.</summary>
    private static Func<int> Slow(Player player, double seconds)
    {
        var asks = 0;
        player.Decoder.WriteTimes = path =>
        {
            asks++;
            player.Clock.Advance(Ns(seconds));
            return File.GetLastWriteTimeUtc(path);
        };
        return () => asks;
    }

    /// <summary>No sound waits for what a share takes long over: a step that is late is off the timeline, and the one after it would be late again.</summary>
    [Theory]
    [InlineData(0.08)]
    [InlineData(1.5)]
    public void NothingIsAskedForByItsPathOnTheWayToSound(double seconds)
    {
        using var player = new Player(Film("film.mkv", sound: 6));
        var asks = Slow(player, seconds);
        Assert.Equal(100, player.Play(1));
        player.Seek(3);
        Assert.Equal(100, player.Play(1));
        player.Anchor = player.Anchor.Pause(player.Clock.NowNs);
        _ = player.Play(0.1);
        player.Anchor = player.Anchor.Resume(player.Clock.NowNs);
        Assert.Equal(50, player.Play(0.5));
        // A step that comes late is one resync.
        player.Clock.Advance(Ns(0.2));
        Assert.Equal(50, player.Play(0.5));
        Assert.Equal((0, 2L), (asks(), player.Output.Resyncs));
    }

    /// <summary>An end that a loop leaves at once, or up to a quarter of a second later, is passed each time round: the file is not asked for by its path
    /// there.</summary>
    [Theory]
    [InlineData(2.0)]
    [InlineData(2.04)]
    [InlineData(2.25)]
    public void ALoopThatEndsWhereItsSoundEndsLooksAtNothing(double length)
    {
        using var player = new Player(Film("film.mkv"));
        var asks = Slow(player, 1.5);
        for (var round = 1; round <= 5; round++)
        {
            Assert.InRange(player.Play(length), 200, 203);
            player.Seek(0);
        }
        Assert.Equal((0, 5L), (asks(), player.Output.Resyncs + 1));
    }

    /// <summary>A seek back out of the end waits for a look under way, so a share that is slow to answer is asked ever so often and no more.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.08)]
    [InlineData(1.5)]
    public void ALookTakesASmallPartOfTheWait(double seconds)
    {
        using var player = new Player(Film("film.mkv", sound: 2));
        _ = player.Play(2);
        var asks = Slow(player, seconds);
        var began = player.Clock.NowNs;
        Assert.InRange(player.Play(120), 0, 3);
        Assert.InRange(asks(), 3, 120 * 20);
        Assert.InRange((asks() - 1) * Ns(seconds), 0, (player.Clock.NowNs - began) / 20);
        // It begins anew with each wait: a loop round that waits for less than that meets no look.
        for (var round = 0; seconds > 0 && round < 3; round++)
        {
            player.Seek(1);
            var before = asks();
            Assert.InRange(player.Play(1 + seconds * 19), 100, 103);
            Assert.Equal(before, asks());
        }
    }

    /// <summary>A place that is asked about again and again while the output waits is looked at all the same: an ask that gives nothing begins no wait anew.
    /// </summary>
    [Fact]
    public void AnAskThatGivesNothingPutsNoLookOff()
    {
        using var player = new Player(Film("film.mkv"), atSeconds: 2.5);
        var asks = Slow(player, 0.08);
        Assert.Equal(0, player.Play(0.25));
        Assert.Equal(0, asks());
        Assert.Equal(0, player.Play(0.1));
        Assert.Equal(1, asks());
    }

    /// <summary>A silence that a seek ended is no sign that the file has more: its end is asked about once more, and then no more.</summary>
    [Fact]
    public void ASilenceThatASeekEndedSaysNothingOfTheFile()
    {
        using var player = new Player(Film("film.mkv"));
        _ = player.Play(3);
        player.Seek(4);
        Assert.Equal(0, player.Play(1));
        player.Seek(1);
        Assert.InRange(player.Play(1.2), 100, 103);
        var asks = 0;
        for (var i = 0; i < 300; i++)
        {
            var read = player.Decoder.BytesRead;
            _ = player.Play(0.01);
            asks += player.Decoder.BytesRead == read ? 0 : 1;
        }
        Assert.InRange(asks, 0, 1);
    }

    /// <summary>A copy on a quick disk that has its whole size from its beginning: the time it was written is looked at soon, once an ask has found that the
    /// end was none.</summary>
    [Theory]
    [InlineData("copied.ts")]
    [InlineData("copied.mkv")]
    public void ACopyOnAQuickDiskIsHeardAtOnceWhenThereIsMore(string name)
    {
        var whole = File.ReadAllBytes(Film("whole" + Path.GetExtension(name), sound: 20, picture: 20));
        var written = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var part = whole.Length / 10;
        Copy(name, whole, 2 * part, written);
        using var player = new Player(At(name));
        var silences = new List<int>();
        for (var n = 2; n < 8; n++)
        {
            while (player.Play(0.01) == 1)
            {
                // It sounds.
            }
            Assert.Equal(0, player.Play(0.07));
            Copy(name, whole, (n + 1) * part, written.AddSeconds(n));
            var silent = 0;
            while (silent < 100 && player.Play(0.01) == 0)
                silent++;
            silences.Add(silent);
        }
        Assert.InRange(silences[0], 0, 30);
        Assert.All(silences.Skip(1), silent => Assert.InRange(silent, 0, 10));
    }

    /// <summary>What is written after the last ask that gave nothing and before the first look at the file is heard.</summary>
    [Theory]
    [InlineData("copied.ts")]
    [InlineData("copied.mkv")]
    public void WhatIsWrittenBeforeTheFirstLookIsHeard(string name)
    {
        var whole = File.ReadAllBytes(Film("whole" + Path.GetExtension(name), sound: 20, picture: 20));
        Copy(name, whole, whole.Length / 4);
        using var player = new Player(At(name));
        var asks = Slow(player, 0);
        while (player.Play(0.01) == 1)
        {
            // It sounds.
        }
        // The one ask that tells an end from a stop.
        var read = player.Decoder.BytesRead;
        for (var i = 0; i < 20 && player.Decoder.BytesRead == read; i++)
            _ = player.Play(0.01);
        Assert.NotEqual(read, player.Decoder.BytesRead);
        Assert.Equal(0, asks());
        Copy(name, whole, whole.Length);
        Assert.InRange(player.Play(0.3), 20, 30);
    }

    /// <summary>So it is where the timeline was put past a sound that had been heard to its end: that end is no longer one.</summary>
    [Fact]
    public void WhatIsWrittenBeforeTheFirstLookIsHeardPastTheEndThatWasKnown()
    {
        var whole = File.ReadAllBytes(Film("whole.ts", sound: 20, picture: 20));
        var half = whole.Length / 2 / 188 * 188;
        File.WriteAllBytes(At("grows.ts"), whole[..half]);
        double end;
        using (var first = new Player(At("grows.ts")))
            end = first.Play(12) / 100.0;
        using var player = new Player(At("grows.ts"));
        var asks = Slow(player, 0);
        // The file is read to its end, and its last blocks are still to be played.
        _ = player.Play(end - 0.02);
        player.Seek(12);
        Assert.InRange(player.Play(0.02), 0, 1);
        Assert.Equal(0, asks());
        using (var more = new FileStream(At("grows.ts"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            more.Write(whole.AsSpan(half));
        _ = player.Play(0.5);
        Assert.Equal(100, player.Play(1));
    }

    /// <summary>A copy that has its whole size from its beginning, on a share slow to say when a file was written: once one silence has ended in sound, each
    /// that follows ends soon after there is more.</summary>
    [Theory]
    [InlineData("copied.ts", 0.02)]
    [InlineData("copied.ts", 0.08)]
    [InlineData("copied.ts", 0.3)]
    [InlineData("copied.ts", 1.5)]
    [InlineData("copied.mkv", 0.08)]
    [InlineData("copied.mkv", 0.3)]
    public void ACopyCaughtUpWithTimeAfterTimeIsHeardSoonAfterThereIsMore(string name, double slow)
    {
        var whole = File.ReadAllBytes(Film("whole" + Path.GetExtension(name), sound: 60, picture: 60));
        var written = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        // Every three seconds it is written to for three seconds of the file, which the player has come to the end of after one and a half.
        var part = whole.Length / 40;
        Copy(name, whole, part, written);
        using var player = new Player(At(name));
        _ = Slow(player, slow);
        var wrote = player.Clock.NowNs;
        var late = new List<long>();
        var silent = false;
        for (var n = 1; n < 20;)
        {
            if (player.Clock.NowNs - wrote >= Ns(3))
            {
                wrote += Ns(3);
                Copy(name, whole, part * (2 * n + 1), written.AddSeconds(3 * n));
                n++;
            }
            var heard = player.Play(0.01) == 1;
            // A gap while there is sound, where the player had caught up with the last of it, is no silence that a write ended.
            if (heard && silent && player.Clock.NowNs - wrote < Ns(1.2))
                late.Add((player.Clock.NowNs - wrote) / 1_000_000);
            silent = !heard;
        }
        Assert.InRange(late.Count, 14, 20);
        // A quarter of a second between two asks, and a place may be passed while the player is on its way to it.
        Assert.All(late.Skip(1), ms => Assert.InRange(ms, 0, 300));
    }

    /// <summary>A player that catches up with the writer, time after time, is heard again soon after there is more.</summary>
    [Theory]
    [InlineData("grows.ts", 0.0, 0.0, 0.07, 0.15)]
    [InlineData("grows.mkv", 0.0, 0.0, 0.07, 0.15)]
    [InlineData("grows.mpg", 0.0, 0.0, 0.07, 0.15)]
    [InlineData("grows.ts", 1.0, 0.0, 0.07, 0.15)]
    // And where the system answers slowly for the file's path, its size tells.
    [InlineData("grows.mkv", 0.0, 0.08, 0.07, 0.15)]
    // The place is asked about a few times in so long a wait, with nothing to hear: those asks put none off that a write makes.
    [InlineData("grows.ts", 0.0, 0.08, 0.85, 0.85)]
    [InlineData("grows.mkv", 0.0, 0.08, 0.85, 0.85)]
    public void EachPlaceThePlayerCatchesUpWithTheWriterIsHeardSoonAfterThereIsMore(string name, double from, double slow, double even, double odd)
    {
        var whole = File.ReadAllBytes(Film("whole" + Path.GetExtension(name), sound: 20, picture: 20));
        var part = whole.Length / 10;
        File.WriteAllBytes(At(name), whole[..(2 * part)]);
        using var player = new Player(At(name), from);
        _ = Slow(player, slow);
        for (var n = 2; n < 7; n++)
        {
            while (player.Play(0.01) == 1)
            {
                // It sounds.
            }
            // Silent for so long as the writer is behind.
            Assert.Equal(0, player.Play(n % 2 == 0 ? even : odd));
            using (var more = new FileStream(At(name), FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                more.Write(whole.AsSpan(n * part, part));
            var silent = 0;
            while (silent < 100 && player.Play(0.01) == 0)
                silent++;
            Assert.InRange(silent, 0, 10);
        }
    }

    /// <summary>A film still being written whose sound has ended already: each look finds it written to, and it is asked four times a second at most.</summary>
    [Fact]
    public void AFileThatGoesOnGrowingAndGivesNothingIsAskedNoMoreThanFourTimesASecond()
    {
        var whole = File.ReadAllBytes(Film("whole.mkv", sound: 2, picture: 20));
        var cut = whole.Length / 5;
        File.WriteAllBytes(At("grows.mkv"), whole[..cut]);
        using var player = new Player(At("grows.mkv"));
        _ = player.Play(2);
        var asks = 0;
        using var writer = new FileStream(At("grows.mkv"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        for (var i = 0; i < 600; i++)
        {
            if (i % 5 == 0)
            {
                writer.Write(whole.AsSpan(cut + i / 5 * 1000, 1000));
                writer.Flush();
            }
            var read = player.Decoder.BytesRead;
            _ = player.Play(0.01);
            asks += player.Decoder.BytesRead == read ? 0 : 1;
        }
        Assert.InRange(asks, 10, 28);
    }

    /// <summary>How many steps of so long a play read the file.</summary>
    private static int Asks(Player player, double seconds)
    {
        var asks = 0;
        for (var i = 0; i < (int)Math.Round(seconds * 100); i++)
        {
            var read = player.Decoder.BytesRead;
            _ = player.Play(0.01);
            asks += player.Decoder.BytesRead == read ? 0 : 1;
        }
        return asks;
    }

    /// <summary>A share that once does not say when the file was written, or for a moment finds none by its path, says nothing of a writing: the sound that
    /// ended long ago is asked for no more.</summary>
    [Theory]
    [InlineData("film.mpg", true)]
    [InlineData("film.mkv", true)]
    [InlineData("film.mkv", false)]
    public void AnAnswerThatFailsIsNoWriting(string name, bool error)
    {
        using var player = new Player(Film(name));
        var fails = 0;
        player.Decoder.WriteTimes = path =>
        {
            player.Clock.Advance(Ns(0.04));
            if (fails == 0)
                return File.GetLastWriteTimeUtc(path);
            fails--;
            return error ? throw new IOException("the network name is no longer available") : File.GetLastWriteTimeUtc(path + ".none");
        };
        _ = player.Play(20);
        Assert.Equal(0, Asks(player, 10));
        fails = 1;
        Assert.Equal((0, 0), (Asks(player, 20), fails));
    }

    /// <summary>A silence the timeline was paused in was as long as the timeline ran in it: the sound's end after it is asked about no longer than that
    /// makes it.</summary>
    [Theory]
    [InlineData("grows.mpg", 0)]
    [InlineData("grows.mpg", 300)]
    [InlineData("grows.mkv", 300)]
    public void APauseIsNoPartOfASilence(string name, double paused)
    {
        var whole = File.ReadAllBytes(Film("whole" + Path.GetExtension(name), sound: 8, picture: 12));
        File.WriteAllBytes(At(name), whole[..(whole.Length / 4)]);
        using var player = new Player(At(name));
        _ = Slow(player, 0.04);
        while (player.Play(0.01) == 1)
        {
            // It sounds.
        }
        _ = player.Play(0.5);
        player.Anchor = player.Anchor.Pause(player.Clock.NowNs);
        _ = player.Play(0.1);
        player.Clock.Advance(Ns(paused));
        _ = player.Play(0.1);
        using (var more = new FileStream(At(name), FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            more.Write(whole.AsSpan(whole.Length / 4));
        player.Anchor = player.Anchor.Resume(player.Clock.NowNs);
        Assert.InRange(player.Play(8), 100, 700);
        // Four times a second at most for as long as the silence is like the one before, and then ever more rarely.
        Assert.InRange(Asks(player, 60), 0, 12);
    }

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
        // A step so late that its frames are passed by a seek, twice: the first finds nothing beyond the end that was heard, the next asks nothing. Between
        // them the file's size and its time are looked at for the first time.
        clock.Advance(Ns(0.2));
        Steps(40);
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
