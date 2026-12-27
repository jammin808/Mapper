using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using PlayMap.Core.Storage;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>An 8-bit grey PNG as the truth's maker writes it, and nothing else: any other kind of picture, or any size but the one
/// asked for, is refused, so a wrong file never reaches a solve.</summary>
internal static class TruthPng
{
    private static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] Read(string path, int width, int height)
    {
        var file = DurableFile.ReadAllBytes(path);
        if (!file.AsSpan().StartsWith(Signature))
            throw new InvalidDataException($"{path} is not a PNG");
        using var packed = new MemoryStream();
        var sized = false;
        for (var at = Signature.Length; at + 12 <= file.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            var kind = Encoding.ASCII.GetString(file, at + 4, 4);
            var body = file.AsSpan(at + 8, length);
            if (kind == "IHDR")
            {
                // Grey, 8 bits, deflated, the five filters, not interlaced.
                sized = BinaryPrimitives.ReadInt32BigEndian(body) == width && BinaryPrimitives.ReadInt32BigEndian(body[4..]) == height
                    && body[8..13].SequenceEqual(new byte[] { 8, 0, 0, 0, 0 });
            }
            else if (kind == "IDAT")
            {
                packed.Write(body);
            }
            at += 12 + length;
        }
        if (!sized)
            throw new InvalidDataException($"{path} is not {width} x {height} in 8-bit grey");
        packed.Position = 0;
        using var rows = new ZLibStream(packed, CompressionMode.Decompress);
        var pixels = new byte[width * height];
        var above = new byte[width];
        var row = new byte[width + 1];
        for (var y = 0; y < height; y++)
        {
            rows.ReadExactly(row);
            var to = pixels.AsSpan(y * width, width);
            for (var x = 0; x < width; x++)
            {
                int left = x > 0 ? to[x - 1] : 0, up = above[x], corner = x > 0 ? above[x - 1] : 0;
                var guess = row[0] switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Nearest(left, up, corner),
                    _ => throw new InvalidDataException($"{path} has a row filter no PNG has"),
                };
                to[x] = unchecked((byte)(row[x + 1] + guess));
            }
            to.CopyTo(above);
        }
        return pixels;
    }

    /// <summary>The PNG's fourth filter: whichever of the three neighbours is nearest to left + up − corner, in that order.</summary>
    private static int Nearest(int left, int up, int corner)
    {
        int a = Math.Abs(up - corner), b = Math.Abs(left - corner), c = Math.Abs(left + up - 2 * corner);
        return a <= b && a <= c ? left : b <= c ? up : corner;
    }
}
