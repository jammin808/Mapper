using System.Buffers;

namespace PlayMap.Core.Media.Packages;

/// <summary>What a path in a package may be, the same on every system. No path is asked of a disk before it was found to be such a one:
/// Windows signs on to a named server merely to look whether a file is there.</summary>
public static class PackagePath
{
    private const int Parts = 6;
    private const int LongestPart = 64;
    internal const int Longest = 200;

    private static readonly SearchValues<char> Letters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._-");

    /// <summary>Names of the package's own that no list has.</summary>
    private static readonly string[] Reserved =
        [PackageManifest.FileName, PackageManifest.ApprovalName, PackageManifest.UnfinishedName, PatternsExportList.UnfinishedName];

    /// <summary>A file Windows or a Mac leaves in a folder by itself.</summary>
    public static bool IsOfASystem(ReadOnlySpan<char> name) =>
        name.StartsWith("._", StringComparison.Ordinal) || Is(name, "Thumbs.db") || Is(name, "desktop.ini") || Is(name, ".DS_Store");

    /// <summary>What is wrong with a path, in words that do not repeat it, or null.</summary>
    internal static string? Trouble(string path)
    {
        if (path.Length > Longest)
            return "longer than 200 characters";
        if (path.AsSpan().Count('/') >= Parts)
            return "more than 6 parts deep";
        foreach (var range in path.AsSpan().Split('/'))
        {
            var part = path.AsSpan(range);
            if (part.IsEmpty)
                return "a path with an empty part";
            if (part.Length > LongestPart)
                return "a path with a part longer than 64 characters";
            if (!char.IsAsciiLetterOrDigit(part[0]) || part.ContainsAnyExcept(Letters))
                return "a path with a part that is not of the letters A to Z, digits, '.', '_' and '-', or does not begin with a letter or a digit";
            if (part[^1] == '.')
                return "a path with a part that ends in a dot";
            if (IsDevice(part))
                return "a path with the name of a device of Windows in it";
        }
        var name = path.AsSpan(path.LastIndexOf('/') + 1);
        foreach (var own in Reserved)
        {
            if (Is(name, own))
                return "the name of a file of the package's own, which no list has";
        }
        return IsOfASystem(name) ? "the name of a file a system leaves by itself" : null;
    }

    /// <summary>The first thing wrong with a package's paths, each alone and then against each other, or null. Two that differ by case alone,
    /// in the file or in a folder on the way, are one place on some disks and two on others.</summary>
    /// <param name="at">Where the paths stand, with "[]" for a path's place.</param>
    internal static PackageRefusal? Trouble(IReadOnlyList<string> paths, string at)
    {
        var files = new HashSet<string>(paths.Count, StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var written = folders.GetAlternateLookup<ReadOnlySpan<char>>();
        for (var i = 0; i < paths.Count; i++)
        {
            if (Trouble(paths[i]) is { } trouble)
                return PackageRefusal.Of(PackageRefusal.Path, at, i, trouble);
            if (!files.Add(paths[i]))
                return PackageRefusal.Of(PackageRefusal.Twice, at, i, "there twice, or differs from another by case alone");
            for (var end = paths[i].LastIndexOf('/'); end > 0; end = paths[i].LastIndexOf('/', end - 1))
            {
                var folder = paths[i].AsSpan(0, end);
                if (written.Add(folder))
                    continue;
                // A folder that is known is known with every folder above it.
                if (written.TryGetValue(folder, out var first) && folder.SequenceEqual(first))
                    break;
                return PackageRefusal.Of(PackageRefusal.Twice, at, i, "in a folder that differs from another by case alone");
            }
        }
        for (var i = 0; i < paths.Count; i++)
        {
            if (folders.Contains(paths[i]))
                return PackageRefusal.Of(PackageRefusal.Path, at, i, "a file, and a folder of another path");
        }
        return null;
    }

    /// <summary>A name Windows gives to a device, whatever its case and its ending.</summary>
    private static bool IsDevice(ReadOnlySpan<char> name)
    {
        var dot = name.IndexOf('.');
        var stem = dot < 0 ? name : name[..dot];
        return Is(stem, "CON") || Is(stem, "PRN") || Is(stem, "AUX") || Is(stem, "NUL")
            || (stem.Length == 4 && char.IsAsciiDigit(stem[3]) && (Is(stem[..3], "COM") || Is(stem[..3], "LPT")));
    }

    private static bool Is(ReadOnlySpan<char> name, string other) => name.Equals(other, StringComparison.OrdinalIgnoreCase);
}
