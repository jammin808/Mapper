using PlayMap.Core.Media.Hap;
using PlayMap.Core.Time;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media;
using PlayMap.Media.Optimise;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>A lower third Patterns wrote, made by the node's own encoder and read back by FFmpeg: over black, white and a blue it is the
/// pictures it is of, with neither a dark nor a light edge, at its own size and scaled up. The floors are for a picture of this kind.</summary>
[Collection("render host")]
public sealed class TitleQualityTests(ITestOutputHelper log) : IDisposable
{
    private const int W = 960;
    private const int H = 540;
    private const double Up = 1.37;
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-title-");

    public void Dispose() => _dir.Delete(recursive: true);

    [FfmpegFact]
    public Task ATitleInHapQAlphaHasNoEdgeOverAnyColour() => HasNoEdge(HapCodec.HapQAlpha, 48, 50);

    [FfmpegFact]
    public Task ATitleInHapAlphaHasNoEdgeOverAnyColour() => HasNoEdge(HapCodec.HapAlpha, 45, 48);

    private async Task HasNoEdge(HapCodec codec, double floor, double scaledFloor)
    {
        var folder = OverColours.PatternsFolder();
        var files = ImageSequence.Resolve(folder);
        var (hash, size) = await new ContentHasher().HashSequenceAsync(folder, files);
        var request = new SequenceTranscodeRequest(folder, Path.Combine(_dir.FullName, "title.mov"), codec, FrameRate.Fps50, files.Count, size, hash);
        using (var gl = new GlThread())
        {
            var made = gl.Make(request);
            Assert.Equal((12, W, H), (made.Frames, made.Width, made.Height));
            log.WriteLine($"{codec}: its own number {made.Quality.PsnrAvg} dB, lowest {made.Quality.PsnrMin}; {new FileInfo(request.Output).Length / files.Count / 1000} kB a picture");
        }
        var back = OptimiseClips.Rgba(request.Output);
        Assert.Equal(files.Count * W * H * 4, back.Length);
        OverColours.Difference? own = null, up = null, source = null;
        for (var i = 0; i < files.Count; i++)
        {
            var picture = OptimiseClips.Rgba(files[i]);
            var version = back.AsSpan(i * picture.Length, picture.Length);
            foreach (var ground in OverColours.Grounds)
            {
                var d = OverColours.Compare(OverColours.Over(version, ground), OverColours.Over(picture, ground), picture, W);
                own = own?.Worse(d) ?? d;
            }
            // The first is empty and the pictures move by little: every fourth is scaled, over the ground that shows a dark edge most.
            if (i % 4 != 3)
                continue;
            var right = OverColours.Scaled(picture, W, H, Up, right: true);
            var white = OverColours.Over(right, OverColours.Grounds[1]);
            var width = (int)Math.Round(W * Up);
            var s = OverColours.Compare(OverColours.Over(OverColours.Scaled(version, W, H, Up, right: false), OverColours.Grounds[1]), white, right, width);
            var p = OverColours.Compare(OverColours.Over(OverColours.Scaled(picture, W, H, Up, right: false), OverColours.Grounds[1]), white, right, width);
            (up, source) = (up?.Worse(s) ?? s, source?.Worse(p) ?? p);
        }
        log.WriteLine($"{codec}: at its own size {own}; scaled over white {up}; the pictures themselves scaled over white {source}");
        Assert.True(own!.Value.Psnr >= floor, $"at its own size {own}");
        Assert.True(Math.Abs(own.Value.Edge) <= 1, $"at its own size {own}");
        Assert.True(up!.Value.Psnr >= scaledFloor, $"scaled {up}");
        Assert.True(Math.Abs(up.Value.Edge) <= 1, $"scaled {up}");
    }
}
