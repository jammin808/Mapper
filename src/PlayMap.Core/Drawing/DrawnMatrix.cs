using PlayMap.Core.Geometry;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Drawing;

/// <summary>A place in a drawing as MVR writes it, <c>{u}{v}{w}{o}</c>: a point p of what it places lies at p.X·U + p.Y·V + p.Z·W + O of
/// what it is in. Right-handed, Z up, in millimetres; the axes may turn, stretch, mirror and lean.</summary>
public readonly record struct DrawnMatrix(Vec3d U, Vec3d V, Vec3d W, Vec3d O)
{
    public static readonly DrawnMatrix Identity = new(Vec3d.UnitX, Vec3d.UnitY, Vec3d.UnitZ, Vec3d.Zero);

    /// <summary>How little of a box is left of a unit one, its sides made one long, for the axes to be flat.</summary>
    private const double Flat = 1e-9;

    public Vec3d Apply(Vec3d p) => ApplyDirection(p) + O;

    public Vec3d ApplyDirection(Vec3d d) => U * d.X + V * d.Y + W * d.Z;

    /// <summary>What this places, placed again by <paramref name="outer"/>, which this lies in.</summary>
    public DrawnMatrix In(DrawnMatrix outer) => new(outer.ApplyDirection(U), outer.ApplyDirection(V), outer.ApplyDirection(W), outer.Apply(O));

    /// <summary>True when what is placed comes out as its own mirror image.</summary>
    public bool Mirrors => Vec3d.Dot(Vec3d.Cross(U, V), W) < 0;

    /// <summary>A place in the drawing on the stage, whose zero is the drawing's: metres, Y up, the drawing's north away from the front.</summary>
    public static Vec3d ToStage(Vec3d drawn) => MeshIO.ZUpToYUp(drawn) / 1000;

    /// <summary>Reads a matrix. None is written for one that changes nothing, and an empty one is taken as none; one that is not twelve
    /// finite numbers in four braces, or that makes everything flat, is a fault, said in <paramref name="fault"/> ("" when there is
    /// none).</summary>
    public static DrawnMatrix Read(string? text, out string fault)
    {
        fault = "";
        if (string.IsNullOrWhiteSpace(text))
            return Identity;
        fault = "its matrix is not twelve finite numbers";
        Span<double> v = stackalloc double[12];
        var n = 0;
        var rest = text.AsSpan().Trim();
        while (!rest.IsEmpty)
        {
            var close = rest.IndexOf('}');
            if (rest[0] != '{' || close < 0 || n == 12)
                return Identity;
            var row = 0;
            foreach (var part in rest[1..close].Split(','))
            {
                if (++row > 3 || !MeshIO.TryNumber(rest[1..close][part].Trim(), out v[n]) || !double.IsFinite(v[n]))
                    return Identity;
                n++;
            }
            if (row != 3)
                return Identity;
            rest = rest[(close + 1)..].TrimStart();
        }
        if (n != 12)
            return Identity;
        var m = new DrawnMatrix(new Vec3d(v[0], v[1], v[2]), new Vec3d(v[3], v[4], v[5]), new Vec3d(v[6], v[7], v[8]), new Vec3d(v[9], v[10], v[11]));
        // Asked so that a product past every number, which is none, reads as flat.
        if (!(Math.Abs(Vec3d.Dot(Vec3d.Cross(m.U.Normalized(), m.V.Normalized()), m.W.Normalized())) > Flat))
        {
            fault = "its matrix is flat";
            return Identity;
        }
        fault = "";
        return m;
    }
}
