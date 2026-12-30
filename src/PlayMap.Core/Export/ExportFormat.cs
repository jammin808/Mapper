using System.Collections.Immutable;
using System.Globalization;

namespace PlayMap.Core.Export;

/// <summary>A kind of file an output is made as: the word <c>TO</c> takes for it, its name, and its files' ending.</summary>
public sealed record ExportFormat(string Id, string Name, string Ending)
{
    public static readonly ExportFormat HapQ = new("hap-q", "HAP Q", ".mov");
    public static readonly ExportFormat Av1 = new("av1", "AV1", ".mp4");

    /// <summary>Every kind, the one made when none is asked for first.</summary>
    public static readonly ImmutableArray<ExportFormat> All = [HapQ, Av1];

    /// <summary>The kind of a word; null for a word that names none.</summary>
    public static ExportFormat? Find(string id) => All.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Why a picture of a size has no file of this kind; "" when it has one. AV1's colour is one for each two by two pixels, so its
    /// sides are even; HAP pads its blocks.</summary>
    public string Refusal(int width, int height) => this == Av1 && (width % 2 != 0 || height % 2 != 0)
        ? string.Create(CultureInfo.InvariantCulture, $"AV1 needs even sides, and this picture is {width} × {height}: make it as {HapQ.Name}") : "";
}
