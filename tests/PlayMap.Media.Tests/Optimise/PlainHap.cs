using PlayMap.Core.Media.Hap;
using PlayMap.Core.Media.Optimise;

namespace PlayMap.Media.Tests.Optimise;

/// <summary>A small HAP encoder on the CPU, for what a transcode does round its encoder: one colour to a block, and alpha and luma a texel
/// at eight levels between the block's least and most. The same picture gives the same bytes on every machine.</summary>
internal sealed class PlainHap(HapCodec codec) : IDisposable
{
    private readonly HapBlocks _blocks = new();
    private readonly HapPacker _packer = new();

    public void Dispose() => _blocks.Dispose();

    public int Encode(ReadOnlySpan<byte> rgba, int width, int height, ref byte[] packet)
    {
        _blocks.Reset(codec, width, height);
        Span<byte> r = stackalloc byte[16], g = stackalloc byte[16], b = stackalloc byte[16], a = stackalloc byte[16], y = stackalloc byte[16];
        for (var by = 0; by < _blocks.BlocksHigh; by++)
        {
            for (var bx = 0; bx < _blocks.BlocksWide; bx++)
            {
                int sr = 0, sg = 0, sb = 0;
                for (var i = 0; i < 16; i++)
                {
                    var at = (Math.Min(height - 1, by * 4 + i / 4) * width + Math.Min(width - 1, bx * 4 + i % 4)) * 4;
                    (r[i], g[i], b[i], a[i]) = (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]);
                    y[i] = (byte)((r[i] + 2 * g[i] + b[i] + 2) / 4);
                    (sr, sg, sb) = (sr + r[i], sg + g[i], sb + b[i]);
                }
                (sr, sg, sb) = ((sr + 8) / 16, (sg + 8) / 16, (sb + 8) / 16);
                var n = by * _blocks.BlocksWide + bx;
                for (var p = 0; p < _blocks.Planes; p++)
                {
                    var block = _blocks.Plane(p).Slice(n * _blocks.BlockBytes(p), _blocks.BlockBytes(p));
                    switch (_blocks.Kind(p))
                    {
                        case HapTexture.Bc1Rgb:
                            Colour(block, sr, sg, sb);
                            break;
                        case HapTexture.Bc3Rgba:
                            Levels(block[..8], a);
                            Colour(block[8..], sr, sg, sb);
                            break;
                        case HapTexture.Bc3YCoCg:
                            Levels(block[..8], y);
                            Colour(block[8..], 128 + (sr - sb) / 2, 128 + (2 * sg - sr - sb) / 4, 0);
                            break;
                        case HapTexture.Bc4Alpha:
                            Levels(block, a);
                            break;
                        default:
                            throw new NotSupportedException(codec.ToString());
                    }
                }
            }
        }
        return _packer.Pack(_blocks, 2, SecondStagePolicy.Auto, 0.1, ref packet);
    }

    private static void Colour(Span<byte> block, int r, int g, int b)
    {
        var c = (r * 31 + 127) / 255 << 11 | (g * 63 + 127) / 255 << 5 | (b * 31 + 127) / 255;
        block.Clear();
        (block[0], block[1]) = ((byte)c, (byte)(c >> 8));
    }

    private static void Levels(Span<byte> block, ReadOnlySpan<byte> values)
    {
        byte most = 0, least = 255;
        foreach (var v in values)
            (most, least) = (Math.Max(most, v), Math.Min(least, v));
        block.Clear();
        (block[0], block[1]) = (most, least);
        if (most == least)
            return;
        var bits = 0UL;
        for (var i = 0; i < 16; i++)
        {
            // Eight levels from most down to least; their codes are 0, 2 … 7, 1.
            var level = ((most - values[i]) * 7 + (most - least) / 2) / (most - least);
            var code = level == 0 ? 0UL : level == 7 ? 1UL : (ulong)level + 1;
            bits |= code << 3 * i;
        }
        for (var i = 0; i < 6; i++)
            block[2 + i] = (byte)(bits >> 8 * i);
    }
}
