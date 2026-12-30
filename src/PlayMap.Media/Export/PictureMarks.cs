using System.Runtime.InteropServices;

namespace PlayMap.Media.Export;

/// <summary>What every picture given to a file looked like from far away: the mean of each of eight by eight parts of its brightness and four
/// by four of each of its two colours, in the file's own ten bits, 192 bytes a picture. An encoder loses detail and keeps these, so a picture
/// read back that has others is another picture, or was made or is read by another matrix or range.</summary>
internal sealed class PictureMarks(int width, int height)
{
    private const int Bright = 8, Colour = 4, Each = Bright * Bright + 2 * Colour * Colour;

    /// <summary>The most one part's mean may be off by, of 1023: twice what the encoder was measured to move one at the export's
    /// quality, 16, by a picture that turns from black to white and back at every frame.</summary>
    internal const int Most = 32;

    private readonly List<ushort> _marks = [];
    private readonly ushort[] _back = new ushort[Each];

    /// <summary>Keeps the next picture's.</summary>
    /// <param name="planes">Its three planes, 4:2:0, 16 bits a sample, rows tight.</param>
    public void Add(ReadOnlySpan<byte> planes)
    {
        Of(planes, _back);
        _marks.AddRange(_back);
    }

    /// <summary>How far the furthest part of a picture read back is from the one given there.</summary>
    public int Off(long index, ReadOnlySpan<byte> planes)
    {
        Of(planes, _back);
        var given = CollectionsMarshal.AsSpan(_marks).Slice(checked((int)index * Each), Each);
        var off = 0;
        for (var i = 0; i < Each; i++)
            off = Math.Max(off, Math.Abs(given[i] - _back[i]));
        return off;
    }

    private void Of(ReadOnlySpan<byte> planes, Span<ushort> into)
    {
        var samples = MemoryMarshal.Cast<byte, ushort>(planes);
        var (w, h, parts) = (width, height, Bright);
        for (var plane = 0; plane < 3; plane++)
        {
            for (var part = 0; part < parts * parts; part++)
            {
                var (left, right) = (part % parts * w / parts, Math.Max(part % parts * w / parts + 1, (part % parts + 1) * w / parts));
                var (top, bottom) = (part / parts * h / parts, Math.Max(part / parts * h / parts + 1, (part / parts + 1) * h / parts));
                long sum = 0;
                for (var y = top; y < bottom; y++)
                    foreach (var sample in samples.Slice(y * w + left, right - left))
                        sum += sample;
                var count = (long)(right - left) * (bottom - top);
                into[part] = (ushort)((sum + count / 2) / count);
            }
            into = into[(parts * parts)..];
            samples = samples[(w * h)..];
            (w, h, parts) = (width / 2, height / 2, Colour);
        }
    }
}
