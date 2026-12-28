using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Wire;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Tests.Rendering;
using SkiaSharp;

namespace PlayMap.Engine.Tests.Stills;

/// <summary>STAGE STILL on the real renderer: the files it writes are the stage, at their whole size, and the crew's pictures hold nothing
/// of the content.</summary>
[Collection("render host")]
public sealed class StageStillFileTests
{
    private static readonly StillLimits Slow = new() { Wait = HostRig.Patience, SettleFor = HostRig.Patience };

    private static Project Stage(string colour)
    {
        MeshAsset Of(string id, double w, double h) => new(id, id, MeshOrigin.Primitive, "", "", "plane", ParamSet.Empty.With("width", w).With("height", h), 0, 0);
        Surface On(string id, string mesh, Vec3d at, SourceRef source) => new(id, id, mesh, Transform3.Identity with { Position = at }, [],
            SurfaceContent.Empty with { Source = source }, 1, [], true, false, "#C04020", []);
        return Project.CreateDefault("Files") with
        {
            Stage = PlayMap.Core.Model.Stage.Empty with
            {
                Meshes = [Of("ms_screen", 6, 3), Of("ms_side", 2, 3)],
                Surfaces = [On("sf_screen", "ms_screen", new Vec3d(0, 2.5, 0), SourceRef.Solid(colour)), On("sf_side", "ms_side", new Vec3d(5, 2.5, 0), SourceRef.None)],
            },
        };
    }

    [Fact]
    public async Task TheFilesAreTheStageAndTheCrewsAreTheSameWhateverTheContentIs()
    {
        var folder = Directory.CreateTempSubdirectory("playmap-stills-");
        try
        {
            await using var rig = HostRig.Start(Stage("#00FF00"));
            rig.Engine.StillsWithin = Slow;
            await rig.Ok("PROJECT SAVE " + WireGrammar.Quote(Path.Combine(folder.FullName, "show.playmap")));

            async Task<byte[][]> Files(string line, int count)
            {
                await rig.Ok(line);
                await rig.Engine.WhenStilled.WaitAsync(HostRig.Patience * 4);
                var end = rig.Engine.Stills!;
                Assert.True(end.State == "done", end.Words);
                Assert.Equal(count, end.Files.Length);
                return [.. end.Files.Select(f => File.ReadAllBytes(Path.Combine(folder.FullName, f)))];
            }

            var pictures = await Files("STAGE STILL ALL", 3);
            Assert.All(pictures, p => Assert.Equal((1920, 1080), (StageStillVerbTests.PngOf(p).Width, StageStillVerbTests.PngOf(p).Height)));
            using var front = SKBitmap.Decode(pictures[0]);
            int Count(Func<SKColor, bool> like) => front.Pixels.Count(like);
            var green = Count(c => c is { Red: < 20, Green: > 200, Blue: < 20 });
            var red = Count(c => c.Red > 60 && c.Red > 2 * c.Green && c.Green > c.Blue);
            // A screen of 6 by 3 and a wall of 2 by 3 beside it: three times the area, both of them well in the picture.
            Assert.True(green > 200_000, $"{green} of the screen");
            Assert.InRange((double)green / red, 2.7, 3.3);

            var crew = await Files("STAGE STILL ALL CREW", 3);
            await rig.Ok("SURFACE SOURCE sf_screen color:#FF00FF");
            Assert.NotEqual(pictures[0], (await Files("STAGE STILL FRONT", 1))[0]);
            var again = await Files("STAGE STILL ALL CREW", 3);
            Assert.All(Enumerable.Range(0, 3), i => Assert.Equal(crew[i], again[i]));
            Assert.Equal(6 + 3 + 1, Directory.GetFiles(Path.Combine(folder.FullName, "stills")).Length);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
