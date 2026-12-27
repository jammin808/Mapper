using System.Text.Json.Nodes;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Storage;
using PlayMap.Engine.Tests.Facade;
using PlayMap.Engine.Tests.Spine;

namespace PlayMap.Engine.Tests.Stills;

/// <summary>tests/fixtures/stills.json is STATE's <c>stage.stills</c> as this engine writes it: the desk's tests read it.</summary>
public sealed partial class StageStillVerbTests
{
    [Fact]
    public async Task TheSetsStateIsTheCommittedFixtureTheDeskReads()
    {
        var project = Of(Screen(), Piece("sf_deck", "Deck", new Vec3d(0, 0.5, 1), new Vec3d(8, 1, 1))) with
        {
            Media = [new MediaItem("md_side", "Side.mov", MediaKind.Video, "/clips/side.mov", "", 0, MediaInfo.Unknown, [])],
        };
        project = project with
        {
            Stage = project.Stage with
            {
                Viewpoints = [Seat("vp_f", "Row F")],
                Surfaces = project.Stage.Surfaces.AddRange(Enumerable.Range(1, 5).Select(i => Piece($"sf_h{i}", $"Truss {i}", new Vec3d(i, 6, 0), Unit, visible: false))),
            },
        };
        var (rig, renderer) = Node(project);
        await using var _ = rig;
        renderer.Missing = [SourceRef.Media("md_side")];
        await Made(rig, "STAGE STILL ALL");

        // The one thing in it that is the day's.
        var block = StampIn().Replace(rig.State().GetProperty("stage").GetProperty("stills").GetRawText(), "20270114-153012");
        var fixture = new JsonObject { ["stage"] = new JsonObject { ["stills"] = JsonNode.Parse(block) } }.ToJsonString(FixtureJson.Indented) + "\n";
        var path = Path.Combine(NodeExe.RepoRoot(), "tests", "fixtures", "stills.json");
        if (Environment.GetEnvironmentVariable("PLAYMAP_WRITE_FIXTURES") == "1")
            DurableFile.WriteAllText(path, fixture);
        Assert.Equal(DurableFile.ReadAllText(path).ReplaceLineEndings("\n"), fixture);
    }
}
