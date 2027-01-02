using System.Globalization;
using PlayMap.Media.Audio;

namespace PlayMap.Media.Tests.Audio;

/// <summary>Sound that breaks off: a copy that stopped, a place the drive cannot read, a share that went away. The output asks for more of it, soon at
/// first and as often as it costs nothing, and ever more seldom where each ask reads much of the file. Each step is at an instant the test sets.</summary>
public sealed class SoundBreakTests : SoundBreaks
{
    /// <summary>Most of what asks may read for each second the output waits: fifty megabytes.</summary>
    private const long ASecond = 50_000_000;

    /// <summary>In two minutes beyond the break the file is read at a few hundred instants, where sixteen asks a second would be two thousand, and what
    /// was said of it stands.</summary>
    [Theory]
    [InlineData("zeros.flac", true)]
    [InlineData("zeros.wma", true)]
    [InlineData("zeros.nut", true)]
    [InlineData("zeros.ogv", true)]
    [InlineData("cut.flac", false)]
    [InlineData("cut.aiff", false)]
    public void ABreakIsNotReadToWithoutEnd(string name, bool zeros)
    {
        var whole = Sound(name, seconds: 12);
        using var player = new SoundEndTests.Player(Broken(name, whole, 0.5, zeros));
        Assert.InRange(player.Play(14), 450, 1000);
        var said = player.Decoder.Problem;
        Assert.Contains(name, said, StringComparison.Ordinal);
        Assert.InRange(Asks(player, 120), 0, 500);
        Assert.Same(said, player.Decoder.Problem);
    }

    /// <summary>Asks that read tens of megabytes each leave so much time between them that they read no more than fifty megabytes a second.</summary>
    [Fact]
    public void ABreakFarIntoALargeFileIsReadToSeldom()
    {
        var whole = Sound("large.flac", seconds: 60);
        using var player = new SoundEndTests.Player(Broken("large.flac", whole, 0.5, zeros: true), atSeconds: 24);
        Assert.InRange(player.Play(10), 300, 900);
        var read = player.Decoder.BytesRead;
        Assert.Equal(0, player.Play(120));
        Assert.InRange(player.Decoder.BytesRead - read, 0, 120 * ASecond);
    }

    /// <summary>Several seconds in a file's middle that cannot be read, and the sound after them: it is heard within a second and a half of the place
    /// they end at, though an ask that lands close behind them may yet find no way in.</summary>
    [Theory]
    [InlineData("sound.flac", 0.05)]
    [InlineData("sound.flac", 0.15)]
    [InlineData("film.ts", 0.05)]
    [InlineData("film.ts", 0.15)]
    public async Task SoundBeyondAPlaceThatCannotBeReadIsHeardSoon(string name, double share)
    {
        const int seconds = 100;
        var whole = Sound(name, seconds);
        await using var on = new SoundProblemTests.Share(name, whole) { BreaksAt = (int)(whole.Length * 0.4), GoesOnAt = (int)(whole.Length * (0.4 + share)) };
        using var player = new SoundEndTests.Player(on.Url, atSeconds: 30);
        Assert.InRange(player.Play(10 + seconds * share - 1), 800, 1100);
        Assert.InRange(SilentFor(player), 0, 1 + 1.5);
        Assert.Equal(100, player.Play(1));
        Assert.Equal("", player.Decoder.Problem);
    }

    /// <summary>In a long FLAC some of the asks that land behind a place that cannot be read find no way in: the next is made at once, so wherever the place
    /// is the sound is heard soon after it ends.</summary>
    [Fact]
    public async Task AnAskThatFailsCloseBehindTheDamageIsMadeAgainAtOnce()
    {
        const int seconds = 150;
        var whole = Sound("sound.flac", seconds);
        var late = new List<double>();
        foreach (var at in (double[])[51.3, 85.2, 107.8])
        {
            await using var on = new SoundProblemTests.Share("sound.flac", whole)
            {
                BreaksAt = (int)(whole.Length * at / seconds),
                GoesOnAt = (int)(whole.Length * (at + 4) / seconds),
            };
            using var player = new SoundEndTests.Player(on.Url, at - 1);
            _ = player.Play(4.5);
            late.Add(SilentFor(player) - 0.5);
        }
        Assert.True(late.Max() <= 0.8, string.Join(' ', late.Select(l => l.ToString("0.00", CultureInfo.InvariantCulture))));
    }

    /// <summary>How many asks read of the file while it plays so long without a sound.</summary>
    private static int Asks(SoundEndTests.Player player, int seconds)
    {
        var (asks, read) = (0, player.Decoder.BytesRead);
        for (var i = 0; i < seconds * 100; i++)
        {
            Assert.Equal(0, player.Play(0.01));
            asks += player.Decoder.BytesRead == read ? 0 : 1;
            read = player.Decoder.BytesRead;
        }
        return asks;
    }

    /// <summary>A seek back to what can be read is heard at once, whatever the silence it ends was: of a file cut short too.</summary>
    [Theory]
    [InlineData("cut.flac", 0.35)]
    [InlineData("cut.flac", 3)]
    [InlineData("cut.aiff", 0.35)]
    public void ASeekOutOfABreakWaitsForNoAnswer(string name, double after)
    {
        using var player = new SoundEndTests.Player(Broken(name, Sound(name, seconds: 12), 0.5, zeros: false), atSeconds: 4);
        var left = 0;
        while (player.Play(0.01) > 0 || player.Decoder.Problem.Length == 0)
            Assert.InRange(++left, 0, 400);
        var asked = 0;
        player.Decoder.WriteTimes = path =>
        {
            asked++;
            player.Clock.Advance(20_000_000_000);
            return File.GetLastWriteTimeUtc(path);
        };
        Assert.Equal(0, player.Play(after));
        player.Seek(1);
        Assert.Equal((100, 0), (player.Play(1), asked));
    }

    /// <summary>A file copied at its whole size, and one that grows, is heard at the next ask, which an ask of some megabytes comes to within a
    /// sixty-fourth of the silence.</summary>
    [Theory]
    [InlineData("zeros.flac", true)]
    [InlineData("cut.flac", false)]
    public void AFileCopiedOnIsHeardSoon(string name, bool zeros)
    {
        var whole = Sound(name, seconds: 60);
        using var player = new SoundEndTests.Player(Broken(name, whole, 0.5, zeros), atSeconds: 28);
        _ = player.Play(18);
        Assert.Equal(0, player.Play(0.5));
        using (var on = new FileStream(At(name), FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            on.Write(whole);
        File.SetLastWriteTimeUtc(At(name), DateTime.UtcNow.AddMinutes(1));
        _ = player.Play(0.4);
        Assert.Equal(50, player.Play(0.5));
        Assert.Equal("", player.Decoder.Problem);
    }

    /// <summary>A jump asks at once: back to the sound, on beyond the break, and back again.</summary>
    [Fact]
    public void AJumpAsksAtOnce()
    {
        using var player = new SoundEndTests.Player(Broken("zeros.flac", Sound("zeros.flac", seconds: 30), 0.5, zeros: true), atSeconds: 13);
        _ = player.Play(12);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(0, player.Play(1));
            player.Seek(2);
            Assert.Equal(50, player.Play(0.5));
            Assert.Equal("", player.Decoder.Problem);
            var read = player.Decoder.BytesRead;
            player.Seek(20 + i);
            _ = player.Play(0.02);
            Assert.NotEqual(read, player.Decoder.BytesRead);
            Assert.NotEqual("", player.Decoder.Problem);
        }
    }

    /// <summary>A damaged place inside a film leaves a silence no longer than itself and what the last ask cost; the sound beyond it is heard.</summary>
    [Theory]
    [InlineData("film.ogv", 0.2)]
    [InlineData("film.ts", 0.2)]
    [InlineData("film.nut", 0.2)]
    public void SoundBeyondADamagedPlaceIsHeard(string name, double late)
    {
        var bytes = Sound(name, seconds: 30);
        Array.Clear(bytes, bytes.Length / 2, bytes.Length / 10);
        File.WriteAllBytes(At(name), bytes);
        using var player = new SoundEndTests.Player(At(name), atSeconds: 10);
        // Ten seconds of it before and nine after, and three of damage.
        Assert.InRange(player.Play(19.5), (int)((19.5 - 3.5 - late) * 100), 1800);
        Assert.Equal(50, player.Play(0.5));
    }
}
