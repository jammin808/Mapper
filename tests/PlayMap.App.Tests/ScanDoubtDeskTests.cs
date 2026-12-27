using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PlayMap.App.State;
using PlayMap.App.ViewModels;
using PlayMap.Core.Calibration;
using PlayMap.Core.Model;

namespace PlayMap.App.Tests;

/// <summary>What a scan could not be sure of is on the desk before anybody presses Apply, and a camera whose zoom nobody measured says so
/// where it is looked at.</summary>
public class ScanDoubtDeskTests
{
    private const string Doubt = "Left — the wall is flat, or nearly: the picture fits it, but zoom and distance are not known. Give the stage's model, or scan something that stands out from the wall";

    private static StateSnapshot Finished(string words) => StateSnapshot.Empty with
    {
        Scan = new ScanState("sc_1", "done", "done", 30, 30, 1, 0.9, "good — 90 % of the lit picture decoded", "sc_1 ready — SCAN APPLY sc_1 puts it on the stage. 1 of 1 projector solved" + words, [], []),
    };

    [AvaloniaFact]
    public async Task TheWizardSaysTheDoubtOnTheScansStepAndAboveApply()
    {
        await using var desk = new DeskHarness();
        var window = MainWindowTests.Open(desk);
        desk.Main.Workspace = Workspace.Scan;
        DeskHarness.Pump();
        var scan = desk.Main.Scan;
        var next = MainWindowTests.Find<Button>(window, "NextButton");
        DeskHarness.Click(window, next);
        DeskHarness.Click(window, next);
        Assert.Equal(3, scan.Current);

        scan.OnState(Finished("; in doubt: " + Doubt));
        DeskHarness.Pump();
        Assert.Equal("Done, in doubt.", scan.ProgressText);
        Assert.Contains("It is in doubt: " + Doubt, MainWindowTests.Find<TextBlock>(window, "Sentence").Text, StringComparison.Ordinal);
        Screens.Save(window, "scan-3-in-doubt");

        DeskHarness.Click(window, next);
        DeskHarness.Click(window, next);
        Assert.Equal(5, scan.Current);
        var sentence = MainWindowTests.Find<TextBlock>(window, "Sentence");
        Assert.Contains("It is in doubt: " + Doubt, sentence.Text, StringComparison.Ordinal);
        // A person reads the whole of it: it wraps inside the window and never runs off it.
        Assert.True(sentence.Bounds.Width <= window.Bounds.Width && sentence.Bounds.Height > sentence.FontSize * 2, sentence.Bounds.ToString());
        Assert.True(MainWindowTests.Find<Button>(window, "ApplyButton").IsEffectivelyEnabled);
        Assert.DoesNotContain(desk.Verbs(), v => v.StartsWith("SCAN APPLY", StringComparison.Ordinal));
        Screens.Save(window, "scan-5-in-doubt");

        // The surfaces suggested, the scan's message is about them and its own words are the quality's.
        scan.OnState(Finished("") with
        {
            Scan = Finished("").Scan! with
            {
                Message = "3 surface suggestion(s) wait for a person — APPROVE or REJECT each",
                QualityWords = "1 of 1 projector solved; taken as given: the camera's zoom and lens — a mistake there may not show; in doubt: " + Doubt,
            },
        });
        DeskHarness.Pump();
        Assert.Equal("Done, in doubt.", scan.ProgressText);
        Assert.Contains("It is in doubt: " + Doubt + ". It has taken as given: the camera's zoom and lens — a mistake there may not show.", sentence.Text, StringComparison.Ordinal);

        scan.OnState(Finished(""));
        DeskHarness.Pump();
        Assert.Equal("Done.", scan.ProgressText);
        Assert.DoesNotContain("doubt", sentence.Text, StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false, false, "optics estimated")]
    [InlineData(true, false, "calibrated")]
    [InlineData(true, true, "calibrated, zoom guessed")]
    public async Task ACameraSaysWhetherItsZoomWasMeasured(bool calibrated, bool guessed, string words)
    {
        await using var desk = new DeskHarness();
        var project = desk.Link.CurrentProject.WithStage(s => s with
        {
            Cameras = s.Cameras.Update("cm_webcam", c => c with { Calibrated = calibrated, OpticsGuessed = guessed }),
        });
        var camera = new StageItemInspector(desk.Session, "cm_webcam", "camera");
        Assert.True(camera.Refresh(project, desk.Session.State));
        Assert.EndsWith("° wide · " + words, camera.Facts, StringComparison.Ordinal);
        // The way out of a guess is beside it, on the inspector and its right-click menu.
        var measured = camera.Actions.Single(a => a.Id == "measured");
        Assert.Equal(guessed, measured.IsEnabled);
        if (!guessed)
            return;
        measured.Command.Execute(null);
        DeskHarness.Pump();
        await measured.Command.Last;
        Assert.Contains("SET cm_webcam opticsGuessed false", desk.Verbs());
    }
}
