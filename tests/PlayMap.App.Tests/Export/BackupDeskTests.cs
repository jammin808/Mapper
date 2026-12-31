using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using PlayMap.App.Controls;
using PlayMap.App.Link;
using PlayMap.App.ViewModels;
using PlayMap.App.ViewModels.Export;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;

namespace PlayMap.App.Tests.Export;

/// <summary>The desk's door to a playlist's backup files: the entry on a playlist, a panel that says what they will be before anything is pressed, the
/// line its button sends, and a card for each set there is.</summary>
public sealed class BackupDeskTests
{
    private const long Second = 1_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MediaItem Media(string id, string name, MediaKind kind, long seconds = 0, int channels = 0) =>
        new(id, name, kind, name, "", 0, MediaInfo.Unknown with { DurationNs = seconds * Second, AudioChannels = channels, AudioCodec = channels > 0 ? "aac" : "" }, []);

    /// <summary>Main on two walls: a 10 s clip with sound that holds, then bars that move until a person's next GO. A camera has a screen of its own; one screen is off.</summary>
    private static Project Show()
    {
        var p = Project.CreateDefault("Tour");
        Output Out(string id, string name, SourceRef source) => p.Outputs[0] with { Id = id, Name = name, Mode = OutputMode.Source, Source = source, Width = 1920, Height = 1080 };
        return p with
        {
            Settings = p.Settings with { FrameRate = "25" },
            Media = [Media("clip", "Opening.mov", MediaKind.Video, 10, 2), Media("cam", "Camera 1", MediaKind.Stream)],
            Generators = [new("gn_bars", "Bars", "pattern.motion", ParamSet.Empty)],
            Playlists =
            [
                new Playlist("pl_main", "Main",
                [
                    PlaylistItem.For("it_open", SourceRef.Media("clip"), "Opening") with { End = EndAction.Hold },
                    PlaylistItem.For("it_bars", SourceRef.Generator("gn_bars"), "Walk-in"),
                ], false, null),
                new Playlist("pl_none", "None", [], false, null),
            ],
            Outputs =
            [
                Out("op_left", "Stage left", SourceRef.Playlist("pl_main")), Out("op_right", "Stage right", SourceRef.Playlist("pl_main")),
                Out("op_cam", "Camera wall", SourceRef.Media("cam")), Out("op_spare", "Spare", SourceRef.Playlist("pl_main")) with { Enabled = false },
            ],
        };
    }

    private static DeskHarness Desk(Project? show = null, Action<FakeEngineLink>? more = null) => new(link =>
    {
        link.SetSection("export", """{"state":"idle","jobs":[],"sets":[]}""");
        more?.Invoke(link);
    }, project: show ?? Show());

    private static BackupPanelViewModel Panel(DeskHarness desk) => Assert.IsType<BackupPanelViewModel>(desk.Main.Drawers.Outputs.Tabs.Single(t => t.Key == "backup").Content);

    private static IMenuTarget MainList(DeskHarness desk) => desk.Main.Play.Playlists.Single(p => p.Id == "pl_main");

    private static DeskAction Entry(DeskHarness desk) => desk.Main.ExtrasFor(MainList(desk)).Single(a => a.Label == "Make backup files…");

    private static async Task<BackupPanelViewModel> Open(DeskHarness desk)
    {
        await Entry(desk).Command.ExecuteAsync();
        return await Read(desk);
    }

    private static async Task<BackupPanelViewModel> Read(DeskHarness desk)
    {
        DeskHarness.Pump();
        await Panel(desk).Reading;
        DeskHarness.Pump();
        return Panel(desk);
    }

    private static string[] Said(IEnumerable<ExportLine> lines) => [.. lines.Select(l => l.Light + " " + l.Words)];

    private static string[] Exports(DeskHarness desk) => [.. desk.Verbs().Where(l => l.StartsWith("EXPORT", StringComparison.Ordinal))];

    /// <summary>What a person reads before the press, word for word, and the line it sends.</summary>
    [AvaloniaFact]
    public async Task APlaylistsRightClickOpensWhatItsBackupFilesWillBe()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        // It stands beside the one for a single file.
        Assert.Equal(["Export to a file…", "Make backup files…"], desk.Main.ExtrasFor(MainList(desk)).Select(a => a.Label).Where(l => l.Contains("file", StringComparison.Ordinal)));
        Assert.Same(Entry(desk), Entry(desk));

        var panel = await Open(desk);
        Assert.Equal(("outputs", "backup", "pl_main"), (desk.Main.Drawers.Open?.Key, desk.Main.Drawers.Outputs.Selected?.Key, panel.List?.Id));
        Assert.Equal(["Main"], panel.Lists.Select(l => l.Label));
        Assert.Equal(["EXPORT CHECK pl_main"], Exports(desk));
        Assert.Equal(
        [
            "green 2 cues on 2 screens: 4 files, 2 min 10 s of show",
            "green The sound, in the files of Stage left alone, or every player would sound at once",
            "amber Walk-in: it waits for a person in the show; a file has 2 min of it, and jumps where a player loops it",
            "amber The fades of the show between cues are in no file: Patterns fades its own 0.4 s, VLC cuts",
        ], Said(panel.Holds));
        Assert.Equal(
        [
            "grey Spare: it is off",
            "grey Camera wall: all it shows is left out: Camera 1 is live",
            "grey " + ExportJudge.OwnLevels,
        ], Said(panel.Leaves));
        Assert.Equal("4 video files (AV1, .mp4), at most about 10.1 GB together and most often far less, in a folder of their own in exports beside the show, with READ ME FIRST.txt: how to play them in Patterns or VLC. "
            + "Files made of this playlist before are taken away once these are whole: a player made ready on them has to be made ready again.", panel.Goes);
        Assert.Equal(("", "EXPORT SHOW pl_main", true), (panel.Why, panel.Make.Verb, panel.Make.IsEnabled));

        // All of it is on the panel, each line's light with its shape.
        var view = window.GetVisualDescendants().OfType<BackupPanelView>().Single();
        Assert.Equal(panel.Holds.Concat(panel.Leaves).Select(l => l.Words),
            view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.DataContext is ExportLine && t is not StatusMark).Select(t => t.Text));
        Assert.Equal(["✓", "✓", "△", "△", "○", "○", "○"], view.GetVisualDescendants().OfType<StatusMark>().Where(m => m.DataContext is ExportLine).Select(m => m.Text));

        desk.Link.ClearSent();
        await panel.Make.Command.ExecuteAsync();
        Assert.Equal(["EXPORT SHOW pl_main"], Exports(desk));
        window.Close();
    }

    /// <summary>The seconds and the kind change the line, the length and the size at once, and ask the node nothing.</summary>
    [AvaloniaFact]
    public async Task TheSecondsOfWhatWaitsAndTheKindAreChosenThere()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        var panel = await Open(desk);
        desk.Link.ClearSent();
        Assert.Equal((true, "120", ""), (panel.AsksSeconds, panel.SecondsHint, panel.Seconds));
        panel.Seconds = "a while";
        Assert.Equal(("the seconds are more than 0 and at most 86400", false), (panel.Why, panel.Make.IsEnabled));
        panel.Seconds = "2.5";
        Assert.Equal(("", "EXPORT SHOW pl_main UNTIL-TOLD 2.5"), (panel.Why, panel.Make.Verb));
        Assert.Equal("green 2 cues on 2 screens: 4 files, 12.5 s of show", Said(panel.Holds)[0]);
        Assert.Contains("a file has 2.5 s of it", panel.Holds[2].Words, StringComparison.Ordinal);
        panel.Kind = panel.Kinds.Single(k => k.Id == "hap-q");
        Assert.Equal("EXPORT SHOW pl_main UNTIL-TOLD 2.5 TO hap-q", panel.Make.Verb);
        // 1920 × 1088 bytes a picture at most: 250 of the clip and 63 of the bars, on two screens, and the clip's sound.
        Assert.StartsWith("4 video files (HAP Q, .mov), 68 MB to 1.3 GB together by how much is in the pictures, in a folder", panel.Goes, StringComparison.Ordinal);
        Assert.Same(panel.Kind, MainWindowTests.Find<ComboBox>(window, "BackupKind").SelectedItem);
        Assert.Empty(Exports(desk));
        Assert.True(WireGrammar.TryParse(panel.Make.Verb, out var line, out _));
        Assert.Equal("EXPORT SHOW", VerbCatalog.Match(line)?.Spec.Name);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AShowThatNothingCanBeMadeOfSaysWhyBeforeThePress()
    {
        var show = Show();
        await using var desk = Desk(show with { Outputs = [show.Outputs[0] with { Width = 1919 }, show.Outputs[1]] });
        var panel = await Open(desk);
        Assert.Equal(("Stage left: AV1 needs even sides, and this picture is 1919 × 1080: make it as HAP Q", false), (panel.Why, panel.Make.IsEnabled));
        Assert.Contains(panel.Why, panel.Make.Tip, StringComparison.Ordinal);
        panel.Kind = panel.Kinds.Single(k => k.Id == "hap-q");
        Assert.Equal(("", true), (panel.Why, panel.Make.IsEnabled));
        desk.Link.SetSection("project", """{"path":""}""");
        await Read(desk);
        Assert.Equal((Engine.Export.ExportReport.NoPlace, false, true), (panel.Why, panel.Make.IsEnabled, panel.HasReport));

        await using var none = Desk(show with { Outputs = [.. show.Outputs.Skip(2)] });
        panel = await Open(none);
        Assert.Equal("no output has a file of Main: Spare: it is off; Camera wall: all it shows is left out: Camera 1 is live", panel.Why);
        Assert.Equal((false, false), (panel.Make.IsEnabled, panel.HasReport));

        await using var empty = Desk(show with { Playlists = [show.Playlists[1]] });
        empty.Main.Drawers.Show("outputs", "backup");
        panel = await Read(empty);
        Assert.Equal(("the show has no playlist to make files of", false), (panel.Why, panel.Make.IsEnabled));
        Assert.Empty(Exports(empty));
    }

    /// <summary>Armed, the entry is greyed with the node's words, the panel says them, and neither it nor a set's card sends a line; disarmed, it reads.</summary>
    [AvaloniaFact]
    public async Task NoLineIsSentWhileTheShowIsArmed()
    {
        await using var desk = Desk();
        Assert.True(Entry(desk).IsEnabled);
        StateFixtures.Load(desk.Link, "show");
        StateFixtures.Load(desk.Link, "export");
        DeskHarness.Pump();
        Assert.True(WireGrammar.TryParse("EXPORT SHOW pl_main", out var line, out _));
        var words = ShowPolicy.Decide(VerbCatalog.Match(line)!.Value.Spec, line, ShowRole.Operator, new ShowFacts(true, false, false, false, "paired")).Words;
        Assert.Equal((false, words), (Entry(desk).IsEnabled, Entry(desk).Refusal));

        desk.Link.ClearSent();
        desk.Main.Drawers.Show("outputs", "backup");
        var panel = await Read(desk);
        panel.Choose("pl_main");
        panel.Seconds = "5";
        await Read(desk);
        var card = Assert.Single(panel.Sets);
        Assert.Equal((words, false, false, false), (panel.Why, panel.Make.IsEnabled, panel.Check.IsEnabled, card.Again.IsEnabled));
        await panel.Make.Command.ExecuteAsync();
        await panel.Check.Command.ExecuteAsync();
        await card.Again.Command.ExecuteAsync();
        Assert.Empty(Exports(desk));

        Assert.True((await desk.Session.SendAsync("SHOW DISARM", Ct)).Ok);
        await Read(desk);
        Assert.Equal(["EXPORT CHECK pl_main"], Exports(desk));
        Assert.True(panel.Make.IsEnabled);
    }

    /// <summary>What each set is worth is said with a shape as well as a colour, in the node's words, and the press that makes it again is the node's own line.</summary>
    [AvaloniaFact]
    public async Task ASetsCardSaysWhatItIsWorthAndMakesItAgain()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        StateFixtures.Load(desk.Link, "export");
        var panel = await Open(desk);
        var card = Assert.Single(panel.Sets);
        Assert.Equal(("Main", "stale: the calibration changed since it was made", "amber", true), (card.Title, card.Words, card.Light, card.IsOld));
        Assert.StartsWith("In exports/Day-1-Main-20261222-181500, made 2026-12-2", card.Place, StringComparison.Ordinal);
        Assert.EndsWith("READ ME FIRST.txt there says how to play them", card.Place, StringComparison.Ordinal);
        var view = window.GetVisualDescendants().OfType<BackupPanelView>().Single();
        string Mark() => view.GetVisualDescendants().OfType<StatusMark>().Single(m => m.DataContext == card).Text!;
        Button Press() => view.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext == card.Again);
        Assert.Equal(("△", true), (Mark(), Press().IsEffectivelyVisible));
        desk.Link.ClearSent();
        await card.Again.Command.ExecuteAsync();
        Assert.Equal(["EXPORT SHOW pl_main"], Exports(desk));

        void Say(string state, string words, string folder, string line) => desk.Link.SetSection("export",
            $$"""{"state":"idle","words":"","jobs":[],"sets":[{"folder":"{{folder}}","playlist":"pl_main","name":"Main","state":"{{state}}","words":"{{words}}","made":1798049700000,"files":6,"outputs":2,"line":"{{line}}"}]}""");
        // Made again it is another folder and the same playlist's card.
        Say("current", "current, made 14:02, 2 outputs, 6 files", "exports/Tour-Main-2", "EXPORT SHOW pl_main UNTIL-TOLD 30");
        DeskHarness.Pump();
        Assert.Same(card, Assert.Single(panel.Sets));
        Assert.Equal(("green", "✓", false), (card.Light, Mark(), Press().IsEffectivelyVisible));
        Assert.Equal("EXPORT SHOW pl_main UNTIL-TOLD 30", card.Again.Verb);
        foreach (var state in new[] { "missing", "changed", "unknown", "unreadable" })
        {
            Say(state, "3 of 6 files are missing", "exports/Tour-Main-2", "");
            DeskHarness.Pump();
            Assert.Equal(("amber", "△", "3 of 6 files are missing"), (card.Light, Mark(), card.Words));
        }
        // A playlist that is not in the show has no line to make its files again.
        Assert.False(card.Again.IsEnabled);
        Assert.Contains("the playlist they were made of is not in the show", card.Again.Tip, StringComparison.Ordinal);
        desk.Link.SetSection("export", """{"state":"idle","words":"","jobs":[],"sets":[]}""");
        DeskHarness.Pump();
        Assert.False(panel.HasSets);
        window.Close();
    }

    /// <summary>What is being made already is not asked for twice: its button and its card say so, in the node's own words, until it is over.</summary>
    [AvaloniaFact]
    public async Task ASecondPressIsGreyedWhileTheFirstIsMade()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        var panel = await Open(desk);
        void Say(string state, string line, int frames) => desk.Link.SetSection("export",
            $$"""{"state":"{{state}}","words":"","jobs":[{"id":"ex1","name":"backup files of Main","line":"{{line}}","state":"{{state}}","words":"","frames":{{frames}},"of":176}],"sets":[{"folder":"exports/Tour-Main-2","playlist":"pl_main","name":"Main","state":"stale","words":"stale","made":1798049700000,"files":6,"outputs":2,"line":"EXPORT SHOW pl_main"}]}""");
        foreach (var (state, words) in new[]
        {
            ("queued", "the backup files of Main are asked for already. EXPORT CANCEL ex1 first, to make them of the show as it is now"),
            ("drawing", "the backup files of Main are being made: 40 of 176 frames. EXPORT CANCEL ex1 first, to make them of the show as it is now"),
        })
        {
            Say(state, "EXPORT SHOW pl_main", 40);
            DeskHarness.Pump();
            Assert.Equal((words, false, false), (panel.Why, panel.Make.IsEnabled, panel.Sets[0].Again.IsEnabled));
            Assert.Contains(words, panel.Sets[0].Again.Tip, StringComparison.Ordinal);
        }
        // Files of another kind are others, and over is over.
        Say("drawing", "EXPORT SHOW pl_main TO hap-q", 40);
        DeskHarness.Pump();
        Assert.Equal(("", true, true), (panel.Why, panel.Make.IsEnabled, panel.Sets[0].Again.IsEnabled));
        Say("done", "EXPORT SHOW pl_main", 176);
        DeskHarness.Pump();
        Assert.Equal(("", true, true), (panel.Why, panel.Make.IsEnabled, panel.Sets[0].Again.IsEnabled));
        window.Close();
    }

    /// <summary>Two numbers are cues, as on the sheet.</summary>
    [AvaloniaFact]
    public async Task WhatIsOfSeveralCuesSaysSo()
    {
        var show = Show();
        var list = show.Playlists[0];
        var live = PlaylistItem.For("it_live", SourceRef.Media("cam"), "Host") with { DurationNs = Second, End = EndAction.Hold };
        await using var desk = Desk(show with { Playlists = [list with { Items = [live, live with { Id = "it_again" }, .. list.Items] }] });
        var panel = await Open(desk);
        Assert.Contains("grey Stage left, Stage right, cues 1, 2: all it shows is left out: Camera 1 is live", Said(panel.Leaves));
    }

    [AvaloniaFact]
    public async Task EveryExportLineIsOnTheRightClick()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        StateFixtures.Load(desk.Link, "export");
        var panel = await Open(desk);
        var view = window.GetVisualDescendants().OfType<BackupPanelView>().Single();
        var offered = view.GetVisualDescendants().OfType<Control>().SelectMany(c => DeskMenu.GetActions(c) ?? []).Distinct().ToList();
        string[] names = ["EXPORT CANCEL", "EXPORT CHECK", "EXPORT JOBS", "EXPORT SHOW"];
        Assert.Superset(names.ToHashSet(), offered.Where(a => a.Verb.Length > 0)
            .Select(a => VerbCatalog.Match(WireGrammar.TryParse(a.Verb, out var l, out _) ? l : throw new InvalidOperationException(a.Verb))!.Value.Spec.Name).ToHashSet());
        Assert.All(offered.Where(a => a.Verb.Length > 0), a => Assert.Null(DeskVerbRuleTests.Fault(a.Verb)));
        Assert.Contains(panel.Make, offered);
        Assert.Contains(panel.Sets[0].Again, offered);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ANodeThatMakesNoFilesOffersNoEntryAndIsAskedNothing()
    {
        await using (var old = Desk(more: link => link.WithoutVerbs.Add("EXPORT SHOW")))
            Assert.False(Entry(old).IsAvailable);
        await using var desk = new DeskHarness(project: Show());
        Assert.DoesNotContain(desk.Main.ExtrasFor(MainList(desk)), a => a.Id == "export.backup");
        desk.Main.Drawers.Show("outputs", "backup");
        var panel = await Read(desk);
        Assert.Equal(("this node makes no files", false), (panel.Why, panel.Make.IsEnabled));
        Assert.Empty(Exports(desk));
    }

    /// <summary>The panel as a person sees it, for the papers.</summary>
    [AvaloniaFact]
    public async Task ThePanelDrawn()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        StateFixtures.Load(desk.Link, "export");
        await Open(desk);
        Assert.True(MainWindowTests.Find<TextBlock>(window, "BackupIntro").IsEffectivelyVisible);
        Screens.Save(window, "backup");
        window.Close();
    }
}
