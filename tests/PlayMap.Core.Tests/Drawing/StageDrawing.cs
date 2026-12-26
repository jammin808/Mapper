using System.Globalization;
using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>A whole drawing in bytes, of boxes: what a person draws, said in the drawing's millimetres.</summary>
internal sealed class StageDrawing
{
    private readonly List<(string Name, List<string> Nodes)> _layers = [];
    private readonly List<ZipBytes> _files = [];

    public StageDrawing Layer(string name)
    {
        _layers.Add((name, []));
        return this;
    }

    /// <summary>A box whose near lower left corner is at a place, known by the number its UUID ends in.</summary>
    public StageDrawing Box(int id, string name, (double X, double Y, double Z) size, (double X, double Y, double Z) at, bool screen = false, bool glb = false, string group = "", string turn = "{1,0,0}{0,1,0}{0,0,1}") =>
        Shape(id, name, glb ? GlbBox(size, $"b{_files.Count}.glb") : TdsBox(size, $"b{_files.Count}.3ds"), at, screen, group, turn);

    public StageDrawing Shape(int id, string name, ZipBytes file, (double X, double Y, double Z) at, bool screen = false, string group = "", string turn = "{1,0,0}{0,1,0}{0,0,1}")
    {
        _files.Add(file);
        var kind = screen ? "VideoScreen" : "SceneObject";
        var node = string.Create(CultureInfo.InvariantCulture,
            $$"""<{{kind}} name="{{name}}" uuid="{{DrawingBytes.Id(id)}}"><Matrix>{{turn}}{{{at.X}},{{at.Y}},{{at.Z}}}</Matrix><Geometries><Geometry3D fileName="{{file.Name}}"/></Geometries></{{kind}}>""");
        return Node(group.Length == 0 ? node : $"""<GroupObject name="{group}" uuid="{DrawingBytes.Id(9000 + id)}"><ChildList>{node}</ChildList></GroupObject>""");
    }

    public StageDrawing Projector(int id, string name, (double X, double Y, double Z) at) => Node(string.Create(CultureInfo.InvariantCulture,
        $$"""<Projector name="{{name}}" uuid="{{DrawingBytes.Id(id)}}"><Matrix>{1,0,0}{0,1,0}{0,0,1}{{{at.X}},{{at.Y}},{{at.Z}}}</Matrix></Projector>"""));

    public StageDrawing Node(string xml)
    {
        if (_layers.Count == 0)
            Layer("Stage");
        _layers[^1].Nodes.Add(xml);
        return this;
    }

    public static string LayerId(int number) => $"33333333-0000-4000-8000-{number:x12}";

    /// <param name="layerUuid">What every layer says its UUID is, in place of one of its own.</param>
    public byte[] Bytes(string? layerUuid = null)
    {
        var scene = DrawingBytes.Scene($"<Layers>{string.Concat(_layers.Select((l, i) => $"""<Layer name="{l.Name}" uuid="{layerUuid ?? LayerId(i + 1)}"><ChildList>{string.Concat(l.Nodes)}</ChildList></Layer>"""))}</Layers>");
        return DrawingBytes.Zip([new ZipBytes(DrawingBytes.SceneName, scene), .. _files]);
    }

    public DrawingProposal Read(string file = "venue.mvr")
    {
        using var stream = new MemoryStream(Bytes());
        return DrawingProposal.Read(stream, file);
    }

    private static readonly int[] Faces =
        [4, 5, 6, 4, 6, 7, 0, 2, 1, 0, 3, 2, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7];

    private static ZipBytes TdsBox((double X, double Y, double Z) s, string name)
    {
        var (x, y, z) = ((float)s.X, (float)s.Y, (float)s.Z);
        return new ZipBytes(name, ShapeBytes.Tds([0, 0, 0, x, 0, 0, x, y, 0, 0, y, 0, 0, 0, z, x, 0, z, x, y, z, 0, y, z], Faces));
    }

    /// <summary>The same box as a glb has it: metres, Y up, the drawing's y away from the front.</summary>
    private static ZipBytes GlbBox((double X, double Y, double Z) s, string name)
    {
        var (x, y, z) = ((float)(s.X / 1000), (float)(-s.Y / 1000), (float)(s.Z / 1000));
        return new ZipBytes(name, ShapeBytes.Glb([0, 0, 0, x, 0, 0, x, 0, y, 0, 0, y, 0, z, 0, x, z, 0, x, z, y, 0, z, y], Faces));
    }

    /// <summary>The surface a row or a layer makes, as it is taken in where a drawing's zero is the stage's.</summary>
    public static Surface Surface(string id, string name, string uuid, DrawnFacts facts, string file = "venue.mvr", params string[] pieces)
    {
        var at = Transform3.Identity with { Position = facts.Pivot };
        return new Surface(id, name, "ms_" + id, at, [], SurfaceContent.Empty, 1, [], true, false, "#9AA5B1", ["drawing"])
        {
            Drawing = new DrawnFrom(uuid, file, facts.Triangles, facts.Size, facts.AreaM2, facts.Middle, facts.Pivot, at) { Pieces = [.. pieces] },
        };
    }

    /// <summary>The surface a layer taken whole makes, which remembers what went into it.</summary>
    public static Surface Whole(string id, PlannedLayer layer, string file = "venue.mvr") =>
        Surface(id, layer.Layer.Name, layer.Layer.Uuid, layer.Facts!, file, [.. layer.Rows.Select(r => r.Uuid)]);

    public static Project Holding(params Surface[] surfaces)
    {
        var p = Project.CreateDefault("Drawn");
        return p.WithStage(st => st with { Surfaces = [.. surfaces] });
    }

    /// <summary>The project a drawing's row was taken into.</summary>
    public static Project Holding(DrawingProposal proposal, params int[] rows) =>
        Holding([.. rows.Select(n => proposal.Rows[n - 1]).Select(r => Surface($"sf_{r.Number}", r.Title, r.Uuid, r.Facts!))]);
}
