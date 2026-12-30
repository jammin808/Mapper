using System.Collections.Immutable;
using System.Text.RegularExpressions;
using PlayMap.Core.Export;
using PlayMap.Core.Storage;
using PlayMap.Core.Tests.Model;

namespace PlayMap.Core.Tests.Export;

/// <summary>READ ME FIRST.txt: the paper a person has in the hand when PlayMap cannot play the show.</summary>
public sealed class ExportSheetTests
{
    private static readonly SheetDisplay Main = new("DELL U2415", 0, 0, 1920, 1200, true);

    private static ExportSheet Tour(bool supervised) => new("Tour", "Main", new DateTimeOffset(2026, 12, 30, 14, 2, 31, TimeSpan.FromHours(1)), "3.1.0", ExportFormat.Av1, supervised, Main,
        [
            new SheetScreen("op_left", "Stage left", 1920, 1080, new SheetDisplay("EPSON PJ", 1920, 0, 1920, 1080, false), ""),
            new SheetScreen("op_right", "Stage right", 1920, 1080, new SheetDisplay("EPSON PJ", 3840, 0, 1920, 1080, false), ""),
            new SheetScreen("op_side", "Side screen", 1280, 720, Main, ""),
        ],
        [
            new SheetCue(1, "Opening", 92.4, SheetEnd.Holds,
            [
                new SheetFile("01-Opening-Side-screen.mp4", "op_side", true, ""), new SheetFile("01-Opening-Stage-left.mp4", "op_left", false, "soft at 1:12 (27 dB)"),
                new SheetFile("01-Opening-Stage-right.mp4", "op_right", false, ""),
            ]),
            new SheetCue(2, "Walk-in", 120, SheetEnd.Waits, [new SheetFile("02-Walk-in-Side-screen.mp4", "op_side", true, ""), new SheetFile("02-Walk-in-Stage-left.mp4", "op_left", false, "")]),
            new SheetCue(3, "Bars", 10, SheetEnd.Loops, [new SheetFile("03-Bars-Side-screen.mp4", "op_side", false, "")]),
            new SheetCue(5, "End", 3725, SheetEnd.Black, [new SheetFile("05-End-Side-screen.mp4", "op_side", true, "")]),
        ],
        [
            new SheetNote("Spare", "it is off", true, []), new SheetNote("Stage left", "Camera 1 is live", true, [2, 3]), new SheetNote("Stage right", "Camera 1 is live", true, [2, 3]),
            new SheetNote("Side screen", "all it shows is left out: Camera 2 is live", true, [4]),
            new SheetNote("Stage left", "Smoke starts with an empty trail", false, []),
        ],
        [ExportJudge.OwnLevels]) { Skipped = [new SheetSkipped(4, "Speaker camera")] };

    /// <summary>One whose first cue is a camera, so that the first there is a file of is its second.</summary>
    private static ExportSheet CameraFirst()
    {
        var tour = Tour(false);
        return tour with
        {
            Cues = [.. tour.Cues[1..3]],
            Notes = [new SheetNote("Stage left", "all it shows is left out: Camera 1 is live", true, [1]), new SheetNote("Side screen", "all it shows is left out: Camera 1 is live", true, [1])],
            Skipped = [new SheetSkipped(1, "Host")],
        };
    }

    private static ExportSheet OneCue()
    {
        var tour = Tour(false);
        return tour with { Screens = [tour.Screens[0]], Cues = [tour.Cues[0] with { Files = [tour.Cues[0].Files[1] with { Note = "" }] }], Notes = [], NotInFiles = [], Skipped = [] };
    }

    [Theory]
    [InlineData("installed")]
    [InlineData("portable")]
    [InlineData("camera-first")]
    [InlineData("one-cue")]
    public void TheSheetIsWordForWord(string name)
    {
        var supervised = name == "installed";
        var sheet = (name switch { "camera-first" => CameraFirst(), "one-cue" => OneCue(), _ => Tour(supervised) }).Text();
        // Notepad has shown a line's end only as both characters for most of its life, so every one is both.
        Assert.Equal(sheet.Count(c => c == '\n'), Regex.Count(sheet, "\r\n"));
        var file = Path.Combine(RoundTwoSample.RepoRoot(), "tests", "fixtures", "export", $"sheet-{name}.txt");
        var lines = sheet.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (Environment.GetEnvironmentVariable("PLAYMAP_WRITE_FIXTURES") == "1")
            DurableFile.WriteAllText(file, lines);
        Assert.Equal(DurableFile.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal), lines);
        // The steps are at most a page and a half, the list of files after them as long as the show, and no line one that a small window breaks.
        Assert.InRange(lines[..lines.IndexOf("THE FILES, CUE BY CUE", StringComparison.Ordinal)].Count(c => c == '\n'), 40, 80);
        Assert.DoesNotContain(lines.Split('\n'), l => l.Length > 78);
        Assert.Equal(supervised, sheet.Contains("PlayMap.Supervisor.exe\" stop", StringComparison.Ordinal));
        Assert.Equal(supervised, sheet.Contains("PlayMap.Supervisor.exe\" resume", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryFileIsOnTheSheetAndNoOther()
    {
        var tour = Tour(true);
        var sheet = tour.Text();
        Assert.Equal(tour.Cues.SelectMany(c => c.Files).Select(f => f.Name), Regex.Matches(sheet, @"\S+\.mp4(?=\s)").Select(m => m.Value));
        Assert.Equal(3, Regex.Count(sheet, @"\.mp4  SOUND\r\n"));
        Assert.Contains("Only Side screen has the sound", sheet, StringComparison.Ordinal);
        // What was judged is said as it was judged, once for the outputs it is of.
        Assert.Contains("- Spare: it is off\r\n", sheet, StringComparison.Ordinal);
        Assert.Contains("- Stage left, Stage right, cues 2, 3: Camera 1 is live\r\n", sheet, StringComparison.Ordinal);
        Assert.Contains("- Stage left: Smoke starts with an empty trail\r\n", sheet, StringComparison.Ordinal);
        Assert.Contains("- " + ExportJudge.OwnLevels, sheet, StringComparison.Ordinal);
        Assert.Contains("soft at 1:12 (27 dB)", sheet, StringComparison.Ordinal);
        // The number a person knows a cue by has a line, file or none.
        Assert.Equal(["1  Opening", "2  Walk-in", "3  Bars", "4  Speaker camera  is in no file", "5  End"], Regex.Matches(sheet, @"^CUE (\d  [^(\r]+?)(?=  \(|\r)", RegexOptions.Multiline).Select(m => m.Groups[1].Value));
    }

    /// <summary>A long show makes the list of files long, and never the way to it: the six steps are a page and a half whatever is played.</summary>
    [Fact]
    public void AShowOfAHundredCuesHasTheSameSteps()
    {
        var tour = Tour(true);
        var many = tour with
        {
            Screens = [.. Enumerable.Range(1, 8).Select(i => new SheetScreen($"op_{i}", $"Wall {i}", 3840, 2160, i == 1 ? null : new SheetDisplay("LG", 0, -2160 * i, 3840, 2160, false), i == 1 ? "on no display when these were made" : ""))],
            Cues = [.. Enumerable.Range(1, 100).Select(n => new SheetCue(n, "Cue", 5, SheetEnd.Holds, [.. Enumerable.Range(1, 8).Select(i => new SheetFile($"{n:000}-Cue-Wall-{i}.mp4", $"op_{i}", i == 1, ""))]))],
        };
        var sheet = many.Text();
        Assert.InRange(Regex.Count(sheet[..sheet.IndexOf("THE FILES, CUE BY CUE", StringComparison.Ordinal)], "\r\n"), 40, 90);
        Assert.Equal(800, Regex.Count(sheet, @"-Cue-Wall-\d\.mp4"));
        Assert.Contains("It plays 4 files at once and this show has 8 screens", Regex.Replace(sheet, @"\s+", " "), StringComparison.Ordinal);
        Assert.Contains("A cue after 11 has none: save it with no key.", Regex.Replace(sheet, @"\s+", " "), StringComparison.Ordinal);
        Assert.Contains("One with no key: ON AIR beside its name in PLAN, Looks.", Regex.Replace(sheet, @"\s+", " "), StringComparison.Ordinal);
        Assert.Contains("CUE 11  Cue  (0:05)  F11  holds", sheet, StringComparison.Ordinal);
        Assert.Contains("CUE 12  Cue  (0:05)  holds", sheet, StringComparison.Ordinal);
        Assert.Contains("Wall 1  3840 x 2160, on no display when these were made", sheet, StringComparison.Ordinal);
    }

    /// <summary>A name is a person's: whatever is in it stays on its own line, and makes no line of the sheet's.</summary>
    [Fact]
    public void ANameMakesNoLineOfItsOwn()
    {
        var tour = Tour(false);
        var odd = tour with
        {
            Playlist = "Main\r\n6. GOING BACK",
            Screens = [tour.Screens[0] with { Name = "Wall\n1", Display = new SheetDisplay("TV\r\n7", 0, 0, 1920, 1080, true) }],
            Cues = [tour.Cues[0] with { Name = "A\u2028\tB", Files = [tour.Cues[0].Files[1]] }],
            Notes = [new SheetNote("Wall\n1", "a\nb", true, [])],
        };
        Assert.Equal(Regex.Count((odd with { Playlist = "Main", Screens = [odd.Screens[0] with { Name = "Wall 1", Display = new SheetDisplay("TV 7", 0, 0, 1920, 1080, true) }], Notes = [new SheetNote("Wall 1", "a b", true, [])] }).Text(), "\n"),
            Regex.Count(odd.Text(), "\n"));
        Assert.Contains("\r\n6. GOING BACK TO PLAYMAP\r\n", odd.Text(), StringComparison.Ordinal);
        Assert.Single(Regex.Matches(odd.Text(), @"^6\. ", RegexOptions.Multiline));
        Assert.DoesNotContain('\u2028', odd.Text());
    }

    [Theory]
    [InlineData(0, 0, "over the main display")]
    [InlineData(1920, 100, "right of the main display (at 1920, 100)")]
    [InlineData(-1920, 0, "left of the main display (at -1920, 0)")]
    [InlineData(0, 1200, "below the main display (at 0, 1200)")]
    [InlineData(0, -1080, "above the main display (at 0, -1080)")]
    public void AScreenIsSaidWhereItIs(int x, int y, string words)
    {
        var tour = Tour(false);
        var sheet = tour with { Screens = [tour.Screens[2], tour.Screens[0] with { Display = new SheetDisplay("TV", x, y, 1920, 1080, false) }] };
        Assert.Contains("1920 x 1080, TV, " + words, Regex.Replace(sheet.Text(), @"\s+", " "), StringComparison.Ordinal);
    }

    [Fact]
    public void AShowWithNoSoundAndOneScreenSaysOnlyWhatIsSo()
    {
        var sheet = OneCue().Text();
        Assert.Contains("- No file has sound.", sheet, StringComparison.Ordinal);
        foreach (var words in new[] { "will double", "The fades", "Left out", "In no file", "weaker", "black as in c.", "no key", "SOUND\r", "F2", "Do d again", "next cue" })
            Assert.DoesNotContain(words, sheet, StringComparison.Ordinal);
    }

    /// <summary>Followed as written, the audience sees black until somebody presses a cue's key: what was saved last is a cue, and the outputs come on after the
    /// black look.</summary>
    [Fact]
    public void TheScreensAreBlackBeforeTheFirstCue()
    {
        foreach (var (sheet, first) in new[] { (Tour(true), "F1 plays cue 1, F2 plays cue 2."), (CameraFirst(), "F2 plays cue 2, F3 plays cue 3."), (OneCue(), "F1 plays cue 1.") })
        {
            var said = Regex.Replace(sheet.Text(), @"\s+", " ");
            var steps = new[] { "c. First a black look.", "choose F12, press Save look.", "d. Then cue", "e. Press F12, then OUTPUTS ON: the screens are black. " + first + " To play a cue from its start, press F12, then its key." }
                .Select(words => said.IndexOf(words, StringComparison.Ordinal)).ToList();
            Assert.DoesNotContain(-1, steps);
            Assert.Equal(steps.Order(), steps);
        }
    }

    /// <summary>A cue with no file has its name, why, and what to do when it comes.</summary>
    [Fact]
    public void ACueInNoFileSaysWhatToDo()
    {
        Assert.Contains("CUE 4  Speaker camera  is in no file\r\n   Why: all it shows is left out: Camera 2 is live. Stay on the cue before it,\r\n   or show it another way.\r\nCUE 5", Tour(true).Text(), StringComparison.Ordinal);
        Assert.Contains("CUE 1  Host  is in no file\r\n   Why: all it shows is left out: Camera 1 is live. Keep the screens black, or\r\n   show it another way.\r\nCUE 2  Walk-in  (2:00)  F2  LOOP", CameraFirst().Text(), StringComparison.Ordinal);
    }
}
