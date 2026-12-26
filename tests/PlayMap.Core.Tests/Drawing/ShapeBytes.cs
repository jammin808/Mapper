using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>Shapes in bytes, as a drawing holds them, written by hand: nothing here is the product's own writer.</summary>
internal static class ShapeBytes
{
    /// <summary>A glb of one mesh: positions, corners, and UVs and normals when given.</summary>
    public static byte[] Glb(float[] positions, int[] corners, float[]? uvs = null, float[]? normals = null)
    {
        var parts = new List<(float[]? Floats, int[]? Ints, string Accessor)>
        {
            (positions, null, $$""" "componentType":5126,"count":{{positions.Length / 3}},"type":"VEC3" """),
            (null, corners, $$""" "componentType":5125,"count":{{corners.Length}},"type":"SCALAR" """),
        };
        var attributes = "\"POSITION\":0";
        if (uvs is not null)
        {
            attributes += string.Create(CultureInfo.InvariantCulture, $",\"TEXCOORD_0\":{parts.Count}");
            parts.Add((uvs, null, $$""" "componentType":5126,"count":{{uvs.Length / 2}},"type":"VEC2" """));
        }
        if (normals is not null)
        {
            attributes += string.Create(CultureInfo.InvariantCulture, $",\"NORMAL\":{parts.Count}");
            parts.Add((normals, null, $$""" "componentType":5126,"count":{{normals.Length / 3}},"type":"VEC3" """));
        }
        using var bin = new MemoryStream();
        using var w = new BinaryWriter(bin);
        var views = new List<string>();
        foreach (var (floats, ints, _) in parts)
        {
            views.Add(string.Create(CultureInfo.InvariantCulture, $$"""{"buffer":0,"byteOffset":{{bin.Position}},"byteLength":{{((floats?.Length ?? 0) + (ints?.Length ?? 0)) * 4}}}"""));
            foreach (var f in floats ?? [])
                w.Write(f);
            foreach (var i in ints ?? [])
                w.Write(i);
        }
        var json = $$$"""{"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],"meshes":[{"primitives":[{"attributes":{{{{attributes}}}},"indices":1}]}],"buffers":[{"byteLength":{{{bin.Length}}}}],"bufferViews":[{{{string.Join(',', views)}}}],"accessors":[{{{string.Join(',', parts.Select((p, i) => $$"""{"bufferView":{{i}},{{p.Accessor}}}"""))}}}]}""";
        return Glb(json, bin.ToArray());
    }

    public static byte[] Glb(string json, byte[] bin)
    {
        var text = Encoding.UTF8.GetBytes(json);
        text = [.. text, .. Enumerable.Repeat((byte)' ', (4 - text.Length % 4) % 4)];
        return [.. U32(0x46546C67), .. U32(2), .. U32((uint)(12 + 8 + text.Length + (bin.Length > 0 ? 8 + bin.Length : 0))), .. U32((uint)text.Length), .. U32(0x4E4F534A), .. text,
            .. bin.Length > 0 ? (byte[])[.. U32((uint)bin.Length), .. U32(0x004E4942), .. bin] : []];
    }

    /// <summary>A 3DS of one mesh; its v runs up, as the format's does.</summary>
    public static byte[] Tds(float[] positions, int[] corners, float[]? uvs = null, byte[]? more = null) =>
        Chunk(0x4D4D, [.. Chunk(0x0002, U32(3)), .. Chunk(0x3D3D, [.. Chunk(0x3D3E, U32(3)), .. TdsObject("mesh", positions, corners, uvs, more)]), .. Chunk(0xB000, [])]);

    public static byte[] TdsObject(string name, float[] positions, int[] corners, float[]? uvs = null, byte[]? more = null) =>
        Chunk(0x4000, [.. Encoding.ASCII.GetBytes(name), 0, .. Chunk(0x4100,
        [
            .. Chunk(0x4110, [.. U16(positions.Length / 3), .. positions.SelectMany(BitConverter.GetBytes)]),
            .. uvs is null ? [] : Chunk(0x4140, [.. U16(uvs.Length / 2), .. uvs.SelectMany(BitConverter.GetBytes)]),
            // The faces' own chunks (a material's list here) lie after them in the same chunk.
            .. Chunk(0x4120, [.. U16(corners.Length / 3), .. corners.Chunk(3).SelectMany(t => (byte[])[.. t.SelectMany(U16), 7, 0]), .. Chunk(0x4130, [(byte)'m', 0, 0, 0])]),
            .. more ?? [],
        ])]);

    public static byte[] Chunk(int id, byte[] holds) => [.. U16(id), .. U32((uint)(6 + holds.Length)), .. holds];

    public static byte[] U16(int v) => [(byte)v, (byte)(v >> 8)];

    private static byte[] U32(uint v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        return b;
    }
}
