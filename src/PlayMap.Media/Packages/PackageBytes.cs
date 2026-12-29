using System.Security.Cryptography;
using PlayMap.Core.Media.Packages;

namespace PlayMap.Media.Packages;

/// <summary>Reads a package's files: each opened once, in blocks, no further than the length listed, with the stop heard between any two blocks
/// and any two files. One job has one.</summary>
internal sealed class PackageBytes(PackageDisk disk, Action<PackageProgress>? progress, CancellationToken stop)
{
    private const int BlockBytes = 4 << 20;

    private readonly byte[] _block = GC.AllocateUninitializedArray<byte>(BlockBytes);
    private long _done;

    public PackageDisk Disk => disk;

    /// <summary>What the progress counts towards.</summary>
    public long Of { get; set; }

    /// <summary>The outputs of the pictures by their path.</summary>
    public static Dictionary<string, PackageOutput> Pictures(PackageManifest manifest) => manifest.Outputs
        .SelectMany(o => Enumerable.Range(0, manifest.Frames).Select(n => (Path: manifest.PictureOf(o, n), Output: o)))
        .ToDictionary(p => p.Path, p => p.Output, StringComparer.Ordinal);

    /// <summary>All of a small file that was seen with this length; null when it has another by now.</summary>
    public byte[]? All(string folder, string inside, long size)
    {
        var bytes = new byte[size];
        using var to = new MemoryStream(bytes);
        return Take(folder, inside, size, to, null, null) ? bytes : null;
    }

    /// <summary>All of a listed file, or null when it is not as listed.</summary>
    public byte[]? Listed(string folder, PackageFile file) =>
        All(folder, file.Path, file.Size) is { } bytes && PackageManifest.HashOf(bytes) == file.Hash ? bytes : null;

    /// <summary>Reads one listed file, and writes what it reads to <paramref name="to"/>. What is wrong with it, or null.</summary>
    public PackageFinding? Read(string folder, PackageFile file, PackageOutput? output, Stream? to = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var picture = output is null ? null : new PngWalk(output.Width, output.Height);
        if (!Take(folder, file.Path, file.Size, to, hash, picture))
            return new PackageFinding(PackageFinding.Moved, file.Path);
        if (ContentHasher.Prefix + Convert.ToHexStringLower(hash.GetHashAndReset()) != file.Hash)
            return new PackageFinding(PackageFinding.Hash, file.Path);
        return picture is null or { IsWhole: true } ? null : new PackageFinding(PackageFinding.Picture, file.Path);
    }

    /// <summary>False when the file has another length than <paramref name="size"/> before or after.</summary>
    private bool Take(string folder, string inside, long size, Stream? to, IncrementalHash? hash, PngWalk? picture)
    {
        Going(tell: hash is not null);
        // What is no file at all (a pipe, a device) says it is empty, and may never answer who opens it.
        if (size == 0)
            return true;
        using var from = disk.Open(PackageDisk.Below(folder, inside));
        if (from.Length != size)
            return false;
        for (var left = size; left > 0;)
        {
            var read = from.Read(_block, 0, (int)Math.Min(left, BlockBytes));
            if (read == 0)
                return false;
            left -= read;
            var piece = _block.AsSpan(0, read);
            hash?.AppendData(piece);
            picture?.Take(piece);
            to?.Write(piece);
            _done += read;
            Going(tell: hash is not null);
        }
        return from.Length == size;
    }

    /// <summary>Whoever is told how far it is may stop it there and then. Nobody is told at the small files, one of which is the last thing a check
    /// reads: whoever is told could hold it until what was seen is old.</summary>
    private void Going(bool tell)
    {
        stop.ThrowIfCancellationRequested();
        if (!tell || progress is null)
            return;
        progress(new PackageProgress(Math.Min(_done, Of), Of));
        stop.ThrowIfCancellationRequested();
    }
}
