using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Model;

/// <summary>A pinhole camera's intrinsics in pixels of the device's native raster (OpenCV convention:
/// x right, y down, the optical axis +z into the scene). A projector is a camera run backwards.</summary>
public sealed record Intrinsics(double Fx, double Fy, double Cx, double Cy, int Width, int Height)
{
    /// <summary>A projector from its datasheet: throw ratio (distance ÷ image width) and lens shift as a
    /// fraction of the image (+x right, +y up, the usual datasheet sign; 0 = centred on the axis). Shifting the
    /// image right puts the optical axis left of the image's centre (cx below w/2); shifting it up puts the axis
    /// below the centre (cy above h/2, pixel y pointing down).</summary>
    public static Intrinsics FromThrowRatio(int width, int height, double throwRatio, double shiftX = 0, double shiftY = 0)
    {
        var f = throwRatio * width;
        return new Intrinsics(f, f, width / 2.0 - shiftX * width, height / 2.0 + shiftY * height, width, height);
    }

    /// <summary>A camera from its horizontal field of view in degrees.</summary>
    public static Intrinsics FromFieldOfView(int width, int height, double horizontalFovDegrees)
    {
        var f = width / 2.0 / Math.Tan(horizontalFovDegrees * Math.PI / 360.0);
        return new Intrinsics(f, f, width / 2.0, height / 2.0, width, height);
    }

    public double ThrowRatio => Width > 0 ? Fx / Width : 0;

    public double HorizontalFovDegrees => 2 * Math.Atan(Width / (2 * Fx)) * 180 / Math.PI;

    public Mat3d K => new(Fx, 0, Cx, 0, Fy, Cy, 0, 0, 1);

    /// <summary>The same optics at another raster size (a camera's preview, a scaled output).</summary>
    public Intrinsics Scaled(int width, int height)
    {
        var sx = width / (double)Width;
        var sy = height / (double)Height;
        return new Intrinsics(Fx * sx, Fy * sy, Cx * sx, Cy * sy, width, height);
    }
}

/// <summary>Brown–Conrady lens distortion (radial k1 k2 k3, tangential p1 p2), OpenCV's order and meaning.</summary>
public sealed record LensDistortion(double K1, double K2, double P1, double P2, double K3)
{
    public static readonly LensDistortion None = new(0, 0, 0, 0, 0);

    public bool IsNone => K1 == 0 && K2 == 0 && P1 == 0 && P2 == 0 && K3 == 0;
}

/// <summary>Where a camera or projector sits: its optical centre in the world (metres, right-handed, +Y up)
/// and the rotation from its own frame (x right, y down, z forward) to the world's, as a rotation vector.</summary>
public sealed record Pose(Vec3d Position, Vec3d Rotation)
{
    public static readonly Pose Identity = new(Vec3d.Zero, Vec3d.Zero);

    /// <summary>Camera frame → world frame.</summary>
    public Mat3d CameraToWorld => Mat3d.FromRotationVector(Rotation);

    public Vec3d WorldToCamera(Vec3d world) => CameraToWorld.Transposed() * (world - Position);

    public Vec3d CameraToWorldPoint(Vec3d cam) => CameraToWorld * cam + Position;

    /// <summary>The unit direction the device looks along, in the world.</summary>
    public Vec3d Forward => CameraToWorld * Vec3d.UnitZ;

    /// <summary>A pose at <paramref name="eye"/> looking at <paramref name="target"/>, with the world's
    /// <paramref name="up"/> appearing up in the image (image y points down, so camera y = −up).</summary>
    public static Pose LookAt(Vec3d eye, Vec3d target, Vec3d up)
    {
        var z = (target - eye).Normalized();
        var x = Vec3d.Cross(z, up).Normalized();
        if (x.LengthSquared < 1e-12)
            x = Vec3d.Cross(z, Math.Abs(z.X) < 0.9 ? Vec3d.UnitX : Vec3d.UnitY).Normalized();
        var y = Vec3d.Cross(z, x);
        // Columns of camera→world are the camera axes in world coordinates.
        var r = Mat3d.FromColumns(x, y, z);
        return new Pose(eye, r.ToRotationVector());
    }
}

/// <summary>Position, rotation (rotation vector, radians) and scale of an object in the world.</summary>
public sealed record Transform3(Vec3d Position, Vec3d Rotation, Vec3d Scale)
{
    public static readonly Transform3 Identity = new(Vec3d.Zero, Vec3d.Zero, new Vec3d(1, 1, 1));

    public Vec3d Apply(Vec3d local)
    {
        var s = new Vec3d(local.X * Scale.X, local.Y * Scale.Y, local.Z * Scale.Z);
        return Mat3d.FromRotationVector(Rotation) * s + Position;
    }
}

public enum MeshOrigin
{
    Imported,
    Scanned,
    /// <summary>Made from parameters: plane, box, cylinder, sphere, dome.</summary>
    Primitive,
}

/// <summary>A mesh in the project. Vertex data lives in a file beside the project (or is generated for a
/// primitive) and is loaded into the mesh cache by content hash; the model holds only what it is.</summary>
public sealed record MeshAsset(
    string Id,
    string Name,
    MeshOrigin Origin,
    /// <summary>Relative to the project folder; empty for a primitive.</summary>
    string Path,
    string ContentHash,
    /// <summary>"plane", "box", "cylinder", "sphere", "dome" for a primitive.</summary>
    string Primitive,
    ParamSet PrimitiveParams,
    int Vertices,
    int Triangles) : IEntity;

public enum SurfaceMapping
{
    /// <summary>The source fills the mesh's own UVs (Region scales and offsets them, in UV units).</summary>
    Uv,
    /// <summary>The mesh's UVs sample a rectangle of a canvas (Region in canvas pixels).</summary>
    CanvasRegion,
    /// <summary>The source is projected onto the geometry from a viewpoint — design content on a photo of
    /// the building from the audience's side and it lands on every face.</summary>
    Projection,
}

/// <summary>What a surface shows and how it is laid on the geometry.</summary>
public sealed record SurfaceContent(SurfaceMapping Mode, SourceRef Source, RectD Region, string? ViewpointId)
{
    public static readonly SurfaceContent Empty = new(SurfaceMapping.Uv, SourceRef.None, new RectD(0, 0, 1, 1), null);
}

/// <summary>A mappable surface: a mesh (or a selection of its faces) placed in the world, with content and
/// soft masks. A scanned wall, one face of a box, a recognised object.</summary>
public sealed record Surface(
    string Id,
    string Name,
    string MeshId,
    Transform3 Transform,
    /// <summary>The triangles of the mesh this surface covers; empty = all of them.</summary>
    ImmutableArray<int> Faces,
    SurfaceContent Content,
    double Opacity,
    ImmutableArray<Mask> Masks,
    bool Visible,
    bool Locked,
    /// <summary>The colour the surface is drawn in the editor (#RRGGBB).</summary>
    string Color,
    /// <summary>Labels from recognition ("wall", "door", "column") and the operator.</summary>
    ImmutableArray<string> Tags) : IEntity
{
    /// <summary>Effects on the surface's picture (wp2-fx).</summary>
    public FxChain Fx { get; init; } = FxChain.Empty;

    /// <summary>Modulation of opacity (wp2-audio).</summary>
    public ImmutableArray<ParamBinding> Bindings { get; init; } = [];

    /// <summary>Set: a quad drawn in one projector's raster (MeshId "", Transform and Faces unused) (wp2-wall).</summary>
    public PixelQuad? Pixel { get; init; }

    /// <summary>Set: the surface was brought in from a stage drawing, and what a later one is told against. A record that is not whole,
    /// as a line or a file may leave one, is none.</summary>
    [JsonConverter(typeof(RecordOrNone<DrawnFrom>))]
    public DrawnFrom? Drawing { get; init => field = value is { IsWhole: true } ? value : null; }
}

/// <summary>Reads a record as a file has it, and none where what stands there is no such record: what a show remembers of a drawing never keeps
/// it from opening.</summary>
internal sealed class RecordOrNone<T> : JsonConverter<T> where T : class
{
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Of(JsonNode.Parse(ref reader), options);

    public static T? Of(JsonNode? node, JsonSerializerOptions options)
    {
        try
        {
            return node.Deserialize<T>(options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);
}

/// <summary>What a surface remembers of the stage drawing (MVR) it was brought in from. Metres, in the stage's axes.</summary>
/// <param name="Uuid">The piece in the drawing, or the layer of one taken whole: lower case, no braces.</param>
/// <param name="File">The drawing's file name.</param>
/// <param name="Triangles">As drawn, before any reduction.</param>
/// <param name="Size">Its box, as it stands in the drawing.</param>
/// <param name="AreaM2">The area of its triangles.</param>
/// <param name="Middle">The middle of its area, from its pivot.</param>
/// <param name="Drawn">Its pivot in the drawing, which no move of the stage changes.</param>
/// <param name="Placed">Where the drawing put the surface. It moves with the stage's frame and never by a hand, so a surface that stands
/// elsewhere was moved by one.</param>
public sealed record DrawnFrom(string Uuid, string File, int Triangles, Vec3d Size, double AreaM2, Vec3d Middle, Vec3d Drawn, Transform3 Placed)
{
    /// <summary>The pieces a layer taken whole was made of, by their UUIDs; empty for a piece of its own.</summary>
    public ImmutableArray<string> Pieces { get; init; } = [];

    /// <summary>True when it names a piece and a file and every number of it is one: only such a record is kept.</summary>
    public bool IsWhole => Uuid is { Length: > 0 } && File is not null && Placed is not null && !Pieces.IsDefault && Pieces.All(p => p is not null)
        && double.IsFinite((Size + Middle + Drawn + Placed.Position + Placed.Rotation + Placed.Scale).Length + AreaM2);
}

/// <summary>Where the zero of a stage drawing (MVR) stands, kept by the stage once something of the drawing was taken in: the pieces on the stage
/// say it while there are any, and this when the last is gone. Metres, in the stage's axes.</summary>
/// <param name="File">The name of the file last taken from.</param>
/// <param name="Zero">The drawing's zero and its axes, on the stage. It moves with the stage's frame and by nothing else.</param>
public sealed record DrawingZero(string File, Transform3 Zero)
{
    /// <summary>The most a stage keeps; the one longest not taken from goes first.</summary>
    public const int Most = 32;

    /// <summary>The most a drawing is known by.</summary>
    public const int MostUuids = 64;

    /// <summary>The most of its other files' names that are kept.</summary>
    public const int MostFiles = 64;

    /// <summary>What the drawing is known by, whatever its file is called: its layers and the pieces that were taken in, by their UUIDs, and
    /// other pieces it holds where none of its layers has one.</summary>
    public ImmutableArray<string> Uuids { get; init; } = [];

    /// <summary>What else its files were called, the newest last: a surface knows the drawing it came from by the name that the file had then.
    /// A name of which nothing was left on the stage when something was last taken in is not among them.</summary>
    public ImmutableArray<string> Files { get; init; } = [];

    /// <summary>True for a name one of the drawing's files had.</summary>
    public bool IsNamed(string file) => string.Equals(File, file, StringComparison.OrdinalIgnoreCase) || Files.Contains(file, StringComparer.OrdinalIgnoreCase);

    /// <summary>True when it names something and every number of it is one: only such a record is kept.</summary>
    public bool IsWhole => File is not null && Zero is not null && Uuids is { IsDefaultOrEmpty: false, Length: <= MostUuids } && Uuids.All(u => u is { Length: > 0 })
        && Files is { IsDefault: false, Length: <= MostFiles } && Files.All(f => f is not null)
        && double.IsFinite((Zero.Position + Zero.Rotation + Zero.Scale).Length);

    /// <summary>The whole ones of a stage's, the newest of them last; null when there is none, and the same array when nothing is left out.</summary>
    internal static ImmutableArray<DrawingZero>? Kept(ImmutableArray<DrawingZero>? held)
    {
        if (held is not { IsDefaultOrEmpty: false } all)
            return null;
        var whole = all.All(d => d is { IsWhole: true }) ? all : [.. all.Where(d => d is { IsWhole: true })];
        return whole.IsEmpty ? null : whole.Length <= Most ? whole : [.. whole.TakeLast(Most)];
    }

    /// <summary>A stage's records as a file has them: what is no such record is left out, so a show opens whatever stands there.</summary>
    internal sealed class Json : JsonConverter<ImmutableArray<DrawingZero>>
    {
        public override ImmutableArray<DrawingZero> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            JsonNode.Parse(ref reader) is JsonArray held ? [.. held.Select(node => RecordOrNone<DrawingZero>.Of(node, options)).OfType<DrawingZero>()] : [];

        public override void Write(Utf8JsonWriter writer, ImmutableArray<DrawingZero> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, options);
    }
}

/// <summary>A calibration pin: a point of the world (picked on a mesh) and the projector pixel that must
/// light it (dragged onto the real feature). Six or more spread, non-coplanar pins solve a projector.</summary>
public sealed record CalibrationPin(string Id, Vec3d World, Vec2d Pixel, bool Enabled) : IEntity
{
    /// <summary>The surveyed control point this pin's world point comes from; "" = picked on a mesh (wp2-facade).</summary>
    public string ControlId { get; init; } = "";
}

/// <summary>What a pose solve may not change: measured lens shift and zoom are locked, as the field
/// advises, because spec-sheet values ruin solves and a solver that fits them chases noise.</summary>
[Flags]
public enum SolveLocks
{
    None = 0,
    /// <summary>Keep the principal point (lens shift).</summary>
    Shift = 1,
    /// <summary>Keep the focal length (zoom / throw ratio).</summary>
    Focal = 2,
    /// <summary>Keep the lens distortion.</summary>
    Distortion = 4,
}

/// <summary>Who put the focal lock on a projector: the operator (a LOCK word, SET, the desk), or the long-throw solve, which locks
/// the focal at the lens prior when the pins cannot carry it. Only a lock the lens put there is asked again at the next solve.</summary>
public enum FocalLockSource
{
    Operator,
    Lens,
}

/// <summary>What the model keeps of a solve's numbers: a solve can come to none, and a project file can spell one ("NaN", "Infinity"), but
/// STATE and the context cannot.</summary>
internal static class SolveNumbers
{
    /// <summary>An error as it is, or 0 (never solved) where it is no number or less than nothing.</summary>
    public static double Error(double value) => double.IsFinite(value) && value > 0 ? value : 0;

    /// <summary>An uncertainty all of whose values are numbers, or null.</summary>
    public static SolveUncertainty? Whole(SolveUncertainty? value) =>
        value is { } u && double.IsFinite(u.WallPx) && double.IsFinite(u.ProudPx) && double.IsFinite(u.FocalPct) && double.IsFinite(u.AxisM)
        && double.IsFinite(u.LateralM) && double.IsFinite(u.Condition) ? u : null;
}

/// <summary>A projector in the stage: optics and pose. Which output drives it is the output's to say.</summary>
public sealed record Projector(
    string Id,
    string Name,
    Intrinsics Intrinsics,
    LensDistortion Lens,
    Pose Pose,
    /// <summary>ANSI lumens (0 = unknown) — weights the automatic blend and the brightness preview.</summary>
    double Lumens,
    string Color,
    bool Locked,
    ImmutableArray<CalibrationPin> Pins,
    SolveLocks Locks,
    /// <summary>The last solve's reprojection RMS in pixels (0 = never solved).</summary>
    double SolveResidualPx) : IEntity
{
    /// <summary>Always a number: an error that is none (<see cref="SolveNumbers.Error"/>) is 0, never solved, wherever it comes from (a
    /// file, a line, a solve), so every reader may write it.</summary>
    public double SolveResidualPx { get; init => field = SolveNumbers.Error(value); } = SolveNumbers.Error(SolveResidualPx);

    /// <summary>What a solve may assume about the lens and the position (wp2-facade).</summary>
    public SolvePriors Priors { get; init; } = SolvePriors.None;

    /// <summary>The last solve's uncertainty on the wall and along the axis (wp2-facade); null before a solve, and for one with a number
    /// missing, which says nothing.</summary>
    public SolveUncertainty? Uncertainty { get; init => field = SolveNumbers.Whole(value); }

    /// <summary>Who put the focal lock in <see cref="Locks"/> (meaningful while it holds the focal). A file without it holds the lock
    /// as the operator's: a lock is never let go on a guess.</summary>
    public FocalLockSource FocalLock { get; init; } = FocalLockSource.Operator;

    /// <summary>The calibration ledger's current result for this projector (wp2-wall).</summary>
    public string? CalibrationId { get; init; }

    /// <summary>The ledger's fallback result: what CALIBRATION FALLBACK returns to (wp2-wall).</summary>
    public string? FallbackId { get; init; }

    /// <summary>The ledger's staged result, waiting to be accepted (wp2-wall).</summary>
    public string? StagedId { get; init; }
}

public enum CameraSourceKind
{
    /// <summary>A webcam or capture device on this machine.</summary>
    Device,
    /// <summary>A phone that opened the node's /scan page.</summary>
    Phone,
    /// <summary>Photographs dropped in a folder, one per pattern (taken by hand from a written plan).</summary>
    Folder,
    Ndi,
    Stream,
    /// <summary>The scan simulator: Source names the scene ("floor-and-box", "wall-and-cylinder",
    /// "stepped-facade") — demo mode and the tests scan with no hardware.</summary>
    Simulated,
}

/// <summary>A camera used to scan: where it is, how it sees, whether its optics are measured.</summary>
public sealed record CameraRig(
    string Id,
    string Name,
    CameraSourceKind SourceKind,
    string Source,
    Intrinsics Intrinsics,
    LensDistortion Lens,
    Pose Pose,
    bool Calibrated) : IEntity
{
    /// <summary>What the phone behind a Phone rig is (null for other kinds) (wp2-phonescan).</summary>
    public PhoneProfile? Phone { get; init; }

    /// <summary>How a Folder rig takes its pictures (null for other kinds) (wp2-phonescan).</summary>
    public FolderCapture? Folder { get; init; }

    /// <summary>Calibrated says the camera is placed; this, that its zoom was a guess when the scan that placed it was solved, and stays so
    /// until views solved together measure it or a person clears it. The file and the wire carry it only while it is so.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpticsGuessed { get; init; }
}

/// <summary>A viewpoint content can be projected from (<see cref="SurfaceMapping.Projection"/>).</summary>
public sealed record Viewpoint(string Id, string Name, Intrinsics Intrinsics, Pose Pose) : IEntity
{
    /// <summary>What VIEWPOINT FIT wrote, or null when no fit did (wp3-workflows).</summary>
    public ViewpointFit? Fit { get; init; }
}

/// <summary>A viewpoint fitted to surfaces from its eye: the surfaces, the margin around them (a percentage of the view), and what the
/// fit wrote — the pose's rotation (its aim; the eye's position is always the person's) and the intrinsics (its field of view) — so a
/// later fit tells an aim or a field of view typed since from its own.</summary>
public sealed record ViewpointFit(ImmutableArray<string> Surfaces, double MarginPercent, Vec3d Aim, Intrinsics FieldOfView);

public enum ScanKind
{
    StructuredLight,
    Lidar,
    Photogrammetry,
    Import,
}

/// <summary>A scan kept with the project: the record here, the decoded maps, points and mesh in files.</summary>
public sealed record ScanRecord(
    string Id,
    string Name,
    ScanKind Kind,
    long CreatedUnixMs,
    string? CameraId,
    ImmutableArray<string> ProjectorIds,
    /// <summary>The scan's folder, relative to the project.</summary>
    string DataPath,
    string? MeshId,
    /// <summary>The worst projector's reprojection RMS in pixels (structured light) or the registration
    /// RMS in metres (LiDAR).</summary>
    double Residual,
    int Points,
    string Notes) : IEntity
{
    /// <summary>Always a number: an error that is none is 0.</summary>
    public double Residual { get; init => field = SolveNumbers.Error(value); } = SolveNumbers.Error(Residual);

    // A project's keys are written in the order the record declares them, and a member declared here is written after the rest:
    // what follows the residual in a saved scan is declared after it.
    public int Points { get; init; } = Points;

    public string Notes { get; init; } = Notes;
}

/// <summary>The 3D world: what is lit, what lights it, what looked at it.</summary>
public sealed record Stage(
    ImmutableArray<Surface> Surfaces,
    ImmutableArray<MeshAsset> Meshes,
    ImmutableArray<Projector> Projectors,
    ImmutableArray<CameraRig> Cameras,
    ImmutableArray<Viewpoint> Viewpoints,
    ImmutableArray<ScanRecord> Scans)
{
    public static readonly Stage Empty = new([], [], [], [], [], []);

    /// <summary>The control links to the projector boxes that light this stage (an older file without the list
    /// reads it as empty).</summary>
    public ImmutableArray<DeviceLink> Devices { get; init; } = [];

    /// <summary>The site frame: the stage in a surveyed coordinate system (wp2-facade).</summary>
    public SiteFrame Site { get; init; } = SiteFrame.None;

    /// <summary>Surveyed control points (wp2-facade).</summary>
    public ImmutableArray<ControlPoint> Controls { get; init; } = [];

    /// <summary>Imported surveys (wp2-facade).</summary>
    public ImmutableArray<SurveySource> Surveys { get; init; } = [];

    /// <summary>Projectors stacked on one picture (wp2-facade).</summary>
    public ImmutableArray<StackGroup> Stacks { get; init; } = [];

    /// <summary>Outputs aligned through a camera (wp2-align).</summary>
    public ImmutableArray<AlignGroup> Aligns { get; init; } = [];

    /// <summary>The calibration ledger: every projector's and output's results (wp2-wall).</summary>
    public ImmutableArray<CalibrationSnapshot> Calibrations { get; init; } = [];

    /// <summary>Where the zero of each drawing something was taken in from stands, the one last taken from at the end; null, and left out of the
    /// file, when there is none. A record that is not whole is none.</summary>
    [JsonConverter(typeof(DrawingZero.Json)), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<DrawingZero>? Drawings { get; init => field = DrawingZero.Kept(value); }
}
