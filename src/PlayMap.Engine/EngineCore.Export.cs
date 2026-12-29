using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Bus;
using PlayMap.Core.Export;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine.Export;
using PlayMap.Engine.Host;
using PlayMap.Media;
using PlayMap.Render.Effects;

namespace PlayMap.Engine;

public sealed partial class EngineCore
{
    private const long ExportSecond = 1_000_000_000;

    /// <summary>How long an output is exported as it stands, and a picture on which nothing moves.</summary>
    private const int AsItStandsSeconds = 60, StillSeconds = 10;

    /// <summary>The longest a person may ask for.</summary>
    private const double MostSeconds = 86_400;

    partial void RouteExport(VerbRoutes routes)
    {
        routes.OffLane("EXPORT CHECK", c => Task.FromResult(ExportCheck(c)));
        routes.OffLane("EXPORT OUTPUT", c => Task.FromResult(ExportOneOutput(c)));
        routes.OffLane("EXPORT JOBS", c => Task.FromResult(ExportJobs(c)));
        routes.OffLane("EXPORT CANCEL", ExportCancelAsync);
    }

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
            (list, var refused) = ExportList(p, c.Args[0]);
            if (refused is not null)
                return CommandReply.Fail(refused);
        }
        var rate = ExportRate(p);
        long Length(string mediaId) => p.FindMedia(mediaId)?.Info.DurationNs ?? 0;
        ImmutableArray<ExportRun> runs = list is null ? [] : ExportPlan.Runs(list, Length);
        var together = runs.Select(r => ExportPlan.Together(p, r, Length)).ToList();
        // Every item that plays in any of the runs, by its playlist.
        var playing = Playing(together.SelectMany(t => t).Select(r => (r.List, r.Items)));
        var outputs = p.Outputs.Select(o => (Judged: JudgeExport(p, o, playing), Off: !o.Enabled)).ToList();
        string Refused((ExportOutput Judged, bool Off) o) => o.Off ? "it is off" : NoFile(o.Judged, list);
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

    /// <summary>The output's file is a frozen copy of the show as it is now, drawn by a worker process: this line reads the published project off
    /// the lane, takes the job into the queue and answers accepted.</summary>
    private CommandReply ExportOneOutput(VerbCall c)
    {
        if (Services.Export is not { } service)
            return CommandReply.Fail("exports are not made on this node");
        string? playlist = null, from = null, told = null, to = null;
        for (var i = 1; i < c.Args.Count; i += 2)
        {
            var value = i + 1 < c.Args.Count ? c.Args[i + 1] : null;
            switch (c.Args[i].ToUpperInvariant())
            {
                case "PLAYLIST" when playlist is null && value is not null:
                    playlist = value;
                    break;
                case "FROM" when from is null && value is not null:
                    from = value;
                    break;
                case "SECONDS" when told is null && value is not null:
                    told = value;
                    break;
                case "TO" when to is null && value is not null:
                    to = value;
                    break;
                default:
                    return CommandReply.Fail("syntax: " + c.Spec.Syntax);
            }
        }
        if (c.Args.Count == 0 || (from is not null && playlist is null))
            return CommandReply.Fail("syntax: " + c.Spec.Syntax);
        if (to is not null && !to.Equals("hap-q", StringComparison.OrdinalIgnoreCase))
            return CommandReply.Fail($"{to} files are not made on this node: TO hap-q");
        var seconds = 0.0;
        if (told is not null && !(double.TryParse(told, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds) && seconds is >= 0.001 and <= MostSeconds))
            return CommandReply.Fail(string.Create(CultureInfo.InvariantCulture, $"SECONDS is a number up to {MostSeconds}, not {told}"));
        if (OwnsDraft(c.Session))
            return CommandReply.Fail("a file is made of the live show, not of a blind draft — BLIND COMMIT or BLIND DISCARD first");
        if (ProjectFolderForFiles is not { } folder)
            return CommandReply.Fail($"save the show first: its files go to the {ExportService.FolderName} folder beside it");

        var p = Store.Project;
        var output = p.FindOutput(c.Args[0]) ?? p.Outputs.FirstOrDefault(o => o.Name.Equals(c.Args[0], StringComparison.OrdinalIgnoreCase));
        if (output is null)
            return CommandReply.Fail($"no output '{c.Args[0]}'");
        if (!output.Enabled)
            return CommandReply.Fail($"{output.Name}: it is off");
        var rate = ExportRate(p);
        Playlist? list = null;
        ImmutableArray<ExportRun> together = [];
        if (playlist is not null)
        {
            (list, var refused) = ExportList(p, playlist);
            if (list is null)
                return CommandReply.Fail(refused!);
            var first = from is null ? 0 : Array.FindIndex([.. list.Items], i => i.Id == from);
            if (first < 0)
                first = Array.FindIndex([.. list.Items], i => i.Label.Equals(from, StringComparison.OrdinalIgnoreCase));
            if (first < 0)
                return CommandReply.Fail($"{list.Name} has no item '{from}'");
            long Length(string mediaId) => p.FindMedia(mediaId)?.Info.DurationNs ?? 0;
            together = ExportPlan.Together(p, ExportPlan.Run(list, first, Length), Length);
        }
        var judged = JudgeExport(p, output, Playing(together.Select(r => (r.List, r.Items))));
        if (NoFile(judged, list) is { Length: > 0 } none)
            return CommandReply.Fail($"{output.Name}: {none}");

        var run = together.FirstOrDefault();
        if (run is null)
            seconds = told is null ? AsItStandsSeconds : seconds;
        else if (run.End != RunEnd.UntilTold)
        {
            if (told is not null)
                return CommandReply.Fail($"the run {RunWords(run, false)}: SECONDS is for one that plays until told");
        }
        else if (told is null)
        {
            if (!Still(p, [output], together))
                return CommandReply.Fail(RunWords(run, false));
            seconds = StillSeconds;
        }
        var toldNs = (long)(seconds * ExportSecond);
        var frames = run is null ? ExportPlan.Frames(rate, toldNs) : ExportPlan.Frames(run, rate, toldNs);
        var item = run?.Items[0].Item;
        var line = "EXPORT OUTPUT " + WireGrammar.Quote(output.Id) + (run is null ? "" : $" PLAYLIST {WireGrammar.Quote(run.List.Id)} FROM {WireGrammar.Quote(item!.Id)}")
            + (told is null ? "" : string.Create(CultureInfo.InvariantCulture, $" SECONDS {seconds}"));
        var id = service.Add(new ExportAsk(
            new ExportRequest(Core.Model.ProjectJson.Serialize(ExportRequest.Freeze(p, [output.Id], Services.Quarantine.Hashes)), folder, Services.Settings.NodeId,
                ExportFiles(p, folder), [.. together.Select(r => new ExportStart(r.List.Id, r.First))], [output.Id], rate),
            frames, output.Name + (run is null ? "" : $", {run.List.Name} from {item!.Label}"), line, folder,
            string.Join('-', new[] { output.Name, run?.List.Name, item?.Label }.OfType<string>().Select(FileWord))));
        c.AfterRow(() => service.Release(id));
        var left = string.Join("; ", judged.Leaves.Where(l => l.Verdict != ExportVerdict.In).Select(l => $"{l.Name} {l.Words}"));
        var length = (rate.TimeOf(frames) / (double)ExportSecond).ToString("0.###", CultureInfo.InvariantCulture);
        return CommandReply.Success(JsonOut(w =>
        {
            w.WriteStartObject();
            w.WriteString("stage", "accepted");
            w.WriteString("job", id);
            w.WriteNumber("frames", frames);
            w.WriteString("without", left);
            w.WriteEndObject();
        }), $"exporting {output.Name}: {length} s, {frames} frames{(left.Length > 0 ? " — " + left : "")}") with { Applied = false };
    }

    /// <summary>The library's files as this node plays them, each where it is on this machine; one that is not there fails its job by name.</summary>
    private ImmutableArray<MediaItem> ExportFiles(Project p, string folder)
    {
        var formats = (Services.Media as MediaBackend)?.Formats ?? BlockFormats.Bc1 | BlockFormats.Bc3 | BlockFormats.Bc4;
        string? Kept(string hash) => Services.Media?.PathForHash(hash);
        return
        [
            .. p.Media.Where(m => m.Kind is MediaKind.Video or MediaKind.Image or MediaKind.ImageSequence)
                .Select(m => VersionChoice.Played(m, formats, h => Kept(h) is not null))
                .Select(m => m with { Location = Kept(m.ContentHash) ?? MediaLibrary.ResolvePath(m, folder) }),
        ];
    }

    /// <summary>A name as part of a file's: letters and digits, and a dash for anything else.</summary>
    private static string FileWord(string name)
    {
        var word = string.Concat(name.Take(40).Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-');
        return word.Length > 0 ? word : "x";
    }

    private CommandReply ExportJobs(VerbCall c)
    {
        if (c.Args.Count > 0)
            return CommandReply.Fail("syntax: " + c.Spec.Syntax);
        if (Services.Export is not { } service)
            return CommandReply.Fail("exports are not made on this node");
        var view = service.View;
        var open = view.Jobs.Count(j => !ExportStates.IsOver(j.State));
        return CommandReply.Success(JsonOut(w => WriteExport(w, view)), open == 0 ? "no export is asked for" : $"{open} export{(open == 1 ? "" : "s")}: {view.Words}");
    }

    private async Task<CommandReply> ExportCancelAsync(VerbCall c)
    {
        if (c.Args.Count > 1)
            return CommandReply.Fail("syntax: " + c.Spec.Syntax);
        if (Services.Export is not { } service)
            return CommandReply.Fail("exports are not made on this node");
        var id = c.Args.Count == 0 || c.Args[0].Equals("ALL", StringComparison.OrdinalIgnoreCase) ? null : c.Args[0];
        var (names, over) = await service.CancelAsync(id);
        if (names.IsEmpty)
            return CommandReply.Fail(id is null ? "no export is asked for" : $"no export '{id}' is asked for or has failed");
        return over ? CommandReply.Success(null, "cancelled " + string.Join("; ", names))
            : CommandReply.Success(null, "cancelling " + string.Join("; ", names) + ": its worker was killed and has not gone yet") with { Applied = false };
    }

    /// <summary>A core without the part says nothing of exports.</summary>
    partial void StateExport(Utf8JsonWriter w)
    {
        if (Services.Export is not { } service)
            return;
        w.WritePropertyName("export");
        WriteExport(w, service.View);
    }

    private static void WriteExport(Utf8JsonWriter w, ExportView v)
    {
        w.WriteStartObject();
        w.WriteString("state", v.State);
        w.WriteString("words", v.Words);
        var now = v.Job;
        w.WriteString("job", now?.Id ?? "");
        w.WriteString("name", now?.Name ?? "");
        w.WriteNumber("frames", now?.Frames ?? 0);
        w.WriteNumber("of", now?.Of ?? 0);
        w.WriteNumber("fps", now?.Fps ?? 0);
        WriteLeft(now);
        w.WriteStartArray("jobs");
        foreach (var j in v.Jobs)
        {
            w.WriteStartObject();
            w.WriteString("id", j.Id);
            w.WriteString("name", j.Name);
            w.WriteString("line", j.Line);
            w.WriteString("state", j.State);
            w.WriteString("words", j.Words);
            w.WriteNumber("frames", j.Frames);
            w.WriteNumber("of", j.Of);
            w.WriteNumber("fps", j.Fps);
            WriteLeft(j);
            w.WriteString("file", j.File);
            w.WriteString("note", j.Note);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();

        void WriteLeft(ExportJobView? j)
        {
            if (j?.LeftS is { } left)
                w.WriteNumber("leftS", left);
            else
                w.WriteNull("leftS");
        }
    }

    partial void ContextExport(List<ContextItem> items, List<ContextLink> links)
    {
        if (Services.Export?.View is not { } view)
            return;
        if (view.Failures.FirstOrDefault() is { } failed)
            items.Add(new ContextItem("export", "export", "Export", Light.Red, $"{failed.Name}: {failed.Words}"));
        else if (view.Job is { } job)
            items.Add(new ContextItem("export", "export", "Export", Light.Green, $"{job.Name}: {view.Words}"));
    }

    private static (Playlist? List, string? Refused) ExportList(Project p, string name)
    {
        var list = p.FindPlaylist(name) ?? p.Playlists.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return list is null ? (null, $"no playlist '{name}'") : list.Items.IsEmpty ? (null, $"{list.Name} has no items") : (list, null);
    }

    /// <summary>The rate the outputs are drawn at, and the renderer's own fallback.</summary>
    private static FrameRate ExportRate(Project p) => FrameRate.TryParse(p.Settings.FrameRate, out var set) && set.IsValid ? set : FrameRate.Fps60;

    /// <summary>Why an output that is on has no file; "" when it has one.</summary>
    private static string NoFile(ExportOutput judged, Playlist? list) =>
        judged.Refused.Length > 0 ? judged.Refused : list is not null && !judged.Plays ? $"it does not show {list.Name}" : "";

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
