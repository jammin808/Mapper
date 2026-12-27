using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Wire;

namespace PlayMap.Engine;

/// <summary>A proposal as LIST answers it and STATE shows it.</summary>
public sealed partial class EngineCore
{
    /// <summary>DRAWING LIST [LAYER &lt;n&gt;] [FROM &lt;row&gt;]. Off the lane: it reads the proposal and one snapshot of the project. What is
    /// gone from the drawing is counted on from its rows, so one FROM reaches all of both; a page has the layers of its own hundred numbers.</summary>
    private CommandReply DrawingList(IReadOnlyList<string> args)
    {
        const string Usage = "DRAWING LIST [LAYER <n>] [FROM <row>]";
        var (layer, from) = (0, 1);
        for (var i = 0; i < args.Count; i += 2)
        {
            if (i + 1 >= args.Count || !int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1)
                return CommandReply.Fail(Usage);
            switch (args[i].ToUpperInvariant())
            {
                case "LAYER" when i == 0:
                    layer = n;
                    break;
                case "FROM":
                    from = n;
                    break;
                default:
                    return CommandReply.Fail(Usage);
            }
        }
        if (ProposalNow(out var proposal) is { } none)
            return CommandReply.Fail(none);
        var plan = PlanOf(proposal!);
        if (layer > plan.Layers.Length)
            return CommandReply.Fail(string.Create(SiteInv, $"there is no layer {layer} — {proposal!.File} has {plan.Layers.Length}"));
        var (all, gone) = (plan.Rows.Length, plan.Gone.Length);
        if (from > Math.Max(1, layer == 0 ? Math.Max(all + gone, plan.Layers.Length) : all + gone))
            return CommandReply.Fail(string.Create(SiteInv, $"there is no row {from} — {proposal!.File} has {all}{(gone > 0 ? $", and {gone} on the stage are not in it" : "")}"));
        var numbers = plan.Rows.Skip(from - 1).Where(r => layer == 0 || r.Row.Layer == layer).Select(r => r.Row.Number)
            .Concat(Enumerable.Range(1, gone).Select(g => all + g).Where(n => n >= from)).Take(DrawingListRows + 1).ToArray();
        var (listed, end) = (numbers.Take(DrawingListRows).ToArray(), (long)from + DrawingListRows);
        return CommandReply.Success(JsonOut(w =>
        {
            w.WriteStartObject();
            w.WriteString("mark", proposal!.Mark);
            w.WriteString("file", proposal.File);
            w.WriteString("words", plan.Words);
            w.WriteNumber("total", plan.Rows.Length);
            w.WriteStartArray("layers");
            foreach (var l in plan.Layers.Where(l => layer == 0 ? l.Layer.Number >= from && l.Layer.Number < end : l.Layer.Number == layer))
                WriteDrawnLayer(w, plan, l);
            w.WriteEndArray();
            w.WriteStartArray("rows");
            foreach (var n in listed.Where(n => n <= all))
                WriteDrawnRow(w, plan, plan.Rows[n - 1]);
            w.WriteEndArray();
            if (listed.Any(n => n > all))
            {
                w.WriteStartArray("gone");
                foreach (var n in listed.Where(n => n > all))
                    WriteGone(w, plan.Gone[n - all - 1]);
                w.WriteEndArray();
            }
            if (numbers.Length > DrawingListRows)
                w.WriteNumber("next", numbers[DrawingListRows]);
            else if (layer == 0 && end <= plan.Layers.Length)
                w.WriteNumber("next", end);
            w.WriteEndObject();
        }));
    }

    /// <summary>The proposal, or why there is none to list or take from.</summary>
    private string? ProposalNow(out DrawingProposal? proposal)
    {
        var v = DrawingNow();
        proposal = v?.Proposal;
        return proposal is not null ? null : v switch
        {
            { State: "reading" } => string.Create(SiteInv, $"{v.File} is being read ({v.Progress:P0}) — STATE.stage.drawing follows it"),
            { } => $"{v.File} was not read: {v.Words}",
            _ => "no drawing is read — DRAWING READ <path>",
        };
    }

    /// <summary>STATE.stage.drawing: written only while a drawing is being read, is read or was refused, so a node that reads none says
    /// nothing of it. The file by its name alone. At most <see cref="DrawingStateRows"/> layers and rows: the screens, the projectors, then
    /// what differs from here and what is not offered; <c>more</c> counts the rest, which DRAWING LIST has.</summary>
    private void WriteDrawing(Utf8JsonWriter w)
    {
        if (DrawingNow() is not { } v)
            return;
        var plan = v.Proposal is { } proposal ? PlanOf(proposal) : null;
        w.WriteStartObject("drawing");
        if (plan is null)
            w.WriteNull("mark");
        else
            w.WriteString("mark", plan.Proposal.Mark);
        w.WriteString("file", v.File);
        w.WriteString("state", v.State);
        w.WriteNumber("progress", Math.Round(v.Progress, 2));
        // What was added is said while it is there: an UNDO, or a hand, takes it away.
        var ended = v.Added.Length == 0 || Store.Project.FindSurface(v.Added) is not null ? v.Words : "";
        w.WriteString("words", ended.Length > 0 && plan is not null ? ended + " — " + plan.Words : ended.Length > 0 ? ended : plan?.Words ?? "");
        w.WriteStartObject("counts");
        if (plan is not null)
        {
            w.WriteNumber("screens", plan.Rows.Count(r => r.Row.Kind == DrawnKind.Screen));
            w.WriteNumber("pieces", plan.Rows.Count(r => r.Row.Kind == DrawnKind.Piece));
            w.WriteNumber("projectors", plan.Rows.Count(r => r.Row.Kind == DrawnKind.Projector));
            w.WriteNumber("new", plan.CountOf(DrawnState.New));
            w.WriteNumber("here", plan.CountOf(DrawnState.Here) + plan.CountOf(DrawnState.InLayer));
            w.WriteNumber("differ", plan.CountOf(DrawnState.Changed) + plan.CountOf(DrawnState.Moved) + plan.CountOf(DrawnState.ByHand) + plan.CountOf(DrawnState.Copied));
            w.WriteNumber("gone", plan.CountOf(DrawnState.Gone));
            w.WriteNumber("notOffered", plan.CountOf(DrawnState.NotOffered));
        }
        w.WriteEndObject();
        w.WriteStartArray("layers");
        foreach (var l in plan?.Layers.Take(DrawingStateRows) ?? [])
            WriteDrawnLayer(w, plan!, l);
        w.WriteEndArray();
        var shown = (plan?.Rows.Where(r => r.Row.Kind != DrawnKind.Piece) ?? [])
            .Concat(plan?.Rows.Where(r => r.Row.Kind == DrawnKind.Piece && r.State is DrawnState.Changed or DrawnState.Moved or DrawnState.ByHand or DrawnState.Copied) ?? [])
            .Take(DrawingStateRows).ToList();
        var gone = plan?.Gone.Take(DrawingStateRows - shown.Count).ToList() ?? [];
        var bad = plan?.Rows.Where(r => r.Row.Kind == DrawnKind.Piece && r.State == DrawnState.NotOffered).Take(DrawingStateRows - shown.Count - gone.Count).ToList() ?? [];
        w.WriteStartArray("rows");
        foreach (var r in shown)
            WriteDrawnRow(w, plan!, r);
        foreach (var g in gone)
            WriteGone(w, g);
        foreach (var r in bad)
            WriteDrawnRow(w, plan!, r);
        w.WriteEndArray();
        w.WriteNumber("more", plan is null ? 0 : plan.Rows.Length + plan.Gone.Length - shown.Count - gone.Count - bad.Count);
        w.WriteEndObject();
    }

    private static string StateWord(DrawnState state) => state switch
    {
        DrawnState.New => "new",
        DrawnState.Here => "here",
        DrawnState.Changed => "changed",
        DrawnState.Moved => "moved",
        DrawnState.ByHand => "byHand",
        DrawnState.Copied => "copied",
        DrawnState.InLayer => "inLayer",
        DrawnState.Place => "place",
        DrawnState.Gone => "gone",
        _ => "notOffered",
    };

    private static void WriteSize(Utf8JsonWriter w, DrawnFacts? facts)
    {
        if (facts is not { Size: var s })
        {
            w.WriteNull("size");
            return;
        }
        w.WriteStartArray("size");
        w.WriteNumberValue(Math.Round(s.X, 3));
        w.WriteNumberValue(Math.Round(s.Y, 3));
        w.WriteNumberValue(Math.Round(s.Z, 3));
        w.WriteEndArray();
    }

    private static void WriteOr(Utf8JsonWriter w, string key, string value)
    {
        if (value.Length > 0)
            w.WriteString(key, value);
        else
            w.WriteNull(key);
    }

    /// <summary>What can be done about a layer or a row, exactly one of three: <c>take</c>, what ACCEPT takes it by; <c>line</c>, the whole
    /// line that moves it to <c>to</c>; or <c>note</c>, why there is nothing to send. A card is drawn from the one it has, so
    /// no card offers what the node would refuse.</summary>
    private static void WriteOffer(Utf8JsonWriter w, int? take, Vec3d? to, string line, string words)
    {
        WriteOr(w, "take", take is { } n ? n.ToString(CultureInfo.InvariantCulture) : "");
        WriteOr(w, "to", to is { } at ? Core.Model.ProjectJson.SerializeEntity(at) : "");
        WriteOr(w, "line", line);
        WriteOr(w, "note", take is null && line.Length == 0 ? words : "");
    }

    private static void WriteDrawnLayer(Utf8JsonWriter w, DrawingPlan plan, PlannedLayer l)
    {
        w.WriteStartObject();
        w.WriteString("id", string.Create(SiteInv, $"layer {l.Layer.Number}"));
        w.WriteNumber("number", l.Layer.Number);
        w.WriteString("name", l.Layer.Name);
        w.WriteNumber("pieces", l.Rows.Length);
        w.WriteNumber("triangles", l.Facts?.Triangles ?? 0);
        WriteSize(w, l.Facts);
        w.WriteString("state", StateWord(l.State));
        WriteOr(w, "here", l.SurfaceId);
        w.WriteString("words", l.Words);
        WriteOffer(w, l.State == DrawnState.New && plan.FrameFault.Length == 0 ? l.Layer.Number : null, l.To, l.Line, l.State == DrawnState.New ? plan.FrameFault : l.Words);
        w.WriteEndObject();
    }

    private static void WriteDrawnRow(Utf8JsonWriter w, DrawingPlan plan, PlannedRow r)
    {
        w.WriteStartObject();
        w.WriteString("id", string.Create(SiteInv, $"row {r.Row.Number}"));
        w.WriteNumber("row", r.Row.Number);
        w.WriteString("what", r.Row.Kind switch { DrawnKind.Screen => "screen", DrawnKind.Projector => "projector", _ => "object" });
        w.WriteString("name", r.Row.Title);
        w.WriteNumber("layer", r.Row.Layer);
        WriteOr(w, "group", r.Row.Group);
        WriteSize(w, r.Row.Facts);
        w.WriteNumber("triangles", r.Row.Facts?.Triangles ?? 0);
        WriteOr(w, "source", r.Row.Source);
        w.WriteString("state", StateWord(r.State));
        WriteOr(w, "here", r.SurfaceId);
        w.WriteString("words", r.Words);
        WriteOffer(w, r.State == DrawnState.New && plan.FrameFault.Length == 0 ? r.Row.Number : null, r.To, r.Line, r.State == DrawnState.New ? plan.FrameFault : r.Words);
        w.WriteEndObject();
    }

    private static void WriteGone(Utf8JsonWriter w, GonePiece g)
    {
        w.WriteStartObject();
        w.WriteString("id", g.SurfaceId);
        w.WriteNull("row");
        w.WriteString("what", "surface");
        w.WriteString("name", g.Name);
        w.WriteNull("layer");
        w.WriteNull("group");
        w.WriteNull("size");
        w.WriteNumber("triangles", 0);
        w.WriteNull("source");
        w.WriteString("state", StateWord(g.State));
        w.WriteString("here", g.SurfaceId);
        w.WriteString("words", g.Words);
        WriteOffer(w, null, null, "", g.Words);
        w.WriteEndObject();
    }
}
