using System.Diagnostics;
using PlayMap.Core.Wire;
using PlayMap.Engine.Tests.Facade;

namespace PlayMap.Engine.Tests.Drawing;

/// <summary>A drawing's file that does not answer: what is no file is not opened, and nothing that waits keeps the node from closing.</summary>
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

    [Fact]
    public async Task ANodeClosesWhateverADrawingWaitsFor()
    {
        var rig = new SiteRig();
        rig.Engine.DrawingEndsWithin = TimeSpan.FromMilliseconds(200);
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
}
