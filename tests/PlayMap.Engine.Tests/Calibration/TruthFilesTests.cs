using System.Text.Json;
using PlayMap.Core.Mapping;
using PlayMap.Core.Scan;
using PlayMap.Core.Storage;
using PlayMap.Engine.Tests.Spine;

namespace PlayMap.Engine.Tests.Calibration;

/// <summary>Where the truth's files lie and what size its pictures are. <c>given</c> is what a scan is solved from, <c>truth</c> what
/// only the judge reads.</summary>
internal static class TruthFiles
{
    public const int ProjectorWidth = 256, ProjectorHeight = 160, CameraWidth = 320, CameraHeight = 240;

    /// <summary>The first row picture: the frames before it are white, black and the column pictures.</summary>
    public const int FirstRowPicture = 16;

    public static string Folder => Path.Combine(NodeExe.RepoRoot(), "tests", "fixtures", "calibration-truth");

    /// <summary>The scan the pictures were made of, as the scan makes it today.</summary>
    public static ScanPlan Plan() => ScanPlan.Create(ProjectorWidth, ProjectorHeight, new ScanPlanOptions { Mode = ScanMode.Robust });

    /// <summary>Every picture of the plan, one above the other.</summary>
    public static byte[] Patterns(ScanPlan plan)
    {
        var size = ProjectorWidth * ProjectorHeight;
        var strip = new byte[plan.Count * size];
        for (var i = 0; i < plan.Count; i++)
        {
            var one = new byte[size];
            plan.Render(i, one);
            one.CopyTo(strip, i * size);
        }
        return strip;
    }
}

/// <summary>The truth PlayMap did not make (tests/fixtures/calibration-truth) as files: the patterns it was made from are still the
/// scan's, its pictures have the stated size, what a scan is given does not whisper the answer, and the shipped code does not know the
/// folder.</summary>
public sealed class TruthFilesTests
{
    /// <summary>What the folder may weigh: every clone of the repository carries it.</summary>
    private const long MostBytes = 1_250_000;

    [Fact]
    public void ThePatternsPhotographedAreTheScansOwn()
    {
        var path = Path.Combine(TruthFiles.Folder, "patterns.png");
        var plan = TruthFiles.Plan();
        var now = TruthFiles.Patterns(plan);
        if (Environment.GetEnvironmentVariable("PLAYMAP_WRITE_FIXTURES") == "1")
            DurableFile.WriteAllBytes(path, PngWriter.Gray8(now, TruthFiles.ProjectorWidth, plan.Count * TruthFiles.ProjectorHeight));
        Assert.Equal(30, plan.Count);
        Assert.Equal(ScanAxis.Columns, plan.Frames[TruthFiles.FirstRowPicture - 1].Axis);
        Assert.Equal(ScanAxis.Rows, plan.Frames[TruthFiles.FirstRowPicture].Axis);
        var photographed = TruthPng.Read(path, TruthFiles.ProjectorWidth, 30 * TruthFiles.ProjectorHeight);
        Assert.True(photographed.AsSpan().SequenceEqual(now),
            "the patterns changed: the pictures in tests/fixtures/calibration-truth are of the old ones. Make them again as its README.md says");
    }

    [Fact]
    public void ThePicturesHaveTheStatedSizeAndTheFolderIsSmall()
    {
        foreach (var name in new[] { "box", "box-lens", "curve", "flat", "square" })
            TruthPng.Read(Path.Combine(TruthFiles.Folder, "given", name + ".png"), TruthFiles.CameraWidth, 30 * TruthFiles.CameraHeight);
        var moved = Path.Combine(TruthFiles.Folder, "given", "box-moved.png");
        TruthPng.Read(moved, TruthFiles.CameraWidth, (30 - TruthFiles.FirstRowPicture) * TruthFiles.CameraHeight);
        Assert.Throws<InvalidDataException>(() => TruthPng.Read(moved, TruthFiles.CameraWidth, 30 * TruthFiles.CameraHeight));

        var bytes = Directory.EnumerateFiles(TruthFiles.Folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Assert.True(bytes < MostBytes, $"tests/fixtures/calibration-truth holds {bytes:N0} bytes, over {MostBytes:N0}");
    }

    /// <summary>A guess close to the truth would let a solve that changes nothing pass. What is handed over exactly is named in the
    /// file, so a reader knows what a scan is not judged on.</summary>
    [Fact]
    public void WhatAScanIsGivenIsNotTheAnswer()
    {
        var files = Directory.GetFiles(Path.Combine(TruthFiles.Folder, "given"), "*.json");
        Assert.Equal(5, files.Length);
        foreach (var file in files)
        {
            using var given = JsonDocument.Parse(File.ReadAllBytes(file));
            using var truth = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TruthFiles.Folder, "truth", Path.GetFileName(file))));
            var camera = given.RootElement.GetProperty("camera");
            var projector = given.RootElement.GetProperty("projector");
            var built = truth.RootElement;
            var cameraZoom = ThrowRatio(built.GetProperty("cameraAsBuilt").GetProperty("horizontalFieldOfViewDegrees").GetDouble());
            var projectorZoom = ThrowRatio(built.GetProperty("projectorAsBuilt").GetProperty("horizontalFieldOfViewDegrees").GetDouble());
            var cameraOff = Math.Abs(ThrowRatio(camera.GetProperty("fieldOfViewDegrees").GetDouble()) / cameraZoom - 1);
            var projectorOff = Math.Abs(projector.GetProperty("throwRatio").GetDouble() / projectorZoom - 1);
            Assert.True(cameraOff >= 0.05, $"{file}: the camera's zoom is given {cameraOff * 100:0.0} % from the truth");
            Assert.True(projectorOff >= 0.05, $"{file}: the projector's zoom is given {projectorOff * 100:0.0} % from the truth");
            Assert.Equal(["camera.calibratedFieldOfViewDegrees", "camera.lens", "camera.position", "camera.rotation", "projector.lensShiftUp", "projector.position", "model"],
                given.RootElement.GetProperty("exact").EnumerateArray().Select(e => e.GetString()));
        }
    }

    [Fact]
    public void TheShippedCodeDoesNotKnowTheFolder()
    {
        var src = Path.Combine(NodeExe.RepoRoot(), "src");
        var naming = Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f) is ".cs" or ".csproj" or ".axaml" or ".json" or ".props")
            .Where(f => !Path.GetRelativePath(src, f).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Where(f => File.ReadAllText(f).Contains("calibration-truth", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Empty(naming);
    }

    /// <summary>Distance over picture width for a horizontal angle of view.</summary>
    private static double ThrowRatio(double degrees) => 0.5 / Math.Tan(degrees * Math.PI / 360);
}
