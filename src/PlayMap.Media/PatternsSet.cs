using PlayMap.Core.Media;
using PlayMap.Core.Time;

namespace PlayMap.Media;

/// <summary>What Patterns left beside a folder of its pictures: a set it is still writing, or the list it wrote last. It is looked for in
/// the pictures' folder and the two above it (a set is person, size, picture) and no further, the nearest list counts, and nothing the list
/// names is opened: the folder is listed, and the two are compared.</summary>
internal readonly record struct PatternsSet
{
    /// <summary>How many folders up from the pictures a set's own folder can be.</summary>
    private const int Above = 2;

    /// <summary>The rate the list gives; null without a list that gives one.</summary>
    public FrameRate? Rate { get; private init; }

    /// <summary>Why the pictures are not taken; "" when nothing beside them speaks against it.</summary>
    public string Problem { get; private init; }

    /// <summary>Why a list that is there is not used; "" when none is, or it is used.</summary>
    public string Note { get; private init; }

    private static readonly PatternsSet None = new() { Problem = "", Note = "" };

    /// <summary>Whether Patterns' list or its mark of an unfinished set stands by the pictures: looked for, not read.</summary>
    public static bool Beside(string location) =>
        Folders(location).Any(f => File.Exists(Path.Combine(f.Folder, PatternsExportList.UnfinishedName)) || File.Exists(Path.Combine(f.Folder, PatternsExportList.FileName)));

    /// <summary>What stands by the pictures at a sequence's location (a folder, or a pattern in one). Reads the disk.</summary>
    public static PatternsSet Read(string location)
    {
        try
        {
            var folders = Folders(location);
            if (folders.Exists(f => File.Exists(Path.Combine(f.Folder, PatternsExportList.UnfinishedName))))
                return None with { Problem = "Patterns has not finished this set" };
            var (folder, under) = folders.Find(f => File.Exists(Path.Combine(f.Folder, PatternsExportList.FileName)));
            if (folder is null)
                return None;
            PatternsExportList list;
            using (var stream = new FileStream(Path.Combine(folder, PatternsExportList.FileName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1))
                list = PatternsExportList.Read(stream, under, OperatingSystem.IsWindows());
            if (list.Unused.Length > 0)
                return None with { Note = list.Unused };
            var here = new Dictionary<string, long>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var file in new DirectoryInfo(folders[0].Folder).EnumerateFiles())
                here[file.Name] = file.Length;
            return None with { Rate = list.Rate, Problem = list.Lacks(here) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return None with { Note = $"{PatternsExportList.FileName} is not used: {ex.Message}" };
        }
    }

    // The pictures' folder and the ones above it, nearest first, each with the way down from it to the pictures.
    private static List<(string Folder, string Under)> Folders(string location)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Directory.Exists(location) ? location : Path.GetDirectoryName(location) is { Length: > 0 } dir ? dir : "."));
        var folders = new List<(string, string)>();
        var under = "";
        for (var up = 0; up <= Above; up++)
        {
            folders.Add((folder, under));
            if (Path.GetDirectoryName(folder) is not { Length: > 0 } parent)
                break;
            under = under.Length == 0 ? Path.GetFileName(folder) : Path.GetFileName(folder) + "/" + under;
            folder = parent;
        }
        return folders;
    }
}
