using System.Runtime.Versioning;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;

namespace PlayMap.Bench.Present;

/// <summary>The display every path of a run draws on: the n-th display DXGI lists (adapters in order, then each adapter's
/// displays) or the one at a rectangle of the desktop, that rectangle in real pixels and the adapter that drives it.</summary>
[SupportedOSPlatform("windows10.0.19043")]
internal sealed record BenchDisplay(int Index, string Name, uint Adapter, string AdapterName, int X, int Y, int Width, int Height)
{
    /// <summary>The index of a display found by its rectangle: no list's number, so nothing falls back to a display by its number.</summary>
    private const int ByRectangle = int.MaxValue;

    /// <summary>The n-th display DXGI lists.</summary>
    public static BenchDisplay Find(int index)
    {
        var shown = All();
        return index < shown.Count
            ? shown[index]
            : throw new InvalidOperationException($"no display {index}: this machine lists {shown.Count}");
    }

    /// <summary>The one display whose desktop rectangle is <paramref name="rectangle"/> (x, y, width, height); none, or two that show
    /// the same place, is refused.</summary>
    public static BenchDisplay At(int[] rectangle)
    {
        var shown = All();
        var place = DisplayMatch.Find([.. shown.Select(d => new[] { d.X, d.Y, d.Width, d.Height })], rectangle);
        return place switch
        {
            DisplayMatch.None => throw new InvalidOperationException($"no display is at {string.Join(',', rectangle)}"),
            DisplayMatch.Several => throw new InvalidOperationException($"more than one display is at {string.Join(',', rectangle)}"),
            _ => shown[place] with { Index = ByRectangle },
        };
    }

    /// <summary>Which display it is, for the record: by its number, or by its place alone.</summary>
    public string Words => Index == ByRectangle ? $"display {Name}" : $"display {Index} {Name}";

    private static unsafe List<BenchDisplay> All()
    {
        IDXGIFactory6* factory = null;
        try
        {
            if (FAILED(CreateDXGIFactory2(0, __uuidof<IDXGIFactory6>(), (void**)&factory)))
                throw new InvalidOperationException("CreateDXGIFactory2 failed: no DXGI on this machine");
            var shown = new List<BenchDisplay>();
            for (uint a = 0; ; a++)
            {
                IDXGIAdapter1* adapter = null;
                if (FAILED(factory->EnumAdapters1(a, &adapter)))
                    break;
                try
                {
                    DXGI_ADAPTER_DESC1 adapterDesc;
                    _ = adapter->GetDesc1(&adapterDesc);
                    for (uint o = 0; ; o++)
                    {
                        IDXGIOutput* output = null;
                        if (FAILED(adapter->EnumOutputs(o, &output)))
                            break;
                        DXGI_OUTPUT_DESC desc;
                        _ = output->GetDesc(&desc);
                        _ = output->Release();
                        var r = desc.DesktopCoordinates;
                        shown.Add(new BenchDisplay(shown.Count, new string((char*)&desc.DeviceName).TrimEnd('\0'), a,
                            new string((char*)&adapterDesc.Description).TrimEnd('\0'), r.left, r.top, r.right - r.left, r.bottom - r.top));
                    }
                }
                finally
                {
                    _ = adapter->Release();
                }
            }
            return shown;
        }
        finally
        {
            if (factory is not null)
                _ = factory->Release();
        }
    }

    /// <summary>The flashing quad: a square an eighth of the display's height, centred at the top, a twentieth of the height down —
    /// where the lab's photodiode sits (L1: top-centre).</summary>
    public RECT Quad
    {
        get
        {
            var side = Math.Max(8, Height / 8);
            var left = (Width - side) / 2;
            var top = Height / 20;
            return new RECT { left = left, top = top, right = left + side, bottom = top + side };
        }
    }
}
