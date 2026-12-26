namespace PlayMap.Engine.Tests;

/// <summary>A test's folder goes when nothing in it is open. Windows deletes no file that is; Linux does, and hides what a test or the
/// product left open, so there the open files are looked for first and named as Windows names them.</summary>
internal static class TestFolders
{
    public static void DeleteClosed(this DirectoryInfo folder)
    {
        if (Open(folder) is [var open, ..])
            throw new IOException($"The process cannot access the file '{open}' because it is being used by another process: this one has it open.");
        folder.Delete(recursive: true);
    }

    /// <summary>The files under a folder this process has open, by their names; none where the machine does not list them.</summary>
    public static IReadOnlyList<string> Open(DirectoryInfo folder)
    {
        const string Handles = "/proc/self/fd";
        if (!OperatingSystem.IsLinux())
            return [];
        var inside = Path.TrimEndingDirectorySeparator(folder.FullName) + "/";
        // A handle that closed between the listing and the question leads nowhere.
        return [.. Directory.EnumerateFileSystemEntries(Handles).Select(h => new FileInfo(h).LinkTarget)
            .Where(t => t?.StartsWith(inside, StringComparison.Ordinal) == true).Select(t => Path.GetFileName(t!))];
    }
}
