using System.Diagnostics;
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

        public DeadShare(EngineCore engine) => engine.FileIsThere = _ =>
        {
            _asked.TrySetResult();
            _answers.Wait(TimeSpan.FromMinutes(2));
            return false;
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
