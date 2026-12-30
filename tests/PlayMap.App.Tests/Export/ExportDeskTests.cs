using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using PlayMap.App.Controls;
using PlayMap.App.Link;
using PlayMap.App.ViewModels;
using PlayMap.App.ViewModels.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;
using PlayMap.Engine.Export;

namespace PlayMap.App.Tests.Export;

/// <summary>The desk's door to an output as a file: the entry on an output and a playlist, a panel that says what will be in the file and what
/// will not before anything is pressed, the line its button sends, and the files asked for.</summary>
public sealed class ExportDeskTests
{
    private const long Second = 1_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MediaItem Media(string id, string name, MediaKind kind, long seconds = 0) =>
        new(id, name, kind, name, "", 0, MediaInfo.Unknown with { DurationNs = seconds * Second }, []);

    /// <summary>Main: a 10 s clip and a held logo of 5 s; a camera; a clip that plays until told. Left shows it over a clip of its own, right a camera.</summary>
    private static Project Show()
    {
        var p = Project.CreateDefault("Export");
        var layer = p.Canvases[0].Layers[0];
        Output Out(string id, string name, SourceRef source) => p.Outputs[0] with { Id = id, Name = name, Mode = OutputMode.Source, Source = source, Width = 1920, Height = 1080 };
        return p with
        {
            Settings = p.Settings with { FrameRate = "25" },
            Media = [Media("clip", "Opening.mov", MediaKind.Video, 10), Media("logo", "Logo.png", MediaKind.Image), Media("cam", "Camera 1", MediaKind.Stream)],
            Canvases = [p.Canvases[0] with { Id = "cv_1", Layers = [layer with { Id = "ly_1", Source = SourceRef.Media("clip") }, layer with { Id = "ly_2", Source = SourceRef.Playlist("pl_main") }] }],
            Playlists =
            [
                new Playlist("pl_main", "Main",
                [
                    PlaylistItem.For("it_open", SourceRef.Media("clip"), "Opening"),
                    PlaylistItem.For("it_logo", SourceRef.Media("logo"), "Logo") with { DurationNs = 5 * Second, End = EndAction.Hold },
                    PlaylistItem.For("it_cam", SourceRef.Media("cam"), "Camera") with { DurationNs = 5 * Second, End = EndAction.Hold },
                    PlaylistItem.For("it_slide", SourceRef.Media("logo"), "Slide") with { Transition = TransitionKind.Fade, TransitionNs = Second },
                ], false, null),
                new Playlist("pl_none", "None", [], false, null),
            ],
            Outputs = [Out("op_left", "Stage left", SourceRef.None) with { Mode = OutputMode.Canvas, Source = SourceRef.Canvas("cv_1") }, Out("op_right", "Stage right", SourceRef.Media("cam"))],
        };
    }

    /// <summary>A desk on a node that makes files, with none asked for.</summary>
    private static DeskHarness Desk(params string[] without) => new(link =>
    {
        link.SetSection("export", """{"state":"idle","jobs":[]}""");
        link.WithoutVerbs.UnionWith(without);
    }, project: Show());

    private static DeskHarness Desk(Action<FakeEngineLink> more, Project show) => new(link =>
    {
        link.SetSection("export", """{"state":"idle","jobs":[]}""");
        more(link);
    }, project: show);

    private static ExportPanelViewModel Panel(DeskHarness desk) => Assert.IsType<ExportPanelViewModel>(desk.Main.Drawers.Outputs.Tabs.Single(t => t.Key == "export").Content);

    private static IMenuTarget Output(DeskHarness desk, string id) => desk.Main.Map.Outliner.SelectMany(g => g.Nodes).Single(n => n.Kind == "output" && n.Id == id);

    private static DeskAction Entry(DeskHarness desk, IMenuTarget target) => desk.Main.ExtrasFor(target).Single(a => a.Label == "Export to a file…");

    private static async Task<ExportPanelViewModel> Open(DeskHarness desk, IMenuTarget target)
    {
        await Entry(desk, target).Command.ExecuteAsync();
        return await Read(desk);
    }

    private static async Task<ExportPanelViewModel> Read(DeskHarness desk)
    {
        DeskHarness.Pump();
        await Panel(desk).Reading;
        DeskHarness.Pump();
        return Panel(desk);
    }

    private static string[] Said(IEnumerable<ExportLine> lines) => [.. lines.Select(l => l.Light + " " + l.Words)];

    private static string[] Exports(DeskHarness desk) => [.. desk.Verbs().Where(l => l.StartsWith("EXPORT", StringComparison.Ordinal))];

    [AvaloniaFact]
    public async Task ARightClickOnAnOutputOrAPlaylistOpensThePanelOnIt()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);

        var panel = await Open(desk, Output(desk, "op_left"));
        Assert.Equal(("outputs", "export"), (desk.Main.Drawers.Open?.Key, desk.Main.Drawers.Outputs.Selected?.Key));
        Assert.Equal(("op_left", "pl_main", "it_open"), (panel.Output?.Id, panel.Show?.Id, panel.Run?.Id));
        Assert.Equal(["EXPORT CHECK pl_main"], Exports(desk));

        // An output that shows no playlist is one as it stands.
        await Open(desk, Output(desk, "op_right"));
        Assert.Equal(("op_right", ""), (panel.Output?.Id, panel.Show?.Id));

        IMenuTarget list = desk.Main.Play.Playlists.Single(p => p.Id == "pl_main");
        await Open(desk, list);
        Assert.Equal(("op_left", "pl_main"), (panel.Output?.Id, panel.Show?.Id));
        Assert.Same(Entry(desk, list), Entry(desk, list));
        window.Close();
    }

    /// <summary>What a person reads before a press, word for word.</summary>
    [AvaloniaFact]
    public async Task ThePanelSaysWhatWillBeInTheFileAndWhatWillNot()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        var panel = await Open(desk, Output(desk, "op_left"));

        Assert.Equal(["Opening → Logo · 15 s", "Camera · 5 s", "Slide · until told"], panel.Runs.Select(r => r.Label));
        Assert.Equal(
        [
            "green 15 s: 375 pictures of 1920 × 1080, 25 a second",
            "green All this output is sent: its warp, blend, masks, colour and effects",
            "green It holds Logo's last picture",
            "amber Opening.mov starts its clock with the run; in the show it runs on",
        ], Said(panel.Holds));
        Assert.Equal(["grey Sound: the file is silent"], Said(panel.Leaves));
        // Few players play either kind: said before the press, first and where the file is named.
        Assert.Contains("The player has to play the kind of file chosen, HAP Q or AV1, and Windows' own plays neither as it comes", MainWindowTests.Find<TextBlock>(window, "ExportIntro").Text, StringComparison.Ordinal);
        Assert.Equal("One video file (HAP Q, .mov, which Windows' own player does not play), 39 MB to 778 MB by how much is in the picture, in the folder exports beside the show.", panel.Goes);
        Assert.Equal("", panel.Why);

        // The camera is said of its own run alone.
        panel.Run = panel.Runs[1];
        Assert.Equal(["grey Sound: the file is silent", "grey Camera 1 is live", "grey Where a picture is left out, the file is black"], Said(panel.Leaves));
        Assert.Equal("amber This output's warp, blend, masks, colour and effects, but for what is not in the file", Said(panel.Holds)[1]);
        DeskHarness.Pump();
        var view = window.GetVisualDescendants().OfType<ExportPanelView>().Single();
        Assert.Equal(panel.Holds.Concat(panel.Leaves).Select(l => l.Words),
            view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.DataContext is ExportLine && t is not StatusMark).Select(t => t.Text));
        Assert.Equal(["EXPORT CHECK pl_main"], Exports(desk));

        // An output nothing can be made of says why, and its button too.
        panel.Output = panel.Outputs.Single(o => o.Id == "op_right");
        Assert.Equal("Stage right: all it shows is left out: Camera 1 is live", panel.Why);
        Assert.False(panel.Make.IsEnabled);
        Assert.Contains(panel.Why, panel.Make.Tip, StringComparison.Ordinal);
        Assert.False(panel.HasReport);
        window.Close();
    }

    /// <summary>The clip has sound: the runs it is in say so, and what a file of them does not carry; the others stay silent.</summary>
    [AvaloniaFact]
    public async Task ARunWithSoundSaysItsFileHasIt()
    {
        var show = Show();
        await using var desk = Desk(_ => { }, show with { Media = [show.Media[0] with { Info = show.Media[0].Info with { AudioChannels = 2, AudioCodec = "aac" } }, .. show.Media.Skip(1)] });
        var panel = await Open(desk, Output(desk, "op_left"));
        Assert.Contains("green The sound of each item, at the item's own volume", Said(panel.Holds));
        Assert.Equal(["grey the grand master on sound: a file has each item at its own volume"], Said(panel.Leaves));
        // Fifteen seconds of it are 4 MB.
        Assert.Contains("43 MB to 782 MB", panel.Goes, StringComparison.Ordinal);
        panel.Run = panel.Runs[1];
        Assert.Equal(["grey Sound: the file is silent", "grey Camera 1 is live", "grey Where a picture is left out, the file is black"], Said(panel.Leaves));
    }

    [AvaloniaFact]
    public async Task TheButtonSendsTheLineOfWhatIsChosen()
    {
        await using var desk = Desk();
        var panel = await Open(desk, Output(desk, "op_left"));
        Assert.Equal("EXPORT OUTPUT op_left PLAYLIST pl_main FROM it_open", panel.Make.Verb);
        Assert.False(panel.AsksSeconds);
        Assert.Equal(("EXPORT SHOW pl_main", true), (panel.MakeSet.Verb, panel.MakeSet.IsEnabled));

        // A run that plays until told is made of the seconds a person gives.
        panel.Run = panel.Runs[2];
        Assert.True(panel.AsksSeconds);
        Assert.Equal(("Slide plays until a person's next GO: say how many seconds of it to make", false), (panel.Why, panel.Make.IsEnabled));
        panel.Seconds = "a while";
        Assert.Equal("the seconds are more than 0 and at most 86400", panel.Why);
        panel.Seconds = "2.5";
        Assert.Equal(("", "EXPORT OUTPUT op_left PLAYLIST pl_main FROM it_slide SECONDS 2.5"), (panel.Why, panel.Make.Verb));
        Assert.Equal("2.5 s: 63 pictures of 1920 × 1080, 25 a second", panel.Holds[0].Words);
        Assert.Equal(["green Slide, which plays until a person's next GO: 2.5 s of it", "amber It cuts to Slide, for the GO's own fade is in no file"], Said(panel.Holds)[2..4]);

        panel.Show = panel.Shows[0];
        await Read(desk);
        Assert.Equal("What the output shows now, as it stands", panel.Holds[2].Words);
        Assert.Equal(("60", "", "EXPORT OUTPUT op_left"), (panel.SecondsHint, panel.Seconds, panel.Make.Verb));
        Assert.False(panel.MakeSet.IsEnabled);
        Assert.Contains("it is of a playlist: choose one", panel.MakeSet.Tip, StringComparison.Ordinal);

        desk.Link.ClearSent();
        await panel.Make.Command.ExecuteAsync();
        Assert.Equal(["EXPORT OUTPUT op_left"], Exports(desk));
    }

    [AvaloniaFact]
    public async Task TheOtherKindOfFileIsChosenAndWhatItCannotHoldIsSaidBeforeThePress()
    {
        var show = Show();
        await using var desk = Desk(_ => { }, show with { Outputs = [show.Outputs[0], show.Outputs[0] with { Id = "op_odd", Name = "Narrow", Width = 1919 }, show.Outputs[0] with { Id = "op_tall", Name = "Tower", Height = 8706 }] });
        var window = MainWindowTests.Open(desk);
        var panel = await Open(desk, Output(desk, "op_left"));
        Assert.Equal(["HAP Q (.mov)", "AV1 (.mp4)"], panel.Kinds.Select(k => k.Label));
        Assert.Same(panel.Kinds[0], panel.Kind);
        panel.Kind = panel.Kinds[1];
        Assert.Equal(("", "EXPORT OUTPUT op_left PLAYLIST pl_main FROM it_open TO av1"), (panel.Why, panel.Make.Verb));
        Assert.Equal("One video file (AV1, .mp4, which Windows' own player plays only with an extension from its store), at most about 583 MB and most often far less, in the folder exports beside the show.", panel.Goes);
        Assert.Same(panel.Kind, MainWindowTests.Find<ComboBox>(window, "ExportKind").SelectedItem);

        panel.Output = panel.Outputs.Single(o => o.Id == "op_odd");
        Assert.Equal(("Narrow: AV1 needs even sides, and this picture is 1919 × 1080: make it as HAP Q", false), (panel.Why, panel.Make.IsEnabled));
        panel.Output = panel.Outputs.Single(o => o.Id == "op_tall");
        Assert.Equal(("Tower: AV1 is made of at most 16384 × 8704, and this picture is 1920 × 8706: make it as HAP Q", false), (panel.Why, panel.Make.IsEnabled));
        // The playlist's backup files are of every output: one that AV1 has no file of is named before the press.
        Assert.False(panel.MakeSet.IsEnabled);
        Assert.Contains("Narrow: AV1 needs even sides, and this picture is 1919 × 1080: make it as HAP Q; Tower: AV1 is made of at most 16384 × 8704", panel.MakeSet.Tip, StringComparison.Ordinal);
        panel.Kind = panel.Kinds[0];
        Assert.Equal(("", true), (panel.Why, panel.Make.IsEnabled));
        window.Close();
    }

    /// <summary>What the node would refuse is said before the press, in the node's words, beside what the file would hold.</summary>
    [AvaloniaFact]
    public async Task AShowNeverSavedAndADraftOfThisDeskAreSaidBeforeThePress()
    {
        await using var desk = Desk();
        var panel = await Open(desk, Output(desk, "op_left"));
        Assert.True(panel.Make.IsEnabled);
        desk.Link.SetSection("project", """{"path":""}""");
        await Read(desk);
        Assert.Equal((ExportReport.NoPlace, false, true), (panel.Why, panel.Make.IsEnabled, panel.HasReport));
        desk.Link.SetSection("project", """{"path":"/shows/a.playmap"}""");
        await Read(desk);
        Assert.Equal(("", true), (panel.Why, panel.Make.IsEnabled));

        string Draft(string session) => $$$"""{"blind":{"on":true,"owner":"x","session":"{{{session}}}","transport":"{{{desk.Session.Transport}}}","changes":1}}""";
        desk.Link.SetSection("show", Draft("another"));
        await Read(desk);
        Assert.Equal(("", true), (panel.Why, panel.Make.IsEnabled));
        desk.Link.SetSection("show", Draft(desk.Session.SessionId));
        await Read(desk);
        Assert.Equal((ExportReport.OfADraft, false, true), (panel.Why, panel.Make.IsEnabled, panel.HasReport));
    }

    [AvaloniaFact]
    public async Task AnOutputThatShowsAPlaylistAloneSaysToChooseIt()
    {
        var show = Show();
        await using var desk = Desk(_ => { }, show with { Outputs = [show.Outputs[0], show.Outputs[1] with { Source = SourceRef.Playlist("pl_main") }] });
        var panel = await Open(desk, Output(desk, "op_right"));
        panel.Show = panel.Shows[0];
        await Read(desk);
        Assert.Equal(("Stage right shows the playlist Main: choose it under What plays", false), (panel.Why, panel.Make.IsEnabled));
    }

    /// <summary>The file lands on the node's machine: a desk on another one says which.</summary>
    [AvaloniaFact]
    public async Task ADeskOnAnotherMachineNamesTheNodeTheFileLandsOn()
    {
        await using var desk = Desk(link => link.Role = "remote", Show());
        var panel = await Open(desk, Output(desk, "op_left"));
        Assert.EndsWith($", in the folder exports beside the show, on {desk.Session.State.Name}.", panel.Goes, StringComparison.Ordinal);
        Assert.NotEqual("", desk.Session.State.Name);
    }

    [AvaloniaFact]
    public async Task AnEditOfTheShowAndAChangeOnTheAirAreReadAgainWhileThePanelIsShown()
    {
        await using var desk = Desk();
        var panel = await Open(desk, Output(desk, "op_left"));
        Assert.True((await desk.Session.SendAsync("SET it_logo durationNs 20000000000", Ct)).Ok);
        await Read(desk);
        Assert.Equal("Opening → Logo · 30 s", panel.Runs[0].Label);

        desk.Link.ClearSent();
        Assert.True((await desk.Session.SendAsync("BLACKOUT ON", Ct)).Ok);
        await Read(desk);
        Assert.Equal(["EXPORT CHECK pl_main"], Exports(desk));
        Assert.Contains("grey blackout: on the air now", Said(panel.Leaves));

        desk.Main.Drawers.Open = null;
        desk.Link.ClearSent();
        Assert.True((await desk.Session.SendAsync("SET it_logo durationNs 5000000000", Ct)).Ok);
        await Read(desk);
        Assert.Empty(Exports(desk));
    }

    /// <summary>Armed, the entry is greyed with the node's words, the panel says them, and it sends no line; disarmed, it reads.</summary>
    [AvaloniaFact]
    public async Task NoLineIsSentWhileTheShowIsArmed()
    {
        await using var desk = Desk();
        var entry = Entry(desk, Output(desk, "op_left"));
        Assert.True(entry.IsEnabled);
        StateFixtures.Load(desk.Link, "show");
        DeskHarness.Pump();
        Assert.True(WireGrammar.TryParse("EXPORT OUTPUT op_left", out var line, out _));
        var words = ShowPolicy.Decide(VerbCatalog.Match(line)!.Value.Spec, line, ShowRole.Operator, new ShowFacts(true, false, false, false, "paired")).Words;
        Assert.Equal((false, words), (entry.IsEnabled, entry.Refusal));

        desk.Link.ClearSent();
        desk.Main.Drawers.Show("outputs", "export");
        var panel = await Read(desk);
        panel.Show = panel.Shows.Single(s => s.Id == "pl_main");
        panel.Output = panel.Outputs[1];
        await Read(desk);
        Assert.Equal((words, false, false), (panel.Why, panel.Make.IsEnabled, panel.Check.IsEnabled));
        await panel.Make.Command.ExecuteAsync();
        await panel.Check.Command.ExecuteAsync();
        Assert.Empty(Exports(desk));

        Assert.True((await desk.Session.SendAsync("SHOW DISARM", Ct)).Ok);
        await Read(desk);
        Assert.Equal(["EXPORT CHECK pl_main"], Exports(desk));
        Assert.Equal("Stage right: all it shows is left out: Camera 1 is live", panel.Why);
    }

    [AvaloniaFact]
    public async Task EveryExportLineIsOnTheRightClick()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        StateFixtures.Load(desk.Link, "export");
        var panel = await Open(desk, Output(desk, "op_left"));
        var view = window.GetVisualDescendants().OfType<ExportPanelView>().Single();
        var offered = view.GetVisualDescendants().OfType<Control>().SelectMany(c => DeskMenu.GetActions(c) ?? []).Distinct().ToList();
        var rows = offered.Where(a => a.Verb.Length > 0).Select(a => VerbCatalog.Match(WireGrammar.TryParse(a.Verb, out var l, out _) ? l : throw new InvalidOperationException(a.Verb))!.Value.Spec.Name).Distinct().Order(StringComparer.Ordinal);
        Assert.Equal(VerbCatalog.All.Where(v => v.Name.StartsWith("EXPORT ", StringComparison.Ordinal)).Select(v => v.Name).Order(StringComparer.Ordinal), rows);
        Assert.All(offered.Where(a => a.Verb.Length > 0), a => Assert.Null(DeskVerbRuleTests.Fault(a.Verb)));
        Assert.Contains(panel.Make, offered);
        window.Close();
    }

    /// <summary>Each file asked for has its light with its shape, how far it is and what can be done; its end is said once.</summary>
    [AvaloniaFact]
    public async Task TheFilesAskedForFollowStateAndAnEndIsSaidOnce()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        StateFixtures.Load(desk.Link, "export");
        var panel = await Open(desk, Output(desk, "op_left"));
        Assert.DoesNotContain(desk.Session.Toasts, t => t.Verb == "EXPORT JOBS");
        var making = panel.Jobs[0];
        Assert.Equal(("info", "Flat wall", "4500 of 90000 frames", "5 % · 28 min 30 s left"), (making.Light, making.Title, making.Words, making.Value));
        Assert.Equal(("green", "", false), (panel.Jobs[1].Light, panel.Jobs[1].Value, panel.Jobs[1].Stop.IsEnabled));
        Assert.Equal(("EXPORT CANCEL ex00000001", true), (making.Stop.Verb, making.Stop.IsEnabled));
        var view = window.GetVisualDescendants().OfType<ExportPanelView>().Single();
        Assert.Equal(["i", "✓", "✓"], view.GetVisualDescendants().OfType<StatusMark>().Where(m => m.DataContext is ExportJobRow).Select(m => m.Text));

        void Say(string state, string words) => desk.Link.SetSection("export",
            $$"""{"state":"{{(state == "held" ? "held" : "idle")}}","words":"{{(state == "held" ? "waits: Main plays" : "")}}","jobs":[{"id":"ex00000001","state":"{{state}}","words":"{{words}}"}]}""");
        Say("held", "4500 of 90000 frames");
        DeskHarness.Pump();
        Assert.Equal(("amber", "waits: Main plays"), (making.Light, panel.Waits));
        Say("failed", "Opening.mov is not there");
        DeskHarness.Pump();
        Assert.Same(making, panel.Jobs[0]);
        Assert.Equal(("red", "", ""), (making.Light, making.Value, panel.Waits));
        Assert.Equal(("EXPORT OUTPUT op_flat SECONDS 3600", true, "Take it off the list"), (making.Again.Verb, making.Again.IsEnabled, making.Stop.Label));
        var said = Assert.Single(desk.Session.Toasts, t => t.Verb == "EXPORT JOBS");
        Assert.Equal((ToastKind.Refused, "Flat wall: Opening.mov is not there"), (said.Kind, said.Text));

        // A file that is softer than it should be is no plain done.
        Say("drawing", "making ready");
        DeskHarness.Pump();
        desk.Link.SetSection("export", """{"state":"idle","words":"","jobs":[{"id":"ex00000001","state":"done","words":"exports/Flat-wall.mov, soft at 1:12 (27 dB)","file":"exports/Flat-wall.mov","note":"soft at 1:12 (27 dB)"}]}""");
        DeskHarness.Pump();
        Assert.Equal("amber", making.Light);
        said = desk.Session.Toasts.Last(t => t.Verb == "EXPORT JOBS");
        Assert.Equal((ToastKind.Info, "Flat wall: soft at 1:12 (27 dB), in exports/Flat-wall.mov"), (said.Kind, said.Text));

        // A playlist's whole set is one card: how many of its files are made, and a line for each that something is said of.
        TextBlock Lines() => view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "ExportSaid" && t.DataContext == making);
        Assert.False(Lines().IsVisible);
        desk.Link.SetSection("export", """{"state":"drawing","words":"","jobs":[{"id":"ex00000001","state":"drawing","words":"run 2 of 3: 00:12 of 01:00","frames":300,"of":1200,"leftS":95,"files":6,"made":2,"said":["01-Opening-Left.mp4: soft at 0:01 (27 dB)","and 3 more"]}]}""");
        DeskHarness.Pump();
        Assert.Equal(("run 2 of 3: 00:12 of 01:00", "25 % · 1 min 35 s left · 2 of 6 files"), (making.Words, making.Value));
        Assert.Equal((true, "01-Opening-Left.mp4: soft at 0:01 (27 dB)\nand 3 more"), (Lines().IsVisible, Lines().Text));
        window.Close();
    }

    [AvaloniaFact]
    public async Task ANodeWithoutTheVerbOffersNoEntry()
    {
        await using var desk = Desk("EXPORT CHECK", "EXPORT OUTPUT", "EXPORT JOBS", "EXPORT CANCEL");
        Assert.False(Entry(desk, Output(desk, "op_left")).IsAvailable);
    }

    /// <summary>A node whose STATE has no export block answers EXPORT CHECK all the same and makes nothing.</summary>
    [AvaloniaFact]
    public async Task ANodeThatMakesNoFilesOffersNoEntryAndIsAskedNothing()
    {
        await using var desk = new DeskHarness(project: Show());
        Assert.DoesNotContain(desk.Main.ExtrasFor(Output(desk, "op_left")), a => a.Id == "export.open");
        desk.Main.Drawers.Show("outputs", "export");
        var panel = await Read(desk);
        Assert.Equal(("this node makes no files", false), (panel.Why, panel.Make.IsEnabled));
        Assert.Empty(Exports(desk));
    }

    [Fact]
    public async Task TheDemoShowsThePanel()
    {
        await using var demo = new FakeEngineLink(autoTick: true);
        Assert.Contains("\"export\":{\"state\":\"idle\"", demo.State.Json, StringComparison.Ordinal);
    }

    /// <summary>The panel as a person sees it, for the papers.</summary>
    [AvaloniaFact]
    public async Task ThePanelDrawn()
    {
        await using var desk = Desk();
        var window = MainWindowTests.Open(desk);
        StateFixtures.Load(desk.Link, "export");
        var panel = await Open(desk, Output(desk, "op_left"));
        panel.Run = panel.Runs[1];
        DeskHarness.Pump();
        Assert.True(MainWindowTests.Find<ContentControl>(window, "ExportMake").IsEffectivelyVisible);
        Screens.Save(window, "export");
        window.Close();
    }
}
