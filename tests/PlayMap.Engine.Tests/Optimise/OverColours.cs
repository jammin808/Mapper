using System.Runtime.CompilerServices;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>What a straight-alpha picture looks like over black, white and a blue, and how far one is from another there: where a dark or a
/// light edge shows, and where a PSNR of the picture's own channels does not say it.</summary>
internal static class OverColours
{
    public static readonly (string Name, byte R, byte G, byte B)[] Grounds = [("black", 0, 0, 0), ("white", 255, 255, 255), ("#0078FF", 0, 0x78, 0xFF)];

    /// <summary>The numbered pictures of the set Patterns itself wrote, which the media suite keeps.</summary>
    public static string PatternsFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "PlayMap.Media.Tests", "Fixtures", "patterns-set", "p0001", "960x540"));

    /// <summary>RGB over a colour, rounded to the 8 bits an output has.</summary>
    public static byte[] Over(ReadOnlySpan<byte> rgba, (string Name, byte R, byte G, byte B) ground)
    {
        var rgb = new byte[rgba.Length / 4 * 3];
        Span<int> back = [ground.R, ground.G, ground.B];
        for (int i = 0, o = 0; i < rgba.Length; i += 4, o += 3)
        {
            int a = rgba[i + 3];
            for (var c = 0; c < 3; c++)
                rgb[o + c] = (byte)((rgba[i + c] * a + back[c] * (255 - a) + 127) / 255);
        }
        return rgb;
    }

    /// <summary>A picture scaled by linear sampling. As a GPU does it to a straight picture, colour and alpha each on their own; or, for
    /// <paramref name="right"/>, with every colour weighted by its alpha, which is what the drawing would be at that size.</summary>
    public static byte[] Scaled(ReadOnlySpan<byte> rgba, int width, int height, double by, bool right)
    {
        var (w, h) = ((int)Math.Round(width * by), (int)Math.Round(height * by));
        var to = new byte[w * h * 4];
        Span<double> sum = stackalloc double[4];
        for (var y = 0; y < h; y++)
        {
            var sy = Math.Clamp((y + 0.5) * height / h - 0.5, 0, height - 1);
            var (y0, fy) = ((int)sy, sy - (int)sy);
            for (var x = 0; x < w; x++)
            {
                var sx = Math.Clamp((x + 0.5) * width / w - 0.5, 0, width - 1);
                var (x0, fx) = ((int)sx, sx - (int)sx);
                sum.Clear();
                for (var n = 0; n < 4; n++)
                {
                    var i = (Math.Min(height - 1, y0 + n / 2) * width + Math.Min(width - 1, x0 + n % 2)) * 4;
                    var share = (n % 2 == 0 ? 1 - fx : fx) * (n / 2 == 0 ? 1 - fy : fy);
                    var alpha = right ? rgba[i + 3] / 255.0 : 1;
                    for (var c = 0; c < 3; c++)
                        sum[c] += rgba[i + c] * share * alpha;
                    sum[3] += rgba[i + 3] * share;
                }
                var o = (y * w + x) * 4;
                for (var c = 0; c < 3; c++)
                    to[o + c] = (byte)Math.Round(right && sum[3] > 0 ? Math.Min(255, sum[c] * 255 / sum[3]) : sum[c]);
                to[o + 3] = (byte)Math.Round(sum[3]);
            }
        }
        return to;
    }

    /// <summary>One RGB picture against another: the PSNR, the largest error, the levels 99.9 % of the errors are within, and the mean of the
    /// errors with their signs along the edge of what <paramref name="alpha"/>'s picture draws (texels with a clear one beside a drawn one).</summary>
    public static Difference Compare(ReadOnlySpan<byte> rgb, ReadOnlySpan<byte> to, ReadOnlySpan<byte> alpha, int width)
    {
        Assert.Equal(to.Length, rgb.Length);
        Assert.Equal(to.Length / 3 * 4, alpha.Length);
        var height = rgb.Length / 3 / width;
        Span<long> seen = stackalloc long[256];
        double squares = 0, signed = 0;
        long edge = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x;
                var here = Edge(alpha, x, y, width, height);
                for (var c = 0; c < 3; c++)
                {
                    var e = rgb[i * 3 + c] - to[i * 3 + c];
                    squares += e * e;
                    seen[Math.Abs(e)]++;
                    if (here)
                        (signed, edge) = (signed + e, edge + 1);
                }
            }
        }
        var most = 255;
        while (most > 0 && seen[most] == 0)
            most--;
        var (within, count) = (0, seen[0]);
        while (count < rgb.Length * 0.999)
            count += seen[++within];
        return new Difference(squares == 0 ? 99 : 10 * Math.Log10(255.0 * 255 * rgb.Length / squares), most, within, edge == 0 ? 0 : signed / edge);
    }

    private static bool Edge(ReadOnlySpan<byte> rgba, int x, int y, int width, int height)
    {
        var (clear, drawn) = (false, false);
        for (var ny = Math.Max(0, y - 1); ny <= Math.Min(height - 1, y + 1); ny++)
        {
            for (var nx = Math.Max(0, x - 1); nx <= Math.Min(width - 1, x + 1); nx++)
            {
                if (rgba[(ny * width + nx) * 4 + 3] == 0)
                    clear = true;
                else
                    drawn = true;
            }
        }
        return clear && drawn;
    }

    /// <summary>How far one picture is from another. <paramref name="Edge"/> below nought is a dark edge, above it a light one.</summary>
    internal readonly record struct Difference(double Psnr, int Most, int Within999, double Edge)
    {
        public override string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{Psnr:0.0} dB, max {Most}, 99.9 % within {Within999}, edge {Edge:+0.00;-0.00;0.00}");

        /// <summary>The worse of two in every one of its numbers.</summary>
        public Difference Worse(Difference other) => new(Math.Min(Psnr, other.Psnr), Math.Max(Most, other.Most), Math.Max(Within999, other.Within999),
            Math.Abs(Edge) >= Math.Abs(other.Edge) ? Edge : other.Edge);
    }
}
