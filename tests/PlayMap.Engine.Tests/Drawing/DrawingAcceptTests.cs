using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>DRAWING ACCEPT on a node: what a line names is added as one edit, from the file that was read, and nothing that was there is
/// changed; any other end leaves no file and no surface.</summary>
[Collection(SurveyPerfCollection.Name)]
public sealed class DrawingAcceptTests(ITestOutputHelper log)
{
    /// <summary>Rows: 1 LED, 2 Back wall, 3 Riser, 4 Leg, 5 PJ 1.</summary>
    private static DrawingFile Venue() => DrawingReadTests.Venue().Layer("Masking").Box(5, "Leg", (1200, 50, 6000), (-6000, 500, 0));

    private static async Task<string> Read(SiteRig rig, DrawingFile? drawing = null, string file = "venue.mvr")
    {
        await rig.Ok("DRAWING READ " + WireGrammar.Quote((drawing ?? Venue()).Write(rig.File(file))));
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(2));
        Assert.Equal("ready", rig.Engine.Drawing!.State);
        return rig.Engine.Drawing.Proposal!.Mark;
    }

    /// <summary>Sends the line and waits for its end; the words it ended in.</summary>
    private static async Task<string> Accept(SiteRig rig, string what)
    {
        var accepted = SiteRig.Json(await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} {what}"));
        Assert.Equal("accepted", accepted.GetProperty("stage").GetString());
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(2));
        Assert.Equal("ready", rig.Engine.Drawing.State);
        return rig.Engine.Drawing.Words;
    }

    private static Stage Stage(SiteRig rig) => rig.Engine.Store.Project.Stage;

    private static string[] Meshes(SiteRig rig) => Directory.Exists(rig.File("meshes")) ? [.. Directory.EnumerateFiles(rig.File("meshes")).Select(f => Path.GetFileName(f)!)] : [];

    private static void Near(Vec3d expected, Vec3d got) => Assert.True(Vec3d.Distance(expected, got) < 1e-4, $"{got} is not {expected}");

    [Theory]
    [InlineData("ALL", "LED|Set|Masking")]
    [InlineData("SCREENS", "LED")]
    [InlineData("LAYER 1", "Set")]
    [InlineData("ROWS 2 4", "Back wall|Leg")]
    public async Task EachFormIsOneEditThatOneUndoTakesBack(string what, string names)
    {
        await using var rig = new SiteRig();
        await Read(rig);
        var before = rig.Engine.Store.Project;
        var words = await Accept(rig, what);

        var stage = Stage(rig);
        var added = stage.Surfaces[before.Stage.Surfaces.Length..];
        Assert.Equal(names.Split('|'), added.Select(s => s.Name));
        Assert.StartsWith($"{added.Length} surface{(added.Length == 1 ? "" : "s")} added", words, StringComparison.Ordinal);
        Assert.All(added, s =>
        {
            Assert.Equal(s.Name == "LED" ? "screen" : "drawing", Assert.Single(s.Tags));
            Assert.Equal(SurfaceContent.Empty, s.Content);
            Assert.Equal((Vec3d.Zero, new Vec3d(1, 1, 1)), (s.Transform.Rotation, s.Transform.Scale));
            Assert.Equal(s.Transform, s.Drawing!.Placed);
            var mesh = stage.Meshes.Single(m => m.Id == s.MeshId);
            Assert.True(File.Exists(rig.File(mesh.Path)));
            Assert.Equal(12 * (s.Name == "Set" ? 2 : 1), mesh.Triangles);
        });
        Assert.Equal(added.Length, Meshes(rig).Length);
        // What was taken in stands as drawn, and is not taken twice.
        Assert.DoesNotContain(rig.State().GetProperty("stage").GetProperty("drawing").GetProperty("layers").EnumerateArray(), l => l.GetProperty("state").GetString() is "changed" or "moved" or "byHand");
        Assert.False((await rig.Run($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} {what}")).Ok);

        await rig.Ok("UNDO");
        Assert.Same(before.Stage, rig.Engine.Store.Project.Stage);
        Assert.Equal(names.Split('|').Length, SiteRig.Json(await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing.Proposal.Mark} {what}")).GetProperty("surfaces").GetInt32());
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task ApieceStandsWhereItIsDrawnAndItsMeshIsAboutItsMiddle()
    {
        await using var rig = new SiteRig();
        await Read(rig);
        await Accept(rig, "ROWS 2");
        var wall = Stage(rig).Surfaces[^1];
        // Drawn 10 m wide from −5 m, 0.2 m deep from 3 m up stage, 5 m tall from the floor.
        Near(new Vec3d(0, 2.5, -3.1), wall.Transform.Position);
        var mesh = MeshIO.Load(rig.File(Stage(rig).Meshes.Single(m => m.Id == wall.MeshId).Path), GeometryReadOptions.AsStored).Mesh!;
        var (min, max) = mesh.Bounds();
        Near(new Vec3d(-5, -2.5, -0.1), min);
        Near(new Vec3d(5, 2.5, 0.1), max);
        Assert.True(mesh.HasUvs);
        Assert.Equal((DrawingFile.Id(1), "venue.mvr", 12), (wall.Drawing!.Uuid, wall.Drawing.File, wall.Drawing.Triangles));
    }

    [Fact]
    public async Task AScreenByItsRowAndThenItsLayerHoldNothingTwice()
    {
        await using var rig = new SiteRig();
        await Read(rig);
        await Accept(rig, "ROWS 1 3");
        Assert.Contains("left out 1 piece that is here by itself", await Accept(rig, "LAYER 1"), StringComparison.Ordinal);
        var stage = Stage(rig);
        Assert.Equal(["LED", "Riser", "Set"], stage.Surfaces.TakeLast(3).Select(s => s.Name));
        Assert.Equal(12, stage.Meshes[^1].Triangles);
        Assert.Contains("on 'Set'", await rig.Refused($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ROWS 2"), StringComparison.Ordinal);
    }

    private static string[] Rows(JsonElement list) => [.. list.GetProperty("rows").EnumerateArray().Select(r => $"{r.GetProperty("name")} {r.GetProperty("state")}")];

    /// <summary>A wall 10 m by 5 m, a riser before it, and what else a drawing adds.</summary>
    private static DrawingFile Set() => new DrawingFile().Layer("Set").Box(1, "Wall", (10000, 200, 5000), (-5000, 3000, 0)).Box(2, "Riser", (3000, 2000, 400), (-1500, 0, 0));

    [Fact]
    public async Task AnObjectDrawnIntoALayerThatIsHereIsNewAndIsTakenByItself()
    {
        await using var rig = new SiteRig();
        await Read(rig, Set());
        await Accept(rig, "ALL");
        await Read(rig, Set().Box(3, "Proscenium", (12000, 300, 7000), (-6000, -500, 0)), "venue-v2.mvr");

        var list = SiteRig.Json(await rig.Ok("DRAWING LIST"));
        Assert.Equal(["Proscenium new", "Wall inLayer", "Riser inLayer"], Rows(list));
        var layer = Assert.Single(list.GetProperty("layers").EnumerateArray());
        Assert.Equal(("here", 2), (layer.GetProperty("state").GetString(), layer.GetProperty("pieces").GetInt32()));
        Assert.Equal("here, as drawn; 1 object drawn in it is not in that surface", layer.GetProperty("words").GetString());
        Assert.StartsWith("1 surface added", await Accept(rig, "ALL"), StringComparison.Ordinal);
        Assert.Equal(["Set", "Proscenium"], Stage(rig).Surfaces.TakeLast(2).Select(s => s.Name));
        Assert.StartsWith("there is nothing new to take in: ", await rig.Refused($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ALL"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APieceThatWasLeftOutOfItsLayerAndDeletedIsNewAgain()
    {
        await using var rig = new SiteRig();
        await Read(rig, Set());
        await Accept(rig, "ROWS 2");
        await Accept(rig, "LAYER 1");
        await rig.Ok("REMOVE " + Stage(rig).Surfaces.Single(s => s.Name == "Riser").Id);

        var list = SiteRig.Json(await rig.Ok("DRAWING LIST"));
        Assert.Equal(["Wall inLayer", "Riser new"], Rows(list));
        Assert.StartsWith("here, as drawn", Assert.Single(list.GetProperty("layers").EnumerateArray()).GetProperty("words").GetString(), StringComparison.Ordinal);
        await Accept(rig, "ROWS 2");
        Assert.Equal(["Set", "Riser"], Stage(rig).Surfaces.TakeLast(2).Select(s => s.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APieceThatCameWithItsLayerIsNotTakenAgainWhereverALaterDrawingHasIt(bool asScreen)
    {
        await using var rig = new SiteRig();
        var led = (Size: (4000.0, 100.0, 2000.0), At: (-2000.0, 1000.0, 1000.0));
        DrawingFile Wall() => new DrawingFile().Layer("Set").Box(1, "Wall", (10000, 200, 5000), (-5000, 3000, 0));
        await Read(rig, Wall().Box(2, "LED wall", led.Size, led.At));
        await Accept(rig, "ALL");
        var set = Stage(rig).Surfaces[^1];
        var mark = await Read(rig, (asScreen ? Wall() : Wall().Layer("Video")).Box(2, "LED wall", led.Size, led.At, screen: asScreen), "venue-v2.mvr");

        var row = SiteRig.Json(await rig.Ok("DRAWING LIST")).GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "LED wall");
        Assert.Equal(("inLayer", set.Id), (row.GetProperty("state").GetString(), row.GetProperty("here").GetString()));
        Assert.Contains($"on 'Set' ({set.Id})", row.GetProperty("words").GetString(), StringComparison.Ordinal);
        foreach (var what in new[] { "ALL", "SCREENS", "LAYER 2", "ROWS " + row.GetProperty("row").GetInt32() })
            Assert.False((await rig.Run($"DRAWING ACCEPT {mark} {what}")).Ok, what);
    }

    [Fact]
    public async Task ALayerTooWideForOneSurfaceIsNotOfferedAndHoldsNothingElseUp()
    {
        await using var rig = new SiteRig();
        await Read(rig, new DrawingFile().Layer("Site").Box(1, "West", (1000, 1000, 1000), (-1_500_000, 0, 0)).Box(2, "East", (1000, 1000, 1000), (1_500_000, 0, 0))
            .Layer("Stage").Box(3, "Deck", (8000, 6000, 1000), (0, 0, 0)));
        var site = SiteRig.Json(await rig.Ok("DRAWING LIST")).GetProperty("layers")[0];
        Assert.Equal(("notOffered", JsonValueKind.Null), (site.GetProperty("state").GetString(), site.GetProperty("take").ValueKind));
        Assert.Equal("it is more than 2,000 m across — take its objects by ROWS", site.GetProperty("note").GetString());
        var words = await Accept(rig, "ALL");
        Assert.Contains("left out layer 'Site': it is more than 2,000 m across", words, StringComparison.Ordinal);
        Assert.Equal("Stage", Stage(rig).Surfaces[^1].Name);
        await Accept(rig, "ROWS 1 2");
        Assert.Equal(["West", "East"], Stage(rig).Surfaces.TakeLast(2).Select(s => s.Name).OrderDescending());
    }

    /// <summary>The last piece is deleted, the stage moved before and after, and the show saved and opened: what is taken in next stands where the
    /// others would have stood.</summary>
    [Fact]
    public async Task WhatIsTakenInOnceTheLastPieceIsGoneStandsWhereTheOthersWould()
    {
        await using var rig = new SiteRig();
        await rig.Ok("SITE ORIGIN 100 200 5");
        await Read(rig);
        Assert.DoesNotContain("zero", rig.Engine.Drawing!.Words, StringComparison.Ordinal);
        await Accept(rig, "ROWS 1 2");
        Vec3d[] Grid() => [.. Stage(rig).Surfaces.TakeLast(2).Select(s => Stage(rig).Site.ToGrid(s.Transform.Position))];
        var stood = Grid();
        await rig.Ok("SITE ORIGIN 110 200 5 ROTATE 30");
        foreach (var s in Stage(rig).Surfaces.TakeLast(2).ToArray())
            await rig.Ok("REMOVE " + s.Id);
        await rig.Ok("SITE ORIGIN 110 190 4 ROTATE 45");
        var show = WireGrammar.Quote(rig.File("show.playmap"));
        await rig.Ok("PROJECT SAVE " + show);
        await rig.Ok("PROJECT OPEN " + show);

        await Read(rig);
        Assert.DoesNotContain("zero", SiteRig.Json(await rig.Ok("DRAWING LIST")).GetProperty("words").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("zero", await Accept(rig, "ROWS 1 2"), StringComparison.Ordinal);
        Assert.All(Grid().Zip(stood), at => Assert.True(Vec3d.Distance(at.First, at.Second) < 1e-6, $"{at.First} is not {at.Second}"));
        Assert.Single(Stage(rig).Drawings!.Value);
    }

    [Fact]
    public async Task TheUndoOfATakingInTakesItsRecordBackWithIt()
    {
        await using var rig = new SiteRig();
        await rig.Ok("SITE ORIGIN 100 200 5");
        await Read(rig);
        await Accept(rig, "ROWS 1");
        Assert.Equal("venue.mvr", Assert.Single(Stage(rig).Drawings!.Value).File);
        await rig.Ok("UNDO");
        Assert.Null(Stage(rig).Drawings);
        await rig.Ok("REDO");
        var first = Stage(rig).Drawings;
        await rig.Ok("SITE ORIGIN 120 200 5");
        await Accept(rig, "ROWS 2");
        await rig.Ok("UNDO");
        await rig.Ok("UNDO");
        Assert.Equal(first, Stage(rig).Drawings);
    }

    /// <summary>A project a build that kept no record saved, its pieces gone since.</summary>
    [Fact]
    public async Task AProjectThatKeptNoRecordOfItsDrawingSaysWhereTheZeroIsPutUntilItKeepsOne()
    {
        await using var rig = new SiteRig();
        await rig.Ok("SITE ORIGIN 100 200 5");
        await Read(rig);
        await Accept(rig, "ROWS 1");
        await rig.Ok("REMOVE " + Stage(rig).Surfaces[^1].Id);
        var show = rig.File("show.playmap");
        await rig.Ok("PROJECT SAVE " + WireGrammar.Quote(show));
        var saved = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(show))!;
        Assert.True(saved["stage"]!.AsObject().Remove("drawings"));
        await File.WriteAllTextAsync(show, saved.ToJsonString());
        await rig.Ok("PROJECT OPEN " + WireGrammar.Quote(show));

        const string Note = "nothing of this drawing is here, and the project does not say whether it was taken in before, so its zero is put at the stage's zero as it is now";
        await Read(rig);
        Assert.StartsWith(Note, SiteRig.Json(await rig.Ok("DRAWING LIST")).GetProperty("words").GetString(), StringComparison.Ordinal);
        Assert.Contains("; " + Note, await Accept(rig, "ROWS 1"), StringComparison.Ordinal);
        await rig.Ok("REMOVE " + Stage(rig).Surfaces[^1].Id);
        Assert.DoesNotContain(Note, SiteRig.Json(await rig.Ok("DRAWING LIST")).GetProperty("words").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("drawing.placed", "null")]
    [InlineData("drawing.file", "null")]
    [InlineData("Drawing.Drawn", """{"x":"NaN","y":0,"z":0}""")]
    [InlineData("drawing", """{"uuid":"22222222-0000-4000-8000-000000000003","file":"a"}""")]
    [InlineData("DRAWING", "7")]
    public async Task ALineThatWouldLeaveARecordIncompleteIsRefusedAndTheRecordStands(string field, string value)
    {
        await using var rig = new SiteRig();
        var plain = await rig.Ok("ADD surface {\"name\":\"Plain\",\"drawing\":null}");
        await Read(rig);
        await Accept(rig, "ROWS 1");
        var project = rig.Engine.Store.Project;
        var surface = project.Stage.Surfaces[^1];
        Assert.StartsWith("a surface's drawing record is whole or none: ", await rig.Refused($"SET {surface.Id} {field} {value}"), StringComparison.Ordinal);
        Assert.StartsWith("a surface's drawing record is whole or none: ", await rig.Refused($"SET {plain} drawing {{\"file\":\"a\"}}"), StringComparison.Ordinal);
        Assert.StartsWith("a surface's drawing record is whole or none: ",
            await rig.Refused("ADD surface {\"name\":\"Half\",\"DRAWING\":{\"uuid\":\"22222222-0000-4000-8000-000000000003\"}}"), StringComparison.Ordinal);
        Assert.Same(project, rig.Engine.Store.Project);

        // Taking it away whole is a line's to do.
        await rig.Ok($"SET {surface.Id} drawing null");
        Assert.Null(rig.Engine.Store.Project.FindSurface(surface.Id)!.Drawing);
    }

    [Theory]
    [InlineData("\"placed\"", "\"was\"")]
    [InlineData("\"triangles\": 12", "\"triangles\": 1.5")]
    [InlineData("\"middle\": {", "\"middle\": null, \"was\": {")]
    public async Task ASavedProjectThatHoldsAnIncompleteRecordOpensAndStateAndTheSiteGoOn(string field, string broken)
    {
        await using var rig = new SiteRig();
        await Read(rig);
        await Accept(rig, "ROWS 1");
        var id = Stage(rig).Surfaces[^1].Id;
        var show = rig.File("show.playmap");
        await rig.Ok($"PROJECT SAVE {WireGrammar.Quote(show)}");
        var saved = await File.ReadAllTextAsync(show);
        var at = saved.IndexOf(field, saved.IndexOf("\"drawing\": {", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(at > 0);
        await File.WriteAllTextAsync(show, saved[..at] + broken + saved[(at + field.Length)..]);
        await rig.Ok($"PROJECT OPEN {WireGrammar.Quote(show)}");

        Assert.Null(rig.Engine.Store.Project.FindSurface(id)!.Drawing);
        await Read(rig);
        Assert.Equal("new", SiteRig.Json(await rig.Ok("DRAWING LIST")).GetProperty("rows")[0].GetProperty("state").GetString());
        Assert.Equal("ready", rig.State().GetProperty("stage").GetProperty("drawing").GetProperty("state").GetString());
        await rig.Ok("SITE ORIGIN 1 2 3");
        await rig.Ok("SITE ORIGIN 4 5 6");
        await Read(rig);
    }

    [Fact]
    public async Task AFailedWriteTellsNoFolderWhereTheProjectLiesUnderTheDrawing()
    {
        await using var rig = new SiteRig(services: s => s with { ProjectFolder = Path.Combine(s.ProjectFolder!, "SecretClient gala") });
        Directory.CreateDirectory(rig.File("SecretClient gala"));
        await Read(rig);
        await File.WriteAllTextAsync(Path.Combine(rig.File("SecretClient gala"), "meshes"), "in the way");
        Assert.StartsWith("nothing was taken in: ", await Accept(rig, "ROWS 1"), StringComparison.Ordinal);
        Assert.DoesNotContain("SecretClient", rig.Engine.State().Json, StringComparison.Ordinal);
        Assert.DoesNotContain("SecretClient", rig.Engine.Context(), StringComparison.Ordinal);
        Assert.DoesNotContain(rig.Engine.Journal.Recent(50), r => (r.Text + r.Line).Contains("SecretClient", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnAStageThatShowsNothingPiecesAreVisibleAndOnOneInUseTheyAreHidden()
    {
        await using var rig = new SiteRig();
        foreach (var s in Stage(rig).Surfaces)
            await rig.Ok("REMOVE " + s.Id);
        await Read(rig);
        // A box has no side of its own to be its front, and the words say which was taken.
        Assert.StartsWith("1 surface added; 'LED': it is closed, and ", await Accept(rig, "SCREENS"), StringComparison.Ordinal);
        Assert.True(Stage(rig).Surfaces[^1].Visible);
        var words = await Accept(rig, "ROWS 2 3");
        var wall = Stage(rig).Surfaces[^2];
        Assert.StartsWith($"2 surfaces added, hidden: this stage is in use, and an empty surface is black — SURFACE SHOW {wall.Id} ON shows the first; 'Back wall': ", words, StringComparison.Ordinal);
        Assert.Equal([true, false, false], Stage(rig).Surfaces.Select(s => s.Visible));
        Assert.StartsWith(words, rig.State().GetProperty("stage").GetProperty("drawing").GetProperty("words").GetString(), StringComparison.Ordinal);
        Assert.Contains(rig.Engine.Journal.Recent(20), r => r.Text.StartsWith(words, StringComparison.Ordinal) && r.Line == "DRAWING ACCEPT " + rig.Engine.Drawing!.Proposal!.Mark);
        await rig.Ok($"SURFACE SHOW {wall.Id} ON");
        Assert.True(Stage(rig).Surfaces[^2].Visible);
    }

    [Fact]
    public async Task ALineForAnotherProposalIsRefused()
    {
        await using var rig = new SiteRig();
        Assert.Equal("no drawing is read — DRAWING READ <path>", await rig.Refused("DRAWING ACCEPT 5c0e91ab ALL"));
        var first = await Read(rig);
        var second = await Read(rig, Venue().Box(9, "New", (1000, 1000, 1000), (0, 0, 0)), "venue-v2.mvr");
        Assert.Equal($"the proposal is now {second} (venue-v2.mvr) — DRAWING LIST", await rig.Refused($"DRAWING ACCEPT {first} ALL"));
        Assert.Equal("DRAWING ACCEPT <mark> ALL|SCREENS|LAYER <n>|ROWS <row>…", await rig.Refused("DRAWING ACCEPT ALL"));

        // A node started again holds no proposal: the line of before means nothing until the drawing is read, and then only that drawing.
        await using var again = new SiteRig();
        Assert.Equal("no drawing is read — DRAWING READ <path>", await again.Refused($"DRAWING ACCEPT {second} ALL"));
        var mark = await Read(again);
        Assert.Equal($"the proposal is now {mark} (venue.mvr) — DRAWING LIST", await again.Refused($"DRAWING ACCEPT {second} ALL"));
    }

    [Fact]
    public async Task WhereWhatIsHereDisagreesNothingNewIsOfferedAndNoneIsTaken()
    {
        await using var rig = new SiteRig();
        var mark = await Read(rig);
        await Accept(rig, "ROWS 1 2");
        await rig.Engine.EditAsync(SiteRig.Desk, "one of them put elsewhere", p => p.WithStage(st => st with
        {
            Surfaces = [.. st.Surfaces.Select(s => s.Name != "Back wall" ? s : s with { Drawing = s.Drawing! with { Placed = s.Drawing.Placed with { Position = s.Drawing.Placed.Position + new Vec3d(2, 0, 0) } } })],
        }));
        var drawing = SiteRig.Json(await rig.Ok("DRAWING LIST"));
        var fresh = drawing.GetProperty("layers").EnumerateArray().Concat(drawing.GetProperty("rows").EnumerateArray()).Where(e => e.GetProperty("state").GetString() == "new").ToArray();
        Assert.Equal(["Set", "Masking", "Riser", "Leg"], fresh.Select(e => e.GetProperty("name").GetString()));
        Assert.All(fresh, e =>
        {
            Assert.Equal(JsonValueKind.Null, e.GetProperty("take").ValueKind);
            Assert.StartsWith("what is here disagrees about where the drawing stands: ", e.GetProperty("note").GetString(), StringComparison.Ordinal);
        });
        Assert.Equal(fresh[0].GetProperty("note").GetString(), await rig.Refused($"DRAWING ACCEPT {mark} ROWS 4"));
    }

    [Fact]
    public async Task AFileThatHasChangedSinceItWasReadGivesNothing()
    {
        await using var rig = new SiteRig();
        await Read(rig);
        Venue().Box(9, "Slipped in", (1000, 1000, 1000), (0, 0, 0)).Write(rig.File("venue.mvr"));
        var before = rig.Engine.Store.Project;
        Assert.Equal("nothing was taken in: venue.mvr has changed since it was read — DRAWING READ again", await Accept(rig, "ALL"));
        Assert.Same(before, rig.Engine.Store.Project);
        Assert.Empty(Meshes(rig));
        File.Delete(rig.File("venue.mvr"));
        var gone = await Accept(rig, "ALL");
        Assert.StartsWith("nothing was taken in: ", gone, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetFileName(rig.Folder), gone, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SHOW ARM", "stopped: the show armed", "ready")]
    [InlineData("DRAWING DISCARD", "stopped by Test desk", "ready")]
    [InlineData("PROJECT NEW Another", "another project was opened", "")]
    [InlineData("SITE MAINS 60", "the site changed meanwhile", "ready")]
    [InlineData("LOCK AREA mapping", "mapping", "ready")]
    public async Task WhatHappensMeanwhileLeavesNoFileAndNoSurface(string line, string why, string state)
    {
        await using var rig = new SiteRig();
        await Read(rig);
        using var held = new DrawingReadTests.Held(rig.Engine, "piece 3");
        await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ALL");
        await held.Reached;
        Assert.Equal(2, Meshes(rig).Length);
        Assert.StartsWith("venue.mvr is being taken in (", await rig.Refused($"DRAWING ACCEPT {rig.Engine.Drawing.Proposal.Mark} ALL"), StringComparison.Ordinal);
        await rig.Ok(line);
        var before = Stage(rig);
        held.Go();
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));

        Assert.Same(before, Stage(rig));
        Assert.Empty(Meshes(rig));
        var row = rig.Engine.Journal.Recent(20).Last(r => r.Kind == "refused").Text;
        Assert.StartsWith("nothing was taken in from venue.mvr: ", row, StringComparison.Ordinal);
        Assert.Contains(why, row, StringComparison.Ordinal);
        Assert.Equal(state.Length > 0, rig.State().GetProperty("stage").TryGetProperty("drawing", out var drawing));
        if (state.Length > 0)
            Assert.Equal(state, drawing.GetProperty("state").GetString());
    }

    [Fact]
    public async Task AWriteThatFailsLeavesNeitherFileNorSurface()
    {
        await using var rig = new SiteRig();
        await Read(rig);
        using var held = new DrawingReadTests.Held(rig.Engine, "piece 2");
        await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ALL");
        await held.Reached;
        var before = Stage(rig);
        // The first mesh is written; then the folder of the meshes becomes a file, so the second cannot be.
        var kept = rig.File("meshes");
        Directory.Delete(kept, recursive: true);
        await File.WriteAllTextAsync(kept, "in the way");
        held.Go();
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Same(before, Stage(rig));
        Assert.StartsWith("nothing was taken in: ", rig.Engine.Drawing.Words, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetFileName(rig.Folder), rig.Engine.Drawing.Words, StringComparison.Ordinal);
        Assert.Equal(["meshes", "venue.mvr"], Directory.EnumerateFileSystemEntries(rig.Folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ArmedOrInADraftOrLockedALineIsRefusedAtOnce()
    {
        await using var rig = new SiteRig();
        var mark = await Read(rig);
        rig.Engine.DraftForTests = _ => rig.Engine.Store;
        Assert.StartsWith("a drawing is heavy work and is not staged in a blind draft", await rig.Refused($"DRAWING ACCEPT {mark} ALL"), StringComparison.Ordinal);
        rig.Engine.DraftForTests = null;
        await rig.Ok("LOCK AREA mapping");
        Assert.Contains("mapping", await rig.Refused($"DRAWING ACCEPT {mark} ALL"), StringComparison.Ordinal);
        await rig.Ok("UNLOCK AREA mapping");
        await rig.Ok("SHOW ARM");
        Assert.Contains("armed", await rig.Refused($"DRAWING ACCEPT {mark} ALL"), StringComparison.Ordinal);
        Assert.Empty(Meshes(rig));
    }

    /// <summary>Drawings of any mix, taken in by any lines, hands moving things and later drawings read between: whatever was there before a
    /// line is the same object after it.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task WhateverIsTakenInEverythingThatWasThereIsTheSameRecord(int seed)
    {
        await using var rig = new SiteRig();
        var rng = new Pcg32((ulong)seed, 0x9e);
        int Any(int n) => (int)(rng.NextUInt() % (uint)n);
        var taken = 0;
        for (var round = 0; round < 4; round++)
        {
            var drawing = new DrawingFile();
            for (var l = 0; l < 3; l++)
            {
                drawing.Layer("L" + l);
                for (var i = 0; i < 4; i++)
                {
                    // The same UUID in each drawing, its shape and place the same, moved or changed.
                    var id = l * 10 + i + 1;
                    var at = (id * 1500.0 + (Any(4) == 0 ? 300 : 0), 0.0, 0.0);
                    if (Any(5) > 0)
                        drawing.Box(id, "P" + id, (1000 + (Any(6) == 0 ? 200 : 0), 500, 400 + id), at, screen: i == 0);
                }
            }
            await Read(rig, drawing, $"v{Any(2)}.mvr");
            var rows = rig.Engine.Drawing!.Proposal!.Rows.Length;
            foreach (var what in new[] { "ROWS " + (Any(rows) + 1), "LAYER " + (Any(3) + 1), "SCREENS", "ROWS " + (Any(rows) + 1), "ALL" })
            {
                var before = rig.Engine.Store.Project;
                if ((await rig.Run($"DRAWING ACCEPT {rig.Engine.Drawing.Proposal.Mark} {what}")).Ok)
                {
                    await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
                    taken++;
                }
                var after = rig.Engine.Store.Project;
                Assert.Equal(before with { Stage = before.Stage }, after with { Stage = before.Stage });
                Assert.All(before.Stage.Surfaces.Index(), s => Assert.Same(s.Item, after.Stage.Surfaces[s.Index]));
                Assert.All(before.Stage.Meshes.Index(), m => Assert.Same(m.Item, after.Stage.Meshes[m.Index]));
                Assert.Equal(before.Stage, after.Stage with { Surfaces = before.Stage.Surfaces, Meshes = before.Stage.Meshes, Drawings = before.Stage.Drawings });
            }
            // A hand moves one.
            var one = Stage(rig).Surfaces[Any(Stage(rig).Surfaces.Length)];
            await rig.Ok($$"""SET {{one.Id}} transform.position {"x":{{Any(9)}},"y":1,"z":2}""");
        }
        // Each piece is here once, by itself or with a layer.
        var known = Stage(rig).Surfaces.Where(s => s.Drawing is not null).SelectMany(s => s.Drawing!.Pieces.Prepend(s.Drawing.Uuid)).ToList();
        Assert.Equal(known.Count, known.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.True(taken >= 4, $"{taken} lines took something");
        log.WriteLine($"{taken} lines took something; {known.Count} pieces and layers");
    }

    [Fact]
    public async Task TwoHundredSurfacesHoldTheLaneNoMoreThanASurveysEdit()
    {
        await using var rig = new SiteRig();
        // A first, small one pays for the code's compiling.
        await Read(rig);
        await Accept(rig, "ROWS 1 2 3");
        var many = new DrawingFile().Layer("Many");
        for (var i = 0; i < 2000; i++)
            many.Box(1000 + i, $"M{i}", (1000, 100, 1000), (i * 1500, 0, 0));
        await Read(rig, many, "many.mvr");
        var was = Stage(rig).Surfaces.Length;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Accept(rig, "ROWS " + string.Join(' ', Enumerable.Range(1, 200)));
        clock.Stop();
        Assert.Equal(was + 200, Stage(rig).Surfaces.Length);
        var (heldMs, slices) = rig.Engine.DrawingHeld;
        log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"200 surfaces of 2,000 rows: {clock.Elapsed.TotalMilliseconds:0} ms in all; the lane held {slices} times, at most {heldMs:0.0} ms"));
        Assert.Equal(2, slices);
        Assert.InRange(heldMs, 0, 4 * SurveyImportTests.LaneSliceBudgetMs);
    }
}
