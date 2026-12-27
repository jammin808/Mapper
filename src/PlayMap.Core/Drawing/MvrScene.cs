using System.Globalization;
using System.Text;
using System.Xml;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Drawing;

/// <summary>One shape of a piece: the file in the archive that holds it, and the place its own axes have in the drawing, every matrix from
/// the shape outward applied.</summary>
public sealed record PlacedShape(string File, DrawnMatrix ToDrawing);

/// <summary>A layer of a drawing, numbered from one as it is listed.</summary>
public sealed record DrawnLayer(int Number, string Uuid, string Name)
{
    /// <summary>Why the layer cannot be taken as one ("" when it can).</summary>
    public string Fault { get; init; } = "";
}

/// <summary>An object of a drawing that has a shape: a video screen, or a plain object of the scene.</summary>
public sealed record DrawnPiece(string Uuid, string Name, int Layer, bool IsScreen, IReadOnlyList<PlacedShape> Shapes)
{
    /// <summary>The name of the group it lies in ("" when it is in none, or in one with no name).</summary>
    public string Group { get; init; } = "";

    /// <summary>What a screen says it shows, in words ("" when it says nothing). Never opened.</summary>
    public string Source { get; init; } = "";

    /// <summary>Why it is not offered ("" when it is).</summary>
    public string Fault { get; init; } = "";
}

/// <summary>A projector of a drawing: its name and its place, in the drawing's millimetres. MVR says neither which way one points, nor its
/// lens, nor its raster.</summary>
public sealed record DrawnProjector(string Uuid, string Name, int Layer, Vec3d Place)
{
    public string Source { get; init; } = "";

    /// <summary>Why its place cannot be told ("" when it can).</summary>
    public string Fault { get; init; } = "";
}

/// <summary>What the scene of an MVR file holds, read tolerantly by the names of its nodes: the two programs whose files were read write
/// versions the published schema refuses. Fixtures, trusses, supports, focus points and nodes not known are counted. A fault in the
/// scene refuses the drawing; one in a piece is that piece's, and the rest is read.</summary>
public sealed record MvrScene(string Version, string Provider, IReadOnlyList<DrawnLayer> Layers, IReadOnlyList<DrawnPiece> Pieces,
    IReadOnlyList<DrawnProjector> Projectors)
{
    /// <summary>How many nodes of each name are in the scene and not offered.</summary>
    public IReadOnlyDictionary<string, int> NotOffered { get; init; } = new Dictionary<string, int>();

    /// <summary>What is in the scene and gives nothing to take in, by its UUID, each with how it stands there in words.</summary>
    public IReadOnlyDictionary<string, string> Bare { get; init; } = new Dictionary<string, string>();

    public int ScreensWithNoShape { get; init; }

    public int ObjectsWithNoShape { get; init; }

    /// <summary>Reads the XML of the drawing called <paramref name="name"/>.</summary>
    public static MvrScene Read(ReadOnlyMemory<byte> xml, string name, DrawingLimits? limits = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        limits ??= DrawingLimits.Default;
        name = DrawingWords.Shown(name);
        if (xml.Length > limits.SceneBytes)
            throw new DrawingRefusedException(string.Create(CultureInfo.InvariantCulture, $"{name} has a scene of {xml.Length:N0} bytes — {limits.SceneBytes:N0} are the most taken"));
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            // For both, nought would mean that there is no limit.
            MaxCharactersInDocument = limits.SceneBytes,
            MaxCharactersFromEntities = limits.SceneBytes,
        };
        using var steps = new StepStream(xml.ToArray(), name, limits, ct);
        using var reader = XmlReader.Create(steps, settings);
        var scene = new SceneReader(reader, steps, name, limits, ct);
        try
        {
            scene.Read();
        }
        catch (Exception ex) when (ex is XmlException or DecoderFallbackException or ArgumentException)
        {
            throw new DrawingRefusedException(scene.Begun || !NamesADocumentType(xml.Span)
                ? string.Create(CultureInfo.InvariantCulture, $"{name} has a scene that is not well-formed XML (line {(ex as XmlException)?.LineNumber ?? 0})")
                : $"{name} carries a document type; a drawing has none", ex);
        }
        return new ScenePlacer(scene, name, limits, ct).Place();
    }

    /// <summary>True when the text before the first element holds a document type, in any encoding of its letters one or two bytes wide.</summary>
    private static bool NamesADocumentType(ReadOnlySpan<byte> xml)
    {
        var letters = new byte[Math.Min(xml.Length, 1 << 16)];
        var n = 0;
        foreach (var b in xml[..letters.Length])
        {
            if (b != 0)
                letters[n++] = b;
        }
        return letters.AsSpan(0, n).IndexOf("<!DOCTYPE"u8) >= 0;
    }

    /// <summary>A UUID as it is kept: lower case and no braces. One that is no UUID keeps its letters, so what names it still finds it.</summary>
    internal static string Uuid(string? text, out string fault)
    {
        fault = "";
        if (Guid.TryParse(text, out var id))
        {
            if (id == Guid.Empty)
                fault = "its UUID is nil, so it could not be known again";
            return id.ToString("D");
        }
        fault = string.IsNullOrWhiteSpace(text) ? "it has no UUID, so it could not be known again" : $"its UUID is badly formed: '{DrawingWords.Shown(text)}'";
        return (text ?? "").Trim().ToLowerInvariant();
    }

    /// <summary>True for a UUID that is one, as <see cref="Uuid"/> keeps it: what else stands in its place is no name of anything.</summary>
    internal static bool Names(string uuid)
    {
        Uuid(uuid, out var fault);
        return fault.Length == 0;
    }

    /// <summary>A node of the scene as written: nothing is placed until all of it is read, since a symbol may be defined after what uses it
    /// and a matrix stand after the children it places.</summary>
    private sealed class Node(string kind, string name, string? uuid)
    {
        public string Kind => kind;
        public string Name => name;
        public string? Uuid => uuid;
        public string? Matrix { get; set; }

        /// <summary>The place is told from a geometry inside a GDTF file, which is not read.</summary>
        public bool HangsOnGdtf { get; set; }

        public List<Shape> Shapes { get; } = [];
        public List<Node> Children { get; } = [];
        public List<string> Sources { get; } = [];
    }

    /// <summary>A shape as written: the file that holds it, or the symbol it is an instance of.</summary>
    private sealed record Shape(string? File, string? Symbol, string? Matrix);

    private const string Layer = "Layer", Group = "GroupObject", Object = "SceneObject", Screen = "VideoScreen", Projector = "Projector";

    /// <summary>The nodes that are counted and not offered, though what lies in them may be.</summary>
    private static readonly HashSet<string> Counted = new(StringComparer.Ordinal) { "Fixture", "Truss", "Support", "FocusPoint" };

    /// <summary>The XML's bytes, handed over a piece at a time with the token asked, and no more of them for one step of the reader than are
    /// taken: it reads the whole of a tag, however many attributes it has, before it says anything of it.</summary>
    internal sealed class StepStream(byte[] xml, string drawing, DrawingLimits limits, CancellationToken ct) : MemoryStream(xml, false)
    {
        private const int Piece = 1 << 16;

        private long _step;

        public void Begin() => _step = 0;

        public override int Read(byte[] buffer, int offset, int count)
        {
            ct.ThrowIfCancellationRequested();
            var n = base.Read(buffer, offset, Math.Min(count, Piece));
            _step += n;
            return _step <= limits.StepBytes ? n : throw new DrawingRefusedException(string.Create(CultureInfo.InvariantCulture,
                $"{drawing} has a scene with more than {limits.StepBytes:N0} bytes in one tag or text, which is the most taken"));
        }
    }

    /// <summary>Reads the XML into nodes, counted and no deeper than the limits as it goes.</summary>
    private sealed class SceneReader(XmlReader xml, StepStream bytes, string drawing, DrawingLimits limits, CancellationToken ct)
    {
        private const int UnknownNames = 32;

        private int _elements;
        private long _steps;

        /// <summary>True once the first element is read: a document type can only stand before it.</summary>
        public bool Begun { get; private set; }

        public string Version { get; private set; } = "";
        public string Provider { get; private set; } = "";
        public List<Node> Layers { get; } = [];

        /// <summary>The symbols by their UUID; a second one of the same leaves the UUID meaning neither.</summary>
        public Dictionary<string, List<Shape>?> Symbols { get; } = new(StringComparer.Ordinal);

        public SortedDictionary<string, int> NotOffered { get; } = new(StringComparer.Ordinal);

        public void Read()
        {
            while (!Begun && Next())
            {
                if (xml.NodeType != XmlNodeType.Element)
                    continue;
                if (xml.LocalName != "GeneralSceneDescription")
                    throw new DrawingRefusedException($"{drawing} is not an MVR file: its scene begins with '{DrawingWords.Shown(xml.LocalName, 40)}'");
                Version = DrawingWords.Shown($"{xml.GetAttribute("verMajor")}.{xml.GetAttribute("verMinor")}", 20);
                Provider = DrawingWords.Shown(xml.GetAttribute("provider") ?? "");
                Children(name =>
                {
                    if (name == "UserData")
                        Children(_ => Provider = Provider.Length > 0 ? Provider : DrawingWords.Shown(xml.GetAttribute("provider") ?? ""));
                    else if (name == "Scene")
                        Children(ReadScenePart);
                });
            }
            // To the end, so what is not well formed after the scene is heard.
            while (Next())
                ct.ThrowIfCancellationRequested();
        }

        private void ReadScenePart(string name)
        {
            if (name == "Layers")
            {
                Children(child =>
                {
                    if (child == Layer)
                        Layers.Add(ReadNode(child));
                });
            }
            else if (name == "AUXData")
            {
                Children(child =>
                {
                    if (child != "Symdef")
                        return;
                    var uuid = Uuid(xml.GetAttribute("uuid"), out _);
                    var shapes = new List<Shape>();
                    Children(list =>
                    {
                        if (list is "ChildList" or "Geometries")
                            Children(shape => ReadShape(shape, shapes));
                    });
                    // One with no UUID is no symbol's: nothing can name it.
                    if (uuid.Length > 0)
                        Symbols[uuid] = Symbols.ContainsKey(uuid) ? null : shapes;
                });
            }
        }

        private Node ReadNode(string kind)
        {
            var node = new Node(kind, DrawingWords.Shown((xml.GetAttribute("name") ?? "").Trim()), Kept(xml.GetAttribute("uuid")));
            Children(name =>
            {
                switch (name)
                {
                    case "Matrix":
                        node.Matrix = Text();
                        break;
                    case "ChildPosition":
                        node.HangsOnGdtf |= !string.IsNullOrWhiteSpace(Text());
                        break;
                    case "Geometries":
                        Children(shape => ReadShape(shape, node.Shapes));
                        break;
                    case "ChildList":
                        Children(child =>
                        {
                            if (child is Group or Object or Screen or Projector || Counted.Contains(child))
                                node.Children.Add(ReadNode(child));
                            else
                                Count(DrawingWords.Shown(child, 40));
                        });
                        break;
                    case "Sources" or "Projections" when kind is Screen or Projector:
                        ReadSources(node.Sources);
                        break;
                    default:
                        break;
                }
            });
            if (Counted.Contains(kind))
                Count(kind);
            return node;
        }

        private void Count(string name)
        {
            if (!NotOffered.ContainsKey(name) && NotOffered.Count >= UnknownNames)
                name = "other nodes";
            NotOffered[name] = NotOffered.GetValueOrDefault(name) + 1;
        }

        private void ReadShape(string name, List<Shape> into)
        {
            if (name is not ("Geometry3D" or "Symbol"))
                return;
            var (file, symbol) = name == "Symbol" ? (null, Uuid(xml.GetAttribute("symdef"), out _)) : (Kept(xml.GetAttribute("fileName")) ?? "", (string?)null);
            string? matrix = null;
            Children(child => matrix = child == "Matrix" ? Text() : matrix);
            into.Add(new Shape(file, symbol, matrix));
        }

        /// <summary>The sources a screen or a projector names: each in a Source node with its type, or, as MVR's own example has it, bare.</summary>
        private void ReadSources(List<string> into)
        {
            const int Most = 8;
            void Add(string? type, string name)
            {
                name = DrawingWords.Shown(name.Trim());
                if (name.Length > 0 && into.Count < Most)
                    into.Add(string.IsNullOrWhiteSpace(type) ? $"'{name}'" : $"{DrawingWords.Shown(type.Trim(), 20)} '{name}'");
            }
            var bare = Children(name =>
            {
                if (name == "Source")
                {
                    var type = xml.GetAttribute("type");
                    Add(type, Text());
                }
                else if (name == "Projection")
                {
                    ReadSources(into);
                }
            });
            Add(null, bare);
        }

        /// <summary>The longest text a node's own value or attribute is kept at: past any matrix or name.</summary>
        private const int LongestText = 4096;

        private static string? Kept(string? text) => text is { Length: > LongestText } ? text[..LongestText] : text;

        private string Text() => Children(null);

        /// <summary>Reads the children of the element the reader stands on, each told to <paramref name="each"/> as the reader stands on it,
        /// who may read it and need not; answers the text that stands between them. The reader ends on the element's own end.</summary>
        private string Children(Action<string>? each)
        {
            if (xml.IsEmptyElement)
                return "";
            var depth = xml.Depth;
            var text = new StringBuilder();
            while (Next() && xml.Depth > depth)
            {
                if (xml.Depth != depth + 1)
                    continue;
                if (xml.NodeType == XmlNodeType.Element)
                    each?.Invoke(xml.LocalName);
                else if (xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA && text.Length < LongestText)
                    text.Append(Kept(xml.Value));
            }
            return text.ToString();
        }

        /// <summary>The next node of the XML, held to the limits.</summary>
        private bool Next()
        {
            if ((_steps++ & 0xFFF) == 0)
                ct.ThrowIfCancellationRequested();
            bytes.Begin();
            if (!xml.Read())
                return false;
            if (xml.NodeType != XmlNodeType.Element)
                return true;
            Begun = true;
            if (++_elements > limits.Elements)
                throw new DrawingRefusedException(string.Create(CultureInfo.InvariantCulture, $"{drawing} has a scene of more than {limits.Elements:N0} elements, which is the most taken"));
            if (xml.Depth >= limits.Levels)
                throw new DrawingRefusedException(string.Create(CultureInfo.InvariantCulture, $"{drawing} has a scene nested more than {limits.Levels} deep, which is the most taken"));
            return true;
        }
    }

    /// <summary>Places what was read: every matrix applied from the shape outward, and symbols opened where they are used.</summary>
    private sealed class ScenePlacer(SceneReader read, string drawing, DrawingLimits limits, CancellationToken ct)
    {
        private readonly List<DrawnLayer> _layers = [];
        private readonly List<DrawnPiece> _pieces = [];
        private readonly List<DrawnProjector> _projectors = [];
        private readonly Dictionary<string, int> _uses = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _bare = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _open = [];
        private int _screens;
        private int _objects;
        private int _placed;
        private int _listed;

        public MvrScene Place()
        {
            foreach (var node in read.Layers)
            {
                List();
                var uuid = Known(node, out var fault);
                _layers.Add(new DrawnLayer(_layers.Count + 1, uuid, node.Name) { Fault = fault });
                var at = DrawnMatrix.Read(node.Matrix, out var astray);
                Children(node, at, "", astray.Length == 0 ? "" : "its layer: " + astray);
            }
            string Once(string uuid, string fault) => fault.Length == 0 && _uses[uuid] > 1
                ? string.Create(CultureInfo.InvariantCulture, $"its UUID is on {_uses[uuid]:N0} nodes, so it could not be known again") : fault;
            return new MvrScene(read.Version, read.Provider, [.. _layers.Select(l => l with { Fault = Once(l.Uuid, l.Fault) })],
                [.. _pieces.Select(p => p with { Fault = Once(p.Uuid, p.Fault) })], [.. _projectors.Select(p => p with { Fault = Once(p.Uuid, p.Fault) })])
            {
                NotOffered = read.NotOffered,
                Bare = _bare,
                ScreensWithNoShape = _screens,
                ObjectsWithNoShape = _objects,
            };
        }

        /// <summary>One more of what a proposal lists.</summary>
        private void List()
        {
            if (++_listed > limits.Listed)
                throw new DrawingRefusedException(string.Create(CultureInfo.InvariantCulture,
                    $"{drawing} has more than {limits.Listed:N0} layers, screens, objects and projectors in all, which is the most taken"));
        }

        private string Known(Node node, out string fault)
        {
            var uuid = Uuid(node.Uuid, out fault);
            _uses[uuid] = _uses.GetValueOrDefault(uuid) + 1;
            return uuid;
        }

        private void Children(Node of, DrawnMatrix outer, string group, string astray)
        {
            foreach (var node in of.Children)
            {
                ct.ThrowIfCancellationRequested();
                var at = DrawnMatrix.Read(node.Matrix, out var own).In(outer);
                var lost = astray.Length > 0 ? astray : node.HangsOnGdtf ? "its place is told from a geometry in a GDTF file, which is not read" : own;
                Offer(node, at, group, lost);
                var inner = node.Kind == Group && node.Name.Length > 0 ? node.Name : group;
                Children(node, at, inner, lost.Length == 0 || astray.Length > 0 ? lost : "what it lies in: " + lost);
            }
        }

        /// <summary>How a node with nothing to take in stands in the drawing; "" for one that may have something.</summary>
        private static string BareAs(Node node) => node.Kind switch
        {
            Object when node.Shapes.Count == 0 => "with no shape",
            Screen when node.Shapes.Count == 0 => "as a screen with no shape",
            "Truss" => "as a truss",
            "Support" => "as a support",
            "Fixture" => "as a fixture",
            "FocusPoint" => "as a focus point",
            Projector => "as a projector",
            _ => "",
        };

        private void Offer(Node node, DrawnMatrix at, string group, string lost)
        {
            if (BareAs(node) is { Length: > 0 } how && Uuid(node.Uuid, out var none) is var known && none.Length == 0)
            {
                _bare.TryAdd(known, how);
                if (_bare.Count > limits.Bare)
                {
                    throw new DrawingRefusedException(string.Create(CultureInfo.InvariantCulture,
                        $"{drawing} has more than {limits.Bare:N0} trusses, supports, fixtures, projectors and other nodes with nothing to take in, which is the most taken"));
                }
            }
            if (node.Kind is not (Object or Screen or Projector))
                return;
            if (node.Kind == Projector || node.Shapes.Count > 0)
                List();
            var uuid = Known(node, out var unknown);
            var source = string.Join(", ", node.Sources);
            if (node.Kind == Projector)
            {
                // Asked so that a place past every number, which is none, reads as too far.
                if (lost.Length == 0 && !(DrawnMatrix.ToStage(at.O).Length <= limits.ReachM))
                    lost = string.Create(CultureInfo.InvariantCulture, $"it stands more than {limits.ReachM:N0} m from the drawing's zero");
                _projectors.Add(new DrawnProjector(uuid, node.Name, _layers.Count, lost.Length > 0 ? Vec3d.Zero : at.O) { Source = source, Fault = lost.Length > 0 ? lost : unknown });
                return;
            }
            if (node.Shapes.Count == 0)
            {
                _screens += node.Kind == Screen ? 1 : 0;
                _objects += node.Kind == Object ? 1 : 0;
                return;
            }
            var shapes = new List<PlacedShape>();
            var fault = unknown.Length > 0 ? unknown : lost.Length > 0 ? lost : Open(node.Shapes, at, shapes);
            _pieces.Add(new DrawnPiece(uuid, node.Name, _layers.Count, node.Kind == Screen, fault.Length == 0 ? shapes : [])
            {
                Group = group,
                Source = source,
                Fault = fault.Length > 0 || shapes.Count > 0 ? fault : "the symbols it is made of hold no shape",
            });
        }

        /// <summary>Places shapes into <paramref name="into"/>, opening the symbols among them; answers what is wrong with one, or "". Shapes
        /// and symbols are counted together over the drawing: symbols that hold one another can ask for any number, and need hold
        /// nothing to do it.</summary>
        private string Open(List<Shape> shapes, DrawnMatrix outer, List<PlacedShape> into)
        {
            foreach (var shape in shapes)
            {
                ct.ThrowIfCancellationRequested();
                if (++_placed > limits.Placed)
                    throw new DrawingRefusedException(string.Create(CultureInfo.InvariantCulture,
                        $"{drawing} places more than {limits.Placed:N0} shapes and symbols, counted each time one is used, which is the most taken"));
                var at = DrawnMatrix.Read(shape.Matrix, out var fault).In(outer);
                if (fault.Length > 0)
                    return "a shape of it: " + fault;
                if (shape.Symbol is not { } symbol)
                {
                    into.Add(new PlacedShape(shape.File!, at));
                    continue;
                }
                fault = OpenSymbol(symbol, at, into);
                if (fault.Length > 0)
                    return fault;
            }
            return "";
        }

        private string OpenSymbol(string symbol, DrawnMatrix at, List<PlacedShape> into)
        {
            if (symbol.Length == 0)
                return "it uses a symbol and does not say which";
            var shown = DrawingWords.Shown(symbol);
            if (_open.Contains(symbol))
                return $"it uses the symbol {shown}, which holds itself";
            if (_open.Count >= limits.SymbolLevels)
                return string.Create(CultureInfo.InvariantCulture, $"its symbols lie more than {limits.SymbolLevels} deep in each other");
            if (!read.Symbols.TryGetValue(symbol, out var held))
                return $"it uses the symbol {shown}, which the drawing does not define";
            if (held is null)
                return $"it uses the symbol {shown}, which the drawing defines twice";
            _open.Add(symbol);
            try
            {
                return Open(held, at, into);
            }
            finally
            {
                _open.RemoveAt(_open.Count - 1);
            }
        }
    }
}
