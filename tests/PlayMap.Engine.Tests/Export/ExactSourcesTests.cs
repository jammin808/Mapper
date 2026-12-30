using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Engine.Playback;
using PlayMap.Engine.Rendering;
using PlayMap.Media;
using PlayMap.Media.Frames;
using PlayMap.Media.Sources;

namespace PlayMap.Engine.Tests.Export;

/// <summary>What an export asks its sources for: the frame of the instant itself, waited for, or none and why by name; never the frame
/// before it, the frame after it, or a picture held in another's place. A node's sources give what they have and say nothing.</summary>
public sealed class ExactSourcesTests
{
    private const long Frame = 40_000_000;

    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);

    private sealed class Picture(long pts, long length) : VideoFrameLease
    {
        public override PixelLayout Layout => PixelLayout.Rgba8;
        public override int Width => 1;
        public override int Height => 1;
        public override IReadOnlyList<FramePlane> Planes => [];
        public override long PtsNs => pts;
        public override long DurationNs => length;
        public override long Generation => 1;
        protected override void Release()
        {
            // Nothing pooled.
        }
    }

    /// <summary>A two-second clip whose decoder has one frame, whenever asked, once it is ready.</summary>
    private sealed class OneFrame(long pts, Func<long, bool> ready) : IVideoSource
    {
        public string Key => "one";
        public MediaInfo Info => MediaInfo.Unknown with { DurationNs = 50 * Frame };
        public SourceHealth Health => new(true, "ok", 0, 0, 0, 0, "fake", false);
        public VideoFrameLease? Acquire(long mediaNs) => new Picture(pts, Frame);
        public void Prepare(long mediaNs, bool playing, double rate)
        {
            // It decodes nothing.
        }

        public bool IsReadyAt(long mediaNs) => ready(mediaNs);

        public void Dispose()
        {
            // It holds nothing.
        }
    }

    private sealed class Media(Func<MediaItem, IVideoSource?> open) : IMediaBackend
    {
        public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();
        public IVideoSource? Open(MediaItem item) => open(item);
        public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");
        public string? PathForHash(string contentHash) => null;
    }

    private static readonly MediaItem Clip = new("md_a", "Opening", MediaKind.Video, "/clips/a.mp4", "", 0, MediaInfo.Unknown, []);

    /// <summary>What the first ask of an instant gives, and what was said of it.</summary>
    private static (long? Pts, string? Missed) Ask(Func<MediaItem, IVideoSource?> open, long at, MediaItem? item = null, TimeSpan? exact = null, bool node = false)
    {
        var project = Project.CreateDefault() with { Media = [item ?? Clip] };
        // The node's opens run at once here too, so one ask answers.
        using var sources = new EngineSources(new Media(open), work: node ? run => run() : null, exact: node ? null : exact ?? Short);
        sources.BeginFrame(new EngineSnapshot(new ProjectSnapshot(project, 1, ""), PlaybackSnapshot.Empty, AirState.Initial), 1);
        using var lease = sources.Acquire(SourceRef.Media("md_a"), at);
        return (lease?.PtsNs, sources.Missed);
    }

    [Fact]
    public void TheFrameOfTheInstantIsGivenAndOneThatIsLateIsWaitedFor()
    {
        Assert.Equal((10 * Frame, null), Ask(_ => new OneFrame(10 * Frame, _ => true), 10 * Frame + 5));
        var asked = 0;
        Assert.Equal((10 * Frame, null), Ask(_ => new OneFrame(10 * Frame, _ => Interlocked.Increment(ref asked) > 20), 10 * Frame, exact: TimeSpan.FromSeconds(30)));
        Assert.True(asked > 20);
        // Its second pass is its first again.
        Assert.Equal((10 * Frame, null), Ask(_ => new OneFrame(10 * Frame, _ => true), 60 * Frame));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(11)]
    public void AnotherInstantsFrameIsNoFrame(int held)
    {
        IVideoSource Open(MediaItem _) => new OneFrame(held * Frame, _ => true);
        Assert.Equal((null, "Opening had no frame at 0.400 s"), Ask(Open, 10 * Frame));
        Assert.Equal((held * Frame, null), Ask(Open, 10 * Frame, node: true));
    }

    [Fact]
    public void ASourceThatDoesNotOpenIsNamedWithItsReason()
    {
        Assert.Equal((null, "Opening had no frame at 0.400 s (Opening: it is not here)"), Ask(_ => throw new IOException("it is not here"), 10 * Frame));
        Assert.Equal((null, null), Ask(_ => throw new IOException("it is not here"), 10 * Frame, node: true));
        // What a file never shows is black, not missing.
        Assert.Equal((null, null), Ask(_ => null, 10 * Frame, Clip with { Kind = MediaKind.Stream }));
    }

    [Host.FfmpegFact]
    public void APictureThatCannotBeReadIsNamedAndNeverTheOneBeforeItInItsPlace()
    {
        using var show = new ExportShow();
        var folder = show.Pictures("titles", 6);
        File.WriteAllText(Path.Combine(folder, "p0004.png"), "no picture");
        File.WriteAllText(show.At("logo.png"), "no picture");
        var item = Clip with { Name = "Titles", Kind = MediaKind.ImageSequence, Location = folder, Info = MediaInfo.Unknown with { DurationNs = 6 * Frame, FrameRate = "25" } };
        IVideoSource Open(MediaItem i) => MediaSources.Open(i);
        var wait = TimeSpan.FromSeconds(10);

        Assert.Equal((2 * Frame, null), Ask(Open, 2 * Frame, item, wait));
        Assert.StartsWith("Titles had no frame at 0.120 s", Ask(Open, 3 * Frame, item, wait).Missed, StringComparison.Ordinal);
        Assert.Equal((4 * Frame, null), Ask(Open, 4 * Frame, item, wait));

        var logo = Clip with { Name = "Logo", Kind = MediaKind.Image, Location = show.At("logo.png") };
        Assert.StartsWith("Logo had no frame at 0.000 s (", Ask(Open, 0, logo, wait).Missed, StringComparison.Ordinal);
    }
}
