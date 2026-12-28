using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using PlayMap.Core.Content;
using PlayMap.Core.Geometry;
using PlayMap.Core.Gpu;
using PlayMap.Core.Gpu.Programs;
using PlayMap.Core.Mapping;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;
using PlayMap.Render.Engine;
using PlayMap.Render.Generators;

namespace PlayMap.Render.Projection;

/// <summary>The desk's free view of the stage: an orbit camera's optics and pose, whether surfaces show
/// their content or a flat tint of their colour, and what is selected.</summary>
public sealed record EditorCamera(
    Intrinsics Intrinsics,
    Pose Pose,
    bool ShowContent = false,
    IReadOnlySet<string>? Selected = null,
    bool ShowFrusta = true,
    bool ShowFloor = true)
{
    /// <summary>With <see cref="ShowContent"/>, a surface that has no source shows its own colour, shaded, and not black.</summary>
    public bool EmptyInColour { get; init; }

    /// <summary>Hidden 3D surfaces are drawn too, in this view alone.</summary>
    public bool ShowHidden { get; init; }

    /// <summary>No surface nearer to the eye than this is drawn, in metres; the floor's grid and the frusta are. 0 lets the stage decide its
    /// near plane.</summary>
    public double NearM { get; init; }

    /// <summary>Surfaces, by id, this view neither draws nor holds, whatever else it shows.</summary>
    public IReadOnlySet<string>? LeftOut { get; init; }

    /// <summary>Set, the view is a picture for people to look at (<see cref="StillLook"/>); null for the desk's own view.</summary>
    public StillLook? Look { get; init; }
}

/// <summary>How a picture of the stage looks: a surface that shows nothing is lit from the front and above, darker with every metre
/// behind the front and past the frame's back, and lined where it stands beside one in front of it; a screen without content is told from
/// the rest; a floor lies under the stage and fades out, the grid on it where the view has one; a generator on a surface draws at that
/// surface's own shape and under its name; and a projector's lines are whole, to the screen it is aimed at.</summary>
/// <param name="Min">The least corner of what is framed, on the floor.</param>
/// <param name="Max">Its greatest corner.</param>
/// <param name="Front">The way its front looks: across the floor, one metre long.</param>
public sealed record StillLook(Vec3d Min, Vec3d Max, Vec3d Front);

/// <summary>Draws the stage — each visible surface's mesh, placed by its transform, lit by its content — from
/// a camera: a projector (the projector pass, what that lamp must emit) or the editor's eye.
///
/// The projection is <see cref="CameraModel.GlMatrices"/> with one more mirror in y, because targets are
/// drawn top row first; the mirror turns the winding over, which the device's cull state accounts for. Depth
/// testing is on. Every source a pass samples is resolved before its pass begins (a source may draw in passes of its own); then
/// the pass clears its target and draws every surface into the frame's list, each draw setting every constant it reads. A
/// surface's content is sampled through its UVs (with the region's offset and scale), from a canvas region, or projected from a
/// viewpoint; a surface-aware effect is drawn from the surface's own world position, normal and UVs at the generator's own time
/// (the time it draws at anywhere else), and its draw is reported to the frame's content stats. The surface mask (UV space) and
/// the opacity scale the light.
///
/// A still (<see cref="StillLook"/>) carries how far from the eye each lit piece is in the picture's alpha, which
/// <see cref="Finish"/> reads for the lines between them; the alpha of all else is 1.
///
/// A surface whose effect chain draws has its content made once a frame, at the frame's chain size (<see cref="BeginFrame"/>),
/// and passed through the frame's passes; every projector pass that frame, and a preview after it, samples that one picture, so
/// an effect that integrates from frame to frame steps once a frame and every projector shows the same picture. A preview of a
/// chained surface the frame did not draw shows its content without the passes (previews run none).</summary>
internal sealed class StageRenderer : IDisposable
{
    private const int LineFloats = 7;
    internal static readonly VertexAttribute[] LineLayout =
    [
        new(0, 3, LineFloats * 4, 0),
        new(1, 4, LineFloats * 4, 12),
    ];

    private static readonly Matrix4x4 FlipY = new(1, 0, 0, 0, 0, -1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);

    /// <summary>A surface: opaque, depth tested and written, both faces.</summary>
    private static readonly DrawState Surface = new(BlendMode.Opaque, DepthMode.TestWrite, CullMode.None, Topology.Triangles);

    /// <summary>A selected surface's edges, over its fill.</summary>
    private static readonly DrawState Edges = Surface with { Wireframe = true };

    /// <summary>A pixel quad: a layer over the stage, no depth.</summary>
    private static readonly DrawState Flat = DrawState.Opaque;

    /// <summary>The editor's floor and frusta: depth tested, not written.</summary>
    private static readonly DrawState Lines = new(BlendMode.Opaque, DepthMode.TestOnly, CullMode.None, Topology.Lines);

    /// <summary>The same lines where every surface is behind them.</summary>
    private static readonly DrawState LinesInFront = Lines with { Depth = DepthMode.Off };

    /// <summary>The nearest a line in front of a view's cut is drawn, in metres.</summary>
    private const double LineNearM = 0.05;

    /// <summary>The stage's surfaces and a selection's edges, and the pixel quads, into a projector's picture and an editor's view; the
    /// editor's lines into its view.</summary>
    internal static void Pipelines(PipelineList keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var projector = TargetShape.Projector(keys.Device);
        keys.Add("stage", Surface, projector, TargetShape.Rgba8Depth);
        keys.Add("stage", Edges, projector, TargetShape.Rgba8Depth);
        keys.Add("pixelsurface", Flat, projector, TargetShape.Rgba8Depth);
        keys.Add("lines", Lines, TargetShape.Rgba8Depth);
        keys.Add("lines", LinesInFront, TargetShape.Rgba8Depth);
        keys.Add("stage", Flat, TargetShape.Rgba8Depth);
    }

    private static readonly PassDesc ProjectorClear = PassDesc.ClearBlack;
    private static readonly Vector4 Background = new(0.07f, 0.075f, 0.09f, 1);
    private static readonly PassDesc EditorClear = FrameLists.Clear(Background.X, Background.Y, Background.Z, 1);

    /// <summary>A flat square two metres wide about 0, facing up: a still's floor, and the square that covers its picture.</summary>
    private static readonly MeshData Square = new([-1, 0, -1, 1, 0, -1, 1, 0, 1, -1, 0, 1], [0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0],
        [0, 0, 1, 0, 1, 1, 0, 1], [0, 1, 2, 0, 2, 3]);

    /// <summary>Lays <see cref="Square"/> over the whole of a target.</summary>
    private static readonly Matrix4x4 NoLamp = Matrix4x4.Identity;
    private static readonly Matrix4x4 OverAll = new(1, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1);

    /// <summary>What is left of a piece's light on its line beside a piece in front of it.</summary>
    private const float LineLeft = 0.45f;

    private static readonly ColorRgb DarkGlass = new(0.085f, 0.095f, 0.12f);
    private static readonly ColorRgb ScreenBlue = new(0.24f, 0.76f, 0.95f);
    private static readonly ColorRgb FloorGrey = new(0.15f, 0.155f, 0.17f);

    private readonly RenderServices _services;
    private readonly GpuCaches _caches;
    private readonly ProgramId _stage;
    private readonly ProgramId _pixel;
    private readonly ProgramId _lineProgram;
    private readonly GpuBuffer _lineBuffer;
    private readonly GpuMesh _lineMesh;
    private float[] _lines = new float[LineFloats * 512];
    private int _lineCount;
    private int _chainWidth;
    private int _chainHeight;
    private long _frame;

    /// <summary>The face lists of each mesh asked of the caches and the frame each was last asked for in: one asked for within the caches'
    /// idle frames is on the GPU, and drawing it uploads nothing. Weak: a mesh goes with the stage that had it.</summary>
    private readonly ConditionalWeakTable<MeshData, List<(ImmutableArray<int> Faces, long Frame)>> _uses = [];
    private readonly Dictionary<string, (Intrinsics From, Intrinsics Scaled)> _optics = new(StringComparer.Ordinal);

    /// <summary>What a chained surface's content is made with: the same on every projector, so every one shows one picture.</summary>
    private static readonly GeneratorContext ChainContext = new("Stage", 0, "#3EC1F3", false);

    public StageRenderer(RenderServices services, GpuCaches caches)
    {
        _services = services;
        _caches = caches;
        var device = services.Device;
        _stage = device.Programs.Id("stage");
        _pixel = device.Programs.Id("pixelsurface");
        _lineProgram = device.Programs.Id("lines");
        _lineBuffer = device.CreateBuffer(new BufferDesc(0, BufferUsage.Vertex | BufferUsage.Dynamic));
        device.SetBufferData<float>(_lineBuffer, new float[LineFloats * 2]);
        _lineMesh = device.CreateMesh(LineLayout, _lineBuffer);
    }

    /// <summary>A frame, and the size a chained surface's content is made at in it (the largest projector raster); 0 × 0 makes it at the
    /// size of the raster that draws it. Set by the engine once a frame, before any projector pass.</summary>
    public void BeginFrame(long frame, int chainWidth, int chainHeight)
    {
        _frame = frame;
        _chainWidth = chainWidth;
        _chainHeight = chainHeight;
    }

    /// <summary>The view-projection a camera sees the world with, for a target drawn top row first.</summary>
    public static Matrix4x4 ViewProjection(Intrinsics k, Pose pose, double near, double far)
    {
        var (view, proj) = CameraModel.GlMatrices(k, pose, near, far);
        return view * proj * FlipY;
    }

    /// <summary>A surface's mesh on the GPU, uploaded now when it is not there.</summary>
    private SurfaceMesh OnGpu(MeshData mesh, ImmutableArray<int> faces)
    {
        var gpu = _caches.Mesh(mesh, faces);
        var uses = _uses.GetValue(mesh, static _ => []);
        for (var i = 0; i < uses.Count; i++)
        {
            if (uses[i].Faces != faces)
                continue;
            uses[i] = (faces, _frame);
            return gpu;
        }
        uses.RemoveAll(u => _frame - u.Frame > GpuCaches.IdleFrames);
        uses.Add((faces, _frame));
        return gpu;
    }

    private bool IsOnGpu(MeshData mesh, ImmutableArray<int> faces)
    {
        if (_uses.TryGetValue(mesh, out var uses))
            foreach (var use in uses)
                if (use.Faces == faces && _frame - use.Frame <= GpuCaches.IdleFrames)
                    return true;
        return false;
    }

    /// <summary>Uploads what a view of the stage will need ahead of its draw, a part at a call, so that no frame holds all of it: new meshes
    /// up to about <paramref name="most"/> vertices and triangles together, at least one. True when none is left. A mesh larger than that
    /// alone is uploaded by itself, or with <paramref name="leaveLarge"/> not at all: its surfaces are added to
    /// <paramref name="left"/>, whose surfaces are not looked at.</summary>
    public bool BringIn(Project project, IStageResources resources, bool hidden, long most, bool leaveLarge, ISet<string> left)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(left);
        var (sent, all) = (0L, true);
        foreach (var s in project.Stage.Surfaces)
        {
            if (!(s.Visible || hidden) || left.Contains(s.Id) || resources.Mesh(s.MeshId) is not { } mesh || mesh.VertexCount == 0)
                continue;
            if (!IsOnGpu(mesh, s.Faces))
            {
                var work = (long)mesh.VertexCount + mesh.TriangleCount;
                if (work > most && leaveLarge)
                {
                    left.Add(s.Id);
                    continue;
                }
                if (sent > 0 && sent + work > most)
                {
                    all = false;
                    continue;
                }
                sent += work;
            }
            OnGpu(mesh, s.Faces);
        }
        return all;
    }

    /// <summary>Whether a view draws a surface: a visible one, or any with <paramref name="hidden"/>, that is not left out.</summary>
    private static bool Shows(Surface s, bool hidden, IReadOnlySet<string>? leftOut) => (s.Visible || hidden) && leftOut?.Contains(s.Id) != true;

    /// <summary>The surfaces' world bounds (visible ones with a loaded mesh, and with <paramref name="hidden"/> the hidden ones too;
    /// without <paramref name="leftOut"/>; the mesh bounds come from the GPU copy's, computed once at upload); false when there are none.</summary>
    public bool WorldBounds(Project project, IStageResources resources, out Vec3d min, out Vec3d max, bool hidden = false,
        IReadOnlySet<string>? leftOut = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(resources);
        min = new Vec3d(double.MaxValue, double.MaxValue, double.MaxValue);
        max = new Vec3d(double.MinValue, double.MinValue, double.MinValue);
        var any = false;
        foreach (var s in project.Stage.Surfaces)
        {
            if (!Shows(s, hidden, leftOut) || resources.Mesh(s.MeshId) is not { } mesh || mesh.VertexCount == 0)
                continue;
            var gpu = OnGpu(mesh, s.Faces);
            var (lo, hi) = (gpu.Min, gpu.Max);
            for (var i = 0; i < 8; i++)
            {
                var corner = new Vec3d((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z);
                var w = s.Transform.Apply(corner);
                min = Vec3d.Min(min, w);
                max = Vec3d.Max(max, w);
            }
            any = true;
        }
        return any;
    }

    /// <summary>Near and far planes that hold the stage for a camera (with margin), or a general default.</summary>
    public static (double Near, double Far) Planes(Pose pose, bool haveBounds, Vec3d min, Vec3d max)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!haveBounds)
            return (0.02, 1000);
        var lo = double.MaxValue;
        var hi = 0.0;
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vec3d((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
            var z = pose.WorldToCamera(corner).Z;
            lo = Math.Min(lo, z);
            hi = Math.Max(hi, z);
        }
        var near = Math.Clamp(lo * 0.5, 0.01, 10);
        var far = Math.Max(near * 10, hi * 1.5 + 1);
        return (near, far);
    }

    /// <summary>The projector pass: the stage as the projector must emit it, into a target with depth.</summary>
    public void RenderProjector(RenderTarget target, Project project, Projector projector, IStageResources resources, SourceResolver sources,
        in GeneratorFrame frame, GeneratorContext context)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(projector);
        var k = OpticsAt(projector, target.Width, target.Height);
        var haveBounds = WorldBounds(project, resources, out var min, out var max);
        var (near, far) = Planes(projector.Pose, haveBounds, min, max);
        var viewProj = ViewProjection(k, projector.Pose, near, far);
        var list = _services.List;
        var surfaces = Resolve(target.Width, target.Height, project, sources, context, tint: false, projector.Id);
        using (list.Pass(target, ProjectorClear))
        {
            DrawSurfaces(list, project, resources, sources, in frame, viewProj, projector.Pose.Position, haveBounds ? min : Vec3d.Zero,
                haveBounds ? max : Vec3d.Zero, tint: false, null);
            DrawPixelSurfaces(list, target, project, resources, projector.Id);
        }
        Array.Clear(_textures, 0, surfaces);
        target.Color.Version++;
    }

    /// <summary>A projector's optics at a raster: its own when the sizes agree, else scaled — made once per projector, optics and
    /// raster and kept, so a projector drawn at another raster than its lens's allocates nothing frame after frame.</summary>
    private Intrinsics OpticsAt(Projector projector, int width, int height)
    {
        var k = projector.Intrinsics;
        if (k.Width == width && k.Height == height)
            return k;
        if (_optics.TryGetValue(projector.Id, out var kept) && ReferenceEquals(kept.From, k) && kept.Scaled.Width == width && kept.Scaled.Height == height)
            return kept.Scaled;
        var scaled = k.Scaled(width, height);
        _optics[projector.Id] = (k, scaled);
        return scaled;
    }

    /// <summary>The editor's view: the floor, the surfaces (their content or their colour), the selection
    /// in wireframe, and the projectors' frusta as lines in their colours. A generator on a surface draws at the target's size, or at
    /// <paramref name="contentWidth"/> × <paramref name="contentHeight"/> where they are given (a target larger than the picture it is
    /// averaged into asks for no more content than the picture shows).</summary>
    public void RenderEditor(RenderTarget target, Project project, EditorCamera camera, IStageResources resources, SourceResolver sources, in GeneratorFrame frame,
        int contentWidth = 0, int contentHeight = 0)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(camera);
        var k = camera.Intrinsics.Width == target.Width && camera.Intrinsics.Height == target.Height
            ? camera.Intrinsics
            : camera.Intrinsics.Scaled(target.Width, target.Height);
        var haveBounds = WorldBounds(project, resources, out var min, out var max, leftOut: camera.LeftOut);
        // The planes hold what is drawn; a surface-aware effect keeps the visible stage's bounds, so it looks as it does on the air.
        var (near, far) = camera.ShowHidden
            ? Planes(camera.Pose, WorldBounds(project, resources, out var least, out var most, hidden: true, camera.LeftOut), least, most)
            : Planes(camera.Pose, haveBounds, min, max);
        far = Math.Max(far, 100);
        if (camera.NearM > 0)
            (near, far) = (camera.NearM, Math.Max(far, camera.NearM * 2));
        var viewProj = ViewProjection(k, camera.Pose, near, far);
        var context = new GeneratorContext("Editor", 0, "#3EC1F3", false);
        var (contentW, contentH) = contentWidth > 0 && contentHeight > 0 ? (contentWidth, contentHeight) : (target.Width, target.Height);
        var surfaces = Resolve(contentW, contentH, project, sources, context, tint: !camera.ShowContent, null, camera.ShowHidden, camera.LeftOut,
            camera.Look is null ? null : resources);
        if (camera.Look is { } look)
        {
            RenderStill(target, project, camera, look, resources, sources, in frame, k, viewProj, far, haveBounds ? min : Vec3d.Zero,
                haveBounds ? max : Vec3d.Zero);
            Array.Clear(_textures, 0, surfaces);
            target.Color.Version++;
            return;
        }

        _lineCount = 0;
        if (camera.ShowFloor)
        {
            for (var i = -5; i <= 5; i++)
            {
                var a = i == 0 ? 0.45f : 0.22f;
                AddLine(new Vec3d(i, 0, -5), new Vec3d(i, 0, 5), a, a, a, 1);
                AddLine(new Vec3d(-5, 0, i), new Vec3d(5, 0, i), a, a, a, 1);
            }
        }
        if (camera.ShowFrusta)
        {
            var reach = haveBounds ? Math.Max(0.5, Vec3d.Distance((min + max) * 0.5, camera.Pose.Position) * 0.25) : 2.0;
            foreach (var pj in project.Stage.Projectors)
            {
                var c = ColorRgb.Parse(pj.Color, ColorRgb.White);
                var selected = camera.Selected?.Contains(pj.Id) == true;
                var dist = haveBounds ? Math.Max(0.3, Vec3d.Distance((min + max) * 0.5, pj.Pose.Position)) : reach;
                AddFrustum(pj, dist, selected ? ColorRgb.Lerp(c, ColorRgb.White, 0.5f) : c);
            }
        }
        if (_lineCount > 0)
            _services.Device.SetBufferData<float>(_lineBuffer, _lines.AsSpan(0, _lineCount * LineFloats));
        var list = _services.List;
        using (list.Pass(target, EditorClear))
        {
            DrawSurfaces(list, project, resources, sources, in frame, viewProj, camera.Pose.Position, haveBounds ? min : Vec3d.Zero,
                haveBounds ? max : Vec3d.Zero, tint: !camera.ShowContent, camera.Selected, camera.EmptyInColour, camera.ShowHidden, camera.LeftOut);
            DrawLines(list, viewProj, Lines);
            // The cut takes surfaces away, not the floor and the frusta: between the eye and the cut there is nothing they could be behind.
            if (camera.NearM > LineNearM)
                DrawLines(list, ViewProjection(k, camera.Pose, LineNearM, camera.NearM), LinesInFront);
        }
        Array.Clear(_textures, 0, surfaces);
        target.Color.Version++;
    }

    /// <summary>A still's stage into a target with depth, its content resolved: the floor and its grid first, under all there is, then
    /// the surfaces, and the projectors' lines over everything. <see cref="Finish"/> makes the picture of it.</summary>
    private void RenderStill(RenderTarget target, Project project, EditorCamera camera, StillLook look, IStageResources resources,
        SourceResolver sources, in GeneratorFrame frame, Intrinsics k, Matrix4x4 viewProj, double far, Vec3d min, Vec3d max)
    {
        _lineCount = 0;
        if (camera.ShowFloor)
            AddGrid(look);
        var grid = _lineCount;
        if (camera.ShowFrusta)
        {
            foreach (var pj in project.Stage.Projectors)
                AddCone(pj, project, camera, look, resources);
        }
        if (_lineCount > 0)
            _services.Device.SetBufferData<float>(_lineBuffer, _lines.AsSpan(0, _lineCount * LineFloats));
        var list = _services.List;
        var eye = camera.Pose.Position;
        var whole = ViewProjection(k, camera.Pose, LineNearM, far);
        using (list.Pass(target, EditorClear))
        {
            if (eye.Y > look.Min.Y)
            {
                DrawGround(list, look, whole, eye);
                DrawLines(list, whole, LinesInFront, 0, grid);
            }
            DrawSurfaces(list, project, resources, sources, in frame, viewProj, eye, min, max, tint: !camera.ShowContent, null,
                camera.EmptyInColour, camera.ShowHidden, camera.LeftOut, look);
            DrawLines(list, whole, LinesInFront, grid, _lineCount - grid);
        }
    }

    /// <summary>A still brought to its own size, <paramref name="times"/> smaller each way than what <see cref="RenderEditor"/> drew, each
    /// pixel the mean of those it stands for, with a line on what stands behind beside what stands in front of it.</summary>
    public void Finish(RenderTarget target, GpuTexture drawn, int times)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(drawn);
        var list = _services.List;
        var square = _caches.Mesh(Square, default);
        using (list.Pass(target, PassDesc.Keep))
        {
            Plain(Placed(list.Draw(_stage, Flat), OverAll, Vec3d.Zero, Vec3d.Zero, Vec3d.Zero, Transform3.Identity), 9)
                .Set(ProgramIds.Stage.uParams, times, LineLeft, 0f, 0f)
                .Texture(ProgramIds.Stage.uSource, drawn)
                .Indexed(square.Mesh, square.IndexCount);
        }
        target.Color.Version++;
    }

    /// <summary>The floor under what is framed: gone 3 m and half its width beside it.</summary>
    private void DrawGround(ICommandList list, StillLook look, Matrix4x4 viewProj, Vec3d eye)
    {
        var (centre, half) = ((look.Min + look.Max) * 0.5, (look.Max - look.Min) * 0.5);
        var round = 3 + Math.Max(half.X, half.Z);
        var square = _caches.Mesh(Square, default);
        var at = new Transform3(centre with { Y = look.Min.Y }, Vec3d.Zero, new Vec3d(half.X + round, 1, half.Z + round));
        Plain(Placed(list.Draw(_stage, Flat), viewProj, eye, look.Min, look.Max, at), 8)
            .Set(ProgramIds.Stage.uColorA, FloorGrey.R, FloorGrey.G, FloorGrey.B, 1)
            .Set(ProgramIds.Stage.uColorB, Background)
            .Set(ProgramIds.Stage.uParams, (float)round, 0f, 0f, 0f)
            .Texture(ProgramIds.Stage.uSource, _services.Black)
            .Indexed(square.Mesh, square.IndexCount);
    }

    /// <summary>What a draw of the stage program in a mode without a mask or a projector still sets.</summary>
    private DrawBuilder Plain(DrawBuilder draw, int mode) =>
        draw.SetInt(ProgramIds.Stage.uMode, mode)
            .Set(ProgramIds.Stage.uOpacity, 1f)
            .SetInt(ProgramIds.Stage.uHasMask, 0)
            .Set(ProgramIds.Stage.uProjector, NoLamp)
            .Texture(ProgramIds.Stage.uMask, _services.White);

    /// <summary>The grid on a still's floor, a line a metre (or ten, or a hundred, where that would be more than eighty lines) and two of
    /// them more than what is framed all round.</summary>
    private void AddGrid(StillLook look)
    {
        var size = look.Max - look.Min;
        var step = 1.0;
        while (Math.Max(size.X, size.Z) / step > 80)
            step *= 10;
        var (x0, x1) = (Math.Floor(look.Min.X / step) - 2, Math.Ceiling(look.Max.X / step) + 2);
        var (z0, z1) = (Math.Floor(look.Min.Z / step) - 2, Math.Ceiling(look.Max.Z / step) + 2);
        const float Grey = 0.27f;
        for (var x = x0; x <= x1; x++)
            AddLine(new Vec3d(x * step, look.Min.Y, z0 * step), new Vec3d(x * step, look.Min.Y, z1 * step), Grey, Grey, Grey, 1);
        for (var z = z0; z <= z1; z++)
            AddLine(new Vec3d(x0 * step, look.Min.Y, z * step), new Vec3d(x1 * step, look.Min.Y, z * step), Grey, Grey, Grey, 1);
    }

    /// <summary>Every surface's source the pass samples, resolved before the pass begins: a source may draw (a generator, a canvas)
    /// and must not do so between this pass's draws. With <paramref name="shaped"/>, a still's, a generator draws at the shape of its
    /// surface and under the surface's name. Answers how many surfaces there are (the textures to clear after the pass).</summary>
    private int Resolve(int width, int height, Project project, SourceResolver sources, GeneratorContext context, bool tint,
        string? pixelProjector, bool hidden = false, IReadOnlySet<string>? leftOut = null, IStageResources? shaped = null)
    {
        var (w, h) = (width, height);
        var surfaces = project.Stage.Surfaces;
        if (_textures.Length < surfaces.Length)
        {
            _textures = new GpuTexture?[surfaces.Length * 2];
            Array.Resize(ref _chained, surfaces.Length * 2);
            Array.Resize(ref _chainedFor, surfaces.Length * 2);
            Array.Resize(ref _chainedFrame, surfaces.Length * 2);
        }
        for (var i = 0; i < surfaces.Length; i++)
        {
            var s = surfaces[i];
            var drawn = Shows(s, hidden, leftOut) && s.Opacity > 0 && !tint && sources.EffectOf(s.Content.Source) is null
                && (s.Pixel is null || string.Equals(s.Pixel.ProjectorId, pixelProjector, StringComparison.Ordinal));
            if (shaped is not null && drawn)
            {
                context = new GeneratorContext(s.Name, 0, context.Color, true);
                (width, height) = s.Content.Source.Kind == SourceKind.Generator ? Shaped(s, project, shaped.Mesh(s.MeshId), w, h) : (w, h);
            }
            _textures[i] = !drawn ? null
                : s.Pixel is not null && s.Content.Source.IsNone ? UvChecker()
                : !FxChains.Draws(s.Fx) ? sources.Resolve(s.Content.Source, width, height, context)
                : Chained(i, s, sources, width, height, context);
        }
        return surfaces.Length;
    }

    /// <summary>The 3D surfaces into the open pass, each in surface-list order, from the textures <see cref="Resolve"/> made.</summary>
    private void DrawSurfaces(ICommandList list, Project project, IStageResources resources, SourceResolver sources, in GeneratorFrame frame,
        Matrix4x4 viewProj, Vec3d eye, Vec3d boundsMin, Vec3d boundsMax, bool tint, IReadOnlySet<string>? selected,
        bool emptyInColour = false, bool hidden = false, IReadOnlySet<string>? leftOut = null, StillLook? look = null)
    {
        var (frontAt, deep) = look is null ? (0, 0) : Depth(look);
        var surfaces = project.Stage.Surfaces;
        for (var i = 0; i < surfaces.Length; i++)
        {
            var s = surfaces[i];
            if (!Shows(s, hidden, leftOut) || s.Opacity <= 0 || resources.Mesh(s.MeshId) is not { } mesh || mesh.TriangleCount == 0)
                continue;
            var gpu = OnGpu(mesh, s.Faces);
            if (gpu.IndexCount == 0)
                continue;
            var mask = resources.SurfaceMask(s.Id);
            var maskTexture = mask is null ? _services.White : _caches.Coverage(mask);
            var draw = Placed(list.Draw(_stage, Surface), viewProj, eye, boundsMin, boundsMax, s.Transform)
                .Set(ProgramIds.Stage.uOpacity, (float)Math.Clamp(s.Opacity, 0, 1))
                .SetInt(ProgramIds.Stage.uHasMask, mask is null ? 0 : 1)
                .Texture(ProgramIds.Stage.uMask, maskTexture)
                .Set(ProgramIds.Stage.uProjector, Matrix4x4.Identity);
            var isSelected = selected?.Contains(s.Id) == true;
            if (tint || (emptyInColour && s.Content.Source.IsNone))
            {
                var c = ColorRgb.Parse(s.Color, new ColorRgb(0.6f, 0.6f, 0.6f));
                if (look is not null)
                {
                    if (StageViews.IsScreen(s))
                        c = tint ? ColorRgb.Lerp(c, ScreenBlue, 0.8f) : DarkGlass;
                    draw.SetInt(ProgramIds.Stage.uMode, 7)
                        .Set(ProgramIds.Stage.uColorA, c.R, c.G, c.B, 1)
                        .Set(ProgramIds.Stage.uParams, (float)look.Front.X, (float)look.Front.Z, (float)frontAt, (float)deep)
                        .Set(ProgramIds.Stage.uBoundsMin, (float)look.Min.X, (float)look.Min.Y, (float)look.Min.Z)
                        .Set(ProgramIds.Stage.uBoundsMax, (float)look.Max.X, (float)look.Max.Y, (float)look.Max.Z)
                        .Texture(ProgramIds.Stage.uSource, _services.Black)
                        .Indexed(gpu.Mesh, gpu.IndexCount);
                    continue;
                }
                draw.SetInt(ProgramIds.Stage.uMode, 5)
                    .Set(ProgramIds.Stage.uColorA, c.R, c.G, c.B, 1)
                    .Set(ProgramIds.Stage.uColorB, 1f, 0.85f, 0.2f, isSelected ? 0.45f : 0)
                    .Texture(ProgramIds.Stage.uSource, _services.Black);
            }
            else if (sources.EffectOf(s.Content.Source) is { } effect)
            {
                // The effect's own time, as it draws anywhere else: its origin moves it here too, and the shader is handed the small
                // number of seconds since that origin, never the leader's.
                var uniforms = EffectUniforms.For(GeneratorCatalog.Find(effect.Kind)!, effect.Params);
                uniforms.Apply(draw, sources.EffectFrame(effect, in frame).Seconds);
                draw.Texture(ProgramIds.Stage.uSource, _services.Black);
            }
            else
            {
                var texture = _textures[i] ?? _services.Black;
                SetContent(draw, project, s.Content, texture);
                draw.Texture(ProgramIds.Stage.uSource, texture);
            }
            draw.Indexed(gpu.Mesh, gpu.IndexCount);
            if (isSelected)
            {
                Placed(list.Draw(_stage, Edges), viewProj, eye, boundsMin, boundsMax, s.Transform)
                    .SetInt(ProgramIds.Stage.uMode, 6)
                    .Set(ProgramIds.Stage.uColorA, 1f, 0.85f, 0.2f, 1)
                    .Set(ProgramIds.Stage.uOpacity, 1f)
                    .SetInt(ProgramIds.Stage.uHasMask, 0)
                    .Texture(ProgramIds.Stage.uMask, maskTexture)
                    .Texture(ProgramIds.Stage.uSource, _services.Black)
                    .Set(ProgramIds.Stage.uProjector, Matrix4x4.Identity)
                    .Indexed(gpu.Mesh, gpu.IndexCount);
            }
        }
    }

    /// <summary>A stage draw's camera and its surface's placement: the view-projection, the eye, the stage's bounds, the model and
    /// normal matrices.</summary>
    private static DrawBuilder Placed(DrawBuilder draw, Matrix4x4 viewProj, Vec3d eye, Vec3d boundsMin, Vec3d boundsMax, Transform3 transform)
    {
        draw.Set(ProgramIds.Stage.uViewProj, viewProj)
            .Set(ProgramIds.Stage.uEye, (float)eye.X, (float)eye.Y, (float)eye.Z)
            .Set(ProgramIds.Stage.uBoundsMin, (float)boundsMin.X, (float)boundsMin.Y, (float)boundsMin.Z)
            .Set(ProgramIds.Stage.uBoundsMax, (float)boundsMax.X, (float)boundsMax.Y, (float)boundsMax.Z);
        SetTransform(draw, transform);
        return draw;
    }

    /// <summary>How far along its front's direction the front of what a still frames is, and how deep that is.</summary>
    private static (double At, double Deep) Depth(StillLook look)
    {
        var (a, b) = (Vec3d.Dot(look.Min, look.Front), Vec3d.Dot(look.Max, look.Front));
        return (Math.Max(a, b), Math.Abs(a - b));
    }

    /// <summary>The size a generator draws at to fill a surface undistorted, no larger than the size given: the shape its whole picture has
    /// where the surface shows it, read off the surface's largest triangle, or the shape of the viewpoint it is projected from. The size
    /// given where the surface says nothing of a shape.</summary>
    private static (int Width, int Height) Shaped(Surface s, Project project, MeshData? mesh, int width, int height)
    {
        var aspect = 0.0;
        if (s.Content.Mode == SurfaceMapping.Projection)
        {
            if (s.Content.ViewpointId is { } id && project.Stage.Viewpoints.Find(id) is { Intrinsics: { Width: > 0, Height: > 0 } lens })
                aspect = lens.Width / (double)lens.Height;
        }
        else if (s.Content.Mode != SurfaceMapping.CanvasRegion && mesh is { HasUvs: true })
        {
            var region = s.Content.Region;
            aspect = Aspect(s, mesh) * (region.IsEmpty ? 1 : region.H / region.W);
        }
        if (!(aspect >= 1.0 / 64 && aspect <= 64))
            return (width, height);
        return aspect * height > width
            ? (width, Math.Max(16, (int)Math.Round(width / aspect)))
            : (Math.Max(16, (int)Math.Round(height * aspect)), height);
    }

    /// <summary>How many times as wide as high in the world a square of a surface's own coordinates is, on its largest triangle that has
    /// any; 0 when none has.</summary>
    private static double Aspect(Surface s, MeshData mesh)
    {
        var (largest, aspect) = (0.0, 0.0);
        var count = s.Faces.IsDefaultOrEmpty ? mesh.TriangleCount : s.Faces.Length;
        for (var n = 0; n < count; n++)
        {
            var t = s.Faces.IsDefaultOrEmpty ? n : s.Faces[n];
            if (t < 0 || t >= mesh.TriangleCount)
                continue;
            var (a, b, c) = mesh.Triangle(t);
            var (ab, ac) = (mesh.Uv(b) - mesh.Uv(a), mesh.Uv(c) - mesh.Uv(a));
            var turn = ab.X * ac.Y - ab.Y * ac.X;
            if (Math.Abs(turn) < 1e-12)
                continue;
            var at = s.Transform.Apply(mesh.Position(a));
            var (p, q) = (s.Transform.Apply(mesh.Position(b)) - at, s.Transform.Apply(mesh.Position(c)) - at);
            var area = Vec3d.Cross(p, q).Length;
            if (area <= largest)
                continue;
            var (u, v) = ((p * ac.Y - q * ab.Y).Length, (q * ab.X - p * ac.X).Length);
            (largest, aspect) = (area, v > 0 ? u / v : 0);
        }
        return aspect;
    }

    private GpuTexture?[] _textures = new GpuTexture?[16];
    private GpuTexture?[] _chained = new GpuTexture?[16];
    private Surface?[] _chainedFor = new Surface?[16];
    private long[] _chainedFrame = new long[16];

    /// <summary>A chained surface's content this frame: made once (at the frame's chain size, with <see cref="ChainContext"/>) and
    /// passed through the frame's passes, then kept by its place in the surface list for the frame's other passes. Outside the
    /// frame's passes (a preview after the frame) a surface the frame did not draw is resolved as an unchained one is.</summary>
    private GpuTexture Chained(int i, Surface s, SourceResolver sources, int width, int height, GeneratorContext context)
    {
        var frame = sources.FrameNumber;
        if (_chainedFrame[i] == frame && ReferenceEquals(_chainedFor[i], s))
            return _chained[i]!;
        if (!sources.RunsPasses)
            return sources.Resolve(s.Content.Source, width, height, context);
        var (w, h) = _chainWidth > 0 && _chainHeight > 0 ? (_chainWidth, _chainHeight) : (width, height);
        var picture = sources.SurfacePicture(s, sources.Resolve(s.Content.Source, w, h, ChainContext));
        _chained[i] = picture;
        _chainedFor[i] = s;
        _chainedFrame[i] = frame;
        return picture;
    }

    /// <summary>A pixel quad's GPU triangles, kept while its quad (by reference) and the raster size stay the same.</summary>
    private sealed class PixelEntry : IDisposable
    {
        public required PixelQuad Quad { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required GpuBuffer Buffer { get; init; }
        public required GpuMesh Mesh { get; init; }
        public required int Count { get; init; }
        public long LastUsed;

        public void Dispose()
        {
            Mesh.Dispose();
            Buffer.Dispose();
        }
    }

    internal static readonly VertexAttribute[] PixelLayout =
    [
        new(0, 2, PixelQuadMath.VertexFloats * 4, 0),
        new(1, 3, PixelQuadMath.VertexFloats * 4, 8),
    ];

    /// <summary>Frames without a draw after which a pixel quad's GPU triangles are let go.</summary>
    private const int PixelIdlePasses = 240;

    private readonly Dictionary<string, PixelEntry> _pixels = new(StringComparer.Ordinal);
    private readonly List<string> _pixelStale = [];
    private long _pixelPass;
    private GpuTexture? _uvChecker;

    /// <summary>Pixel quads built so far (a quad that keeps coming back unchanged is built once).</summary>
    public int PixelQuadBuilds { get; private set; }

    /// <summary>The test card a quad shows until it is given a source (the UV checker, labelled squares A1, B2…), drawn once.</summary>
    private GpuTexture UvChecker()
    {
        if (_uvChecker is not null)
            return _uvChecker;
        const int Size = 1024;
        var kind = GeneratorCatalog.Find("pattern.uvchecker")!;
        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(Size, Size, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul));
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        {
            var pattern = new Generators.Skia.UvCheckerPattern();
            pattern.Draw(new Generators.Skia.PatternCanvas(canvas, _services.Kit, Size, Size, kind, ParamSet.Empty, new GeneratorContext("Quad", 0, "#FFFFFF", false)));
            canvas.Flush();
        }
        _uvChecker = _services.Device.CreateTexture(new TextureDesc(Size, Size, TextureFormat.Rgba8, FrameLists.Uploaded));
        RenderServices.Upload(_services.List, _uvChecker, bitmap);
        return _uvChecker;
    }

    /// <summary>Every visible pixel quad of this projector over what the pass drew, into the open pass: depth test off, its content
    /// through its own homogeneous coordinates, the surface mask and the opacity as for a stage surface. Its texture was resolved with
    /// the 3D surfaces' (a source may draw, and must not between this pass's draws).</summary>
    private void DrawPixelSurfaces(ICommandList list, RenderTarget target, Project project, IStageResources resources, string projectorId)
    {
        _pixelPass++;
        var surfaces = project.Stage.Surfaces;
        for (var i = 0; i < surfaces.Length; i++)
        {
            var s = surfaces[i];
            if (s.Pixel is not { } quad || _textures[i] is not { } texture || !string.Equals(quad.ProjectorId, projectorId, StringComparison.Ordinal))
                continue;
            if (PixelGeometry(s.Id, quad, target.Width, target.Height) is not { } entry)
                continue;
            var r = s.Content.Region;
            var mask = resources.SurfaceMask(s.Id);
            list.Draw(_pixel, Flat)
                .Set("uTarget", (float)target.Width, (float)target.Height)
                .Set("uRegion", (float)r.X, (float)r.Y, (float)(r.IsEmpty ? 1 : r.W), (float)(r.IsEmpty ? 1 : r.H))
                .Set("uOpacity", (float)Math.Clamp(s.Opacity, 0, 1))
                .SetInt("uHasMask", mask is null ? 0 : 1)
                .Texture("uMask", mask is null ? _services.White : _caches.Coverage(mask))
                .Texture("uSource", texture)
                .Vertices(entry.Mesh, entry.Count);
        }
        if (_pixelPass % 60 == 0)
            SweepPixels();
    }

    private PixelEntry? PixelGeometry(string surfaceId, PixelQuad quad, int width, int height)
    {
        if (_pixels.TryGetValue(surfaceId, out var e) && ReferenceEquals(e.Quad, quad) && e.Width == width && e.Height == height)
        {
            e.LastUsed = _pixelPass;
            return e;
        }
        if (e is not null)
        {
            e.Dispose();
            _pixels.Remove(surfaceId);
        }
        if (PixelQuadShape.Of(quad) is not { } shape)
            return null;
        var count = PixelQuadMath.VertexCount(quad);
        var data = new float[count * PixelQuadMath.VertexFloats];
        PixelQuadMath.WriteVertices(shape, width, height, data);
        var device = _services.Device;
        var buffer = device.CreateBuffer(new BufferDesc(0, BufferUsage.Vertex));
        device.SetBufferData<float>(buffer, data);
        var mesh = device.CreateMesh(PixelLayout, buffer);
        e = new PixelEntry { Quad = quad, Width = width, Height = height, Buffer = buffer, Mesh = mesh, Count = count, LastUsed = _pixelPass };
        _pixels[surfaceId] = e;
        PixelQuadBuilds++;
        return e;
    }

    private void SweepPixels()
    {
        foreach (var (id, e) in _pixels)
            if (_pixelPass - e.LastUsed > PixelIdlePasses)
                _pixelStale.Add(id);
        foreach (var id in _pixelStale)
        {
            _pixels[id].Dispose();
            _pixels.Remove(id);
        }
        _pixelStale.Clear();
    }

    /// <summary>The content uniforms of a surface: mode 0 through its UVs (Region offsets and scales them in
    /// UV units; a canvas region is in canvas pixels), mode 1 projected from its viewpoint.</summary>
    private static void SetContent(DrawBuilder p, Project project, SurfaceContent content, GpuTexture texture)
    {
        var r = content.Region;
        switch (content.Mode)
        {
            case SurfaceMapping.CanvasRegion:
            {
                double cw = texture.Width, ch = texture.Height;
                if (content.Source.Kind == SourceKind.Canvas && project.FindCanvas(content.Source.Id) is { } canvas)
                    (cw, ch) = (canvas.Width, canvas.Height);
                p.SetInt(ProgramIds.Stage.uMode, 0);
                p.Set(ProgramIds.Stage.uRegion, (float)(r.X / cw), (float)(r.Y / ch), (float)(r.W / cw), (float)(r.H / ch));
                break;
            }
            case SurfaceMapping.Projection when content.ViewpointId is { } vid && project.Stage.Viewpoints.Find(vid) is { } vp:
            {
                var (view, proj) = CameraModel.GlMatrices(vp.Intrinsics, vp.Pose, 0.01, 10000);
                p.SetInt(ProgramIds.Stage.uMode, 1);
                p.Set(ProgramIds.Stage.uProjector, view * proj);
                p.Set(ProgramIds.Stage.uRegion, (float)r.X, (float)r.Y, (float)(r.IsEmpty ? 1 : r.W), (float)(r.IsEmpty ? 1 : r.H));
                break;
            }
            default:
                p.SetInt(ProgramIds.Stage.uMode, 0);
                p.Set(ProgramIds.Stage.uRegion, (float)r.X, (float)r.Y, (float)(r.IsEmpty ? 1 : r.W), (float)(r.IsEmpty ? 1 : r.H));
                break;
        }
    }

    /// <summary>The model matrix (row-vector form: world = R·(S∘local) + P) and the normal matrix R·S⁻¹.</summary>
    private static void SetTransform(DrawBuilder p, Transform3 t)
    {
        var r = Mat3d.FromRotationVector(t.Rotation);
        var s = t.Scale;
        var model = new Matrix4x4(
            (float)(r.M00 * s.X), (float)(r.M10 * s.X), (float)(r.M20 * s.X), 0,
            (float)(r.M01 * s.Y), (float)(r.M11 * s.Y), (float)(r.M21 * s.Y), 0,
            (float)(r.M02 * s.Z), (float)(r.M12 * s.Z), (float)(r.M22 * s.Z), 0,
            (float)t.Position.X, (float)t.Position.Y, (float)t.Position.Z, 1);
        p.Set(ProgramIds.Stage.uModel, model);
        static double Inv(double v) => Math.Abs(v) < 1e-12 ? 0 : 1 / v;
        var normal = new Matrix3x3(
            (float)(r.M00 * Inv(s.X)), (float)(r.M01 * Inv(s.Y)), (float)(r.M02 * Inv(s.Z)),
            (float)(r.M10 * Inv(s.X)), (float)(r.M11 * Inv(s.Y)), (float)(r.M12 * Inv(s.Z)),
            (float)(r.M20 * Inv(s.X)), (float)(r.M21 * Inv(s.Y)), (float)(r.M22 * Inv(s.Z)));
        p.Set(ProgramIds.Stage.uNormalMat, normal);
    }

    private void AddFrustum(Projector pj, double distance, ColorRgb c, (Vec3d On, Vec3d Across)? screen = null)
    {
        var k = pj.Intrinsics;
        Span<Vec3d> far = stackalloc Vec3d[4];
        ReadOnlySpan<Vec2d> corners = [new(0, 0), new(k.Width, 0), new(k.Width, k.Height), new(0, k.Height)];
        for (var i = 0; i < 4; i++)
        {
            var dir = CameraModel.PixelRayCamera(corners[i], k, pj.Lens);
            var cam = dir / Math.Max(1e-6, dir.Z) * distance;
            far[i] = pj.Pose.CameraToWorldPoint(cam);
            if (screen is not { } s)
                continue;
            var ray = far[i] - pj.Pose.Position;
            far[i] = pj.Pose.Position + ray * (Vec3d.Dot(s.On - pj.Pose.Position, s.Across) / Vec3d.Dot(ray, s.Across));
        }
        for (var i = 0; i < 4; i++)
        {
            AddLine(pj.Pose.Position, far[i], c.R, c.G, c.B, 1);
            AddLine(far[i], far[(i + 1) % 4], c.R, c.G, c.B, 1);
        }
        // The top edge marked, so a frustum shows which way its picture is up.
        var top = (far[0] + far[1]) * 0.5;
        var lift = pj.Pose.CameraToWorld * new Vec3d(0, -distance * 0.08, 0);
        AddLine(far[0], top + lift, c.R, c.G, c.B, 1);
        AddLine(top + lift, far[1], c.R, c.G, c.B, 1);
    }

    /// <summary>A projector's lines in a still: from its lens to the corners of what it lights on the screen its middle falls on, and
    /// round them, with the mark that says which way is up.</summary>
    private void AddCone(Projector pj, Project project, EditorCamera camera, StillLook look, IStageResources resources)
    {
        var c = ColorRgb.Parse(pj.Color, ColorRgb.White);
        var from = pj.Pose.Position;
        var ray = pj.Pose.CameraToWorld * Vec3d.UnitZ;
        (double Away, Vec3d Across)? hit = null;
        foreach (var s in project.Stage.Surfaces)
        {
            if (!Shows(s, camera.ShowHidden, camera.LeftOut) || !StageViews.IsScreen(s) || resources.Mesh(s.MeshId) is not { VertexCount: > 0 } mesh)
                continue;
            var gpu = OnGpu(mesh, s.Faces);
            if (Met(StageBox.Of(s, gpu.Min, gpu.Max), from, ray) is { } met && !(hit?.Away <= met.Away))
                hit = met;
        }
        if (hit is { } at && Reaches(pj, at.Across))
            AddFrustum(pj, at.Away, c, (from + ray * at.Away, at.Across));
        else
            AddFrustum(pj, hit?.Away ?? Math.Max(0.3, Vec3d.Distance((look.Min + look.Max) * 0.5, from)), c);
    }

    /// <summary>Where a ray from outside a box meets it: how far along, and the way the side it meets looks; null where it does not.</summary>
    private static (double Away, Vec3d Across)? Met(StageBox box, Vec3d from, Vec3d ray)
    {
        var (near, far, across) = (0.0, double.MaxValue, Vec3d.Zero);
        foreach (var axis in (ReadOnlySpan<Vec3d>)[Vec3d.UnitX, Vec3d.UnitY, Vec3d.UnitZ])
        {
            var (at, along, lo, hi) = (Vec3d.Dot(from, axis), Vec3d.Dot(ray, axis), Vec3d.Dot(box.Min, axis), Vec3d.Dot(box.Max, axis));
            if (Math.Abs(along) < 1e-9)
            {
                if (at < lo || at > hi)
                    return null;
                continue;
            }
            var (a, b) = ((lo - at) / along, (hi - at) / along);
            if (Math.Min(a, b) > near)
                (near, across) = (Math.Min(a, b), axis);
            far = Math.Min(far, Math.Max(a, b));
        }
        return near > 0 && near <= far ? (near, across) : null;
    }

    /// <summary>Whether all four corners of a projector's light meet the plane its middle meets within twice as far.</summary>
    private static bool Reaches(Projector pj, Vec3d across)
    {
        var k = pj.Intrinsics;
        var middle = Vec3d.Dot(pj.Pose.CameraToWorld * Vec3d.UnitZ, across);
        foreach (var corner in (ReadOnlySpan<Vec2d>)[new(0, 0), new(k.Width, 0), new(k.Width, k.Height), new(0, k.Height)])
        {
            var dir = CameraModel.PixelRayCamera(corner, k, pj.Lens);
            var along = Vec3d.Dot(pj.Pose.CameraToWorld * (dir / Math.Max(1e-6, dir.Z)), across);
            if (!(along * Math.Sign(middle) > Math.Abs(middle) / 2))
                return false;
        }
        return true;
    }

    private void AddLine(Vec3d a, Vec3d b, float r, float g, float bl, float alpha)
    {
        if ((_lineCount + 2) * LineFloats > _lines.Length)
            Array.Resize(ref _lines, _lines.Length * 2);
        Put(a, r, g, bl, alpha);
        Put(b, r, g, bl, alpha);
    }

    private void Put(Vec3d v, float r, float g, float b, float a)
    {
        var o = _lineCount * LineFloats;
        _lines[o] = (float)v.X;
        _lines[o + 1] = (float)v.Y;
        _lines[o + 2] = (float)v.Z;
        _lines[o + 3] = r;
        _lines[o + 4] = g;
        _lines[o + 5] = b;
        _lines[o + 6] = a;
        _lineCount++;
    }

    /// <summary>The floor and frusta into the open pass (their vertices set before it began).</summary>
    private void DrawLines(ICommandList list, Matrix4x4 viewProj, DrawState state) => DrawLines(list, viewProj, state, 0, _lineCount);

    private void DrawLines(ICommandList list, Matrix4x4 viewProj, DrawState state, int first, int count)
    {
        if (count == 0)
            return;
        list.Draw(_lineProgram, state).Set("uViewProj", viewProj).Vertices(_lineMesh, count, first);
    }

    public void Dispose()
    {
        _lineMesh.Dispose();
        _lineBuffer.Dispose();
        foreach (var e in _pixels.Values)
            e.Dispose();
        _pixels.Clear();
        _uvChecker?.Dispose();
    }
}
