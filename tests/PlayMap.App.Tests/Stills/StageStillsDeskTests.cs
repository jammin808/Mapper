using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using PlayMap.App.Controls;
using PlayMap.App.Infrastructure;
using PlayMap.App.Link;
using PlayMap.App.ViewModels;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Show;
using PlayMap.Core.Storage;
using PlayMap.Core.Wire;

namespace PlayMap.App.Tests.Stills;

/// <summary>The desk's door to pictures of the stage: one list on a right-click where the stage's view is empty and on the Viewpoints
/// group, each entry sending the line it names; a viewpoint's own entry; and the end of a set, said once.</summary>
public sealed class StageStillsDeskTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static OutlinerGroup Viewpoints(DeskHarness desk) => desk.Main.Map.Outliner.Single(g => g.Icon == "viewpoint");

    private static DeskAction Pictures(DeskHarness desk) => Viewpoints(desk).AddActions.Single(a => a.Label == "Pictures of the stage");

    private static string[] Lines(DeskHarness desk) => [.. Pictures(desk).Children.Select(a => a.Verb)];

    private static async Task Edit(DeskHarness desk, string line)
    {
        var reply = await desk.Session.SendAsync(line, Ct);
        Assert.True(reply.Ok, line + ": " + reply.Text);
        DeskHarness.Pump();
    }

    private static DeskAction[] Opened(MapViewport viewport) =>
        [.. Assert.IsType<ContextMenu>(viewport.ContextMenu).Items.OfType<MenuItem>().Select(i => i.Tag).OfType<DeskAction>()];

    [AvaloniaFact]
    public async Task ARightClickOnNothingOffersTheGroupsOwnListAndOnAnObjectThatObjects()
    {
        await using var desk = new DeskHarness();
        var window = MainWindowTests.Open(desk);
        desk.Main.Workspace = Workspace.Map;
        DeskHarness.Pump();
        var viewport = MainWindowTests.Find<MapViewport>(window, "Viewport");
        Point[] points = [.. from x in Enumerable.Range(1, 19) from y in Enumerable.Range(1, 19) select new Point(viewport.Bounds.Width * x / 20, viewport.Bounds.Height * y / 20)];
        void RightClick(Point p)
        {
            var at = viewport.TranslatePoint(p, window)!.Value;
            window.MouseDown(at, MouseButton.Right, RawInputModifiers.None);
            window.MouseUp(at, MouseButton.Right, RawInputModifiers.None);
            DeskHarness.Pump();
        }

        desk.Main.Map.Select("surface", "sf_cube");
        RightClick(points.First(p => viewport.HitTestObject(p) is null));
        Assert.Equal(Viewpoints(desk).AddActions, Opened(viewport));
        Assert.Contains(Pictures(desk), Opened(viewport));
        Assert.Equal(("surface", "sf_cube"), (desk.Main.Map.SelectedKind, desk.Main.Map.SelectedId));
        viewport.ContextMenu!.Close();

        var on = points.First(p => viewport.HitTestObject(p) is { Kind: "surface" });
        var hit = viewport.HitTestObject(on)!.Value.Id;
        RightClick(on);
        Assert.Equal(desk.Main.Map.Outliner.SelectMany(g => g.Nodes).Single(n => n.Id == hit).Actions, Opened(viewport));
        Assert.DoesNotContain(Pictures(desk), Opened(viewport));
        viewport.ContextMenu!.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task EachEntrySendsTheLineItNamesAndTheNodesDoorKnowsIt()
    {
        await using var desk = new DeskHarness();
        foreach (var s in desk.Link.CurrentProject.Stage.Surfaces.Where(s => !s.Visible))
            await Edit(desk, $"SURFACE SHOW {s.Id} ON");
        Assert.Equal(["Front", "From the side", "From the audience", "All three", "All three, for the crew (no content)"], Pictures(desk).Children.Select(a => a.Label));
        Assert.Equal(["STAGE STILL FRONT", "STAGE STILL OBLIQUE", "STAGE STILL AUDIENCE", "STAGE STILL ALL", "STAGE STILL ALL CREW"], Lines(desk));
        foreach (var action in Pictures(desk).Children)
        {
            desk.Link.ClearSent();
            await action.Command.ExecuteAsync();
            DeskHarness.Pump();
            Assert.Equal(action.Verb, Assert.Single(desk.Verbs()));
            Assert.True(WireGrammar.TryParse(action.Verb, out var line, out _));
            Assert.Equal("STAGE STILL", VerbCatalog.Match(line)!.Value.Spec.Name);
        }
    }

    [AvaloniaTheory]
    // 50 degrees across the view. 896 x 716 of it is taller than 16:9: the lens is wider by 716 / 896 x 16 / 9 in its half tangent.
    [InlineData(908, 725, 67.04)]
    [InlineData(1600, 900, 50)]
    [InlineData(1600, 500, 50)]
    public async Task AViewpointFromThisViewSeesAllOfTheView(double width, double height, double degrees)
    {
        await using var desk = new DeskHarness();
        desk.Main.Map.CameraMoved(width, height);
        var line = Viewpoints(desk).AddActions.Single(a => a.Label == "Viewpoint from this view").Verb;

        var made = System.Text.Json.Nodes.JsonNode.Parse(line["ADD viewpoint ".Length..])!["intrinsics"]!;
        Assert.Equal((1920, 1080), ((int)made["width"]!, (int)made["height"]!));
        Assert.Equal(degrees, 2 * Math.Atan(960 / (double)made["fx"]!) * 180 / Math.PI, 0.05);
        Assert.Equal((double)made["fx"]!, (double)made["fy"]!, 9);
    }

    [AvaloniaFact]
    public async Task TheHiddenPiecesEntryIsThereWhileTheStageHasOneInTheRoom()
    {
        await using var desk = new DeskHarness();
        foreach (var s in desk.Link.CurrentProject.Stage.Surfaces.Where(s => !s.Visible))
            await Edit(desk, $"SURFACE SHOW {s.Id} ON");
        Assert.DoesNotContain("STAGE STILL ALL HIDDEN", Lines(desk));

        await Edit(desk, "SURFACE SHOW sf_cube OFF");
        Assert.Equal(["STAGE STILL FRONT", "STAGE STILL OBLIQUE", "STAGE STILL AUDIENCE", "STAGE STILL ALL", "STAGE STILL ALL HIDDEN", "STAGE STILL ALL CREW"], Lines(desk));
        Assert.Equal("All three, hidden pieces too", Pictures(desk).Children.Single(a => a.Verb == "STAGE STILL ALL HIDDEN").Label);
        await Edit(desk, "SURFACE SHOW sf_cube ON");
        Assert.DoesNotContain("STAGE STILL ALL HIDDEN", Lines(desk));
    }

    [AvaloniaFact]
    public async Task AHiddenSurfaceOfAProjectorsOwnRasterIsNoPieceOfTheStage()
    {
        var project = Project.CreateDefault("Flat");
        var quad = new Surface("sf_flat", "Flat", "ms_none", Transform3.Identity, [], SurfaceContent.Empty, 1, [], false, false, "#CE93D8", [])
        {
            Pixel = new PixelQuad("pj_1", new Vec2d(0, 0), new Vec2d(1, 0), new Vec2d(1, 1), new Vec2d(0, 1), null),
        };
        await using var desk = new DeskHarness(project: project with { Stage = project.Stage with { Surfaces = [quad] } });
        Assert.DoesNotContain("STAGE STILL ALL HIDDEN", Lines(desk));
    }

    [AvaloniaFact]
    public async Task ArmedEveryEntryIsGreyedWithTheNodesWords()
    {
        await using var desk = new DeskHarness();
        await Edit(desk, "ADD viewpoint " + VerbText.Json(new Viewpoint("", "Row F", Intrinsics.FromFieldOfView(1920, 1080, 60), Pose.LookAt(new Vec3d(0, 1.2, 12), Vec3d.Zero, Vec3d.UnitY))));
        DeskAction[] Entries() => [.. Pictures(desk).Children, Assert.Single(Viewpoints(desk).Nodes[^1].Actions, a => a.Label == "Picture from here")];
        Assert.All(Entries(), a => Assert.True(a.IsEnabled, a.Refusal));
        StateFixtures.Load(desk.Link, "show");
        await desk.Session.SendAsync("PANIC CLEAR", Ct);
        DeskHarness.Pump();
        Assert.True(desk.Main.ShowModule.Strip.IsArmed);

        Assert.All(Entries(), a =>
        {
            Assert.True(WireGrammar.TryParse(a.Verb, out var line, out _));
            var expected = ShowPolicy.Decide(VerbCatalog.Match(line)!.Value.Spec, line, ShowRole.Operator, new ShowFacts(true, false, false, false, "paired")).Words;
            Assert.StartsWith("Not while armed: STAGE STILL", expected, StringComparison.Ordinal);
            Assert.False(a.IsEnabled);
            Assert.Equal(expected, a.Refusal);
        });
        desk.Link.ClearSent();
        await Entries()[0].Command.ExecuteAsync();
        Assert.Empty(desk.Verbs());
    }

    [AvaloniaFact]
    public async Task AViewpointsOwnMenuTakesThePictureFromIt()
    {
        await using var desk = new DeskHarness();
        foreach (var name in (string[])["Row F", "Balcony"])
            await Edit(desk, "ADD viewpoint " + VerbText.Json(new Viewpoint("", name, Intrinsics.FromFieldOfView(1920, 1080, 60), Pose.LookAt(new Vec3d(0, 1.2, 12), Vec3d.Zero, Vec3d.UnitY))));
        var nodes = Viewpoints(desk).Nodes;
        Assert.True(nodes.Count >= 2);
        foreach (var node in nodes)
        {
            var entry = Assert.Single(node.Actions, a => a.Label == "Picture from here");
            Assert.Equal("STAGE STILL AUDIENCE FROM " + node.Id, entry.Verb);
            desk.Link.ClearSent();
            await entry.Command.ExecuteAsync();
            DeskHarness.Pump();
            Assert.Equal(entry.Verb, Assert.Single(desk.Verbs()));
        }
        // A camera or a scan is not looked through.
        Assert.DoesNotContain(desk.Main.Map.Outliner.Where(g => g != Viewpoints(desk)).SelectMany(g => g.Nodes).SelectMany(n => n.Actions), a => a.Label == "Picture from here");
    }

    // ---- the end of a set ------------------------------------------------------------------------------------------------------------

    /// <summary>stage.stills as a node writes it (the engine's tests hold the file to it).</summary>
    private static System.Text.Json.Nodes.JsonObject Done()
    {
        var dir = new DirectoryInfo(StateFixtures.Folder).Parent!;
        return System.Text.Json.Nodes.JsonNode.Parse(DurableFile.ReadAllText(Path.Combine(dir.FullName, "stills.json")))!["stage"]!["stills"]!.AsObject();
    }

    private static void Show(FakeEngineLink link, System.Text.Json.Nodes.JsonObject stills)
    {
        link.SetSection("stage", new System.Text.Json.Nodes.JsonObject { ["stills"] = stills.DeepClone() }.ToJsonString());
        DeskHarness.Pump();
    }

    private static List<Toast> Said(DeskHarness desk) => [.. desk.Session.Toasts.Where(t => t.Verb == "STAGE STILL")];

    [AvaloniaFact]
    public async Task ASetIsSaidOnceAsItBeginsAndOnceAsItEndsAndOneThatFailedAsRefused()
    {
        await using var desk = new DeskHarness();
        var done = Done();
        var making = Done();
        (making["state"], making["words"], making["files"]) = ("making", "making 3 pictures of the stage", new System.Text.Json.Nodes.JsonArray());
        Show(desk.Link, making);
        Show(desk.Link, making);
        var begun = Assert.Single(Said(desk));
        Assert.Equal((ToastKind.Info, "making 3 pictures of the stage"), (begun.Kind, begun.Text));
        desk.Session.Dismiss(begun);

        Show(desk.Link, done);
        var toast = Assert.Single(Said(desk));
        Assert.Equal((ToastKind.Done, done["words"]!.ToString()), (toast.Kind, toast.Text));
        desk.Session.Dismiss(toast);
        // STATE moves on for other reasons, and the set stays in it.
        for (var i = 0; i < 3; i++)
        {
            await desk.Session.SendAsync(i % 2 == 0 ? "BLACKOUT ON" : "BLACKOUT OFF", Ct);
            DeskHarness.Pump();
        }
        Assert.Empty(Said(desk));

        // The next set may end before the desk has seen it begin, and in the same words as the one before.
        foreach (var id in (string[])["st2", "st3"])
        {
            var failed = Done();
            (failed["id"], failed["state"], failed["words"], failed["files"]) = (id, "failed", "no pictures were made — stopped: the show armed", new System.Text.Json.Nodes.JsonArray());
            Show(desk.Link, failed);
            var refused = Assert.Single(Said(desk));
            Assert.Equal((ToastKind.Refused, "no pictures were made — stopped: the show armed"), (refused.Kind, refused.Text));
            desk.Session.Dismiss(refused);
        }
    }

    [AvaloniaFact]
    public async Task ASetThatEndedBeforeTheConnectionIsNotSaidAndTheNextOneIs()
    {
        await using var desk = new DeskHarness(link => Show(link, Done()));
        Assert.Equal("done", desk.Session.State.Root.GetProperty("stage").GetProperty("stills").GetProperty("state").GetString());
        Assert.Empty(Said(desk));

        // Another node, whose last set carries the same id.
        await using var other = new FakeEngineLink();
        Show(other, Done());
        desk.Main.Attach(other, "Another node");
        DeskHarness.Pump();
        Assert.Empty(Said(desk));
        var next = Done();
        next["id"] = "st2";
        Show(other, next);
        Assert.Single(Said(desk));
    }
}
