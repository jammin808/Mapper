using System.Globalization;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Drawing;

/// <summary>Counts, lengths and places as a drawing's words write them.</summary>
internal static class Say
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string N(int n) => n.ToString("N0", Inv);

    public static string Count(int n, string one, string many) => N(n) + " " + (n == 1 ? one : many);

    /// <summary>A length in metres to the centimetre, or to the millimetre where a centimetre would say nought.</summary>
    public static string M(double metres) => Plain(metres, Math.Abs(metres) < 0.01 ? 3 : 2);

    public static string Size(Vec3d s) => $"{M(s.X)} × {M(s.Y)} × {M(s.Z)} m";

    /// <summary>A place as a line takes it: metres with a space between.</summary>
    public static string Place(Vec3d p) => $"{Plain(p.X, 2)} {Plain(p.Y, 2)} {Plain(p.Z, 2)}";

    /// <summary>Nought has no sign.</summary>
    private static string Plain(double v, int digits) => (Math.Round(v, digits) + 0.0).ToString("F" + digits.ToString(Inv), Inv);

    /// <summary>The first few of these and how many more.</summary>
    public static string Some(IReadOnlyCollection<string> these, int most = 3) =>
        string.Join(", ", these.Take(most)) + (these.Count > most ? $" and {N(these.Count - most)} more" : "");
}
