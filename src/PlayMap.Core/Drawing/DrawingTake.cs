using System.Collections.Immutable;
using System.Globalization;

namespace PlayMap.Core.Drawing;

/// <summary>One surface to be made of a drawing: a screen or an object by its row, or a layer's objects as one.</summary>
/// <param name="Uuid">What it is known by: the row's, or the layer's for a layer.</param>
/// <param name="Facts">What a later reading of the same drawing measures it as.</param>
public sealed record TakenPiece(string Uuid, string Name, bool IsScreen, bool IsLayer, ImmutableArray<DrawingRow> Rows, DrawnFacts Facts);

/// <summary>What a line takes in from a drawing: whole, or refused with the reason. A piece that is here is never taken again, nor made
/// anew over what is here.</summary>
/// <param name="Words">What was left out of it and why, a sentence's part each.</param>
public sealed record DrawingTake(ImmutableArray<TakenPiece> Pieces, ImmutableArray<string> Words)
{
    /// <summary>The most surfaces one line makes.</summary>
    public const int Most = 200;

    public const string Usage = "DRAWING ACCEPT <mark> ALL|SCREENS|LAYER <n>|ROWS <row>…";

    /// <summary>What the words after the mark name: ALL, SCREENS, LAYER with its number or ROWS with theirs. Null with why when any of it
    /// cannot be taken.</summary>
    public static DrawingTake? Of(DrawingPlan plan, IReadOnlyList<string> what, out string why)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(what);
        var pieces = ImmutableArray.CreateBuilder<TakenPiece>();
        var words = ImmutableArray.CreateBuilder<string>();
        why = (what.Count > 0 ? what[0].ToUpperInvariant() : "") switch
        {
            "ALL" when what.Count == 1 => All(plan, pieces, words, layers: true),
            "SCREENS" when what.Count == 1 => All(plan, pieces, words, layers: false),
            "LAYER" when what.Count == 2 && Number(what[1]) is { } n => Layer(plan, n, pieces, words),
            "ROWS" when what.Count > 1 => ByRow(plan, what, pieces),
            _ => Usage,
        };
        if (why.Length > 0)
            return null;
        // Where the drawing's zero stands is asked last, so a piece that is here says so before it.
        if (plan.FrameFault.Length > 0)
            why = plan.FrameFault;
        else if (pieces.Count > Most)
            why = $"that is {Say.N(pieces.Count)} surfaces — a line makes at most {Say.N(Most)}: take them by ROWS, or by LAYER";
        if (plan.ZeroNote.Length > 0)
            words.Insert(0, plan.ZeroNote);
        return why.Length > 0 ? null : new DrawingTake(pieces.ToImmutable(), words.ToImmutable());
    }

    private static int? Number(string word) => int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    private static TakenPiece Piece(DrawingRow r) => new(r.Uuid, r.Title, r.Kind == DrawnKind.Screen, false, [r], r.Facts!);

    private static TakenPiece Whole(PlannedLayer l) => new(l.Layer.Uuid, l.Layer.Name, false, true, l.Rows, l.Facts!);

    private static string All(DrawingPlan plan, ImmutableArray<TakenPiece>.Builder pieces, ImmutableArray<string>.Builder words, bool layers)
    {
        var screens = plan.Rows.Where(r => r.Row.Kind == DrawnKind.Screen).ToArray();
        pieces.AddRange(screens.Where(r => r.State == DrawnState.New).Select(r => Piece(r.Row)));
        if (layers)
        {
            // An object drawn since into a layer that is here has no surface to join, so it comes in by itself.
            var here = plan.Layers.Where(l => l.IsHere).Select(l => l.Layer.Number).ToHashSet();
            pieces.AddRange(plan.Rows.Where(r => r.Row.Kind == DrawnKind.Piece && r.State == DrawnState.New && here.Contains(r.Row.Layer)).Select(r => Piece(r.Row)));
            foreach (var l in plan.Layers.Where(l => l.State == DrawnState.New))
            {
                pieces.Add(Whole(l));
                LeftOut(l, words, "of " + l.Layer.Name);
            }
            foreach (var l in plan.Layers.Where(l => l.State == DrawnState.NotOffered && !l.Rows.IsEmpty))
                words.Add($"left out layer '{l.Layer.Name}': {l.Words}");
        }
        if (pieces.Count > 0)
            return "";
        return layers ? string.Join("; ", words.Prepend($"there is nothing new to take in: {plan.Words}"))
            : screens.Length == 0 ? "the drawing has no screen — DRAWING LIST has its objects, the largest first"
            : $"none of its {Say.Count(screens.Length, "screen", "screens")} is new: {Say.Some([.. screens.Select(s => $"'{s.Row.Title}' is {s.Words}")])}";
    }

    private static string Layer(DrawingPlan plan, int number, ImmutableArray<TakenPiece>.Builder pieces, ImmutableArray<string>.Builder words)
    {
        if (number > plan.Layers.Length)
            return $"there is no layer {Say.N(number)} — {plan.Proposal.File} has {Say.N(plan.Layers.Length)}";
        var l = plan.Layers[number - 1];
        if (l.State != DrawnState.New)
            return $"layer {Say.N(number)} '{l.Layer.Name}' is not taken: {l.Words}";
        pieces.Add(Whole(l));
        LeftOut(l, words, "");
        return "";
    }

    private static void LeftOut(PlannedLayer l, ImmutableArray<string>.Builder words, string of)
    {
        var where = of.Length > 0 ? " " + of : "";
        if (l.BySelf > 0)
            words.Add($"left out {Say.Count(l.BySelf, "piece", "pieces")}{where} that {(l.BySelf == 1 ? "is here by itself" : "are here by themselves")}");
        if (l.Elsewhere > 0)
            words.Add($"left out {Say.Count(l.Elsewhere, "piece", "pieces")}{where} that {(l.Elsewhere == 1 ? "is" : "are")} here with another layer");
        if (l.NotOffered > 0)
            words.Add($"left out {Say.Count(l.NotOffered, "piece", "pieces")}{where} that cannot be read");
    }

    private static string ByRow(DrawingPlan plan, IReadOnlyList<string> what, ImmutableArray<TakenPiece>.Builder pieces)
    {
        if (what.Count - 1 > Most)
            return $"that is {Say.N(what.Count - 1)} rows — a line makes at most {Say.N(Most)} surfaces";
        var seen = new HashSet<int>();
        foreach (var word in what.Skip(1))
        {
            if (Number(word) is not { } n)
                return Usage;
            if (n > plan.Rows.Length)
                return $"there is no row {Say.N(n)} — {plan.Proposal.File} has {Say.N(plan.Rows.Length)}";
            if (!seen.Add(n))
                return $"row {Say.N(n)} is named twice";
            var row = plan.Rows[n - 1];
            if (row.State != DrawnState.New)
                return $"row {Say.N(n)} '{row.Row.Title}' is not taken: {row.Words}";
            pieces.Add(Piece(row.Row));
        }
        return "";
    }
}
