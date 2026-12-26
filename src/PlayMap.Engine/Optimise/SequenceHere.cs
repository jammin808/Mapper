using PlayMap.Core.Media;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Engine.Host;
using PlayMap.Media;

namespace PlayMap.Engine.Optimise;

/// <summary>Whether a node has what it needs to play an image sequence, and what to say when it has not. A sequence's pictures do not
/// travel between nodes: they come by hand, or a version made of them comes by its hash, as any file does.</summary>
internal static class SequenceHere
{
    /// <summary>An imported sequence: its pictures were read whole, and it has a hash. One that was refused has none and never plays.</summary>
    public static bool Is(MediaItem item) => item.Kind == MediaKind.ImageSequence && ContentHasher.IsValid(item.ContentHash);

    /// <summary>The version this node plays in the pictures' place, or null when the pictures play.</summary>
    public static MediaVersion? Played(IMediaBackend media, MediaItem item) =>
        VersionChoice.Pick(item, Formats(media), h => media.PathForHash(h) is not null).Version;

    /// <summary>A version of it plays here, or its own pictures are here (or still being checked).</summary>
    public static bool Plays(IMediaBackend media, MediaItem item) =>
        Played(media, item) is not null || media.Readiness(item) is { Present: true } r && (r.Verified || r.Words == MediaBackend.Checking);

    /// <summary>The version this node would play if its file were here, or null when no version of the item would.</summary>
    public static MediaVersion? Wanted(IMediaBackend media, MediaItem item) => VersionChoice.Pick(item, Formats(media), _ => true).Version;

    /// <summary>What brings the item here: its folder by hand, or the version this node would play.</summary>
    public static string Ways(IMediaBackend media, MediaItem item) =>
        "copy the folder" + (Wanted(media, item) is { } v ? $", or fetch its version {v.Id}" : "");

    /// <summary>The line that brings the version this node would play, or null when only the folder can come, by hand.</summary>
    public static string? Fix(IMediaBackend media, MediaItem item) => Wanted(media, item) is { } v ? $"MEDIA FETCH {item.Id} VERSION {v.Id}" : null;

    private static BlockFormats Formats(IMediaBackend media) =>
        (media as MediaBackend)?.Formats ?? BlockFormats.Bc1 | BlockFormats.Bc3 | BlockFormats.Bc4;
}
