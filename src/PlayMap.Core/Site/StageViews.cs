using System.Collections.Immutable;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Site;

/// <summary>Which picture of the stage: flat from the front, from the audience's right and above, or from a seat in the audience.</summary>
public enum StageView
{
    Front,
    Oblique,
    Audience,
}

/// <summary>A surface's box in the world (metres, +Y up), and whether it shows something: a screen decides what is framed.</summary>
public readonly record struct StageBox(Vec3d Min, Vec3d Max, bool Screen)
{
    /// <summary>The longest of its two horizontal sides.</summary>
    public double Across => Math.Max(Max.X - Min.X, Max.Z - Min.Z);

    /// <summary>True when every number of it is one, and none is farther out than a stage on this planet can be.</summary>
    public bool IsSomewhere => IsNear(Min) && IsNear(Max);

    private static bool IsNear(Vec3d p) => Math.Abs(p.X) <= FarthestM && Math.Abs(p.Y) <= FarthestM && Math.Abs(p.Z) <= FarthestM;

    private const double FarthestM = 1e7;

    /// <summary>The box of what a surface draws of its mesh, where it stands: all of it, or the triangles the surface lists. Null when that is
    /// nothing.</summary>
    public static StageBox? Of(Surface surface, MeshData mesh)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(mesh);
        if (mesh.TriangleCount == 0)
            return null;
        if (surface.Faces.IsDefaultOrEmpty)
        {
            var (least, most) = mesh.Bounds();
            return Of(surface, least, most);
        }
        (Vec3d Min, Vec3d Max)? held = null;
        foreach (var face in surface.Faces)
        {
            if (face < 0 || face >= mesh.TriangleCount)
                continue;
            for (var i = 0; i < 3; i++)
            {
                var p = mesh.Position((int)mesh.Indices[face * 3 + i]);
                held = held is var (min, max) ? (Vec3d.Min(min, p), Vec3d.Max(max, p)) : (p, p);
            }
        }
        return held is { } h ? Of(surface, h.Min, h.Max) : null;
    }

    /// <summary>The box of a surface whose mesh has the bounds given, where the surface stands.</summary>
    public static StageBox Of(Surface surface, Vec3d min, Vec3d max)
    {
        ArgumentNullException.ThrowIfNull(surface);
        var at = surface.Transform;
        var (lo, hi) = (at.Apply(min), at.Apply(min));
        foreach (var corner in StageViews.Corners(min, max))
        {
            var p = at.Apply(corner);
            (lo, hi) = (Vec3d.Min(lo, p), Vec3d.Max(hi, p));
        }
        return new StageBox(lo, hi, StageViews.IsScreen(surface));
    }
}

/// <summary>Where a picture of the stage is taken from.</summary>
/// <param name="NearM">Nothing nearer to the eye than this is drawn; 0 for no such cut.</param>
/// <param name="ViewpointId">The stage's own viewpoint it is taken from, or null when it was worked out.</param>
public sealed record StageCamera(StageView View, Intrinsics Intrinsics, Pose Pose, double NearM, string? ViewpointId);

/// <summary>What the pictures of a stage frame, which side of it is its front, and the three cameras.</summary>
/// <param name="Front">The side the audience is on, as the pictures' words say it: "+Z", "-Z", "+X" or "-X".</param>
/// <param name="Towards">The same as a direction.</param>
/// <param name="Rigged">The frame and the stage's rigging over it: what the cameras that were worked out hold.</param>
public sealed record StageCameras(StageBox Frame, string Front, Vec3d Towards, StageBox Rigged, StageCamera FromFront, StageCamera FromOblique,
    StageCamera FromAudience)
{
    public StageCamera Of(StageView view) => view switch
    {
        StageView.Front => FromFront,
        StageView.Oblique => FromOblique,
        _ => FromAudience,
    };
}

/// <summary>The cameras of the pictures of the stage, from the boxes of what is drawn and, where there is one, a viewpoint.
///
/// <para><b>The frame.</b> The surfaces that show something, and of the others those that stand near them (<see cref="NearOf"/>): one
/// whose longest horizontal side is at most <see cref="FrameAcross"/> times theirs and whose top is no higher above the floor than
/// <see cref="FrameTop"/> times theirs, and a deck, which may be <see cref="DeckAcross"/> times as wide while its top is no higher than
/// their lowest quarter and off the floor. The deck and the lectern are in it; the hall, its floor, the roof and the bar at the far end are not. With
/// nothing shown, all of it. It goes down to the floor, which is at 0 or at its own lowest point under that, and at its own lowest point
/// too where that is far over 0 (<see cref="RaisedM"/>), as it is in a model measured from the street. The frame decides where a camera stands and never
/// what is drawn.</para>
///
/// <para><b>The rigging.</b> The cameras hold also what stands or hangs over the frame and is not the building's (<see cref="IsRigging"/>):
/// its towers and trusses, wholly within the frame's own ground and a little round it, and at the most twice as high.</para>
///
/// <para><b>The front</b> is +Z, or with a viewpoint the side of the frame it stands on.</para>
///
/// <para><b>The cameras.</b> FRONT and OBLIQUE stand at the nearest point from which every corner of the frame is inside the picture by
/// <see cref="Margin"/> of its half; AUDIENCE is the viewpoint's own eye and lens, or a seat in front of the frame that holds it. A camera
/// that was worked out draws nothing nearer than <see cref="ClearM"/> in front of the frame's nearest corner, so a wall between it and the
/// stage is cut away; a viewpoint is a person's own eye and has no such cut.</para></summary>
public static class StageViews
{
    /// <summary>The size of every picture of the stage.</summary>
    public const int Width = 1920;
    public const int Height = 1080;

    /// <summary>What is left free round the frame, as a part of half the picture.</summary>
    public const double Margin = 0.08;

    public const double FrameAcross = 2.5;
    public const double FrameTop = 1.25;
    public const double DeckAcross = 5;
    public const double RiggingTop = 2;

    /// <summary>How far over 0 the lowest of what is framed stands, at the least, for the floor to be there: as much as one and a half times
    /// its height too, so screens flown over a floor nobody drew still have it at 0.</summary>
    public const double RaisedM = 8;

    /// <summary>What is left in front of the frame's nearest corner by a camera's near cut.</summary>
    public const double ClearM = 0.25;

    /// <summary>The nearest a computed eye comes to the frame, so the cut in front of the frame is in front of the eye.</summary>
    private const double NearestM = 0.3;

    /// <summary>The top of a surface that is more than the floor itself.</summary>
    private const double OffTheFloorM = 0.1;

    /// <summary>How many times as far a projector may put the eye.</summary>
    private const double FurtherFor = 3;

    private const double FrontDegrees = 12;
    private const double ObliqueDegrees = 40;
    private const double ObliqueRound = 35;
    private const double ObliqueUp = 20;
    private const double AudienceLeast = 1;
    private const double AudienceMost = 75;
    private const double EyeM = 1.7;

    /// <summary>A surface shows something when it has content, or is said to be a screen (a drawing's screens have no content yet).</summary>
    public static bool IsScreen(Surface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return !surface.Content.Source.IsNone || surface.Tags.Contains("screen", StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The three cameras for the surfaces drawn; null when no box of them is one. FRONT and OBLIQUE hold the points of
    /// <paramref name="with"/> too (the projectors), but for those that would put the eye farther than <see cref="FurtherFor"/> times as
    /// far; what they cut away is the same with them and without.</summary>
    public static StageCameras? Of(IReadOnlyList<StageBox> drawn, Viewpoint? viewpoint = null, IReadOnlyList<Vec3d>? with = null)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        if (Frame(drawn) is not { } frame)
            return null;
        var eye = viewpoint is { } v && IsUsable(v) ? v : null;
        var centre = (frame.Min + frame.Max) * 0.5;
        var (front, words) = FrontOf(eye is null ? Vec3d.UnitZ : eye.Pose.Position - centre);
        var side = Vec3d.Cross(Vec3d.UnitY, front);
        var (round, up) = (Radians(ObliqueRound), Radians(ObliqueUp));
        var oblique = (front * Math.Cos(round) + side * Math.Sin(round)) * Math.Cos(up) + Vec3d.UnitY * Math.Sin(up);
        var rigged = frame;
        foreach (var box in drawn)
            if (box.IsSomewhere && IsRigging(box, frame))
                rigged = Around(rigged, box);
        return new StageCameras(frame, words, front, rigged,
            Nearest(StageView.Front, rigged, front, FrontDegrees, with ?? []),
            Nearest(StageView.Oblique, rigged, oblique, ObliqueDegrees, with ?? []),
            eye is null ? Seat(rigged, front) : new StageCamera(StageView.Audience, Fitted(eye.Intrinsics), eye.Pose, 0, eye.Id));
    }

    /// <summary>What the pictures frame, down to the floor; null when there is nothing.</summary>
    public static StageBox? Frame(IReadOnlyList<StageBox> drawn)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        StageBox? shown = null;
        foreach (var box in drawn)
            if (box.Screen && box.IsSomewhere)
                shown = Around(shown, box);
        var frame = shown;
        foreach (var box in drawn)
        {
            if (!box.IsSomewhere || (shown is { } s && !Belongs(box, s)))
                continue;
            frame = Around(frame, box);
        }
        if (frame is not { } f)
            return null;
        var raised = f.Min.Y > Math.Max(RaisedM, 1.5 * (f.Max.Y - f.Min.Y));
        return raised ? f : f with { Min = f.Min with { Y = Math.Min(0, f.Min.Y) } };
    }

    /// <summary>Whether a surface that shows nothing is part of what the screens stand in, or the building round them. Heights are from the
    /// floor under the screens.</summary>
    private static bool Belongs(StageBox box, StageBox shown)
    {
        if (Apart(box, shown) > NearOf(shown))
            return false;
        var floor = Math.Min(0, shown.Min.Y);
        var deck = box.Max.Y > floor + OffTheFloorM && box.Max.Y <= shown.Min.Y + (shown.Max.Y - shown.Min.Y) / 4;
        return box.Across <= (deck ? DeckAcross : FrameAcross) * shown.Across && box.Max.Y - floor <= FrameTop * (shown.Max.Y - floor);
    }

    /// <summary>Whether a surface is the stage's own rigging: over the frame's ground and at most a quarter of its width beyond it, within 2
    /// to 4 m, where a hall's wall and roof reach farther, and no higher than <see cref="RiggingTop"/> times as high.</summary>
    private static bool IsRigging(StageBox box, StageBox frame)
    {
        var beyond = Math.Clamp(frame.Across / 4, 2, 4);
        return box.Min.X >= frame.Min.X - beyond && box.Max.X <= frame.Max.X + beyond && box.Min.Z >= frame.Min.Z - beyond
            && box.Max.Z <= frame.Max.Z + beyond && box.Min.Y >= frame.Min.Y - OffTheFloorM
            && box.Max.Y - frame.Min.Y <= RiggingTop * (frame.Max.Y - frame.Min.Y);
    }

    /// <summary>How far from the screens, across the floor, a surface still stands with them: as far as they are wide, within 4 to 12 m.</summary>
    private static double NearOf(StageBox shown) => Math.Clamp(shown.Across, 4, 12);

    /// <summary>The gap between two boxes across the floor; 0 where they overlap.</summary>
    private static double Apart(StageBox a, StageBox b)
    {
        var x = Math.Max(0, Math.Max(a.Min.X - b.Max.X, b.Min.X - a.Max.X));
        var z = Math.Max(0, Math.Max(a.Min.Z - b.Max.Z, b.Min.Z - a.Max.Z));
        return Math.Sqrt(x * x + z * z);
    }

    private static StageBox Around(StageBox? a, StageBox b) =>
        a is { } have ? new StageBox(Vec3d.Min(have.Min, b.Min), Vec3d.Max(have.Max, b.Max), have.Screen || b.Screen) : b;

    internal static ImmutableArray<Vec3d> Corners(Vec3d min, Vec3d max)
    {
        var corners = ImmutableArray.CreateBuilder<Vec3d>(8);
        for (var i = 0; i < 8; i++)
            corners.Add(new Vec3d((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z));
        return corners.MoveToImmutable();
    }

    /// <summary>The axis nearest to a direction across the floor, and its words; +Z where it has none.</summary>
    private static (Vec3d Direction, string Words) FrontOf(Vec3d towards) =>
        Math.Abs(towards.X) > Math.Abs(towards.Z)
            ? towards.X > 0 ? (Vec3d.UnitX, "+X") : (-Vec3d.UnitX, "-X")
            : towards.Z < 0 ? (-Vec3d.UnitZ, "-Z") : (Vec3d.UnitZ, "+Z");

    /// <summary>The nearest eye on the line from the frame's centre along <paramref name="back"/> that keeps every corner inside the margin.
    /// A corner (x, y, z) in the camera's axes about the centre is inside from the distance |x| / tan(half) − z on, and |y| likewise, so
    /// the largest of them over the corners is the answer, and over the points of <paramref name="with"/> that are not too far out.</summary>
    private static StageCamera Nearest(StageView view, StageBox frame, Vec3d back, double degrees, IReadOnlyList<Vec3d> with)
    {
        var centre = (frame.Min + frame.Max) * 0.5;
        var turned = Pose.LookAt(centre + back, centre, Vec3d.UnitY).CameraToWorld.Transposed();
        var across = Math.Tan(Radians(degrees) / 2) * (1 - Margin);
        var down = across * Height / Width;
        var (distance, nearest) = (double.MinValue, double.MaxValue);
        double Holding(Vec3d p) => Math.Max(Math.Abs(p.X) / across, Math.Abs(p.Y) / down) - p.Z;
        foreach (var corner in Corners(frame.Min, frame.Max))
        {
            var p = turned * (corner - centre);
            distance = Math.Max(distance, Holding(p));
            nearest = Math.Min(nearest, p.Z);
        }
        distance = Math.Max(distance, NearestM - nearest);
        var most = distance * FurtherFor;
        foreach (var point in with)
        {
            var p = turned * (point - centre);
            var from = Math.Max(Holding(p), NearestM - p.Z);
            // One that is no number is past the most too.
            if (from <= most)
                distance = Math.Max(distance, from);
        }
        return new StageCamera(view, Intrinsics.FromFieldOfView(Width, Height, degrees), Pose.LookAt(centre + back * distance, centre, Vec3d.UnitY),
            distance + nearest - ClearM, null);
    }

    /// <summary>A seat with the eye 1.7 m above the floor, in front of the frame by the greater of 0.8 of its width, 1.5 of its height and
    /// 4 m, with the lens that holds the frame; where the widest does not, the seat goes back by tenths.</summary>
    private static StageCamera Seat(StageBox frame, Vec3d front)
    {
        var centre = (frame.Min + frame.Max) * 0.5;
        var size = frame.Max - frame.Min;
        var (width, deep) = front.X == 0 ? (size.X, size.Z) : (size.Z, size.X);
        var away = Math.Max(Math.Max(0.8 * width, 1.5 * size.Y), 4);
        while (true)
        {
            var eye = (centre + front * (deep / 2 + away)) with { Y = frame.Min.Y + EyeM };
            var pose = Pose.LookAt(eye, centre, Vec3d.UnitY);
            var (half, nearest) = (0.0, double.MaxValue);
            foreach (var corner in Corners(frame.Min, frame.Max))
            {
                var p = pose.WorldToCamera(corner);
                nearest = Math.Min(nearest, p.Z);
                half = Math.Max(half, Math.Max(Math.Abs(p.X), Math.Abs(p.Y) * Width / Height) / Math.Max(p.Z, 1e-9));
            }
            var degrees = 2 * Math.Atan(half / (1 - Margin)) * 180 / Math.PI;
            if (nearest >= NearestM && degrees <= AudienceMost)
            {
                return new StageCamera(StageView.Audience, Intrinsics.FromFieldOfView(Width, Height, Math.Max(degrees, AudienceLeast)), pose,
                    nearest - ClearM, null);
            }
            away *= 1.1;
        }
    }

    /// <summary>A viewpoint's lens at the pictures' size: all it sees is in the picture, at one scale, whatever the shape of its own.</summary>
    private static Intrinsics Fitted(Intrinsics k)
    {
        var scale = Math.Min(Width / (double)k.Width, Height / (double)k.Height);
        return new Intrinsics(k.Fx * scale, k.Fy * scale, k.Cx * scale + (Width - k.Width * scale) / 2, k.Cy * scale + (Height - k.Height * scale) / 2,
            Width, Height);
    }

    /// <summary>A viewpoint a picture can be taken from: its numbers are numbers, and its lens has a length and a size.</summary>
    private static bool IsUsable(Viewpoint v) =>
        v.Intrinsics is { Fx: > 0, Fy: > 0, Width: > 0, Height: > 0 } k && double.IsFinite(k.Fx + k.Fy + k.Cx + k.Cy)
        && double.IsFinite(v.Pose.Position.Length + v.Pose.Rotation.Length);

    private static double Radians(double degrees) => degrees * Math.PI / 180;
}
