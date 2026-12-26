using System.Collections.Immutable;
using PlayMap.Core.Media;

namespace PlayMap.Media;

/// <summary>One picture as a look at its folder found it: its path, and the size and time of the bytes behind it (a link's are the file's
/// it leads to). A picture that is listed and cannot be asked for them has <see cref="Unreadable"/> for its size.</summary>
internal readonly record struct SequencePicture(string Path, long Length, DateTime WrittenUtc)
{
    public const long Unreadable = -1;

    public string Name => System.IO.Path.GetFileName(Path);

    public static SequencePicture Of(string path)
    {
        try
        {
            var file = ContentHasher.Followed(path);
            if (file.Exists)
                return new SequencePicture(path, file.Length, file.LastWriteTimeUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Links that lead round to themselves, or a file that went between two questions: no bytes to be had, as for one that is not there.
        }
        return new SequencePicture(path, Unreadable, default);
    }

    /// <summary>What is said of a picture whose bytes cannot be had.</summary>
    public string Words => SequenceFrames.Shown(Name) + " cannot be read";

    /// <summary>What a reader said of this picture, with its name where its path stood: what is said of a sequence goes to STATE and the
    /// journal, and names no folder of the machine.</summary>
    public string Named(string words) => words.Replace(Path, SequenceFrames.Shown(Name), StringComparison.Ordinal);
}

/// <summary>One look at the folder a sequence's pictures are in: every file's name, size and time, listed once. What the pictures are as one
/// sequence, the sizes Patterns' list is held to, the pictures probed and the pictures hashed are all of this look, so they cannot be of
/// different folders; and a second look says whether the first still holds. Reads the disk.</summary>
internal sealed class SequenceFolder
{
    /// <summary>The names as one sequence, or why they are none.</summary>
    public SequenceReading Reading { get; private init; } = new();

    /// <summary>The pictures in the order they play: the ones <see cref="ImageSequence.Resolve"/> gives, one sequence or not.</summary>
    public ImmutableArray<SequencePicture> Pictures { get; private init; } = [];

    /// <summary>The size of every file of the folder that can be read, by its name.</summary>
    public Dictionary<string, long> Sizes { get; private init; } = new(StringComparer.Ordinal);

    public static SequenceFolder Look(string location)
    {
        var folder = ImageSequence.FolderOf(location);
        if (folder is null)
            return new SequenceFolder { Reading = ImageSequence.Read(location) };
        try
        {
            var files = Directory.EnumerateFiles(folder).Select(SequencePicture.Of).ToList();
            // Names a disk holds that are no text can read alike, and none of them can be opened: one stands for them all.
            var byPath = new Dictionary<string, SequencePicture>(StringComparer.Ordinal);
            var sizes = new Dictionary<string, long>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var file in files)
            {
                byPath[file.Path] = file;
                if (file.Length != SequencePicture.Unreadable)
                    sizes[file.Name] = file.Length;
            }
            return new SequenceFolder
            {
                Reading = ImageSequence.Read(location, files.Select(f => f.Name)),
                Pictures = [.. ImageSequence.InOrder(location, files.Select(f => f.Path)).Select(path => byPath[path])],
                Sizes = sizes,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SequenceFolder { Reading = ImageSequence.Unlisted(folder, ex) };
        }
    }

    /// <summary>The first picture whose bytes cannot be had; null when every one's can.</summary>
    public SequencePicture? Unread => Pictures.Where(p => p.Length == SequencePicture.Unreadable).Select(p => (SequencePicture?)p).FirstOrDefault();

    /// <summary>Why this look no longer holds, in words, by a later one; "" when every picture has the name, the size and the time it had.</summary>
    public string Moved(SequenceFolder later)
    {
        if (Pictures.AsSpan().SequenceEqual(later.Pictures.AsSpan()))
            return "";
        return "the folder changed while it was imported ("
            + (Pictures.Length == later.Pictures.Length ? "a picture in it is another now"
                : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{SequenceRate.Pictures(Pictures.Length)}, now {later.Pictures.Length}"))
            + ") — import it again";
    }
}
