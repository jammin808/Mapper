using System.Globalization;
using PlayMap.Core.Geometry;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Drawing;

/// <summary>What a piece of a drawing measures on the stage, in metres: its triangles as drawn, its box, its area, the middle of its area
/// from its pivot, and the pivot, which is the middle of its box as the drawing places it (the drawing's zero is the stage's).</summary>
public sealed record DrawnFacts(int Triangles, Vec3d Size, double AreaM2, Vec3d Middle, Vec3d Pivot);

/// <summary>A piece of a drawing as a mesh about its pivot, in the stage's axes and metres: put at the pivot with no turn and at scale 1 it
/// stands as drawn. What was done to it that a person should know is in <paramref name="Words"/>, a sentence's part each.</summary>
public sealed record DrawnMesh(MeshData Mesh, DrawnFacts Facts, IReadOnlyList<string> Words);

/// <summary>The shapes of a drawing, from its archive onto the stage. A shape's file is glTF (metres, Y up) or 3DS (the drawing's own
/// millimetres and axes). Every turn, stretch, mirror and lean goes into the vertices, all in double and narrowed only about the pivot,
/// so an odd matrix is never approximated; what is mirrored has its winding turned back once. A shape that cannot be read throws
/// <see cref="FormatException"/>, the fault of the piece that has it, and <see cref="DrawingRefusedException"/> is the drawing's. The
/// shapes last read are kept, up to a number of triangles, since symbols use one many times. Not for two threads at once.</summary>
public sealed class DrawingShapes(MvrArchive archive, DrawingLimits? limits = null)
{
    /// <summary>The most triangles of shapes kept read.</summary>
    private const long KeptRead = 2_000_000;

    /// <summary>How many triangles are placed between two looks at the token.</summary>
    private const int Stretch = 0x1000;

    /// <summary>How near nought and one a file's UVs come on both axes to be the picture's.</summary>
    private const double WholeUv = 1e-3;

    /// <summary>A glTF's own axes and unit in the drawing: x is x, its up the drawing's, its front the drawing's −y.</summary>
    private static readonly DrawnMatrix Gltf = new(new Vec3d(1000, 0, 0), new Vec3d(0, 0, 1000), new Vec3d(0, -1000, 0), Vec3d.Zero);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly DrawingLimits _limits = limits ?? DrawingLimits.Default;
    private readonly Dictionary<string, LinkedListNode<Shape>> _read = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Shape> _latest = [];
    private readonly Dictionary<string, string> _faults = new(StringComparer.OrdinalIgnoreCase);
    private long _kept;
    private long _measured;

    /// <summary>A shape's file as read, with the vertices its triangles use, and its axes in the drawing before any matrix of the scene.</summary>
    internal sealed record Shape(string File, MeshData Mesh, DrawnMatrix Axes, string LeftOut);

    /// <summary>What a piece measures. The triangles of everything measured count toward the drawing's, a shape each time it is
    /// placed.</summary>
    public DrawnFacts Measure(IReadOnlyList<PlacedShape> shapes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        return Survey(shapes, true, ct).Facts;
    }

    /// <summary>A piece as a mesh. The file's UVs are kept where they are the whole picture's: one shape, not mirrored, that spans nought to
    /// one both ways. Any other piece is projected flat (<see cref="UvMapping.Planar"/>) as it stands on the stage, filled by
    /// <paramref name="fit"/>. One of more triangles than are kept is reduced.</summary>
    public DrawnMesh Build(IReadOnlyList<PlacedShape> shapes, UvFit fit, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        var (facts, vertices, normals, words) = Survey(shapes, false, ct);
        var pos = new float[vertices * 3];
        var nor = new float[normals ? vertices * 3 : 0];
        var idx = new uint[facts.Triangles * 3];
        var uvs = Array.Empty<float>();
        var (v, i) = (0, 0);
        foreach (var placed in shapes)
        {
            var shape = Read(placed.File, ct);
            var (mesh, at) = (shape.Mesh, shape.Axes.In(placed.ToDrawing));
            var first = (uint)v;
            // The place of a normal is the inverse transpose's: the cofactors', turned about where the matrix mirrors.
            var turn = at.Mirrors ? -1 : 1;
            var (nu, nv, nw) = (Vec3d.Cross(at.V, at.W) * turn, Vec3d.Cross(at.W, at.U) * turn, Vec3d.Cross(at.U, at.V) * turn);
            for (var k = 0; k < mesh.VertexCount; k++, v++)
            {
                Look(k, ct);
                Put(pos, v, OnStage(at, mesh.Position(k)) - facts.Pivot);
                if (normals)
                {
                    var n = mesh.Normal(k);
                    Put(nor, v, MeshIO.ZUpToYUp((nu * n.X + nv * n.Y + nw * n.Z).Normalized()));
                }
            }
            for (var t = 0; t < mesh.TriangleCount; t++, i += 3)
            {
                Look(t, ct);
                var (a, b, c) = mesh.Triangle(t);
                (idx[i], idx[i + 1], idx[i + 2]) = at.Mirrors ? (first + (uint)a, first + (uint)c, first + (uint)b) : (first + (uint)a, first + (uint)b, first + (uint)c);
            }
            if (shapes.Count == 1 && !at.Mirrors && IsWholePicture(mesh))
                uvs = mesh.Uvs;
        }
        var whole = new MeshData(pos, nor, uvs, idx);
        if (whole.TriangleCount > _limits.KeptTriangles)
        {
            var less = MeshDecimator.Decimate(whole, _limits.KeptTriangles, _limits.KeptErrorM, progress: progress, ct: ct);
            whole = less.Mesh;
            words.Add(less.Words);
        }
        ct.ThrowIfCancellationRequested();
        if (!whole.HasUvs)
        {
            var flat = UvMapping.Planar(whole, fit: fit, closedFront: true, ct: ct);
            whole = flat.Mesh;
            if (flat.FrontTaken is { } front)
                words.Add("it is closed, and no side of it is said to be its front: " + (front == Vec3d.UnitZ ? "taken toward the drawing's −Y"
                    : front == Vec3d.UnitY ? "taken upward, as it lies flat" : "taken toward the drawing's +X"));
        }
        return new DrawnMesh(whole, facts, words);
    }

    /// <summary>A vertex of a shape on the stage, by the shape's whole place.</summary>
    internal static Vec3d OnStage(DrawnMatrix at, Vec3d vertex) => DrawnMatrix.ToStage(at.Apply(vertex));

    private static void Put(float[] into, int vertex, Vec3d v) =>
        (into[vertex * 3], into[vertex * 3 + 1], into[vertex * 3 + 2]) = ((float)v.X, (float)v.Y, (float)v.Z);

    private static void Look(int n, CancellationToken ct)
    {
        if (n % Stretch == 0)
            ct.ThrowIfCancellationRequested();
    }

    private static bool IsWholePicture(MeshData mesh)
    {
        if (!mesh.HasUvs)
            return false;
        var (min, max) = (new Vec2d(double.MaxValue, double.MaxValue), new Vec2d(double.MinValue, double.MinValue));
        for (var v = 0; v < mesh.VertexCount; v++)
        {
            var uv = mesh.Uv(v);
            min = new Vec2d(Math.Min(min.X, uv.X), Math.Min(min.Y, uv.Y));
            max = new Vec2d(Math.Max(max.X, uv.X), Math.Max(max.Y, uv.Y));
        }
        // Asked so that one that is no number is not the picture's.
        return Math.Abs(min.X) <= WholeUv && Math.Abs(min.Y) <= WholeUv && Math.Abs(max.X - 1) <= WholeUv && Math.Abs(max.Y - 1) <= WholeUv;
    }

    /// <summary>What the shapes make together, found before anything is made of them: the counts a mesh of them takes, held to the
    /// limits as each is read.</summary>
    private (DrawnFacts Facts, int Vertices, bool Normals, List<string> Words) Survey(IReadOnlyList<PlacedShape> shapes, bool counts, CancellationToken ct)
    {
        const double MaxDouble = double.MaxValue;
        var (min, max) = (new Vec3d(MaxDouble, MaxDouble, MaxDouble), new Vec3d(-MaxDouble, -MaxDouble, -MaxDouble));
        var (area, middle) = (0.0, Vec3d.Zero);
        long triangles = 0, vertices = 0;
        var normals = shapes.Count > 0;
        var words = new List<string>();
        foreach (var placed in shapes)
        {
            ct.ThrowIfCancellationRequested();
            var shape = Read(placed.File, ct);
            var (mesh, at) = (shape.Mesh, shape.Axes.In(placed.ToDrawing));
            triangles += mesh.TriangleCount;
            vertices += mesh.VertexCount;
            if (triangles > _limits.SurfaceTriangles)
                throw new FormatException(string.Create(Inv, $"it holds more than {_limits.SurfaceTriangles:N0} triangles, which is the most one surface takes"));
            if (counts && (_measured += mesh.TriangleCount) > _limits.DrawingTriangles)
                throw new DrawingRefusedException(string.Create(Inv,
                    $"{archive.Name} places more than {_limits.DrawingTriangles:N0} triangles, a shape's counted each time it is used, which is the most taken"));
            normals &= mesh.HasNormals;
            if (shape.LeftOut.Length > 0 && !words.Contains(shape.LeftOut))
                words.Add(shape.LeftOut);
            for (var t = 0; t < mesh.TriangleCount; t++)
            {
                Look(t, ct);
                var (i, j, k) = mesh.Triangle(t);
                var (a, b, c) = (OnStage(at, mesh.Position(i)), OnStage(at, mesh.Position(j)), OnStage(at, mesh.Position(k)));
                min = Vec3d.Min(min, Vec3d.Min(a, Vec3d.Min(b, c)));
                max = Vec3d.Max(max, Vec3d.Max(a, Vec3d.Max(b, c)));
                var part = Vec3d.Cross(b - a, c - a).Length / 2;
                area += part;
                middle += (a + b + c) * (part / 3);
            }
        }
        if (triangles == 0)
            throw new FormatException("it holds no triangle");
        var (size, reach) = (max - min, Vec3d.Max(-min, max));
        // Asked so that a place past every number, which is none, reads as too far.
        if (!(Math.Max(size.X, Math.Max(size.Y, size.Z)) <= _limits.ReachM))
            throw new FormatException(string.Create(Inv, $"it is more than {_limits.ReachM:N0} m across"));
        if (!(Math.Max(reach.X, Math.Max(reach.Y, reach.Z)) <= _limits.ReachM))
            throw new FormatException(string.Create(Inv, $"it reaches more than {_limits.ReachM:N0} m from the drawing's zero"));
        if (!(area > 0))
            throw new FormatException("none of its triangles has an area");
        var pivot = (min + max) / 2;
        return (new DrawnFacts((int)triangles, size, area, middle / area - pivot, pivot), (int)vertices, normals, words);
    }

    /// <summary>A shape's file, read or still kept. What was wrong with one is kept too: a file that takes long to be found bad is not
    /// asked again by each piece that names it.</summary>
    internal Shape Read(string file, CancellationToken ct)
    {
        if (_read.TryGetValue(file, out var had))
        {
            _latest.Remove(had);
            _latest.AddFirst(had);
            return had.Value;
        }
        if (_faults.TryGetValue(file, out var fault))
            throw new FormatException(fault);
        Shape shape;
        try
        {
            shape = Parse(file, ct);
        }
        catch (FormatException ex) when (ex is not DrawingRefusedException)
        {
            _faults[file] = ex.Message;
            throw;
        }
        _kept += shape.Mesh.TriangleCount;
        _read[file] = _latest.AddFirst(shape);
        while (_kept > KeptRead && _latest.Last is { } oldest && oldest != _latest.First)
        {
            _latest.RemoveLast();
            _read.Remove(oldest.Value.File);
            _kept -= oldest.Value.Mesh.TriangleCount;
        }
        return shape;
    }

    private Shape Parse(string file, CancellationToken ct)
    {
        var shown = DrawingWords.Shown(file);
        if (string.IsNullOrWhiteSpace(file))
            throw new FormatException("a shape of it names no file");
        var name = file;
        // MVR's rule for a name with no ending. A dot in a name is not always one.
        if (!Is(name, ".glb") && !Is(name, ".gltf") && !Is(name, ".3ds") && (archive.Has(name + ".3ds") || !archive.Has(name)))
            name += ".3ds";
        var bytes = archive.Read(name, ct);
        var rules = new ModelImportRules(_limits.SurfaceTriangles);
        try
        {
            if (Is(name, ".3ds"))
                return Finite(file, new GeometryFile(MeshIO.Read3ds(bytes, rules, ct), null, []), DrawnMatrix.Identity);
            if (Is(name, ".glb") || Is(name, ".gltf"))
                return Finite(file, MeshIO.ReadGltf(new MemoryStream(bytes.ToArray()), Buffers(ct), rules, ct), Gltf);
        }
        catch (Exception ex) when (ex is FormatException and not DrawingRefusedException or NotSupportedException)
        {
            throw new FormatException($"'{shown}' cannot be taken: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or OverflowException
            or IndexOutOfRangeException)
        {
            throw new FormatException($"'{shown}' cannot be taken: it is damaged", ex);
        }
        throw new FormatException($"'{shown}' is no shape a drawing has: those are .glb and .3ds");
    }

    private static bool Is(string name, string ending) => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase);

    private static Shape Finite(string file, GeometryFile read, DrawnMatrix axes)
    {
        var whole = MeshIO.WithFinitePlaces(read);
        var mesh = whole.Mesh is { TriangleCount: > 0 } m ? m : throw new FormatException("it holds no triangle");
        // A part with no UVs has noughts for them beside a part that has some, and would show one pixel of the picture.
        if (!whole.UvsOnEveryPart)
            mesh = new MeshData(mesh.Positions, mesh.Normals, [], mesh.Indices);
        return new Shape(file, OnlyUsed(mesh), axes, whole.LeftOut);
    }

    /// <summary>The mesh without the vertices no triangle uses, which may lie anywhere: what is told from its vertices is told of what is
    /// seen.</summary>
    private static MeshData OnlyUsed(MeshData mesh)
    {
        var used = new bool[mesh.VertexCount];
        foreach (var corner in mesh.Indices)
            used[corner] = true;
        return Array.TrueForAll(used, u => u) ? mesh : mesh.Subset(Enumerable.Range(0, mesh.TriangleCount).ToArray());
    }

    /// <summary>The buffers one glTF names beside itself, out of the archive and nowhere else, each unpacked once however often it names it.
    /// Another glTF that names one unpacks it again, which the archive counts.</summary>
    private Func<string, byte[]> Buffers(CancellationToken ct)
    {
        var held = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        return uri =>
        {
            var name = Uri.UnescapeDataString(uri);
            if (!held.TryGetValue(name, out var bytes))
            {
                bytes = archive.Read(name, ct).ToArray();
                held[name] = bytes;
            }
            return bytes;
        };
    }
}
