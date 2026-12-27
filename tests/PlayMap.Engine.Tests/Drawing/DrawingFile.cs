using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>A stage drawing written in bytes: boxes in the drawing's millimetres, each a 3DS of its own, in an MVR.</summary>
internal sealed class DrawingFile
{
    private readonly List<(string Name, StringBuilder Nodes)> _layers = [];
    private readonly List<(string Name, byte[] Data)> _files = [];

    public static string Id(int n) => $"22222222-0000-4000-8000-{n:x12}";

    public static string LayerId(int n) => $"33333333-0000-4000-8000-{n:x12}";

    public DrawingFile Layer(string name)
    {
        _layers.Add((name, new StringBuilder()));
        return this;
    }

    /// <summary>A box whose near lower left corner is at a place.</summary>
    public DrawingFile Box(int id, string name, (double X, double Y, double Z) size, (double X, double Y, double Z) at, bool screen = false) =>
        Shape(id, name, Box3ds((float)size.X, (float)size.Y, (float)size.Z), at, screen);

    public DrawingFile Shape(int id, string name, byte[] tds, (double X, double Y, double Z) at, bool screen = false)
    {
        var file = string.Create(CultureInfo.InvariantCulture, $"s{_files.Count}.3ds");
        _files.Add((file, tds));
        var kind = screen ? "VideoScreen" : "SceneObject";
        return Node(string.Create(CultureInfo.InvariantCulture,
            $$"""<{{kind}} name="{{name}}" uuid="{{Id(id)}}"><Matrix>{1,0,0}{0,1,0}{0,0,1}{{{at.X}},{{at.Y}},{{at.Z}}}</Matrix><Geometries><Geometry3D fileName="{{file}}"/></Geometries></{{kind}}>"""));
    }

    public DrawingFile Projector(int id, string name, (double X, double Y, double Z) at) => Node(string.Create(CultureInfo.InvariantCulture,
        $$"""<Projector name="{{name}}" uuid="{{Id(id)}}"><Matrix>{1,0,0}{0,1,0}{0,0,1}{{{at.X}},{{at.Y}},{{at.Z}}}</Matrix></Projector>"""));

    public DrawingFile Node(string xml)
    {
        if (_layers.Count == 0)
            Layer("Set");
        _layers[^1].Nodes.Append(xml);
        return this;
    }

    /// <param name="path">Where to.</param>
    /// <param name="layers">The number the first layer's UUID ends in.</param>
    public string Write(string path, int layers = 1)
    {
        var scene = $"""<?xml version="1.0" encoding="UTF-8"?><GeneralSceneDescription verMajor="1" verMinor="6" provider="Test"><Scene><Layers>{string.Concat(_layers.Select((l, i) => $"""<Layer name="{l.Name}" uuid="{LayerId(i + layers)}"><ChildList>{l.Nodes}</ChildList></Layer>"""))}</Layers></Scene></GeneralSceneDescription>""";
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, data) in _files.Prepend(("GeneralSceneDescription.xml", Encoding.UTF8.GetBytes(scene))))
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
            entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var into = entry.Open();
            into.Write(data);
        }
        return path;
    }

    private static byte[] Box3ds(float x, float y, float z) => Mesh3ds([0, 0, 0, x, 0, 0, x, y, 0, 0, y, 0, 0, 0, z, x, 0, z, x, y, z, 0, y, z],
        [4, 5, 6, 4, 6, 7, 0, 2, 1, 0, 3, 2, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7]);

    /// <summary>One mesh as a 3DS holds it; its v runs up.</summary>
    public static byte[] Mesh3ds(float[] positions, int[] corners)
    {
        var faces = new byte[2 + corners.Length / 3 * 8];
        BitConverter.TryWriteBytes(faces, (ushort)(corners.Length / 3));
        for (var t = 0; t < corners.Length / 3; t++)
            for (var k = 0; k < 3; k++)
                BitConverter.TryWriteBytes(faces.AsSpan(2 + t * 8 + k * 2), (ushort)corners[t * 3 + k]);
        var points = new byte[2 + positions.Length * 4];
        BitConverter.TryWriteBytes(points, (ushort)(positions.Length / 3));
        Buffer.BlockCopy(positions, 0, points, 2, positions.Length * 4);
        return Chunk(0x4D4D, Chunk(0x3D3D, Chunk(0x4000, [(byte)'m', 0, .. Chunk(0x4100, [.. Chunk(0x4110, points), .. Chunk(0x4120, faces)])])));
    }

    private static byte[] Chunk(int id, byte[] holds) => [(byte)id, (byte)(id >> 8), .. BitConverter.GetBytes(6 + holds.Length), .. holds];
}
