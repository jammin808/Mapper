using System.Globalization;
using PlayMap.Core.Content;
using PlayMap.Core.Gpu;
using PlayMap.Render.Engine;

namespace PlayMap.Render.Generators;

/// <summary>The frame code (<see cref="FrameCode"/>): one texel a module, uploaded when the quarter of a frame changes and stretched by
/// the nearest texel over the three bands in whole pixels, so each module is exactly black or white; between the bands the same
/// numbers in digits, for people. The number is the leader's show frame whatever the generator's origin. A raster too small for it,
/// or an output past its numbers, says so in words and draws no strip. Allocates nothing once its digits are drawn.</summary>
internal sealed class FrameCodeGenerator : ShaderGenerator
{
    private static readonly DrawState Quads = FrameLists.Quads(BlendMode.Normal);

    private readonly string _refusal;
    private readonly FrameCodeLayout _layout;
    private readonly GpuTexture? _strip;
    private readonly byte[] _modules = new byte[FrameCode.Modules];
    private readonly byte[] _texels = new byte[FrameCode.Modules * 4];
    private readonly TextOverlay[] _digits;
    private readonly TextOverlay _who;
    private int _step = -1;
    private int _advance;

    public FrameCodeGenerator(RenderServices services, GeneratorKind kind, int width, int height, GeneratorContext context)
        : base(services, kind, width, height, context, TextureFormat.Rgba8)
    {
        _refusal = FrameCode.Refusal(width, height, context.Number);
        _who = new TextOverlay(services);
        _digits = _refusal.Length > 0 ? [] : [.. Enumerable.Range(0, 10).Select(_ => new TextOverlay(services))];
        if (_refusal.Length > 0)
            return;
        _layout = FrameCode.Layout(width, height);
        _strip = Device.CreateTexture(new TextureDesc(FrameCode.Modules, 1, TextureFormat.Rgba8, FrameLists.Uploaded, TextureFilter.Nearest));
    }

    /// <summary>A refusal is a still picture.</summary>
    public override bool Animated => _refusal.Length == 0;

    public override string Words => _refusal;

    protected override void Draw(in GeneratorFrame frame)
    {
        if (_strip is null)
        {
            DrawRefusal();
            return;
        }
        var fields = FrameCode.At(frame.Seconds, frame.FrameRate, Context.Number, Context.Node);
        var list = List;
        if (fields.Step != _step)
        {
            _step = fields.Step;
            FrameCode.Strip(fields, _modules);
            for (var i = 0; i < _modules.Length; i++)
                _texels.AsSpan(i * 4, 4).Fill(_modules[i] != 0 ? (byte)255 : (byte)0);
            // Black is opaque too.
            for (var i = 3; i < _texels.Length; i += 4)
                _texels[i] = 255;
            list.Upload(_strip, _texels, UploadFormat.Rgba8);
        }
        using (list.Pass(Target, PassDesc.ClearBlack))
        {
            for (var b = 0; b < FrameCode.Bands; b++)
            {
                var r = _layout.Band(b);
                Services.DrawQuad(list, Target, _strip, r.X, r.Y, r.Width, r.Height, 0, 1f, in Quads);
            }
        }
        DrawDigits(fields.Frame);
    }

    /// <summary>The frame between the first two bands, the output and the node between the last two, each inside its gap.</summary>
    private void DrawDigits(int frame)
    {
        var gap = _layout.Middle - _layout.Top - _layout.BandHeight;
        if (_advance == 0)
        {
            var size = Math.Min(Math.Min(gap * 0.55f, Width * 0.12f), Fit(gap));
            for (var d = 0; d < _digits.Length; d++)
            {
                _digits[d].Set(d.ToString(CultureInfo.InvariantCulture), size, chip: false);
                _advance = Math.Max(_advance, _digits[d].Width);
            }
            _who.Set((Context.Number > 0 ? string.Create(CultureInfo.InvariantCulture, $"OUTPUT {Context.Number}") : "NO OUTPUT")
                + " · " + (Context.Node > 0 ? "NODE " + FrameCode.NodeWord(Context.Node) : "NO NODE"),
                Math.Min(Math.Min(gap * 0.3f, Width * 0.05f), Fit(gap)), chip: false);
        }
        var x = (Width + 5 * _advance) / 2f;
        for (var i = 0; i < 5; i++, frame /= 10)
        {
            var digit = _digits[frame % 10];
            x -= _advance;
            digit.Draw(Target, x + (_advance - digit.Width) / 2f, _layout.Top + _layout.BandHeight + (gap - digit.Height) / 2f);
        }
        var below = _layout.Middle + _layout.BandHeight;
        _who.Draw(Target, (Width - _who.Width) / 2f, below + (_layout.Bottom - below - _who.Height) / 2f);
    }

    /// <summary>The largest text whose box (a line and a quarter, two pixels above and below) stays inside a gap.</summary>
    private static float Fit(int gap) => (gap - 6) / 1.25f;

    private void DrawRefusal()
    {
        using (List.Pass(Target, PassDesc.ClearBlack))
        {
            // Cleared; the words go over it.
        }
        var size = Math.Clamp(Height * 0.1f, 8, 80);
        _who.Set(_refusal, size, chip: false);
        if (_who.Width > Width * 0.95f)
            _who.Set(_refusal, Math.Max(4, size * Width * 0.95f / _who.Width), chip: false);
        _who.Draw(Target, (Width - _who.Width) / 2f, (Height - _who.Height) / 2f);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _strip?.Dispose();
            _who.Dispose();
            foreach (var d in _digits)
                d.Dispose();
        }
        base.Dispose(disposing);
    }
}
