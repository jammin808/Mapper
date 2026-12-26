using System.Text.Json;
using PlayMap.Core.Calibration;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan;
using PlayMap.Engine.Scanning;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>A device as a scan finds it and as the project was told it is.</summary>
internal sealed record ComputedDevice(DeviceView True, DeviceView Told)
{
    /// <summary>Where it stands for the row pictures (null: it did not move).</summary>
    public DeviceView? ForRows { get; init; }

    public DeviceView AtTheEnd => ForRows ?? True;
}

/// <summary>
/// A scan worked out and not photographed: each camera pixel's ray meets the surface, and the projector's own model says which pixel lit
/// it, with a tenth of a pixel of noise. PlayMap's camera model and ray caster make the pairs, so nothing here proves its optics, which is
/// the pictures' work. It is for what can be asked without them: a scan told something untrue, or moved half way, in many places.
/// </summary>
internal sealed record ComputedScan(MeshData Surface, ComputedDevice Camera, params ComputedDevice[] Projectors)
{
    private const double Nearer = 0.5;

    /// <summary>What each pair is off by on its own, each way (projector pixels, one standard deviation).</summary>
    public double Noise { get; init; } = 0.1;

    /// <summary>Which noise is drawn.</summary>
    public ulong Seed { get; init; } = 1;

    public bool Calibrated { get; init; } = true;

    /// <summary>Solved into this model of the stage (null: alone).</summary>
    public MeshData? Model { get; init; }

    public ScanSolution Solve()
    {
        var caster = new MeshRaycaster(Surface);
        var noise = new Pcg32(Seed);
        var captures = Projectors.Select((p, j) =>
        {
            var map = Pairs(caster, p, noise);
            var told = new Projector("pj_" + j, "P" + j, p.Told.Intrinsics, p.Told.Lens, p.Told.Pose, 0, "#ffffff", false, [], SolveLocks.None, 0);
            return new ProjectorCapture(told, p.True.Intrinsics.Width, p.True.Intrinsics.Height, map, ScanQuality.Assess(map));
        }).ToArray();
        return ScanSolver.Solve(new ScanCameraView("cm", "Camera", Camera.Told.Intrinsics, Camera.Told.Lens, Camera.Told.Pose, Calibrated), captures,
            new ScanSolveOptions { Model = Model is null ? null : new MeshRaycaster(Model) }, CancellationToken.None);
    }

    /// <summary>The judge of one projector as it stands once the scan is over.</summary>
    public TruthJudge Judge(int which = 0)
    {
        var caster = new MeshRaycaster(Surface);
        var p = Projectors[which].AtTheEnd;
        var lit = new List<(Vec2d, Vec3d, Vec3d)>();
        for (var y = 4.5; y < p.Intrinsics.Height; y += 8)
            for (var x = 4.5; x < p.Intrinsics.Width; x += 8)
            {
                var ray = p.Ray(new Vec2d(x, y));
                if (caster.Cast(ray) is { } hit)
                    lit.Add((new Vec2d(x, y), hit.Point, hit.Point - ray.Direction * (Nearer / Math.Abs(ray.Direction.Z))));
            }
        var c = Camera.AtTheEnd;
        var seen = new List<(int, int, Vec3d)>();
        for (var y = 4; y < c.Intrinsics.Height; y += 8)
            for (var x = 4; x < c.Intrinsics.Width; x += 8)
            {
                if (caster.Cast(c.Ray(new Vec2d(x + 0.5, y + 0.5))) is { } hit)
                    seen.Add((x, y, hit.Point));
            }
        return new TruthJudge([.. lit], [.. seen], p.Intrinsics.Fx);
    }

    /// <summary>What the camera decodes of one projector.</summary>
    public CorrespondenceMap Pairs(MeshRaycaster surface, ComputedDevice p, Pcg32 noise)
    {
        var (cw, ch) = (Camera.True.Intrinsics.Width, Camera.True.Intrinsics.Height);
        var (pw, ph) = (p.True.Intrinsics.Width, p.True.Intrinsics.Height);
        var map = new CorrespondenceMap(cw, ch, pw, ph, new PixelRect(0, 0, pw, ph), ScanAxes.Both, true);
        for (var y = 0; y < ch; y++)
            for (var x = 0; x < cw; x++)
            {
                var pixel = new Vec2d(x + 0.5, y + 0.5);
                if (LitAt(surface, Camera.True, p.True, pixel) is not { } column || LitAt(surface, Camera.AtTheEnd, p.AtTheEnd, pixel) is not { } row)
                    continue;
                var k = y * cw + x;
                map.ProjectorX[k] = (float)(column.X + noise.NextGaussian() * Noise);
                map.ProjectorY[k] = (float)(row.Y + noise.NextGaussian() * Noise);
                map.Confidence[k] = 1;
                map.Flags[k] = DecodeStatus.Valid | DecodeStatus.Lit;
            }
        return map;
    }

    /// <summary>The projector pixel that lights what the camera's pixel sees; null outside the picture or in its shadow.</summary>
    private static Vec2d? LitAt(MeshRaycaster surface, DeviceView camera, DeviceView projector, Vec2d pixel)
    {
        if (surface.Cast(camera.Ray(pixel)) is not { } hit || projector.Project(hit.Point) is not { } at
            || at.X < 0 || at.Y < 0 || at.X > projector.Intrinsics.Width || at.Y > projector.Intrinsics.Height)
            return null;
        var way = hit.Point - projector.Pose.Position;
        return surface.Occluded(new Ray(projector.Pose.Position, way.Normalized()), way.Length - 1e-3) ? null : at;
    }

    // ---- surfaces ----

    /// <summary>The photographed box, or curved wall, as its set gives it.</summary>
    public static MeshData Photographed(string set)
    {
        using var given = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TruthFiles.Folder, "given", set + ".json")));
        return TruthFixture.Mesh(given.RootElement.GetProperty("model"));
    }

    /// <summary>A surface with an upright box standing before it.</summary>
    public static MeshData With(MeshData surface, Vec3d low, Vec3d high)
    {
        var at = (uint)(surface.Positions.Length / 3);
        float[] corners = [.. Enumerable.Range(0, 8).SelectMany(i => new[] { (float)(i % 2 == 0 ? low.X : high.X), (float)(i / 2 % 2 == 0 ? low.Y : high.Y), (float)(i / 4 == 0 ? low.Z : high.Z) })];
        uint[] sides = [0, 1, 3, 0, 3, 2, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 3, 7, 1, 7, 5];
        return new MeshData([.. surface.Positions, .. corners], [], [], [.. surface.Indices, .. sides.Select(i => at + i)]);
    }

    /// <summary>The inside of an upright cylinder that touches z = 0 at x = 0.</summary>
    public static MeshData Curved(double radius, double halfWidth)
    {
        const int Steps = 200;
        var vertices = new List<float>();
        var triangles = new List<uint>();
        for (var i = 0; i <= Steps; i++)
        {
            var x = halfWidth * (2.0 * i / Steps - 1);
            var z = radius - Math.Sqrt(radius * radius - x * x);
            vertices.AddRange([(float)x, -1, (float)z, (float)x, 4, (float)z]);
            if (i == Steps)
                break;
            var at = (uint)(2 * i);
            triangles.AddRange([at, at + 2, at + 3, at, at + 3, at + 1]);
        }
        return new MeshData([.. vertices], [], [], [.. triangles]);
    }
}
