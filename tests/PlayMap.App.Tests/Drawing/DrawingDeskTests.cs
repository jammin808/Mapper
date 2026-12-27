using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PlayMap.App.Controls;
using PlayMap.App.Infrastructure;
using PlayMap.App.ViewModels;
using PlayMap.Core.Show;
using PlayMap.Core.Wire;

namespace PlayMap.App.Tests.Drawing;

/// <summary>The desk's door to a stage drawing: one entry in MAP's add menu that sends the catalogue's line, and the cards of the drawing
/// read, whose presses carry the mark the node shows now.</summary>
public sealed class DrawingDeskTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DeskAction Entry(DeskHarness desk) => desk.Main.Map.Outliner.Single(g => g.IsSurfaces).AddActions.Single(a => a.Id == "add.drawing");

    private static async Task<string> Sent(DeskHarness desk, string path)
    {
        desk.Link.ClearSent();
        desk.Main.Map.PickDrawing = _ => Task.FromResult<string?>(path);
        await Entry(desk).Command.ExecuteAsync();
        DeskHarness.Pump();
        return Assert.Single(desk.Verbs());
    }

    [AvaloniaTheory]
    [InlineData("/shows/venue.mvr")]
    [InlineData("/shows/the venue/stage v2.mvr")]
    [InlineData(@"C:\Users\Show\Main stage\venue.mvr")]
    [InlineData(@"\\fileserver\drawings\new\venue.mvr")]
    [InlineData("/shows/the \"big\" one.mvr")]
    public async Task TheDrawingChosenIsReadByItsWholePath(string path)
    {
        await using var desk = new DeskHarness();
        var line = await Sent(desk, path);
        Assert.Equal("DRAWING READ " + WireGrammar.Quote(path), line);
        // What the node's door makes of that line is the path as it was chosen.
        Assert.True(WireGrammar.TryParse(line, out var parsed, out _));
        var (spec, words) = VerbCatalog.Match(parsed)!.Value;
        Assert.Equal("DRAWING READ", spec.Name);
        Assert.Null(VerbSyntax.DroppedBackslash(spec, parsed, words));
        Assert.Equal(path, parsed.Word(2));
    }

    [AvaloniaFact]
    public async Task ChoosingNoneSendsNothingAndADeskWithNoPickerSaysWhatToType()
    {
        await using var desk = new DeskHarness();
        desk.Main.Map.PickDrawing = _ => Task.FromResult<string?>(null);
        await Entry(desk).Command.ExecuteAsync();
        Assert.Empty(desk.Verbs());

        desk.Main.Map.PickDrawing = null;
        await Entry(desk).Command.ExecuteAsync();
        DeskHarness.Pump();
        Assert.Empty(desk.Verbs());
        Assert.Contains("DRAWING READ", desk.Session.LastToast!.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task ArmedTheEntryIsGreyedWithTheNodesWordsAndOpensNoPicker()
    {
        await using var desk = new DeskHarness();
        Assert.True(Entry(desk).IsEnabled);
        StateFixtures.Load(desk.Link, "show");
        await desk.Session.SendAsync("PANIC CLEAR", Ct);
        DeskHarness.Pump();
        Assert.True(desk.Main.ShowModule.Strip.IsArmed);

        var entry = Entry(desk);
        Assert.True(WireGrammar.TryParse("DRAWING READ /shows/venue.mvr", out var line, out _));
        var expected = ShowPolicy.Decide(VerbCatalog.Match(line)!.Value.Spec, line, ShowRole.Operator, new ShowFacts(true, false, false, false, "paired")).Words;
        Assert.StartsWith("Not while armed: DRAWING READ", expected, StringComparison.Ordinal);
        Assert.False(entry.IsEnabled);
        Assert.Equal(expected, entry.Refusal);
        var menu = new ContextMenu();
        DeskMenu.Fill(menu.Items, desk.Main.Map.Outliner.Single(g => g.IsSurfaces).AddActions);
        Assert.False(menu.Items.OfType<MenuItem>().Single(i => i.Tag == entry).IsEnabled);

        var asked = false;
        desk.Main.Map.PickDrawing = _ =>
        {
            asked = true;
            return Task.FromResult<string?>("/shows/venue.mvr");
        };
        desk.Link.ClearSent();
        await entry.Command.ExecuteAsync();
        Assert.False(asked);
        Assert.Empty(desk.Verbs());
    }

    [AvaloniaFact]
    public async Task TheCardsTakeFromTheDrawingTheNodeShowsNow()
    {
        await using var desk = new DeskHarness();
        StateFixtures.Load(desk.Link, "drawing");
        await desk.FlushThrottle();
        string[] Lines() => [.. desk.Main.Cards.Shown.SelectMany(c => c.Actions).Select(a => a.Verb).Where(v => v.StartsWith("DRAWING ACCEPT", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
        var before = Lines();
        Assert.Contains("DRAWING ACCEPT 5c0e91ab ALL", before);
        Assert.Contains("DRAWING ACCEPT 5c0e91ab SCREENS", before);
        Assert.Contains("DRAWING ACCEPT 5c0e91ab ROWS 1", before);
        Assert.Contains("DRAWING ACCEPT 5c0e91ab LAYER 3", before);

        // The same drawing saved again has another mark: every press follows it, and the fake refuses the old one as the node does.
        desk.Link.SetSection("stage", """{"drawing":{"mark":"0badcafe"}}""");
        await desk.FlushThrottle();
        DeskHarness.Pump();
        Assert.Equal(before.Select(l => l.Replace("5c0e91ab", "0badcafe", StringComparison.Ordinal)).Order(StringComparer.Ordinal), Lines());
        Assert.False((await desk.Session.SendAsync("DRAWING ACCEPT 5c0e91ab ALL", Ct)).Ok);
        desk.Link.ClearSent();
        var all = desk.Main.Cards.Shown.SelectMany(c => c.Actions).Single(a => a.Verb == "DRAWING ACCEPT 0badcafe ALL");
        await all.Command.ExecuteAsync();
        DeskHarness.Pump();
        Assert.Equal("DRAWING ACCEPT 0badcafe ALL", Assert.Single(desk.Verbs()));

        await desk.Session.SendAsync("DRAWING DISCARD", Ct);
        await desk.FlushThrottle();
        DeskHarness.Pump();
        Assert.Empty(Lines());
    }
}
