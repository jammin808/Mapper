namespace PlayMap.Media.Tests.Audio;

/// <summary>A share that goes away and comes back: the sound is heard again as soon as it is there, and nothing waits for what the share is slow to say.</summary>
public sealed class SoundShareBackTests : SoundBreaks
{
    /// <summary>A share that answers for the file's beginning and not for the place the sound is at costs what the way to there reads: it is heard again
    /// no later than it was silent for.</summary>
    [Theory]
    [InlineData("film.ts", 1)]
    [InlineData("sound.flac", 1)]
    [InlineData("sound.flac", 4)]
    public async Task APlaceThatCanBeReadAgainIsHeardNoLaterThanItWasSilentFor(string name, double gone)
    {
        var whole = Sound(name, seconds: 30);
        await using var share = new SoundProblemTests.Share(name, whole) { BreaksAt = (int)(whole.Length * 0.3) };
        using var player = new SoundEndTests.Player(share.Url, atSeconds: 5);
        var left = 0;
        while (player.Play(0.1) > 0 || player.Decoder.Problem.Length == 0)
            Assert.InRange(++left, 0, 100);
        _ = player.Play(gone);
        share.BreaksAt = int.MaxValue;
        _ = player.Play(gone + 0.3);
        Assert.Equal(100, player.Play(1));
    }

    /// <summary>A share that went away is heard within a fifth of a second of its coming back, however long it was gone.</summary>
    [Theory]
    [InlineData("sound.mp3", 0.3)]
    [InlineData("sound.mp3", 9)]
    [InlineData("sound.flac", 0.3)]
    [InlineData("sound.flac", 4)]
    [InlineData("film.ts", 0.3)]
    [InlineData("film.ts", 4)]
    public async Task AShareThatComesBackIsHeardAtOnce(string name, double gone)
    {
        var whole = Sound(name, seconds: 20);
        await using var share = new SoundProblemTests.Share(name, whole) { BreaksAt = (int)(whole.Length * 0.2) };
        using var player = new SoundEndTests.Player(share.Url);
        var left = 0;
        while (player.Play(0.1) > 0 || player.Decoder.Problem.Length == 0)
            Assert.InRange(++left, 0, 100);
        // Gone altogether: nothing of the file is answered for any more.
        share.BreaksAt = 0;
        Assert.Equal(0, player.Play(gone));
        Assert.Contains("cannot be read", player.Decoder.Problem, StringComparison.Ordinal);
        share.BreaksAt = int.MaxValue;
        _ = player.Play(0.2);
        Assert.Equal(100, player.Play(1));
        Assert.Equal("", player.Decoder.Problem);
    }

    /// <summary>A share that is gone for a while may hold whoever asks it when the file was written for far longer than it is gone: the sound comes back with
    /// the share all the same, where the timeline is then, and a person's seek in the silence is served on the next step.</summary>
    [Theory]
    [InlineData("sound.mp3", 2, 0.4, false)]
    [InlineData("sound.mp3", 20, 1, false)]
    [InlineData("sound.mp3", 2, 1, true)]
    [InlineData("sound.flac", 2, 0.4, false)]
    [InlineData("sound.flac", 2, 1, true)]
    [InlineData("film.ts", 2, 0.4, false)]
    [InlineData("film.ts", 20, 1, true)]
    public async Task AShareThatIsSlowToSayWhenAFileWasWrittenIsHeardAsItComesBack(string name, double answers, double gone, bool seeks)
    {
        var whole = Sound(name, seconds: 30);
        await using var share = new SoundProblemTests.Share(name, whole) { BreaksAt = (int)(whole.Length * 0.2) };
        using var player = new SoundEndTests.Player(share.Url);
        var left = 0;
        while (player.Play(0.01) > 0 || player.Decoder.Problem.Length == 0)
            Assert.InRange(++left, 0, 1000);
        share.BreaksAt = 0;
        var began = player.Clock.NowNs;
        // What happens while the output plays on, and while the system holds an answer.
        void Happens()
        {
            var since = (player.Clock.NowNs - began) / 1e9;
            if (since >= gone)
                share.BreaksAt = int.MaxValue;
            if (since < 0.35 || !seeks)
                return;
            player.Seek(2);
            seeks = false;
        }
        player.Decoder.WriteTimes = _ =>
        {
            for (var i = 0; i < answers * 100; i++)
            {
                player.Clock.Advance(10_000_000);
                Happens();
            }
            return new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        };
        while (player.Play(0.01) == 0)
        {
            Assert.InRange(++left, 0, 5000);
            Happens();
        }
        Assert.InRange((player.Clock.NowNs - began) / 1e9, gone, gone + 0.2);
        Assert.Equal(100, player.Play(1));
        Assert.Equal("", player.Decoder.Problem);
    }

    /// <summary>A share that was gone for a moment says nothing of how soon its file may be asked about: a clip whose sound ends shortly before its loop
    /// begins at its loop, though the share takes long to say when the file was written.</summary>
    [Theory]
    [InlineData("sound.wav", 0.15)]
    [InlineData("sound.wav", 0.25)]
    [InlineData("sound.flac", 0.15)]
    [InlineData("film.ts", 0.25)]
    public async Task ALoopAfterADropOutThatIsOverWaitsForNoAnswer(string name, double after)
    {
        await using var share = new SoundProblemTests.Share(name, Sound(name, seconds: 12)) { BreaksAt = int.MaxValue };
        using var player = new SoundEndTests.Player(share.Url, atSeconds: 8);
        var asked = 0;
        player.Decoder.WriteTimes = _ =>
        {
            asked++;
            player.Clock.Advance(2_000_000_000);
            return new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        };
        Assert.Equal(100, player.Play(1));
        share.BreaksAt = 0;
        player.Seek(5);
        Assert.InRange(player.Play(0.4), 0, 2);
        share.BreaksAt = int.MaxValue;
        Assert.InRange(player.Play(1), 80, 100);
        player.Seek(10);
        Assert.InRange(player.Play(2 + after), 195, 210);
        player.Seek(0);
        Assert.Equal((100, 0), (player.Play(1), asked));
    }

    /// <summary>A share comes back in the part of a film that has no sound any more: an ask gives nothing then, and from there on the file is looked at as in
    /// any silence, but for its time no sooner than in one that begins there.</summary>
    [Fact]
    public async Task ASilenceThatIsNoBreakAnyMoreIsLookedAtAsIfItBeganThere()
    {
        TestMedia.Ensure();
        TestMedia.Run("-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=20", "-f", "lavfi", "-i", "sine=440:r=48000:d=6", "-c:v", "mpeg2video", "-c:a", "mp2", At("film.ts"));
        var whole = File.ReadAllBytes(At("film.ts"));
        await using var share = new SoundProblemTests.Share("film.ts", whole) { BreaksAt = (int)(whole.Length * 0.25) };
        using var player = new SoundEndTests.Player(share.Url, atSeconds: 2);
        var looks = new List<long>();
        player.Decoder.WriteTimes = _ =>
        {
            looks.Add(player.Clock.NowNs);
            return new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        };
        var left = 0;
        while (player.Play(0.01) > 0 || player.Decoder.Problem.Length == 0)
            Assert.InRange(++left, 0, 400);
        Assert.Equal(0, player.Play(4));
        Assert.Empty(looks);
        share.BreaksAt = int.MaxValue;
        while (player.Decoder.Problem.Length > 0)
        {
            Assert.Equal(0, player.Play(0.01));
            Assert.InRange(++left, 0, 1000);
        }
        var back = player.Clock.NowNs;
        Assert.Equal(0, player.Play(2));
        Assert.NotEmpty(looks);
        Assert.InRange(looks[0] - back, 280_000_000, 320_000_000);
        player.Seek(3);
        Assert.Equal(50, player.Play(0.5));
    }
}
