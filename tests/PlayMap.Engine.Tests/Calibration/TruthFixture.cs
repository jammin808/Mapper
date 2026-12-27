using System.Text.Json;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Scan;
using PlayMap.Engine.Scanning;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>What the room adds to a picture: how bright the projector's white is of what the picture has, the room's own light as a share
/// of that white, and the camera's noise in levels of 255.</summary>
internal sealed record TruthRoom(double White, double Light, double Noise)
{
    /// <summary>The pictures as they were made.</summary>
    public static readonly TruthRoom Dark = new(1, 0, 0);

    /// <summary>A hall with its lights half up and a small sensor.</summary>
    public static readonly TruthRoom Lit = new(1, 0.2, 2);

    /// <summary>The room nearly as bright as the projector.</summary>
    public static readonly TruthRoom Harsh = new(0.6, 0.8, 3);
}

/// <summary>How a set is scanned: through a camera that was calibrated or one whose zoom is a guess, alone or into the stage's model, with
/// the lens shift told or not, and with the row pictures of another set (a camera knocked between the two halves).</summary>
internal sealed record TruthCase(string Set)
{
    public bool Calibrated { get; init; } = true;

    public bool IntoModel { get; init; }

    public bool ShiftTold { get; init; } = true;

    public TruthRoom Room { get; init; } = TruthRoom.Dark;

    /// <summary>The set the row pictures come from ("" its own).</summary>
    public string RowsOf { get; init; } = "";

    /// <summary>The lens typed in, when it is not the camera's own.</summary>
    public LensDistortion? LensTyped { get; init; }

    /// <summary>Which noise the camera draws.</summary>
    public ulong Seed { get; init; } = 1;
}

/// <summary>Scans solved from <c>given</c> alone: the folder is copied away from the truth, and every solve reads the copy. The solve is the
/// one an operator's scan takes: the scan's decoder, then <see cref="ScanSolver.Solve"/>.</summary>
public sealed class TruthFixture : IDisposable
{
    private const string Camera = "cm_truth", Projector = "pj_truth";

    public TruthFixture()
    {
        Folder = Directory.CreateTempSubdirectory("playmap-truth-").FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(TruthFiles.Folder, "given")))
            File.Copy(file, Path.Combine(Folder, Path.GetFileName(file)));
    }

    /// <summary>The copy of <c>given</c>.</summary>
    public string Folder { get; }

    public void Dispose() => Directory.Delete(Folder, recursive: true);

    internal ScanOutcome Scan(TruthCase of)
    {
        using var given = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Folder, of.Set + ".json")));
        var c = given.RootElement.GetProperty("camera");
        var p = given.RootElement.GetProperty("projector");
        var view = new ScanCameraView(Camera, "Camera",
            Intrinsics.FromFieldOfView(TruthFiles.CameraWidth, TruthFiles.CameraHeight,
                c.GetProperty(of.Calibrated ? "calibratedFieldOfViewDegrees" : "fieldOfViewDegrees").GetDouble()),
            of.LensTyped ?? Lens(c.GetProperty("lens")), new Pose(Point(c.GetProperty("position")), Point(c.GetProperty("rotation"))), of.Calibrated);
        // The projector's aim is not given: nobody measures it, and a solve that leant on it would show.
        var projector = new Projector(Projector, "Projector",
            Intrinsics.FromThrowRatio(TruthFiles.ProjectorWidth, TruthFiles.ProjectorHeight, p.GetProperty("throwRatio").GetDouble(),
                shiftY: of.ShiftTold ? p.GetProperty("lensShiftUp").GetDouble() : 0),
            LensDistortion.None, new Pose(Point(p.GetProperty("position")), Vec3d.Zero), 0, "#ffffff", false, [], SolveLocks.None, 0);

        var plan = TruthFiles.Plan();
        var map = new StructuredLightDecoder(plan).Decode(TruthFiles.CameraWidth, TruthFiles.CameraHeight, Pictures(of, plan.Count));
        var capture = new ProjectorCapture(projector, TruthFiles.ProjectorWidth, TruthFiles.ProjectorHeight, map, ScanQuality.Assess(map));
        var model = of.IntoModel ? new MeshRaycaster(Mesh(given.RootElement.GetProperty("model"))) : null;
        var solved = ScanSolver.Solve(view, [capture], new ScanSolveOptions { Model = model }, CancellationToken.None);
        return new ScanOutcome("sc_truth", of.Set, Camera, false, "", solved, [], []);
    }

    /// <summary>The scan's pictures in the case's room: scaled, lit and made noisy as a sensor's would be, then kept to 8 bits.</summary>
    private byte[][] Pictures(TruthCase of, int count)
    {
        const int Size = TruthFiles.CameraWidth * TruthFiles.CameraHeight;
        var strip = TruthPng.Read(Path.Combine(Folder, of.Set + ".png"), TruthFiles.CameraWidth, count * TruthFiles.CameraHeight);
        if (of.RowsOf.Length > 0)
            TruthPng.Read(Path.Combine(Folder, of.RowsOf + ".png"), TruthFiles.CameraWidth, (count - TruthFiles.FirstRowPicture) * TruthFiles.CameraHeight)
                .CopyTo(strip, TruthFiles.FirstRowPicture * Size);
        // The projector's white in the pictures: 0.75 of the camera's full scale.
        const double White = 0.75 * 255;
        var room = of.Room;
        var noise = new Pcg32(of.Seed);
        var pictures = new byte[count][];
        for (var i = 0; i < count; i++)
        {
            pictures[i] = strip.AsSpan(i * Size, Size).ToArray();
            if (room == TruthRoom.Dark)
                continue;
            for (var k = 0; k < Size; k++)
                pictures[i][k] = (byte)Math.Clamp(Math.Round((pictures[i][k] + White * room.Light) * room.White + noise.NextGaussian() * room.Noise), 0, 255);
        }
        return pictures;
    }

    private static Vec3d Point(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble());

    private static LensDistortion Lens(JsonElement e) =>
        new(e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble(), e[3].GetDouble(), e[4].GetDouble());

    internal static MeshData Mesh(JsonElement e) => new(
        [.. e.GetProperty("vertices").EnumerateArray().SelectMany(v => v.EnumerateArray()).Select(x => x.GetSingle())], [], [],
        [.. e.GetProperty("triangles").EnumerateArray().SelectMany(t => t.EnumerateArray()).Select(x => x.GetUInt32())]);
}
