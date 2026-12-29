using System.Collections.Immutable;
using System.Globalization;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Render.Effects;

namespace PlayMap.Engine.Export;

/// <summary>What a show's outputs would be as files, read from the project alone: EXPORT CHECK's answer on a node and on the desk's demo, and
/// the rules EXPORT OUTPUT takes its job by.</summary>
public static class ExportReport
{
    private const long Second = 1_000_000_000;

    /// <summary>How long an output is exported as it stands, and a picture on which nothing moves.</summary>
    public const int AsItStandsSeconds = 60, StillSeconds = 10;

    /// <summary>The answer as JSON, and as words: the list's runs, or the outputs as they stand with none.</summary>
    /// <param name="held">The effects this node keeps off the air, by the hash of their source.</param>
    /// <param name="onTheAir">What a person has on the air now over the show.</param>
    public static (string Json, string Words) Check(Project p, Playlist? list, IReadOnlySet<string> held, IEnumerable<string> onTheAir)
    {
        ArgumentNullException.ThrowIfNull(p);
        var rate = RateOf(p);
        long Length(string mediaId) => p.FindMedia(mediaId)?.Info.DurationNs ?? 0;
        ImmutableArray<ExportRun> runs = list is null ? [] : ExportPlan.Runs(list, Length);
        var together = runs.Select(r => ExportPlan.Together(p, r, Length)).ToList();
        // What each run's file has of each output, both in their own order.
        var each = together.Select(t => Playing(t.Select(r => (r.List, r.Items)))).Select(items => p.Outputs.Select(o => Judge(p, o, items, held)).ToList()).ToList();
        // Every item that plays in any of the runs, by its playlist.
        var playing = Playing(together.SelectMany(t => t).Select(r => (r.List, r.Items)));
        var outputs = p.Outputs.Select(o => (Judged: Judge(p, o, playing, held), Off: !o.Enabled)).ToList();
        string Refused((ExportOutput Judged, bool Off) o) => o.Off ? "it is off" : NoFile(o.Judged, list);
        var files = outputs.Where(o => Refused(o).Length == 0).Select(o => o.Judged.Output).ToList();
        // What is held with a difference or left out, once for each output, with the runs it is of; as the outputs stand there is no run.
        var notes = outputs.Select((o, k) => list is null
            ? o.Judged.Leaves.Where(l => l.Verdict != ExportVerdict.In).Select(l => (Leaf: l, Runs: Enumerable.Empty<string>())).ToList()
            : [.. each.SelectMany((judged, i) => judged[k].Leaves.Where(l => l.Verdict != ExportVerdict.In).Select(l => (Leaf: l with { Picture = false }, From: runs[i].Items[0].Item.Id)))
                .GroupBy(n => n.Leaf, n => n.From).Select(g => (g.Key, (IEnumerable<string>)g))]).ToList();
        var noted = notes.Sum(n => n.Count);
        var known = 0.0;
        var untold = 0;

        var payload = EngineCore.JsonOut(w =>
        {
            w.WriteStartObject();
            if (list is null)
                w.WriteNull("playlist");
            else
                w.WriteString("playlist", list.Id);
            w.WriteString("rate", rate.ToString());
            w.WriteStartArray("runs");
            if (list is null)
            {
                w.WriteStartObject();
                w.WriteNumber("seconds", AsItStandsSeconds);
                w.WriteNumber("frames", ExportPlan.Frames(rate, AsItStandsSeconds * Second));
                w.WriteString("ends", "told");
                w.WriteNumber("lead", 0);
                w.WriteString("words", $"each output as it stands, {AsItStandsSeconds} s unless SECONDS says other");
                w.WriteEndObject();
                known = AsItStandsSeconds;
            }
            for (var i = 0; i < runs.Length; i++)
            {
                var run = runs[i];
                var still = run.End == RunEnd.UntilTold && Still(p, files, together[i], held);
                var ends = run.End != RunEnd.UntilTold || still;
                var seconds = (run.EndNs + (still ? StillSeconds * Second : 0)) / (double)Second;
                known += ends ? seconds : 0;
                untold += ends ? 0 : 1;
                w.WriteStartObject();
                w.WriteString("from", run.Items[0].Item.Id);
                w.WriteStartArray("items");
                foreach (var item in run.Items)
                    w.WriteStringValue(item.Item.Id);
                w.WriteEndArray();
                w.WriteStartArray("with");
                foreach (var other in together[i].Skip(1))
                    w.WriteStringValue(other.List.Id);
                w.WriteEndArray();
                if (ends)
                {
                    w.WriteNumber("seconds", Math.Round(seconds, 3));
                    w.WriteNumber("frames", ExportPlan.Frames(run, rate, StillSeconds * Second));
                }
                else
                {
                    w.WriteNull("seconds");
                    w.WriteNull("frames");
                }
                w.WriteString("ends", run.End switch { RunEnd.Holds => "holds", RunEnd.Black => "black", RunEnd.Loops => "loops", _ => "told" });
                if (run.End == RunEnd.UntilTold)
                    w.WriteNumber("lead", Math.Round(run.EndNs / (double)Second, 3));
                w.WriteString("words", RunWords(run, still));
                w.WriteStartArray("without");
                foreach (var o in each[i].Where((o, k) => o.Refused.Length > 0 && Refused(outputs[k]).Length == 0))
                {
                    w.WriteStartObject();
                    w.WriteString("id", o.Output.Id);
                    w.WriteString("words", o.Refused);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("outputs");
            foreach (var (o, said) in outputs.Zip(notes))
            {
                w.WriteStartObject();
                w.WriteString("id", o.Judged.Output.Id);
                w.WriteString("name", o.Judged.Output.Name);
                w.WriteString("refused", Refused(o));
                w.WriteStartArray("notes");
                foreach (var (leaf, of) in said)
                {
                    w.WriteStartObject();
                    w.WriteString("id", leaf.Id);
                    w.WriteString("name", leaf.Name);
                    w.WriteBoolean("out", leaf.Verdict == ExportVerdict.Out);
                    w.WriteString("words", $"{leaf.Name} {leaf.Words}");
                    w.WriteStartArray("runs");
                    foreach (var from in of)
                        w.WriteStringValue(from);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("notInFiles");
            foreach (var line in ExportJudge.NotInFiles(p, together.SelectMany(t => t).Select(r => r.List).DistinctBy(l => l.Id)).Concat(onTheAir))
                w.WriteStringValue(line);
            w.WriteEndArray();
            w.WriteEndObject();
        });
        var length = known.ToString("0.###", CultureInfo.InvariantCulture) + " s" + (untold == 0 ? "" : $" and {untold} until told, which needs SECONDS");
        return (payload,
            $"{(list is null ? "as it stands" : $"{list.Name}: {runs.Length} run{(runs.Length == 1 ? "" : "s")}")}, {length}; {files.Count} of {outputs.Count} outputs can be exported, {noted} note{(noted == 1 ? "" : "s")}");
    }

    public static (Playlist? List, string? Refused) ListOf(Project p, string name)
    {
        var list = p.FindPlaylist(name) ?? p.Playlists.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return list is null ? (null, $"no playlist '{name}'") : list.Items.IsEmpty ? (null, $"{list.Name} has no items") : (list, null);
    }

    /// <summary>The rate the outputs are drawn at, and the renderer's own fallback.</summary>
    public static FrameRate RateOf(Project p) => FrameRate.TryParse(p.Settings.FrameRate, out var set) && set.IsValid ? set : FrameRate.Fps60;

    /// <summary>Why an output that is on has no file; "" when it has one.</summary>
    public static string NoFile(ExportOutput judged, Playlist? list) =>
        judged.Refused.Length > 0 ? judged.Refused : list is not null && !judged.Plays ? $"it does not show {list.Name}" : "";

    public static Dictionary<string, ImmutableArray<PlaylistItem>> Playing(IEnumerable<(Playlist List, ImmutableArray<RunItem> Items)> runs) =>
        runs.GroupBy(r => r.List.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.SelectMany(r => r.Items).Select(i => i.Item).DistinctBy(i => i.Id).ToImmutableArray(), StringComparer.Ordinal);

    public static ExportOutput Judge(Project p, Output output, IReadOnlyDictionary<string, ImmutableArray<PlaylistItem>> playing, IReadOnlySet<string> held)
    {
        var catalog = FxCatalog.For(p.FxAssets);
        return ExportJudge.Judge(p, output, playing, catalog.Find, kind => catalog.Source(kind) is { } source && held.Contains(source.Hash));
    }

    /// <summary>True when outputs show the run and nothing moves on any of them once the run's last item is alone on the air; a list beside it that goes round
    /// keeps all its items.</summary>
    public static bool Still(Project p, IEnumerable<Output> outputs, ImmutableArray<ExportRun> together, IReadOnlySet<string> held)
    {
        var last = Playing(together.Select(r => (r.List, r.End == RunEnd.Loops ? r.Items : [r.Items[^1]])));
        var shown = outputs.Select(o => Judge(p, o, last, held)).Where(o => o.Plays).ToList();
        return shown.Count > 0 && !shown.Any(o => o.Moves);
    }

    public static string RunWords(ExportRun run, bool still)
    {
        var last = run.Items[^1].Item.Label;
        var ends = run.End switch
        {
            RunEnd.Holds => $"holds {last}'s last picture",
            RunEnd.Black => $"stops after {last}, in one black picture",
            RunEnd.Loops => $"goes back to {run.LoopsTo!.Label}: loop this file",
            _ => still ? $"{last} plays until told and nothing on it moves: {StillSeconds} s of it" : $"{last} plays until told: say SECONDS",
        };
        return run.Items[0].Item is { Transition: not TransitionKind.Cut, TransitionNs: > 0 } first
            ? $"{ends}; it cuts to {first.Label}, for the GO's own fade is in no file"
            : ends;
    }
}
