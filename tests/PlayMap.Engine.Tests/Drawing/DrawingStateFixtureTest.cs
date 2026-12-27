using System.Text.Json;
using System.Text.Json.Nodes;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Storage;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;
using PlayMap.Engine.Tests.Spine;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>tests/fixtures/state/drawing.json is STATE.stage.drawing from a real scenario — a later drawing of a stage that holds a wall as
/// drawn before and moved in it since, one moved by hand and one that is gone — and drawing.cards.json the cards the desk draws from it.
/// This test writes both (PLAYMAP_WRITE_FIXTURES=1) and otherwise checks that the committed files are what the engine writes now.</summary>
public sealed class DrawingStateFixtureTest
{
    private static string FixturePath(string name) => Path.Combine(NodeExe.RepoRoot(), "tests", "fixtures", "state", name);

    private static JsonObject Field(string label, string path) => new() { ["label"] = label, ["path"] = path };

    private static JsonObject Action(string label, string line) => new() { ["label"] = label, ["line"] = line };

    /// <summary>A card of one element of a list, drawn where the element has <paramref name="when"/>: its fields are the element's.</summary>
    private static JsonObject Each(string title, string list, string when, JsonArray light, string words, (string Label, string Field)[] fields, params JsonNode[] actions) => new()
    {
        ["title"] = title,
        ["path"] = $"stage.drawing.{list}[].{when}",
        ["label"] = "name",
        ["light"] = light,
        ["words"] = words.Replace("{", $"{{{list}[].", StringComparison.Ordinal),
        ["fields"] = new JsonArray([.. fields.Select(f => Field(f.Label, $"{list}[].{f.Field}"))]),
        ["actions"] = new JsonArray(actions),
    };

    private static JsonArray Lit(string light) => new(new JsonObject { ["light"] = light });

    /// <summary>The drawing's card; then one card for each layer and row, of the three kinds what can be done about it makes: taken in,
    /// moved, or nothing to send.</summary>
    private static JsonArray Cards()
    {
        (string, string)[] layer = [("Number", "number"), ("Name", "name"), ("Objects", "pieces"), ("Triangles", "triangles"), ("Size (m)", "size"), ("Surface", "here")];
        (string, string)[] row = [("Row", "row"), ("What", "what"), ("Layer", "layer"), ("Group", "group"), ("Size (m)", "size"), ("Surface", "here"), ("Shows", "source")];
        const string LayerWords = "{name}: {words} · {pieces} objects · {triangles} triangles";
        const string RowWords = "{what} {name}: {words}";
        static JsonArray Told(string list) =>
            new(new JsonObject { ["from"] = list + "[].state", ["green"] = "here", ["amber"] = new JsonArray("changed", "byHand", "copied", "gone", "notOffered") });
        JsonObject Rows() => Action("Its rows", "DRAWING LIST LAYER $(number)");
        JsonObject Move() => Action("Move it where it is drawn", "SET $(here) transform.position $(to)");
        return
        [
            new JsonObject
            {
                ["title"] = "Stage drawing",
                ["path"] = "stage.drawing",
                ["light"] = new JsonArray(new JsonObject { ["from"] = "state", ["green"] = "ready", ["amber"] = new JsonArray("reading", "accepting", "refused") }),
                ["words"] = "{file} · {state} · {words}",
                ["fields"] = new JsonArray(Field("Mark", "mark"), Field("File", "file"), Field("State", "state"), Field("Progress", "progress"), Field("Not shown here", "more")),
                ["actions"] = new JsonArray(Action("Accept all", "DRAWING ACCEPT $(mark) ALL"), Action("Accept screens", "DRAWING ACCEPT $(mark) SCREENS"), Action("Its rows", "DRAWING LIST"), Action("Discard", "DRAWING DISCARD")),
            },
            Each("Drawing layer", "layers", "take", Lit("info"), LayerWords, layer, Action("Accept as one surface", "DRAWING ACCEPT $(mark) LAYER $(number)"), Rows()),
            Each("Drawing layer, moved", "layers", "line", Lit("amber"), LayerWords, layer, Move(), Rows()),
            Each("Drawing layer, as it stands", "layers", "note", Told("layers"), LayerWords, layer, Rows()),
            Each("Drawing row", "rows", "take", Lit("info"), RowWords, row, Action("Accept", "DRAWING ACCEPT $(mark) ROWS $(row)"), Action("Listed from here", "DRAWING LIST FROM $(row)")),
            Each("Drawing row, moved", "rows", "line", Lit("amber"), RowWords, row, Move()),
            Each("Drawing row, as it stands", "rows", "note", Told("rows"), RowWords, row),
        ];
    }

    [Fact]
    public async Task TheDrawingsStateIsTheCommittedFixtureAndItsCardsReadIt()
    {
        await using var rig = new SiteRig();
        var wall = new DrawnFrom(DrawingFile.Id(1), "venue.mvr", 12, new Vec3d(10, 5, 0.2), 106, Vec3d.Zero, new Vec3d(0, 2.5, -3.1), Transform3.Identity with { Position = new Vec3d(0, 2.5, -3.1) });
        Surface On(string id, string name, DrawnFrom drawn, Transform3? at = null) =>
            new(id, name, "", at ?? drawn.Placed, [], SurfaceContent.Empty, 1, [], true, false, "#9AA5B1", ["drawing"]) { Drawing = drawn };
        var flown = wall with { Uuid = DrawingFile.Id(2), Size = new Vec3d(3, 0.4, 2), AreaM2 = 16, Drawn = new Vec3d(0, 0.2, -1), Placed = Transform3.Identity with { Position = new Vec3d(0, 0.2, -1) } };
        var arch = wall with { Uuid = DrawingFile.LayerId(4), Pieces = [DrawingFile.Id(8)], Size = new Vec3d(2, 3, 0.1), AreaM2 = 13, Drawn = new Vec3d(6, 1.5, -1.55), Placed = Transform3.Identity with { Position = new Vec3d(6, 1.5, -1.55) } };
        var r = await rig.Engine.EditAsync(SiteRig.Desk, "the stage as an earlier drawing had it", p => p.WithStage(st => st with
        {
            Surfaces =
            [
                On("sf_fixture1", "Back wall", wall),
                On("sf_fixture2", "Riser", flown, flown.Placed with { Position = new Vec3d(0.3, 0.2, -1) }),
                On("sf_fixture3", "Old portal", wall with { Uuid = DrawingFile.Id(99) }),
                On("sf_fixture4", "Portal", arch),
            ],
        }));
        Assert.True(r.Changed, r.Effect);
        var path = new DrawingFile()
            .Layer("Set")
            .Box(1, "Back wall", (10000, 200, 5000), (-5000, 3420, 0))
            .Box(2, "Riser", (3000, 2000, 400), (-1500, 0, 0))
            .Shape(5, "Damaged", [1, 2, 3], (0, 0, 0))
            .Layer("Screens")
            .Box(3, "LED", (4000, 100, 2000), (-2000, 1000, 1000), screen: true)
            .Layer("Masking")
            .Box(6, "Leg left", (1200, 50, 6000), (-6000, 500, 0))
            .Box(7, "Leg right", (1200, 50, 6000), (4800, 500, 0))
            .Projector(4, "PJ 1", (0, -12400, 7200))
            .Layer("Portal")
            .Box(8, "Arch", (2000, 100, 3000), (5000, 1000, 0))
            .Write(rig.File("venue-v2.mvr"));
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(path));
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));

        var block = JsonNode.Parse(rig.State().GetProperty("stage").GetProperty("drawing").GetRawText())!;
        // The mark is of the bytes, and a packer's bytes are its version's.
        Assert.Equal(8, block["mark"]!.GetValue<string>().Length);
        block["mark"] = "5c0e91ab";
        var fixture = new JsonObject { ["stage"] = new JsonObject { ["drawing"] = block } }.ToJsonString(FixtureJson.Indented) + "\n";
        var cards = Cards().ToJsonString(FixtureJson.Indented) + "\n";
        if (Environment.GetEnvironmentVariable("PLAYMAP_WRITE_FIXTURES") == "1")
        {
            DurableFile.WriteAllText(FixturePath("drawing.json"), fixture);
            DurableFile.WriteAllText(FixturePath("drawing.cards.json"), cards);
        }
        Assert.Equal(DurableFile.ReadAllText(FixturePath("drawing.json")).ReplaceLineEndings("\n"), fixture);
        Assert.Equal(DurableFile.ReadAllText(FixturePath("drawing.cards.json")).ReplaceLineEndings("\n"), cards);

        // Every field a card reads is in what it is drawn from, and each layer and row has a card of one kind.
        var drawing = JsonNode.Parse(fixture)!["stage"]!["drawing"]!;
        foreach (var card in Cards())
        {
            var steps = card!["path"]!.GetValue<string>().Split('.');
            var blocks = steps.Length == 2 ? [drawing.AsObject()] : drawing[steps[2][..^2]]!.AsArray().Select(b => b!.AsObject()).Where(b => b[steps[3]] is not null).ToArray();
            Assert.NotEmpty(blocks);
            Assert.All(blocks, b => Assert.All(card["fields"]!.AsArray(), f => Assert.True(b.ContainsKey(f!["path"]!.GetValue<string>().Split('.')[^1]), $"{card["title"]}: {f["path"]}")));
        }
        Assert.All(drawing["layers"]!.AsArray().Concat(drawing["rows"]!.AsArray()), b => Assert.Single(new[] { b!["take"], b["line"], b["note"] }, x => x is not null));
        Assert.Equal(["LED new", "PJ 1 place", "Back wall moved", "Riser byHand", "Old portal gone", "Damaged notOffered"],
            drawing["rows"]!.AsArray().Select(x => $"{x!["name"]} {x["state"]}"));
        Assert.Equal(["Set notOffered", "Screens notOffered", "Masking new", "Portal moved"], drawing["layers"]!.AsArray().Select(x => $"{x!["name"]} {x["state"]}"));
        Assert.True(JsonDocument.Parse(fixture).RootElement.ValueKind == JsonValueKind.Object);
    }
}
