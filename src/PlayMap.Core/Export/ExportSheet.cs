using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace PlayMap.Core.Export;

/// <summary>A display as the machine names it, and where it is among the others.</summary>
public sealed record SheetDisplay(string Name, int X, int Y, int Width, int Height, bool Main);

/// <summary>An output with a file, and the display that its picture was on.</summary>
/// <param name="Display">Null where it had none, and <paramref name="Without"/> says so.</param>
public sealed record SheetScreen(string Output, string Name, int Width, int Height, SheetDisplay? Display, string Without);

/// <param name="Note">What is weaker in it than it should be; "" for nothing.</param>
public sealed record SheetFile(string Name, string Output, bool Sound, string Note);

/// <summary>What one GO plays: a file for each screen.</summary>
public sealed record SheetCue(int Number, string Name, double Seconds, SheetEnd End, ImmutableArray<SheetFile> Files);

public enum SheetEnd
{
    Holds,
    Black,
    Loops,
    /// <summary>It waits for a person and something on it moves: a loop jumps where it begins again.</summary>
    Waits,
}

/// <summary>What the files have not, or have otherwise, in the words of what judged them.</summary>
/// <param name="Cues">The cues it is of; none when it is of all.</param>
public sealed record SheetNote(string Screen, string Words, bool Out, ImmutableArray<int> Cues);

/// <summary>READ ME FIRST.txt: the paper beside a playlist's backup files, for the person who has to play them when PlayMap cannot. Six steps, and
/// after them every file by its cue, so that a long show makes only the list long. It says nothing of the machine but its displays' names.</summary>
/// <param name="Made">By the clock of the machine that made them.</param>
/// <param name="Supervised">A service keeps PlayMap running here, and starts it again when it is only closed.</param>
/// <param name="Main">The machine's main display, which the others are found by.</param>
public sealed record ExportSheet(string Show, string Playlist, DateTimeOffset Made, string PlayMap, ExportFormat Format, bool Supervised,
    SheetDisplay? Main, ImmutableArray<SheetScreen> Screens, ImmutableArray<SheetCue> Cues, ImmutableArray<SheetNote> Notes, ImmutableArray<string> NotInFiles)
{
    public const string FileName = "READ ME FIRST.txt";

    /// <summary>How many files Patterns plays at once.</summary>
    private const int PatternsPlays = 4;

    /// <summary>The keys that Patterns puts looks on, F1 to F12.</summary>
    private const int PatternsKeys = 12;

    /// <summary>The longest line of the sheet's own: a window of half a screen shows it whole.</summary>
    private const int Wide = 78;

    private const string Supervisor = "\"%ProgramFiles%\\PlayMap\\Supervisor\\PlayMap.Supervisor.exe\"";

    /// <summary>The sheet's text, its lines ended as Notepad has always read them.</summary>
    public string Text()
    {
        var t = new Page();
        var files = Cues.Sum(c => c.Files.Length);
        t.Line($"READ ME FIRST: the backup files of {Playlist}, {Show}");
        t.Line(string.Create(CultureInfo.InvariantCulture,
            $"Made {Made:yyyy-MM-dd HH:mm} by PlayMap {PlayMap}: {Of(Cues.Length, "cue")}, {Of(Screens.Length, "screen")}, {Of(files, "file")}, {Format.Name} ({Format.Ending})"));
        t.Gap();
        t.Say("When PlayMap cannot play the show, these files can, in another player. The picture in each is finished: warped, blended and coloured for its own screen.");

        t.Head("1. IS THERE A SECOND PLAYMAP MACHINE WITH THIS SHOW?");
        t.Say("Use that one, and stop reading here.", 3);
        t.Say("If this computer itself has failed, copy this folder to another computer, connect the screens to that one and go on at step 3.", 3);

        t.Head("2. STOP PLAYMAP HERE, OR ITS WINDOWS COVER THE PLAYER");
        if (Supervised)
        {
            t.Step("a", "Close PlayMap if its window is open.");
            t.Step("b", "Press Start, type cmd, right-click Command Prompt, choose Run as administrator. Type this line as it is here, and press Enter:");
            t.Line("         " + Supervisor + " stop");
            t.Say("It stays stopped until step 6. If this computer restarts, do b again.", 6);
            t.Step("c", "Press Ctrl+Shift+Esc and look under Details: no PlayMap.exe may be left. PlayMap.Supervisor.exe stays, and has to.");
        }
        else
        {
            t.Step("a", "Close PlayMap.");
            t.Step("b", "Press Ctrl+Shift+Esc and look under Details: no PlayMap.exe may be left. If one is, right-click it and choose End task.");
        }

        t.Head("3. THE SCREENS");
        var wide = Math.Min(24, Screens.Select(s => Clean(s.Name).Length).DefaultIfEmpty(0).Max());
        foreach (var s in Screens)
            t.Say($"{Clean(s.Name).PadRight(wide)}  {Where(s, Main)}", 3, 3 + wide + 2);
        t.Say("Which file plays on which screen is in the list at the end, cue by cue.", 3);

        t.Head("4. PLAY THEM, WITH PATTERNS OR WITH VLC");
        t.Say("PATTERNS, the full build: Patterns.exe with the folder libvlc beside it.", 3);
        if (Screens.Length > PatternsPlays)
            t.Say(string.Create(CultureInfo.InvariantCulture, $"It plays {PatternsPlays} files at once and this show has {Screens.Length} screens: play the others from a second computer, or use VLC."), 3);
        t.Step("a", "Switch off EDIT SAFE (sandbox), above the preview.");
        t.Step("b", "SETUP, Screens: click a screen. Tick Output enabled, press Reset warp, and under Edge blend untick Automatic and leave its four edges at 0. The files are warped and blended already. Do this for each screen.");
        t.Step("c", "On the screen's tile press OWN. BUILD, Pattern: TYPE is Media (image / video). BUILD, Media: SOURCE is Video / audio file; press Browse and take the screen's file of cue 1. "
            + "Tick Loop only where the list says LOOP. Leave FIT at Fit: a file has its screen's own size, so it shows 1:1. If a screen is part of a joined canvas, drag it away from the others in SETUP, Screens first.");
        t.Step("d", "When every screen has its file, PLAN, Looks: type the cue's name, choose F1, press Save look. Then c and d again for cue 2 with F2, and so on."
            + (Cues.Length <= PatternsKeys ? "" : string.Create(CultureInfo.InvariantCulture, $" There are {PatternsKeys} keys and {Cues.Length} cues: save the rest with no key."))
            + (Cues.All(c => c.Files.Length == Screens.Length) ? "" : " A screen that has no file in a cue is black there: TYPE is Flat field, its Level % at 0, Label chip unticked."));
        t.Step("e", "Press OUTPUTS ON. F1 plays cue 1, F2 plays cue 2." + (Cues.Length <= PatternsKeys ? "" : " One with no key: ON AIR beside its name in PLAN, Looks."));
        t.Gap();
        t.Say("VLC, version 3: one window for each screen.", 3);
        t.Step("a", "Tools, Preferences: untick the two boxes that allow only one instance. Open VLC once for each screen.");
        t.Step("b", "Open the screen's file, drag the window onto its screen, and double-click the picture to fill it. Press the loop button only where the list says LOOP.");
        t.Step("c", "To keep a last picture: Tools, Preferences, Show settings: All, Playlist, tick Play and pause.");
        t.Gap();
        t.Say("Windows' own Media Player does not play these files as it comes.", 3);

        t.Head("5. WHAT WILL BE DIFFERENT");
        var sound = Cues.SelectMany(c => c.Files).Where(f => f.Sound).Select(f => f.Output).Distinct(StringComparer.Ordinal).Select(id => Name(id)).ToList();
        t.Item(sound.Count == 0 ? "No file has sound."
            : $"Only {And(sound)} {(sound.Count == 1 ? "has" : "have")} the sound: turn that player up. PlayMap's master volume is not in it, so begin low.");
        if (Cues.Length > 1)
            t.Item("Each cue cuts in: a fade from one cue to the next is in no file.");
        if (Screens.Length > 1)
            t.Item("The screens do not start or run exactly together. Where two projectors overlap, a moving picture will double.");
        t.Item(string.Create(CultureInfo.InvariantCulture, $"A change made to the show after {Made:HH:mm} on {Made:yyyy-MM-dd} is not in the files."));
        var soft = Cues.Sum(c => c.Files.Count(f => f.Note.Length > 0));
        Say("Left out:", Notes.Where(n => n.Out), "");
        Say("In the files, but not as in the show:", Notes.Where(n => !n.Out),
            soft == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"{Of(soft, "file")} {(soft == 1 ? "is" : "are")} weaker somewhere than the show: the list says where."));
        if (!NotInFiles.IsEmpty)
        {
            t.Say("In no file:", 3);
            foreach (var words in NotInFiles)
                t.Item(words);
        }

        t.Head("6. GOING BACK TO PLAYMAP");
        if (Supervised)
        {
            t.Say("Close the player first. Then, in a Command Prompt as in step 2:", 3);
            t.Line("         " + Supervisor + " resume");
            t.Say("Then open PlayMap.", 3);
        }
        else
            t.Say("Close the player first. Then open PlayMap and the show.", 3);

        t.Head("THE FILES, CUE BY CUE");
        // A cue that is in no file keeps its number, so what comes after it is still found by the show's own.
        var numbers = Cues.Select(c => c.Number).ToHashSet();
        var last = Notes.SelectMany(n => n.Cues).Concat(numbers).DefaultIfEmpty(0).Max();
        foreach (var number in Enumerable.Range(1, last))
        {
            if (!numbers.Contains(number))
            {
                t.Line(string.Create(CultureInfo.InvariantCulture, $"CUE {number}  is in no file"));
                continue;
            }
            var cue = Cues.First(c => c.Number == number);
            t.Line(string.Create(CultureInfo.InvariantCulture, $"CUE {cue.Number}  {cue.Name}  ({Length(cue.Seconds)})  {Ends(cue)}"));
            foreach (var file in cue.Files)
            {
                t.Line($"   {Clean(Name(file.Output)).PadRight(wide)}  {file.Name}{(file.Sound ? "  SOUND" : "")}");
                if (file.Note.Length > 0)
                    t.Say(file.Note, 5 + wide);
            }
        }
        return t.ToString();

        string Name(string output) => Screens.FirstOrDefault(s => s.Output == output)?.Name ?? output;

        void Say(string head, IEnumerable<SheetNote> notes, string more)
        {
            var said = notes.GroupBy(n => (n.Words, Cues: string.Join(", ", n.Cues.Select(c => c.ToString(CultureInfo.InvariantCulture))))).ToList();
            if (said.Count == 0 && more.Length == 0)
                return;
            t.Say(head, 3);
            foreach (var g in said)
                t.Item($"{string.Join(", ", g.Select(n => n.Screen).Distinct(StringComparer.Ordinal))}{(g.Key.Cues.Length == 0 ? "" : $", {(g.First().Cues.Length == 1 ? "cue" : "cues")} {g.Key.Cues}")}: {g.Key.Words}");
            if (more.Length > 0)
                t.Item(more);
        }
    }

    private static string Ends(SheetCue cue) => cue.End switch
    {
        SheetEnd.Holds => "holds its last picture",
        SheetEnd.Black => "ends in black",
        SheetEnd.Loops => "LOOP",
        _ => $"LOOP until the next cue: it jumps every {Length(cue.Seconds)}",
    };

    private static string Where(SheetScreen s, SheetDisplay? main)
    {
        var size = string.Create(CultureInfo.InvariantCulture, $"{s.Width} x {s.Height}");
        if (s.Display is not { } d)
            return $"{size}, {s.Without}";
        var way = d.Main ? "the main display"
            : main is null ? "not the main display"
            : d.X >= main.X + main.Width ? "right of the main display"
            : d.X + d.Width <= main.X ? "left of the main display"
            : d.Y >= main.Y + main.Height ? "below the main display"
            : d.Y + d.Height <= main.Y ? "above the main display"
            : "over the main display";
        var place = d.Main ? way : string.Create(CultureInfo.InvariantCulture, $"{way} (at {d.X}, {d.Y})");
        return $"{size}, {d.Name}, {place}" + (d.Width == s.Width && d.Height == s.Height ? "" : string.Create(CultureInfo.InvariantCulture, $"; that display is {d.Width} x {d.Height}"));
    }

    private static string Length(double seconds)
    {
        var whole = (long)Math.Max(1, Math.Round(seconds, MidpointRounding.AwayFromZero));
        return whole < 3600 ? string.Create(CultureInfo.InvariantCulture, $"{whole / 60}:{whole % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}");
    }

    private static string Of(int count, string what) => string.Create(CultureInfo.InvariantCulture, $"{count} {what}{(count == 1 ? "" : "s")}");

    private static string And(List<string> names) => names.Count == 1 ? names[0] : $"{string.Join(", ", names[..^1])} and {names[^1]}";

    /// <summary>A name as one line holds it, whatever a person or a display put in it.</summary>
    private static string Clean(string words) => string.Join(' ', Flat(words).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Words with nothing in them that ends a line, or that no editor shows.</summary>
    private static string Flat(string words) => new([.. words.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c)]);

    private sealed class Page
    {
        private readonly StringBuilder _text = new();

        public void Gap() => _text.Append("\r\n");

        /// <summary>A line that stays whole, however long the names in it are.</summary>
        public void Line(string words)
        {
            var from = words.Length - words.TrimStart(' ').Length;
            _text.Append(' ', from).Append(Flat(words[from..])).Append("\r\n");
        }

        public void Head(string words)
        {
            Gap();
            Line(words);
        }

        public void Step(string letter, string words) => Say($"{letter}. {words}", 3, 6);

        public void Item(string words) => Say("- " + words, 3, 5);

        public void Say(string words, int from = 0, int then = -1)
        {
            var line = new StringBuilder().Append(' ', from);
            var empty = true;
            foreach (var word in words.Split((char[]?)null))
            {
                if (!empty && line.Length + 1 + word.Length > Wide)
                {
                    Line(line.ToString().TrimEnd());
                    line.Clear().Append(' ', then < 0 ? from : then);
                    empty = true;
                }
                if (!empty)
                    line.Append(' ');
                line.Append(word);
                empty = false;
            }
            Line(line.ToString().TrimEnd());
        }

        public override string ToString() => _text.ToString();
    }
}
