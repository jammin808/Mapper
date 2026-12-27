using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace PlayMap.Core.Geometry;

public static partial class MeshIO
{
    private const uint GlbMagic = 0x46546C67;
    private const uint GlbJson = 0x4E4F534A;
    private const uint GlbBin = 0x004E4942;

    /// <summary>Reads glTF 2.0 — a .gltf JSON or a binary .glb — into one mesh: every triangle primitive of
    /// every mesh node in the default scene, placed by its node's world transform (matrix or TRS), with
    /// POSITION, NORMAL, TEXCOORD_0 (top-left origin, as PlayMap keeps it) and indices. Buffers come from the
    /// GLB's binary chunk, base64 data URIs, or <paramref name="resolveUri"/> for external files. With <paramref name="import"/> the
    /// file is held to an import's rules (the files it may open are the resolver's own matter); without, a node past the depth limit
    /// is passed over. Primitives that are not separate triangles are left out either way, and the file says so.</summary>
    public static GeometryFile ReadGltf(Stream stream, Func<string, byte[]>? resolveUri = null, ModelImportRules? import = null,
        CancellationToken ct = default) => ReadGltf(stream, resolveUri, import, ofShow: false, ct);

    /// <summary>The same for a mesh a show names (<paramref name="ofShow"/>, with <paramref name="import"/>): held to the import's size, and
    /// read as it always was in all else.</summary>
    private static GeometryFile ReadGltf(Stream stream, Func<string, byte[]>? resolveUri, ModelImportRules? import, bool ofShow, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var bytes = memory.ToArray();
        byte[]? bin = null;
        ReadOnlyMemory<byte> json = bytes;
        if (bytes.Length >= 12 && BinaryPrimitives.ReadUInt32LittleEndian(bytes) == GlbMagic)
            (json, bin) = SplitGlb(bytes);
        using var doc = JsonDocument.Parse(json);
        return new GltfReader(doc.RootElement, bin, resolveUri, import, ofShow, ct).Read();
    }

    /// <summary>True for a show's glTF whose every byte is read in a moment; the names of its files and the numbers it declares are held to
    /// <paramref name="rules"/> on the way, as far as a moment goes.</summary>
    private static bool IsSmallGltf(string path, ModelImportRules rules)
    {
        // Each name is looked for on the disk, folder by folder.
        const int MostNames = 64;
        // Nodes named again, and parts placed: each is a step of the walk whatever it leads to.
        const int MostSteps = 1 << 12;
        if (LengthOf(path) == 0)
            return true;
        using var stream = File.OpenRead(path);
        if (SmallJson(stream) is not { } json)
            return false;
        using var doc = JsonDocument.Parse(json);
        var files = new OwnFiles(FolderOf(path), rules, CancellationToken.None, "");
        var names = GltfReader.Names(doc.RootElement).Take(MostNames + 1).ToArray();
        var bytes = stream.Length + names.Take(MostNames).Sum(name => new FileInfo(files.Find(name)).Length);
        var (triangles, vertices, parts) = new GltfReader(doc.RootElement, null, null, rules, ofShow: true, CancellationToken.None) { MaxAgain = MostSteps }.Count();
        return names.Length <= MostNames && bytes <= MostAtOnce && triangles <= MostAtOnce && vertices <= MostAtOnce && parts <= MostSteps;
    }

    /// <summary>A glTF's JSON, alone or a GLB's first chunk; null when it is longer than a moment's reading, or not where it should be.</summary>
    private static byte[]? SmallJson(Stream stream)
    {
        Span<byte> head = stackalloc byte[20];
        var length = stream.Length;
        if (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && BinaryPrimitives.ReadUInt32LittleEndian(head) == GlbMagic)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(head[16..]) != GlbJson)
                return null;
            length = BinaryPrimitives.ReadUInt32LittleEndian(head[12..]);
        }
        else
        {
            stream.Position = 0;
        }
        if (length > Math.Min(MostAtOnce, stream.Length - stream.Position))
            return null;
        var json = new byte[length];
        stream.ReadExactly(json);
        return json;
    }

    /// <summary>The files an imported model names, held to the model's own folder: no absolute path, drive, share or address, no step
    /// above the folder, and no link on the way, which could lead out of it. A backslash counts as a separator on every machine, so one
    /// file is judged alike everywhere. A file is read once however many buffers name it, and all of them together are held to the
    /// import's bytes before each is read. A mesh of a show in the folder <paramref name="show"/> ("" where it has none; null for an
    /// import) that lies in that folder reads what else is in it too, and by the same rules from there down.</summary>
    private sealed class OwnFiles(string folder, ModelImportRules rules, CancellationToken ct, string? show = null)
    {
        private readonly string _rule = show is null ? "a model being imported reads only the files in its own folder"
            : show.Length > 0 ? "a mesh of a show reads only the files in its own folder, or elsewhere in the show's" : "a mesh reads only the files in its own folder";

        /// <summary>The longest name looked at, and the most steps in one: a longer name is no file's, and what the walk costs grows with
        /// both.</summary>
        private const int MaxName = 4096;
        private const int MaxSteps = 64;

        private const int Piece = 1 << 24;

        private static readonly StringComparison Paths = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private readonly string _root = Ended(folder);
        private readonly string _show = show is { Length: > 0 } && Ended(folder).StartsWith(Ended(Path.GetFullPath(show)), Paths) ? Ended(Path.GetFullPath(show)) : "";
        private readonly Dictionary<string, byte[]> _read = new(StringComparer.Ordinal);
        private long _held;

        private static string Ended(string folder) => Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;

        public byte[] Read(string uri)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var full = Find(uri);
                if (_read.TryGetValue(full, out var bytes))
                    return bytes;
                // A pipe or a device has no length, and is not opened: that may never end.
                if (new FileInfo(full).Length == 0)
                    return [];
                using var stream = File.OpenRead(full);
                if (stream.Length > rules.MaxBufferBytes - _held)
                    throw new FormatException(string.Create(Inv,
                        $"the glTF's buffers hold more than {rules.MaxBufferBytes:N0} bytes in all, which an import does not take — split it first"));
                bytes = new byte[stream.Length];
                for (var at = 0; at < bytes.Length; at += Piece)
                {
                    ct.ThrowIfCancellationRequested();
                    stream.ReadExactly(bytes, at, Math.Min(Piece, bytes.Length - at));
                }
                _held += bytes.Length;
                _read[full] = bytes;
                return bytes;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // The system's own words name the machine's folders, which are not the reader's to say.
                throw new FormatException($"the glTF names a buffer that cannot be read, '{Shown(uri)}'", ex);
            }
        }

        /// <summary>The file a name means, which is there and may be read; refused with the reason otherwise.</summary>
        public string Find(string uri)
        {
            if (uri.Length > MaxName)
                throw new FormatException(string.Create(Inv, $"the glTF names its buffer by a name of {uri.Length:N0} characters, '{Shown(uri)}' — {MaxName:N0} are the most"));
            var name = Uri.UnescapeDataString(uri);
            var steps = name.Replace('\\', '/').Split('/');
            if (steps.Length > MaxSteps)
                throw new FormatException(string.Create(Inv, $"the glTF names its buffer {steps.Length:N0} folders deep, '{Shown(uri)}' — {MaxSteps} are the most"));
            if (steps[0].Length == 0 || uri.Split('/')[0].Contains(':', StringComparison.Ordinal)
                || (steps[0].Length > 1 && steps[0][1] == ':' && char.IsAsciiLetter(steps[0][0])))
                throw new FormatException($"the glTF names its buffer by an absolute path or an address, '{Shown(uri)}' — {_rule}");
            var depth = 0;
            var above = false;
            foreach (var step in steps.Where(s => s.Length > 0 && s != "."))
            {
                depth += step == ".." ? -1 : 1;
                above |= depth < 0;
            }
            var full = Path.GetFullPath(Path.Combine(folder, name));
            var root = !above && full.StartsWith(_root, StringComparison.Ordinal) ? _root : _show.Length > 0 && full.StartsWith(_show, Paths) ? _show
                : throw new FormatException($"the glTF names its buffer outside its folder, '{Shown(uri)}' — {_rule}");
            // From that folder down, and no further than the first link: to look at a deeper name is to follow the link before it.
            var end = root.Length - 1;
            while (end < full.Length - 1)
            {
                var next = full.IndexOf(Path.DirectorySeparatorChar, end + 1);
                end = next < 0 ? full.Length : next;
                var at = full[..end];
                if (new FileInfo(at).LinkTarget is not null)
                    throw new FormatException($"the glTF names its buffer through a link, '{Shown(at[root.Length..])}' in '{Shown(uri)}' — {_rule}");
                if (!Path.Exists(at))
                    throw new UnsettledException($"the glTF names a buffer that is not there, '{Shown(uri)}'");
            }
            return full;
        }
    }

    /// <summary>A name out of a file from elsewhere, as words may carry it: 80 characters at most, none of them a control.</summary>
    private static string Shown(string name)
    {
        var clean = new string([.. name.Take(80).Select(c => char.IsControl(c) ? '?' : c)]);
        return name.Length > 80 ? clean + "…" : clean;
    }

    private static (ReadOnlyMemory<byte> Json, byte[]? Bin) SplitGlb(byte[] bytes)
    {
        var length = (int)Math.Min(bytes.Length, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8)));
        var at = 12;
        ReadOnlyMemory<byte> json = default;
        byte[]? bin = null;
        while (at + 8 <= length)
        {
            var declared = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
            var type = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 4));
            // Compared unsigned: a length past two billion read as a negative one would step back, and the walk would never end.
            if (at + 8 + (long)declared > length)
                throw new FormatException("A GLB chunk runs past the file.");
            var chunkLength = (int)declared;
            if (type == GlbJson)
                json = bytes.AsMemory(at + 8, chunkLength);
            else if (type == GlbBin && bin is null)
                bin = bytes.AsSpan(at + 8, chunkLength).ToArray();
            at += 8 + ((chunkLength + 3) & ~3);
        }
        if (json.IsEmpty)
            throw new FormatException("The GLB has no JSON chunk.");
        return (json, bin);
    }

    /// <summary>A glTF's document, read into a mesh. What a node, a part of a mesh, an accessor or a buffer view says is read once however often
    /// it is placed or named, so that a placing costs what it places and never the length of the text that says it.</summary>
    private sealed class GltfReader(JsonElement root, byte[]? glbBin, Func<string, byte[]>? resolve, ModelImportRules? import, bool ofShow, CancellationToken ct)
    {
        private const int MaxDepth = 64;

        /// <summary>How often a file may name nodes over and above one time each, whether or not they are there: each step down can double
        /// them, so without an end a few nodes make a walk that has none.</summary>
        public int MaxAgain { get; init; } = 1_000_000;

        /// <summary>True for a model being imported, which is refused where a show's mesh is read as it always was.</summary>
        private readonly bool _strict = import is not null && !ofShow;

        /// <summary>The most values an import takes from accessors with no buffer view, as placed: glTF reads such an accessor as zeros,
        /// so its count costs the file nothing.</summary>
        private const int MaxZeros = 65_536;

        // The document's arrays, each taken out once: a lookup is one step however many parts a model has.
        private readonly IReadOnlyList<JsonElement> _nodes = Array(root, "nodes");
        private readonly IReadOnlyList<JsonElement> _meshes = Array(root, "meshes");
        private readonly IReadOnlyList<JsonElement> _accessors = Array(root, "accessors");
        private readonly IReadOnlyList<JsonElement> _views = Array(root, "bufferViews");
        private readonly IReadOnlyList<JsonElement> _bufferList = Array(root, "buffers");

        /// <summary>The one extension that changes how geometry is stored and is read here: integer positions, normals and UVs, which
        /// <see cref="Accessor"/> takes as it takes floats.</summary>
        private const string ReadExtension = "KHR_mesh_quantization";

        /// <summary>The extensions that say only how a model looks: how its textures are stored and laid on it, its materials, its lights.
        /// Nothing of a look is read here, so the geometry of a file that requires one is whole without it. Each is named: one that is
        /// not known may change geometry, whatever its name begins with.</summary>
        private static readonly HashSet<string> LookExtensions = new(StringComparer.Ordinal)
        {
            "KHR_texture_basisu", "KHR_texture_transform", "EXT_texture_webp", "EXT_texture_avif", "MSFT_texture_dds",
            "KHR_materials_anisotropy", "KHR_materials_clearcoat", "KHR_materials_common", "KHR_materials_diffuse_transmission",
            "KHR_materials_dispersion", "KHR_materials_emissive_strength", "KHR_materials_ior", "KHR_materials_iridescence",
            "KHR_materials_pbrSpecularGlossiness", "KHR_materials_sheen", "KHR_materials_specular", "KHR_materials_transmission",
            "KHR_materials_unlit", "KHR_materials_variants", "KHR_materials_volume", "KHR_materials_volume_scatter",
            "KHR_techniques_webgl", "MSFT_packing_normalRoughnessMetallic", "MSFT_packing_occlusionRoughnessMetallic",
            "KHR_lights_punctual", "EXT_lights_ies", "EXT_lights_image_based",
        };

        private readonly Dictionary<int, byte[]> _buffers = [];
        private readonly List<float> _pos = [];
        private readonly List<float> _nor = [];
        private readonly List<float> _uv = [];
        private readonly List<uint> _idx = [];
        private bool _anyNormal;
        private bool _anyUv;
        private bool _everyUv = true;

        /// <summary>The nodes an import has walked: each is reached once.</summary>
        private readonly HashSet<int> _walked = [];

        /// <summary>The nodes named in this walk, each time they are.</summary>
        private long _named;

        private readonly record struct Node(Matrix4x4 Local, int? Mesh, int[] Children);

        /// <summary>A primitive: what it is where it is not read ("" where it is), the accessors its vertices lie in and that of its indices.</summary>
        private readonly record struct Part(string LeftOut, (int Position, int Normal, int Uv) Of, int? Indices);

        /// <summary>Where an accessor's values lie, as its file says it: no buffer where they are all zeros.</summary>
        private readonly record struct Stored(int Count, int ComponentType, bool Normalised, int Components, int? Buffer, long Start, int? Stride);

        /// <summary>Where a buffer view's bytes begin, in which buffer, and how far apart its elements lie where it says so.</summary>
        private readonly record struct View(int Buffer, long Start, int? Stride);

        private readonly Dictionary<int, Node> _nodesRead = [];
        private readonly Dictionary<int, Part[]> _partsRead = [];
        private readonly Dictionary<int, Stored> _storedRead = [];
        private readonly Dictionary<int, View> _viewsRead = [];
        private readonly Dictionary<int, (long Values, long Zeros)> _countsRead = [];

        /// <summary>What <paramref name="read"/> makes of a thing by its number, worked out the first time it is asked for.</summary>
        private static T Once<T>(Dictionary<int, T> held, int index, Func<int, T> read)
        {
            if (!held.TryGetValue(index, out var of))
                held[index] = of = read(index);
            return of;
        }

        /// <summary>The primitives left out, by what they are.</summary>
        private readonly SortedDictionary<string, int> _leftOut = new(StringComparer.Ordinal);

        /// <summary>The extensions of its look an import requires, which are not read.</summary>
        private readonly SortedSet<string> _look = new(StringComparer.Ordinal);

        /// <summary>What an import's meshes declare, each worked out once, and the sum of them as placed so far.</summary>
        private readonly Dictionary<int, Declared> _declared = [];
        private Declared _placed;

        public GeometryFile Read()
        {
            if (_strict)
                OnlyExtensionsReadHere();
            // The whole of what is placed is counted before any of it is read.
            if (import is not null)
                Count();
            Place(AddMesh);
            var vertexCount = _pos.Count / 3;
            var normals = _anyNormal ? [.. _nor] : System.Array.Empty<float>();
            var uvs = _anyUv ? [.. _uv] : System.Array.Empty<float>();
            if (normals.Length != 0 && normals.Length != vertexCount * 3)
                normals = [];
            if (uvs.Length != 0 && uvs.Length != vertexCount * 2)
                uvs = [];
            return new GeometryFile(new MeshData([.. _pos], normals, uvs, [.. _idx]), null, [])
            {
                LeftOut = string.Join("; ", LeftOutWords()),
                UvsOnEveryPart = _everyUv || !_anyUv,
            };
        }

        /// <summary>The triangles, vertices and parts the file places, by what its accessors declare, held to the import's most.</summary>
        public (long Triangles, long Vertices, long Parts) Count()
        {
            Place((mesh, _) => CountIn(mesh));
            return (_placed.Triangles, _placed.Vertices, _placed.Primitives);
        }

        /// <summary>The files a document names for its buffers.</summary>
        public static IEnumerable<string> Names(JsonElement document) => Array(document, "buffers")
            .Select(b => b.ValueKind == JsonValueKind.Object && b.TryGetProperty("uri", out var uri) && uri.ValueKind == JsonValueKind.String ? uri.GetString()! : "data:")
            .Where(name => !name.StartsWith("data:", StringComparison.Ordinal));

        private IEnumerable<string> LeftOutWords()
        {
            if (_leftOut.Count > 0)
                yield return "left out, as only separate triangles are read: " + string.Join(", ", _leftOut.Select(k => string.Create(Inv, $"{k.Value:N0} × {k.Key}")));
            if (_look.Count > 0)
                yield return "left out, as only the shape is read and not the look: " + string.Join(", ", _look);
        }

        /// <summary>Every mesh the file places, with its world transform, in the order the scene lists them.</summary>
        private void Place(Action<int, Matrix4x4> each)
        {
            _walked.Clear();
            _named = 0;
            if (_nodes.Count == 0)
            {
                // No scene graph: every mesh as it stands.
                for (var m = 0; m < _meshes.Count; m++)
                    each(m, Matrix4x4.Identity);
                return;
            }
            foreach (var n in SceneRoots())
                Walk(each, n, Matrix4x4.Identity, 0);
            // With no scene the roots are the nodes no other lists, so a node not reached hangs on a loop.
            if (_strict && _walked.Count < _nodes.Count && Array(root, "scenes").Count == 0)
                throw new FormatException("The glTF's nodes make a loop, so what hangs on it has no place.");
        }

        /// <summary>glTF asks that a file be refused when it requires an extension the reader does not have: its geometry may be stored in
        /// a way that would be read as something else (a compressed mesh reads as zeros). One that says only how the model looks is
        /// passed over and named.</summary>
        private void OnlyExtensionsReadHere()
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("extensionsRequired", out var required))
                return;
            foreach (var e in required.ValueKind == JsonValueKind.Array ? required.EnumerateArray().ToArray() : [required])
            {
                var name = e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText();
                if (LookExtensions.Contains(name))
                    _look.Add(name);
                else if (name != ReadExtension)
                    throw new NotSupportedException($"The glTF requires the extension {Shown(name)}, which is not read here — export the model without it.");
            }
        }

        private IEnumerable<int> SceneRoots()
        {
            var scenes = Array(root, "scenes");
            if (scenes.Count > 0)
            {
                var s = root.TryGetProperty("scene", out var si) ? si.GetInt32() : 0;
                return Array(scenes[Math.Clamp(s, 0, scenes.Count - 1)], "nodes").Select(e => e.GetInt32()).ToArray();
            }
            // No scenes: the nodes nobody lists as a child.
            var children = new HashSet<int>();
            foreach (var n in _nodes)
                foreach (var c in Array(n, "children"))
                    children.Add(c.GetInt32());
            return Enumerable.Range(0, _nodes.Count).Where(i => !children.Contains(i)).ToArray();
        }

        private void Walk(Action<int, Matrix4x4> each, int index, Matrix4x4 parent, int depth)
        {
            ct.ThrowIfCancellationRequested();
            if (import is not null && ++_named > _nodes.Count + (long)MaxAgain)
                throw new UnsettledException(string.Create(Inv, $"The glTF names nodes more than {MaxAgain:N0} times over: a node has one parent and is in no loop, and what it names is there."));
            if (index < 0 || index >= _nodes.Count)
                return;
            if (_strict && !_walked.Add(index))
                throw new FormatException(string.Create(Inv, $"glTF node {index} is reached twice: a node has one parent and is in no loop."));
            if (depth > MaxDepth)
            {
                if (_strict)
                    throw new FormatException(string.Create(Inv, $"The glTF's nodes are nested more than {MaxDepth} deep."));
                return;
            }
            var node = Once(_nodesRead, index, NodeAt);
            var world = node.Local * parent;
            if (node.Mesh is { } mesh)
                each(mesh, world);
            foreach (var c in node.Children)
                Walk(each, c, world, depth + 1);
        }

        private Node NodeAt(int index) => new(Local(_nodes[index]), _nodes[index].TryGetProperty("mesh", out var mesh) ? mesh.GetInt32() : null,
            [.. Array(_nodes[index], "children").Select(c => c.GetInt32())]);

        /// <summary>The node's local transform in System.Numerics' row-vector convention. glTF stores its
        /// column-vector matrices column-major, which is the same 16 numbers row-major for row vectors.</summary>
        private static Matrix4x4 Local(JsonElement node)
        {
            if (node.TryGetProperty("matrix", out var m))
            {
                var v = Vec(m, 16);
                return new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
            }
            var s = node.TryGetProperty("scale", out var se) ? Vec(se, 3) : [1, 1, 1];
            var r = node.TryGetProperty("rotation", out var re) ? Vec(re, 4) : [0, 0, 0, 1];
            var t = node.TryGetProperty("translation", out var te) ? Vec(te, 3) : [0, 0, 0];
            return Matrix4x4.CreateScale(s[0], s[1], s[2])
                * Matrix4x4.CreateFromQuaternion(new Quaternion(r[0], r[1], r[2], r[3]))
                * Matrix4x4.CreateTranslation(t[0], t[1], t[2]);
        }

        private static float[] Vec(JsonElement e, int least)
        {
            var values = e.EnumerateArray().Select(x => x.GetSingle()).ToArray();
            return values.Length >= least ? values
                : throw new FormatException(string.Create(Inv, $"A glTF node's transform has {values.Length} numbers where it needs {least}."));
        }

        private void AddMesh(int meshIndex, Matrix4x4 world)
        {
            if (meshIndex < 0 || meshIndex >= _meshes.Count)
                return;
            Matrix4x4.Invert(world, out var inverse);
            var normalMatrix = Matrix4x4.Transpose(inverse);
            var mirrored = world.GetDeterminant() < 0;
            // An import takes in once the vertices that several primitives of a mesh share. Every other reader keeps a copy for each
            // primitive, so the mesh a saved project was worked on keeps its vertices' numbers.
            var shared = !_strict ? null : new Dictionary<(int, int, int), (uint First, int Count)>();
            foreach (var (leftOut, key, indexed) in Once(_partsRead, meshIndex, PartsOf))
            {
                ct.ThrowIfCancellationRequested();
                if (leftOut.Length > 0)
                {
                    _leftOut[leftOut] = _leftOut.GetValueOrDefault(leftOut) + 1;
                    continue;
                }
                if (shared is null || !shared.TryGetValue(key, out var pool))
                {
                    pool = AddVertices(key, world, normalMatrix);
                    shared?.Add(key, pool);
                }
                var (baseIndex, count) = pool;
                var indices = indexed is { } ia
                    ? Indices(ia)
                    : Enumerable.Range(0, count).Select(x => (uint)x).ToArray();
                for (var t = 0; t + 2 < indices.Length; t += 3)
                {
                    var (a, b, c) = (indices[t], indices[t + 1], indices[t + 2]);
                    if (a >= count || b >= count || c >= count)
                        throw new FormatException("A glTF index points past its primitive's vertices.");
                    _idx.AddRange(mirrored ? [baseIndex + a, baseIndex + c, baseIndex + b] : [baseIndex + a, baseIndex + b, baseIndex + c]);
                }
            }
        }

        private Part[] PartsOf(int meshIndex) => [.. Array(_meshes[meshIndex], "primitives").Select(prim =>
        {
            ct.ThrowIfCancellationRequested();
            var mode = prim.TryGetProperty("mode", out var me) ? me.GetInt32() : 4;
            if (mode == 4 && prim.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty("POSITION", out _))
                return new Part("", VerticesOf(attributes), prim.TryGetProperty("indices", out var ia) ? ia.GetInt32() : null);
            return new Part(mode switch
            {
                0 => "points",
                1 => "lines",
                2 => "line loop",
                3 => "line strip",
                4 => "triangles without positions",
                5 => "triangle strip",
                6 => "triangle fan",
                _ => "unknown kind",
            }, default, null);
        })];

        /// <summary>The accessors a primitive's vertices lie in: positions, normals and UVs, −1 for one it has not.</summary>
        private static (int Position, int Normal, int Uv) VerticesOf(JsonElement attributes) =>
            (IndexOf(attributes, "POSITION"), IndexOf(attributes, "NORMAL"), IndexOf(attributes, "TEXCOORD_0"));

        private static int IndexOf(JsonElement of, string name)
        {
            if (!of.TryGetProperty(name, out var accessor))
                return -1;
            return accessor.ValueKind == JsonValueKind.Number && accessor.TryGetInt32(out var index) && index >= 0
                ? index : throw new FormatException("A glTF accessor index is out of range.");
        }

        private (uint First, int Count) AddVertices((int Position, int Normal, int Uv) of, Matrix4x4 world, Matrix4x4 normalMatrix)
        {
            var positions = Accessor(of.Position, 3);
            var count = positions.Length / 3;
            var normals = of.Normal >= 0 ? Accessor(of.Normal, 3) : null;
            var uvs = of.Uv >= 0 ? Accessor(of.Uv, 2) : null;
            var first = (uint)(_pos.Count / 3);
            for (var i = 0; i < count; i++)
            {
                var p = Vector3.Transform(new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]), world);
                _pos.AddRange([p.X, p.Y, p.Z]);
                var n = normals is not null
                    ? Vector3.Normalize(Vector3.TransformNormal(new Vector3(normals[i * 3], normals[i * 3 + 1], normals[i * 3 + 2]), normalMatrix))
                    : Vector3.Zero;
                _nor.AddRange([n.X, n.Y, n.Z]);
                _uv.AddRange(uvs is not null ? [uvs[i * 2], uvs[i * 2 + 1]] : [0f, 0f]);
            }
            _anyNormal |= normals is not null;
            _anyUv |= uvs is not null;
            _everyUv &= uvs is not null;
            return (first, count);
        }

        /// <summary>What a mesh's accessors declare: its triangles, the vertices it takes (once where its primitives share them and are taken in
        /// so, by the longest of the attributes read for them), its primitives, and the values no buffer holds.</summary>
        private readonly record struct Declared(long Triangles, long Vertices, long Primitives, long Zeros)
        {
            public static Declared operator +(Declared a, Declared b) =>
                new(a.Triangles + b.Triangles, a.Vertices + b.Vertices, a.Primitives + b.Primitives, a.Zeros + b.Zeros);
        }

        /// <summary>One placing of a mesh against the import's limit, by what its accessors declare and with none of them read: a mesh
        /// placed many times counts each time.</summary>
        private void CountIn(int meshIndex)
        {
            if (meshIndex < 0 || meshIndex >= _meshes.Count)
                return;
            _placed += Once(_declared, meshIndex, DeclaredBy);
            var most = import!.MaxTriangles;
            if (_placed.Triangles > most || _placed.Vertices > import.MaxVertices || _placed.Primitives > most)
                throw new FormatException(string.Create(Inv,
                    $"The glTF places more than {most:N0} triangles, or the {import.MaxVertices:N0} vertices they can have: {_placed.Triangles:N0} triangles and {_placed.Vertices:N0} vertices in {_placed.Primitives:N0} parts by the mesh that passed it, a mesh counted each time it is placed — thin or split it first."));
            if (_strict && _placed.Zeros > MaxZeros)
                throw new FormatException(string.Create(Inv,
                    $"The glTF declares {_placed.Zeros:N0} values that no buffer holds, which would all be zeros — {MaxZeros:N0} are the most taken; export the model again."));
        }

        private Declared DeclaredBy(int meshIndex)
        {
            var sum = default(Declared);
            var seen = new HashSet<(int, int, int)>();
            foreach (var (leftOut, of, indexed) in Once(_partsRead, meshIndex, PartsOf))
            {
                ct.ThrowIfCancellationRequested();
                sum += new Declared(0, 0, 1, 0);
                if (leftOut.Length > 0)
                    continue;
                var positions = Count(of.Position);
                if (seen.Add(of) || !_strict)
                {
                    var (normals, uvs) = (Count(of.Normal), Count(of.Uv));
                    sum += new Declared(0, Math.Max(positions.Values, Math.Max(normals.Values, uvs.Values)), 0, positions.Zeros + normals.Zeros + uvs.Zeros);
                }
                var indices = indexed is { } ia ? Count(ia) : (positions.Values, Zeros: 0);
                sum += new Declared(indices.Values / 3, 0, 0, indices.Zeros);
            }
            return sum;
        }

        /// <summary>How many values an accessor declares, and how many of them no buffer holds (−1: no accessor, none).</summary>
        private (long Values, long Zeros) Count(int index) => index == -1 ? default : Once(_countsRead, index, at =>
        {
            var a = AccessorAt(at);
            var count = CountOf(a);
            return (count, a.TryGetProperty("bufferView", out _) ? 0 : count);
        });

        private static int CountOf(JsonElement accessor)
        {
            var count = accessor.GetProperty("count").GetInt32();
            return count >= 0 ? count : throw new FormatException(string.Create(Inv, $"A glTF accessor declares {count} elements, which cannot be held."));
        }

        private JsonElement AccessorAt(int index)
        {
            var a = index >= 0 && index < _accessors.Count ? _accessors[index] : throw new FormatException("A glTF accessor index is out of range.");
            return a.TryGetProperty("sparse", out _) ? throw new NotSupportedException("Sparse glTF accessors are not read.") : a;
        }

        /// <summary>The vertices an accessor names, each the number it says: a float holds whole numbers only to 16,777,216.</summary>
        private uint[] Indices(int index)
        {
            if (Once(_storedRead, index, StoredAt).ComponentType != 5125)
                return [.. Accessor(index, 1).Select(x => (uint)x)];
            var (count, _, buffer, start, stride, _) = Values(index, 1);
            var result = new uint[count];
            for (var i = 0; i < count && buffer is not null; i++)
                result[i] = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan((int)(start + (long)i * stride)));
            return result;
        }

        /// <summary>An accessor's values as floats (integers as their values; normalised integers to 0..1),
        /// <paramref name="width"/> per element.</summary>
        private float[] Accessor(int index, int width)
        {
            var (count, componentType, buffer, start, stride, size) = Values(index, width);
            var normalised = _storedRead[index].Normalised;
            var result = new float[count * width];
            for (var i = 0; i < count && buffer is not null; i++)
            {
                for (var c = 0; c < width; c++)
                {
                    var s = buffer.AsSpan((int)(start + (long)i * stride + c * size), size);
                    result[i * width + c] = componentType switch
                    {
                        5126 => BinaryPrimitives.ReadSingleLittleEndian(s),
                        5125 => BinaryPrimitives.ReadUInt32LittleEndian(s),
                        5123 => normalised ? BinaryPrimitives.ReadUInt16LittleEndian(s) / 65535f : BinaryPrimitives.ReadUInt16LittleEndian(s),
                        5122 => normalised ? Math.Max(-1, BinaryPrimitives.ReadInt16LittleEndian(s) / 32767f) : BinaryPrimitives.ReadInt16LittleEndian(s),
                        5121 => normalised ? s[0] / 255f : s[0],
                        _ => normalised ? Math.Max(-1, (sbyte)s[0] / 127f) : (sbyte)s[0],
                    };
                }
            }
            return result;
        }

        /// <summary>Where an accessor's values lie. Its count is held to its buffer before memory is taken for it; one with no buffer view has
        /// no buffer and is zeros, as glTF says.</summary>
        private (int Count, int ComponentType, byte[]? Buffer, long Start, int Stride, int Size) Values(int index, int width)
        {
            var (count, componentType, _, components, held, start, apart) = Once(_storedRead, index, StoredAt);
            if (components < width)
                throw new FormatException("A glTF accessor has fewer components than its attribute needs.");
            if ((long)count * width > System.Array.MaxLength)
                throw new FormatException(string.Create(Inv, $"A glTF accessor declares {count} elements, which cannot be held."));
            if (held is not { } of)
                return (count, componentType, null, 0, 0, 0);
            var buffer = Buffer(of);
            var size = componentType switch
            {
                5120 or 5121 => 1,
                5122 or 5123 => 2,
                5125 or 5126 => 4,
                _ => throw new FormatException($"Unknown glTF component type {componentType}."),
            };
            var stride = apart ?? size * components;
            // Elements that lie over each other let a few bytes be read as any number of them.
            if (_strict && stride < size * components)
                throw new FormatException(string.Create(Inv, $"A glTF buffer view's byteStride of {stride} is less than the {size * components} bytes of each element in it."));
            var last = start + (count - 1L) * stride;
            if (count > 0 && (Math.Min(start, last) < 0 || Math.Max(start, last) + (long)width * size > buffer.Length))
                throw new FormatException("A glTF accessor reads past its buffer.");
            return (count, componentType, buffer, start, stride, size);
        }

        private Stored StoredAt(int index)
        {
            var a = AccessorAt(index);
            var stored = new Stored(CountOf(a), a.GetProperty("componentType").GetInt32(), a.TryGetProperty("normalized", out var ne) && ne.GetBoolean(),
                a.GetProperty("type").GetString() switch
                {
                    "SCALAR" => 1,
                    "VEC2" => 2,
                    "VEC3" => 3,
                    "VEC4" => 4,
                    _ => throw new NotSupportedException("Matrix glTF accessors are not read."),
                }, null, 0, null);
            if (!a.TryGetProperty("bufferView", out var bv))
                return stored;
            var view = Once(_viewsRead, bv.GetInt32(), ViewAt);
            return stored with { Buffer = view.Buffer, Start = view.Start + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0), Stride = view.Stride };
        }

        private View ViewAt(int index)
        {
            var view = _views[index];
            return new View(view.GetProperty("buffer").GetInt32(), view.TryGetProperty("byteOffset", out var offset) ? offset.GetInt32() : 0,
                view.TryGetProperty("byteStride", out var stride) ? stride.GetInt32() : null);
        }

        private byte[] Buffer(int index)
        {
            if (_buffers.TryGetValue(index, out var cached))
                return cached;
            if (index < 0 || index >= _bufferList.Count)
                throw new FormatException("A glTF buffer index is out of range.");
            byte[] data;
            if (!_bufferList[index].TryGetProperty("uri", out var uri))
            {
                data = glbBin ?? throw new FormatException("A glTF buffer has no data.");
            }
            else
            {
                var u = uri.GetString() ?? "";
                if (u.StartsWith("data:", StringComparison.Ordinal))
                {
                    var comma = u.IndexOf(',', StringComparison.Ordinal);
                    data = Convert.FromBase64String(u[(comma + 1)..]);
                }
                else
                {
                    data = (resolve ?? throw new FormatException($"The glTF buffer '{u}' is an external file and no resolver was given."))(u);
                }
            }
            _buffers[index] = data;
            return data;
        }

        private static IReadOnlyList<JsonElement> Array(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().ToArray()
                : [];
    }

    /// <summary>A minimal GLB of one mesh (positions, normals, UVs in glTF's top-left convention, indices),
    /// for tests and exports.</summary>
    internal static byte[] WriteGlb(MeshData mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        using var bin = new MemoryStream();
        using (var w = new BinaryWriter(bin, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var f in mesh.Positions)
                w.Write(f);
            foreach (var f in mesh.Normals)
                w.Write(f);
            for (var i = 0; i < mesh.Uvs.Length; i += 2)
            {
                w.Write(mesh.Uvs[i]);
                w.Write(mesh.Uvs[i + 1]);
            }
            foreach (var i in mesh.Indices)
                w.Write(i);
        }
        var n = mesh.VertexCount;
        var posBytes = n * 12;
        var norBytes = mesh.HasNormals ? n * 12 : 0;
        var uvBytes = mesh.HasUvs ? n * 8 : 0;
        var idxBytes = mesh.Indices.Length * 4;
        var (min, max) = mesh.Bounds();
        var views = new List<string> { Fmt($"{{\"buffer\":0,\"byteOffset\":0,\"byteLength\":{posBytes}}}") };
        var accessors = new List<string>
        {
            Fmt($"{{\"bufferView\":0,\"componentType\":5126,\"count\":{n},\"type\":\"VEC3\",\"min\":[{min.X},{min.Y},{min.Z}],\"max\":[{max.X},{max.Y},{max.Z}]}}"),
        };
        var attributes = new List<string> { "\"POSITION\":0" };
        var offset = posBytes;
        if (mesh.HasNormals)
        {
            views.Add(Fmt($"{{\"buffer\":0,\"byteOffset\":{offset},\"byteLength\":{norBytes}}}"));
            accessors.Add(Fmt($"{{\"bufferView\":{views.Count - 1},\"componentType\":5126,\"count\":{n},\"type\":\"VEC3\"}}"));
            attributes.Add(Fmt($"\"NORMAL\":{accessors.Count - 1}"));
            offset += norBytes;
        }
        if (mesh.HasUvs)
        {
            views.Add(Fmt($"{{\"buffer\":0,\"byteOffset\":{offset},\"byteLength\":{uvBytes}}}"));
            accessors.Add(Fmt($"{{\"bufferView\":{views.Count - 1},\"componentType\":5126,\"count\":{n},\"type\":\"VEC2\"}}"));
            attributes.Add(Fmt($"\"TEXCOORD_0\":{accessors.Count - 1}"));
            offset += uvBytes;
        }
        views.Add(Fmt($"{{\"buffer\":0,\"byteOffset\":{offset},\"byteLength\":{idxBytes}}}"));
        accessors.Add(Fmt($"{{\"bufferView\":{views.Count - 1},\"componentType\":5125,\"count\":{mesh.Indices.Length},\"type\":\"SCALAR\"}}"));
        var json = Fmt($"{{\"asset\":{{\"version\":\"2.0\"}},\"scene\":0,\"scenes\":[{{\"nodes\":[0]}}],\"nodes\":[{{\"mesh\":0}}],") +
            Fmt($"\"meshes\":[{{\"primitives\":[{{\"attributes\":{{{string.Join(",", attributes)}}},\"indices\":{accessors.Count - 1}}}]}}],") +
            Fmt($"\"buffers\":[{{\"byteLength\":{bin.Length}}}],\"bufferViews\":[{string.Join(",", views)}],\"accessors\":[{string.Join(",", accessors)}]}}");
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var jsonPadded = (jsonBytes.Length + 3) & ~3;
        var binPadded = (int)((bin.Length + 3) & ~3);
        using var glb = new MemoryStream();
        using (var w = new BinaryWriter(glb, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(GlbMagic);
            w.Write(2u);
            w.Write((uint)(12 + 8 + jsonPadded + 8 + binPadded));
            w.Write((uint)jsonPadded);
            w.Write(GlbJson);
            w.Write(jsonBytes);
            for (var i = jsonBytes.Length; i < jsonPadded; i++)
                w.Write((byte)' ');
            w.Write((uint)binPadded);
            w.Write(GlbBin);
            w.Write(bin.ToArray());
            for (var i = (int)bin.Length; i < binPadded; i++)
                w.Write((byte)0);
        }
        return glb.ToArray();
    }

    private static string Fmt(FormattableString s) => s.ToString(Inv);
}
