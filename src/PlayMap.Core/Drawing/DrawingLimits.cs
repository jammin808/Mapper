namespace PlayMap.Core.Drawing;

/// <summary>What a drawing is held to, far above what a real stage needs: each is a guard against a hostile or damaged file. The sizes an
/// archive declares are never trusted; what is unpacked is counted as it unpacks, and what is placed as it is placed.</summary>
public sealed record DrawingLimits
{
    public static readonly DrawingLimits Default = new();

    /// <summary>The archive on disk, in bytes.</summary>
    public long FileBytes { get; init; } = 512L << 20;

    public int Entries { get; init; } = 20_000;

    /// <summary>One entry unpacked, in bytes.</summary>
    public long EntryBytes { get; init; } = 256L << 20;

    /// <summary>Every entry read, unpacked, in bytes, each counted once however often it is read.</summary>
    public long AllBytes { get; init; } = 2L << 30;

    /// <summary>All that is unpacked, in bytes, an entry counted each time: one that many shapes name costs as much for each of
    /// them. Past <see cref="AllBytes"/>, as a piece is measured before it is built and a shape no longer kept is read again.</summary>
    public long WorkBytes { get; init; } = 8L << 30;

    /// <summary>The scene's XML, and the archive's list of what it holds, in bytes.</summary>
    public long SceneBytes { get; init; } = 64L << 20;

    /// <summary>One tag of the XML with all its attributes, or one text, in bytes: each is read in one step, which nothing stops.</summary>
    public int StepBytes { get; init; } = 4 << 20;

    /// <summary>How deep the XML's elements lie in each other.</summary>
    public int Levels { get; init; } = 64;

    public int Elements { get; init; } = 1_000_000;

    /// <summary>What a proposal lists: layers, screens, objects and projectors in all. They are told against the stage anew after each edit of
    /// it, so their number is what a held drawing costs the node; an element costs its file next to nothing.</summary>
    public int Listed { get; init; } = 10_000;

    /// <summary>The nodes with nothing to take in that are kept by their UUID, for as long as a proposal is held, so that what came from one is
    /// not told as gone: trusses, supports, fixtures, focus points and projectors, and screens and objects with no shape.</summary>
    public int Bare { get; init; } = 100_000;

    /// <summary>How deep symbols lie in each other.</summary>
    public int SymbolLevels { get; init; } = 16;

    /// <summary>Shapes placed and symbols opened, counted together.</summary>
    public int Placed { get; init; } = 50_000;

    /// <summary>The triangles of one surface.</summary>
    public long SurfaceTriangles { get; init; } = 5_000_000;

    /// <summary>The triangles of the drawing, a shape counted each time it is placed.</summary>
    public long DrawingTriangles { get; init; } = 20_000_000;

    /// <summary>A surface of more triangles than this is reduced to it, as a survey's is.</summary>
    public int KeptTriangles { get; init; } = 400_000;

    /// <summary>How far reducing moves the surface at most, in metres.</summary>
    public double KeptErrorM { get; init; } = 0.005;

    /// <summary>How large a piece is, and how far from the drawing's zero it reaches, in metres.</summary>
    public double ReachM { get; init; } = 2000;
}

/// <summary>The whole drawing is refused, and not one piece of it: a fault in the archive or the scene, or more than is taken.</summary>
public sealed class DrawingRefusedException : FormatException
{
    public DrawingRefusedException()
    {
    }

    public DrawingRefusedException(string message)
        : base(message)
    {
    }

    public DrawingRefusedException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>A drawing's own words, carried in ours.</summary>
internal static class DrawingWords
{
    /// <summary>A name out of a drawing: at most <paramref name="most"/> characters, with no control or format character (which could
    /// turn a line about) and no half of a pair.</summary>
    public static string Shown(string name, int most = 80)
    {
        var clean = new System.Text.StringBuilder();
        foreach (var rune in name.EnumerateRunes())
        {
            if (clean.Length + rune.Utf16SequenceLength > most)
                return clean.Append('…').ToString();
            var kind = System.Text.Rune.GetUnicodeCategory(rune);
            clean.Append(kind is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator ? "?" : rune.ToString());
        }
        return clean.ToString();
    }
}
