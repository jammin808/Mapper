using System.Runtime.InteropServices;

namespace PlayMap.Core.Media.Optimise;

/// <summary>The colour under a straight-alpha picture's clear texels, which nobody sees until a block encoder or a filter mixes it with
/// what is beside it: a drawing on clear black gives a dark edge. Each clear texel takes the colour of what is drawn near it, in the 4×4
/// blocks the encoder works in: the alpha-weighted mean of its own block's drawn texels, or, in a block with nothing drawn, the mean of
/// the means of the blocks round it. Further off nothing changes. No alpha changes and no texel that is drawn at all changes. Linear in
/// the picture; the same picture gives the same bytes. One per thread: its buffer is reused, so a picture of a size seen before
/// allocates nothing.</summary>
public sealed class AlphaEdge
{
    private const uint AlphaOne = 0x0100_0000;

    // A block's mean colour with its top byte full, or 0 for a block with nothing drawn.
    private uint[] _means = [];

    /// <summary>What a picture's alpha says of it: every texel opaque, and any texel drawn at all.</summary>
    public static (bool Opaque, bool Drawn) Look(ReadOnlySpan<byte> rgba)
    {
        if (rgba.Length % 4 != 0)
            throw new ArgumentException("A picture is four bytes a texel.", nameof(rgba));
        var texels = MemoryMarshal.Cast<byte, uint>(rgba);
        if (!BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException("a texel's alpha is read as a little-endian number's top byte");
        var opaque = !texels.ContainsAnyExceptInRange(0xFF00_0000u, uint.MaxValue);
        return (opaque, opaque ? !texels.IsEmpty : texels.ContainsAnyInRange(AlphaOne, uint.MaxValue));
    }

    /// <summary>Fills a picture in place (straight RGBA, 8 bits a channel, rows tight).</summary>
    public void Fill(Span<byte> rgba, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        if (rgba.Length != (long)width * height * 4)
            throw new ArgumentException($"A {width}×{height} RGBA picture is {(long)width * height * 4} bytes; {rgba.Length} given.", nameof(rgba));
        if (!BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException("a texel's alpha is read as a little-endian number's top byte");
        var texels = MemoryMarshal.Cast<byte, uint>(rgba);
        var across = (width + 3) / 4;
        var down = (height + 3) / 4;
        if (_means.Length < across * down)
            _means = new uint[across * down];
        for (var by = 0; by < down; by++)
        {
            for (var bx = 0; bx < across; bx++)
                _means[by * across + bx] = Within(texels, width, height, bx * 4, by * 4);
        }
        for (var by = 0; by < down; by++)
        {
            for (var bx = 0; bx < across; bx++)
            {
                if (_means[by * across + bx] == 0 && Round(bx, by, across, down) is var colour and not 0)
                    Paint(texels, width, height, bx * 4, by * 4, colour);
            }
        }
    }

    /// <summary>One block: its clear texels take the mean of its drawn ones, weighted by their alpha. Answers that mean, 0 with nothing
    /// drawn.</summary>
    private static uint Within(Span<uint> texels, int width, int height, int x0, int y0)
    {
        var x1 = Math.Min(width, x0 + 4);
        var y1 = Math.Min(height, y0 + 4);
        uint r = 0, g = 0, b = 0, weight = 0;
        var clear = false;
        for (var y = y0; y < y1; y++)
        {
            foreach (var t in texels[(y * width + x0)..(y * width + x1)])
            {
                var a = t >> 24;
                clear |= a == 0;
                r += (t & 0xFF) * a;
                g += (t >> 8 & 0xFF) * a;
                b += (t >> 16 & 0xFF) * a;
                weight += a;
            }
        }
        if (weight == 0)
            return 0;
        var half = weight / 2;
        var mean = 0xFF00_0000 | (r + half) / weight | (g + half) / weight << 8 | (b + half) / weight << 16;
        if (clear)
            Paint(texels, width, height, x0, y0, mean);
        return mean;
    }

    /// <summary>The mean of the means of the blocks round one; 0 when none of them has anything drawn.</summary>
    private uint Round(int bx, int by, int across, int down)
    {
        uint r = 0, g = 0, b = 0, n = 0;
        for (var y = Math.Max(0, by - 1); y <= Math.Min(down - 1, by + 1); y++)
        {
            for (var x = Math.Max(0, bx - 1); x <= Math.Min(across - 1, bx + 1); x++)
            {
                var m = _means[y * across + x];
                if (m == 0)
                    continue;
                r += m & 0xFF;
                g += m >> 8 & 0xFF;
                b += m >> 16 & 0xFF;
                n++;
            }
        }
        return n == 0 ? 0 : 0xFF00_0000 | (r + n / 2) / n | (g + n / 2) / n << 8 | (b + n / 2) / n << 16;
    }

    private static void Paint(Span<uint> texels, int width, int height, int x0, int y0, uint colour)
    {
        var x1 = Math.Min(width, x0 + 4);
        var y1 = Math.Min(height, y0 + 4);
        for (var y = y0; y < y1; y++)
        {
            foreach (ref var t in texels[(y * width + x0)..(y * width + x1)])
            {
                if (t < AlphaOne)
                    t = colour & 0x00FF_FFFF;
            }
        }
    }
}
