using System.Globalization;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Geometry;

/// <summary>What a geometry file holds: a triangle mesh, or — a file with no faces — a point cloud. A mesh's
/// vertex colours ride in <see cref="MeshColors"/> (0xRRGGBB per vertex, empty when none) because
/// <see cref="MeshData"/> carries none.</summary>
public sealed record GeometryFile(MeshData? Mesh, PointCloud? Cloud, int[] MeshColors)
{
    public bool IsMesh => Mesh is not null;

    /// <summary>The site frame the coordinates were rebased into (null: as stored).</summary>
    public SiteFrame? Site { get; init; }

    /// <summary>What the file holds that was not read, in words ("" when nothing was left out).</summary>
    public string LeftOut { get; init; } = "";

    /// <summary>False when the mesh has UVs and some of the file's parts have none: theirs are noughts.</summary>
    public bool UvsOnEveryPart { get; init; } = true;

    /// <summary>The points: the cloud as read, or the mesh's vertices with their normals and colours.</summary>
    public PointCloud ToPointCloud()
    {
        if (Cloud is not null)
            return Cloud;
        var m = Mesh!;
        var pts = new Vec3d[m.VertexCount];
        var nrm = m.HasNormals ? new Vec3d[m.VertexCount] : null;
        for (var i = 0; i < m.VertexCount; i++)
        {
            pts[i] = m.Position(i);
            if (nrm is not null)
                nrm[i] = m.Normal(i);
        }
        return new PointCloud(pts, nrm, MeshColors.Length == m.VertexCount ? MeshColors : null);
    }
}

/// <summary>Mesh and point-cloud files in and out: OBJ (read, write), PLY (ASCII and binary read; binary or
/// ASCII write), XYZ/PTS text and LAS 1.0–1.4 points (read), glTF 2.0 / GLB (read). Coordinates are kept as
/// stored (LAS is usually Z-up — <see cref="ZUpToYUp(PointCloud)"/> turns it to the stage's Y-up). UVs inside
/// PlayMap have their origin at the texture's top-left with v down (as glTF, images and the primitives do);
/// OBJ and PLY store v up from the bottom-left, so their v is flipped on the way in and out.
/// Every number is read and written culture-invariantly.</summary>
public static partial class MeshIO
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Reads a file by its extension: .obj, .ply, .xyz/.pts/.txt/.asc/.csv, .las, .glb/.gltf.</summary>
    public static GeometryFile Load(string path) => Load(path, GeometryReadOptions.AsStored);

    /// <summary>Reads a file by its extension, placed by <paramref name="options"/> (rebased in double before narrowing).</summary>
    public static GeometryFile Load(string path, GeometryReadOptions options) => Load(path, options, CancellationToken.None);

    /// <summary>Reads a file by its extension, placed by <paramref name="options"/>; <paramref name="ct"/> stops a long OBJ, PLY or
    /// text cloud between records and a glTF between its nodes and primitives. With <see cref="GeometryReadOptions.Import"/> a model
    /// is held to the import's rules, and comes without the vertices that have no finite place.</summary>
    public static GeometryFile Load(string path, GeometryReadOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);
        var file = Read(path, options, ct);
        return options.Import is null ? file : WithFinitePlaces(file);
    }

    private static GeometryFile Read(string path, GeometryReadOptions options, CancellationToken ct)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        switch (ext)
        {
            case ".obj":
            {
                using var reader = new StreamReader(path);
                return ReadObj(reader, options, ct);
            }
            case ".ply":
            {
                using var stream = File.OpenRead(path);
                return ReadPly(stream, options, ct);
            }
            case ".xyz" or ".pts" or ".txt" or ".asc" or ".csv":
            {
                using var reader = new StreamReader(path);
                return Placed(new GeometryFile(null, ReadXyz(reader, ct), []), options);
            }
            case ".las":
            {
                using var stream = File.OpenRead(path);
                return Placed(new GeometryFile(null, ReadLas(stream), []), options);
            }
            case ".laz":
                throw new NotSupportedException("Compressed LAS (LAZ) is not read; decompress it to LAS first.");
            case ".glb" or ".gltf":
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
                using var stream = File.OpenRead(path);
                var own = options.Import is { } rules ? new OwnFiles(dir, rules, ct) : null;
                return Placed(ReadGltf(stream, uri => own is null ? File.ReadAllBytes(Path.Combine(dir, Uri.UnescapeDataString(uri))) : own.Read(uri),
                    options.Import, ct), options);
            }
            default:
                throw new NotSupportedException($"No reader for '{ext}' files.");
        }
    }

    /// <summary>A mesh without its vertices whose place is no number or endless, and without the triangles that use them, which the words
    /// count: one such vertex makes every distance to the mesh endless. One left with no triangle is refused.</summary>
    internal static GeometryFile WithFinitePlaces(GeometryFile file)
    {
        if (file.Mesh is not { } m || Array.TrueForAll(m.Positions, float.IsFinite))
            return file;
        var to = new int[m.VertexCount];
        var kept = new List<int>(m.VertexCount);
        for (var v = 0; v < to.Length; v++)
        {
            to[v] = float.IsFinite(m.Positions[v * 3]) && float.IsFinite(m.Positions[v * 3 + 1]) && float.IsFinite(m.Positions[v * 3 + 2]) ? kept.Count : -1;
            if (to[v] >= 0)
                kept.Add(v);
        }
        var corners = new List<uint>(m.Indices.Length);
        for (var t = 0; t < m.TriangleCount; t++)
        {
            var (a, b, c) = m.Triangle(t);
            if (to[a] >= 0 && to[b] >= 0 && to[c] >= 0)
                corners.AddRange([(uint)to[a], (uint)to[b], (uint)to[c]]);
        }
        if (corners.Count == 0 && m.TriangleCount > 0)
            throw new FormatException(string.Create(Inv, $"{to.Length - kept.Count:N0} of the model's {to.Length:N0} vertices have no finite place, and every triangle uses one of them"));
        T[] Of<T>(T[] values, int each) => values.Length == 0 ? values : [.. kept.SelectMany(v => new ArraySegment<T>(values, v * each, each))];
        var lost = string.Create(Inv, $"left out, as {to.Length - kept.Count:N0} vertices have no finite place: {m.TriangleCount - corners.Count / 3:N0} triangles");
        return file with
        {
            Mesh = new MeshData(Of(m.Positions, 3), Of(m.Normals, 3), Of(m.Uvs, 2), [.. corners]),
            MeshColors = Of(file.MeshColors, 1),
            LeftOut = file.LeftOut.Length == 0 ? lost : file.LeftOut + "; " + lost,
        };
    }

    /// <summary>A file read as stored, placed by the options afterwards: clouds are held in double already; a glTF mesh's floats are
    /// as precise as the file allows.</summary>
    internal static GeometryFile Placed(GeometryFile file, GeometryReadOptions options)
    {
        if (options.IsAsStored)
            return file;
        if (file.Cloud is { } cloud)
        {
            var frame = options.Resolve(cloud.Points);
            var pts = cloud.Points.Select(p => PointCloud.IsValid(p) ? options.Apply(p, frame) : p).ToArray();
            var nrm = cloud.HasNormals ? cloud.Normals.Select(n => options.ApplyDirection(n, frame)).ToArray() : null;
            return new GeometryFile(null, new PointCloud(pts, nrm, cloud.HasColors ? cloud.Colors : null, cloud.GridWidth, cloud.GridHeight), file.MeshColors)
            {
                Site = frame,
            };
        }
        var m = file.Mesh!;
        var raw = Enumerable.Range(0, m.VertexCount).Select(m.Position).ToArray();
        var f = options.Resolve(raw);
        var pos = new float[m.Positions.Length];
        var nor = new float[m.Normals.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            var p = options.Apply(raw[i], f);
            pos[i * 3] = (float)p.X;
            pos[i * 3 + 1] = (float)p.Y;
            pos[i * 3 + 2] = (float)p.Z;
            if (nor.Length > 0)
            {
                var n = options.ApplyDirection(m.Normal(i), f);
                nor[i * 3] = (float)n.X;
                nor[i * 3 + 1] = (float)n.Y;
                nor[i * 3 + 2] = (float)n.Z;
            }
        }
        return new GeometryFile(new MeshData(pos, nor, m.Uvs, m.Indices), null, file.MeshColors) { Site = f, LeftOut = file.LeftOut };
    }

    /// <summary>A Z-up point (surveying, LAS) in the stage's Y-up frame: (x, y, z) ↦ (x, z, −y).</summary>
    public static Vec3d ZUpToYUp(Vec3d p)
    {
        var up = p.Z;
        var toward = -p.Y;
        return new Vec3d(p.X, up, toward);
    }

    /// <summary>A Z-up cloud in the stage's Y-up frame (normals turned too, organisation kept).</summary>
    public static PointCloud ZUpToYUp(PointCloud cloud)
    {
        ArgumentNullException.ThrowIfNull(cloud);
        return new PointCloud(cloud.Points.Select(ZUpToYUp).ToArray(),
            cloud.HasNormals ? cloud.Normals.Select(ZUpToYUp).ToArray() : null,
            cloud.HasColors ? cloud.Colors : null, cloud.GridWidth, cloud.GridHeight);
    }

    // ---- shared helpers ----

    /// <summary>Splits a line into token ranges at any of the separators (empty tokens skipped); returns the
    /// count, at most the buffer's length.</summary>
    internal static int Split(ReadOnlySpan<char> line, Span<Range> into, ReadOnlySpan<char> separators)
    {
        var n = 0;
        var i = 0;
        while (i < line.Length && n < into.Length)
        {
            while (i < line.Length && separators.Contains(line[i]))
                i++;
            if (i >= line.Length)
                break;
            var start = i;
            while (i < line.Length && !separators.Contains(line[i]))
                i++;
            into[n++] = start..i;
        }
        return n;
    }

    internal static bool TryNumber(ReadOnlySpan<char> s, out double value) =>
        double.TryParse(s, NumberStyles.Float, Inv, out value);

    internal static double Number(ReadOnlySpan<char> s) =>
        TryNumber(s, out var v) ? v : throw new FormatException($"'{s.ToString()}' is not a number.");

    internal static int Rgb(double r, double g, double b) =>
        (ClampByte(r) << 16) | (ClampByte(g) << 8) | ClampByte(b);

    private static int ClampByte(double v) => (int)Math.Clamp(Math.Round(v), 0, 255);

    internal static string F(float v) => v.ToString(Inv);
}
