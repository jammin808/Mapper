using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace PlayMap.Core.Media;

/// <summary>What a folder's file names (or those a pattern picks) are as an image sequence: the pictures in order, what is wrong with
/// them, and the numbers left out.</summary>
public sealed record SequenceReading
{
    /// <summary>The pictures' names in their order; empty when the names are no single run.</summary>
    public ImmutableArray<string> Frames { get; init; } = [];

    /// <summary>Why the names are not one sequence, in an operator's words; "" when they are.</summary>
    public string Problem { get; init; } = "";

    /// <summary>How many numbers between the first picture and the last have no picture.</summary>
    public long Missing { get; init; }

    /// <summary>The first number left out, written as the names write theirs; "" when none is.</summary>
    public string FirstMissing { get; init; } = "";

    /// <summary>The first and last number in the names, as they are written; "" for a picture with no number.</summary>
    public string First { get; init; } = "";

    public string Last { get; init; } = "";

    /// <summary>The names looked at and the comparisons made: what the reading cost.</summary>
    public long Steps { get; init; }

    public bool Refused => Problem.Length > 0;

    /// <summary>True when there is no picture at all to read.</summary>
    public bool None { get; init; }

    /// <summary>What is said of the numbers left out ("3 pictures missing, first 000121"); "" when there are none.</summary>
    public string Gap => Missing == 0 ? "" : string.Create(CultureInfo.InvariantCulture,
        $"{Missing} picture{(Missing == 1 ? "" : "s")} missing, first {FirstMissing}");
}

/// <summary>The one reading of an image sequence's names. A name, without its extension, is text and runs of digits. Names with the same
/// text in the same places and the same extension are compared, and the last run of digits that moves between them is the number; every
/// other part names the run, so a size or a version after the number is not taken for it. A file alone uses its last run of digits. A
/// pattern says itself which digits it means. A name that begins with a dot is hidden and never a picture of the sequence, on every system
/// alike, so one folder is one sequence on all of them. Pure: names in, whatever their order, and one answer out.</summary>
public static class SequenceFrames
{
    /// <summary>The most digits, leading zeros aside, a picture's number has: past these it is no number.</summary>
    public const int MostDigits = 18;

    /// <summary>The longest a file's name is on any disk a show is on: a pattern that asks for more digits picks nothing.</summary>
    public const int LongestName = 255;

    /// <summary>The longest a name is shown.</summary>
    private const int ShownLength = 80;

    private static readonly string[] ImageExtensions =
        [".png", ".jpg", ".jpeg", ".tif", ".tiff", ".exr", ".dpx", ".webp", ".bmp", ".tga", ".jxl", ".j2k", ".jp2", ".hdr"];

    public static bool IsImageName(string name) =>
        ImageExtensions.Contains(Path.GetExtension(name).ToLowerInvariant(), StringComparer.Ordinal);

    public static bool IsHidden(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.StartsWith('.');
    }

    /// <summary>Reads file names (no folders in them) as one sequence, or, with a pattern, the ones it picks. <paramref name="ignoreCase"/>
    /// is the disk's own rule for the pattern's text.</summary>
    public static SequenceReading Read(IEnumerable<string> names, string? pattern = null, bool ignoreCase = false)
    {
        ArgumentNullException.ThrowIfNull(names);
        var steps = new Steps();
        return pattern is null ? Folder(names, steps) : Picked(names, pattern, ignoreCase, steps);
    }

    /// <summary>A name's number of digits and what stands round it; null when it holds neither a printf number nor a run of hashes. The
    /// first of either is the number, and what follows it is text.</summary>
    public static (string Before, int Digits, string After)? Placeholder(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        for (var i = 0; i < pattern.Length; i++)
        {
            var end = i;
            if (pattern[i] == '#')
            {
                while (end < pattern.Length && pattern[end] == '#')
                    end++;
                return (pattern[..i], end - i, pattern[end..]);
            }
            if (pattern[i] != '%')
                continue;
            end++;
            while (end < pattern.Length && char.IsAsciiDigit(pattern[end]))
                end++;
            if (end == pattern.Length || pattern[end] != 'd')
                continue;
            var width = pattern.AsSpan(i + 1, end - i - 1).TrimStart('0');
            // A width no name is long enough for picks nothing, which is what it says.
            var digits = width.Length == 0 ? 1 : int.TryParse(width, NumberStyles.None, CultureInfo.InvariantCulture, out var w) ? w : int.MaxValue;
            return (pattern[..i], digits, pattern[(end + 1)..]);
        }
        return null;
    }

    /// <summary>Where a name's number stands when a pattern picks the name; null when it does not. A number is digits alone, at least as many
    /// as the pattern asks for, with the pattern's text before and after it.</summary>
    public static Range? NumberIn(string name, (string Before, int Digits, string After) pattern, bool ignoreCase)
    {
        ArgumentNullException.ThrowIfNull(name);
        var (before, digits, after) = pattern;
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var length = name.Length - before.Length - after.Length;
        if (length < digits || IsHidden(name) || !name.StartsWith(before, comparison) || !name.EndsWith(after, comparison))
            return null;
        var number = before.Length..(before.Length + length);
        return name.AsSpan(number).ContainsAnyExceptInRange('0', '9') ? null : number;
    }

    /// <summary>A name as it is shown to a person: a control character or a mark that turns a line round is replaced, and a long one is cut
    /// in its middle, so what tells two names apart at either end is kept.</summary>
    public static string Shown(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var clean = new StringBuilder(Math.Min(name.Length, 256));
        foreach (var c in name)
        {
            var plain = char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Surrogate);
            clean.Append(plain ? c : '\uFFFD');
        }
        const int half = ShownLength / 2;
        return clean.Length <= ShownLength ? clean.ToString() : string.Concat(clean.ToString(0, half), "…", clean.ToString(clean.Length - half + 1, half - 1));
    }

    private static SequenceReading Folder(IEnumerable<string> names, Steps steps)
    {
        // Names alike but for their digits, by the name with each run of digits written as one 0.
        var alike = new Dictionary<string, List<Split>>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            steps.Count++;
            if (IsHidden(name) || !IsImageName(name))
                continue;
            var split = Split.Of(name);
            if (!alike.TryGetValue(split.Shape, out var same))
                alike[split.Shape] = same = [];
            same.Add(split);
        }
        if (alike.Count == 0)
            return Refuse("no pictures", steps) with { None = true };

        var runs = new Dictionary<(string Shape, string Name), List<Numbered>>();
        foreach (var (shape, same) in alike)
        {
            var at = Moving(same, steps);
            foreach (var split in same)
            {
                steps.Count++;
                var key = (shape, split.Without(at));
                if (!runs.TryGetValue(key, out var run))
                    runs[key] = run = [];
                run.Add(split.At(at));
            }
        }
        if (runs.Count == 1)
            return One(runs.Values.First(), steps);

        var patterns = runs.Values.Select(r => (Pattern: PatternOf(r), r.Count, Numbered: r[0].Digits.Length > 0)).ToList();
        patterns.Sort((a, b) => steps.Of(string.CompareOrdinal(a.Pattern.Text, b.Pattern.Text)));
        if (!patterns.Exists(p => p.Numbered))
            return Refuse($"these pictures have no numbers: {Shown(patterns[0].Pattern.Text)} and {Others(patterns.Count - 1, patterns[1].Pattern.Text)}", steps);
        var c = CultureInfo.InvariantCulture;
        var (first, second) = (patterns[0], patterns[1]);
        // A name that holds a % or a # of its own cannot be written as a pattern, so its run is told apart by a folder.
        var written = patterns.TrueForAll(p => p.Pattern.Writes);
        return Refuse(string.Create(c, $"{(patterns.Count == 2 ? "two" : patterns.Count.ToString(c))} sequences here: {Shown(first.Pattern.Text)} ({first.Count})")
            + string.Create(c, $"{(patterns.Count == 2 ? " and" : ",")} {Shown(second.Pattern.Text)} ({second.Count})")
            + (patterns.Count > 2 ? string.Create(c, $" and {patterns.Count - 2} more") : "")
            + (written ? " — import one by its pattern" : " — give each a folder of its own"), steps);
    }

    private static string Others(int count, string one) =>
        count == 1 ? Shown(one) : string.Create(CultureInfo.InvariantCulture, $"{count} more");

    private static SequenceReading Picked(IEnumerable<string> names, string pattern, bool ignoreCase, Steps steps)
    {
        if (Placeholder(pattern) is not { } p)
            return Refuse($"{Shown(pattern)} has no number: write it s_%05d.png or s_#####.png", steps);
        var run = new List<Numbered>();
        foreach (var name in names)
        {
            steps.Count++;
            if (NumberIn(name, p, ignoreCase) is { } number)
                run.Add(new Numbered(name, name[number], name[..number.Start.Value], name[number.End.Value..]));
        }
        return run.Count == 0 ? Refuse($"no pictures match {Shown(pattern)}", steps) with { None = true } : One(run, steps);
    }

    /// <summary>One run in the order of its numbers: refused when a number is none, or stands twice; its gaps counted.</summary>
    private static SequenceReading One(List<Numbered> run, Steps steps)
    {
        // Sorted before it is judged, so what is said names the same picture whatever order the disk gave.
        run.Sort((a, b) => steps.Of(a.Number != b.Number ? a.Number.CompareTo(b.Number) : string.CompareOrdinal(a.Name, b.Name)));
        if (run.Find(f => f.Significant > MostDigits) is { } tooLong)
            return Refuse($"{Shown(tooLong.Name)}: its number is too long to be one", steps);
        long missing = 0;
        var first = "";
        for (var i = 1; i < run.Count; i++)
        {
            steps.Count++;
            var step = run[i].Number - run[i - 1].Number;
            if (step == 0)
                return Refuse($"two pictures have the same number: {Shown(run[i - 1].Name)} and {Shown(run[i].Name)}", steps);
            if (step == 1)
                continue;
            if (missing == 0)
                first = (run[i - 1].Number + 1).ToString("D" + run[i - 1].Digits.Length.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            missing += step - 1;
        }
        return new SequenceReading
        {
            Frames = [.. run.Select(f => f.Name)],
            Missing = missing,
            FirstMissing = first,
            First = run[0].Digits,
            Last = run[^1].Digits,
            Steps = steps.Count,
        };
    }

    private static SequenceReading Refuse(string problem, Steps steps) => new() { Problem = problem, Steps = steps.Count };

    /// <summary>The last run of digits that differs between the names; the last one when none does (a name alone), and −1 for names with
    /// no digits.</summary>
    private static int Moving(List<Split> same, Steps steps)
    {
        for (var at = same[0].Digits.Length - 1; at >= 0; at--)
        {
            foreach (var split in same)
            {
                steps.Count++;
                if (!split.DigitsAt(at).SequenceEqual(same[0].DigitsAt(at)))
                    return at;
            }
        }
        return same[0].Digits.Length - 1;
    }

    /// <summary>A run as a pattern that picks its pictures, and whether it can be written as one.</summary>
    private static (string Text, bool Writes) PatternOf(List<Numbered> run)
    {
        var (before, after) = (run[0].Before, run[0].After);
        if (run[0].Digits.Length == 0)
            return (before + after, true);
        var least = run.Min(f => f.Digits.Length);
        // One width for all, or a leading zero, is a padded number; else the numbers grow as they need to.
        var padded = least > 1 && (run.TrueForAll(f => f.Digits.Length == least) || run.Exists(f => f.Digits.StartsWith('0')));
        var text = before + (padded ? "%0" + least.ToString(CultureInfo.InvariantCulture) + "d" : "%d") + after;
        return (text, Placeholder(text) is { } p && p.Before.Length == before.Length);
    }

    private sealed class Steps
    {
        public long Count;

        public int Of(int comparison)
        {
            Count++;
            return comparison;
        }
    }

    /// <summary>One picture and its number: the digits as written, and the name's parts round them.</summary>
    private sealed record Numbered(string Name, string Digits, string Before, string After)
    {
        public int Significant => Digits.AsSpan().TrimStart('0').Length;

        /// <summary>The number; 0 for a picture with none, and for digits past <see cref="MostDigits"/>, which are refused before it is read.</summary>
        public long Number { get; } = Digits.AsSpan().TrimStart('0') is { Length: > 0 and <= MostDigits } n
            ? long.Parse(n, NumberStyles.None, CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>A name with where its runs of digits stand, before its extension.</summary>
    private readonly record struct Split(string Name, string Shape, ImmutableArray<Range> Digits)
    {
        public static Split Of(string name)
        {
            var stem = name.Length - Path.GetExtension(name).Length;
            var shape = new StringBuilder(name.Length);
            var digits = ImmutableArray.CreateBuilder<Range>();
            for (var i = 0; i < stem; i++)
            {
                if (!char.IsAsciiDigit(name[i]))
                {
                    shape.Append(name[i]);
                    continue;
                }
                var from = i;
                while (i + 1 < stem && char.IsAsciiDigit(name[i + 1]))
                    i++;
                digits.Add(from..(i + 1));
                shape.Append('0');
            }
            return new Split(name, shape.Append(name, stem, name.Length - stem).ToString(), digits.ToImmutable());
        }

        public ReadOnlySpan<char> DigitsAt(int at) => Name.AsSpan(Digits[at]);

        /// <summary>The name without the run of digits at <paramref name="at"/>, its place kept by the shape.</summary>
        public string Without(int at) => at < 0 ? Name : string.Concat(Name.AsSpan(0, Digits[at].Start.Value), "/", Name.AsSpan(Digits[at].End.Value));

        public Numbered At(int at) => at < 0
            ? new Numbered(Name, "", Name, "")
            : new Numbered(Name, Name[Digits[at]], Name[..Digits[at].Start.Value], Name[Digits[at].End.Value..]);
    }
}
