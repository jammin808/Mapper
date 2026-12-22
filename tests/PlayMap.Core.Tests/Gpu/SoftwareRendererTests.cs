using PlayMap.Core.Gpu;
using PlayMap.Core.Machine;

namespace PlayMap.Core.Tests.Gpu;

/// <summary>Which renderers are software rasterisers by name, and what a node drawing on one claims for its process: the default HIGH is
/// NORMAL there and only there, a name nobody listed keeps the default, and a class a person set is claimed as set.</summary>
public sealed class SoftwareRendererTests
{
    [Theory]
    [InlineData("llvmpipe (LLVM 20.1.2, 256 bits)", true)]
    [InlineData("softpipe", true)]
    [InlineData("Google SwiftShader", true)]
    [InlineData("D3D12 (Microsoft Basic Render Driver)", true)]
    [InlineData("Microsoft Direct3D12 (WARP)", true)]
    [InlineData("NVIDIA RTX PRO 4000 Blackwell/PCIe/SSE2", false)]
    [InlineData("AMD Radeon RX 9070 XT", false)]
    [InlineData("Mesa Intel(R) Arc(tm) A770 Graphics (DG2)", false)]
    [InlineData("D3D12 (NVIDIA GeForce RTX 5070 Laptop GPU)", false)]
    [InlineData("A renderer nobody has listed", false)]
    [InlineData("", false)]
    public void TheDefaultClassFollowsTheRenderersName(string renderer, bool software)
    {
        Assert.Equal(software, GpuAdapterInfo.IsSoftwareName(renderer));
        var made = PlatformPolicy.ForRenderer(MachineSettings.Default, GpuAdapterInfo.IsSoftwareName(renderer));
        Assert.Equal(software ? MachineSettings.Default with { Process = "normal" } : MachineSettings.Default, made);
    }

    [Theory]
    [InlineData("HIGH", "high")]
    [InlineData("NORMAL", "normal")]
    public void AClassAPersonSetIsClaimedInSoftwareTooAndThenRefusedAsAlreadyThere(string word, string value)
    {
        Assert.True(PlatformPolicy.TrySet(MachineSettings.Default, "PROCESS", word, false, out var next, out var words, software: true), words);
        Assert.Equal((value, true), (next.Process, next.ProcessChosen));
        Assert.Equal(value, PlatformPolicy.ForRenderer(next, software: true).Process);
        Assert.False(PlatformPolicy.TrySet(next, "PROCESS", word, false, out _, out words, software: true));
        Assert.Equal("The process priority is already " + value, words);
    }

    [Fact]
    public void OnAGpuTheDefaultHighIsStillAlreadyThere()
    {
        Assert.False(PlatformPolicy.TrySet(MachineSettings.Default, "PROCESS", "HIGH", false, out var next, out _));
        Assert.Equal(MachineSettings.Default, next);
    }
}
