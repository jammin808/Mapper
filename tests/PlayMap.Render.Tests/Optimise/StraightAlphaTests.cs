using PlayMap.Core.Geometry;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Render.Engine;
using PlayMap.Render.Hap;

namespace PlayMap.Render.Tests.Optimise;

/// <summary>A picture with straight alpha in the two HAP layouts that have it, laid over black, white and a blue: what comes out is the colour
/// by its alpha and the ground by the rest, once. Its blocks are written here, each of one colour and one alpha, so what the GPU samples is
/// known to the level.</summary>
[Collection("gpu")]
public class StraightAlphaTests(BackendFixture backends)
{
    private const int W = 64;
    private const int H = 32;
    private const int Across = W / 4;
    private const int Down = H / 4;
    private static readonly (string Hex, int R, int G, int B)[] Grounds = [("#000000", 0, 0, 0), ("#FFFFFF", 255, 255, 255), ("#0078FF", 0, 0x78, 0xFF)];
    private static readonly byte[] Alphas = [0, 1, 51, 128, 204, 254, 255];

    private static (int R, int G, int B, byte A) Block(int n) => (n * 37 % 256, n * 91 % 256, 255 - n * 53 % 256, Alphas[n % Alphas.Length]);

    /// <summary>One colour in 5, 6 and 5 bits, and the levels a sampler reads it as.</summary>
    private static (int R, int G, int B) Colour(Span<byte> block, int r, int g, int b)
    {
        var (r5, g6, b5) = ((r * 31 + 127) / 255, (g * 63 + 127) / 255, (b * 31 + 127) / 255);
        var c = r5 << 11 | g6 << 5 | b5;
        (block[0], block[1], block[2], block[3]) = ((byte)c, (byte)(c >> 8), (byte)c, (byte)(c >> 8));
        return (r5 << 3 | r5 >> 2, g6 << 2 | g6 >> 4, b5 << 3 | b5 >> 2);
    }

    private static (byte[] First, byte[]? Second, (int R, int G, int B)[] Sampled) Picture(PixelLayout layout)
    {
        var first = new byte[Across * Down * 16];
        var second = layout == PixelLayout.Bc3YCoCgBc4 ? new byte[Across * Down * 8] : null;
        var sampled = new (int R, int G, int B)[Across * Down];
        for (var n = 0; n < sampled.Length; n++)
        {
            var (r, g, b, a) = Block(n);
            var block = first.AsSpan(n * 16, 16);
            if (second is null)
            {
                (block[0], block[1]) = (a, a);
                sampled[n] = Colour(block[8..], r, g, b);
                continue;
            }
            (block[0], block[1]) = ((byte)((r + 2 * g + b + 2) / 4), (byte)((r + 2 * g + b + 2) / 4));
            var (co, cg, scale) = Colour(block[8..], 128 + (r - b) / 2, 128 + (2 * g - r - b) / 4, 0);
            var (x, y, z) = HapPass.YCoCgToRgb(co / 255f, cg / 255f, scale / 255f, block[0] / 255f);
            sampled[n] = ((int)MathF.Round(x * 255), (int)MathF.Round(y * 255), (int)MathF.Round(z * 255));
            (second[n * 8], second[n * 8 + 1]) = (a, a);
        }
        return (first, second, sampled);
    }

    [Theory]
    [InlineData(PixelLayout.Bc3)]
    [InlineData(PixelLayout.Bc3YCoCgBc4)]
    public void AVersionsAlphaIsStraightOverEveryGround(PixelLayout layout)
    {
        var (first, second, sampled) = Picture(layout);
        foreach (var ground in Grounds)
        {
            var canvas = new Canvas("cv1", "Canvas", W, H, ground.Hex, [new Layer("ly1", "Title", SourceRef.Media("md1"), new RectD(0, 0, W, H), 1, LayerBlend.Normal, true)]);
            var output = Scene.SourceOutput("op1", SourceRef.Canvas("cv1"), W, H) with { Mode = OutputMode.Canvas };
            var sources = new FuncSources((_, _) => second is null
                ? new ArrayLease(layout, W, H, 1, ColorMatrix.Bt709, ColorRange.Full, (first, Across * 16, Across, Down))
                : new ArrayLease(layout, W, H, 1, ColorMatrix.Bt709, ColorRange.Full, (first, Across * 16, Across, Down), (second, Across * 8, Across, Down)));
            var px = backends.Run(leg =>
            {
                using var engine = new RenderEngine(leg.Device, new RenderEngineOptions(GpuTiming: false));
                engine.Render(Scene.Inputs(Scene.Project([], [output], [canvas]), sources: sources));
                var read = new byte[W * H * 4];
                Assert.True(engine.ReadOutput("op1", read));
                Assert.Empty(leg.TakeErrors());
                return read;
            });
            for (var n = 0; n < sampled.Length; n++)
            {
                var (c, a) = (sampled[n], Block(n).A);
                Pixels.Near((Mix(c.R, ground.R, a), Mix(c.G, ground.G, a), Mix(c.B, ground.B, a)), Pixels.At(px, W, n % Across * 4 + 1, n / Across * 4 + 2), 1,
                    $"{layout} over {ground.Hex}, block {n} of alpha {a}");
            }
        }
    }

    private static int Mix(int colour, int ground, int alpha) => (int)Math.Round((colour * alpha + ground * (255 - alpha)) / 255.0);
}
