using System.Globalization;
using System.Text;
using PlayMap.Core.Drawing;
using PlayMap.Core.Geometry;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>A drawing's shapes on the stage: every corner a number worked out by hand, with nothing of the product's own arithmetic in
/// it, and the picture the right way round.</summary>
public sealed class DrawingShapesTests
{
    /// <summary>An L-shaped stage, 6 m by 5 m with arms of 2 m and 2.5 m, 1 m high: no two of its sides alike.</summary>
    private const string Names = "ABCDEF";

    /// <summary>Its corners as a 3DS has them, in the drawing's millimetres, the floor's and then the top's.</summary>
    private static readonly float[] StageTds =
    [
        0, 0, 0, 6000, 0, 0, 6000, 2000, 0, 2500, 2000, 0, 2500, 5000, 0, 0, 5000, 0,
        0, 0, 1000, 6000, 0, 1000, 6000, 2000, 1000, 2500, 2000, 1000, 2500, 5000, 1000, 0, 5000, 1000,
    ];

    /// <summary>The same as a glb has them: metres, Y up, the drawing's y away from the front.</summary>
    private static readonly float[] StageGlb =
    [
        0, 0, 0, 6, 0, 0, 6, 0, -2, 2.5f, 0, -2, 2.5f, 0, -5, 0, 0, -5,
        0, 1, 0, 6, 1, 0, 6, 1, -2, 2.5f, 1, -2, 2.5f, 1, -5, 0, 1, -5,
    ];

    /// <summary>Its faces, each wound as seen from outside: the top, the floor, and the six sides.</summary>
    private static readonly int[] StageCorners =
    [
        6, 7, 8, 6, 8, 9, 6, 9, 10, 6, 10, 11,
        0, 2, 1, 0, 3, 2, 0, 4, 3, 0, 5, 4,
        .. Enumerable.Range(0, 6).SelectMany(i => (int[])[i, (i + 1) % 6, (i + 1) % 6 + 6, i, (i + 1) % 6 + 6, i + 6]),
    ];

    // The shape lies in a symbol, which lies turned in another, which an object stretches and mirrors, in a group turned back, in a layer
    // 800 mm up. By hand, from the shape outward, for its point (x, y, z):
    //   the shape's place:        (x+100, y+200, z)
    //   the inner symbol, turned: (−(y+200), x+100, z)
    //   the outer symbol:         z + 50
    //   the object:               (0.5(y+200)+1000, 2(x+100)−3000, 1.5(z+50)) = (0.5y+1100, 2x−2800, 1.5z+75)
    //   the group, turned:        (2x−2800+10000, −(0.5y+1100), 1.5z+75)
    //   the layer:                1.5z+875
    // and the stage's point is (X, Z, −Y) in metres: (2x+7200, 1.5z+875, 0.5y+1100) / 1000.
    private static readonly Vec3d[] OnStage =
    [
        new(7.2, 0.875, 1.1), new(19.2, 0.875, 1.1), new(19.2, 0.875, 2.1), new(12.2, 0.875, 2.1), new(12.2, 0.875, 3.6), new(7.2, 0.875, 3.6),
        new(7.2, 2.375, 1.1), new(19.2, 2.375, 1.1), new(19.2, 2.375, 2.1), new(12.2, 2.375, 2.1), new(12.2, 2.375, 3.6), new(7.2, 2.375, 3.6),
    ];

    private static string StageScene(string file) => DrawingBytes.Scene($$"""
        <Layers><Layer name="Up" uuid="{{DrawingBytes.Id(1)}}"><Matrix>{1,0,0}{0,1,0}{0,0,1}{0,0,800}</Matrix><ChildList>
          <GroupObject uuid="{{DrawingBytes.Id(2)}}"><Matrix>{0,-1,0}{1,0,0}{0,0,1}{10000,0,0}</Matrix><ChildList>
            <SceneObject uuid="{{DrawingBytes.Id(3)}}"><Matrix>{-0.5,0,0}{0,2,0}{0,0,1.5}{1000,-3000,0}</Matrix><Geometries>
              <Symbol symdef="{{DrawingBytes.Id(4)}}"><Matrix>{1,0,0}{0,1,0}{0,0,1}{0,0,50}</Matrix></Symbol></Geometries></SceneObject>
          </ChildList></GroupObject>
        </ChildList></Layer></Layers>
        <AUXData>
          <Symdef uuid="{{DrawingBytes.Id(4)}}"><ChildList><Symbol symdef="{{DrawingBytes.Id(5)}}"><Matrix>{0,1,0}{-1,0,0}{0,0,1}{0,0,0}</Matrix></Symbol></ChildList></Symdef>
          <Symdef uuid="{{DrawingBytes.Id(5)}}"><ChildList><Geometry3D fileName="{{file}}"><Matrix>{1,0,0}{0,1,0}{0,0,1}{100,200,0}</Matrix></Geometry3D></ChildList></Symdef>
        </AUXData>
        """);

    private static MvrArchive Archive(string scene, params ZipBytes[] files) =>
        MvrArchive.Open(new MemoryStream(DrawingBytes.Zip([new ZipBytes(DrawingBytes.SceneName, scene), .. files])), "stage.mvr");

    [Theory]
    [InlineData("stage.glb")]
    [InlineData("stage.3ds")]
    public void EveryCornerOfADrawnStageStandsWhereItWasWorkedOutByHand(string file)
    {
        var bytes = file.EndsWith("glb", StringComparison.Ordinal) ? ShapeBytes.Glb(StageGlb, StageCorners) : ShapeBytes.Tds(StageTds, StageCorners);
        using var archive = Archive(StageScene(file), new ZipBytes(file, bytes));
        var piece = Assert.Single(MvrScene.Read(archive.ReadScene(), "stage.mvr").Pieces);
        Assert.Equal("", piece.Fault);
        var shapes = new DrawingShapes(archive);

        // In double, within a hundredth of a millimetre; every corner that is wrong is named.
        var placed = Assert.Single(piece.Shapes);
        var shape = shapes.Read(placed.File, CancellationToken.None);
        var exact = Enumerable.Range(0, 12).Select(i => DrawingShapes.OnStage(shape.Axes.In(placed.ToDrawing), shape.Mesh.Position(At(shape.Mesh, file, i)))).ToArray();
        Assert.Equal("", Wrong(exact, 0.00001));

        // As stored, put in its place, within a tenth.
        var built = shapes.Build(piece.Shapes, UvFit.Stretch);
        var stored = Enumerable.Range(0, 12).Select(i => built.Mesh.Position(At(shape.Mesh, file, i)) + built.Facts.Pivot).ToArray();
        Assert.Equal("", Wrong(stored, 0.0001));

        // Outward: the top's faces look up and the floor's down, and the whole holds its volume, 19.5 m² by 1 m, stretched by 2, 0.5 and 1.5.
        var volume = 0.0;
        for (var t = 0; t < built.Mesh.TriangleCount; t++)
        {
            var (a, b, c) = built.Mesh.Triangle(t);
            var (pa, pb, pc) = (built.Mesh.Position(a), built.Mesh.Position(b), built.Mesh.Position(c));
            if (t < 8)
                Assert.True(Vec3d.Cross(pb - pa, pc - pa).Y > 0 == t < 4, $"{(t < 4 ? "the top" : "the floor")} is wound inward at {Label(StageCorners[t * 3])}");
            volume += Vec3d.Dot(pa, Vec3d.Cross(pb, pc)) / 6;
        }
        Assert.Equal(29.25, volume, 3);

        // Its facts: 12 m by 1.5 m by 2.5 m about the middle of its box; two plans of 19.5 m² and a rim of 29 m by 1.5 m, by hand.
        var facts = built.Facts;
        Assert.Equal((20, true, true), (facts.Triangles, Vec3d.Distance(facts.Size, new Vec3d(12, 1.5, 2.5)) < 1e-5, Vec3d.Distance(facts.Pivot, new Vec3d(13.2, 1.625, 2.35)) < 1e-5));
        Assert.Equal(39 + 43.5, facts.AreaM2, 3);
        Assert.Equal(facts, shapes.Measure(piece.Shapes));
    }

    /// <summary>Where a corner lies in the mesh as read: a glb keeps the file's order, and a 3DS takes its vertices as its faces use
    /// them.</summary>
    private static int At(MeshData mesh, string file, int corner) => file.EndsWith("glb", StringComparison.Ordinal) ? corner
        : Enumerable.Range(0, mesh.VertexCount).Single(v => mesh.Position(v) == new Vec3d(StageTds[corner * 3], StageTds[corner * 3 + 1], StageTds[corner * 3 + 2]));

    private static string Label(int corner) => $"{Names[corner % 6]} {(corner < 6 ? "floor" : "top")}";

    private static string Wrong(Vec3d[] corners, double within) => string.Join("; ", corners.Select((p, i) => (Off: Vec3d.Distance(p, OnStage[i]), At: i, P: p))
        .Where(c => !(c.Off <= within)).Select(c => $"{Label(c.At)} is at {c.P}, not {OnStage[c.At]}"));

    /// <summary>A box from the drawing's zero, its corners the eight ends of these sides, wound outward or inward.</summary>
    private static ZipBytes Box(float x, float y, float z, bool outward = true, string name = "box.3ds")
    {
        float[] at = [0, 0, 0, x, 0, 0, x, y, 0, 0, y, 0, 0, 0, z, x, 0, z, x, y, z, 0, y, z];
        int[] faces = [4, 5, 6, 4, 6, 7, 0, 2, 1, 0, 3, 2, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7];
        return new ZipBytes(name, ShapeBytes.Tds(at, outward ? faces : [.. faces.Chunk(3).SelectMany(t => (int[])[t[0], t[2], t[1]])]));
    }

    private static DrawnMesh Built(ZipBytes file, string matrix, UvFit fit = UvFit.Stretch)
    {
        using var archive = Archive(DrawingBytes.Layer(""), file);
        var at = DrawnMatrix.Read(matrix, out var fault);
        Assert.Equal("", fault);
        return new DrawingShapes(archive).Build([new PlacedShape(file.Name, at)], fit);
    }

    /// <summary>The picture's four corners as someone sees them who stands at the stage's front and looks at it: the UV at the end of the
    /// piece that is furthest left or right and up or down.</summary>
    private static string Seen(DrawnMesh piece, Vec3d right, Vec3d up)
    {
        string Corner(string name, double r, double u)
        {
            var v = Enumerable.Range(0, piece.Mesh.VertexCount).MaxBy(i => Vec3d.Dot(piece.Mesh.Position(i), right) * r + Vec3d.Dot(piece.Mesh.Position(i), up) * u);
            var uv = piece.Mesh.Uv(v);
            return string.Create(CultureInfo.InvariantCulture, $"{name} {uv.X:0.##},{uv.Y:0.##}");
        }
        return string.Join(" | ", Corner("top left", -1, 1), Corner("top right", 1, 1), Corner("bottom right", 1, -1), Corner("bottom left", -1, -1));
    }

    private const string RightWayRound = "top left 0,0 | top right 1,0 | bottom right 1,1 | bottom left 0,1";
    private const string Still = "{1,0,0}{0,1,0}{0,0,1}{0,0,0}";

    /// <summary>A quarter turn about x: what was up looks away from the front, and the far edge comes down to the bottom.</summary>
    private const string StoodUp = "{1,0,0}{0,0,-1}{0,1,0}{0,0,0}";

    [Theory]
    [InlineData(4000, 100, 2000, true, Still)]
    [InlineData(4000, 100, 2000, false, Still)]
    [InlineData(4000, -100, 2000, true, Still)]
    [InlineData(4000, 100, 2000, true, "{-1,0,0}{0,-1,0}{0,0,1}{0,0,0}")]
    [InlineData(4000, 100, 2000, true, "{-1,0,0}{0,1,0}{0,0,1}{0,0,0}")]
    [InlineData(4000, 100, 2000, true, "{0.8,0.6,0}{-0.6,0.8,0}{0,0,1}{0,0,0}")]
    [InlineData(4000, 100, 2000, true, "{0.8,-0.6,0}{0.6,0.8,0}{0,0,1}{0,0,0}")]
    [InlineData(4000, 2000, 100, true, StoodUp)]
    [InlineData(4000, 2000, 100, false, StoodUp)]
    [InlineData(4000, 2000, 100, true, "{1,0,0}{0,0,1}{0,-1,0}{0,0,0}")]
    public void APictureOnABoxReadsTheRightWayRoundFromTheFront(float x, float y, float z, bool outward, string matrix)
    {
        var screen = Built(Box(x, y, z, outward), matrix);
        Assert.Equal(RightWayRound, Seen(screen, Vec3d.UnitX, Vec3d.UnitY));
        Assert.Equal(["it is closed, and no side of it is said to be its front: taken toward the drawing's −Y"], screen.Words);
    }

    [Fact]
    public void ABoxThatLiesFlatOrStandsEdgeOnHasItsFrontByRuleToo()
    {
        // Seen from above, with the stage's front at the bottom.
        var floor = Built(Box(4000, 2000, 100), Still);
        Assert.Equal(RightWayRound, Seen(floor, Vec3d.UnitX, -Vec3d.UnitZ));
        Assert.EndsWith("taken upward, as it lies flat", Assert.Single(floor.Words), StringComparison.Ordinal);
        // Seen from +X, where the stage's back is to the right.
        var side = Built(Box(100, 4000, 2000), Still);
        Assert.Equal(RightWayRound, Seen(side, -Vec3d.UnitZ, Vec3d.UnitY));
        Assert.EndsWith("taken toward the drawing's +X", Assert.Single(side.Words), StringComparison.Ordinal);
    }

    [Fact]
    public void ASheetsOwnFacesSayItsFront()
    {
        // Standing, and wound to face the back: whoever stands behind it reads it.
        var sheet = Built(new ZipBytes("a.3ds", ShapeBytes.Tds([0, 0, 0, 4000, 0, 0, 4000, 0, 2000, 0, 0, 2000], [0, 2, 1, 0, 3, 2])), Still);
        Assert.Equal(RightWayRound, Seen(sheet, -Vec3d.UnitX, Vec3d.UnitY));
        Assert.Empty(sheet.Words);
        // As a layer has it, at one scale both ways.
        var layer = Built(new ZipBytes("a.3ds", ShapeBytes.Tds([0, 0, 0, 4000, 0, 0, 4000, 0, 2000, 0, 0, 2000], [0, 1, 2, 0, 2, 3])), Still, UvFit.Contain);
        Assert.Equal("top left 0,0.25 | top right 1,0.25 | bottom right 1,0.75 | bottom left 0,0.75", Seen(layer, Vec3d.UnitX, Vec3d.UnitY));
    }

    [Theory]
    [InlineData("whole", 1f, false, 1, "0,1")]
    [InlineData("a part", 0.5f, false, 1, "0,0")]
    [InlineData("tiled", 3f, false, 1, "0,0")]
    [InlineData("mirrored", 1f, true, 1, "0,0")]
    [InlineData("twice", 1f, false, 2, "0,0")]
    public void AFilesUvsAreKeptWhereTheyAreTheWholePictures(string why, float most, bool mirrored, int shapes, string topLeft)
    {
        // A sheet that faces the front, its picture laid upside down by the file: top left of it is the picture's bottom left.
        float[] at = [0, 0, 0, 4, 0, 0, 4, 2, 0, 0, 2, 0], down = [0, 0, most, 0, most, most, 0, most];
        using var archive = Archive(DrawingBytes.Layer(""), new ZipBytes("a.glb", ShapeBytes.Glb(at, [0, 1, 2, 0, 2, 3], down)),
            new ZipBytes("a.3ds", ShapeBytes.Tds([0, 0, 0, 4000, 0, 0, 4000, 0, 2000, 0, 0, 2000], [0, 1, 2, 0, 2, 3], [0, 1, most, 1, most, 1 - most, 0, 1 - most])));
        var matrix = DrawnMatrix.Read(mirrored ? "{-1,0,0}{0,1,0}{0,0,1}{4000,0,0}" : Still, out _);
        foreach (var file in (string[])["a.glb", "a.3ds"])
        {
            var built = new DrawingShapes(archive).Build([.. Enumerable.Repeat(new PlacedShape(file, matrix), shapes)], UvFit.Stretch);
            var corner = Enumerable.Range(0, built.Mesh.VertexCount).First(v => built.Mesh.Position(v) is { X: < 0, Y: > 0 });
            Assert.Equal($"{why}: {topLeft}", string.Create(CultureInfo.InvariantCulture, $"{why}: {built.Mesh.Uv(corner).X:0.##},{built.Mesh.Uv(corner).Y:0.##}"));
        }
    }

    [Fact]
    public void UvsThatOnlySomeOfAFilesPartsHaveAreNotThePictures()
    {
        // A screen that says nothing of its picture, and a small mark before it that shows a whole one.
        float[] screen = [0, 0, 0, 4, 0, 0, 4, 2, 0, 0, 2, 0], mark = [1, 1, 0, 1.1f, 1, 0, 1.1f, 1.1f, 0, 1, 1.1f, 0], uvs = [0, 1, 1, 1, 1, 0, 0, 0];
        byte[] bin = [.. screen.Concat(mark).Concat(uvs).SelectMany(BitConverter.GetBytes), .. ((int[])[0, 1, 2, 0, 2, 3]).SelectMany(BitConverter.GetBytes)];
        var json = $$$"""{"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],"meshes":[{"primitives":[{"attributes":{"POSITION":0},"indices":3},{"attributes":{"POSITION":1,"TEXCOORD_0":2},"indices":3}]}],"buffers":[{"byteLength":{{{bin.Length}}}}],"bufferViews":[{"buffer":0,"byteLength":48},{"buffer":0,"byteOffset":48,"byteLength":48},{"buffer":0,"byteOffset":96,"byteLength":32},{"buffer":0,"byteOffset":128,"byteLength":24}],"accessors":[{"bufferView":0,"componentType":5126,"count":4,"type":"VEC3"},{"bufferView":1,"componentType":5126,"count":4,"type":"VEC3"},{"bufferView":2,"componentType":5126,"count":4,"type":"VEC2"},{"bufferView":3,"componentType":5125,"count":6,"type":"SCALAR"}]}""";
        Assert.Equal(RightWayRound, Seen(Built(new ZipBytes("two.glb", ShapeBytes.Glb(json, bin)), Still), Vec3d.UnitX, Vec3d.UnitY));
    }

    [Fact]
    public void AVertexNoTriangleUsesTellsNothingOfThePiece()
    {
        // The last lies a thousand kilometres off, and no triangle uses it.
        var screen = Built(new ZipBytes("a.glb", ShapeBytes.Glb([0, 0, 0, 4, 0, 0, 4, 2, 0, 0, 2, 0, 1e6f, 1e6f, 1e6f], [0, 1, 2, 0, 2, 3])), Still);
        Assert.Equal((4, RightWayRound), (screen.Mesh.VertexCount, Seen(screen, Vec3d.UnitX, Vec3d.UnitY)));
        Assert.Equal(new Vec3d(4, 2, 0), screen.Facts.Size);
    }

    [Fact]
    public void NormalsStandOffTheSurfaceHoweverItIsStretched()
    {
        // A sheet leaning at 45°, its normals told, stretched to twice as wide and mirrored: the surface's own normal is worked out anew
        // from its corners.
        const float s = 0.70710677f;
        var file = new ZipBytes("a.glb", ShapeBytes.Glb([0, 0, 0, 1, 1, 0, 1, 1, -1, 0, 0, -1], [0, 1, 2, 0, 2, 3], null, [-s, s, 0, -s, s, 0, -s, s, 0, -s, s, 0]));
        foreach (var matrix in (string[])["{2,0,0}{0,1,0}{0,0,1}{0,0,0}", "{-2,0,0}{0,1,0}{0,0,1}{0,0,0}", "{1,0,0}{0,1,0}{0.5,0,1}{0,0,0}"])
        {
            var mesh = Built(file, matrix).Mesh;
            var (a, b, c) = mesh.Triangle(0);
            var face = Vec3d.Cross(mesh.Position(b) - mesh.Position(a), mesh.Position(c) - mesh.Position(a)).Normalized();
            Assert.True(Vec3d.Distance(face, mesh.Normal(a)) < 1e-5, $"{matrix}: {mesh.Normal(a)}, not {face}");
        }
        // Where one shape has none, the piece has none.
        using var archive = Archive(DrawingBytes.Layer(""), file, Box(1, 1, 1));
        Assert.False(new DrawingShapes(archive).Build([new PlacedShape("a.glb", DrawnMatrix.Identity), new PlacedShape("box.3ds", DrawnMatrix.Identity)], UvFit.Contain).Mesh.HasNormals);
    }

    private static string Fault(DrawingShapes shapes, string file, string matrix = Still)
    {
        var at = DrawnMatrix.Read(matrix, out _);
        var e = Assert.ThrowsAny<FormatException>(() => shapes.Measure([new PlacedShape(file, at)]));
        Assert.IsNotType<DrawingRefusedException>(e);
        return e.Message;
    }

    [Fact]
    public void AShapeThatCannotBeTakenIsThatPiecesFault()
    {
        static string Gltf(string more) => $$"""{"asset":{"version":"2.0"},{{more}}"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],"meshes":[{"primitives":[{"attributes":{"POSITION":0} }]}],"buffers":[{"byteLength":36,"uri":"beside.bin"}],"bufferViews":[{"buffer":0,"byteLength":36}],"accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"}]}""";
        using var archive = Archive(DrawingBytes.Layer(""), Box(1000, 1000, 1000, name: "0x1.3ds"), Box(1000, 1000, 1000, name: "wall 2.5"), Box(1, 1, 1, name: "wall 2.5.3ds"),
            new ZipBytes("a.step", [1]), new ZipBytes("empty.3ds", ShapeBytes.Tds([], [])), new ZipBytes("text.glb", "{}{"), new ZipBytes("none.glb", "{}"),
            new ZipBytes("needs.glb", ShapeBytes.Glb(Gltf("\"extensionsRequired\":[\"KHR_draco_mesh_compression\"],"), [])),
            new ZipBytes("lost.glb", ShapeBytes.Glb(Gltf("").Replace("beside", "../beside", StringComparison.Ordinal), [])),
            new ZipBytes("two.glb", ShapeBytes.Glb(Gltf(""), [])), new ZipBytes("beside.bin", [.. new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }.SelectMany(BitConverter.GetBytes)]),
            new ZipBytes("line.3ds", ShapeBytes.Tds([0, 0, 0, 1, 0, 0, 2, 0, 0], [0, 1, 2])));
        var shapes = new DrawingShapes(archive);
        // A name with no ending is a 3DS, and so is one with a dot in it.
        Assert.Equal((12, 12), (shapes.Measure([new PlacedShape("0x1", DrawnMatrix.Identity)]).Triangles, shapes.Measure([new PlacedShape("wall 2.5", DrawnMatrix.Identity)]).Triangles));
        // A buffer beside the shape is read out of the archive, and only from there.
        Assert.Equal(0.5, shapes.Measure([new PlacedShape("two.glb", DrawnMatrix.Identity)]).AreaM2, 9);
        Assert.Equal("'lost.glb' cannot be taken: '../beside.bin' is not in the archive", Fault(shapes, "lost.glb"));
        Assert.Equal("a shape of it names no file", Fault(shapes, ""));
        Assert.Equal("'gone.3ds' is not in the archive", Fault(shapes, "gone"));
        Assert.Equal("'a.step' is no shape a drawing has: those are .glb and .3ds", Fault(shapes, "a.step"));
        Assert.Equal("'empty.3ds' cannot be taken: it holds no triangle", Fault(shapes, "empty.3ds"));
        Assert.StartsWith("'text.glb' cannot be taken: ", Fault(shapes, "text.glb"), StringComparison.Ordinal);
        Assert.StartsWith("'none.glb' cannot be taken: ", Fault(shapes, "none.glb"), StringComparison.Ordinal);
        Assert.Contains("KHR_draco_mesh_compression", Fault(shapes, "needs.glb"), StringComparison.Ordinal);
        Assert.Equal("none of its triangles has an area", Fault(shapes, "line.3ds"));
        Assert.Equal("it is more than 2,000 m across", Fault(shapes, "0x1", "{2001,0,0}{0,1,0}{0,0,1}{0,0,0}"));
        Assert.Equal("it is more than 2,000 m across", Fault(shapes, "0x1", "{1e90,0,0}{0,1e90,0}{0,0,1e90}{1e300,0,0}"));
        Assert.Equal("it reaches more than 2,000 m from the drawing's zero", Fault(shapes, "0x1", "{1,0,0}{0,1,0}{0,0,1}{0,-2000001,0}"));
        // What was found out is found out once.
        Assert.Equal("'empty.3ds' cannot be taken: it holds no triangle", Fault(shapes, "empty.3ds"));
    }

    [Theory]
    [InlineData("\"matrix\":[1,0,0]", 3, 16)]
    [InlineData("\"scale\":[1,1]", 2, 3)]
    [InlineData("\"rotation\":[0,0,1]", 3, 4)]
    [InlineData("\"translation\":[]", 0, 3)]
    public void AShapesNodeWhosePlaceIsCutShortIsThatPiecesFault(string place, int has, int needs)
    {
        var good = ShapeBytes.Glb([0, 0, 0, 1, 0, 0, 0, 1, 0], [0, 1, 2]);
        var length = BitConverter.ToInt32(good, 12);
        var json = Encoding.UTF8.GetString(good, 20, length).Replace("{\"mesh\":0}", $"{{\"mesh\":0,{place}}}", StringComparison.Ordinal);
        using var archive = Archive(DrawingBytes.Layer(""), new ZipBytes("bad.glb", ShapeBytes.Glb(json, good[(28 + length)..])), new ZipBytes("good.glb", good));
        var shapes = new DrawingShapes(archive);
        Assert.Equal($"'bad.glb' cannot be taken: A glTF node's transform has {has} numbers where it needs {needs}.", Fault(shapes, "bad.glb"));
        Assert.Equal(1, shapes.Measure([new PlacedShape("good.glb", DrawnMatrix.Identity)]).Triangles);
    }

    [Fact]
    public void AFileManyShapesNameIsCountedForEachOfThem()
    {
        // Ten small shapes of one large buffer, nearly all of it nothing.
        const string gltf = """{"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],"meshes":[{"primitives":[{"attributes":{"POSITION":0} }]}],"buffers":[{"byteLength":36,"uri":"b.bin"}],"bufferViews":[{"buffer":0,"byteLength":36}],"accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"}]}""";
        byte[] buffer = [.. new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }.SelectMany(BitConverter.GetBytes), .. new byte[100_000]];
        var zip = DrawingBytes.Zip([new ZipBytes(DrawingBytes.SceneName, DrawingBytes.Layer("")), new ZipBytes("b.bin", buffer),
            .. Enumerable.Range(0, 10).Select(i => new ZipBytes($"{i}.gltf", gltf))]);
        int Read(DrawingLimits limits)
        {
            using var archive = MvrArchive.Open(new MemoryStream(zip), "stage.mvr", limits);
            var shapes = new DrawingShapes(archive, limits);
            return Enumerable.Range(0, 10).Sum(i => shapes.Measure([new PlacedShape($"{i}.gltf", DrawnMatrix.Identity)]).Triangles);
        }
        Assert.Equal(10, Read(new DrawingLimits { AllBytes = 200_000 }));
        Assert.Equal("stage.mvr unpacks to more than 500,000 bytes, a file counted each time it is used, which is the most taken",
            Assert.Throws<DrawingRefusedException>(() => Read(new DrawingLimits { AllBytes = 200_000, WorkBytes = 500_000 })).Message);
    }

    [Fact]
    public void TrianglesAreHeldForASurfaceAndForTheDrawing()
    {
        using var archive = Archive(DrawingBytes.Layer(""), Box(1000, 1000, 1000));
        var box = new PlacedShape("box.3ds", DrawnMatrix.Identity);
        var shapes = new DrawingShapes(archive, new DrawingLimits { SurfaceTriangles = 24, DrawingTriangles = 36 });
        Assert.Equal(24, shapes.Measure([box, box]).Triangles);
        Assert.Equal("it holds more than 24 triangles, which is the most one surface takes",
            Assert.Throws<FormatException>(() => shapes.Build([box, box, box], UvFit.Contain)).Message);
        Assert.Equal(12, shapes.Measure([box]).Triangles);
        Assert.Equal("stage.mvr places more than 36 triangles, a shape's counted each time it is used, which is the most taken",
            Assert.Throws<DrawingRefusedException>(() => shapes.Measure([box])).Message);
        // One file past the most is refused as it is read.
        Assert.StartsWith("'box.3ds' cannot be taken: the model holds more than 11 triangles",
            Assert.Throws<FormatException>(() => new DrawingShapes(archive, new DrawingLimits { SurfaceTriangles = 11 }).Measure([box])).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASurfaceOfTooManyTrianglesIsReducedAndSaysSo()
    {
        const int n = 40;
        var at = Enumerable.Range(0, (n + 1) * (n + 1)).SelectMany(i => new float[] { i % (n + 1) * 100, 0, i / (n + 1) * 100 }).ToArray();
        var faces = Enumerable.Range(0, n * n).Select(i => i / n * (n + 1) + i % n).SelectMany(i => (int[])[i, i + 1, i + n + 2, i, i + n + 2, i + n + 1]).ToArray();
        using var archive = Archive(DrawingBytes.Layer(""), new ZipBytes("wall.3ds", ShapeBytes.Tds(at, faces)));
        var wall = new DrawingShapes(archive, new DrawingLimits { KeptTriangles = 1000 }).Build([new PlacedShape("wall.3ds", DrawnMatrix.Identity)], UvFit.Stretch);
        Assert.Equal(3200, wall.Facts.Triangles);
        Assert.InRange(wall.Mesh.TriangleCount, 100, 1000);
        Assert.Contains("3,200", Assert.Single(wall.Words), StringComparison.Ordinal);
        Assert.Equal(RightWayRound, Seen(wall, Vec3d.UnitX, Vec3d.UnitY));
    }

    [Fact]
    public void ACancelStopsInsideAShape()
    {
        using var archive = Archive(DrawingBytes.Layer(""), Box(1000, 1000, 1000));
        using var stop = new CancellationTokenSource();
        var shapes = new DrawingShapes(archive);
        Assert.Equal(12, shapes.Measure([new PlacedShape("box.3ds", DrawnMatrix.Identity)], stop.Token).Triangles);
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => shapes.Measure([new PlacedShape("box.3ds", DrawnMatrix.Identity)], stop.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => shapes.Build([new PlacedShape("box.3ds", DrawnMatrix.Identity)], UvFit.Contain, ct: stop.Token));
    }
}
