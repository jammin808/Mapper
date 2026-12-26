using PlayMap.Core.Media.Optimise;

namespace PlayMap.Core.Tests.Media.Optimise;

/// <summary>What the quality of a picture with alpha is judged by: the colour of what is drawn, and never the colour nobody can see.</summary>
public sealed class PsnrTests
{
    [Fact]
    public void AnErrorUnderAClearTexelIsNoneAndOneThatIsDrawnCountsWhole()
    {
        byte[] source = [10, 20, 30, 255, 40, 50, 60, 1, 70, 80, 90, 0, 0, 0, 0, 0];
        byte[] clear = [10, 20, 30, 255, 40, 50, 60, 1, 200, 200, 200, 0, 255, 0, 255, 0];
        Assert.Equal(Psnr.Identical, Psnr.Seen(clear, source));
        Assert.True(Psnr.Rgb(clear, source) < 15);

        byte[] drawn = [10, 20, 30, 255, 52, 50, 60, 1, 70, 80, 90, 0, 0, 0, 0, 0];
        Assert.Equal(Psnr.Rgb(drawn, source), Psnr.Seen(drawn, source));
        Assert.Equal(Psnr.FromMse(12 * 12 / 12.0), Psnr.Seen(drawn, source), 9);
        Assert.Throws<ArgumentException>(() => Psnr.Seen(drawn, source.AsSpan(4)));
    }
}
