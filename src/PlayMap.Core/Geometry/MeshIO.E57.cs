using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan;

namespace PlayMap.Core.Geometry;

/// <summary>One scan (station) of an E57 file: its points in the file's frame (its pose applied, in double), whether it is a
/// structured scan (row and column indices: <see cref="Points"/> is then organised on the part of that grid its points use, invalid
/// cells NaN), and its pose.</summary>
public sealed record E57Scan(string Name, string Guid, PointCloud Points, bool Structured, long Records, Vec3d Translation,
    (double W, double X, double Y, double Z) Rotation)
{
    /// <summary>The row and column of the scanner's grid that a structured scan's first row and column are: a station cropped to a wall
    /// keeps its scanner's indices, and its points are organised from the lowest it uses.</summary>
    public (int Row, int Column) Origin { get; init; }
}

/// <summary>What an E57 file holds: its version, the coordinate system words it carries, and its scans.</summary>
public sealed record E57File(int Major, int Minor, string CoordinateMetadata, IReadOnlyList<E57Scan> Scans);

/// <summary>The meshes of an E57's structured stations, each on its own grid, and the words when some of them take not every point of
/// it ("" when all do).</summary>
public sealed record E57Meshes(IReadOnlyList<MeshData> Stations, string Words);

public static partial class MeshIO
{
    /// <summary>The physical page of an E57 file: 1020 bytes of data and a CRC-32C of them.</summary>
    public const int E57PageSize = 1024;

    private const int E57PageData = E57PageSize - 4;

    /// <summary>Reads an ASTM E57 file (managed, from the published format as libE57Format implements it): the 48-byte header,
    /// every page's CRC-32C checked (stored byte-swapped, as libE57Format writes it — a damaged page is named in the words), the XML
    /// read with no DTD and no resolver, and each <c>/data3D</c> scan's compressed vector decoded with the bit-pack codec: Float
    /// (single, double) and ScaledInteger (raw·scale + offset) or Integer fields at their declared widths, cartesian or spherical
    /// coordinates, <c>cartesianInvalidState</c>, colour and row/column indices. Each scan is moved into the file frame by its pose.
    /// Images (<c>/images2D</c>) are not read; a codec other than bit-pack is refused with words.</summary>
    public static E57File ReadE57(Stream stream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var file = new E57Pages(stream);
        Span<byte> head = stackalloc byte[48];
        file.ReadLogical(0, head);
        if (Encoding.ASCII.GetString(head[..8]) != "ASTM-E57")
            throw new FormatException("Not an E57 file (no ASTM-E57 signature).");
        var major = (int)BinaryPrimitives.ReadUInt32LittleEndian(head[8..]);
        var minor = (int)BinaryPrimitives.ReadUInt32LittleEndian(head[12..]);
        var xmlAt = BinaryPrimitives.ReadUInt64LittleEndian(head[24..]);
        var xmlLength = BinaryPrimitives.ReadUInt64LittleEndian(head[32..]);
        var pageSize = BinaryPrimitives.ReadUInt64LittleEndian(head[40..]);
        if (pageSize != E57PageSize)
            throw new FormatException($"E57 pages of {pageSize} bytes are not read (1024 is the standard's).");
        if (major != 1)
            throw new NotSupportedException($"E57 version {major}.{minor} is not read (1.x is).");
        if (xmlLength is 0 or > MaxE57Xml)
            throw new FormatException("The E57 XML section has no sensible length.");
        if (xmlAt >= (ulong)file.PhysicalLength || (ulong)E57Pages.Logical((long)xmlAt) + xmlLength > (ulong)file.LogicalLength)
            throw new FormatException("The E57 XML section lies beyond the end of the file: the file is cut short or damaged.");
        var xml = new byte[(int)xmlLength];
        file.ReadLogical(E57Pages.Logical((long)xmlAt), xml);
        XDocument doc;
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
        // Walked once before it is taken in: building the tree costs each element's depth, so nested tags alone cost their square.
        using (var reader = XmlReader.Create(new MemoryStream(xml), settings))
        {
            for (long nodes = 0; reader.Read(); nodes++)
            {
                if ((nodes & 0xFFF) == 0)
                    ct.ThrowIfCancellationRequested();
                if (reader.Depth > MaxE57Depth)
                    throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"The E57 XML is nested more than {MaxE57Depth} deep, which no scan's description is."));
            }
        }
        using (var reader = XmlReader.Create(new MemoryStream(xml), settings))
            doc = XDocument.Load(reader);
        var root = doc.Root ?? throw new FormatException("The E57 XML has no root.");
        var crs = Child(root, "coordinateMetadata")?.Value.Trim() ?? "";
        var scans = new List<E57Scan>();
        var taken = new E57Taken(file.LogicalLength);
        if (Child(root, "data3D") is { } data3D)
        {
            foreach (var scan in data3D.Elements())
            {
                ct.ThrowIfCancellationRequested();
                scans.Add(ReadE57Scan(file, scan, scans.Count, taken, ct));
            }
        }
        return new E57File(major, minor, crs, scans);
    }

    /// <summary>Meshes each structured station on its own grid (<see cref="GridMesher"/>), its points placed by <paramref name="place"/>.
    /// Under <paramref name="rules"/> the meshes hold no more triangles together than an import takes: where every point would make more,
    /// the triangles are shared out, a station that needs less than its share keeps all of its own, and each of the others leaves rows
    /// or columns out until it is under (<see cref="StepWithin"/>). UVs are the scanner's grid over the whole of what it names, or the
    /// station's own where the numbers run past what the UVs' floats tell apart, whatever is taken of it.</summary>
    public static E57Meshes MeshE57(E57File file, Func<Vec3d, Vec3d> place, ModelImportRules? rules = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(place);
        var stations = file.Scans.Where(s => s.Structured && s.Points.IsOrganised).ToList();
        var most = rules?.MaxTriangles ?? long.MaxValue;
        var steps = Enumerable.Repeat((Row: 1, Column: 1), stations.Count).ToArray();
        var words = "";
        var lost = 0;
        // Counting the cells is cheap and is never under the triangles; only past the most are the triangles themselves counted.
        var cells = rules is null ? 0 : stations.Sum(s => GridTriangles(s.Points, ct));
        if (cells > most)
        {
            var whole = stations.Select(s => Triangles(s, (1, 1), place, most, ct)).ToArray();
            var left = most;
            var rest = stations.Count;
            foreach (var i in Enumerable.Range(0, stations.Count).OrderBy(i => whole[i]))
            {
                // The stations are in the order of what they hold: where they fit together none passes its share, and from the first that
                // does each takes the same.
                var share = left / rest;
                if (whole[i] <= share)
                {
                    left -= whole[i];
                    rest--;
                    continue;
                }
                if (StepWithin(stations[i], place, share, ct) is { } step)
                {
                    steps[i] = step;
                }
                else
                {
                    steps[i] = (0, 0);
                    lost++;
                }
            }
            var thinned = steps.Select(s => s.Row * s.Column).Where(n => n > 1).ToList();
            var inv = CultureInfo.InvariantCulture;
            string Of(int count, string one, string many) => stations.Count == 1 ? "the station " + one : string.Create(inv, $"{count:N0} of the {stations.Count:N0} stations {many}");
            var what = new List<string>();
            if (thinned.Count > 0)
            {
                what.Add(Of(thinned.Count, "is", "are") + string.Create(inv, $" meshed from one point in {thinned.Min()}")
                    + (thinned.Max() > thinned.Min() ? string.Create(inv, $" to {thinned.Max()}") : ""));
            }
            if (lost > 0)
                what.Add(Of(lost, "has no mesh, as none was found under its share", "have no mesh, as none was found under their share"));
            if (what.Count > 0)
            {
                words = string.Create(inv, $"the stations' grids make up to {cells:N0} triangles, more than the {most:N0} an import takes, so ") + string.Join(" and ", what)
                    + (thinned.Count > 0 ? "; thin parts may be missing from that mesh, and the deviation is from it and not from the points left out" : "")
                    + "; the cloud is thinned from every point";
            }
        }
        var meshes = new List<MeshData>();
        for (var i = 0; i < stations.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (steps[i].Row == 0)
                continue;
            var mesh = MeshStation(stations[i], steps[i], place, ct);
            if (mesh.TriangleCount > 0)
                meshes.Add(mesh);
        }
        return new E57Meshes(meshes, words);
    }

    private static MeshData MeshStation(E57Scan scan, (int Row, int Column) step, Func<Vec3d, Vec3d> place, CancellationToken ct)
    {
        int width = scan.Points.GridWidth, height = scan.Points.GridHeight;
        var taken = Taken(scan, step, (0, Steps(height, step.Row)), (0, Steps(width, step.Column)), place, ct);
        var w = taken.GridWidth;
        var built = GridMesher.Build(taken);
        var cells = built.VertexCells;
        var uvs = new float[cells.Length * 2];
        var (column0, row0) = (UvOrigin(scan.Origin.Column, width), UvOrigin(scan.Origin.Row, height));
        for (var v = 0; v < cells.Length; v++)
        {
            uvs[v * 2] = (float)((column0 + cells[v] % w * step.Column + 0.5) / (column0 + width));
            uvs[v * 2 + 1] = (float)((row0 + cells[v] / w * step.Row + 0.5) / (row0 + height));
        }
        return new MeshData(built.Mesh.Positions, built.Mesh.Normals, uvs, built.Mesh.Indices);
    }

    /// <summary>Where a station's UVs count its rows or columns from: the scanner's own numbers, or the station's first where the numbers
    /// run past what the UVs' floats tell apart.</summary>
    private static int UvOrigin(int origin, int count) => origin + count <= MaxE57UvSide ? origin : 0;

    /// <summary>How many are taken of a grid's rows or columns at one in <paramref name="step"/>, from the first.</summary>
    private static int Steps(int count, int step) => (count + step - 1) / step;

    /// <summary>Some of the rows and columns that a station's grid has at the step, each from one up to another, its points placed. One whose
    /// place a mesh's floats do not hold is no point.</summary>
    private static PointCloud Taken(E57Scan scan, (int Row, int Column) step, (int From, int To) rows, (int From, int To) columns,
        Func<Vec3d, Vec3d> place, CancellationToken ct)
    {
        var width = scan.Points.GridWidth;
        var w = columns.To - columns.From;
        var points = new Vec3d[w * (rows.To - rows.From)];
        for (var y = rows.From; y < rows.To; y++)
            for (var x = 0; x < w; x++)
            {
                if ((x & 0xFFFF) == 0)
                    ct.ThrowIfCancellationRequested();
                var p = scan.Points.Points[y * step.Row * width + (columns.From + x) * step.Column];
                if (PointCloud.IsValid(p))
                    p = place(p);
                points[(y - rows.From) * w + x] = float.IsFinite((float)p.X) && float.IsFinite((float)p.Y) && float.IsFinite((float)p.Z) ? p : PointCloud.Invalid;
            }
        return new PointCloud(points, null, null, w, rows.To - rows.From);
    }

    /// <summary>The step at which a station makes no more than <paramref name="share"/> triangles, taking as many of its points as the
    /// search finds, or null when it finds none that is under and makes any.</summary>
    private static (int Row, int Column)? StepWithin(E57Scan scan, Func<Vec3d, Vec3d> place, long share, CancellationToken ct)
    {
        if (share < 1)
            return null;
        var runs = new E57Runs(scan.Points.GridWidth, scan.Points.GridHeight);
        var whole = Triangles(scan, (1, 1), place, long.MaxValue, ct, runs);
        (int Row, int Column)? within = null;
        long most = 0;
        var chance = true;
        ((int Row, int Column) Step, long Triangles, bool Sure) Try(long one)
        {
            var step = runs.Step(one, out var sure);
            var triangles = Triangles(scan, step, place, long.MaxValue, ct);
            if (triangles <= share && triangles > most)
                (within, most, chance) = (step, triangles, !sure);
            return (step, triangles, sure);
        }
        // One point in `over` is known to make too many and one in `under` not to; each count says where between them the share is met.
        // Where the share is no whole part of them, the step just under it is tried beside the search: a grid's edges can bring even that one
        // under the share.
        long over = 1, under = long.MaxValue, one = Math.Max(2, (whole + share - 1) / share);
        var first = Math.Max(2, whole / share);
        if (first < one)
            Try(first);
        while (one > over && one < under)
        {
            var (step, triangles, sure) = Try(one);
            // What a step makes that is sure to keep nothing is chance, too many as well as few, and tells nothing of the steps beside it: the
            // search goes on toward finer ones as from a step that made none.
            var met = triangles == 0 || !sure ? over + (one - over) / 2 : (long)Math.Ceiling((double)step.Row * step.Column * triangles / share);
            if (triangles > share && sure)
            {
                over = one;
                one = Math.Min(Math.Max(met, one + 1), under - 1);
            }
            else
            {
                under = one;
                one = met < one ? Math.Max(met, over + 1) : under;
            }
        }
        // Where nothing sure is under the share, the surfaces are pieces shorter than the steps that are, and how the points taken fall on
        // them is chance: the steps past the first are tried in turn until one makes half of it, each further on by a sixteenth, so all of
        // them together cost a few counts.
        for (one = first; chance && most <= share / 2 && one < scan.Points.Points.Length; one += Math.Max(1, one / 16))
            Try(one);
        return within;
    }

    /// <summary>How far a station's surfaces run along its rows and down its columns: the cells in a line that make triangles, one after the
    /// other. A step longer than a run loses it, wherever the points taken fall, so the runs say which side can bear the longer step: an
    /// upright part is a short run in every row it crosses and one long run in each of its columns, and a level one the other way about.</summary>
    private sealed class E57Runs(int width, int height)
    {
        /// <summary>How much more of its cells a station must keep for a less even step to be taken.</summary>
        private const double LopsidedGain = 0.01;

        private readonly long[] _across = new long[width];
        private readonly long[] _down = new long[height];
        private readonly int[] _open = new int[width];
        private bool _summed;

        /// <summary>The next row of cells: which of them make a triangle.</summary>
        public void Row(ReadOnlySpan<bool> made)
        {
            var run = 0;
            for (var x = 0; x < made.Length; x++)
            {
                if (made[x])
                {
                    run++;
                    _open[x]++;
                    continue;
                }
                _across[run]++;
                _down[_open[x]]++;
                (run, _open[x]) = (0, 0);
            }
            _across[run]++;
        }

        /// <summary>The step that takes one point in <paramref name="one"/>, or the fewest more that whole rows and columns allow. Of the ways
        /// to share it between rows and columns the most even is taken, but for one that keeps <see cref="LopsidedGain"/> more of the cells;
        /// where none is <paramref name="sure"/> to keep any, the most even; and none leaves a single row or column, which is no mesh, unless
        /// every one does.</summary>
        public (int Row, int Column) Step(long one, out bool sure)
        {
            if (!_summed)
            {
                foreach (var run in _open)
                    _down[run]++;
                Sum(_across);
                Sum(_down);
                _summed = true;
            }
            var steps = new List<(int Row, int Column)>();
            for (long row = 1, column; row < height; row = (one + column - 2) / (column - 1))
            {
                column = (one + row - 1) / row;
                if (column < width)
                    steps.Add(((int)row, (int)column));
                if (column == 1)
                    break;
            }
            var even = steps.OrderBy(s => (double)Math.Max(s.Row, s.Column) / Math.Min(s.Row, s.Column)).ToList();
            var (best, most) = (even.Count > 0 ? even[0] : (Row: height, Column: width), 0.0);
            foreach (var step in even)
            {
                var kept = (double)_across[step.Column] * _down[step.Row];
                if (kept > most * (step == (best.Column, best.Row) ? 1 : 1 + LopsidedGain))
                    (best, most) = (step, kept);
            }
            sure = most > 0;
            return best;
        }

        /// <summary>From how many runs there are of each length to how many cells of them a step of each length keeps: a run of n cells has
        /// room for a step of k at n + 1 − k places.</summary>
        private static void Sum(long[] runs)
        {
            long longer = 0, kept = 0;
            for (var k = runs.Length - 1; k > 0; k--)
            {
                longer += runs[k];
                kept += longer;
                runs[k] = kept;
            }
        }
    }

    /// <summary>The triangles <see cref="MeshStation"/> makes at a step, or some number past <paramref name="most"/> when they are more.
    /// The mesher itself is asked, a piece of the grid at a time and nothing kept, so what it leaves out where the depth jumps is not
    /// counted; every row of cells is told to <paramref name="runs"/> as it is counted.</summary>
    private static long Triangles(E57Scan scan, (int Row, int Column) step, Func<Vec3d, Vec3d> place, long most, CancellationToken ct, E57Runs? runs = null)
    {
        int w = Steps(scan.Points.GridWidth, step.Column), h = Steps(scan.Points.GridHeight, step.Row);
        var across = Math.Min(w, CountedCells / CountedRows);
        var band = CountedCells / across;
        var made = runs is null ? [] : new bool[Math.Min(band, h) * w];
        long triangles = 0;
        for (var top = 0; top + 1 < h && w > 1 && triangles <= most; top += band)
        {
            for (var left = 0; left + 1 < w; left += across)
            {
                ct.ThrowIfCancellationRequested();
                // A triangle is judged by the spacing at its corners, which reaches a point past them: the piece is built with a row and a
                // column more on each side, and only the triangles that begin in it are its own.
                int y0 = Math.Max(0, top - 1), x0 = Math.Max(0, left - 1), x1 = Math.Min(w, left + across + 2);
                var built = GridMesher.Build(Taken(scan, step, (y0, Math.Min(h, top + band + 2)), (x0, x1), place, ct));
                var (cells, corners, wide) = (built.VertexCells, built.Mesh.Indices, x1 - x0);
                for (var i = 0; i < corners.Length; i += 3)
                {
                    int a = cells[corners[i]], b = cells[corners[i + 1]], c = cells[corners[i + 2]];
                    var row = y0 + Math.Min(a, Math.Min(b, c)) / wide;
                    var column = x0 + Math.Min(a % wide, Math.Min(b % wide, c % wide));
                    if (row < top || row >= top + band || column < left || column >= left + across)
                        continue;
                    triangles++;
                    if (runs is not null)
                        made[(row - top) * w + column] = true;
                }
            }
            if (runs is null)
                continue;
            for (var row = top; row < Math.Min(h - 1, top + band); row++)
                runs.Row(made.AsSpan((row - top) * w, w - 1));
            Array.Clear(made);
        }
        return triangles;
    }

    /// <summary>The cells of a grid that are meshed at a time to count its triangles, and the fewest rows of them: a row and a column more
    /// are built on each side.</summary>
    private const int CountedCells = 1 << 18;
    private const int CountedRows = 8;

    /// <summary>The most triangles a grid can make: two where four neighbours have a point, one where three have.</summary>
    private static long GridTriangles(PointCloud grid, CancellationToken ct)
    {
        int width = grid.GridWidth, height = grid.GridHeight;
        long triangles = 0;
        for (var y = 0; y + 1 < height; y++)
        {
            ct.ThrowIfCancellationRequested();
            int Valid(int x) => (PointCloud.IsValid(grid.Points[y * width + x]) ? 1 : 0) + (PointCloud.IsValid(grid.Points[(y + 1) * width + x]) ? 1 : 0);
            var before = Valid(0);
            for (var x = 1; x < width; x++)
            {
                var here = Valid(x);
                triangles += Math.Max(0, before + here - 2);
                before = here;
            }
        }
        return triangles;
    }

    private static XElement? Child(XElement e, string name) => e.Elements().FirstOrDefault(c => c.Name.LocalName == name);

    private static string TypeOf(XElement e) => (string?)e.Attribute("type") ?? "";

    private static double Number(XElement? e, double fallback = 0) =>
        e is not null && double.TryParse(e.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static long Int64Attr(XElement e, string name, long fallback) =>
        e.Attribute(name) is { } a && long.TryParse(a.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static double Attr(XElement e, string name, double fallback) =>
        e.Attribute(name) is { } a && double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    /// <summary>One prototype field of a compressed vector and how its values are packed.</summary>
    private sealed class E57Field
    {
        public required string Name { get; init; }
        public required int Bits { get; init; }
        public bool IsFloat { get; init; }
        public double Min { get; init; }
        public double Max { get; init; }
        public double Scale { get; init; } = 1;
        public double Offset { get; init; }
        public long IntMin { get; init; }
        public List<byte> Bytes { get; } = [];
        public long BitAt;
        public long Decoded;

        public long Available(long records) => Bits == 0 ? records : Decoded + (Bytes.Count * 8L - BitAt) / Bits;

        public double Next()
        {
            if (Bits == 0)
            {
                Decoded++;
                return IsFloat ? Min : IntMin * Scale + Offset;
            }
            var raw = Take(Bits);
            Decoded++;
            if (IsFloat)
                return Bits == 32 ? BitConverter.Int32BitsToSingle((int)raw) : BitConverter.Int64BitsToDouble((long)raw);
            return unchecked((long)((ulong)IntMin + raw)) * Scale + Offset;
        }

        /// <summary>The next <paramref name="n"/> bits, least significant first (the bit-pack codec's order).</summary>
        private ulong Take(int n)
        {
            ulong v = 0;
            var got = 0;
            while (got < n)
            {
                var byteAt = (int)(BitAt >> 3);
                var bit = (int)(BitAt & 7);
                var take = Math.Min(8 - bit, n - got);
                var b = (ulong)((Bytes[byteAt] >> bit) & ((1 << take) - 1));
                v |= b << got;
                got += take;
                BitAt += take;
            }
            return v;
        }

        /// <summary>Drops the bytes every decoded value has passed.</summary>
        public void Compact()
        {
            var whole = (int)(BitAt >> 3);
            if (whole < 4096)
                return;
            Bytes.RemoveRange(0, whole);
            BitAt -= whole * 8L;
        }
    }

    private static E57Field FieldOf(XElement e)
    {
        var name = e.Name.LocalName;
        switch (TypeOf(e))
        {
            case "Float":
            {
                var single = ((string?)e.Attribute("precision") ?? "double") == "single";
                return new E57Field { Name = name, Bits = single ? 32 : 64, IsFloat = true, Min = Attr(e, "minimum", 0) };
            }
            case "Integer" or "ScaledInteger":
            {
                var scaled = TypeOf(e) == "ScaledInteger";
                // The standard's defaults are the whole int64 range (libE57Format omits a limit at its default).
                var min = Int64Attr(e, "minimum", long.MinValue);
                var max = Int64Attr(e, "maximum", long.MaxValue);
                if (max < min)
                    throw new FormatException($"the E57 field {name} has its maximum below its minimum");
                var span = unchecked((ulong)max - (ulong)min);
                var bits = span == 0 ? 0 : 64 - BitOperations.LeadingZeroCount(span);
                return new E57Field
                {
                    Name = name,
                    Bits = bits,
                    IntMin = min,
                    Min = min,
                    Max = max,
                    Scale = scaled ? Attr(e, "scale", 1) : 1,
                    Offset = scaled ? Attr(e, "offset", 0) : 0,
                };
            }
            default:
                throw new NotSupportedException($"the E57 field {name} is of type {TypeOf(e)}, which a point record does not carry here");
        }
    }

    /// <summary>What a file's scans have taken so far, of the file and of the node's memory. Each scan is held to its own section and
    /// grid; together they are held to the file, so many scans cannot each claim the same bytes or the same allowance.</summary>
    private sealed class E57Taken(long fileBytes)
    {
        private double _places;

        public double SectionBytes { get; set; }

        /// <summary>Takes room for points or grid cells, before memory is taken for them: one for every four bytes of the file, and
        /// <see cref="MaxE57SparePlaces"/> more. A scanner's point is more than four bytes, so only empty cells and points of next to
        /// no bits come past it.</summary>
        public void Room(string name, long places)
        {
            _places += places;
            if (_places > MaxE57SparePlaces + fileBytes / 4.0)
                throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                    $"{name} and the scans before it take room for {_places:N0} points and grid cells, more than a file of {fileBytes:N0} bytes is given: their grids are mostly empty, or their points hold next to nothing — import fewer stations at a time"));
        }
    }

    private static E57Scan ReadE57Scan(E57Pages file, XElement scan, int index, E57Taken taken, CancellationToken ct)
    {
        var name = Child(scan, "name")?.Value.Trim() ?? "Scan " + (index + 1).ToString(CultureInfo.InvariantCulture);
        var guid = Child(scan, "guid")?.Value.Trim() ?? "";
        var rotation = (W: 1.0, X: 0.0, Y: 0.0, Z: 0.0);
        var translation = Vec3d.Zero;
        if (Child(scan, "pose") is { } pose)
        {
            if (Child(pose, "rotation") is { } r)
                rotation = (Number(Child(r, "w"), 1), Number(Child(r, "x")), Number(Child(r, "y")), Number(Child(r, "z")));
            if (Child(pose, "translation") is { } t)
                translation = new Vec3d(Number(Child(t, "x")), Number(Child(t, "y")), Number(Child(t, "z")));
        }
        var points = Child(scan, "points") ?? throw new FormatException($"{name} has no points");
        if (TypeOf(points) != "CompressedVector")
            throw new FormatException($"{name}'s points are not a compressed vector");
        var codecs = Child(points, "codecs");
        if (codecs is not null && codecs.Elements().Any())
            throw new NotSupportedException($"{name} uses a codec other than bit-pack, which is not read");
        var records = (long)Attr(points, "recordCount", 0);
        var at = (long)Attr(points, "fileOffset", 0);
        if (records < 0)
            throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"{name} declares {records} points"));
        if (at < 0 || at >= file.PhysicalLength)
            throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"{name}'s points lie beyond the end of the file (offset {at:N0})"));
        var prototype = Child(points, "prototype") ?? throw new FormatException($"{name}'s points have no prototype");
        var fields = prototype.Elements().Select(FieldOf).ToList();
        int Find(string n) => fields.FindIndex(f => f.Name == n);
        int cx = Find("cartesianX"), cy = Find("cartesianY"), cz = Find("cartesianZ");
        int sr = Find("sphericalRange"), sa = Find("sphericalAzimuth"), se = Find("sphericalElevation");
        var cartesian = cx >= 0 && cy >= 0 && cz >= 0;
        if (!cartesian && (sr < 0 || sa < 0 || se < 0))
            throw new NotSupportedException($"{name} has neither cartesian nor spherical coordinates");
        int invalid = Find(cartesian ? "cartesianInvalidState" : "sphericalInvalidState");
        int red = Find("colorRed"), green = Find("colorGreen"), blue = Find("colorBlue");
        int row = Find("rowIndex"), column = Find("columnIndex");
        var colour = red >= 0 && green >= 0 && blue >= 0;
        var structured = row >= 0 && column >= 0;

        // The rotation of a unit quaternion (w, x, y, z).
        var (qw, qx, qy, qz) = rotation;
        var norm = Math.Sqrt(qw * qw + qx * qx + qy * qy + qz * qz);
        if (norm > 0)
            (qw, qx, qy, qz) = (qw / norm, qx / norm, qy / norm, qz / norm);
        var rot = new Mat3d(
            1 - 2 * (qy * qy + qz * qz), 2 * (qx * qy - qz * qw), 2 * (qx * qz + qy * qw),
            2 * (qx * qy + qz * qw), 1 - 2 * (qx * qx + qz * qz), 2 * (qy * qz - qx * qw),
            2 * (qx * qz - qy * qw), 2 * (qy * qz + qx * qw), 1 - 2 * (qx * qx + qy * qy));

        int Byte(E57Field f, double v) => f.Max > f.Min ? (int)Math.Clamp(Math.Round((v - f.Min) * 255 / (f.Max - f.Min)), 0, 255) : (int)Math.Clamp(v, 0, 255);

        // The binary section: its header, then data packets, each carrying a run of every field's byte stream.
        Span<byte> section = stackalloc byte[32];
        file.ReadLogical(E57Pages.Logical(at), section);
        if (section[0] != 1)
            throw new FormatException($"{name}'s binary section is not a compressed vector section (id {section[0]})");
        var sectionLength = BinaryPrimitives.ReadUInt64LittleEndian(section[8..]);
        if ((double)E57Pages.Logical(at) + sectionLength > file.LogicalLength)
            throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"{name}'s section of {sectionLength:N0} bytes runs past the end of the file"));
        taken.SectionBytes += sectionLength;
        if (taken.SectionBytes > file.LogicalLength)
            throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                $"{name}'s section and those of the scans before it are {taken.SectionBytes:N0} bytes, more than the file holds: scans share the same points"));
        // Every record takes its fields' bits of the section's byte streams: the count is held to what the section can carry before
        // anything is allocated for it, and a record of no bits (every field constant) carries nothing a count could be checked by.
        var bitsPerRecord = fields.Sum(f => (long)f.Bits);
        if (records > 0 && bitsPerRecord == 0)
            throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"{name}'s fields are all constant: its {records:N0} points carry no bits"));
        if ((double)records * bitsPerRecord > (double)sectionLength * 8)
        {
            throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                $"{name} declares {records:N0} points, more than its section of {sectionLength:N0} bytes holds at {bitsPerRecord} bits a point"));
        }
        taken.Room(name, records);
        var pts = new List<Vec3d>((int)Math.Min(records, 1 << 20));
        var cols = colour ? new List<int>(pts.Capacity) : null;
        var rows = structured ? new List<(int R, int C)>(pts.Capacity) : null;
        var dataAt = (long)BinaryPrimitives.ReadUInt64LittleEndian(section[16..]);
        var end = E57Pages.Logical(at) + (long)sectionLength;
        var cursor = E57Pages.Logical(dataAt);
        long done = 0;
        var header = new byte[6];
        var packet = new byte[65536];
        // On the heap: the file says how many fields there are, and a stack that runs out takes the process with it.
        var v = new double[fields.Count];
        while (done < records)
        {
            ct.ThrowIfCancellationRequested();
            if (cursor + 4 > end)
                throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"{name} ends after {done:N0} of {records:N0} points"));
            file.ReadLogical(cursor, header.AsSpan(0, 4));
            var type = header[0];
            var length = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(2)) + 1;
            if (type != 1)
            {
                // Index (0) and empty (2) packets carry no points.
                cursor += length;
                continue;
            }
            file.ReadLogical(cursor, packet.AsSpan(0, length));
            var streams = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4));
            if (streams != fields.Count)
                throw new FormatException($"{name}'s data packet carries {streams} streams for {fields.Count} fields");
            var bufferAt = 6 + 2 * streams;
            for (var s = 0; s < streams; s++)
            {
                var n = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(6 + 2 * s));
                if (bufferAt + n > length)
                    throw new FormatException($"{name}'s data packet is shorter than its buffers");
                fields[s].Bytes.AddRange(packet.AsSpan(bufferAt, n));
                bufferAt += n;
            }
            cursor += length;
            var ready = fields.Min(f => f.Available(records));
            ready = Math.Min(ready, records);
            for (; done < ready; done++)
            {
                for (var f = 0; f < fields.Count; f++)
                    v[f] = fields[f].Next();
                if (invalid >= 0 && v[invalid] != 0)
                    continue;
                Vec3d local;
                if (cartesian)
                {
                    local = new Vec3d(v[cx], v[cy], v[cz]);
                }
                else
                {
                    double range = v[sr], az = v[sa], el = v[se];
                    local = new Vec3d(range * Math.Cos(el) * Math.Cos(az), range * Math.Cos(el) * Math.Sin(az), range * Math.Sin(el));
                }
                pts.Add(rot * local + translation);
                cols?.Add((Byte(fields[red], v[red]) << 16) | (Byte(fields[green], v[green]) << 8) | Byte(fields[blue], v[blue]));
                // A number an int does not hold is damage, refused before it is narrowed; how far apart the numbers lie is held below.
                if (structured && Math.Max(v[row], v[column]) is >= int.MaxValue and var far)
                {
                    throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                        $"{name} numbers a row or a column {far:N0}, past the {int.MaxValue:N0} a grid may have: its row and column indices are damaged"));
                }
                rows?.Add(((int)v[row], (int)v[column]));
            }
            foreach (var f in fields)
                f.Compact();
        }

        PointCloud cloud;
        var origin = (Row: 0, Column: 0);
        if (structured && rows!.Count > 0)
        {
            // The window of the scanner's grid its points use, lowest to highest: what a crop left out costs nothing.
            int top = int.MaxValue, left = int.MaxValue, bottom = -1, right = -1;
            foreach (var (r, c) in rows)
            {
                if (r < 0 || c < 0)
                    continue;
                (top, left) = (Math.Min(top, r), Math.Min(left, c));
                (bottom, right) = (Math.Max(bottom, r), Math.Max(right, c));
            }
            if (bottom < 0)
                (top, left, bottom, right) = (0, 0, 0, 0);
            origin = (top, left);
            var height = (long)bottom - top + 1;
            var width = (long)right - left + 1;
            // The grid organises the points it has: one far larger than the scan's records (invalid cells included) is a damaged
            // index, refused before the grid is allocated.
            if (width * height > Math.Min(MaxE57GridCells, Math.Max(E57GridCellsPerRecord * records, 1 << 20)))
            {
                throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                    $"{name}'s grid of {width:N0} × {height:N0} cells is far larger than its {records:N0} points: its row and column indices are damaged"));
            }
            taken.Room(name, Math.Max(0, width * height - records));
            var grid = new Vec3d[width * height];
            Array.Fill(grid, new Vec3d(double.NaN, double.NaN, double.NaN));
            var gridColours = colour ? new int[grid.Length] : null;
            for (var i = 0; i < pts.Count; i++)
            {
                var (r, c) = rows[i];
                if (r < 0 || c < 0)
                    continue;
                var cell = (r - top) * width + (c - left);
                grid[cell] = pts[i];
                if (gridColours is not null)
                    gridColours[cell] = cols![i];
            }
            cloud = new PointCloud(grid, null, gridColours, (int)width, (int)height);
        }
        else
        {
            cloud = new PointCloud([.. pts], null, cols?.ToArray());
        }
        return new E57Scan(name, guid, cloud, structured, records, translation, rotation) { Origin = origin };
    }

    /// <summary>The most cells a structured scan's grid may have (24 bytes each).</summary>
    private const long MaxE57GridCells = 200_000_000;

    /// <summary>The most rows, and the most columns, that a UV over all of them still tells apart in a float.</summary>
    private const int MaxE57UvSide = 1 << 22;

    /// <summary>How many grid cells a structured scan may have for each record it declares (cells no record names are invalid).</summary>
    private const long E57GridCellsPerRecord = 16;

    /// <summary>The most points and grid cells all of a file's scans may have past one for every four bytes of it (24 bytes each and more).</summary>
    private const long MaxE57SparePlaces = 1 << 24;

    /// <summary>The longest XML read (a scan's description is a few thousand bytes of it), and the deepest: a scan's is under ten.</summary>
    private const int MaxE57Xml = 16 * 1024 * 1024;
    private const int MaxE57Depth = 64;

    /// <summary>An E57 file's pages: logical bytes read through the 1020-byte data of each 1024-byte page, each page's CRC-32C checked
    /// once on first read.</summary>
    private sealed class E57Pages(Stream stream)
    {
        private readonly HashSet<long> _checked = [];
        private readonly byte[] _page = new byte[E57PageSize];
        private long _cached = -1;

        /// <summary>The file's length in bytes (as large as a long holds when the stream cannot say).</summary>
        public long PhysicalLength { get; } = stream.CanSeek ? stream.Length : long.MaxValue;

        /// <summary>The logical bytes the file holds (its pages' data, the CRCs taken out).</summary>
        public long LogicalLength => PhysicalLength == long.MaxValue ? long.MaxValue : Logical(PhysicalLength);

        /// <summary>The logical offset of a physical one (the CRCs taken out).</summary>
        public static long Logical(long physical) => physical / E57PageSize * E57PageData + physical % E57PageSize;

        public void ReadLogical(long logical, Span<byte> into)
        {
            while (into.Length > 0)
            {
                var page = logical / E57PageData;
                var within = (int)(logical % E57PageData);
                Load(page);
                var n = Math.Min(into.Length, E57PageData - within);
                _page.AsSpan(within, n).CopyTo(into);
                into = into[n..];
                logical += n;
            }
        }

        private void Load(long page)
        {
            if (page == _cached)
                return;
            stream.Seek(page * E57PageSize, SeekOrigin.Begin);
            var got = 0;
            while (got < E57PageSize)
            {
                var n = stream.Read(_page, got, E57PageSize - got);
                if (n == 0)
                    break;
                got += n;
            }
            if (got < E57PageSize)
                throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"the E57 file ends inside page {page}"));
            if (_checked.Add(page))
            {
                var stored = BinaryPrimitives.ReadUInt32BigEndian(_page.AsSpan(E57PageData));
                var computed = Crc32C(_page.AsSpan(0, E57PageData));
                if (stored != computed)
                {
                    _checked.Remove(page);
                    throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                        $"E57 page {page} fails its CRC-32C check (bytes {page * E57PageSize:N0}–{page * E57PageSize + E57PageSize - 1:N0}): the file is damaged there"));
                }
            }
            _cached = page;
        }
    }

    /// <summary>CRC-32C (Castagnoli), reflected, initial and final value all ones — the checksum of each E57 page.</summary>
    public static uint Crc32C(ReadOnlySpan<byte> data)
    {
        var crc = ~0u;
        var i = 0;
        for (; i + 8 <= data.Length; i += 8)
            crc = (uint)BitOperations.Crc32C(crc, BinaryPrimitives.ReadUInt64LittleEndian(data[i..]));
        for (; i < data.Length; i++)
            crc = BitOperations.Crc32C(crc, data[i]);
        return ~crc;
    }
}
