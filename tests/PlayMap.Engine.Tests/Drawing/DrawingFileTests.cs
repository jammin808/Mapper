using System.Diagnostics;
using System.Text.Json;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>A drawing's or a survey's file that does not answer: no line waits for it, what is no file is not opened, and nothing that waits
/// keeps the node from closing.</summary>
public sealed class DrawingFileTests
{
    /// <summary>A pipe opens only once something writes to it, and nothing stops a system call that waits.</summary>
    [Fact]
    public async Task AFileThatIsNoneIsNotOpened()
    {
        if (OperatingSystem.IsWindows())
            return;
        await using var rig = new SiteRig();
        await MakePipe(rig.File("p.mvr"));
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(rig.File("p.mvr")));
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(("refused", "p.mvr is empty, or is no file"), (rig.Engine.Drawing!.State, rig.Engine.Drawing.Words));

        // Nor one put in the place of the drawing that was read.
        var path = DrawingReadTests.Venue().Write(rig.File("venue.mvr"));
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(path));
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        File.Delete(path);
        await MakePipe(path);
        await rig.Ok($"DRAWING ACCEPT {rig.Engine.Drawing.Proposal!.Mark} ROWS 1");
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("nothing was taken in: venue.mvr is empty, or is no file", rig.Engine.Drawing.Words);
    }

    internal static async Task MakePipe(string path)
    {
        using var made = Process.Start("mkfifo", [path])!;
        await made.WaitForExitAsync();
        Assert.Equal(0, made.ExitCode);
    }

    /// <summary>Lets go whatever waits for a pipe, each time it opens it, until the work is done. Opened both ways a pipe waits for nobody, so
    /// this ends where nothing had opened it too.</summary>
    internal static async Task LetGo(Task work, string pipe)
    {
        while (!work.IsCompleted)
        {
            File.OpenHandle(pipe, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite).Dispose();
            await Task.WhenAny(work, Task.Delay(20));
        }
    }

    [Fact]
    public async Task ANodeClosesWhateverADrawingWaitsFor()
    {
        var rig = new SiteRig();
        rig.Engine.FileWorkEndsWithin = TimeSpan.FromMilliseconds(200);
        using var held = new DrawingReadTests.Held(rig.Engine, "read");
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(DrawingReadTests.Venue().Write(rig.File("venue.mvr"))));
        await held.Reached;
        // The rig's end is the node's.
        await rig.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(rig.Engine.WhenDrawn.IsCompleted);
        Assert.Contains(rig.Engine.Journal.Recent(10), r => r.Text == "the work on venue.mvr had not ended 0.2 s after the node was told to close: its file does not answer");

        held.Go();
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(("refused", "the node is stopping"), (rig.Engine.Drawing!.State, rig.Engine.Drawing.Words));
    }

    /// <summary>A share whose machine has gone holds whoever asks it whether a file is there, for as long as the system waits.</summary>
    private sealed class DeadShare : IDisposable
    {
        private readonly ManualResetEventSlim _answers = new();
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DeadShare(EngineCore engine) => engine.FileIsThere = path =>
        {
            _asked.TrySetResult();
            _answers.Wait(TimeSpan.FromMinutes(2));
            return File.Exists(path);
        };

        public Task Asked => _asked.Task.WaitAsync(TimeSpan.FromMinutes(1));

        public void Answer() => _answers.Set();

        public void Dispose()
        {
            _answers.Set();
            _answers.Dispose();
        }
    }

    [Theory]
    [InlineData("DRAWING READ", "venue.mvr")]
    [InlineData("SURVEY IMPORT", "hall.ply")]
    public async Task NoLineWaitsForAShareThatDoesNotAnswer(string verb, string file)
    {
        await using var rig = new SiteRig();
        using var share = new DeadShare(rig.Engine);
        var line = rig.Run(verb + " " + WireGrammar.Quote(rig.File(file)));
        try
        {
            await share.Asked;
            Assert.True((await rig.Run("BLACKOUT ON").WaitAsync(TimeSpan.FromSeconds(10))).Ok);
            Assert.True((await line.WaitAsync(TimeSpan.FromSeconds(10))).Ok);
        }
        finally
        {
            share.Answer();
        }
        await Task.WhenAll(rig.Engine.WhenDrawn, rig.Engine.WhenSurveyed).WaitAsync(TimeSpan.FromMinutes(1));
        Assert.EndsWith($"no file {file} on this machine", rig.Engine.Drawing?.Words ?? rig.Engine.SurveyJob!.Words, StringComparison.Ordinal);
        Assert.Contains(rig.Engine.Journal.Recent(10), r => r.Text.EndsWith($"no file {file} on this machine", StringComparison.Ordinal));
    }

    /// <summary>A path typed wrong says so, and the drawing that was being looked at can still be taken from.</summary>
    [Fact]
    public async Task AFileThatIsNotThereLeavesTheProposalThatWasRead()
    {
        await using var rig = new SiteRig();
        await Read(rig, DrawingReadTests.Venue().Write(rig.File("venue.mvr")));
        var before = rig.Engine.Drawing!;
        var mark = before.Proposal!.Mark;
        await rig.Ok($"DRAWING ACCEPT {mark} ROWS 1");
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));

        await Read(rig, rig.File("venu.mvr"));
        var state = Shown(rig);
        Assert.Equal((mark, "venue.mvr", "ready", 1.0), (state.GetProperty("mark").GetString(), state.GetProperty("file").GetString(), state.GetProperty("state").GetString(), state.GetProperty("progress").GetDouble()));
        Assert.StartsWith("venu.mvr was not read: no file venu.mvr on this machine — 1 screen, 2 objects in 1 layer, 1 projector; 1 here already", state.GetProperty("words").GetString(), StringComparison.Ordinal);
        Assert.Contains(rig.Engine.Journal.Recent(10), r => r is { Kind: "refused", Text: "venu.mvr was not read: no file venu.mvr on this machine" });
        Assert.Equal(mark, SiteRig.Json(await rig.Ok("DRAWING LIST")).GetProperty("mark").GetString());
        await rig.Ok($"DRAWING ACCEPT {mark} ROWS 2");
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.StartsWith("1 surface added", rig.Engine.Drawing!.Words, StringComparison.Ordinal);

        // A file that is there takes its place, a drawing or not.
        await File.WriteAllTextAsync(rig.File("notes.mvr"), "this is not a zip");
        using (var held = new DrawingReadTests.Held(rig.Engine, "read"))
        {
            await File.WriteAllBytesAsync(rig.File("empty.mvr"), []);
            await Read(rig, rig.File("empty.mvr"));
            Assert.Equal(("ready", "empty.mvr was not read: empty.mvr is empty, or is no file"), (rig.Engine.Drawing!.State, rig.Engine.Drawing.Words));
            await rig.Ok("DRAWING READ " + WireGrammar.Quote(rig.File("notes.mvr")));
            await held.Reached;
            Assert.Equal(("notes.mvr", "reading", JsonValueKind.Null), (Shown(rig).GetProperty("file").GetString(), Shown(rig).GetProperty("state").GetString(), Shown(rig).GetProperty("mark").ValueKind));
            Assert.StartsWith("notes.mvr is being read", await rig.Refused("DRAWING LIST"), StringComparison.Ordinal);
            held.Go();
            await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        }
        Assert.Equal(("refused", null), (rig.Engine.Drawing!.State, rig.Engine.Drawing.Proposal));
        // With nothing held a file that is not there is refused as it is.
        await Read(rig, rig.File("venu.mvr"));
        Assert.Equal(("venu.mvr", "refused", "no file venu.mvr on this machine"), (rig.Engine.Drawing!.File, rig.Engine.Drawing.State, rig.Engine.Drawing.Words));
    }

    /// <summary>While the file is looked for, which can take minutes, the proposal can be listed and not taken from, and a person can stop it.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("DRAWING DISCARD")]
    [InlineData("SHOW ARM")]
    [InlineData("PROJECT NEW Another show")]
    public async Task TheProposalStaysWhileAFileIsLookedFor(string meanwhile)
    {
        await using var rig = new SiteRig();
        await Read(rig, DrawingReadTests.Venue().Write(rig.File("venue.mvr")));
        var before = rig.Engine.Drawing!;
        var mark = before.Proposal!.Mark;
        // One is there after all once the share answers: a read that was stopped does not begin on it.
        if (meanwhile == "SHOW ARM")
            DrawingReadTests.Venue().Write(rig.File("hall.mvr"));
        using var share = new DeadShare(rig.Engine);
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(rig.File("hall.mvr"))).WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            await share.Asked;
            var state = Shown(rig);
            Assert.Equal((mark, "venue.mvr", "reading", "looking for hall.mvr — 1 screen, 2 objects in 1 layer, 1 projector"),
                (state.GetProperty("mark").GetString(), state.GetProperty("file").GetString(), state.GetProperty("state").GetString(), state.GetProperty("words").GetString()));
            Assert.Equal(mark, SiteRig.Json(await rig.Ok("DRAWING LIST")).GetProperty("mark").GetString());
            Assert.StartsWith("hall.mvr is being read (0", await rig.Refused($"DRAWING ACCEPT {mark} ALL"), StringComparison.Ordinal);
            Assert.StartsWith("hall.mvr is being read (0", await rig.Refused("DRAWING READ /stage/other.mvr"), StringComparison.Ordinal);
            if (meanwhile.Length > 0)
                await rig.Ok(meanwhile);
        }
        finally
        {
            share.Answer();
        }
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        if (meanwhile.StartsWith("PROJECT", StringComparison.Ordinal))
        {
            Assert.False(rig.State().GetProperty("stage").TryGetProperty("drawing", out _));
            return;
        }
        Assert.Same(before.Proposal, rig.Engine.Drawing!.Proposal);
        Assert.Equal(("venue.mvr", "ready", meanwhile switch
        {
            "" => "hall.mvr was not read: no file hall.mvr on this machine",
            "SHOW ARM" => "hall.mvr was not read: stopped: the show armed",
            _ => "",
        }), (rig.Engine.Drawing.File, rig.Engine.Drawing.State, rig.Engine.Drawing.Words));
        await rig.Ok("DRAWING DISCARD");
        Assert.Null(rig.Engine.Drawing);
    }

    /// <summary>A read that was stopped, and waits in the system still, says so to whoever looks or asks; the proposal is dropped once it has ended.</summary>
    [Fact]
    public async Task AStoppedReadThatHasNotEndedSaysSo()
    {
        await using var rig = new SiteRig();
        await Read(rig, DrawingReadTests.Venue().Write(rig.File("venue.mvr")));
        var mark = rig.Engine.Drawing!.Proposal!.Mark;
        using (var share = new DeadShare(rig.Engine))
        {
            await rig.Ok("DRAWING READ " + WireGrammar.Quote(rig.File("hall.mvr"))).WaitAsync(TimeSpan.FromSeconds(10));
            await share.Asked;
            var revision = rig.Engine.State().Revision;
            Assert.Equal((true, "stopping the read of hall.mvr"), await rig.Run("DRAWING DISCARD") is var stopped ? (stopped.Ok, stopped.Effect) : default);
            Assert.NotEqual(revision, rig.Engine.State().Revision);
            Assert.Equal((mark, "reading", "stopping the read of hall.mvr — 1 screen, 2 objects in 1 layer, 1 projector"),
                (Shown(rig).GetProperty("mark").GetString(), Shown(rig).GetProperty("state").GetString(), Shown(rig).GetProperty("words").GetString()));
            const string Waits = "the read of hall.mvr was stopped and has not ended yet — STATE.stage.drawing says when it has";
            Assert.Equal(Waits, await rig.Refused($"DRAWING ACCEPT {mark} ALL"));
            Assert.Equal(Waits, await rig.Refused("DRAWING READ /stage/other.mvr"));
            Assert.Equal(Waits + "; DRAWING DISCARD then drops venue.mvr", await rig.Refused("DRAWING DISCARD"));
            share.Answer();
            await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
        }
        Assert.Equal(("venue.mvr", "ready", ""), (rig.Engine.Drawing!.File, rig.Engine.Drawing.State, rig.Engine.Drawing.Words));
        await rig.Ok("DRAWING DISCARD");
        Assert.Null(rig.Engine.Drawing);
    }

    /// <summary>However near a DISCARD comes to the moment the new file takes the proposal's place, one of the two is left.</summary>
    [Fact]
    public async Task ADiscardAsTheFileOpensLeavesTheProposalThatWasRead()
    {
        await using var rig = new SiteRig();
        await Read(rig, DrawingReadTests.Venue().Write(rig.File("venue.mvr")));
        var before = rig.Engine.Drawing!.Proposal;
        using (var held = new DrawingReadTests.Held(rig.Engine, "open"))
        {
            await rig.Ok("DRAWING READ " + WireGrammar.Quote(DrawingReadTests.Venue().Write(rig.File("hall.mvr"))));
            await held.Reached;
            await rig.Ok("DRAWING DISCARD");
            held.Go();
            await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
            Assert.Equal("open", held.Steps[^1]);
        }
        Assert.Same(before, rig.Engine.Drawing!.Proposal);
        Assert.Equal(("venue.mvr", "ready", ""), (rig.Engine.Drawing.File, rig.Engine.Drawing.State, rig.Engine.Drawing.Words));
    }

    private static async Task Read(SiteRig rig, string path)
    {
        await rig.Ok("DRAWING READ " + WireGrammar.Quote(path));
        await rig.Engine.WhenDrawn.WaitAsync(TimeSpan.FromMinutes(1));
    }

    private static JsonElement Shown(SiteRig rig) => rig.State().GetProperty("stage").GetProperty("drawing");

    [Fact]
    public async Task ANodeClosesWhateverASurveyWaitsFor()
    {
        var rig = new SiteRig();
        rig.Engine.FileWorkEndsWithin = TimeSpan.FromMilliseconds(200);
        using var share = new DeadShare(rig.Engine);
        await rig.Ok("SURVEY IMPORT " + WireGrammar.Quote(rig.File("hall.ply"))).WaitAsync(TimeSpan.FromSeconds(10));
        await share.Asked;
        await rig.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(rig.Engine.WhenSurveyed.IsCompleted);
        Assert.Contains(rig.Engine.Journal.Recent(10), r => r.Text.StartsWith("the work on hall.ply had not ended 0.2 s after the node was told to close: ", StringComparison.Ordinal));

        share.Answer();
        await rig.Engine.WhenSurveyed.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Equal("failed", rig.Engine.SurveyJob!.State);
    }

    [Fact]
    public async Task ASurveyThatIsNoFileIsNotOpened()
    {
        if (OperatingSystem.IsWindows())
            return;
        await using var rig = new SiteRig();
        await MakePipe(rig.File("p.gltf"));
        await rig.Ok("SURVEY IMPORT " + WireGrammar.Quote(rig.File("p.gltf")));
        try
        {
            await rig.Engine.WhenSurveyed.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            // So that the rig can close.
            await LetGo(rig.Engine.WhenSurveyed, rig.File("p.gltf"));
        }
        Assert.Equal(("failed", "p was not imported: p.gltf is empty, or is no file"), (rig.Engine.SurveyJob!.State, rig.Engine.SurveyJob.Words));
    }
}
