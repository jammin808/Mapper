using System.Globalization;
using PlayMap.Core.Media;

namespace PlayMap.Media;

/// <summary>An image sequence's location: a folder of numbered images, or a pattern naming them with a printf
/// number ("shot_%04d.exr", "shot_%d.png") or a run of hashes ("shot_####.dpx"). Frames are ordered by their
/// number (a folder: by name, numbers compared as numbers, so frame_9 comes before frame_10), and two that this
/// finds equal by their names' own characters, so one folder has one order on every disk. A hidden file (its name begins with a dot) is
/// never a frame. Whether the pictures are one sequence, whole and countable, is <see cref="Read"/>'s to say.</summary>
public static class ImageSequence
{
    /// <summary>True for a folder or a pattern: an image's file name with a printf number or a run of hashes in it. A file of exactly that
    /// name is that file, whatever is in its name, and a number wider than any name is long is no pattern.</summary>
    public static bool IsSequenceLocation(string location)
    {
        if (string.IsNullOrWhiteSpace(location))
            return false;
        if (Directory.Exists(location))
            return true;
        return IsImageFile(location) && SequenceFrames.Placeholder(Path.GetFileName(location)) is { Digits: <= SequenceFrames.LongestName } && !File.Exists(location);
    }

    public static bool IsImageFile(string path) => SequenceFrames.IsImageName(path);

    /// <summary>Whether the folder a sequence's pictures are in is there: the location itself, or the one its pattern is in.</summary>
    public static bool FolderExists(string location)
    {
        ArgumentNullException.ThrowIfNull(location);
        return FolderOf(location) is not null;
    }

    /// <summary>The folder a sequence's pictures are in; null when it is not there.</summary>
    internal static string? FolderOf(string location)
    {
        if (Directory.Exists(location))
            return location;
        if (SequenceFrames.Placeholder(Path.GetFileName(location)) is null)
            return null;
        var folder = Path.GetDirectoryName(location) is { Length: > 0 } dir ? dir : ".";
        return Directory.Exists(folder) ? folder : null;
    }

    /// <summary>What the pictures at a location are as one sequence: the same ones <see cref="Resolve"/> gives, in the same order, when they
    /// are one; the words why not when they are not.</summary>
    public static SequenceReading Read(string location)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (FolderOf(location) is not { } folder)
        {
            return new SequenceReading { Problem = "no folder " + SequenceFrames.Shown(Wanted(location)), None = true };
        }
        try
        {
            return Read(location, Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Unlisted(folder, ex);
        }
    }

    /// <summary>The same of a folder that was listed: <paramref name="names"/> is every file in it.</summary>
    internal static SequenceReading Read(string location, IEnumerable<string> names)
    {
        if (!Directory.Exists(location))
            return SequenceFrames.Read(names, Path.GetFileName(location), OperatingSystem.IsWindows());
        var read = SequenceFrames.Read(names);
        if (!read.None)
            return read;
        return read with
        {
            Problem = TakeFromSet(location) is { } take ? $"no pictures here — this is a Patterns set: import {take}"
                : "no pictures in " + SequenceFrames.Shown(Path.GetFileName(Path.TrimEndingDirectorySeparator(location))),
        };
    }

    /// <summary>The folder a location names, there or not: itself, or the one its pattern is in.</summary>
    private static string Wanted(string location) =>
        SequenceFrames.Placeholder(Path.GetFileName(location)) is null ? location : Path.GetDirectoryName(location) ?? location;

    /// <summary>The name of the folder a location names, without the path to it.</summary>
    internal static string FolderName(string location) => Path.GetFileName(Path.TrimEndingDirectorySeparator(Wanted(location)));

    /// <summary>A folder that is there and cannot be listed, by its name: the machine's words hold the path to it.</summary>
    internal static SequenceReading Unlisted(string folder, Exception why)
    {
        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var words = Path.GetFileName(whole) is { Length: > 0 } name ? why.Message.Replace(whole, SequenceFrames.Shown(name), StringComparison.Ordinal) : why.Message;
        return new SequenceReading { Problem = "the folder cannot be read: " + words };
    }

    /// <summary>The first folder of pictures in a set Patterns wrote ("p0001/1920x1080"): a person's folder, and in it one for each size.
    /// Where the set's list stands a person's folder has whatever name it was given; without one only Patterns' own numbered name is known
    /// for a person's. Null when the folder is no such set.</summary>
    private static string? TakeFromSet(string folder)
    {
        static bool Listed(string? folder) => folder is not null && File.Exists(Path.Combine(folder, PatternsExportList.FileName));
        static IEnumerable<string> In(string folder, Func<string, bool> named) =>
            Directory.EnumerateDirectories(folder).Select(d => Path.GetFileName(d)).Where(d => !SequenceFrames.IsHidden(d) && named(d)).Order(StringComparer.Ordinal);
        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (IsPerson(Path.GetFileName(whole)) || Listed(Path.GetDirectoryName(whole)))
            return In(folder, IsSize).FirstOrDefault();
        return In(folder, Listed(whole) ? _ => true : IsPerson)
            .SelectMany(person => In(Path.Combine(folder, person), IsSize).Select(size => SequenceFrames.Shown(person) + "/" + size)).FirstOrDefault();
    }

    private static bool IsPerson(string name) => name.Length == 5 && name[0] == 'p' && !name.AsSpan(1).ContainsAnyExceptInRange('0', '9');

    private static bool IsSize(string name)
    {
        var x = name.IndexOf('x', StringComparison.Ordinal);
        return x is > 0 and < 6 && name.Length - x is > 1 and < 7
            && !name.AsSpan(0, x).ContainsAnyExceptInRange('0', '9') && !name.AsSpan(x + 1).ContainsAnyExceptInRange('0', '9');
    }

    /// <summary>The frames of a sequence in order (empty when none match).</summary>
    public static IReadOnlyList<string> Resolve(string location) =>
        FolderOf(location) is { } folder ? InOrder(location, Directory.EnumerateFiles(folder)) : [];

    /// <summary>The frames of a sequence among the files of its folder, in order.</summary>
    internal static List<string> InOrder(string location, IEnumerable<string> files)
    {
        if (Directory.Exists(location))
        {
            var pictures = files.Where(f => IsImageFile(f) && !SequenceFrames.IsHidden(Path.GetFileName(f))).ToList();
            pictures.Sort(NaturalComparer.Instance);
            return pictures;
        }
        if (SequenceFrames.Placeholder(Path.GetFileName(location)) is not { } pattern)
            return [];
        var numbered = new List<(long Number, string Path)>();
        foreach (var file in files)
        {
            if (SequenceFrames.NumberIn(Path.GetFileName(file), pattern, OperatingSystem.IsWindows()) is { } digits
                && long.TryParse(Path.GetFileName(file).AsSpan(digits), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                numbered.Add((n, file));
        }
        numbered.Sort((a, b) => a.Number != b.Number ? a.Number.CompareTo(b.Number) : string.CompareOrdinal(a.Path, b.Path));
        return numbered.ConvertAll(x => x.Path);
    }

    /// <summary>Orders names with their digit runs compared as numbers; names that differ only in their numbers' leading zeros by their
    /// characters. Only a name and itself are equal.</summary>
    public sealed class NaturalComparer : IComparer<string>
    {
        public static readonly NaturalComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
                return 0;
            if (x is null)
                return -1;
            if (y is null)
                return 1;
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
                {
                    var si = i;
                    var sj = j;
                    while (i < x.Length && char.IsAsciiDigit(x[i]))
                        i++;
                    while (j < y.Length && char.IsAsciiDigit(y[j]))
                        j++;
                    var a = x.AsSpan(si, i - si).TrimStart('0');
                    var b = y.AsSpan(sj, j - sj).TrimStart('0');
                    if (a.Length != b.Length)
                        return a.Length.CompareTo(b.Length);
                    var c = a.SequenceCompareTo(b);
                    if (c != 0)
                        return c;
                    continue;
                }
                var d = x[i].CompareTo(y[j]);
                if (d != 0)
                    return d;
                i++;
                j++;
            }
            var left = (x.Length - i).CompareTo(y.Length - j);
            return left != 0 ? left : string.CompareOrdinal(x, y);
        }
    }
}
