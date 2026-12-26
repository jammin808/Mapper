using System.Buffers.Binary;

namespace PlayMap.Core.Geometry;

public static partial class MeshIO
{
    /// <summary>Reads a 3DS file's triangles, every mesh of it in one, as a stage drawing (MVR) carries them: its axes and its unit are the
    /// file's own, and its vertices lie where they are used, so a mesh's own place (0x4160) is not applied. Each chunk is held to the one
    /// it lies in, each count to the bytes there are and to <paramref name="import"/>. UVs are kept where every mesh has them, v turned to
    /// grow downward. Vertices no triangle uses are left out.</summary>
    internal static MeshData Read3ds(ReadOnlyMemory<byte> file, ModelImportRules import, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(import);
        return new TdsReader(file, import, ct).Read();
    }

    private sealed class TdsReader(ReadOnlyMemory<byte> file, ModelImportRules import, CancellationToken ct)
    {
        private const int HeadBytes = 6, VertexBytes = 12, FaceBytes = 8, UvBytes = 8;
        private const ushort Main = 0x4D4D, Editor = 0x3D3D, Object = 0x4000, TriMesh = 0x4100, Vertices = 0x4110, Faces = 0x4120, MapCoordinates = 0x4140;

        private readonly List<float> _positions = [];
        private readonly List<float> _uvs = [];
        private readonly List<uint> _corners = [];
        private bool _everyUv = true;
        private long _asked;

        public MeshData Read()
        {
            if (file.Length < HeadBytes || U16(0) != Main)
                throw new FormatException("it is no 3DS file");
            // The one chunk that holds the rest; what a program leaves after it is not the file's.
            Each(0, file.Length, 1, (_, from, to) => Each(from, to, int.MaxValue, ReadEditor));
            if (_corners.Count == 0)
                throw new FormatException("it holds no triangle");
            return new MeshData([.. _positions], [], _everyUv ? [.. _uvs] : [], [.. _corners]);
        }

        private void ReadEditor(ushort id, int from, int to)
        {
            if (id != Editor)
                return;
            Each(from, to, int.MaxValue, (kind, at, end) =>
            {
                if (kind != Object)
                    return;
                var name = file.Span[at..end].IndexOf((byte)0);
                if (name < 0)
                    throw Damaged("an object's name does not end");
                Each(at + name + 1, end, int.MaxValue, (part, a, b) =>
                {
                    if (part == TriMesh)
                        ReadMesh(a, b);
                });
            });
        }

        private void ReadMesh(int from, int to)
        {
            (int At, int Count) vertices = (0, 0), faces = (0, 0), uvs = (0, 0);
            Each(from, to, int.MaxValue, (id, at, end) =>
            {
                if (id == Vertices)
                    vertices = List(at, end, VertexBytes);
                else if (id == Faces)
                    faces = List(at, end, FaceBytes);
                else if (id == MapCoordinates)
                    uvs = List(at, end, UvBytes);
            });
            if (faces.Count == 0)
                return;
            import.Hold((_corners.Count / 3) + (long)faces.Count, _positions.Count / 3);
            var mapped = uvs.Count == vertices.Count;
            _everyUv &= mapped;
            var taken = new int[vertices.Count];
            Array.Fill(taken, -1);
            for (var f = 0; f < faces.Count; f++)
            {
                for (var k = 0; k < 3; k++)
                {
                    int v = U16(faces.At + f * FaceBytes + k * 2);
                    if (v >= vertices.Count)
                        throw Damaged("a triangle names a vertex past its mesh's");
                    if (taken[v] < 0)
                    {
                        taken[v] = _positions.Count / 3;
                        var at = vertices.At + v * VertexBytes;
                        _positions.AddRange([F32(at), F32(at + 4), F32(at + 8)]);
                        if (mapped)
                            _uvs.AddRange([F32(uvs.At + v * UvBytes), 1 - F32(uvs.At + v * UvBytes + 4)]);
                        else
                            _uvs.AddRange([0, 0]);
                    }
                    _corners.Add((uint)taken[v]);
                }
            }
        }

        /// <summary>A counted list at the head of a chunk, whose bytes are there.</summary>
        private (int At, int Count) List(int at, int end, int each)
        {
            if (end - at < 2)
                throw Damaged("a list has no count");
            int count = U16(at);
            return count * each <= end - at - 2 ? (at + 2, count) : throw Damaged("a list runs past its chunk");
        }

        /// <summary>The first chunks from one place to another, <paramref name="most"/> of them at most, each told by its kind and where what
        /// it holds begins and ends. Fewer bytes than a chunk's head at the end are passed over.</summary>
        private void Each(int from, int to, int most, Action<ushort, int, int> each)
        {
            for (var at = from; to - at >= HeadBytes && most > 0; most--)
            {
                if ((_asked++ & 0xFFF) == 0)
                    ct.ThrowIfCancellationRequested();
                var length = BinaryPrimitives.ReadUInt32LittleEndian(file.Span[(at + 2)..]);
                if (length < HeadBytes || length > to - at)
                    throw Damaged("a chunk runs past what it lies in");
                each(U16(at), at + HeadBytes, at + (int)length);
                at += (int)length;
            }
        }

        private static FormatException Damaged(string how) => new($"it is a damaged 3DS file: {how}");

        private ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(file.Span[at..]);

        private float F32(int at) => BinaryPrimitives.ReadSingleLittleEndian(file.Span[at..]);
    }
}
