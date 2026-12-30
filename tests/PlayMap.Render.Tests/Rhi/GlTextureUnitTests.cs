using PlayMap.Core.Gpu;
using PlayMap.Render.Gl;
using Silk.NET.OpenGL;

namespace PlayMap.Render.Tests.Rhi;

/// <summary>A texture the device binds is on the unit asked for and that unit is the active one, whatever drew last and also when the unit
/// held the texture already: new pixels, by each road they take, and a texture's parameters reach that texture and no other.</summary>
[Collection("gpu")]
public sealed class GlTextureUnitTests(BackendFixture backends)
{
    private const int Size = 8;

    private const string FullscreenVs = """
        void main() {
            vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    /// <summary>The first texture on the left half, the second on the right.</summary>
    private const string BothFs = """
        uniform sampler2D uFirst;
        uniform sampler2D uSecond;
        out vec4 oColor;
        void main() {
            ivec2 at = ivec2(gl_FragCoord.xy);
            oColor = at.x < 8 ? texelFetch(uFirst, at, 0) : texelFetch(uSecond, at - ivec2(8, 0), 0);
        }
        """;

    /// <summary>The roads pixels take into a texture.</summary>
    public enum Road
    {
        Memory,
        UnpackBuffer,
        CompressedMemory,
        CompressedUnpackBuffer,
    }

    private static readonly (int R, int G, int B) Red = (255, 0, 0), Green = (0, 255, 0), Blue = (0, 0, 255);

    /// <summary>A whole texture of one colour: RGBA8 pixels, or BC1 blocks whose two end points are the colour.</summary>
    private static byte[] Filled((int R, int G, int B) colour, bool compressed)
    {
        if (!compressed)
            return [.. Enumerable.Repeat(new[] { (byte)colour.R, (byte)colour.G, (byte)colour.B, (byte)255 }, Size * Size).SelectMany(p => p)];
        var end = (ushort)((colour.R >> 3 << 11) | (colour.G >> 2 << 5) | (colour.B >> 3));
        return [.. Enumerable.Repeat(new[] { (byte)end, (byte)(end >> 8), (byte)end, (byte)(end >> 8), (byte)0, (byte)0, (byte)0, (byte)0 }, Size / 4 * (Size / 4)).SelectMany(b => b)];
    }

    private static unsafe void Upload(GlDevice device, GpuTexture texture, Road road, (int R, int G, int B) colour)
    {
        var bytes = Filled(colour, road is Road.CompressedMemory or Road.CompressedUnpackBuffer);
        fixed (byte* p = bytes)
        {
            switch (road)
            {
                case Road.Memory:
                    device.Upload(texture, bytes, UploadFormat.Rgba8);
                    break;
                case Road.UnpackBuffer:
                    Assert.True(device.Backend.Uploads.TryUpload(texture, (nint)p, Size * 4, Size * 4, Size, UploadFormat.Rgba8, out _));
                    break;
                case Road.CompressedMemory:
                    device.UploadCompressed(texture, (nint)p, bytes.Length);
                    break;
                default:
                    Assert.True(device.Backend.Uploads.TryUploadCompressed(texture, (nint)p, bytes.Length, out _));
                    break;
            }
        }
    }

    /// <summary>Draws both textures, the first from unit 0 and the second from unit 1, and answers a pixel of each: unit 1's bind, when it
    /// made one, is the draw's last. The device is the whole collection's, so the draw sets all the state it needs.</summary>
    private static ((int R, int G, int B) First, (int R, int G, int B) Second) Draw(GlDevice device, ShaderProgram both, RenderTarget target, GpuTexture first, GpuTexture second)
    {
        device.BindTarget(target);
        device.SetBlend(BlendMode.Opaque);
        device.SetDepth(false, false);
        device.SetCull(CullMode.None);
        device.SetWireframe(false);
        device.UseProgram(both);
        device.BindSampler(both, "uFirst", 0, first);
        device.BindSampler(both, "uSecond", 1, second);
        device.DrawFullscreen(both);
        var bgra = Pixels.Read(device.Backend, target);
        return (Pixels.At(bgra, Size * 2, 3, 3), Pixels.At(bgra, Size * 2, Size + 3, 3));
    }

    [Theory]
    [InlineData(Road.Memory)]
    [InlineData(Road.UnpackBuffer)]
    [InlineData(Road.CompressedMemory)]
    [InlineData(Road.CompressedUnpackBuffer)]
    public void NewPixelsGoToTheirTextureWhateverUnitTheLastDrawLeftActive(Road road) => backends.RunGl(c =>
    {
        var device = c.Device;
        var compressed = road is Road.CompressedMemory or Road.CompressedUnpackBuffer;
        Assert.True(!compressed || device.Caps.Dxt1, "this GL samples no BC1: the compressed roads cannot be drawn here");
        GpuTexture Make() => compressed ? device.CreateCompressedTexture(Size, Size, TextureFormat.Bc1) : device.CreateTexture(Size, Size, TextureFormat.Rgba8, TextureFilter.Nearest);
        using var first = Make();
        using var second = Make();
        using var target = device.CreateRenderTarget(Size * 2, Size, TextureFormat.Rgba8);
        using var both = device.CreateProgram("both", FullscreenVs, BothFs);
        Upload(device, first, road, Red);
        Upload(device, second, road, Blue);
        Assert.Equal((Red, Blue), Draw(device, both, target, first, second));

        // Unit 0 still holds the first texture and unit 1, the last draw's, is the active one.
        foreach (var colour in new[] { Green, Red, Green })
        {
            Upload(device, first, road, colour);
            Assert.Equal((colour, Blue), Draw(device, both, target, first, second));
        }
        Assert.Empty(device.TakeErrors());
    });

    [Fact]
    public void ATexturesSwizzleIsItsOwnWhateverUnitTheLastDrawLeftActive() => backends.RunGl(c =>
    {
        var device = c.Device;
        using var grey = device.CreateTexture(Size, Size, TextureFormat.R8, TextureFilter.Nearest);
        using var second = device.CreateTexture(Size, Size, TextureFormat.Rgba8, TextureFilter.Nearest);
        using var target = device.CreateRenderTarget(Size * 2, Size, TextureFormat.Rgba8);
        using var both = device.CreateProgram("both", FullscreenVs, BothFs);
        device.Upload(grey, Enumerable.Repeat((byte)200, Size * Size).ToArray(), UploadFormat.R8);
        Upload(device, second, Road.Memory, Blue);
        Assert.Equal(((200, 0, 0), Blue), Draw(device, both, target, grey, second));
        device.SetGraySwizzle(grey);
        Assert.Equal(((200, 200, 200), Blue), Draw(device, both, target, grey, second));
        Assert.Empty(device.TakeErrors());
    });

    [Fact]
    public void AUnitAskedForIsTheActiveOneAlsoWhenItHeldTheTexture() => backends.RunGl(c =>
    {
        var device = c.Device;
        using var first = device.CreateTexture(Size, Size, TextureFormat.Rgba8);
        using var second = device.CreateTexture(Size, Size, TextureFormat.Rgba8);
        foreach (var (unit, texture) in new[] { (0, first), (1, second), (0, first), (0, first), (1, second), (0, first) })
        {
            device.BindTexture(unit, texture);
            Assert.Equal((int)GLEnum.Texture0 + unit, device.Gl.GetInteger(GLEnum.ActiveTexture));
            Assert.Equal((int)texture.Id, device.Gl.GetInteger(GLEnum.TextureBinding2D));
        }
        Assert.Empty(device.TakeErrors());
    });
}
