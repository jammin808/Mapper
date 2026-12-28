using Avalonia.Headless.XUnit;
using PlayMap.App.Link;
using PlayMap.App.ViewModels;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;

namespace PlayMap.App.Tests;

/// <summary>Delivery packages on the desk: the folder dropped, and a title's right-click with the package's other releases.</summary>
public class PackageDeskTests
{
    private const string Same = "md_same";

    /// <summary>The demo show with three releases of a package: the first and the last each with a title of its own, and one title in both.</summary>
    private static Project Show()
    {
        var show = DemoProject.Create();
        MediaPackage Release(string id, int release, char digit, params string[] items) =>
            new(id, "Titles", release, "sha256:" + new string(digit, 64), [.. items.Select((m, i) => new PackageItem($"p{i + 1:0000}", 1920, 1080, m))]);
        MediaItem Title(string id) => show.Media.First(m => m.Kind == MediaKind.Video) with { Id = id, Name = id, Kind = MediaKind.ImageSequence, Location = "/titles/" + id };
        return show with
        {
            Media = [.. show.Media, Title("md_three"), Title("md_four"), Title("md_five"), Title(Same)],
            Packages = [Release("pk_three", 3, 'a', "md_three", Same), Release("pk_four", 4, 'b', "md_four", Same), Release("pk_five", 5, 'c', "md_five")],
        };
    }

    private static string Rows(string four) => $$"""
        {"state":"done","progress":1,"words":"","rows":[
        {"id":"pk_three","name":"Titles","release":3,"digits":"aaaaaaaaaaaa","approval":"unproved","outputs":2,"used":1,"light":"green","words":"2 titles, 1 in use"},
        {"id":"pk_four","name":"Titles","release":4,"digits":"bbbbbbbbbbbb","approval":"{{four}}","outputs":2,"used":0,"light":"grey","words":"2 titles, 0 in use"},
        {"id":"pk_five","name":"Titles","release":5,"digits":"cccccccccccc","approval":"","outputs":1,"used":0,"light":"grey","words":"not on this machine"}],"more":0}
        """;

    private static IReadOnlyList<DeskAction> Releases(DeskHarness desk, string media)
    {
        DeskHarness.Pump();
        return desk.Main.ExtrasFor(desk.Main.Play.Media.Single(m => m.Id == media)).SingleOrDefault(a => a.Id == "gen.package")?.Children.ToList() ?? [];
    }

    private static IEnumerable<(string Label, string Verb)> Said(IEnumerable<DeskAction> actions) => actions.Select(a => (a.Label, a.Verb));

    [AvaloniaFact]
    public async Task ADroppedFolderIsAPackageWhenItHoldsAPackagesList()
    {
        var dir = Directory.CreateTempSubdirectory("playmap-packagedrop-");
        try
        {
            var (package, pictures) = (dir.CreateSubdirectory("titles r3").FullName, dir.CreateSubdirectory("pictures").FullName);
            File.WriteAllText(Path.Combine(package, PackageManifest.FileName), "{}");
            await using var desk = new DeskHarness();
            await DeskHarness.Settle(desk.Main.Play.ImportFilesAsync([package, pictures, Path.Combine(dir.FullName, "gone.mov")]));
            Assert.Equal(["PACKAGE IMPORT " + WireGrammar.Quote(package), "MEDIA IMPORT " + WireGrammar.Quote(pictures), "MEDIA IMPORT " + WireGrammar.Quote(Path.Combine(dir.FullName, "gone.mov"))],
                desk.Verbs());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ATitleOffersThePackagesOtherReleasesWithTheirApproval()
    {
        await using var desk = new DeskHarness(project: Show());
        desk.Link.SetSection("packages", Rows("none"));
        await desk.FlushThrottle();
        const string Four = "Use Titles release 4 (bbbb bbbb bbbb), not approved", Five = "Use Titles release 5 (cccc cccc cccc), not on this machine";
        static (string, string)[] Ways(string words, string line) =>
            [(words, line), (words + ", now", line + " NOW"), (words + ", by number", line + " BY NUMBER"), (words + ", now and by number", line + " NOW BY NUMBER")];
        Assert.Equal([.. Ways(Five, "PACKAGE USE pk_five"), .. Ways(Four, "PACKAGE USE pk_four")], Said(Releases(desk, "md_three")));
        // What is no title of a package offers none.
        Assert.Empty(Releases(desk, desk.Main.Play.Media[0].Id));
        // A title that two releases share is shown by both, and says neither which is on: each is offered.
        Assert.Equal(["pk_five", "pk_four", "pk_three"], Releases(desk, Same).Select(a => a.Verb.Split(' ')[2]).Distinct());

        // The approval came since: the menu says it as it is opened next.
        desk.Link.SetSection("packages", Rows("approved"));
        await desk.FlushThrottle();
        Assert.Equal("Use Titles release 4 (bbbb bbbb bbbb), approved", Releases(desk, "md_three")[4].Label);
        Assert.Equal("Use Titles release 3 (aaaa aaaa aaaa), approved", Releases(desk, "md_four")[4].Label);
    }

    [AvaloniaFact]
    public async Task TheMenuAndTheCardSendOneLine()
    {
        await using var desk = new DeskHarness(project: Show());
        desk.Link.SetSection("packages", Rows("approved"));
        await desk.FlushThrottle();
        var menu = Releases(desk, "md_three").Where(a => a.Verb.Contains("pk_four", StringComparison.Ordinal)).ToList();
        var card = desk.Main.Cards.Shown.Single(c => c.Title == "Package · Titles" && c.Words.StartsWith("release 4 ", StringComparison.Ordinal));
        var used = card.Actions.Where(a => a.Verb.StartsWith("PACKAGE USE ", StringComparison.Ordinal)).ToList();
        Assert.Equal(["PACKAGE USE pk_four", "PACKAGE USE pk_four NOW", "PACKAGE USE pk_four BY NUMBER", "PACKAGE USE pk_four NOW BY NUMBER"], menu.Select(a => a.Verb));
        Assert.Equal(menu.Select(a => a.Verb), used.Select(a => a.Verb));
        foreach (var action in menu.Concat(used))
        {
            Assert.Null(DeskVerbRuleTests.Fault(action.Verb));
            desk.Link.ClearSent();
            await action.Command.ExecuteAsync();
            DeskHarness.Pump();
            Assert.Equal(action.Verb, Assert.Single(desk.Verbs()));
        }
    }
}
