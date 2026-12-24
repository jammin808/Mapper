using System.Globalization;
using System.Text;
using PlayMap.Core.Phone;
using PlayMap.Core.Scan;

namespace PlayMap.Core.Content;

/// <summary>What one frame code says: the show frame (its low 16 bits), the quarter of that frame the picture was drawn for (0–3), the
/// output's number in the show (1–63; 0: a clip or a canvas) and the node's tag (0: none).</summary>
public readonly record struct FrameCodeFields(int Frame, int Quarter, int Output, int Node)
{
    /// <summary>Quarters of a frame counted from the code's wrap: 0 to <see cref="FrameCode.Steps"/> − 1.</summary>
    public int Step => (Frame << 2) | Quarter;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"frame {Frame} quarter {Quarter} output {Output} node {FrameCode.NodeWord(Node)}");
}

/// <summary>Where a frame code's three bands lie in a raster, in whole pixels: <see cref="Module"/> pixels a module, every band the
/// same width and height.</summary>
public readonly record struct FrameCodeLayout(int Module, int X, int BandHeight, int Top, int Middle, int Bottom)
{
    public int BandWidth => Module * FrameCode.Modules;

    /// <summary>Band 0 (top), 1 (middle) or 2 (bottom).</summary>
    public PixelRect Band(int band) => new(X, band switch { 0 => Top, 1 => Middle, _ => Bottom }, BandWidth, BandHeight);
}

/// <summary>
/// The frame code: a picture that says which show frame, which output and which node drew it, on every scan line of three identical
/// bands, so one line is enough to read it and a torn picture shows two whole codes at two heights, never one broken one.
///
/// <para><b>The code</b> is 40 payload bits, most significant first, then a CRC-16 over them: the frame (16 bits, Gray), its quarter (2
/// bits, Gray on its own), the output (6) and the node's tag (16). A whole frame's step changes exactly one payload bit, the wrap
/// included. The quarter tells a held picture (the same quarter again) from a new one drawn close to a frame's boundary, where the
/// plain frame number would read a repeat and then a skip.</para>
///
/// <para><b>On the raster</b> each bit is a pair of modules, itself and its inverse beside it, so a band's mean light never moves with
/// the number and a level is judged against its neighbour, never against the picture. Four whites open the strip and occur nowhere
/// inside it; the two guards are no mirror image of each other, so a reader knows which way round it sees them.</para>
///
/// <para>The check's start value names this layout: a changed layout takes a new one, so a reader refuses a code it does not know. The
/// polynomial catches every set of up to five wrong bits, and nothing here corrects one: correcting is guessing.</para>
/// </summary>
public static class FrameCode
{
    public const string KindId = "pattern.framecode";

    public const int PayloadBits = 40;
    public const int CheckBits = 16;

    /// <summary>The pairs of a strip: one for each bit of the payload and its check.</summary>
    public const int Pairs = PayloadBits + CheckBits;

    /// <summary>The black modules before the start guard and after the stop guard.</summary>
    public const int QuietModules = 4;

    /// <summary>The start guard, left to right: four whites, two blacks.</summary>
    public static ReadOnlySpan<byte> Start => [1, 1, 1, 1, 0, 0];

    /// <summary>The stop guard, left to right: three blacks, two whites.</summary>
    public static ReadOnlySpan<byte> Stop => [0, 0, 0, 1, 1];

    /// <summary>A strip's modules, quiet zones and guards included.</summary>
    public const int Modules = QuietModules + 6 + 2 * Pairs + 5 + QuietModules;

    /// <summary>The first data module, counted from the strip's left edge.</summary>
    public const int FirstPairModule = QuietModules + 6;

    /// <summary>The quarters of a frame a code tells apart before it wraps (65 536 frames: 18.2 minutes at 60 a second).</summary>
    public const int Steps = 1 << 18;

    /// <summary>The largest output number a code carries; an output past it draws words, never a wrapped number.</summary>
    public const int MaxOutput = 63;

    public const int Bands = 3;

    /// <summary>CRC-16/DNP's polynomial: over 40 + 16 bits its codes lie at least six bits apart.</summary>
    public const int Polynomial = 0x3D65;

    /// <summary>The check's start value, which names this layout.</summary>
    public const int Seed = 0x504D;

    /// <summary>The fewest rows a band is read from (neighbouring lines must agree).</summary>
    public const int MinBandRows = 3;

    // ---- the number ------------------------------------------------------------------------------------------

    /// <summary>The quarter of a frame at a show time: floor((seconds × rate + 1e-6) × 4). Multiplying by four is exact in floating
    /// point, so its frame (<c>step &gt;&gt; 2</c>) is always the show frame every other generator counts (floor(seconds × rate + 1e-6)).
    /// Before zero it is zero, as the show frame is.</summary>
    public static long StepAt(double seconds, double frameRate) => (long)Math.Floor((Math.Max(0, seconds) * frameRate + 1e-6) * 4);

    /// <summary>What a picture drawn for a show time says.</summary>
    public static FrameCodeFields At(double seconds, double frameRate, int output, int node) => OfStep(StepAt(seconds, frameRate), output, node);

    public static FrameCodeFields OfStep(long step, int output, int node)
    {
        var s = (int)(step & (Steps - 1));
        return new FrameCodeFields(s >> 2, s & 3, output, node);
    }

    /// <summary>A node's tag: the last four characters of its id when they are hexadecimal (a node's own id is eight), else the low 16
    /// bits of the id's CRC-32. Never 0 for a node with an id: 0 is "none".</summary>
    public static int NodeTag(string? nodeId)
    {
        if (string.IsNullOrEmpty(nodeId))
            return 0;
        if (nodeId.Length >= 4 && int.TryParse(nodeId.AsSpan(nodeId.Length - 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var tag) && tag != 0)
            return tag;
        var hashed = (int)(Crc32.Of(Encoding.UTF8.GetBytes(nodeId)) & 0xFFFF);
        return hashed != 0 ? hashed : 0xFFFF;
    }

    /// <summary>A node's tag as people read it: four hexadecimal digits, or "none".</summary>
    public static string NodeWord(int node) => node == 0 ? "none" : node.ToString("X4", CultureInfo.InvariantCulture);

    // ---- the bits --------------------------------------------------------------------------------------------

    /// <summary>The 40 payload bits. A field outside its range is refused: a code never carries a wrapped number.</summary>
    public static ulong Payload(FrameCodeFields f)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(f.Frame);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(f.Frame, 0xFFFF);
        ArgumentOutOfRangeException.ThrowIfNegative(f.Quarter);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(f.Quarter, 3);
        ArgumentOutOfRangeException.ThrowIfNegative(f.Output);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(f.Output, MaxOutput);
        ArgumentOutOfRangeException.ThrowIfNegative(f.Node);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(f.Node, 0xFFFF);
        return ((ulong)GrayCode.Encode(f.Frame) << 24) | ((ulong)GrayCode.Encode(f.Quarter) << 22) | ((ulong)f.Output << 16) | (uint)f.Node;
    }

    /// <summary>The check over 40 payload bits, most significant first.</summary>
    public static int Check(ulong payload)
    {
        var c = Seed;
        for (var i = PayloadBits - 1; i >= 0; i--)
        {
            var carry = ((c >> 15) ^ (int)(payload >> i)) & 1;
            c = (c << 1) & 0xFFFF;
            if (carry != 0)
                c ^= Polynomial;
        }
        return c;
    }

    /// <summary>The 56 bits a strip carries: the payload, then its check.</summary>
    public static ulong Code(FrameCodeFields f)
    {
        var payload = Payload(f);
        return (payload << CheckBits) | (uint)Check(payload);
    }

    /// <summary>What 56 bits say; false when their check is wrong.</summary>
    public static bool TryDecode(ulong code, out FrameCodeFields fields)
    {
        var payload = code >> CheckBits;
        fields = default;
        if (payload >> PayloadBits != 0 || Check(payload) != (int)(code & 0xFFFF))
            return false;
        fields = new FrameCodeFields(GrayCode.Decode((int)(payload >> 24)), GrayCode.Decode((int)(payload >> 22) & 3), (int)(payload >> 16) & 63, (int)(payload & 0xFFFF));
        return true;
    }

    /// <summary>A strip's modules, left to right: 1 white, 0 black (<see cref="Modules"/> of them).</summary>
    public static void Strip(FrameCodeFields f, Span<byte> into)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(into.Length, Modules);
        into = into[..Modules];
        into.Clear();
        Start.CopyTo(into[QuietModules..]);
        var code = Code(f);
        for (var i = 0; i < Pairs; i++)
        {
            var bit = (byte)((code >> (Pairs - 1 - i)) & 1);
            into[FirstPairModule + 2 * i] = bit;
            into[FirstPairModule + 2 * i + 1] = (byte)(1 - bit);
        }
        Stop.CopyTo(into[(FirstPairModule + 2 * Pairs)..]);
    }

    // ---- the raster ------------------------------------------------------------------------------------------

    /// <summary>Why a raster or an output has no frame code, in words; "" when it has one.</summary>
    public static string Refusal(int width, int height, int output)
    {
        if (ModuleFor(width) < 2)
            return string.Create(CultureInfo.InvariantCulture, $"too narrow for a frame code: {MinWidth} pixels across is the least");
        if (height / 18 < MinBandRows)
            return string.Create(CultureInfo.InvariantCulture, $"too short for a frame code: {18 * MinBandRows} rows is the least");
        return output is < 0 or > MaxOutput
            ? string.Create(CultureInfo.InvariantCulture, $"output {output} is past the frame code's {MaxOutput}")
            : "";
    }

    /// <summary>The narrowest raster with two pixels a module.</summary>
    public const int MinWidth = 292;

    /// <summary>Whole pixels a module at a width: 55 % of the width over the strip's modules; where that is under four, as many as nine
    /// tenths of the width give, up to four.</summary>
    private static int ModuleFor(int width)
    {
        var m = width * 55 / (100 * Modules);
        return m >= 4 ? m : Math.Min(4, width * 90 / (100 * Modules));
    }

    /// <summary>The bands of a raster <see cref="Refusal"/> takes: each an eighteenth of the height, centred across, the top one from 4 %
    /// down, the bottom one ending at 96 %.</summary>
    public static FrameCodeLayout Layout(int width, int height)
    {
        if (Refusal(width, height, 0) is { Length: > 0 } why)
            throw new ArgumentException(why, nameof(width));
        var m = ModuleFor(width);
        var band = height / 18;
        return new FrameCodeLayout(m, (width - m * Modules) / 2, band, height * 4 / 100, (height - band) / 2, height * 96 / 100 - band);
    }

    /// <summary>Paints the three bands into 8-bit grey (rows of <paramref name="width"/> pixels, the rest of the picture left as it
    /// is).</summary>
    public static void Paint(Span<byte> grey, int width, int height, FrameCodeFields f, byte black = 0, byte white = 255)
    {
        var layout = Layout(width, height);
        ArgumentOutOfRangeException.ThrowIfLessThan(grey.Length, width * height);
        Span<byte> strip = stackalloc byte[Modules];
        Strip(f, strip);
        for (var b = 0; b < Bands; b++)
        {
            var rect = layout.Band(b);
            var first = grey.Slice(rect.Y * width + rect.X, rect.Width);
            for (var i = 0; i < Modules; i++)
                first.Slice(i * layout.Module, layout.Module).Fill(strip[i] != 0 ? white : black);
            for (var y = rect.Y + 1; y < rect.Bottom; y++)
                first.CopyTo(grey.Slice(y * width + rect.X, rect.Width));
        }
    }
}
