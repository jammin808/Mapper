using System.IO.Enumeration;
using PlayMap.Core.Media;

namespace PlayMap.Media;

/// <summary>What a folder of pictures looks like from outside: how many pictures it lists, and the names, sizes and times of them all as one
/// number, whatever order the disk lists them in. Two looks that differ are of a folder that changed. Nothing is opened: where a folder's
/// listing carries sizes and times (every Windows disk and share) it is the listing alone.</summary>
public readonly record struct PicturesStamp(int Pictures, ulong Marks)
{
    /// <summary>Whether the folder a sequence's pictures are in is there. Lists nothing.</summary>
    public static bool IsThere(string location) => ImageSequence.FolderOf(location) is not null;

    /// <summary>The folder a sequence's pictures are in as it is now; null when it is not there or cannot be listed. Only the pictures the
    /// location names count: every one in a folder, and by a pattern the ones that match it, whatever else lies beside them. Reads the
    /// disk.</summary>
    public static PicturesStamp? Of(string location)
    {
        try
        {
            if (ImageSequence.FolderOf(location) is not { } folder)
                return null;
            var (pictures, marks) = (0, 0UL);
            var pattern = Directory.Exists(location) ? null : SequenceFrames.Placeholder(Path.GetFileName(location));
            bool IsOne(ref FileSystemEntry entry) => pattern is { } named
                ? !entry.IsDirectory && SequenceFrames.NumberIn(entry.FileName.ToString(), named, OperatingSystem.IsWindows()) is not null
                : IsPicture(ref entry);
            foreach (var mark in new FileSystemEnumerable<ulong>(folder, Mark, Plain) { ShouldIncludePredicate = IsOne })
            {
                pictures++;
                marks = unchecked(marks + mark);
            }
            return new PicturesStamp(pictures, marks);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static readonly EnumerationOptions Plain = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    private static bool IsPicture(ref FileSystemEntry entry) =>
        !entry.IsDirectory && !entry.FileName.StartsWith(".") && SequenceFrames.IsImageName(entry.FileName.ToString());

    private static ulong Mark(ref FileSystemEntry entry)
    {
        // A link's own size and time say nothing of the bytes it leads to: those are asked for.
        var file = (entry.Attributes & FileAttributes.ReparsePoint) != 0 ? SequencePicture.Of(entry.ToFullPath()) : (SequencePicture?)null;
        var mark = 14_695_981_039_346_656_037UL;
        foreach (var c in entry.FileName)
            mark = Mixed(mark, c);
        return Mixed(Mixed(mark, (ulong)(file?.Length ?? entry.Length)), (ulong)(file?.WrittenUtc.Ticks ?? entry.LastWriteTimeUtc.UtcTicks));
    }

    // One round of a 64-bit mixer: every bit of what came before and of the value reaches every bit of the mark, so sums of marks do not cancel.
    private static ulong Mixed(ulong mark, ulong value)
    {
        var z = unchecked((mark ^ value) * 0xBF58476D1CE4E5B9UL);
        z ^= z >> 27;
        z = unchecked(z * 0x94D049BB133111EBUL);
        return z ^ (z >> 31);
    }
}
