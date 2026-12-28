using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Render.Effects;

namespace PlayMap.Engine;

public sealed partial class EngineCore
{
    private const long ExportSecond = 1_000_000_000;

    /// <summary>How long an output is exported as it stands, and a picture on which nothing moves.</summary>
    private const int AsItStandsSeconds = 60, StillSeconds = 10;

    partial void RouteExport(VerbRoutes routes) => routes.OffLane("EXPORT CHECK", c => Task.FromResult(ExportCheck(c)));

    /// <summary>What the show's outputs would be as files. Read from the published project off the lane, so the show never waits for it;
    /// a blind draft is not in it, for a file is made of the show.</summary>
    private CommandReply ExportCheck(VerbCall c)
    {
        if (c.Args.Count > 1)
            return CommandReply.Fail("syntax: " + c.Spec.Syntax);
        var p = Store.Project;
        Playlist? list = null;
        if (c.Args.Count == 1)
        {
            list = p.FindPlaylist(c.Args[0]) ?? p.Playlists.FirstOrDefault(l => l.Name.Equals(c.Args[0], StringComparison.OrdinalIgnoreCase));
            if (list is null)
                return CommandReply.Fail($"no playlist '{c.Args[0]}'");
            if (list.Items.IsEmpty)
                return CommandReply.Fail($"{list.Name} has no items");
        }
        // The rate the outputs are drawn at, and the renderer's own fallback.
        var rate = FrameRate.TryParse(p.Settings.FrameRate, out var set) && set.IsValid ? set : FrameRate.Fps60;
        long Length(string mediaId) => p.FindMedia(mediaId)?.Info.DurationNs ?? 0;
        ImmutableArray<ExportRun> runs = list is null ? [] : ExportPlan.Runs(list, Length);
        var together = runs.Select(r => ExportPlan.Together(p, r, Length)).ToList();
        // Every item that plays in any of the runs, by its playlist.
        var playing = Playing(together.SelectMany(t => t).Select(r => (r.List, r.Items)));
        var outputs = p.Outputs.Select(o => (Judged: JudgeExport(p, o, playing), Off: !o.Enabled)).ToList();
        string Refused((ExportOutput Judged, bool Off) o) => o.Off ? "it is off" : o.Judged.Refused.Length > 0 ? o.Judged.Refused
            : list is not null && !o.Judged.Plays ? $"it does not show {list.Name}" : "";
        var files = outputs.Where(o => Refused(o).Length == 0).Select(o => o.Judged.Output).ToList();
        var notes = outputs.Sum(o => o.Judged.Leaves.Count(l => l.Verdict != ExportVerdict.In));
        var known = 0.0;
        var untold = 0;

        var payload = JsonOut(w =>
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
                w.WriteNumber("frames", ExportPlan.Frames(rate, AsItStandsSeconds * ExportSecond));
                w.WriteString("ends", "told");
                w.WriteString("words", $"each output as it stands, {AsItStandsSeconds} s unless SECONDS says other");
                w.WriteEndObject();
                known = AsItStandsSeconds;
            }
            for (var i = 0; i < runs.Length; i++)
            {
                var run = runs[i];
                var still = run.End == RunEnd.UntilTold && Still(p, files, together[i]);
                var ends = run.End != RunEnd.UntilTold || still;
                var seconds = (run.EndNs + (still ? StillSeconds * ExportSecond : 0)) / (double)ExportSecond;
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
                    w.WriteNumber("frames", ExportPlan.Frames(run, rate, StillSeconds * ExportSecond));
                }
                else
                {
                    w.WriteNull("seconds");
                    w.WriteNull("frames");
                }
                w.WriteString("ends", run.End switch { RunEnd.Holds => "holds", RunEnd.Black => "black", RunEnd.Loops => "loops", _ => "told" });
                w.WriteString("words", RunWords(run, still));
                w.WriteStartArray("without");
                foreach (var o in files.Select(o => JudgeExport(p, o, Playing(together[i].Select(r => (r.List, r.Items))))).Where(o => o.Refused.Length > 0))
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
            foreach (var o in outputs)
            {
                w.WriteStartObject();
                w.WriteString("id", o.Judged.Output.Id);
                w.WriteString("name", o.Judged.Output.Name);
                w.WriteString("refused", Refused(o));
                w.WriteStartArray("notes");
                foreach (var leaf in o.Judged.Leaves.Where(l => l.Verdict != ExportVerdict.In))
                {
                    w.WriteStartObject();
                    w.WriteString("id", leaf.Id);
                    w.WriteString("name", leaf.Name);
                    w.WriteBoolean("out", leaf.Verdict == ExportVerdict.Out);
                    w.WriteString("words", $"{leaf.Name} {leaf.Words}");
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("notInFiles");
            foreach (var line in ExportJudge.NotInFiles(p, together.SelectMany(t => t).Select(r => r.List).DistinctBy(l => l.Id)).Concat(AirNotInFiles()))
                w.WriteStringValue(line);
            w.WriteEndArray();
            w.WriteEndObject();
        });
        var length = known.ToString("0.###", CultureInfo.InvariantCulture) + " s" + (untold == 0 ? "" : $" and {untold} until told, which needs SECONDS");
        return CommandReply.Success(payload,
            $"{(list is null ? "as it stands" : $"{list.Name}: {runs.Length} run{(runs.Length == 1 ? "" : "s")}")}, {length}; {files.Count} of {outputs.Count} outputs can be exported, {notes} note{(notes == 1 ? "" : "s")}");
    }

    private static Dictionary<string, ImmutableArray<PlaylistItem>> Playing(IEnumerable<(Playlist List, ImmutableArray<RunItem> Items)> runs) =>
        runs.GroupBy(r => r.List.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.SelectMany(r => r.Items).Select(i => i.Item).DistinctBy(i => i.Id).ToImmutableArray(), StringComparer.Ordinal);

    private ExportOutput JudgeExport(Project p, Output output, Dictionary<string, ImmutableArray<PlaylistItem>> playing)
    {
        var catalog = FxCatalog.For(p.FxAssets);
        var held = Services.Quarantine.Hashes;
        return ExportJudge.Judge(p, output, playing, catalog.Find, kind => catalog.Source(kind) is { } source && held.Contains(source.Hash));
    }

    /// <summary>True when outputs show the run and nothing moves on any of them once the run's last item is alone on the air; a list beside it that goes round
    /// keeps all its items.</summary>
    private bool Still(Project p, IEnumerable<Output> outputs, ImmutableArray<ExportRun> together)
    {
        var last = Playing(together.Select(r => (r.List, r.End == RunEnd.Loops ? r.Items : [r.Items[^1]])));
        var shown = outputs.Select(o => JudgeExport(p, o, last)).Where(o => o.Plays).ToList();
        return shown.Count > 0 && !shown.Any(o => o.Moves);
    }

    private static string RunWords(ExportRun run, bool still)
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

    /// <summary>What a person has on the air now over the show, one line each: a file is of the show without it.</summary>
    private IEnumerable<string> AirNotInFiles()
    {
        var air = Air;
        var now = LeaderNowNs;
        if (air.Panic is not null)
            yield return "panic: on the air now";
        if (air.EffectiveBlackout)
            yield return "blackout: on the air now";
        if (air.Frozen)
            yield return "freeze: on the air now";
        if (air.Master.At(now) < 1)
            yield return "the grand master: down now";
        if (air.PatternKind is not null)
            yield return "a test pattern: on the air now";
        if (now < air.IdentifyUntilLeaderNs)
            yield return "identify: on the air now";
        if (Content.Sting is { } sting && now < sting.EndLeaderNs)
            yield return $"sting {sting.Preset.Name}: on the air now";
    }
}
