using System.Collections.Immutable;
using PlayMap.Core.Export;
using PlayMap.Engine.Host;
using PlayMap.Media;

namespace PlayMap.Engine.Export;

/// <summary>A file of this machine the show is drawn from.</summary>
/// <param name="Id">The library's item, the mesh or the output's map it is.</param>
/// <param name="Name">What a person calls it; never its place on the machine.</param>
/// <param name="Sequence">A folder of pictures, or a pattern of their names.</param>
public sealed record ExportInput(string Id, string Name, string Path, StampPart Part, bool Sequence = false);

/// <summary>The hashes of the files a set is made from and of. A file is read once: its hash is kept with its size and time in a cache of the
/// exports' own beside the node's settings, and what the library's own cache knows is taken from there, which is never written here. Any
/// thread.</summary>
internal sealed class ExportHashes(string? home) : IDisposable
{
    public const string CacheFile = "export-hashes.json";

    private readonly ContentHasher _own = new(new HashCache(home is null ? null : Path.Combine(home, CacheFile)));
    private readonly string? _library = home is null ? null : Path.Combine(home, MediaBackend.HashCacheFile);
    private readonly Lock _gate = new();
    private ContentHasher? _index;
    private DateTime _indexed;

    /// <summary>A file's hash where it is known without reading the file; null when it is not. Throws as <see cref="ReadAsync"/> does for one that
    /// is not there.</summary>
    public async Task<string?> KnownAsync(string path, bool sequence = false)
    {
        // A file that a cache does not know is read, and this one may read nothing: it stops before the first byte.
        var stopped = new CancellationToken(canceled: true);
        foreach (var hasher in new[] { _own, Index() }.OfType<ContentHasher>())
        {
            try
            {
                return await HashAsync(hasher, path, sequence, stopped).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Not in this cache.
            }
        }
        return null;
    }

    /// <summary>A file's hash, read unless it is known.</summary>
    public async Task<string> ReadAsync(string path, bool sequence, CancellationToken ct) =>
        await KnownAsync(path, sequence).ConfigureAwait(false) ?? await HashAsync(_own, path, sequence, ct).ConfigureAwait(false);

    /// <summary>A hash that was just made of a file, for the place it is in now.</summary>
    public void Remember(string path, string hash, long size) => _own.Remember(path, hash, size);

    public Task SaveAsync(CancellationToken ct) => _own.Cache!.SaveAsync(ct);

    public void Dispose()
    {
        _own.Cache?.Dispose();
        _index?.Cache?.Dispose();
    }

    private static async Task<string> HashAsync(ContentHasher hasher, string path, bool sequence, CancellationToken ct)
    {
        if (!sequence)
            return await hasher.HashAsync(path, save: false, null, ct).ConfigureAwait(false);
        var pictures = ImageSequence.Resolve(path);
        return pictures.Count == 0 ? throw new FileNotFoundException("no pictures there", path)
            : (await hasher.HashSequenceAsync(path, pictures, null, ct).ConfigureAwait(false)).Hash;
    }

    /// <summary>The library's cache as its file has it now.</summary>
    private ContentHasher? Index()
    {
        if (_library is null)
            return null;
        lock (_gate)
        {
            var written = File.GetLastWriteTimeUtc(_library);
            if (_index is null || written != _indexed)
            {
                _index?.Cache?.Dispose();
                (_index, _indexed) = (new ContentHasher(new HashCache(_library)), written);
            }
            return _index;
        }
    }
}
