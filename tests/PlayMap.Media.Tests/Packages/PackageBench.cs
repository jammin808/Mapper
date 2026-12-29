using System.Buffers.Binary;
using System.Text;
using PlayMap.Core.Media.Packages;
using PlayMap.Media.Packages;

namespace PlayMap.Media.Tests.Packages;

/// <summary>A folder of its own with the package Patterns made in it, for a test to spoil.</summary>
internal sealed class PackageBench : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-package-");

    public PackageBench() => Source = Copy("source", PackageIdentityTests.Sequence);

    public string Source { get; }

    /// <summary>A node's home.</summary>
    public string Home => Path.Combine(_dir.FullName, "home");

    public string Packages => Path.Combine(Home, "packages");

    public PackageManifest Manifest => PackageManifest.Read(File.ReadAllBytes(At(PackageManifest.FileName))).Manifest!;

    public string First => Manifest.PictureOf(Manifest.Outputs[0], 0);

    public void Dispose() => _dir.Delete(recursive: true);

    public string Beside(string name) => Path.Combine(_dir.FullName, name);

    public string At(string inside) => Path.Combine(Source, inside);

    public string Copy(string name, string fixture)
    {
        fixture = PackageIdentityTests.Fixture(fixture);
        var to = Beside(name);
        foreach (var file in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
        {
            var path = Path.Combine(to, Path.GetRelativePath(fixture, file));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path);
        }
        return to;
    }

    /// <summary>Changes a file and lists it as it is now, so that the package is whole again and says something else.</summary>
    public void List(string inside, Action<byte[]> change)
    {
        var bytes = File.ReadAllBytes(At(inside));
        var was = PackageManifest.HashOf(bytes);
        change(bytes);
        File.WriteAllBytes(At(inside), bytes);
        // Two pictures may be the same bytes: the hash that follows this path is the one.
        var list = File.ReadAllText(At(PackageManifest.FileName));
        var at = list.IndexOf(was, list.IndexOf($"\"{inside}\"", list.IndexOf("\"files\"", StringComparison.Ordinal), StringComparison.Ordinal), StringComparison.Ordinal);
        File.WriteAllText(At(PackageManifest.FileName), list.Remove(at, was.Length).Insert(at, PackageManifest.HashOf(bytes)));
    }

    /// <summary>One text of the package's list, there exactly once, for another.</summary>
    public void Say(string from, string to)
    {
        var text = File.ReadAllText(At(PackageManifest.FileName));
        Assert.Equal(2, text.Split(from).Length);
        File.WriteAllText(At(PackageManifest.FileName), text.Replace(from, to, StringComparison.Ordinal));
    }

    public static void Approve(string folder, string package, string by = "Mara Fenn") => File.WriteAllText(Path.Combine(folder, PackageManifest.ApprovalName),
        $"{{ \"kind\": \"patterns package approval\", \"version\": 1, \"package\": \"{package}\", \"by\": \"{by}\", \"at\": \"2026-12-24T15:06:55Z\" }}");

    /// <summary>Another byte in a file whose size and time stay.</summary>
    public static void Flip(string path)
    {
        var time = File.GetLastWriteTimeUtc(path);
        var bytes = File.ReadAllBytes(path);
        bytes[^20] ^= 1;
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, time);
    }

    /// <summary>What the home holds of packages, by name.</summary>
    public string[] Here() => Directory.Exists(Packages) ? [.. new DirectoryInfo(Packages).EnumerateFileSystemInfos().Select(i => i.Name).Order(StringComparer.Ordinal)] : [];

    public static PackageChecked Whole(string folder, PackageDisk disk, Action<PackageProgress>? progress = null, CancellationToken stop = default) =>
        PackageCheck.Run(folder, new PackageBytes(disk, progress, stop), whole: true, stop);

    /// <summary>A PNG of these parts, each with its bytes; the first has the size.</summary>
    public static byte[] Png(int width, int height, params (string Kind, byte[] Bytes)[] parts)
    {
        var png = new List<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = (8, 6);
        var length = new byte[4];
        foreach (var (kind, bytes) in parts.Prepend(("IHDR", head)))
        {
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            png.AddRange([.. length, .. Encoding.ASCII.GetBytes(kind), .. bytes, 1, 2, 3, 4]);
        }
        return [.. png];
    }
}

/// <summary>A disk that refuses the ask with a number, or does something at each.</summary>
internal class AskedDisk(Action<string, string>? ask = null) : PackageDisk
{
    public int Asks { get; private set; }

    protected void Ask(string what, string path)
    {
        Asks++;
        ask?.Invoke(what, path);
    }

    public override PackageEntry? At(string path)
    {
        Ask("at", path);
        return base.At(path);
    }

    public override IEnumerable<PackageEntry> In(string folder, string inside)
    {
        Ask("in", folder);
        return base.In(folder, inside);
    }

    public override Stream Open(string path)
    {
        Ask("open", path);
        return base.Open(path);
    }

    public override Stream Create(string path)
    {
        Ask("create", path);
        return base.Create(path);
    }

    public override void MakeFolder(string path)
    {
        Ask("folder", path);
        base.MakeFolder(path);
    }

    public override void Land(string from, string to)
    {
        Ask("land", to);
        base.Land(from, to);
    }

    public override void Replace(string from, string to)
    {
        Ask("replace", to);
        base.Replace(from, to);
    }

    public override void Remove(string folder)
    {
        Ask("remove", folder);
        base.Remove(folder);
    }

    public override long? FreeBytes(string folder)
    {
        Ask("free", folder);
        return base.FreeBytes(folder);
    }
}

/// <summary>A file as another program changes it: its bytes, the length it gives at each question, and how much was asked of it.</summary>
internal sealed class ChangingFile(byte[] bytes, params long[] lengths) : MemoryStream(bytes, writable: false)
{
    private int _question;

    public long Asked { get; private set; }

    public override long Length => lengths.Length == 0 ? base.Length : lengths[Math.Min(_question++, lengths.Length - 1)];

    public override int Read(byte[] buffer, int offset, int count)
    {
        Asked += count;
        return base.Read(buffer, offset, count);
    }
}
