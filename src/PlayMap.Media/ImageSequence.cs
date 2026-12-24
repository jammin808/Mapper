using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PlayMap.Core.Media;

namespace PlayMap.Media;

/// <summary>An image sequence's location: a folder of numbered images, or a pattern naming them with a printf
/// number ("shot_%04d.exr", "shot_%d.png") or a run of hashes ("shot_####.dpx"). Frames are ordered by their
/// number (a folder: by name, numbers compared as numbers, so frame_9 comes before frame_10), and two that this
/// finds equal by their names' own characters, so one folder has one order on every disk. A hidden file (its name begins with a dot) is
/// never a frame. Whether the pictures are one sequence, whole and countable, is <see cref="Read"/>'s to say.</summary>
public static class ImageSequence
{
    private static readonly Regex PrintfNumber = new(@"%(0?\d*)d", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>True for a folder or a pattern: an image's file name with a printf number or a run of hashes in it. A file of exactly that
    /// name is that file, whatever is in its name.</summary>
    public static bool IsSequenceLocation(string location)
    {
        if (string.IsNullOrWhiteSpace(location))
            return false;
        if (Directory.Exists(location))
            return true;
        return IsImageFile(location) && SequenceFrames.Placeholder(Path.GetFileName(location)) is not null && !File.Exists(location);
    }

    public static bool IsImageFile(string path) => SequenceFrames.IsImageName(path);

    /// <summary>Whether the folder a sequence's pictures are in is there: the location itself, or the one its pattern is in.</summary>
    public static bool FolderExists(string location)
    {
        ArgumentNullException.ThrowIfNull(location);
        return Directory.Exists(location) || (SequenceFrames.Placeholder(Path.GetFileName(location)) is not null && Directory.Exists(FolderOf(location)));
    }

    /// <summary>What the pictures at a location are as one sequence: the same ones <see cref="Resolve"/> gives, in the same order, when they
    /// are one; the words why not when they are not.</summary>
    public static SequenceReading Read(string location)
    {
        ArgumentNullException.ThrowIfNull(location);
        try
        {
            if (!Directory.Exists(location))
            {
                var dir = FolderOf(location);
                var pattern = Path.GetFileName(location);
                if (SequenceFrames.Placeholder(pattern) is null)
                    dir = location;
                return Directory.Exists(dir)
                    ? SequenceFrames.Read(NamesIn(dir), pattern, OperatingSystem.IsWindows())
                    : new SequenceReading { Problem = "no folder " + SequenceFrames.Shown(dir), None = true };
            }
            var read = SequenceFrames.Read(NamesIn(location));
            if (!read.None)
                return read;
            return read with
            {
                Problem = TakeFromSet(location) is { } take ? $"no pictures here — this is a Patterns set: import {take}"
                    : "no pictures in " + SequenceFrames.Shown(Path.GetFileName(Path.TrimEndingDirectorySeparator(location))),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SequenceReading { Problem = "the folder cannot be read: " + ex.Message };
        }
    }

    private static IEnumerable<string> NamesIn(string folder) => Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f));

    private static string FolderOf(string location) => Path.GetDirectoryName(location) is { Length: > 0 } dir ? dir : ".";

    /// <summary>The first folder of pictures in a set Patterns wrote ("p0001/1920x1080"): a person's folder, and in it one for each size.
    /// Null when the folder is no such set.</summary>
    private static string? TakeFromSet(string folder)
    {
        static IEnumerable<string> In(string folder, Func<string, bool> named) =>
            Directory.EnumerateDirectories(folder).Select(d => Path.GetFileName(d)).Where(named).Order(StringComparer.Ordinal);
        return IsPerson(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)))
            ? In(folder, IsSize).FirstOrDefault()
            : In(folder, IsPerson).SelectMany(person => In(Path.Combine(folder, person), IsSize).Select(size => person + "/" + size)).FirstOrDefault();
    }

    private static bool IsPerson(string name) => name.Length == 5 && name[0] == 'p' && !name.AsSpan(1).ContainsAnyExceptInRange('0', '9');

    private static bool IsSize(string name)
    {
        var x = name.IndexOf('x', StringComparison.Ordinal);
        return x is > 0 and < 6 && name.Length - x is > 1 and < 7
            && !name.AsSpan(0, x).ContainsAnyExceptInRange('0', '9') && !name.AsSpan(x + 1).ContainsAnyExceptInRange('0', '9');
    }

    /// <summary>The frames of a sequence in order (empty when none match).</summary>
    public static IReadOnlyList<string> Resolve(string location)
    {
        if (Directory.Exists(location))
        {
            var files = Directory.EnumerateFiles(location).Where(f => IsImageFile(f) && !SequenceFrames.IsHidden(Path.GetFileName(f))).ToList();
            files.Sort(NaturalComparer.Instance);
            return files;
        }
        var dir = Path.GetDirectoryName(location);
        if (string.IsNullOrEmpty(dir))
            dir = ".";
        if (!Directory.Exists(dir))
            return [];
        var regex = PatternRegex(Path.GetFileName(location));
        var numbered = new List<(long Number, string Path)>();
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var name = Path.GetFileName(file);
            var m = regex.Match(name);
            if (m.Success && !SequenceFrames.IsHidden(name) && long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                numbered.Add((n, file));
        }
        numbered.Sort((a, b) => a.Number != b.Number ? a.Number.CompareTo(b.Number) : string.CompareOrdinal(a.Path, b.Path));
        return numbered.ConvertAll(x => x.Path);
    }

    // The file-name pattern as an anchored regex whose one group is the frame number.
    private static Regex PatternRegex(string name)
    {
        var sb = new StringBuilder("^");
        var i = 0;
        var numbered = false;
        while (i < name.Length)
        {
            var printf = numbered ? Match.Empty : PrintfNumber.Match(name, i);
            if (printf.Success && printf.Index == i)
            {
                var width = printf.Groups[1].Value.TrimStart('0');
                sb.Append(width.Length > 0 ? @"(\d{" + width + ",})" : @"(\d+)");
                i += printf.Length;
                numbered = true;
                continue;
            }
            if (!numbered && name[i] == '#')
            {
                var run = 0;
                while (i + run < name.Length && name[i + run] == '#')
                    run++;
                sb.Append(@"(\d{").Append(run.ToString(CultureInfo.InvariantCulture)).Append(",})");
                i += run;
                numbered = true;
                continue;
            }
            sb.Append(Regex.Escape(name[i].ToString()));
            i++;
        }
        sb.Append('$');
        return new Regex(sb.ToString(), RegexOptions.CultureInvariant | (OperatingSystem.IsWindows() ? RegexOptions.IgnoreCase : RegexOptions.None),
            TimeSpan.FromSeconds(1));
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
