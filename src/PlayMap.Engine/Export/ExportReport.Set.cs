using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Render.Effects;

namespace PlayMap.Engine.Export;

/// <summary>What EXPORT SHOW makes of a playlist, read from the project alone: EXPORT CHECK says it before the press, the line takes its job by it,
/// and a set's stamp is of the same reading.</summary>
public static partial class ExportReport
{
    /// <summary>How long a set's file of an item that plays until told is, where something on it moves and nobody said.</summary>
    public const int UntilToldSeconds = 120;

    /// <summary>The line that makes a playlist's set.</summary>
    public static string ShowLine(string playlist, double untilTold, string format) => "EXPORT SHOW " + WireGrammar.Quote(playlist)
        + (untilTold == UntilToldSeconds ? "" : string.Create(CultureInfo.InvariantCulture, $" UNTIL-TOLD {untilTold}"))
        + (format == ExportFormat.Av1.Id ? "" : " TO " + format);

    /// <summary>What EXPORT SHOW makes of a playlist, whatever the kind of its files.</summary>
    /// <param name="untilTold">How long an item is that plays until told while something moves; one on which nothing does is
    /// <see cref="StillSeconds"/>, for its loop shows nothing.</param>
    /// <param name="held">The effects this node keeps off the air.</param>
    public static ExportSetPlan Set(Project p, Playlist list, double untilTold, IReadOnlySet<string> held)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(held);
        var rate = RateOf(p);
        var all = ExportPlan.Runs(list, rate, m => p.FindMedia(m)?.Info.DurationNs ?? 0);
        // The first by name has the sound, whatever their order on the desk.
        var outputs = p.Outputs.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.Id, StringComparer.Ordinal).ToList();
        var notes = new List<(Output Output, string Words, bool Out, int Run)>();
        var judged = new List<string>();
        var used = p.FxAssets.Where(a => p.FxChains().Any(c => c.Slots.Any(s => s.Kind == FxCatalog.AssetKindId(a.Id)))).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var runs = ImmutableArray.CreateBuilder<ExportSetPlan.Run>();
        var skipped = ImmutableArray.CreateBuilder<ExportSetSkipped>();
        for (var i = 0; i < all.Length; i++)
        {
            var (run, number) = (all[i], i + 1);
            var (playing, last) = (Playing([run]), Playing([run with { Items = [run.Items[^1]] }]));
            var made = ImmutableArray.CreateBuilder<Output>();
            var moves = false;
            foreach (var output in outputs.Where(o => o.Enabled))
            {
                var o = Judge(p, output, playing, held);
                used.UnionWith(o.Leaves.Select(l => l.Id).Where(id => p.FindMedia(id) is not null));
                judged.AddRange(o.Leaves.Select(l => string.Create(CultureInfo.InvariantCulture, $"{number} {output.Id} {l.Id} {l.Verdict}")));
                if (o.Refused.Length > 0)
                {
                    notes.Add((output, o.Refused, true, number));
                    continue;
                }
                notes.AddRange(o.Leaves.Where(l => l.Verdict != ExportVerdict.In).Select(l => (output, $"{l.Name} {l.Words}", l.Verdict == ExportVerdict.Out, number)));
                judged.AddRange(o.Written.Select(w => string.Create(CultureInfo.InvariantCulture, $"{number} {output.Id} has {w} in it")));
                moves |= Judge(p, output, last, held).Moves;
                made.Add(output);
            }
            used.UnionWith(run.Items.Where(x => x.Item.Source.Kind == SourceKind.Media).Select(x => x.Item.Source.Id));
            if (made.Count == 0)
            {
                skipped.Add(new ExportSetSkipped(number, run.Items[0].Item.Id, run.Items[0].Item.Label));
                continue;
            }
            var told = run.End == RunEnd.UntilTold ? moves ? untilTold : StillSeconds : 0;
            var toldNs = (long)(told * Second);
            runs.Add(new ExportSetPlan.Run(number, run, toldNs, ExportPlan.Frames(run, rate, toldNs), RunWords(run, !moves, untilTold), made.ToImmutable(), moves));
        }
        ImmutableArray<ExportSetNote> without =
        [
            .. outputs.Where(o => !o.Enabled).Select(o => new ExportSetNote(o.Id, o.Name, "it is off", true, [])),
            .. notes.GroupBy(n => (n.Output, n.Words, n.Out)).Select(g => (g.Key, Runs: g.Select(n => n.Run).Distinct().ToImmutableArray()))
                .Select(g => new ExportSetNote(g.Key.Output.Id, g.Key.Output.Name, g.Key.Words, g.Key.Out, g.Runs.Length == all.Length ? [] : g.Runs)),
        ];
        var refused = runs.Count == 0 ? $"no output has a file of {list.Name}: " + LeftOut(without)
            : "";
        return new ExportSetPlan(list, runs.ToImmutable(), without, refused, [.. used], [.. judged]) { Skipped = skipped.ToImmutable() };
    }

    /// <summary>What is in no file of a set, each reason once with the outputs it is of.</summary>
    public static string LeftOut(IEnumerable<ExportSetNote> notes) =>
        string.Join("; ", notes.Where(n => n.Out).GroupBy(n => n.Words, StringComparer.Ordinal).Select(g => $"{string.Join(", ", g.Select(n => n.OutputName).Distinct())}: {g.Key}"));

    public static string NoFormat(string said) => $"{said} files are not made on this node: TO {string.Join(" or TO ", ExportFormat.All.Select(f => f.Id))}";

    /// <summary>Why a set's files cannot be of a kind: every output of it that the kind has no file of, by name; "" when there is none.</summary>
    public static string Refused(ExportSetPlan plan, ExportFormat format, FrameRate rate)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(format);
        return string.Join("; ", plan.Outputs.Select(o => (o.Name, Words: format.Refusal(o.Width, o.Height, rate))).Where(o => o.Words.Length > 0).Select(o => $"{o.Name}: {o.Words}"));
    }

    /// <summary>EXPORT CHECK's word of the set, so what EXPORT SHOW would refuse, leave out and take is known before anybody asks for it.</summary>
    private static void WriteSet(Utf8JsonWriter w, Project p, ExportSetPlan plan, Func<ExportFormat, string>? refusal)
    {
        var rate = RateOf(p);
        w.WriteStartObject();
        w.WriteString("line", ShowLine(plan.List.Id, UntilToldSeconds, ExportFormat.Av1.Id));
        w.WriteString("refused", plan.Refused);
        w.WriteNumber("runs", plan.Runs.Length);
        w.WriteNumber("outputs", plan.Outputs.Length);
        w.WriteNumber("files", plan.Runs.Sum(r => r.Outputs.Length));
        w.WriteNumber("seconds", Math.Round(plan.Runs.Sum(r => rate.TimeOf(r.Frames) / (double)Second), 3));
        w.WriteNumber("untilTold", UntilToldSeconds);
        w.WriteStartArray("without");
        foreach (var note in plan.Without)
        {
            w.WriteStartObject();
            w.WriteString("id", note.Output);
            w.WriteString("name", note.OutputName);
            w.WriteBoolean("out", note.Out);
            w.WriteString("words", note.Words);
            w.WriteStartArray("runs");
            foreach (var run in note.Runs)
                w.WriteNumberValue(run);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("formats");
        foreach (var format in ExportFormat.All)
        {
            w.WriteStartObject();
            w.WriteString("id", format.Id);
            w.WriteString("refused", refusal?.Invoke(format) is { Length: > 0 } none ? none : Refused(plan, format, rate));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        // What a reader needs to say a set's length and size for any UNTIL-TOLD, without judging the show again.
        w.WriteStartArray("cues");
        foreach (var run in plan.Runs)
        {
            w.WriteStartObject();
            w.WriteNumber("run", run.Number);
            w.WriteString("from", run.Of.Items[0].Item.Id);
            w.WriteNumber("seconds", Math.Round(rate.TimeOf(run.Frames) / (double)Second, 3));
            w.WriteBoolean("waits", run.Of.End == RunEnd.UntilTold && run.Moves);
            w.WriteNumber("lead", Math.Round(run.Of.EndNs / (double)Second, 3));
            w.WriteStartArray("outputs");
            foreach (var output in run.Outputs)
                w.WriteStringValue(output.Id);
            w.WriteEndArray();
            w.WriteString("sound", run.Of.Items.Any(i => ExportPlan.Heard(p, i.Item) is not null) ? run.Outputs[0].Id : "");
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }
}
