using System.Globalization;
using System.Text.Json.Nodes;
using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Site;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>What the stage keeps of a drawing whose pieces may all be gone: where its zero stands, moved with the stage and by nothing else,
/// for a later drawing to be put by. A project without a drawing says nothing of it.</summary>
public sealed class DrawingZeroTests
{
    private static readonly SiteFrame Site = new("EPSG:25832", "", new Vec3d(512_345.123, 5_401_234.567, 112.4), 0, 1, 0);

    private static StageDrawing Venue() => new StageDrawing().Layer("Set")
        .Box(1, "Back wall", (10000, 200, 5000), (-5000, 3000, 0)).Box(2, "LED", (4000, 100, 2000), (-2000, 1000, 1000), screen: true);

    private static DrawingZero Zero(string file, double x, params string[] uuids) => new(file, Transform3.Identity with { Position = new Vec3d(x, 0, 0) }) { Uuids = [.. uuids] };

    private static Project With(params DrawingZero[] held) => Project.CreateDefault("Show").WithStage(st => st with { Site = Site, Drawings = [.. held] });

    private static DrawingTake Take(DrawingPlan plan, string row) => DrawingTake.Of(plan, ["ROWS", row], out _)!;

    [Fact]
    public void AStageMoveCarriesTheZeroOfEachDrawing()
    {
        var to = Site with { Origin = Site.Origin + new Vec3d(30, -12, 4), RotationDeg = 20 };
        var held = new DrawingZero("venue.mvr", Transform3.Identity with { Position = new Vec3d(3, 1, -7), Rotation = new Vec3d(0, 0.4, 0) }) { Uuids = ["a", "b"] };
        var after = Assert.Single(StageMove.Between(Site, to).Apply(With(held)).Stage.Drawings!.Value);
        foreach (var p in new[] { Vec3d.Zero, new Vec3d(1, 2, 3), new Vec3d(-4, 0.5, 2) })
            Assert.True((to.ToGrid(after.Zero.Apply(p)) - Site.ToGrid(held.Zero.Apply(p))).Length < 1e-9, $"{p}: {after.Zero.Apply(p)}");
        Assert.Equal(held, after with { Zero = held.Zero });
        Assert.Null(StageMove.Between(Site, to).Apply(With()).Stage.Drawings);
    }

    /// <summary>The surfaces are gone, the stage has moved, and what is taken next stands where it would have stood.</summary>
    [Fact]
    public void ADrawingWithNothingLeftHereIsPutByTheStagesRecord()
    {
        var proposal = Venue().Read();
        var plan = DrawingPlan.Against(proposal, With());
        var project = With() with { Stage = With().Stage with { Drawings = plan.Keep(null, Take(plan, "1").Pieces) } };
        var to = Site with { Origin = Site.Origin + new Vec3d(10, 0, 0), RotationDeg = 90 };
        var later = DrawingPlan.Against(Venue().Box(9, "Riser", (1000, 1000, 400), (0, 0, 0)).Read("venue v2.mvr"), StageMove.Between(Site, to).Apply(project));
        foreach (var at in proposal.Rows.Select(r => r.Facts!.Pivot))
            Assert.True((to.ToGrid(later.PlaceOf(at).Position) - Site.ToGrid(at)).Length < 1e-6);
        Assert.Equal("", later.ZeroNote);

        // The same line once more: one record, the newer file's name, and it still says the same place.
        var kept = Assert.Single(later.Keep(project.Stage.Drawings, Take(later, "1").Pieces));
        Assert.Equal(("venue v2.mvr", 0), (kept.File, kept.Uuids.Except([StageDrawing.LayerId(1), DrawingBytes.Id(1), DrawingBytes.Id(2)]).Count()));
        Assert.True(Vec3d.Distance(kept.Zero.Position, later.PlaceOf(Vec3d.Zero).Position) < 1e-9);
    }

    [Fact]
    public void ThePiecesThatAreHereSpeakBeforeTheRecord()
    {
        var proposal = Venue().Read();
        var here = StageDrawing.Holding(proposal, 2).WithStage(st => st with { Drawings = [Zero("venue.mvr", 50, StageDrawing.LayerId(1))] });
        Assert.Equal(Vec3d.Zero, DrawingPlan.Against(proposal, here).PlaceOf(Vec3d.Zero).Position);
        var gone = here.WithStage(st => st with { Surfaces = [] });
        Assert.Equal(50, DrawingPlan.Against(proposal, gone).PlaceOf(Vec3d.Zero).Position.X);
        Assert.False(DrawingPlan.Against(proposal, gone).TellsOf(gone.WithStage(st => st with { Drawings = null })));
    }

    [Fact]
    public void OfTwoRecordsTheOneThatSharesMostIsThisDrawings()
    {
        // A layer's identifier can be a template's, and another drawing's too.
        var (layer, wall) = (StageDrawing.LayerId(1), DrawingBytes.Id(1).ToUpperInvariant());
        double X(params DrawingZero[] held) => DrawingPlan.Against(Venue().Read(), With(held)).PlaceOf(Vec3d.Zero).Position.X;
        Assert.Equal(1, X(Zero("a", 1, layer, wall), Zero("b", 2, layer, "other")));
        Assert.Equal(2, X(Zero("a", 1, layer), Zero("b", 2, layer)));
        Assert.Equal(0, X(Zero("a", 1, "other"), Zero("venue.mvr", 2, "another")));
    }

    [Fact]
    public void AStageKeepsSoManyAndTheOneLongestNotTakenFromGoesFirst()
    {
        var held = Enumerable.Range(0, 40).Select(i => Zero(string.Create(CultureInfo.InvariantCulture, $"{i}.mvr"), i, "u" + i.ToString(CultureInfo.InvariantCulture))).ToArray();
        var project = With(held);
        Assert.Equal(DrawingZero.Most, project.Stage.Drawings!.Value.Length);
        Assert.Equal("8.mvr", project.Stage.Drawings.Value[0].File);
        var plan = DrawingPlan.Against(Venue().Read(), project);
        // Records have been let go, so this drawing's may have been one of them.
        Assert.NotEqual("", plan.ZeroNote);
        var kept = plan.Keep(project.Stage.Drawings, Take(plan, "1").Pieces);
        Assert.Equal((DrawingZero.Most, "9.mvr", "venue.mvr"), (kept.Length, kept[0].File, kept[^1].File));

        var many = new StageDrawing();
        for (var i = 1; i <= 100; i++)
            many.Layer("L" + i.ToString(CultureInfo.InvariantCulture)).Box(i, "P", (1000, 1000, 100 + i), (0, 0, 0));
        var tall = DrawingPlan.Against(many.Read(), With());
        var last = tall.Rows.Single(r => r.Row.Layer == 100).Row.Number.ToString(CultureInfo.InvariantCulture);
        var of = Assert.Single(tall.Keep(null, Take(tall, last).Pieces)).Uuids;
        Assert.Equal((DrawingZero.MostUuids, StageDrawing.LayerId(100)), (of.Length, of[0]));
    }

    [Fact]
    public void AProjectWithoutADrawingSaysNothingOfThemAndOneWithRoundTrips()
    {
        var none = ProjectJson.Serialize(Project.CreateDefault("Show"));
        Assert.DoesNotContain("drawings", none, StringComparison.OrdinalIgnoreCase);
        var empty = ProjectJson.Deserialize(none);
        Assert.Equal(none, ProjectJson.Serialize(empty.WithStage(st => st with { Drawings = [] })));

        var project = With(Zero("venue.mvr", 1.25, "a", "b"), Zero("hall.mvr", -3, "c"));
        var text = ProjectJson.Serialize(project);
        Assert.Equal(text, ProjectJson.Serialize(ProjectJson.Deserialize(text)));
        Assert.DoesNotContain("isWhole", text, StringComparison.OrdinalIgnoreCase);
        var read = ProjectJson.Deserialize(text).Stage.Drawings!.Value;
        Assert.Equal(["venue.mvr", "hall.mvr"], read.Select(d => d.File));
        Assert.Equal((1.25, "a b"), (read[0].Zero.Position.X, string.Join(' ', read[0].Uuids)));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("null")]
    [InlineData("\"venue\"")]
    [InlineData("{\"file\":\"venue.mvr\"}")]
    [InlineData("[]")]
    [InlineData("[null, 3, [], {}, \"x\"]")]
    [InlineData("[{\"file\":\"v\",\"zero\":null,\"uuids\":[\"a\"]}]")]
    [InlineData("[{\"file\":\"v\",\"zero\":{\"position\":{\"x\":\"NaN\",\"y\":0,\"z\":0},\"rotation\":{\"x\":0,\"y\":0,\"z\":0},\"scale\":{\"x\":1,\"y\":1,\"z\":1}},\"uuids\":[\"a\"]}]")]
    [InlineData("[{\"file\":\"v\",\"zero\":{\"position\":{\"x\":1,\"y\":0,\"z\":0},\"rotation\":{\"x\":0,\"y\":0,\"z\":0},\"scale\":{\"x\":1,\"y\":1,\"z\":1}},\"uuids\":[]}]")]
    [InlineData("[{\"file\":\"v\",\"zero\":{\"position\":{\"x\":1,\"y\":0,\"z\":0},\"rotation\":{\"x\":0,\"y\":0,\"z\":0},\"scale\":{\"x\":1,\"y\":1,\"z\":1}},\"uuids\":[\"a\",null]}]")]
    [InlineData("[{\"file\":\"v\",\"zero\":{\"position\":\"here\"},\"uuids\":[\"a\"]}]")]
    [InlineData("[{\"file\":\"v\",\"zero\":{\"position\":{\"x\":1,\"y\":0,\"z\":0},\"rotation\":{\"x\":0,\"y\":0,\"z\":0},\"scale\":{\"x\":1,\"y\":1,\"z\":1}},\"uuids\":[\"a\"],\"files\":null}]")]
    [InlineData("[{\"file\":\"v\",\"zero\":{\"position\":{\"x\":1,\"y\":0,\"z\":0},\"rotation\":{\"x\":0,\"y\":0,\"z\":0},\"scale\":{\"x\":1,\"y\":1,\"z\":1}},\"uuids\":[\"a\"],\"files\":[null]}]")]
    public void ABrokenRecordIsNoneAndTheProjectOpens(string broken)
    {
        var whole = With(Zero("hall.mvr", -3, "c"));
        var root = JsonNode.Parse(ProjectJson.Serialize(whole))!;
        root["stage"]!["drawings"] = JsonNode.Parse(broken);
        var read = ProjectJson.Deserialize(root.ToJsonString());
        Assert.Null(read.Stage.Drawings);
        Assert.Equal(ProjectJson.Serialize(whole.WithStage(st => st with { Drawings = null })), ProjectJson.Serialize(read));
        if (JsonNode.Parse(broken) is not JsonArray list)
            return;
        // A whole one beside it stands.
        list.Add(JsonNode.Parse(ProjectJson.Serialize(whole))!["stage"]!["drawings"]![0]!.DeepClone());
        root["stage"]!["drawings"] = list.DeepClone();
        Assert.Equal("hall.mvr", Assert.Single(ProjectJson.Deserialize(root.ToJsonString()).Stage.Drawings!.Value).File);
    }

    /// <summary>What a build that kept no record left behind says that a drawing was taken in, and nothing else does.</summary>
    [Fact]
    public void OnlyWhereSomethingWasTakenInWithNoRecordIsItSaidThatTheZeroIsNotKnown()
    {
        var proposal = Venue().Read();
        string Note(Project p) => DrawingPlan.Against(proposal, p).ZeroNote;
        Project Meshes(Project p, string path) => p.WithStage(st => st with { Meshes = [new MeshAsset("ms_1", "Wall", MeshOrigin.Imported, path, "", "", ParamSet.Empty, 3, 1)] });
        Assert.Equal("", Note(With()));
        Assert.StartsWith("nothing of this drawing is here, and the project does not say whether it was taken in before", Note(Meshes(With(), "meshes/0123abcd-4-wall.ply")), StringComparison.Ordinal);
        Assert.Equal("", Note(Meshes(With(), "meshes/survey-wall.ply")));
        Assert.Equal("", Note(Meshes(With(), "meshes/0123abcd")));
        // With no site the stage has not been moved.
        Assert.Equal("", Note(Meshes(Project.CreateDefault("Show"), "meshes/0123abcd-4-wall.ply")));
        // Another drawing's record speaks for that one's mesh, and not for one of this file's.
        var other = With(Zero("hall.mvr", -3, "c"));
        Assert.Equal("", Note(Meshes(other, "meshes/0123abcd-4-wall.ply")));
        Assert.NotEqual("", Note(Meshes(other, $"meshes/{proposal.Mark}-4-wall.ply")));
        // Nor for a surface of a drawing it does not name.
        Surface Of(string file) => StageDrawing.Surface("sf_9", "Old", DrawingBytes.Id(99), proposal.Rows[0].Facts!, file);
        Assert.NotEqual("", Note(other.WithStage(st => st with { Surfaces = [Of("old.mvr")] })));
        Assert.Equal("", Note(other.WithStage(st => st with { Surfaces = [Of("hall.mvr")] })));
    }

    /// <summary>A record of a drawing of this name that nothing in this one is known by: it may be this drawing's, and whether it is
    /// cannot be told.</summary>
    [Fact]
    public void ARecordOfTheSameNameThatDoesNotMatchIsSaid()
    {
        var held = With(Zero("Venue.mvr", 7, "c"));
        var plan = DrawingPlan.Against(Venue().Read(), held);
        Assert.Equal(0, plan.PlaceOf(Vec3d.Zero).Position.X);
        Assert.StartsWith("nothing of this drawing is here, and the project does not say whether it was taken in before", plan.ZeroNote, StringComparison.Ordinal);
        Assert.Contains(plan.ZeroNote, Take(plan, "1").Words);
        Assert.Equal("", DrawingPlan.Against(Venue().Read("hall.mvr"), held).ZeroNote);
        Assert.Equal("", DrawingPlan.Against(Venue().Read(), With(Zero("venue.mvr", 7, StageDrawing.LayerId(1)))).ZeroNote);
    }
}
