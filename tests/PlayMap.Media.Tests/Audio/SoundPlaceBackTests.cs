namespace PlayMap.Media.Tests.Audio;

/// <summary>A place in a file that comes back after it could not be read, while the file's beginning could.</summary>
public sealed class SoundPlaceBackTests : SoundBreaks
{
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
}
