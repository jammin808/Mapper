using PlayMap.Core.Storage;

namespace PlayMap.Media.Packages;

/// <summary>One thing a folder holds: its path inside the package with '/', and a file's size and when it was last written.</summary>
internal readonly record struct PackageEntry(string Path, bool IsFolder, bool IsLink, long Size, DateTime WrittenUtc);

/// <summary>All that packages ask of the disk: one place where each look, read, write and rename can be refused, by the disk or by a
/// test.</summary>
internal class PackageDisk
{
    public static readonly PackageDisk Real = new();

    /// <summary>What stands at a full path, a link as itself; null where nothing does. A disk that does not answer throws and is never an
    /// absence.</summary>
    public virtual PackageEntry? At(string path)
    {
        try
        {
            return Of(File.GetAttributes(path).HasFlag(FileAttributes.Directory) ? new DirectoryInfo(path) : new FileInfo(path), "");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>What stands in one folder and not below it, as it comes. <paramref name="inside"/> is that folder's path in the package with a
    /// '/' at its end, or "".</summary>
    public virtual IEnumerable<PackageEntry> In(string folder, string inside)
    {
        foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            // Windows' listing may give a file the size and time it had before its writer closed it.
            info.Refresh();
            yield return Of(info, inside + info.Name);
        }
    }

    private static PackageEntry Of(FileSystemInfo info, string inside)
    {
        var link = info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        return new PackageEntry(inside, info is DirectoryInfo, link, info is FileInfo file && !link ? file.Length : 0, info.LastWriteTimeUtc);
    }

    public virtual Stream Open(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);

    /// <summary>A new file. It is an error for it to be there.</summary>
    public virtual Stream Create(string path) => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1);

    public virtual void MakeFolder(string path) => Directory.CreateDirectory(path);

    /// <summary>Gives a folder that is written whole its name, when all of it is on the disk.</summary>
    public virtual void Land(string from, string to) => DurableFile.MoveFolderIntoPlace(from, to);

    /// <summary>Puts a written file in another's place, whole or not at all.</summary>
    public virtual void Replace(string from, string to) => DurableFile.MoveIntoPlace(from, to);

    /// <summary>Removes a folder with all that is in it. A link in it is removed and not followed.</summary>
    public virtual void Remove(string folder) => Directory.Delete(folder, recursive: true);

    /// <summary>The bytes free where the folder is; null when nobody can tell.</summary>
    public virtual long? FreeBytes(string folder)
    {
        try
        {
            return new DriveInfo(folder).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A share has no drive of its own.
            return null;
        }
    }

    /// <summary>A path of a package below its folder.</summary>
    public static string Below(string folder, string inside) => Path.Combine(folder, inside.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>What a disk throws, and what a path the system does not take throws.</summary>
    public static bool Refuses(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException;

    /// <summary>No room left, in Windows' numbers and in the others'.</summary>
    public static bool IsFull(Exception ex) => ex.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28 or 122;
}
