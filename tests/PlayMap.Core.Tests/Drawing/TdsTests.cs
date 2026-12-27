using PlayMap.Core.Geometry;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>The 3DS reader: what it takes of a file, and every count and chunk held to the bytes there are.</summary>
public sealed class TdsTests
{
    private static readonly ModelImportRules Rules = new(1000);
    private static readonly float[] Square = [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0];
    private static readonly int[] Two = [0, 1, 2, 0, 2, 3];

    private static string Refused(byte[] file, ModelImportRules? rules = null) =>
        Assert.Throws<FormatException>(() => MeshIO.Read3ds(file, rules ?? Rules)).Message;

    [Fact]
    public void EveryMeshOfAFileIsReadAsStored()
    {
        // The second mesh has a vertex nothing uses, and a place of its own, which a 3DS's vertices lie in already.
        var place = ShapeBytes.Chunk(0x4160, [.. new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 50, 60, 70 }.SelectMany(BitConverter.GetBytes)]);
        var file = ShapeBytes.Chunk(0x4D4D, [.. ShapeBytes.Chunk(0x3D3D, [.. ShapeBytes.TdsObject("a", Square, Two, [0, 0, 1, 0, 1, 1, 0, 1]),
            .. ShapeBytes.TdsObject("light", [], []), .. ShapeBytes.TdsObject("b", [9, 9, 9, 5, 0, 0, 6, 0, 0, 6, 1, 0], [1, 2, 3], [0, 0, 0, 0, 1, 0, 1, 1], place)])]);
        var mesh = MeshIO.Read3ds(file, Rules);
        Assert.Equal((7, 3), (mesh.VertexCount, mesh.TriangleCount));
        Assert.Equal([new Vec3d(5, 0, 0), new Vec3d(6, 0, 0), new Vec3d(6, 1, 0)], Enumerable.Range(4, 3).Select(mesh.Position));
        // v runs up in the file and down here.
        Assert.Equal([new Vec2d(0, 1), new Vec2d(1, 1), new Vec2d(1, 0), new Vec2d(0, 0)], Enumerable.Range(0, 4).Select(mesh.Uv));
        Assert.False(MeshIO.Read3ds(ShapeBytes.Chunk(0x4D4D, ShapeBytes.Chunk(0x3D3D, [.. ShapeBytes.TdsObject("a", Square, Two, [0, 0, 1, 0, 1, 1, 0, 1]),
            .. ShapeBytes.TdsObject("b", Square, Two)])), Rules).HasUvs);
    }

    [Fact]
    public void WhatIsNo3dsOrADamagedOneIsRefused()
    {
        var good = ShapeBytes.Tds(Square, Two);
        Assert.Equal("it is no 3DS file", Refused([1, 2, 3]));
        Assert.Equal("it is no 3DS file", Refused(new byte[100]));
        Assert.Equal("it is a damaged 3DS file: a chunk runs past what it lies in", Refused(good[..^20]));
        Assert.Equal("it is a damaged 3DS file: a triangle names a vertex past its mesh's", Refused(ShapeBytes.Tds(Square, [0, 1, 4])));
        Assert.Equal("it holds no triangle", Refused(ShapeBytes.Tds(Square, [])));
        // What a program leaves after the file's one chunk is not the file's.
        Assert.Equal(2, MeshIO.Read3ds((byte[])[.. good, .. new byte[20]], Rules).TriangleCount);
        // A chunk of no length would be read for ever.
        Assert.Equal("it is a damaged 3DS file: a chunk runs past what it lies in", Refused(ShapeBytes.Chunk(0x4D4D, new byte[20])));
        static byte[] Mesh(byte[] holds) => ShapeBytes.Chunk(0x4D4D, ShapeBytes.Chunk(0x3D3D, ShapeBytes.Chunk(0x4000, [(byte)'a', 0, .. ShapeBytes.Chunk(0x4100, holds)])));
        Assert.Equal("it is a damaged 3DS file: a list runs past its chunk", Refused(Mesh(ShapeBytes.Chunk(0x4110, [.. ShapeBytes.U16(65535), 0, 0]))));
        Assert.Equal("it is a damaged 3DS file: a list has no count", Refused(Mesh(ShapeBytes.Chunk(0x4120, [1]))));
        Assert.Equal("it is a damaged 3DS file: an object's name does not end",
            Refused(ShapeBytes.Chunk(0x4D4D, ShapeBytes.Chunk(0x3D3D, ShapeBytes.Chunk(0x4000, [65, 66])))));
        Assert.StartsWith("the model holds more than 1 triangles", Refused(good, new ModelImportRules(1)), StringComparison.Ordinal);
        for (var cut = 0; cut < good.Length; cut++)
            Assert.IsType<FormatException>(Record.Exception(() => MeshIO.Read3ds(good.AsMemory(0, cut), Rules)));
    }
}
