using PlayMap.Core.Content;
using PlayMap.Core.Time;

namespace PlayMap.Core.Tests.Content;

/// <summary>The pattern as numbered pictures: picture n says frame n at its first quarter, at every rate and hours in, for no output and
/// no node; and what is no sequence is refused before a file is written.</summary>
public sealed class FrameCodeSequenceTests
{
    [Theory]
    [InlineData("24")]
    [InlineData("25")]
    [InlineData("59.94")]
    [InlineData("60")]
    [InlineData("120")]
    public void PictureNSaysFrameN(string rate)
    {
        Assert.True(FrameRate.TryParse(rate, out var r));
        for (var n = 0; n < FrameCodeSequence.MaxFrames; n++)
            Assert.Equal(new FrameCodeFields(n & 0xFFFF, 0, 0, 0), FrameCode.At(n / r.Value, r.Value, 0, 0));
        var reader = new FrameCodeReader();
        foreach (var n in (int[])[0, 1, 77_777])
        {
            var reading = reader.Read(FrameCodeSequence.Picture(320, 180, r, n), 320, 180);
            Assert.Equal(FrameCode.Bands, reading.Sightings.Length);
            Assert.All(reading.Sightings, s => Assert.Equal(new FrameCodeFields(n & 0xFFFF, 0, 0, 0), s.Fields));
        }
    }

    [Fact]
    public void WhatIsNoSequenceIsRefusedBeforeAFileIsWritten()
    {
        Assert.Equal("", FrameCodeSequence.Refusal(3072, 3072, FrameRate.Fps60, 120));
        Assert.Contains("too narrow", FrameCodeSequence.Refusal(200, 200, FrameRate.Fps60, 1), StringComparison.Ordinal);
        Assert.Contains("is no picture", FrameCodeSequence.Refusal(16_384, 16_384, FrameRate.Fps60, 1), StringComparison.Ordinal);
        Assert.Contains("is no picture", FrameCodeSequence.Refusal(-5, 100, FrameRate.Fps60, 1), StringComparison.Ordinal);
        Assert.Contains("the rate", FrameCodeSequence.Refusal(640, 360, default, 1), StringComparison.Ordinal);
        Assert.Contains("0 frames", FrameCodeSequence.Refusal(640, 360, FrameRate.Fps60, 0), StringComparison.Ordinal);
        var folder = Path.Combine(Path.GetTempPath(), "playmap-no-such-" + Guid.NewGuid().ToString("N"));
        Assert.Throws<ArgumentException>(() => FrameCodeSequence.Write(folder, 200, 200, FrameRate.Fps60, 1));
        Assert.False(Directory.Exists(folder));
    }
}
