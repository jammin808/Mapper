using System.Text.Json.Nodes;
using PlayMap.Core.Storage;
using PlayMap.Core.Wire;
using PlayMap.Engine.Host;
using PlayMap.Engine.Tests.Facade;
using PlayMap.Engine.Tests.Host;
using PlayMap.Engine.Tests.Spine;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>tests/fixtures/state/packages.json is STATE.packages from two real scenarios — a show that uses a title of release 3 with release 4
/// just taken in beside it, and a second import of that one refused — and packages.cards.json the cards the desk draws from it. This test writes both
/// (PLAYMAP_WRITE_FIXTURES=1) and otherwise checks that the committed files are what the engine writes now.</summary>
public sealed class PackageStateFixtureTest
{
    private static string FixturePath(string name) => Path.Combine(NodeExe.RepoRoot(), "tests", "fixtures", "state", name);

    private static JsonArray Fields(params (string Label, string Path)[] fields) => new([.. fields.Select(f => new JsonObject { ["label"] = f.Label, ["path"] = f.Path })]);

    private static JsonArray Actions(params (string Label, string Line)[] actions) => new([.. actions.Select(a => new JsonObject { ["label"] = a.Label, ["line"] = a.Line })]);

    private static JsonArray Cards() =>
    [
        new JsonObject
        {
            ["title"] = "Packages",
            ["path"] = "packages",
            ["light"] = new JsonArray(new JsonObject { ["from"] = "state", ["green"] = "done", ["amber"] = new JsonArray("importing", "refused") }),
            ["words"] = "{state?{state} · {words}:none taken in since this start}",
            ["fields"] = Fields(("Progress", "progress"), ("Not shown here", "more")),
            ["actions"] = Actions(("All packages", "PACKAGE LIST"), ("Stop the import", "PACKAGE IMPORT CANCEL")),
        },
        new JsonObject
        {
            ["title"] = "Package",
            ["path"] = "packages.rows[]",
            ["label"] = "name",
            ["light"] = "light",
            ["words"] = "release {release} ({digits}): {words}",
            ["fields"] = Fields(("Release", "release"), ("Digits", "digits"), ("Approval", "approval"), ("Titles", "outputs"), ("In use", "used")),
            ["actions"] = Actions(("Use this release", "PACKAGE USE {id}"), ("Use it now", "PACKAGE USE {id} NOW"),
                ("Use it by number", "PACKAGE USE {id} BY NUMBER"), ("Use it now, by number", "PACKAGE USE {id} NOW BY NUMBER"), ("All packages", "PACKAGE LIST")),
        },
    ];

    [FfmpegFact]
    public async Task ThePackagesStateIsTheCommittedFixtureAndItsCardsReadIt()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        var dir = Directory.CreateTempSubdirectory("playmap-packagestate-");
        try
        {
            await using var media = TitlePackages.Media(Path.Combine(dir.FullName, "home"));
            await using var rig = new SiteRig(null, s => s with { Media = media });
            media.Attach(rig.Engine);
            async Task Import(string folder)
            {
                await rig.Ok("PACKAGE IMPORT " + WireGrammar.Quote(folder));
                await rig.Engine.WhenPackaged.WaitAsync(TimeSpan.FromMinutes(1));
            }
            await Import(TitlePackages.Make(Path.Combine(dir.FullName, "r3")));
            await rig.Ok("PLAYLIST NEW Titles");
            await rig.Ok($"PLAYLIST ADD {rig.Engine.Store.Project.Playlists[0].Id} media:{rig.Engine.Store.Project.Media[0].Id}");
            var second = TitlePackages.Make(Path.Combine(dir.FullName, "r4"), release: 4);
            TitlePackages.Redraw(second, TitlePackages.First);
            JsonNode Block()
            {
                var (show, text) = (rig.Engine.Store.Project, rig.State().GetProperty("packages").GetRawText());
                for (var i = 0; i < show.Packages.Length; i++)
                    text = text.Replace(show.Packages[i].Id, "pk_fixture" + (i + 1), StringComparison.Ordinal);
                for (var i = 0; i < show.Media.Length; i++)
                    text = text.Replace(show.Media[i].Id, "md_fixture" + (i + 1), StringComparison.Ordinal);
                return JsonNode.Parse(text)!;
            }
            await Import(second);
            var taken = Block();
            await Import(second);
            var refused = Block();

            var fixture = new JsonObject
            {
                ["takenIn"] = new JsonObject { ["packages"] = taken },
                ["refused"] = new JsonObject { ["packages"] = refused },
            }.ToJsonString(FixtureJson.Indented) + "\n";
            var cards = Cards().ToJsonString(FixtureJson.Indented) + "\n";
            if (Environment.GetEnvironmentVariable("PLAYMAP_WRITE_FIXTURES") == "1")
            {
                DurableFile.WriteAllText(FixturePath("packages.json"), fixture);
                DurableFile.WriteAllText(FixturePath("packages.cards.json"), cards);
            }
            Assert.Equal(DurableFile.ReadAllText(FixturePath("packages.json")).ReplaceLineEndings("\n"), fixture);
            Assert.Equal(DurableFile.ReadAllText(FixturePath("packages.cards.json")).ReplaceLineEndings("\n"), cards);

            Assert.Equal(("done", "refused"), (taken["state"]!.GetValue<string>(), refused["state"]!.GetValue<string>()));
            foreach (var block in new[] { taken, refused })
            {
                var rows = block["rows"]!.AsArray();
                Assert.Equal(["3 amber", "4 grey"], rows.Select(r => $"{r!["release"]} {r["light"]}"));
                Assert.All(Cards()[0]!["fields"]!.AsArray(), f => Assert.True(block.AsObject().ContainsKey(f!["path"]!.GetValue<string>())));
                Assert.All(Cards()[1]!["fields"]!.AsArray(), f => Assert.All(rows, r => Assert.True(r!.AsObject().ContainsKey(f!["path"]!.GetValue<string>()))));
            }
        }
        finally
        {
            dir.DeleteClosed();
        }
    }
}
