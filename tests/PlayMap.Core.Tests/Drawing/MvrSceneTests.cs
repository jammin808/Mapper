using System.Text;
using PlayMap.Core.Drawing;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>The scene of a drawing: nodes into pieces, with every matrix from the shape outward applied, and what is refused of the scene
/// and of one piece of it. The places expected are worked out by hand.</summary>
public sealed class MvrSceneTests
{
    private static MvrScene Read(string xml, DrawingLimits? limits = null) => MvrScene.Read(Encoding.UTF8.GetBytes(xml), "stage.mvr", limits);

    private static string Refused(string xml, DrawingLimits? limits = null) => Assert.Throws<DrawingRefusedException>(() => Read(xml, limits)).Message;

    private static string Shape(string file = "a.glb", string matrix = "") => $"""<Geometry3D fileName="{file}">{Matrix(matrix)}</Geometry3D>""";

    private static string Matrix(string matrix) => matrix.Length == 0 ? "" : $"<Matrix>{matrix}</Matrix>";

    private static string Object(int id, string shapes, string matrix = "", string name = "Wall", string kind = "SceneObject", string more = "") =>
        $"""<{kind} name="{name}" uuid="{DrawingBytes.Id(id)}">{Matrix(matrix)}<Geometries>{shapes}</Geometries>{more}</{kind}>""";

    private static DrawnPiece One(string children) => Assert.Single(Read(DrawingBytes.Layer(children)).Pieces);

    [Fact]
    public void AVectorworksSceneIsRead()
    {
        // Its ways: carriage returns, an empty node for what is not said, UUIDs in capitals, the provider in the user's data, and the
        // symbols after the layers.
        const string xml = """
            <?xml version="1.0" encoding="UTF-8" standalone="no" ?>
            <GeneralSceneDescription verMajor="1" verMinor="5">
              <UserData><Data provider="Vectorworks" ver="0.1"/><Data provider="VectorworksLitFiles" ver="0.1"/></UserData>
              <Scene>
                <Layers>
                  <Layer name="Theatre FloorPlan" uuid="83A405B6-8378-482D-9F72-AAD2EE51AABE">
                    <GDTFSpec></GDTFSpec>
                    <ChildList>
                      <SceneObject name="Geometry" uuid="B78EFBCE-B3C7-47A2-AD1B-8E399FF5A2BD">
                        <GDTFSpec></GDTFSpec><GDTFMode></GDTFMode>
                        <Geometries><Geometry3D fileName="b78efbce.glb"><GDTFSpec></GDTFSpec></Geometry3D></Geometries>
                        <Classing>2BD0B4C7-DDE3-4CAE-AA8D-9DDDF096F43E</Classing>
                      </SceneObject>
                      <Fixture name="Lamp" uuid="CC20FF5C-AB12-11ED-937A-48F17FC77B85"><Focus>0F1E</Focus></Fixture>
                      <FocusPoint name="F" uuid="CC20FF5C-AB12-11ED-937A-48F17FC77B86"><Geometries><Geometry3D fileName="focus.glb"/></Geometries></FocusPoint>
                    </ChildList>
                  </Layer>
                  <Layer name="Empty" uuid="83A405B6-8378-482D-9F72-AAD2EE51AABF"/>
                </Layers>
                <AUXData><Class name="None" uuid="2BD0B4C7-DDE3-4CAE-AA8D-9DDDF096F43E"/></AUXData>
              </Scene>
            </GeneralSceneDescription>
            """;
        var scene = Read(xml.Replace("\n", "\r\n", StringComparison.Ordinal));
        Assert.Equal(("1.5", "Vectorworks"), (scene.Version, scene.Provider));
        Assert.Equal([new DrawnLayer(1, "83a405b6-8378-482d-9f72-aad2ee51aabe", "Theatre FloorPlan"), new DrawnLayer(2, "83a405b6-8378-482d-9f72-aad2ee51aabf", "Empty")], scene.Layers);
        var piece = Assert.Single(scene.Pieces);
        Assert.Equal(("b78efbce-b3c7-47a2-ad1b-8e399ff5a2bd", "Geometry", 1, false, "", ""), (piece.Uuid, piece.Name, piece.Layer, piece.IsScreen, piece.Group, piece.Fault));
        Assert.Equal([new PlacedShape("b78efbce.glb", DrawnMatrix.Identity)], piece.Shapes);
        Assert.Equal(new Dictionary<string, int> { ["Fixture"] = 1, ["FocusPoint"] = 1 }, scene.NotOffered);
    }

    [Fact]
    public void ACaptureSceneIsRead()
    {
        // Its ways: the symbols before the layers, lower-case UUIDs, no provider, nameless layers and objects, numbers with exponents.
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <!--Created by Capture 2023.1.6-->
            <GeneralSceneDescription verMajor="1" verMinor="4"><Scene>
              <AUXData><Symdef uuid="12fcdd5e-4194-56a0-96de-1c3c4edf1cd3" name="DT34 45&apos; section"><ChildList><Geometry3D fileName="0x48078803.3ds" /></ChildList></Symdef></AUXData>
              <Layers><Layer uuid="8becc9e4-ade0-5000-8000-000000000001"><ChildList>
                <GroupObject uuid="8becc9e4-ade0-5000-8000-000000000002" name="Seats"><Matrix>{1,0,0}{0,1,0}{0,0,1}{-1.5e+3,0,2.5E1}</Matrix><ChildList>
                  <SceneObject uuid="8becc9e4-ade0-5000-8000-000000000003"><Geometries><Geometry3D fileName="0x1.3ds"/><Geometry3D fileName="0x2.3ds"/></Geometries></SceneObject>
                </ChildList></GroupObject>
                <Truss uuid="8becc9e4-ade0-5000-8000-000000000004"><Geometries><Symbol uuid="8becc9e4-ade0-5000-8000-000000000005" symdef="12fcdd5e-4194-56a0-96de-1c3c4edf1cd3"/></Geometries></Truss>
              </ChildList></Layer></Layers>
            </Scene></GeneralSceneDescription>
            """;
        var scene = Read(xml);
        Assert.Equal(("1.4", "", ""), (scene.Version, scene.Provider, Assert.Single(scene.Layers).Name));
        var piece = Assert.Single(scene.Pieces);
        Assert.Equal(("", "Seats", ""), (piece.Name, piece.Group, piece.Fault));
        Assert.Equal(["0x1.3ds", "0x2.3ds"], piece.Shapes.Select(s => s.File));
        Assert.All(piece.Shapes, s => Assert.Equal(new Vec3d(-1500, 0, 25), s.ToDrawing.O));
        Assert.Equal(new Dictionary<string, int> { ["Truss"] = 1 }, scene.NotOffered);
    }

    [Fact]
    public void EveryMatrixAppliesFromTheShapeOutward()
    {
        // The shape's point (1, 2, 3): the shape stretches x by two (2, 2, 3); the symbol's use moves by (10, 0, 0): (12, 2, 3); the
        // object turns a quarter about z, x to y: (−2, 12, 3); the group mirrors x and moves by (0, 100, 0): (2, 112, 3); the layer lifts by
        // 1 000: (2, 112, 1003).
        const string aux = """<AUXData><Symdef uuid="A0000000-0000-4000-8000-000000000001"><ChildList><Geometry3D fileName="a.glb"><Matrix>{2,0,0}{0,1,0}{0,0,1}{0,0,0}</Matrix></Geometry3D></ChildList></Symdef></AUXData>""";
        var scene = Read(DrawingBytes.Scene($"""
            <Layers><Layer name="Up" uuid="{DrawingBytes.Id(90)}"><ChildList>
              <GroupObject name="G" uuid="{DrawingBytes.Id(91)}"><ChildList>
                {Object(1, """<Symbol symdef="a0000000-0000-4000-8000-000000000001"><Matrix> {1,0,0} {0,1,0} {0,0,1} {10, 0, 0} </Matrix></Symbol>""", "{0,1,0}{-1,0,0}{0,0,1}{0,0,0}")}
              </ChildList><Matrix>{"{-1,0,0}{0,1,0}{0,0,1}{0,100,0}"}</Matrix></GroupObject>
            </ChildList><Matrix>{"{1,0,0}{0,1,0}{0,0,1}{0,0,1000}"}</Matrix></Layer></Layers>{aux}
            """));
        var shape = Assert.Single(Assert.Single(scene.Pieces).Shapes);
        Assert.Equal(new Vec3d(2, 112, 1003), shape.ToDrawing.Apply(new Vec3d(1, 2, 3)));
        Assert.True(shape.ToDrawing.Mirrors);
    }

    [Fact]
    public void ScreensAndProjectorsAreToldFromOtherObjects()
    {
        var scene = Read(DrawingBytes.Layer(
            Object(1, Shape(), kind: "VideoScreen", name: "LED", more: """<Sources><Source linkedGeometry="D" type="NDI">CAM 1</Source><Source type="File">C:\film.mov</Source></Sources>""")
            + Object(2, "", kind: "VideoScreen", more: "<Sources>movie.mov</Sources>")
            + Object(3, "") + Object(4, "") + $"""<SceneObject uuid="{DrawingBytes.Id(5)}"/>"""
            + Object(6, Shape(), "{1,0,0}{0,1,0}{0,0,1}{7200,-12400,3100}", "PJ 1", "Projector", "<Projections><Projection>movie.mov<ScaleHandeling>UpScale</ScaleHandeling></Projection></Projections>")
            + "<Speaker><ChildList>" + Object(7, Shape()) + "</ChildList></Speaker><Speaker/>"));
        var screen = Assert.Single(scene.Pieces);
        Assert.Equal((true, "LED", @"NDI 'CAM 1', File 'C:\film.mov'"), (screen.IsScreen, screen.Name, screen.Source));
        Assert.Equal((1, 3), (scene.ScreensWithNoShape, scene.ObjectsWithNoShape));
        var projector = Assert.Single(scene.Projectors);
        Assert.Equal(("PJ 1", new Vec3d(7200, -12400, 3100), "'movie.mov'", ""), (projector.Name, projector.Place, projector.Source, projector.Fault));
        Assert.Equal(new Vec3d(7.2, 3.1, 12.4), DrawnMatrix.ToStage(projector.Place));
        // What lies in a node not known is not read.
        Assert.Equal(new Dictionary<string, int> { ["Speaker"] = 2 }, scene.NotOffered);
    }

    [Fact]
    public void WhatHangsFromAnObjectIsPlacedByIt()
    {
        var scene = Read(DrawingBytes.Layer(
            Object(1, "", "{1,0,0}{0,1,0}{0,0,1}{0,0,6000}", kind: "Truss", more: "<ChildList>" + Object(2, Shape(), "{1,0,0}{0,1,0}{0,0,1}{0,0,-500}") + "</ChildList>")
            + Object(3, "", kind: "Truss", more: "<ChildPosition>Beam.Hook</ChildPosition><ChildList>" + Object(4, Shape()) + "</ChildList>")));
        Assert.Equal(5500, Assert.Single(scene.Pieces[0].Shapes).ToDrawing.O.Z);
        Assert.Equal("what it lies in: its place is told from a geometry in a GDTF file, which is not read", scene.Pieces[1].Fault);
        Assert.Equal(2, scene.NotOffered["Truss"]);
    }

    [Theory]
    [InlineData("", "it has no UUID, so it could not be known again")]
    [InlineData("""uuid="00000000-0000-0000-0000-000000000000" """, "its UUID is nil, so it could not be known again")]
    [InlineData("""uuid="wall-1" """, "its UUID is badly formed: 'wall-1'")]
    [InlineData("""uuid="{22222222-0000-4000-8000-000000000001}" """, "its UUID is on 2 nodes, so it could not be known again")]
    public void APieceThatCouldNotBeKnownAgainIsNotOffered(string uuid, string fault)
    {
        var scene = Read(DrawingBytes.Layer($"<SceneObject {uuid}><Geometries>{Shape()}</Geometries></SceneObject>" + Object(1, Shape()) + Object(2, Shape())));
        Assert.Equal(fault, scene.Pieces[0].Fault);
        Assert.Equal(fault.Contains("2 nodes", StringComparison.Ordinal) ? fault : "", scene.Pieces[1].Fault);
        Assert.Equal("", scene.Pieces[2].Fault);
    }

    [Theory]
    [InlineData("{1,0,0}{0,1,0}{0,0,1}", "its matrix is not twelve finite numbers")]
    [InlineData("{1,0,0}{0,1,0}{0,0,1}{0,0,0}{0,0,0}", "its matrix is not twelve finite numbers")]
    [InlineData("{1,0,0}{0,1,0}{0,0,1}{0,0,NaN}", "its matrix is not twelve finite numbers")]
    [InlineData("{1,0,0}{0,1,0}{0,0,1}{0,0,1e999}", "its matrix is not twelve finite numbers")]
    [InlineData("{1,0}{0,0,1}{0,0,0,1}{0,0,0}", "its matrix is not twelve finite numbers")]
    [InlineData("1,0,0,0,1,0,0,0,1,0,0,0", "its matrix is not twelve finite numbers")]
    [InlineData("{1,0,0}{0,1,0}{1,1,0}{0,0,0}", "its matrix is flat")]
    [InlineData("{1,0,0}{0,1,0}{0,0,0}{0,0,0}", "its matrix is flat")]
    public void AMatrixThatPlacesNothingIsThatPiecesFault(string matrix, string fault)
    {
        var scene = Read(DrawingBytes.Layer(Object(1, Shape(), matrix) + Object(2, Shape(matrix: matrix)) + Object(3, Shape())
            + $"""<GroupObject uuid="{DrawingBytes.Id(4)}"><Matrix>{matrix}</Matrix><ChildList>{Object(5, Shape())}</ChildList></GroupObject>"""
            + Object(6, "", matrix, kind: "Projector")));
        Assert.Equal([fault, "a shape of it: " + fault, "", "what it lies in: " + fault], scene.Pieces.Select(p => p.Fault));
        Assert.All(scene.Pieces.Where(p => p.Fault.Length > 0), p => Assert.Empty(p.Shapes));
        Assert.Equal(fault, Assert.Single(scene.Projectors).Fault);
    }

    [Theory]
    [InlineData("{0.001,0,0}{0,0.001,0}{0,0,0.001}{0,0,0}")]
    [InlineData("")]
    public void ASmallOrAnEmptyMatrixIsNoFault(string matrix) =>
        Assert.Equal("", One(Object(1, Shape(), " ").Replace("<Matrix> </Matrix>", $"<Matrix>{matrix}</Matrix>", StringComparison.Ordinal)).Fault);

    [Fact]
    public void AProjectorPastTheReachHasNoPlace()
    {
        var far = Read(DrawingBytes.Layer(Object(1, "", "{1,0,0}{0,1,0}{0,0,1}{3e6,0,0}", kind: "Projector") + Object(2, "", "{1,0,0}{0,1,0}{0,0,1}{1e300,1e300,0}", kind: "Projector")));
        Assert.All(far.Projectors, p => Assert.Equal(("it stands more than 2,000 m from the drawing's zero", Vec3d.Zero), (p.Fault, p.Place)));
    }

    /// <summary>Symbols each holding the next so many times, the last holding what is given, and one object that uses the first.</summary>
    private static string Nested(int deep, int times, string last)
    {
        var symbols = string.Concat(Enumerable.Range(0, deep).Select(i =>
            $"""<Symdef uuid="{DrawingBytes.Id(1000 + i)}"><ChildList>{(i == deep - 1 ? last : string.Concat(Enumerable.Repeat($"""<Symbol symdef="{DrawingBytes.Id(1001 + i)}"/>""", times)))}</ChildList></Symdef>"""));
        var layer = DrawingBytes.Layer(Object(1, $"""<Symbol symdef="{DrawingBytes.Id(1000)}"/>""") + Object(2, Shape()));
        return layer.Replace("</Scene>", $"<AUXData>{symbols}</AUXData></Scene>", StringComparison.Ordinal);
    }

    [Fact]
    public void SymbolsAreOpenedSixteenDeepAndNoDeeper()
    {
        Assert.Equal([1, 1], Read(Nested(16, 1, Shape())).Pieces.Select(p => p.Shapes.Count));
        var deeper = Read(Nested(17, 1, Shape())).Pieces;
        Assert.Equal(["its symbols lie more than 16 deep in each other", ""], deeper.Select(p => p.Fault));
        Assert.Equal("the symbols it is made of hold no shape", Read(Nested(3, 1, "")).Pieces[0].Fault);
    }

    [Fact]
    public void SymbolsThatHoldNothingAreCountedToo()
    {
        // Sixteen deep and ten wide with nothing at the end: ten to the fifteenth to open, and not one shape among them.
        using var late = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var e = Assert.Throws<DrawingRefusedException>(() => MvrScene.Read(Encoding.UTF8.GetBytes(Nested(16, 10, "")), "stage.mvr", ct: late.Token));
        Assert.Equal("stage.mvr places more than 50,000 shapes and symbols, counted each time one is used, which is the most taken", e.Message);
        var all = new DrawingLimits { Placed = 212 };
        Assert.Equal(100, Read(Nested(3, 10, Shape()), all).Pieces[0].Shapes.Count);
        Assert.Contains("more than 211 shapes", Refused(Nested(3, 10, Shape()), all with { Placed = 211 }), StringComparison.Ordinal);
    }

    [Fact]
    public void ASymbolThatIsNotToldIsThatPiecesFault()
    {
        static string Uses(int symbol, int id) => Object(id, $"""<Symbol symdef="{DrawingBytes.Id(symbol)}"/>""");
        static string Symbol(int id, int holds) => $"""<Symdef uuid="{DrawingBytes.Id(id)}"><ChildList><Symbol symdef="{DrawingBytes.Id(holds)}"/></ChildList></Symdef>""";
        var xml = DrawingBytes.Layer(Uses(20, 1) + Uses(30, 2) + Uses(40, 3) + Object(4, Shape()))
            .Replace("</Scene>", $"<AUXData>{Symbol(20, 21)}{Symbol(21, 20)}{Symbol(30, 1)}{Symbol(30, 1)}</AUXData></Scene>", StringComparison.Ordinal);
        Assert.Equal([$"it uses the symbol {DrawingBytes.Id(20)}, which holds itself", $"it uses the symbol {DrawingBytes.Id(30)}, which the drawing defines twice",
            $"it uses the symbol {DrawingBytes.Id(40)}, which the drawing does not define", ""], Read(xml).Pieces.Select(p => p.Fault));
    }

    [Fact]
    public void ADocumentTypeIsRefused()
    {
        const string words = "stage.mvr carries a document type; a drawing has none";
        var entity = """<!DOCTYPE x [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;"><!ENTITY f SYSTEM "file:///etc/passwd">]>""";
        var scene = DrawingBytes.Layer("&b;&f;").Replace("?>", "?>" + entity, StringComparison.Ordinal);
        Assert.Equal(words, Refused(scene));
        Assert.Equal(words, Assert.Throws<DrawingRefusedException>(() => MvrScene.Read(new UnicodeEncoding(false, true).GetPreamble()
            .Concat(Encoding.Unicode.GetBytes(scene.Replace("UTF-8", "UTF-16", StringComparison.Ordinal))).ToArray(), "stage.mvr")).Message);
        // An entity nothing defines, and a type in a comment, are not one.
        Assert.StartsWith("stage.mvr has a scene that is not well-formed XML (line 1)", Refused(DrawingBytes.Layer("&b;")), StringComparison.Ordinal);
        Assert.Empty(Read(DrawingBytes.Layer("").Replace("?>", "?><!-- <!DOCTYPE x> -->", StringComparison.Ordinal)).Pieces);
    }

    [Fact]
    public void WhatIsNoSceneIsRefused()
    {
        Assert.Equal("stage.mvr is not an MVR file: its scene begins with 'GDTF'", Refused("<GDTF/>"));
        Assert.StartsWith("stage.mvr has a scene that is not well-formed XML", Refused(""), StringComparison.Ordinal);
        Assert.StartsWith("stage.mvr has a scene that is not well-formed XML", Refused(DrawingBytes.Layer("") + "<more/>"), StringComparison.Ordinal);
        Assert.StartsWith("stage.mvr has a scene that is not well-formed XML", Refused(DrawingBytes.Layer("")[..^10]), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSceneIsHeldToItsBounds()
    {
        static string Deep(int n) => $"<Scene>{string.Concat(Enumerable.Repeat("<a>", n))}{string.Concat(Enumerable.Repeat("</a>", n))}</Scene>";
        static string Whole(string body) => $"<GeneralSceneDescription>{body}</GeneralSceneDescription>";
        Assert.Empty(Read(Whole(Deep(62))).Pieces);
        Assert.Equal("stage.mvr has a scene nested more than 64 deep, which is the most taken", Refused(Whole(Deep(63))));
        var five = Whole("<a/><a/><a/><a/>");
        Assert.Empty(Read(five, new DrawingLimits { Elements = 5 }).Pieces);
        Assert.Equal("stage.mvr has a scene of more than 4 elements, which is the most taken", Refused(five, new DrawingLimits { Elements = 4 }));
        Assert.Equal("stage.mvr has a scene of 67 bytes — 66 are the most taken", Refused(five, new DrawingLimits { SceneBytes = 66 }));
        // However many kinds of node a scene has, a few are named and the rest counted together.
        var kinds = Read(DrawingBytes.Layer(string.Concat(Enumerable.Range(0, 1000).Select(i => $"<n{i}/>")) + $"<{new string('k', 50)}/>")).NotOffered;
        Assert.Equal((33, 1001), (kinds.Count, kinds.Values.Sum()));
    }

    /// <summary>What a drawing has and gives nothing of is kept by its identifier for as long as the proposal is held.</summary>
    [Fact]
    public void WhatIsKeptOfThatGivesNothingToTakeInIsBounded()
    {
        static string Trusses(int n) => DrawingBytes.Scene($"<Layers><Layer name=\"Set\" uuid=\"{StageDrawing.LayerId(1)}\"><ChildList>"
            + string.Concat(Enumerable.Range(1, n).Select(i => $"<Truss uuid=\"{DrawingBytes.Id(i)}\"/>")) + "</ChildList></Layer></Layers>");
        Assert.Equal(100_000, Read(Trusses(100_000)).Bare.Count);
        Assert.Equal("stage.mvr has more than 100,000 trusses, supports, fixtures, projectors and other nodes with nothing to take in, which is the most taken", Refused(Trusses(100_001)));
    }

    [Fact]
    public void OneTagHoldsNoMoreThanIsTakenInAStep()
    {
        // A tag's attributes are read all at once, so they are held as they are and not by the elements.
        static string Whole(string body) => $"<GeneralSceneDescription>{body}</GeneralSceneDescription>";
        var limits = new DrawingLimits { StepBytes = 200_000 };
        var tag = $"<a {string.Join(' ', Enumerable.Range(0, 30_000).Select(i => $"a{i}=\"\""))}/>";
        const string words = "stage.mvr has a scene with more than 200,000 bytes in one tag or text, which is the most taken";
        Assert.Equal(words, Refused(Whole(tag), limits));
        Assert.Equal(words, Assert.Throws<DrawingRefusedException>(() => MvrScene.Read(Encoding.Unicode.GetBytes(Whole(tag[..150_000] + "/>")), "stage.mvr", limits)).Message);
        // Each is held alone, and a long text is a step as a tag is.
        Assert.Empty(Read(Whole(string.Concat(Enumerable.Repeat($"<b c=\"{new string('x', 90_000)}\">{new string('y', 90_000)}</b>", 8))), limits).Pieces);
    }

    [Fact]
    public void ASymbolThatDoesNotSayWhichIsNoneOfThem()
    {
        // The one symbol the drawing defines has no UUID either.
        var lost = $"<AUXData><Symdef name=\"lost\"><ChildList>{Shape()}</ChildList></Symdef></AUXData></Scene>";
        var pieces = Read(DrawingBytes.Layer(Object(1, "<Symbol uuid=\"x\"/>") + Object(2, "<Symbol symdef=\" \"/>") + Object(3, Shape()))
            .Replace("</Scene>", lost, StringComparison.Ordinal)).Pieces;
        Assert.Equal(["it uses a symbol and does not say which", "it uses a symbol and does not say which", ""], pieces.Select(p => p.Fault));
        Assert.Equal([0, 0, 1], pieces.Select(p => p.Shapes.Count));
    }

    [Fact]
    public void ACancelIsHeardInsideATag()
    {
        // A few tags of millions of attributes are a few steps, and seconds long: the bytes they are read from ask the token.
        using var stop = new CancellationTokenSource();
        using var bytes = new MvrScene.StepStream(new byte[300_000], "stage.mvr", new DrawingLimits(), stop.Token);
        var into = new byte[300_000];
        Assert.InRange(bytes.Read(into, 0, into.Length), 1, 1 << 16);
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => bytes.Read(into, 0, into.Length));
    }

    [Fact]
    public void ACancelStopsTheReading()
    {
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => MvrScene.Read(Encoding.UTF8.GetBytes(DrawingBytes.Layer("")), "stage.mvr", ct: stopped.Token));
    }
}
