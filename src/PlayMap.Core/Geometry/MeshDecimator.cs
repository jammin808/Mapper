using System.Globalization;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Geometry;

/// <summary>A decimated mesh and what it cost: the triangles before and after, the deviation between the two surfaces (no less than the
/// largest distance from any vertex of either mesh to the other mesh's surface, in the mesh's units), and whether the deviation
/// limit stopped it before the triangle budget.</summary>
public sealed record DecimationResult(MeshData Mesh, int[] Colours, int TrianglesBefore, int TrianglesAfter, double DeviationM,
    bool StoppedAtError, string Words)
{
    /// <summary>True when <see cref="DeviationM"/> was measured to its end (it is the deviation, within
    /// <see cref="MeshDecimator.DeviationSlackM"/>); false when the measuring was given up, and it is only known to be no more.</summary>
    public bool DeviationMeasured { get; init; } = true;
}

/// <summary>Quadric edge-collapse decimation (Garland and Heckbert's plane quadrics, collapsing an edge onto one of its own
/// vertices, so no vertex ever moves and its UV, normal and colour stay its own). Positions are welded first (copies with the same
/// attributes are one vertex); a vertex on a boundary, on a UV or normal seam (one position, copies whose attributes differ) or on a
/// non-manifold edge is never removed, so boundaries and seams keep their exact shape. A collapse is refused when it would join two
/// fans that touch elsewhere (it would make the mesh non-manifold), turn a remaining face by more than 60°, make one degenerate or
/// leave a vertex with more than 16 neighbours; a vertex of more than 256 faces is neither removed nor collapsed onto, though the rim
/// about it is thinned as any edge. Collapses run cheapest first until the triangle budget is met or the next one's quadric error (a
/// sum of squared plane distances) passes the square of the deviation limit. The deviation reported is measured afterwards
/// (<see cref="Measure"/>): what the result is, not what the quadrics estimated; the words say when it passes the limit, when it was
/// not measured to its end, and when the budget was not met.</summary>
public static class MeshDecimator
{
    /// <summary>A collapse turning a remaining face further than this (cosine of 60°) is refused.</summary>
    private const double MinNormalCosine = 0.5;

    /// <summary>A collapse leaving its vertex with more neighbours than this is refused: on a flat region every collapse costs
    /// nothing, and without the cap they pile onto one vertex (a fan whose every later collapse walks all of it).</summary>
    private const int MaxValence = 16;

    /// <summary>While a vertex has more faces than this no edge to it is collapsed: a whole fan has more neighbours than a collapse
    /// allows, and to find that out by walking it at each of its edges is the square of them. Its rim's own edges never walk it.</summary>
    private const int MaxFaces = 256;

    /// <summary>Equal costs (a flat region) are ordered shortest edge first, by this weight on the squared length — far below any
    /// deviation limit, so it never changes what the limit allows.</summary>
    private const double LengthTieBreak = 1e-9;

    public static DecimationResult Decimate(MeshData mesh, int targetTriangles, double maxErrorM, int[]? colours = null,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentOutOfRangeException.ThrowIfNegative(targetTriangles);
        colours ??= [];
        var before = mesh.TriangleCount;
        if (before <= targetTriangles)
            return new DecimationResult(mesh, colours, before, before, 0, false, string.Create(CultureInfo.InvariantCulture,
                $"{before:N0} triangles, within the budget of {targetTriangles:N0}: kept as they are"));

        // Weld attribute vertices by position.
        var nAttr = mesh.VertexCount;
        var weldOf = new int[nAttr];
        var same = new int[nAttr];
        var welded = new Dictionary<(float, float, float), int>(nAttr);
        var attrOf = new List<int>(nAttr);
        var copies = new List<int>(nAttr);
        var pp = mesh.Positions;
        for (var v = 0; v < nAttr; v++)
        {
            var key = (pp[v * 3], pp[v * 3 + 1], pp[v * 3 + 2]);
            if (!welded.TryGetValue(key, out var w))
            {
                w = attrOf.Count;
                welded[key] = w;
                attrOf.Add(v);
                copies.Add(0);
            }
            weldOf[v] = w;
            // A copy whose UV, normal and colour are the first's is the same vertex (an unindexed or flat-shaded file); only a
            // copy that differs is a seam.
            if (SameAttributes(mesh, colours, attrOf[w], v))
            {
                same[v] = attrOf[w];
            }
            else
            {
                same[v] = v;
                copies[w]++;
            }
        }
        welded.Clear();
        var nw = attrOf.Count;
        var pos = new Vec3d[nw];
        for (var w = 0; w < nw; w++)
            pos[w] = mesh.Position(attrOf[w]);

        // Faces as attribute corners; faces that collapse already on welding are dropped.
        var faces = new int[before * 3];
        var dead = new bool[before];
        var live = 0;
        for (var t = 0; t < before; t++)
        {
            var (a, b, c) = mesh.Triangle(t);
            faces[t * 3] = same[a];
            faces[t * 3 + 1] = same[b];
            faces[t * 3 + 2] = same[c];
            if (weldOf[a] == weldOf[b] || weldOf[b] == weldOf[c] || weldOf[a] == weldOf[c])
                dead[t] = true;
            else
                live++;
        }
        var degree = new int[nw];
        for (var t = 0; t < before; t++)
            if (!dead[t])
                for (var k = 0; k < 3; k++)
                    degree[weldOf[faces[t * 3 + k]]]++;
        var about = new Fans(nw, before);
        for (var t = 0; t < before; t++)
            if (!dead[t])
                for (var k = 0; k < 3; k++)
                    about.Add(weldOf[faces[t * 3 + k]], t * 3 + k);

        int W(int t, int k) => weldOf[faces[t * 3 + k]];

        // Locked: seams, boundaries and non-manifold vertices.
        var locked = new bool[nw];
        var seam = new bool[nw];
        var counts = new int[nw];
        for (var w = 0; w < nw; w++)
        {
            seam[w] = copies[w] > 0;
            if (seam[w])
            {
                locked[w] = true;
                continue;
            }
            for (var c = about.First(w); c >= 0; c = about.Next(c))
                for (var k = 0; k < 3; k++)
                    counts[W(c / 3, k)]++;
            counts[w] = 0;
            // Each neighbour's count is taken back as it is read, so every vertex costs its own faces and begins at nought.
            for (var c = about.First(w); c >= 0; c = about.Next(c))
                for (var k = 0; k < 3; k++)
                {
                    var u = W(c / 3, k);
                    locked[w] |= counts[u] is not (0 or 2);
                    counts[u] = 0;
                }
        }

        // Plane quadrics (unweighted: the cost is a sum of squared distances, in metres²).
        var q = new double[nw * 10];
        for (var t = 0; t < before; t++)
        {
            if (dead[t])
                continue;
            var a = pos[W(t, 0)];
            var n = Vec3d.Cross(pos[W(t, 1)] - a, pos[W(t, 2)] - a);
            var len = n.Length;
            if (len < 1e-300)
                continue;
            n /= len;
            var d = -Vec3d.Dot(n, a);
            for (var k = 0; k < 3; k++)
                AddPlane(q, W(t, k), n, d);
        }

        var stamp = new int[nw];
        var gone = new bool[nw];
        var mergedInto = new int[nw];
        Array.Fill(mergedInto, -1);
        var heap = new PriorityQueue<(int Keep, int Remove, int SKeep, int SRemove), double>(live * 2);
        void Push(int a, int b)
        {
            var best = double.PositiveInfinity;
            int keep = -1, remove = -1;
            if (!locked[b] && !seam[a])
            {
                var c = Cost(q, a, b, pos[a]);
                if (c < best)
                {
                    best = c;
                    keep = a;
                    remove = b;
                }
            }
            if (!locked[a] && !seam[b])
            {
                var c = Cost(q, a, b, pos[b]);
                if (c < best)
                {
                    best = c;
                    keep = b;
                    remove = a;
                }
            }
            if (keep >= 0)
                heap.Enqueue((keep, remove, stamp[keep], stamp[remove]), best + LengthTieBreak * (pos[a] - pos[b]).LengthSquared);
        }
        for (var t = 0; t < before; t++)
        {
            if (dead[t])
                continue;
            for (var k = 0; k < 3; k++)
            {
                var a = W(t, k);
                var b = W(t, (k + 1) % 3);
                if (a < b)
                    Push(a, b);
            }
        }

        var limit2 = maxErrorM * maxErrorM;
        var stoppedAtError = false;
        var neighboursA = new List<int>(16);
        var neighboursB = new List<int>(16);
        var startLive = live;
        var total = Math.Max(1, live - targetTriangles);
        long taken = 0, collapses = 0;
        while (live > targetTriangles && heap.TryDequeue(out var e, out var cost))
        {
            // Asked by the edges taken, not the collapses made: a mesh may refuse every one.
            if ((++taken & 4095) == 0)
                ct.ThrowIfCancellationRequested();
            if (gone[e.Keep] || gone[e.Remove] || stamp[e.Keep] != e.SKeep || stamp[e.Remove] != e.SRemove)
                continue;
            if (cost > limit2)
            {
                stoppedAtError = true;
                break;
            }
            var keep = e.Keep;
            var remove = e.Remove;
            // A vertex that may go starts with a whole fan, so as many neighbours as faces, and the one kept has three or more: past these the
            // cap on what is left refuses the pair, and is asked here before either fan is walked. Where a collapse joined two of its ring's
            // points along a triangle that lies there twice, it has a face more than neighbours, and may stay though the cap would let it go.
            if (degree[remove] > MaxValence + 1 || degree[keep] > MaxFaces)
                continue;
            about.Prune(remove, degree[remove], dead);
            about.Prune(keep, degree[keep], dead);
            // The faces on the edge, and the link condition: the two fans share exactly the edge's two opposite vertices.
            var shared = 0;
            for (var c = about.First(remove); c >= 0; c = about.Next(c))
                if (W(c / 3, 0) == keep || W(c / 3, 1) == keep || W(c / 3, 2) == keep)
                    shared++;
            if (shared != 2)
                continue;
            Neighbours(about, remove, neighboursA, W);
            Neighbours(about, keep, neighboursB, W);
            var common = 0;
            foreach (var u in neighboursA)
                if (neighboursB.Contains(u))
                    common++;
            if (common != 2 || neighboursA.Count + neighboursB.Count - 4 > MaxValence)
                continue;
            if (!FacesHold(about, remove, keep, pos, W))
                continue;

            var keepAttr = attrOf[keep];
            for (var c = about.First(remove); c >= 0; c = about.Next(c))
            {
                var t = c / 3;
                if (W(t, 0) == keep || W(t, 1) == keep || W(t, 2) == keep)
                {
                    dead[t] = true;
                    live--;
                    for (var k = 0; k < 3; k++)
                        degree[W(t, k)]--;
                    continue;
                }
                for (var k = 0; k < 3; k++)
                    if (W(t, k) == remove)
                        faces[t * 3 + k] = keepAttr;
                degree[keep]++;
            }
            about.Join(keep, remove);
            gone[remove] = true;
            mergedInto[remove] = keep;
            for (var i = 0; i < 10; i++)
                q[keep * 10 + i] += q[remove * 10 + i];
            stamp[keep]++;
            about.Prune(keep, degree[keep], dead);
            Neighbours(about, keep, neighboursB, W);
            foreach (var u in neighboursB)
                Push(Math.Min(keep, u), Math.Max(keep, u));
            if (++collapses % 4096 == 0)
                progress?.Report(Math.Clamp((startLive - live) / (double)total, 0, 1) * 0.8);
        }

        // The remaining faces, re-indexed to the attribute vertices they use.
        var map = new int[nAttr];
        Array.Fill(map, -1);
        var used = new List<int>();
        var idx = new List<uint>(live * 3);
        for (var t = 0; t < before; t++)
        {
            if (dead[t])
                continue;
            for (var k = 0; k < 3; k++)
            {
                var v = faces[t * 3 + k];
                if (map[v] < 0)
                {
                    map[v] = used.Count;
                    used.Add(v);
                }
                idx.Add((uint)map[v]);
            }
        }
        var outPos = new float[used.Count * 3];
        var outNor = mesh.HasNormals ? new float[used.Count * 3] : [];
        var outUv = mesh.HasUvs ? new float[used.Count * 2] : [];
        var outCol = colours.Length == nAttr ? new int[used.Count] : [];
        for (var i = 0; i < used.Count; i++)
        {
            var v = used[i];
            Array.Copy(mesh.Positions, v * 3, outPos, i * 3, 3);
            if (outNor.Length > 0)
                Array.Copy(mesh.Normals, v * 3, outNor, i * 3, 3);
            if (outUv.Length > 0)
                Array.Copy(mesh.Uvs, v * 2, outUv, i * 2, 2);
            if (outCol.Length > 0)
                outCol[i] = colours[v];
        }
        var result = new MeshData(outPos, outNor, outUv, [.. idx]);
        ct.ThrowIfCancellationRequested();
        progress?.Report(0.85);
        var (deviation, least, measured) = Measure(mesh, pos, gone, mergedInto, dead, faces, weldOf, result, ct);
        progress?.Report(1);
        var inv = CultureInfo.InvariantCulture;
        var words = string.Create(inv, $"{before:N0} → {result.TriangleCount:N0} triangles, ")
            + (measured ? string.Create(inv, $"deviation {deviation * 1000:0.##} mm")
                : string.Create(inv, $"deviation not measured to its end: no more than {Math.Ceiling(deviation * 100_000) / 100:0.##} mm"));
        if (stoppedAtError)
            words += string.Create(inv, $" (stopped at the {maxErrorM * 1000:0.#} mm limit before the {targetTriangles:N0} budget)");
        else if (result.TriangleCount > targetTriangles)
        {
            var fans = degree.Count(d => d > MaxFaces);
            words += string.Create(inv, $" (short of the {targetTriangles:N0} budget: the rest hold boundaries, seams or edges no collapse may take")
                + (fans == 0 ? ")" : string.Create(inv, $", or meet at a vertex of more than {MaxFaces} faces, {fans:N0} in all)"));
        }
        // Only what was measured is said to pass the limit: the bound of a measuring given up may be far above the deviation.
        if (measured && deviation > maxErrorM)
            words += string.Create(inv, $"; the measured deviation is beyond the {maxErrorM * 1000:0.#} mm limit the collapses were stopped by");
        else if (!measured && least > maxErrorM)
            words += string.Create(inv, $"; as far as it was measured it reaches {least * 1000:0.##} mm, beyond the {maxErrorM * 1000:0.#} mm limit the collapses were stopped by");
        return new DecimationResult(result, outCol, before, result.TriangleCount, deviation, stoppedAtError, words) { DeviationMeasured = measured };
    }

    /// <summary>The slack the deviation search may stop within (metres), added to what it reports so the report stays a bound.</summary>
    public const double DeviationSlackM = 1e-5;

    /// <summary>The nodes of the distance trees the searches may visit together, for each triangle: many times what a surface takes, most
    /// of whose points are met by walking to them. Slivers that lie through each other are all near every point, and to search them all
    /// for each is the square of them.</summary>
    private const int MaxSearch = 16;

    /// <summary>The faces a walk to one point may look at.</summary>
    private const int MaxWalk = 256;

    /// <summary>An upper bound of the distance between the original and the result, measured at every original vertex (to the result), at
    /// every result vertex (an original vertex, so 0) and at every result face's centre (to the original), with the largest distance
    /// measured exactly, and whether the bound is that one within <see cref="DeviationSlackM"/>.
    /// <para>Each point is first walked to: a removed vertex over the result, from the faces about the vertex that absorbed it (following
    /// the chain of collapses), and a face's centre over the original, from the face it was and those about its corners. Where it ends
    /// is a point of the surface, so at least the true distance; along a chain of collapses on a flat, a column or a pipe it is the
    /// true one. Only a point that could still raise the worst so far is searched for in the whole mesh, and a search stops at the
    /// first point within the slack of the worst so far: such a point is covered by the report. Once the searches have spent
    /// <see cref="MaxSearch"/> the points left raise the bound by the distances they are known to have no more than, and the bound is
    /// no longer a measured one.</para></summary>
    private static (double Bound, double Measured, bool Whole) Measure(MeshData original, Vec3d[] pos, bool[] gone, int[] mergedInto, bool[] dead,
        int[] faces, int[] weldOf, MeshData result, CancellationToken ct)
    {
        var report = new Report((long)MaxSearch * dead.Length);
        OverResult(report, pos, gone, mergedInto, dead, faces, weldOf, result, ct);
        OverOriginal(report, original, pos, dead, faces, weldOf, ct);
        return (report.Bound + DeviationSlackM, report.Exact + DeviationSlackM, report.Whole);
    }

    /// <summary>The removed vertices, each against the result.</summary>
    private static void OverResult(Report report, Vec3d[] pos, bool[] gone, int[] mergedInto, bool[] dead, int[] faces, int[] weldOf,
        MeshData result, CancellationToken ct)
    {
        int Final(int w)
        {
            var root = w;
            while (mergedInto[root] >= 0)
                root = mergedInto[root];
            while (mergedInto[w] >= 0 && mergedInto[w] != root)
                (w, mergedInto[w]) = (mergedInto[w], root);
            return root;
        }
        Surface? surface = null;
        MeshDistance? tree = null;
        for (var w = 0; w < pos.Length; w++)
        {
            if (!gone[w])
                continue;
            ct.ThrowIfCancellationRequested();
            surface ??= new Surface([.. faces.Select(v => weldOf[v])], dead, pos);
            report.Take(ref tree, result, pos[w], surface.WalkTo(pos[w], -1, [Final(w)], report.Covered));
        }
    }

    /// <summary>The centres of the result's faces, each against the original.</summary>
    private static void OverOriginal(Report report, MeshData original, Vec3d[] pos, bool[] dead, int[] faces, int[] weldOf, CancellationToken ct)
    {
        Surface? surface = null;
        MeshDistance? tree = null;
        for (var t = 0; t < dead.Length; t++)
        {
            if (dead[t])
                continue;
            ct.ThrowIfCancellationRequested();
            int a = weldOf[faces[t * 3]], b = weldOf[faces[t * 3 + 1]], c = weldOf[faces[t * 3 + 2]];
            var centre = (pos[a] + pos[b] + pos[c]) / 3;
            var (i, j, k) = original.Triangle(t);
            if ((MeshDistance.ClosestOnTriangle(centre, pos[weldOf[i]], pos[weldOf[j]], pos[weldOf[k]]) - centre).Length <= report.Covered)
                continue;
            surface ??= new Surface([.. original.Indices.Select(v => weldOf[v])], null, pos);
            report.Take(ref tree, original, centre, surface.WalkTo(centre, t, [a, b, c], report.Covered));
        }
    }

    /// <summary>What the measuring has found so far, and the nodes its searches may still visit.</summary>
    private sealed class Report(long left)
    {
        private long _left = left;

        /// <summary>No less than the distance of every point taken so far, but for the slack.</summary>
        public double Bound { get; private set; }

        /// <summary>The largest distance a search ended on.</summary>
        public double Exact { get; private set; }

        /// <summary>False once a point raised the bound by a distance that no search ended on.</summary>
        public bool Whole { get; private set; } = true;

        /// <summary>A point no farther than this changes nothing.</summary>
        public double Covered => Bound + DeviationSlackM;

        /// <summary>Takes a point known to be no farther than <paramref name="known"/> from <paramref name="mesh"/>.</summary>
        public void Take(ref MeshDistance? tree, MeshData mesh, Vec3d p, double known)
        {
            if (known <= Covered)
                return;
            var whole = false;
            if (_left > 0)
            {
                tree ??= new MeshDistance(mesh);
                (known, whole) = tree.Within(p, Covered, known, _left, out var visited);
                _left -= visited;
                if (known <= Covered)
                    return;
            }
            Bound = known;
            if (whole)
                Exact = known;
            else
                Whole = false;
        }
    }

    /// <summary>The faces about each vertex, in the order they were added, in four arrays of numbers however many the vertices are: a
    /// list of its own for each would be millions of objects, which every collection that meets them stops the process to copy. A
    /// face's corner is about one vertex at a time, so each corner holds the next one about its vertex, and two vertices' faces are
    /// joined by one link.</summary>
    private sealed class Fans
    {
        private readonly int[] _first, _last, _count, _next;

        public Fans(int vertices, int faces)
        {
            (_first, _last, _count, _next) = (new int[vertices], new int[vertices], new int[vertices], new int[faces * 3]);
            Array.Fill(_first, -1);
            Array.Fill(_last, -1);
        }

        /// <summary>The first corner about a vertex, −1 where it has none; a corner's face is a third of it.</summary>
        public int First(int vertex) => _first[vertex];

        /// <summary>The corner after one about the same vertex, −1 after the last.</summary>
        public int Next(int corner) => _next[corner];

        public void Add(int vertex, int corner)
        {
            _next[corner] = -1;
            Link(vertex, corner, corner, 1);
        }

        /// <summary>The faces of <paramref name="from"/> go after those of <paramref name="to"/>, and it keeps none.</summary>
        public void Join(int to, int from)
        {
            if (_first[from] >= 0)
                Link(to, _first[from], _last[from], _count[from]);
            (_first[from], _last[from], _count[from]) = (-1, -1, 0);
        }

        /// <summary>Takes the dead faces from about a vertex, which are walked only when there are more than the live.</summary>
        public void Prune(int vertex, int live, bool[] dead)
        {
            if (_count[vertex] <= live)
                return;
            var corner = _first[vertex];
            (_first[vertex], _last[vertex], _count[vertex]) = (-1, -1, 0);
            while (corner >= 0)
            {
                var next = _next[corner];
                if (!dead[corner / 3])
                    Add(vertex, corner);
                corner = next;
            }
        }

        private void Link(int vertex, int first, int last, int count)
        {
            if (_last[vertex] < 0)
                _first[vertex] = first;
            else
                _next[_last[vertex]] = first;
            _last[vertex] = last;
            _count[vertex] += count;
        }
    }

    /// <summary>A mesh's faces and the faces about each of its welded vertices, to walk over it.</summary>
    private sealed class Surface
    {
        private readonly int[] _corners;
        private readonly Vec3d[] _pos;
        private readonly int[] _first;
        private readonly int[] _about;

        /// <summary>Corners are welded vertices, three to a face; the faces that are <paramref name="dead"/> are not of the mesh.</summary>
        public Surface(int[] corners, bool[]? dead, Vec3d[] pos)
        {
            (_corners, _pos) = (corners, pos);
            _first = new int[pos.Length + 1];
            for (var i = 0; i < corners.Length; i++)
                if (dead is null || !dead[i / 3])
                    _first[corners[i] + 1]++;
            for (var w = 0; w < pos.Length; w++)
                _first[w + 1] += _first[w];
            _about = new int[_first[^1]];
            var next = _first.AsSpan(0, pos.Length).ToArray();
            for (var i = 0; i < corners.Length; i++)
                if (dead is null || !dead[i / 3])
                    _about[next[corners[i]]++] = i / 3;
        }

        /// <summary>The distance from <paramref name="p"/> to the nearest face found by going, from a face (−1: none) and those about the
        /// vertices given, always to the nearest of the faces about the last one's corners, until none is nearer, one is within
        /// <paramref name="enough"/> or <see cref="MaxWalk"/> have been looked at. Of a vertex of more than <see cref="MaxFaces"/> faces
        /// only its own place is looked at.</summary>
        public double WalkTo(Vec3d p, int face, ReadOnlySpan<int> vertices, double enough)
        {
            var best = double.PositiveInfinity;
            var looked = 0;
            var at = -1;
            void Look(int t)
            {
                looked++;
                var d = (MeshDistance.ClosestOnTriangle(p, _pos[_corners[t * 3]], _pos[_corners[t * 3 + 1]], _pos[_corners[t * 3 + 2]]) - p).LengthSquared;
                if (d < best)
                    (best, at) = (d, t);
            }
            void LookAbout(int w)
            {
                if (_first[w + 1] - _first[w] > MaxFaces)
                {
                    best = Math.Min(best, (_pos[w] - p).LengthSquared);
                    return;
                }
                for (var i = _first[w]; i < _first[w + 1] && looked < MaxWalk; i++)
                    Look(_about[i]);
            }
            if (face >= 0)
                Look(face);
            foreach (var w in vertices)
                LookAbout(w);
            var stop = enough * enough;
            var last = -1;
            while (at != last && best > stop && looked < MaxWalk)
            {
                last = at;
                for (var k = 0; k < 3; k++)
                    LookAbout(_corners[last * 3 + k]);
            }
            return Math.Sqrt(best);
        }
    }

    /// <summary>Two attribute vertices at one position are one vertex when their UV, normal and colour agree.</summary>
    private static bool SameAttributes(MeshData m, int[] colours, int a, int b)
    {
        if (a == b)
            return true;
        if (m.HasUvs && (m.Uvs[a * 2] != m.Uvs[b * 2] || m.Uvs[a * 2 + 1] != m.Uvs[b * 2 + 1]))
            return false;
        if (m.HasNormals && (m.Normals[a * 3] != m.Normals[b * 3] || m.Normals[a * 3 + 1] != m.Normals[b * 3 + 1] || m.Normals[a * 3 + 2] != m.Normals[b * 3 + 2]))
            return false;
        return colours.Length != m.VertexCount || colours[a] == colours[b];
    }

    private static void AddPlane(double[] q, int v, Vec3d n, double d)
    {
        var o = v * 10;
        q[o] += n.X * n.X;
        q[o + 1] += n.X * n.Y;
        q[o + 2] += n.X * n.Z;
        q[o + 3] += n.X * d;
        q[o + 4] += n.Y * n.Y;
        q[o + 5] += n.Y * n.Z;
        q[o + 6] += n.Y * d;
        q[o + 7] += n.Z * n.Z;
        q[o + 8] += n.Z * d;
        q[o + 9] += d * d;
    }

    /// <summary>vᵀ(Qa + Qb)v at the point p.</summary>
    private static double Cost(double[] q, int a, int b, Vec3d p)
    {
        int oa = a * 10, ob = b * 10;
        double Q(int i) => q[oa + i] + q[ob + i];
        var c = Q(0) * p.X * p.X + 2 * Q(1) * p.X * p.Y + 2 * Q(2) * p.X * p.Z + 2 * Q(3) * p.X
            + Q(4) * p.Y * p.Y + 2 * Q(5) * p.Y * p.Z + 2 * Q(6) * p.Y
            + Q(7) * p.Z * p.Z + 2 * Q(8) * p.Z + Q(9);
        return Math.Max(c, 0);
    }

    /// <summary>The vertices around one, or enough of them to refuse a collapse by.</summary>
    private static void Neighbours(Fans about, int self, List<int> into, Func<int, int, int> w)
    {
        into.Clear();
        for (var c = about.First(self); c >= 0; c = about.Next(c))
        {
            if (into.Count > MaxValence + 4)
                return;
            for (var k = 0; k < 3; k++)
            {
                var u = w(c / 3, k);
                if (u != self && !into.Contains(u))
                    into.Add(u);
            }
        }
    }

    /// <summary>Every face of <paramref name="remove"/> that survives the collapse keeps its facing (within 60°) and an area.</summary>
    private static bool FacesHold(Fans about, int remove, int keep, Vec3d[] pos, Func<int, int, int> w)
    {
        for (var corner = about.First(remove); corner >= 0; corner = about.Next(corner))
        {
            var t = corner / 3;
            int a = w(t, 0), b = w(t, 1), c = w(t, 2);
            if (a == keep || b == keep || c == keep)
                continue;
            var before = Vec3d.Cross(pos[b] - pos[a], pos[c] - pos[a]);
            Vec3d P(int v) => v == remove ? pos[keep] : pos[v];
            var after = Vec3d.Cross(P(b) - P(a), P(c) - P(a));
            var lb = before.Length;
            var la = after.Length;
            if (la < 1e-12 * Math.Max(1, lb) || la < 1e-18)
                return false;
            if (lb > 0 && Vec3d.Dot(before, after) < MinNormalCosine * lb * la)
                return false;
        }
        return true;
    }
}
