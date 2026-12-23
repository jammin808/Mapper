using PlayMap.Core.Content;
using PlayMap.Core.Model;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Render.Engine;

namespace PlayMap.Engine.Tests.Content;

/// <summary>The frame code on a node's own outputs, put up by one line: each output says its own number, the node's tag and the
/// leader's frame, the same on both.</summary>
[Collection("render host")]
public sealed class FrameCodeNodeTests
{
    private const int W = 640;
    private const int H = 180;

    [Fact]
    public async Task OneLinePutsEachOutputsOwnCodeOnIt()
    {
        await using var rig = HostRig.Start(
            HostRig.WithOutputs(HostRig.Screen("op1", SourceRef.Solid("#000000"), W, H), HostRig.Screen("op2", SourceRef.Solid("#000000"), W, H)),
            options: RenderHostOptions.Default with { Windows = false, Engine = new RenderEngineOptions(Dither: false) });
        await rig.Ok("PATTERN pattern.framecode ON ALL");
        var node = FrameCode.NodeTag(rig.Engine.Services.Settings.NodeId);
        Assert.NotEqual(0, node);
        // The rig's clock stands at the leader's 5 s: frame 300 of the show's 60 a second.
        foreach (var (id, output) in ((string, int)[])[("op1", 1), ("op2", 2)])
        {
            var expected = new byte[W * H];
            FrameCode.Paint(expected, W, H, new FrameCodeFields(300, 0, output, node));
            var layout = FrameCode.Layout(W, H);
            var bgra = await rig.ReadUntil(id, px => HostRig.At(px, W, layout.X + 4 * layout.Module, layout.Top).G > 200);
            for (var b = 0; b < FrameCode.Bands; b++)
            {
                var band = layout.Band(b);
                for (var y = band.Y; y < band.Bottom; y++)
                    for (var x = 0; x < W; x++)
                        if (HostRig.At(bgra, W, x, y).G != expected[y * W + x])
                            Assert.Fail($"{id}, pixel {x}, {y}: {HostRig.At(bgra, W, x, y).G}, not {expected[y * W + x]}");
            }
        }
    }
}
