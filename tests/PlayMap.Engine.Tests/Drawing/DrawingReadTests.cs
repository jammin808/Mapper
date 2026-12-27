using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;
using Xunit.Abstractions;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>DRAWING READ, LIST and DISCARD on a node: accepted at once, read off the lane, a proposal that changes nothing in the project
/// and is dropped by a restart, another project or a person; never read into an armed show.</summary>
[Collection(SurveyPerfCollection.Name)]
public sealed class DrawingReadTests(ITestOutputHelper log)
{
    private static readonly SessionInfo Stranger = new("s9", "http", "10.0.0.9", false, "A stranger", false);

    internal static DrawingFile Venue() => new DrawingFile()
        .Layer("Set")
        .Box(1, "Back wall", (10000, 200, 5000), (-5000, 3000, 0))
        .Box(2, "Riser", (3000, 2000, 400), (-1500, 0, 0))
        .Box(3, "LED", (4000, 100, 2000), (-2000, 1000, 1000), screen: true)
        .Projector(4, "PJ 1", (0, -12400, 7200));

    private static async Task<JsonElement> Read(SiteRig rig, string path)
    {
        var accepted = SiteRig.Json(await rig.Ok("DRAWING READ " + WireGrammar.Quote(path)));
        Assert.Equal("accepted", accepted.GetProperty("stage").GetString());
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(2));
        return rig.State().GetProperty("stage").GetProperty("drawing");
    }

    private static string? Words(JsonElement drawing) => drawing.GetProperty("words").GetString();

    [Fact]
    public async Task ADrawingIsReadIntoAProposalAndTheProjectIsAsItWas()
    {
        await using var rig = new SiteRig();
        var path = Venue().Write(rig.File("The venue.mvr"));
        var before = rig.Engine.Store.Current;
        Assert.False(rig.State().GetProperty("stage").TryGetProperty("drawing", out _));

        var drawing = await Read(rig, path);

        var mark = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(path)))[..8];
        Assert.Equal((mark, "The venue.mvr", "ready", 1.0), (drawing.GetProperty("mark").GetString(), drawing.GetProperty("file").GetString(), drawing.GetProperty("state").GetString(), drawing.GetProperty("progress").GetDouble()));
        Assert.Equal("1 screen, 2 objects in 1 layer, 1 projector", Words(drawing));
        Assert.Equal(["LED screen new", "PJ 1 projector place"], drawing.GetProperty("rows").EnumerateArray().Select(r => $"{r.GetProperty("name")} {r.GetProperty("what")} {r.GetProperty("state")}"));
        Assert.Equal(2, drawing.GetProperty("more").GetInt32());
        Assert.Same(before, rig.Engine.Store.Current);
        Assert.Equal([path], Directory.EnumerateFileSystemEntries(rig.Folder));

        // The rows, by LIST: numbered, screens first, then the largest.
        var list = SiteRig.Json(await rig.Ok("DRAWING LIST", Stranger));
        Assert.Equal(["1 LED", "2 Back wall", "3 Riser", "4 PJ 1"], list.GetProperty("rows").EnumerateArray().Select(r => $"{r.GetProperty("row")} {r.GetProperty("name")}"));
        Assert.Equal([10, 5, 0.2], list.GetProperty("rows")[1].GetProperty("size").EnumerateArray().Select(v => v.GetDouble()));

        // The folder is in no STATE, and in no row but the one that shows the line as it was sent.
        Assert.DoesNotContain(Path.GetFileName(rig.Folder), rig.Engine.State().Json, StringComparison.Ordinal);
        var rows = rig.Engine.Journal.Recent(50).Where(r => r.Text.Contains("venue.mvr", StringComparison.Ordinal)).ToList();
        Assert.Equal(["reading The venue.mvr", $"read The venue.mvr ({mark}): 1 screen, 2 objects in 1 layer, 1 projector"], rows.Select(r => r.Text));
        Assert.Equal("DRAWING READ", rows[1].Line);
    }

    [Fact]
    public async Task RowsComeAHundredAtATimeAndByLayer()
    {
        await using var rig = new SiteRig();
        var file = new DrawingFile().Layer("Many");
        for (var i = 0; i < 230; i++)
            file.Box(100 + i, $"P{i}", (1000 + i, 500, 500), (i * 2000, 0, 0));
        file.Layer("Few").Box(1, "One", (100, 100, 100), (0, 0, 0));
        var drawing = await Read(rig, file.Write(rig.File("many.mvr")));
        // No screen, no projector and nothing that differs: STATE has the layers, and counts the rows it leaves to LIST.
        Assert.Equal((0, 231, 2), (drawing.GetProperty("rows").GetArrayLength(), drawing.GetProperty("more").GetInt32(), drawing.GetProperty("layers").GetArrayLength()));

        var seen = new List<string>();
        int? from = 1;
        while (from is { } f)
        {
            var page = SiteRig.Json(await rig.Ok(string.Create(CultureInfo.InvariantCulture, $"DRAWING LIST LAYER 1 FROM {f}")));
            var rows = page.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("name").GetString()!).ToList();
            Assert.InRange(rows.Count, 1, 100);
            seen.AddRange(rows);
            from = page.TryGetProperty("next", out var next) ? next.GetInt32() : null;
        }
        Assert.Equal(Enumerable.Range(0, 230).Reverse().Select(i => $"P{i}"), seen);
        Assert.Equal("One", Assert.Single(SiteRig.Json(await rig.Ok("DRAWING LIST LAYER 2")).GetProperty("rows").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal("there is no layer 3 — many.mvr has 2", await rig.Refused("DRAWING LIST LAYER 3"));
        Assert.Equal("there is no row 232 — many.mvr has 231", await rig.Refused("DRAWING LIST FROM 232"));
        foreach (var wrong in new[] { "DRAWING LIST LAYER", "DRAWING LIST FROM 0", "DRAWING LIST ROWS 1", "DRAWING LIST FROM 1 LAYER 1" })
            Assert.Equal("DRAWING LIST [LAYER <n>] [FROM <row>]", await rig.Refused(wrong));
    }

    /// <summary>Every surface that is gone and every layer is on some page, and each page names the next.</summary>
    [Fact]
    public async Task WhatIsGoneAndTheLayersComeAHundredAtATimeToo()
    {
        await using var rig = new SiteRig();
        DrawingFile Of(int boxes, int layers)
        {
            var file = new DrawingFile().Layer("Set");
            for (var i = 1; i <= boxes; i++)
                file.Box(i, $"P{i}", (1000 + i, 500, 500), (i * 2000, 0, 0));
            for (var i = 2; i <= layers; i++)
                file.Layer($"L{i}");
            return file;
        }
        async Task<(List<int> Rows, List<string> Gone, List<int> Layers)> Pages(string filter = "")
        {
            var (rows, gone, layers) = (new List<int>(), new List<string>(), new List<int>());
            int? from = 1;
            while (from is { } f)
            {
                var page = SiteRig.Json(await rig.Ok(string.Create(CultureInfo.InvariantCulture, $"DRAWING LIST{filter} FROM {f}")));
                JsonElement[] Of(string key) => page.TryGetProperty(key, out var list) ? [.. list.EnumerateArray()] : [];
                Assert.InRange(Of("rows").Length + Of("gone").Length, 0, 100);
                Assert.InRange(Of("layers").Length, 0, 100);
                rows.AddRange(Of("rows").Select(r => r.GetProperty("row").GetInt32()));
                gone.AddRange(Of("gone").Select(g => g.GetProperty("id").GetString()!));
                layers.AddRange(Of("layers").Select(l => l.GetProperty("number").GetInt32()));
                from = page.TryGetProperty("next", out var next) ? next.GetInt32() : null;
            }
            return (rows, gone, layers);
        }
        await Read(rig, Of(270, 1).Write(rig.File("many.mvr")));
        for (var first = 1; first <= 270; first += 135)
        {
            await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing!.Proposal!.Mark} ROWS {string.Join(' ', Enumerable.Range(first, 135))}");
            await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        }
        await Read(rig, Of(20, 130).Write(rig.File("many.mvr")));
        var (rows, gone, layers) = await Pages();
        Assert.Equal(Enumerable.Range(1, 20), rows);
        Assert.Equal((250, 250), (gone.Count, gone.Distinct().Count()));
        Assert.Equal(Enumerable.Range(1, 130), layers);
        Assert.Equal((20, 250), (await Pages(" LAYER 1") is var one ? (one.Rows.Count, one.Gone.Count) : default));
        Assert.Equal("there is no row 271 — many.mvr has 20, and 250 on the stage are not in it", await rig.Refused("DRAWING LIST FROM 271"));

        // More layers than rows.
        await Read(rig, Of(2, 230).Write(rig.File("layers.mvr")));
        Assert.Equal(Enumerable.Range(1, 230), (await Pages()).Layers);
    }

    [Fact]
    public async Task WhatCannotBeReadIsRefusedWithItsReasonAndNothingIsHeld()
    {
        await using var rig = new SiteRig();
        var venue = Venue().Write(rig.File("venue.mvr"));
        Assert.Equal("DRAWING READ <path>", await rig.Refused("DRAWING READ"));
        Assert.Equal("no drawing reader for '.dwg' — a stage drawing is an MVR file; a model on its own is SURVEY IMPORT's", await rig.Refused("DRAWING READ /stage/venue.dwg"));
        Assert.Equal("no drawing is read — DRAWING READ <path>", await rig.Refused("DRAWING LIST"));
        Assert.Equal("no drawing is read — DRAWING READ <path>", await rig.Refused("DRAWING DISCARD"));
        await rig.Ok("LOCK AREA mapping");
        Assert.Contains("mapping", await rig.Refused("DRAWING READ " + WireGrammar.Quote(venue)), StringComparison.Ordinal);
        await rig.Ok("UNLOCK AREA mapping");
        rig.Engine.DraftForTests = _ => rig.Engine.Store;
        Assert.StartsWith("a drawing is heavy work and is not staged in a blind draft", await rig.Refused("DRAWING READ " + WireGrammar.Quote(venue)), StringComparison.Ordinal);
        rig.Engine.DraftForTests = null;
        Assert.False(rig.State().GetProperty("stage").TryGetProperty("drawing", out _));

        // A file that is no drawing is found out by the worker, and its reason stays until it is discarded.
        await File.WriteAllTextAsync(rig.File("not one.mvr"), "this is not a zip");
        var drawing = await Read(rig, rig.File("not one.mvr"));
        Assert.Equal(("refused", "not one.mvr is not an MVR file: it is no zip archive, or a damaged one"), (drawing.GetProperty("state").GetString(), Words(drawing)));
        Assert.Equal(JsonValueKind.Null, drawing.GetProperty("mark").ValueKind);
        Assert.StartsWith("not one.mvr was not read: not one.mvr is not an MVR file", await rig.Refused("DRAWING LIST"), StringComparison.Ordinal);
        await rig.Ok("DRAWING DISCARD");
        Assert.False(rig.State().GetProperty("stage").TryGetProperty("drawing", out _));
        var missing = await Read(rig, rig.File("nowhere.mvr"));
        Assert.Equal(("refused", "no file nowhere.mvr on this machine"), (missing.GetProperty("state").GetString(), Words(missing)));

        await rig.Ok("SHOW ARM");
        Assert.Contains("armed", await rig.Refused("DRAWING READ " + WireGrammar.Quote(venue)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProjectWithNoFolderIsSavedFirst()
    {
        await using var rig = new SiteRig(services: s => s with { ProjectFolder = null });
        Assert.StartsWith("the project has no folder yet — PROJECT SAVE it first", await rig.Refused("DRAWING READ " + WireGrammar.Quote(Venue().Write(rig.File("venue.mvr")))), StringComparison.Ordinal);
    }

    /// <summary>Holds the worker at one step; the steps it reached are kept.</summary>
    internal sealed class Held : IDisposable
    {
        private readonly ManualResetEventSlim _go = new();
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Steps { get; } = [];

        public Held(EngineCore engine, string step) => engine.DrawingStepForTests = s =>
        {
            Steps.Add(s);
            if (s != step)
                return;
            _reached.TrySetResult();
            _go.Wait(TimeSpan.FromMinutes(1));
        };

        public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromMinutes(1));

        public void Go() => _go.Set();

        public void Dispose()
        {
            _go.Set();
            _go.Dispose();
        }
    }

    [Theory]
    [InlineData("read")]
    [InlineData("shape 1")]
    public async Task AShowThatArmsStopsTheReadWhereItIs(string step)
    {
        await using var rig = new SiteRig();
        using var held = new Held(rig.Engine, step);
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(Venue().Write(rig.File("venue.mvr"))));
        await held.Reached;
        Assert.Equal("reading", rig.State().GetProperty("stage").GetProperty("drawing").GetProperty("state").GetString());
        Assert.StartsWith("venue.mvr is being read (", await rig.Refused("DRAWING READ " + WireGrammar.Quote(rig.File("venue.mvr"))), StringComparison.Ordinal);
        await rig.Ok("SHOW ARM");
        held.Go();
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));

        // The next look at the node is after the next shape: it ended inside one.
        Assert.Equal(step, held.Steps[^1]);
        var drawing = rig.State().GetProperty("stage").GetProperty("drawing");
        Assert.Equal(("refused", "stopped: the show armed"), (drawing.GetProperty("state").GetString(), Words(drawing)));
        Assert.Equal("venue.mvr was not read: stopped: the show armed", rig.Engine.Journal.Recent(20).Last(r => r.Kind == "refused").Text);
    }

    [Fact]
    public async Task DiscardStopsAReadOrDropsAProposalAndIsNoStrangers()
    {
        await using var rig = new SiteRig();
        var path = Venue().Write(rig.File("venue.mvr"));
        using (var held = new Held(rig.Engine, "shape 1"))
        {
            await rig.Ok("DRAWING READ " + WireGrammar.Quote(path));
            await held.Reached;
            Assert.False((await rig.Run("DRAWING DISCARD", Stranger)).Ok);
            await rig.Ok("DRAWING DISCARD");
            held.Go();
            await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        }
        Assert.Null(rig.Engine.Drawing);
        Assert.False(rig.State().GetProperty("stage").TryGetProperty("drawing", out _));
        Assert.Contains(rig.Engine.Journal.Recent(20), r => r.Text == "venue.mvr was not read: stopped by Test desk");
        rig.Engine.DrawingStepForTests = null;

        await Read(rig, path);
        Assert.False((await rig.Run("DRAWING DISCARD", Stranger)).Ok);
        Assert.Equal("ready", rig.State().GetProperty("stage").GetProperty("drawing").GetProperty("state").GetString());
        await rig.Ok("SHOW ARM");
        await rig.Ok("DRAWING DISCARD");
        Assert.Null(rig.Engine.Drawing);
    }

    [Fact]
    public async Task AnotherProjectDropsAProposalAndStopsARead()
    {
        await using var rig = new SiteRig();
        var path = Venue().Write(rig.File("venue.mvr"));
        await Read(rig, path);
        await rig.Ok("PROJECT NEW Another show");
        Assert.False(rig.State().GetProperty("stage").TryGetProperty("drawing", out _));
        Assert.Null(rig.Engine.Drawing);

        using var held = new Held(rig.Engine, "shape 1");
        await rig.Ok("PROJECT SAVE " + WireGrammar.Quote(rig.File("another.playmap")));
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(path));
        await held.Reached;
        await rig.Ok("PROJECT NEW A third");
        held.Go();
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Equal("shape 1", held.Steps[^1]);
        Assert.False(rig.State().GetProperty("stage").TryGetProperty("drawing", out _));
        Assert.Contains(rig.Engine.Journal.Recent(20), r => r.Text.StartsWith("venue.mvr was not read: another project was opened", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ADisposedNodeHasEndedItsRead()
    {
        // The rig's end is the node's.
        var rig = new SiteRig();
        using var held = new Held(rig.Engine, "shape 1");
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(Venue().Write(rig.File("venue.mvr"))));
        await held.Reached;
        var gone = rig.DisposeAsync().AsTask();
        // The node's end waits for the read's, so nothing reads or writes beside the project after it.
        Assert.NotSame(gone, await Task.WhenAny(gone, Task.Delay(TimeSpan.FromSeconds(2))));
        Assert.False(rig.Engine.WhenDrawn.IsCompleted);
        held.Go();
        await gone.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.True(rig.Engine.WhenDrawn.IsCompleted);
        Assert.Equal(("refused", "the node is stopping"), (rig.Engine.Drawing!.State, rig.Engine.Drawing.Words));
    }

    [Fact]
    public async Task TheLaneIsHeldForNoMoreThanASurveysSlice()
    {
        await using var rig = new SiteRig();
        var file = new DrawingFile().Layer("Set");
        for (var i = 0; i < 400; i++)
            file.Box(1 + i, $"P{i}", (1000, 500, 500), (i * 2000, 0, 0));
        var path = file.Write(rig.File("large.mvr"));
        // The first pays for the code's compiling.
        await Read(rig, path);
        await Read(rig, path);
        var (heldMs, slices) = rig.Engine.DrawingHeld;
        log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{slices} slice(s), the longest {heldMs:0.00} ms"));
        Assert.Equal(1, slices);
        Assert.InRange(heldMs, 0, SurveyImportTests.LaneSliceBudgetMs);
    }

    [Fact]
    public async Task ADrawingSentToTheWrongDoorIsShownTheRightOne()
    {
        await using var rig = new SiteRig();
        Assert.Equal("venue plan.mvr is a stage drawing, not media — DRAWING READ <path> reads it", await rig.Refused("""MEDIA IMPORT "/stage/venue plan.mvr" """));
        var path = Venue().Write(rig.File("rig.mvr"));
        foreach (var form in new[] { "", " AS CSV", " AS MVR" })
        {
            Assert.Equal("rig.mvr is a stage drawing, not a pixel list — DRAWING READ <path> reads its stage; its fixtures are not taken in yet",
                await rig.Refused($"LED IMPORT {WireGrammar.Quote(path)}{form}"));
        }
        // What is told to everyone names the file and never its folder.
        await rig.Refused("MEDIA IMPORT " + WireGrammar.Quote(path));
        Assert.DoesNotContain(Path.GetFileName(rig.Folder), rig.Engine.Context(), StringComparison.Ordinal);
    }
}
