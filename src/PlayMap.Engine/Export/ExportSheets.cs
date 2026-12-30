using PlayMap.Core.Export;
using PlayMap.Core.Model;

namespace PlayMap.Engine.Export;

/// <summary>What a set's sheet is told: the set as it landed, and the displays its outputs are on at that moment.</summary>
internal static class ExportSheets
{
    /// <summary>What Windows calls a display it has no other name for, without the mark a person would take for a place in a folder.</summary>
    private const string DeviceMark = @"\\.\";

    public static ExportSheet Of(ExportSet made, ExportSetPlan plan, Project project, IOutputBackend outputs, bool supervised)
    {
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(outputs);
        var (displays, open) = (outputs.Displays(), outputs.Health());
        var main = displays.FirstOrDefault(d => d.Primary);
        return new ExportSheet(made.ShowName, made.PlaylistName, DateTimeOffset.FromUnixTimeMilliseconds(made.MadeUnixMs).ToLocalTime(), made.PlayMap,
            ExportFormat.Find(made.Format)!, supervised, main is null ? null : Shown(main),
            [.. plan.Outputs.Select(Screen)],
            [.. made.Runs.Zip(plan.Runs, (r, p) => new SheetCue(r.Number, r.Name, r.Seconds, Ends(p),
                [.. made.Files.Where(f => f.Run == r.Number).Select(f => new SheetFile(f.Name, f.Output, f.Sound, f.Note))]))],
            [.. made.Without.Select(n => new SheetNote(n.OutputName, n.Words, n.Out, n.Runs))], made.NotInFiles)
        {
            Skipped = [.. made.Skipped.Select(s => new SheetSkipped(s.Number, s.Name))],
        };

        SheetScreen Screen(Output o)
        {
            // An output may name its display by a number; its open window knows which one that is.
            var key = open.FirstOrDefault(h => h.OutputId == o.Id && h.Display.Length > 0)?.Display ?? o.DisplayKey;
            var there = displays.FirstOrDefault(d => d.Key == key);
            var without = o.Kind switch
            {
                OutputKind.Ndi => "sent as NDI, on no display of this computer",
                OutputKind.Virtual => "planned, on no display yet",
                _ => key.Length == 0 ? "on no display when these were made" : $"{Bare(key)}, which was not connected when these were made",
            };
            return new SheetScreen(o.Id, o.Name, o.Width, o.Height, there is null || o.Kind is OutputKind.Ndi or OutputKind.Virtual ? null : Shown(there), without);
        }
    }

    private static SheetDisplay Shown(DisplayInfo d) => new(Bare(d.Key), d.X, d.Y, d.Width, d.Height, d.Primary);

    private static string Bare(string key) => key.StartsWith(DeviceMark, StringComparison.Ordinal) ? key[DeviceMark.Length..] : key;

    /// <summary>One on which nothing moves holds its picture, however it ends in the show: there is nothing to loop.</summary>
    private static SheetEnd Ends(ExportSetPlan.Run run) => run.Of.End switch
    {
        RunEnd.Black => SheetEnd.Black,
        RunEnd.Loops => SheetEnd.Loops,
        RunEnd.UntilTold when run.Moves => SheetEnd.Waits,
        _ => SheetEnd.Holds,
    };
}
