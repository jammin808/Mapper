using PlayMap.Core.Media;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Model;
using PlayMap.Engine.Host;
using PlayMap.Media;
using PlayMap.Media.Ffmpeg;
using PlayMap.Media.Hap;
using PlayMap.Media.Sources;

namespace PlayMap.Engine.Export;

/// <summary>An export's media: it opens the files it was given and nothing else, its decoders its own. Clips decode in software, so their
/// pictures are the same on every machine; HAP goes to the GPU in the formats the renderer samples. A file that does not open throws with
/// the reason; what a file never shows (a live input, a page, a stream) has no picture.</summary>
internal sealed class ExportMedia(IEnumerable<MediaItem> files) : IMediaBackend
{
    private static readonly MediaSourceOptions InSoftware = MediaSourceOptions.Default with
    {
        Video = VideoSourceOptions.Default with { Decoder = DecoderOptions.Default with { AllowHardware = false } },
    };

    private readonly Dictionary<string, MediaItem> _files = files.ToDictionary(f => f.Id, StringComparer.Ordinal);
    private BlockFormats _formats = BlockFormats.Bc1 | BlockFormats.Bc3 | BlockFormats.Bc4;

    public Task<MediaImport> ImportAsync(string location, IProgress<double>? progress, CancellationToken ct) =>
        throw new NotSupportedException("an export imports nothing");

    public IVideoSource? Open(MediaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Kind is not (MediaKind.Video or MediaKind.Image or MediaKind.ImageSequence))
            return null;
        if (!_files.TryGetValue(item.Id, out var file))
            throw new InvalidOperationException("the export was given no file for it");
        if (!MediaBackend.FfmpegReady(out var words))
            throw new InvalidOperationException(words);
        // As the node does: HAP (by its family's name when its own is not known) goes to the GPU, but where that lacks its blocks and FFmpeg
        // decodes it; one neither can refuses with the words.
        var hap = string.Equals(file.Info.VideoCodec, "hap", StringComparison.Ordinal) || (HapCodecs.TryFromName(file.Info.VideoCodec, out var codec)
            && (HapCodecs.Missing(codec, _formats).Length == 0 || !HapCodecs.FfmpegDecodes(codec)));
        return hap
            ? new HapVideoSource(file.Location, new HapSourceOptions { Formats = _formats, Color = file.Color }, file.Id)
            : MediaSources.Open(file, null, InSoftware);
    }

    public MediaReadiness Readiness(MediaItem item) => new(true, true, true, true, "ready");

    public string? PathForHash(string contentHash) => null;

    public void UseRenderer(BlockFormats formats, IUploadArena? arena) => _formats = formats;
}
