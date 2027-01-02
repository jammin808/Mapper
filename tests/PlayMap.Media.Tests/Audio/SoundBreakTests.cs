using System.Globalization;
using PlayMap.Media.Audio;

namespace PlayMap.Media.Tests.Audio;

/// <summary>Sound that breaks off: a copy that stopped, a place the drive cannot read, a share that went away. The output asks for more of it, soon at
/// first and as often as it costs nothing, and ever more seldom where each ask reads much of the file. Each step is at an instant the test sets.</summary>
public sealed class SoundBreakTests : IDisposable
{
    /// <summary>Most of what asks may read for each second the output waits: fifty megabytes.</summary>
    private const long ASecond = 50_000_000;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-sound-break-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string At(string name) => Path.Combine(_folder.FullName, name);

    /// <summary>So many seconds of a tone under noise, which no coder makes small.</summary>
    private byte[] Sound(string name, int seconds)
    {
        TestMedia.Ensure();
        string[] tone = ["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture,
            $"aevalsrc=0.3*sin(2*PI*330*t)+0.2*(random(0)-0.5)|0.3*sin(2*PI*330*t)+0.2*(random(1)-0.5):s=48000:d={seconds}")];
        string[] picture = ["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"testsrc2=s=320x180:r=25:d={seconds}")];
        TestMedia.Run(Path.GetExtension(name) switch
        {
            ".nut" => [.. picture, .. tone, "-c:v", "mjpeg", "-q:v", "5", "-c:a", "pcm_s16le", At("whole" + name)],
            ".ogv" => [.. picture, .. tone, "-c:v", "libtheora", "-b:v", "2M", "-c:a", "libvorbis", At("whole" + name)],
            ".ts" => [.. picture, .. tone, "-c:v", "mpeg2video", "-c:a", "mp2", At("whole" + name)],
            _ => [.. tone, At("whole" + name)],
        });
        return File.ReadAllBytes(At("whole" + name));
    }

    /// <summary>A file whose sound goes so far and no further, though it is as long as the whole one where <paramref name="zeros"/> fill it up.</summary>
    private string Broken(string name, byte[] whole, double share, bool zeros)
    {
        var bytes = whole[..(int)(whole.Length * share)];
        if (zeros)
            Array.Resize(ref bytes, whole.Length);
        File.WriteAllBytes(At(name), bytes);
        return At(name);
    }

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

    /// <summary>A place that cannot be read for a while, where the file's beginning can: each ask reads the way to there and is made seldom, yet the
    /// sound is heard within half a second of the place's coming back.</summary>
    [Theory]
    [InlineData("sound.flac", 2)]
    [InlineData("sound.flac", 15)]
    [InlineData("film.ts", 2)]
    [InlineData("film.ts", 15)]
    public async Task APlaceThatComesBackIsHeardWithinHalfASecond(string name, double gone)
    {
        var whole = Sound(name, seconds: 100);
        await using var share = new SoundProblemTests.Share(name, whole) { BreaksAt = (int)(whole.Length * 0.4) };
        using var player = new SoundEndTests.Player(share.Url, atSeconds: 36);
        var left = 0;
        while (player.Play(0.1) > 0 || player.Decoder.Problem.Length == 0)
            Assert.InRange(++left, 0, 100);
        Assert.Equal(0, player.Play(gone));
        share.BreaksAt = int.MaxValue;
        Assert.InRange(SilentFor(player), 0, 0.5);
        Assert.Equal(100, player.Play(1));
        Assert.Equal("", player.Decoder.Problem);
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

    /// <summary>How long it is until sound is heard, in seconds.</summary>
    private static double SilentFor(SoundEndTests.Player player)
    {
        var blocks = 0;
        while (player.Play(0.01) == 0)
            Assert.InRange(++blocks, 0, 3000);
        return blocks / 100.0;
    }

    /// <summary>A share that went away is heard within a fifth of a second of its coming back, however long it was gone.</summary>
    [Theory]
    [InlineData("sound.mp3", 0.3)]
    [InlineData("sound.mp3", 9)]
    [InlineData("sound.flac", 0.3)]
    [InlineData("sound.flac", 9)]
    [InlineData("film.ts", 0.3)]
    [InlineData("film.ts", 9)]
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

    /// <summary>A file copied at its whole size, and one that grows, is heard as soon as a look finds it written to, however seldom it is asked by then.</summary>
    [Theory]
    [InlineData("zeros.flac", true)]
    [InlineData("cut.flac", false)]
    public void AFileCopiedOnIsHeardAtTheNextLook(string name, bool zeros)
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
