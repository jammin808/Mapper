using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Time;

namespace PlayMap.Core.Tests.Media;

/// <summary>What a typed rate is: an exact fraction with the duration it gives, or a refusal in words, never a rounding; and that a
/// sequence keeps its count of pictures whatever rates it is given.</summary>
public sealed class SequenceRateTests
{
    private const string NoRate = " is not a rate: write 50, 29.97 or 30000/1001";

    [Theory]
    [InlineData("50", "50/1", 2_400_000_000)]
    [InlineData("50/1", "50/1", 2_400_000_000)]
    [InlineData("100/2", "50/1", 2_400_000_000)]
    [InlineData("25", "25/1", 4_800_000_000)]
    [InlineData("24.0", "24/1", 5_000_000_000)]
    [InlineData("24000/1001", "24000/1001", 5_005_000_000)]
    [InlineData("23.976", "24000/1001", 5_005_000_000)]
    [InlineData("23.98", "24000/1001", 5_005_000_000)]
    [InlineData("29.97", "30000/1001", 4_004_000_000)]
    [InlineData("30000/1001", "30000/1001", 4_004_000_000)]
    [InlineData("59.94", "60000/1001", 2_002_000_000)]
    [InlineData("60", "60/1", 2_000_000_000)]
    [InlineData("119.88", "120000/1001", 1_001_000_000)]
    [InlineData(" 1 ", "1/1", 120_000_000_000)]
    [InlineData("240", "240/1", 500_000_000)]
    [InlineData("25/2", "25/2", 9_600_000_000)]
    public void ATypedRateIsAnExactFraction(string typed, string kept, long durationNs)
    {
        Assert.True(SequenceRate.TryRead(typed, out var rate, out var why), why);
        Assert.Equal(kept, SequenceRate.Word(rate));
        var given = SequenceRate.At(MediaInfo.Unknown with { DurationNs = SequenceRate.Default.TimeOf(120) }, rate);
        Assert.Equal((kept, durationNs, 120L), (given.FrameRate, given.DurationNs, SequenceRate.Count(given)));
        // The project's own reader reads the same fraction back.
        Assert.True(FrameRate.TryParse(given.FrameRate, out var read));
        Assert.Equal(rate, read);
    }

    [Theory]
    [InlineData("47.952", "47.952 is not exact — write 48000/1001")]
    [InlineData("12.5", "12.5 is not exact — write 25/2")]
    [InlineData("12.3456", "12.3456 is not exact — write 7716/625")]
    [InlineData("0", "0 is outside 1 to 240 pictures a second")]
    [InlineData("0.5", "0.5 is outside 1 to 240 pictures a second")]
    [InlineData("5000", "5000 is outside 1 to 240 pictures a second")]
    [InlineData("240.1", "240.1 is outside 1 to 240 pictures a second")]
    [InlineData("241/1", "241/1 is outside 1 to 240 pictures a second")]
    [InlineData("50/0", "50/0" + NoRate)]
    [InlineData("0/50", "0/50" + NoRate)]
    [InlineData("", "an empty word" + NoRate)]
    [InlineData("  ", "an empty word" + NoRate)]
    [InlineData("-25", "-25" + NoRate)]
    [InlineData("2e1", "2e1" + NoRate)]
    [InlineData("50.", "50." + NoRate)]
    [InlineData("1/2/3", "1/2/3" + NoRate)]
    [InlineData("fast", "fast" + NoRate)]
    [InlineData("99999999999999999999", "99999999999999999999" + NoRate)]
    [InlineData("99999999999999999/9999999999999997", "99999999999999999/9999999999999997 is a finer fraction than a rate is kept in")]
    public void WhatIsNoRateIsRefusedInWords(string typed, string words)
    {
        Assert.False(SequenceRate.TryRead(typed, out var rate, out var why));
        Assert.Equal((words, default(FrameRate)), (why, rate));
    }

    [Fact]
    public void TenRatesInARowLeaveTheCountWhatItWas()
    {
        foreach (var count in new[] { 1L, 2, 121, 20_000, 1_000_003 })
        {
            var info = MediaInfo.Unknown with { DurationNs = SequenceRate.Default.TimeOf(count) };
            foreach (var typed in new[] { "50", "29.97", "23.976", "60", "59.94", "1", "240", "119.88", "24", "7/3" })
            {
                Assert.True(SequenceRate.TryRead(typed, out var rate, out _));
                info = SequenceRate.At(info, rate);
                Assert.Equal(count, SequenceRate.Count(info));
            }
        }
    }

    [Fact]
    public void AnItemSaysItsPicturesAndItsRateOrThatNoneIsGiven()
    {
        var item = new MediaItem("md_s", "Titles", MediaKind.ImageSequence, "/s", "sha256:" + new string('1', 64), 1,
            MediaInfo.Unknown with { DurationNs = SequenceRate.Default.TimeOf(120) }, []);
        Assert.True(SequenceRate.Missing(item));
        Assert.Equal("120 pictures · rate not given: plays at 25", SequenceRate.Words(item));
        var given = item with { Info = SequenceRate.At(item.Info, FrameRate.Fps50) };
        Assert.False(SequenceRate.Missing(given));
        Assert.Equal("120 pictures · 50/1", SequenceRate.Words(given));
        Assert.Equal("1 picture · rate not given: plays at 25", SequenceRate.Words(item with { Info = item.Info with { DurationNs = SequenceRate.Default.TimeOf(1) } }));
        // Refused, or not landed: there are no pictures to rate. A clip's rate is its file's.
        Assert.False(SequenceRate.Missing(item with { ContentHash = "" }));
        Assert.False(SequenceRate.Missing(item with { Kind = MediaKind.Video }));
    }
}
