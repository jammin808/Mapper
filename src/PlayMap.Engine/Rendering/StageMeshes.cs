using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Engine.Site;

namespace PlayMap.Engine.Rendering;

/// <summary>The project's meshes, loaded once per asset and shared by the solvers and the render host's stage
/// resources: a primitive is made from its parameters (<see cref="Primitives.FromAsset"/>), a file is read
/// with <see cref="MeshIO.LoadOfShow"/> from the project folder, held to the rules an import's files are, whichever line, file or undo
/// named it. An asset is the same while its record is equal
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

    /// <summary>Why the file an asset names cannot be its mesh, for a line that is about to name it: null when nothing is wrong with it, and
    /// when only the load can tell. What is not there yet is no fault, for a show may name what is still to come; and a file that is large,
    /// or on another machine, is left to the load, since nothing may wait here. A glTF is held to its own folder alone.</summary>
    public string? Refusal(MeshAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return !IsMade(asset) && Find(asset, out var problem) is { } path && problem is null && !IsAcrossTheNetwork(path) && File.Exists(path)
            ? Read(asset, path, at => MeshIO.LoadOfShowAtOnce(at, SurveyImporter.Most)).Problem
            : null;
    }

    private static bool IsMade(MeshAsset asset) => asset.Origin == MeshOrigin.Primitive || (asset.Path.Length == 0 && asset.Primitive.Length > 0);

    private static bool IsAcrossTheNetwork(string path)
    {
        if (path.StartsWith("//", StringComparison.Ordinal) || path.StartsWith(@"\\", StringComparison.Ordinal))
            return true;
        return OperatingSystem.IsWindows() && Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Network;
    }

    /// <summary>Where the file an asset names would be, or why there is no saying.</summary>
    private string? Find(MeshAsset asset, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(asset.Path))
            problem = $"{asset.Name} names no file and no primitive";
        else if (Path.IsPathRooted(asset.Path))
            return asset.Path;
        else if (_folder() is { Length: > 0 } folder)
            return Path.Combine(folder, asset.Path);
        else
            problem = $"{asset.Name}'s file {Path.GetFileName(asset.Path)} is relative and the project has no folder yet — save the project first";
        return null;
    }

    private Loaded Load(MeshAsset asset)
    {
        lock (_gate)
            Loads++;
        if (IsMade(asset))
            return Read(asset, "", _ => new GeometryFile(Primitives.FromAsset(asset), null, []));
        if (Find(asset, out var problem) is not { } path)
            return new Loaded(null, problem);
        return File.Exists(path)
            ? Read(asset, path, at => MeshIO.LoadOfShow(at, SurveyImporter.Most, _folder()))
            : new Loaded(null, $"{asset.Name}'s file {Path.GetFileName(path)} is missing");
    }

    /// <summary>What <paramref name="read"/> makes of the file: its mesh, or the reason it has none; neither where it does not say.</summary>
    private static Loaded Read(MeshAsset asset, string path, Func<string, GeometryFile?> read)
    {
        try
        {
            return read(path) switch
            {
                null => new Loaded(null, null),
                { Mesh: { TriangleCount: > 0 } mesh } => new Loaded(mesh, null),
                _ => new Loaded(null, $"{asset.Name}: {Path.GetFileName(path)} holds no triangles (a point cloud is meshed first)"),
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException or FormatException
            or UnauthorizedAccessException or OverflowException or IndexOutOfRangeException
            or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or OutOfMemoryException)
        {
            // The system's own words for a file it could not read hold its whole path; a reader's for one it could not follow mean nothing here.
            var why = ex switch
            {
                IOException or UnauthorizedAccessException => "cannot be read",
                OutOfMemoryException => "there is not the memory to read it",
                System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException => "it is damaged",
                _ => ex.Message,
            };
            return new Loaded(null, $"{asset.Name}'s file {Path.GetFileName(path)}: {(path.Length > 0 ? why.Replace(path, Path.GetFileName(path), StringComparison.Ordinal) : why)}");
        }
    }
}
