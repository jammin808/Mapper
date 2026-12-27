using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Rendering;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>A drawing taken in while a picture is on the air changes no pixel of it.</summary>
[Collection("render host")]
public sealed class DrawingAirTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("playmap-drawing-air-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task AWallTakenInBeforeALitSurfaceChangesNothingOnTheAir()
    {
        var project = BlendSolveTests.TwoProjectorsOnAWall(auto3D: false);
        project = project with
        {
            Outputs = [.. project.Outputs.Select(o => o with { Width = 320, Height = 180 })],
            Stage = project.Stage with { Surfaces = [project.Stage.Surfaces[0] with { Content = SurfaceContent.Empty with { Source = SourceRef.Solid("#00FF00") } }] },
        };
        await using var rig = HostRig.Start(project);
        await rig.Ok("PROJECT SAVE " + WireGrammar.Quote(Path.Combine(_folder, "show.playmap")));
        var before = await rig.ReadUntil("op_left", Lit);

        // A wall 8 m by 4 m, 1 m before the lit one, between it and the projectors.
        var drawing = Path.Combine(_folder, "wall.mvr");
        new DrawingFile().Layer("Set").Box(1, "In the way", (8000, 100, 4000), (-4000, -1000, -2000)).Write(drawing);
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(drawing));
        await rig.Engine.WhenDrawn.WaitAsync(HostRig.Patience);
        await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ALL");
        await rig.Engine.WhenDrawn.WaitAsync(HostRig.Patience);
        Assert.Equal(2, rig.Engine.Store.Project.Stage.Surfaces.Length);
        await rig.Host.Stage!.WhenSettledAsync(rig.Engine.Store.Current.Revision).WaitAsync(HostRig.Patience);
        Assert.Equal(before, await rig.Read("op_left"));

        // Shown, it does stand in the way: the frame above was the same because it is hidden, and not because it is elsewhere.
        await rig.Ok($"SURFACE SHOW {rig.Engine.Store.Project.Stage.Surfaces[^1].Id} ON");
        await rig.ReadUntil("op_left", px => !Lit(px));
    }

    private static bool Lit(byte[] bgra)
    {
        for (var i = 0; i < bgra.Length; i += 4)
            if (bgra[i] > 60 || bgra[i + 1] > 60 || bgra[i + 2] > 60)
                return true;
        return false;
    }
}
