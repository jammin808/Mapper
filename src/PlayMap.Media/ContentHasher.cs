using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PlayMap.Core.Storage;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Media;

/// <summary>A file's content hash, "sha256:" and 64 lowercase hex digits — the identity of a library item on
/// every node. The file is read once, sequentially, in 4 MiB blocks with the next read in flight while the last
/// is hashed; the hash is cancellable and reports progress. With a <see cref="HashCache"/>, a file whose path,
/// size and last-write time are unchanged is not read again (a 20 GB clip is hashed once per machine).</summary>
public sealed class ContentHasher
{
    public const string Prefix = "sha256:";
    private const int BlockBytes = 4 << 20;

    public ContentHasher(HashCache? cache = null) => Cache = cache;

    public HashCache? Cache { get; }

    /// <summary>The file's hash, from the cache when its size and last-write time match, else computed (and
    /// remembered).</summary>
    public Task<string> HashAsync(string path, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        HashAsync(path, save: true, progress, cancellationToken);

    /// <summary>The same for someone who hashes many files: with <paramref name="save"/> false the cache is not written, and the caller
    /// writes it once after the last. Writing it for each makes the work grow with the square of the files.</summary>
    public async Task<string> HashAsync(string path, bool save, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(path);
        var file = Followed(full);
        if (!file.Exists)
            throw new FileNotFoundException("no such file", full);
        if (Cache is not null && Cache.TryGet(full, file.Length, file.LastWriteTimeUtc, out var cached))
        {
            progress?.Report(1);
            return cached;
        }
        var hash = await ComputeAsync(full, progress, cancellationToken).ConfigureAwait(false);
        if (Cache is not null)
        {
            file = Followed(full);
            Cache.Put(full, file.Length, file.LastWriteTimeUtc, hash);
            if (save)
                await Cache.SaveAsync(cancellationToken).ConfigureAwait(false);
        }
        return hash;
    }

    /// <summary>An image sequence's hash and size: SHA-256 over "&lt;file name&gt; &lt;file hash&gt;\n" for each picture in order. The cache
    /// holds one entry for the whole sequence, at its location: the total size and a stamp over every picture's name, size and last-write
    /// time. A sequence none of whose pictures changed is known from their listing alone, and its pictures never push a clip's entry
    /// out. Pictures that changed while they were read are hashed but not remembered.</summary>
    public Task<(string Hash, long Size)> HashSequenceAsync(string location, IReadOnlyList<string> files, IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        return HashSequenceAsync(location, [.. files.Select(SequencePicture.Of)], progress, cancellationToken);
    }

    /// <summary>The same for pictures a look at their folder found. One whose bytes cannot be had is a <see cref="MediaOpenException"/> that
    /// names it.</summary>
    internal async Task<(string Hash, long Size)> HashSequenceAsync(string location, ImmutableArray<SequencePicture> files, IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(location);
        var (stamp, size) = StampOf(files);
        if (Cache is not null && Cache.TryGet(full, size, stamp, out var cached))
        {
            progress?.Report(1);
            return (cached, size);
        }
        using var manifest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var i = 0; i < files.Length; i++)
        {
            string hash;
            try
            {
                hash = await ComputeAsync(files[i].Path, null, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new MediaOpenException(files[i].Words, ex);
            }
            manifest.AppendData(Encoding.UTF8.GetBytes(files[i].Name + " " + hash + "\n"));
            progress?.Report((i + 1) / (double)files.Length);
        }
        var whole = Prefix + Convert.ToHexStringLower(manifest.GetHashAndReset());
        if (Cache is not null && files.AsSpan().SequenceEqual(files.Select(f => SequencePicture.Of(f.Path)).ToArray()))
        {
            Cache.Put(full, size, stamp, whole);
            await Cache.SaveAsync(cancellationToken).ConfigureAwait(false);
        }
        return (whole, size);
    }

    /// <summary>Takes a hash that somebody else has just made of a file, or of the pictures of a sequence, <paramref name="size"/> bytes in all.
    /// Another size there now is not what was read, and is not remembered. The caller saves the cache once, after the last.</summary>
    public void Remember(string location, string hash, long size)
    {
        ArgumentNullException.ThrowIfNull(Cache);
        var full = Path.GetFullPath(location);
        var (stamp, there) = Followed(full) is { Exists: true } file ? (file.LastWriteTimeUtc, file.Length)
            : StampOf([.. ImageSequence.Resolve(full).Select(SequencePicture.Of)]);
        if (there == size)
            Cache.Put(full, size, stamp, hash);
    }

    /// <summary>A digest as the time a cache entry keeps: its first 61 bits, for a <see cref="DateTime"/> ends below the 62nd.</summary>
    public static DateTime Stamp(ReadOnlySpan<byte> digest) =>
        new((long)(BinaryPrimitives.ReadUInt64BigEndian(digest) >> 3), DateTimeKind.Utc);

    private static (DateTime Stamp, long Size) StampOf(ImmutableArray<SequencePicture> files)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> numbers = stackalloc byte[16];
        long total = 0;
        foreach (var file in files)
        {
            if (file.Length == SequencePicture.Unreadable)
                throw new MediaOpenException(file.Words);
            // A name holds no zero byte, so one name's end is never another's beginning.
            sha.AppendData(Encoding.UTF8.GetBytes(file.Name));
            sha.AppendData([0]);
            BinaryPrimitives.WriteInt64BigEndian(numbers, file.Length);
            BinaryPrimitives.WriteInt64BigEndian(numbers[8..], file.WrittenUtc.Ticks);
            sha.AppendData(numbers);
            total += file.Length;
        }
        return (Stamp(sha.GetHashAndReset()), total);
    }

    /// <summary>The file whose bytes a path gives: a link is followed to its end, for its own size and time say nothing of them. It does not
    /// exist when the path, or what a link leads to, does not.</summary>
    public static FileInfo Followed(string path)
    {
        var file = new FileInfo(path);
        return file.Exists && file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target ? target : file;
    }

    /// <summary>Reads and hashes the whole file (no cache).</summary>
    public static async Task<string> ComputeAsync(string path, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var length = stream.Length;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var a = ArrayPool<byte>.Shared.Rent(BlockBytes);
        var b = ArrayPool<byte>.Shared.Rent(BlockBytes);
        try
        {
            long done = 0;
            var lastReport = -1.0;
            var read = await stream.ReadAsync(a.AsMemory(0, BlockBytes), cancellationToken).ConfigureAwait(false);
            while (read > 0)
            {
                // The next block is read while this one is hashed.
                var next = stream.ReadAsync(b.AsMemory(0, BlockBytes), cancellationToken);
                sha.AppendData(a, 0, read);
                done += read;
                if (progress is not null && length > 0)
                {
                    var fraction = (double)done / length;
                    if (fraction - lastReport >= 0.01 || done == length)
                    {
                        progress.Report(fraction);
                        lastReport = fraction;
                    }
                }
                read = await next.ConfigureAwait(false);
                (a, b) = (b, a);
            }
            if (length == 0)
                progress?.Report(1);
            return Prefix + Convert.ToHexStringLower(sha.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(a);
            ArrayPool<byte>.Shared.Return(b);
        }
    }

    /// <summary>True for "sha256:" and 64 lowercase hex digits.</summary>
    public static bool IsValid(string? hash)
    {
        if (hash is null || hash.Length != Prefix.Length + 64 || !hash.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        foreach (var c in hash.AsSpan(Prefix.Length))
        {
            if (!char.IsAsciiDigit(c) && c is not (>= 'a' and <= 'f'))
                return false;
        }
        return true;
    }
}

/// <summary>Remembered hashes keyed by (full path, size, last-write time), persisted to a small JSON file
/// (written whole to a temp file beside it and moved over it, so a crash never leaves half a file). A change to
/// any of the three is a different key: an edited file is hashed again, and a link has the size and time of the file it leads
/// to. An image sequence has one entry, at its location (<see cref="ContentHasher.HashSequenceAsync(string, IReadOnlyList{string},
/// IProgress{double}?, CancellationToken)"/>). Thread-safe.</summary>
public sealed class HashCache : IDisposable
{
    private const int MaxEntries = 20_000;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(PathComparer);
    private readonly SemaphoreSlim _saving = new(1, 1);
    private long _hits;
    private long _misses;
    private long _saves;

    /// <summary>A cache persisted to a file (loaded now if it exists), or kept in memory only when the file is
    /// null.</summary>
    public HashCache(string? file)
    {
        File = file;
        if (file is null || !System.IO.File.Exists(file))
            return;
        try
        {
            var doc = JsonSerializer.Deserialize<Document>(DurableFile.ReadAllText(file), Json);
            if (doc?.Entries is null)
                return;
            foreach (var e in doc.Entries)
            {
                // A row can be null, or its path or hash, whatever its type says: the file is anybody's.
                if (e is { Path.Length: > 0 } && ContentHasher.IsValid(e.Hash))
                    _entries[e.Path] = e;
            }
        }
        catch (JsonException)
        {
            // A damaged cache is only lost time: it starts empty and is rewritten on the next hash.
            _entries.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _entries.Clear();
        }
    }

    public string? File { get; }

    public long Hits => Interlocked.Read(ref _hits);
    public long Misses => Interlocked.Read(ref _misses);

    /// <summary>How often the cache was written to its file.</summary>
    public long Saves => Interlocked.Read(ref _saves);

    public int Count
    {
        get
        {
            lock (_gate)
                return _entries.Count;
        }
    }

    /// <summary>The default file: the user's local application data, PlayMap/hash-cache.json.</summary>
    public static string DefaultFile() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "PlayMap", "hash-cache.json");

    public bool TryGet(string fullPath, long size, DateTime lastWriteUtc, out string hash)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(fullPath, out var e) && e.Size == size && e.LastWriteTicks == lastWriteUtc.Ticks)
            {
                Interlocked.Increment(ref _hits);
                hash = e.Hash;
                return true;
            }
        }
        Interlocked.Increment(ref _misses);
        hash = "";
        return false;
    }

    public void Put(string fullPath, long size, DateTime lastWriteUtc, string hash)
    {
        lock (_gate)
        {
            if (_entries.Count >= MaxEntries && !_entries.ContainsKey(fullPath))
            {
                // Full: the oldest-written files go first.
                foreach (var old in _entries.Values.OrderBy(v => v.LastWriteTicks).Take(MaxEntries / 10).ToList())
                    _entries.Remove(old.Path);
            }
            _entries[fullPath] = new Entry(fullPath, size, lastWriteUtc.Ticks, hash);
        }
    }

    /// <summary>Writes the cache to its file (no-op for an in-memory cache).</summary>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (File is null)
            return;
        Document doc;
        lock (_gate)
            doc = new Document(1, [.. _entries.Values]);
        await _saving.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var dir = Path.GetDirectoryName(File);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var temp = File + ".tmp";
            await System.IO.File.WriteAllTextAsync(temp, JsonSerializer.Serialize(doc, Json), cancellationToken).ConfigureAwait(false);
            DurableFile.MoveIntoPlace(temp, File);
            Interlocked.Increment(ref _saves);
        }
        finally
        {
            _saving.Release();
        }
    }

    public void Dispose() => _saving.Dispose();

    private sealed record Entry(
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("mtime")] long LastWriteTicks,
        [property: JsonPropertyName("hash")] string Hash);

    private sealed record Document(
        [property: JsonPropertyName("version")] int Version,
        [property: JsonPropertyName("entries")] List<Entry> Entries);
}
