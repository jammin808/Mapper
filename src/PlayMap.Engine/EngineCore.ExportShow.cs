using System.Collections.Immutable;
using System.Globalization;
using PlayMap.Core.Export;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;
using PlayMap.Engine.Export;
using PlayMap.Engine.Host;
using PlayMap.Media;

namespace PlayMap.Engine;

public sealed partial class EngineCore
{
    // With the time, the numbers and the ending, a set's file is at most 130 characters from its show's folder.
    private const int MostOfAFolder = 41, MostOfAFile = 43;

    /// <summary>The show's backup files: every output's of every run of a playlist, one job, whose folder takes its name once all of it is made.</summary>
    private CommandReply ExportShow(VerbCall c)
    {
        if (Services.Export is not { } service)
            return CommandReply.Fail("exports are not made on this node");
        string? told = null, to = null;
        for (var i = 1; i < c.Args.Count; i += 2)
        {
            var value = i + 1 < c.Args.Count ? c.Args[i + 1] : null;
            switch (c.Args[i].ToUpperInvariant())
            {
                case "UNTIL-TOLD" when told is null && value is not null:
                    told = value;
                    break;
                case "TO" when to is null && value is not null:
                    to = value;
                    break;
                default:
                    return CommandReply.Fail("syntax: " + c.Spec.Syntax);
            }
        }
        if (c.Args.Count == 0)
            return CommandReply.Fail("syntax: " + c.Spec.Syntax);
        if (ExportFormat.Find(to ?? ExportFormat.Av1.Id) is not { } format)
            return CommandReply.Fail(ExportReport.NoFormat(to!));
        double seconds = ExportReport.UntilToldSeconds;
        if (told is not null && !TryExportSeconds(told, out seconds))
            return CommandReply.Fail(string.Create(CultureInfo.InvariantCulture, $"UNTIL-TOLD is more than 0 and at most {MostSeconds} seconds, not {told}"));
        if (OwnsDraft(c.Session))
            return CommandReply.Fail(ExportReport.OfADraft);
        if (ProjectFolderForFiles is not { } folder)
            return CommandReply.Fail(ExportReport.NoPlace);
        var p = Store.Project;
        var (list, refused) = ExportReport.ListOf(p, c.Args[0]);
        if (list is null)
            return CommandReply.Fail(refused!);
        if (service.Refusal(format) is { Length: > 0 } without)
            return CommandReply.Fail(without);
        var held = Services.Quarantine.Hashes;
        var plan = ExportReport.Set(p, list, seconds, held);
        var rate = ExportReport.RateOf(p);
        if (plan.Refused.Length > 0)
            return CommandReply.Fail(plan.Refused);
        if (ExportReport.Refused(plan, format, rate) is { Length: > 0 } sides)
            return CommandReply.Fail(sides);

        var media = ExportFiles(p, folder);
        // The runs share one text of the show where they draw the same outputs: a show of many cues is held once.
        var shows = new Dictionary<string, string>(StringComparer.Ordinal);
        var parts = ImmutableArray.CreateBuilder<ExportPart>();
        var files = ImmutableArray.CreateBuilder<ExportSetFile>();
        var digits = plan.Runs[^1].Number >= 100 ? "000" : "00";
        foreach (var run in plan.Runs)
        {
            ImmutableArray<string> ids = [.. run.Outputs.Select(o => o.Id)];
            var key = string.Join('\n', ids);
            if (!shows.TryGetValue(key, out var show))
                shows[key] = show = Core.Model.ProjectJson.Serialize(ExportRequest.Freeze(p, ids, held));
            var sound = ExportPlan.Sound(p, run.Of, rate.TimeOf(run.Frames), m => SoundFile(m, folder));
            var number = run.Number.ToString(digits, CultureInfo.InvariantCulture);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var mine = ImmutableArray.CreateBuilder<string>();
            foreach (var output in run.Outputs)
            {
                var name = $"{number}-{FileWords(MostOfAFile, run.Of.Items[0].Item.Label, output.Name)}";
                var free = name;
                for (var n = 2; !names.Add(free); n++)
                    free = string.Create(CultureInfo.InvariantCulture, $"{name}-{n}");
                files.Add(new ExportSetFile(free + format.Ending, output.Id, output.Name, run.Number, run.Frames, mine.Count == 0 && !sound.IsEmpty, 0, "", ""));
                mine.Add(free + format.Ending);
            }
            parts.Add(new ExportPart(new ExportRequest(show, folder, Services.Settings.NodeId, media, [new ExportStart(list.Id, run.Of.First)], ids, rate) { Sound = sound },
                run.Frames, mine.ToImmutable()));
        }
        var set = new ExportSetAsk(p, plan, parts.ToImmutable(), files.ToImmutable(),
            ExportInputs(p, plan.Used, folder), rate.ToString(), seconds, [.. ExportJudge.NotInFiles(p, [list])], Path.GetFileName(ProjectPath) ?? "");
        var line = ExportReport.ShowLine(list.Id, seconds, format.Id);
        var (id, open) = service.Add(new ExportAsk(set.Parts[0].Request, set.Parts.Sum(x => x.Frames), $"backup files of {list.Name}", line, folder,
            FileWords(MostOfAFolder, p.Name, list.Name)) { Format = format, Set = set });
        if (id is null)
            return CommandReply.Fail(open);
        c.AfterRow(() => service.Release(id));
        var length = set.Parts.Sum(x => rate.TimeOf(x.Frames) / (double)ExportSecond);
        var outputs = plan.Outputs.Length;
        var left = ExportReport.LeftOut(plan.Without);
        return CommandReply.Success(JsonOut(w =>
        {
            w.WriteStartObject();
            w.WriteString("stage", "accepted");
            w.WriteString("job", id);
            w.WriteNumber("runs", plan.Runs.Length);
            w.WriteNumber("outputs", outputs);
            w.WriteNumber("files", files.Count);
            w.WriteNumber("frames", set.Parts.Sum(x => x.Frames));
            w.WriteNumber("seconds", Math.Round(length, 3));
            w.WriteString("without", left);
            w.WriteBoolean("sound", files.Any(f => f.Sound));
            w.WriteEndObject();
        }), string.Create(CultureInfo.InvariantCulture,
            $"making the backup files of {list.Name}: {plan.Runs.Length} run{(plan.Runs.Length == 1 ? "" : "s")} on {outputs} output{(outputs == 1 ? "" : "s")}, {files.Count} file{(files.Count == 1 ? "" : "s")}, {length:0.###} s")
            + (left.Length > 0 ? " — " + left : "")) with { Applied = false };
    }

    private static bool TryExportSeconds(string said, out double seconds) =>
        double.TryParse(said, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds) && seconds is >= 0.001 and <= MostSeconds;

    /// <summary>The files a set is drawn from, each where this node has it: the library's, and beside each the version that plays in its place, where one does,
    /// for its sound is the first one's and its picture the other's; the meshes its surfaces are on; and its outputs' measured maps.</summary>
    internal ImmutableArray<ExportInput> ExportInputs(Project p, ImmutableHashSet<string> used, string folder)
    {
        string At(string path) => Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(folder, path));
        IEnumerable<ExportInput> Of(MediaItem m)
        {
            yield return new ExportInput(m.Id, BareName(m.Location), LibraryFile(m, folder), StampPart.Media, m.Kind == MediaKind.ImageSequence);
            if (PlayedVersion(m) is { } version)
                yield return new ExportInput(m.Id + " version", BareName(m.Location) + "'s version", version, StampPart.Media);
        }
        return
        [
            .. p.Media.Where(m => m.IsFile && used.Contains(m.Id)).SelectMany(Of),
            .. p.Stage.Meshes.Where(m => m.Origin != MeshOrigin.Primitive && m.Path.Length > 0 && p.Stage.Surfaces.Any(s => s.Visible && s.MeshId == m.Id))
                .Select(m => new ExportInput(m.Id, BareName(m.Path), At(m.Path), StampPart.Calibration)),
            .. p.Outputs.Where(o => o.Enabled && o.Measured is not null)
                .SelectMany(o => new[] { (Id: o.Id + " warp", o.Measured!.Warp?.File), (Id: o.Id + " blend", o.Measured.Blend?.File) })
                .Where(f => f.File is { Length: > 0 }).Select(f => new ExportInput(f.Id, BareName(f.File!), At(f.File!), StampPart.Calibration)),
        ];
    }

    /// <summary>The file of the version this node draws an item from, by the rule <see cref="ExportFiles"/> gives a worker its files by; null where the source
    /// plays.</summary>
    private string? PlayedVersion(MediaItem media)
    {
        if (media.Kind is not (MediaKind.Video or MediaKind.Image or MediaKind.ImageSequence))
            return null;
        var formats = (Services.Media as MediaBackend)?.Formats ?? BlockFormats.Bc1 | BlockFormats.Bc3 | BlockFormats.Bc4;
        var played = VersionChoice.Played(media, formats, h => Services.Media?.PathForHash(h) is not null);
        return ReferenceEquals(played, media) ? null : Services.Media?.PathForHash(played.ContentHash);
    }

    /// <summary>A place's last name, whichever system's it is: a show may come from the other.</summary>
    private static string BareName(string path)
    {
        var place = path.TrimEnd('/', '\\');
        return place[(place.LastIndexOfAny(['/', '\\']) + 1)..];
    }

    /// <summary>A library item's own file, else the version this node plays in its place; where neither is, the place its own would be.</summary>
    private string LibraryFile(MediaItem media, string folder)
    {
        var node = Services.Media as MediaBackend;
        string? Kept(string hash) => Services.Media?.PathForHash(hash) ?? (node?.Packages.TryFind(hash, out var packaged) == true ? packaged : null);
        if (Kept(media.ContentHash) is { } stored)
            return stored;
        var path = MediaLibrary.ResolvePath(media, folder);
        if (Path.Exists(path) || media.Kind == MediaKind.ImageSequence)
            return path;
        var played = VersionChoice.Played(media, node?.Formats ?? BlockFormats.Bc1 | BlockFormats.Bc3 | BlockFormats.Bc4, h => Kept(h) is not null);
        return ReferenceEquals(played, media) ? path : Kept(played.ContentHash) ?? path;
    }
}
