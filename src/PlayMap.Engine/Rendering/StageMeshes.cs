using PlayMap.Core.Geometry;
using PlayMap.Core.Model;

namespace PlayMap.Engine.Rendering;

/// <summary>The project's meshes, loaded once per asset and shared by the solvers and the render host's stage
/// resources: a primitive is made from its parameters (<see cref="Primitives.FromAsset"/>), a file is read
/// with <see cref="MeshIO.Load"/> from the project folder. An asset is the same while its record is equal
/// (the model shares unchanged branches, so an untouched asset is the same instance); a changed asset loads
/// again. A load that fails is remembered with its reason until the asset changes, never retried per frame.
/// The reason is shown to people and other programs, so it names the file and never its folder.
/// Thread-safe; <see cref="Get"/> loads on the caller's thread, so the render thread only ever calls
/// <see cref="Peek"/>. Every mesh handed out is immutable and kept while its asset stays.</summary>
public sealed class StageMeshes
{
    private readonly record struct Loaded(MeshData? Mesh, string? Problem);

    private sealed class Entry(MeshAsset asset, Lazy<Loaded> load)
    {
        public MeshAsset Asset { get; } = asset;
        public Lazy<Loaded> Load { get; } = load;

        /// <summary>1 once <see cref="Failed"/> was raised for it.</summary>
        public int Told;

        /// <summary><see cref="ForgetFailed"/> was asked while it was here: its failure does not stand.</summary>
        public bool Forgotten;

        public bool HasFailed => Load.IsValueCreated && Load.Value.Mesh is null;
    }

    private readonly Func<string?> _folder;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <param name="projectFolder">The folder relative mesh paths are read from, asked at each load (it moves
    /// when another project is opened); null while the project has none.</param>
    public StageMeshes(Func<string?> projectFolder)
    {
        ArgumentNullException.ThrowIfNull(projectFolder);
        _folder = projectFolder;
    }

    /// <summary>Loads (files read so far, primitives made) since the cache was made.</summary>
    public int Loads { get; private set; }

    /// <summary>A mesh could not be loaded: raised once a load, on the thread that asked for it.</summary>
    public event Action? Failed;

    /// <summary>The asset's mesh, loading it now when it is not loaded yet; null when it cannot be
    /// (<see cref="Problem"/> says why). Never call it on the render thread.</summary>
    public MeshData? Get(MeshAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        var entry = EntryFor(asset);
        var mesh = entry.Load.Value.Mesh;
        if (mesh is null && Interlocked.Exchange(ref entry.Told, 1) == 0)
            Failed?.Invoke();
        return mesh;
    }

    /// <summary>The asset's mesh when it is loaded, without loading.</summary>
    public MeshData? Peek(MeshAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        lock (_gate)
            return Standing(asset) is { Load.IsValueCreated: true } e ? e.Load.Value.Mesh : null;
    }

    /// <summary>Why the asset's mesh could not be loaded, or null: what an earlier record of it (another file) failed with is not this
    /// one's.</summary>
    public string? Problem(MeshAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        lock (_gate)
            return Standing(asset) is { Load.IsValueCreated: true } e ? e.Load.Value.Problem : null;
    }

    /// <summary>A lookup by mesh id over a stage for the solvers: loads what is missing on the caller's thread.</summary>
    public Func<string, MeshData?> For(Stage stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return id => stage.Meshes.Find(id) is { } asset ? Get(asset) : null;
    }

    /// <summary>Forgets every load that failed (a file missing then), so the next build reads the file again: a file that has landed
    /// since (a backup's pull) is read; one still missing fails again with its reason. A load under way now is forgotten too if it fails: it
    /// may have looked before the file was there.</summary>
    public void ForgetFailed()
    {
        lock (_gate)
        {
            foreach (var (id, entry) in _entries.ToList())
            {
                entry.Forgotten = true;
                if (entry.HasFailed)
                    _entries.Remove(id);
            }
        }
    }

    /// <summary>Lets go of the meshes of assets the stage no longer has.</summary>
    public void Retain(Stage stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        lock (_gate)
        {
            List<string>? gone = null;
            foreach (var id in _entries.Keys)
                if (stage.Meshes.Find(id) is null)
                    (gone ??= []).Add(id);
            if (gone is not null)
                foreach (var id in gone)
                    _entries.Remove(id);
        }
    }

    /// <summary>The entry that speaks for the asset: none for an earlier record of it, nor for a load that was forgotten while it was under
    /// way and then failed. Asked under the gate.</summary>
    private Entry? Standing(MeshAsset asset) =>
        _entries.TryGetValue(asset.Id, out var e) && e.Asset == asset && !(e.Forgotten && e.HasFailed) ? e : null;

    private Entry EntryFor(MeshAsset asset)
    {
        lock (_gate)
        {
            if (Standing(asset) is { } e)
                return e;
            // One load per asset however many threads ask at once; the load itself runs outside the lock.
            e = new Entry(asset, new Lazy<Loaded>(() => Load(asset), LazyThreadSafetyMode.ExecutionAndPublication));
            _entries[asset.Id] = e;
            return e;
        }
    }

    private Loaded Load(MeshAsset asset)
    {
        lock (_gate)
            Loads++;
        var path = asset.Path;
        try
        {
            if (asset.Origin == MeshOrigin.Primitive || (asset.Path.Length == 0 && asset.Primitive.Length > 0))
                return new Loaded(Primitives.FromAsset(asset), null);
            if (string.IsNullOrWhiteSpace(asset.Path))
                return new Loaded(null, $"{asset.Name} names no file and no primitive");
            if (!Path.IsPathRooted(path))
            {
                var folder = _folder();
                if (string.IsNullOrEmpty(folder))
                    return new Loaded(null, $"{asset.Name}'s file {Path.GetFileName(path)} is relative and the project has no folder yet — save the project first");
                path = Path.Combine(folder, path);
            }
            if (!File.Exists(path))
                return new Loaded(null, $"{asset.Name}'s file {Path.GetFileName(path)} is missing");
            var file = MeshIO.Load(path);
            return file.Mesh is { TriangleCount: > 0 } mesh
                ? new Loaded(mesh, null)
                : new Loaded(null, $"{asset.Name}: {Path.GetFileName(path)} holds no triangles (a point cloud is meshed first)");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException or FormatException
            or UnauthorizedAccessException or OverflowException or IndexOutOfRangeException)
        {
            // The system's own words for a file it could not read hold its whole path.
            var why = ex is IOException or UnauthorizedAccessException ? "cannot be read" : ex.Message;
            return new Loaded(null, $"{asset.Name}'s file {Path.GetFileName(path)}: {(path.Length > 0 ? why.Replace(path, Path.GetFileName(path), StringComparison.Ordinal) : why)}");
        }
    }
}
