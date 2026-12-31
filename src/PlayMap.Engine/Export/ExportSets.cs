using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Logging;
using PlayMap.Core.Bus;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Media;
using PlayMap.Media.Ffmpeg;

namespace PlayMap.Engine.Export;

/// <summary>The backup files of a playlist as STATE and preflight say them.</summary>
/// <param name="Folder">Their place in the show's folder.</param>
/// <param name="State">"current", "stale", "missing" or "changed" for files that are, "unknown", or "unreadable" for a set.json that is.</param>
/// <param name="Line">The line that makes them again.</param>
public sealed record ExportSetView(string Folder, string Playlist, string Name, long MadeUnixMs, int Files, int Outputs, string State, string Words, string Line)
{
    public Light Light => State == "current" ? Light.Green : Light.Amber;
}

/// <summary>The sets beside the show and what they are worth now: whether their files are there, and whether the show is still the one they
/// were made of. It looks at names, sizes and times; what it knows of a file's bytes is what was read before (<see cref="ExportHashes"/>),
/// and a file nobody has read since it changed is said to be unknown, never current. The export loop's own: nothing else calls it but for
/// <see cref="View"/>.</summary>
internal sealed class ExportSets(ExportHashes hashes, ILogger log)
{
    /// <summary>What an older set is called while it is deleted: no set, and gone by the next export of its playlist.</summary>
    public const string OldEnding = ".old";

    /// <summary>How often the files are looked at with nothing said of them.</summary>
    private const long EveryNs = 60_000_000_000;

    /// <summary>An edit is judged, by what the last look saw, once no other has come for this long: to judge one is to write the whole show out.</summary>
    private const long StillNs = 1_500_000_000;

    /// <summary>One edit after another is judged this often all the same.</summary>
    private const long MostStillNs = 15_000_000_000;

    private const string EditedArmed = "not known to be current: the show was edited while armed, and is looked at again once it is not";

    /// <summary>A set found: <paramref name="Set"/> is null for a set.json that does not read, <paramref name="Fault"/> its words, and <paramref name="Was"/>
    /// what it said while it did.</summary>
    private sealed record Found(string Folder, ExportSet? Set, string Fault, ExportSet? Was = null)
    {
        /// <summary>What is known of it, for its playlist and its line; never for what it is worth.</summary>
        public ExportSet? Known => Set ?? Was;
    }

    /// <summary>A file as it was last seen: its size, -1 when it is not there, and the hash of its bytes, null when nobody has read them.</summary>
    private readonly record struct Seen(long Size, string? Hash);

    private readonly Dictionary<string, Seen> _seen = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Every set read beside this show, by its folder: whose it is stays known when its set.json does not read any more.</summary>
    private readonly Dictionary<string, ExportSet> _known = new(StringComparer.Ordinal);
    private ImmutableArray<Found> _found = [];

    /// <summary>The show the sets were last judged by, and what was said of them then.</summary>
    private Project? _project;
    private ImmutableArray<ExportSetView> _judged = [];

    /// <summary>The same of an armed show that was edited since; default while it was not.</summary>
    private ImmutableArray<ExportSetView> _unjudged;

    /// <summary>An edit that waits to be judged, when it was seen, and when the first of those that wait was.</summary>
    private (Project Project, long SeenNs, long FirstNs)? _edited;

    /// <summary>The show as the stamps read it, once for all its sets.</summary>
    private (Project Project, ExportStampShow Show)? _read;
    private string? _folder, _path;
    private long _looked;
    private volatile Published _view = new([]);

    private sealed record Published(ImmutableArray<ExportSetView> Sets);

    public ImmutableArray<ExportSetView> View => _view.Sets;

    /// <summary>What the last look could not say for want of its bytes.</summary>
    public ImmutableArray<(string Path, bool Sequence)> Unread { get; private set; } = [];

    /// <summary>Looks again, and answers whether what is said of the sets changed.</summary>
    /// <param name="look">Somebody asked, or a set has just landed.</param>
    /// <param name="armed">While the show is armed nothing is looked for, and no edit judged, but for somebody who asked.</param>
    public async Task<bool> StepAsync(EngineCore engine, bool look, bool armed)
    {
        ArgumentNullException.ThrowIfNull(engine);
        var (project, folder, path, now) = (engine.Store.Project, engine.ProjectFolderForFiles, engine.ProjectPath, engine.Services.Mono.NowNs);
        look |= folder != _folder || path != _path || (!armed && !_found.IsEmpty && now - _looked > EveryNs);
        if (!look)
        {
            if (_found.IsEmpty || ReferenceEquals(project, _project))
            {
                _edited = null;
                return Publish(_judged);
            }
            if (armed)
            {
                if (_unjudged.IsDefault)
                    _unjudged = [.. _judged.Select(v => v.State == "current" ? v with { State = "unknown", Words = EditedArmed } : v)];
                return Publish(_unjudged);
            }
            if (_edited is not { } edited || !ReferenceEquals(edited.Project, project))
                _edited = edited = (project, now, _edited?.FirstNs ?? now);
            if (_unjudged.IsDefault && now - edited.SeenNs < StillNs && now - edited.FirstNs < MostStillNs)
                return false;
        }
        if (look)
        {
            if (folder != _folder || path != _path)
            {
                _known.Clear();
                _found = [];
            }
            _found = folder is null ? [] : Find(folder, project.Id, Path.GetFileName(path) ?? "", [.. _found.Where(f => f.Known is { } was && project.FindPlaylist(was.Playlist) is not null)]);
            _seen.Clear();
            _looked = now;
        }
        (_project, _folder, _path, _edited, _unjudged) = (project, folder, path, null, default);
        var unread = new List<(string, bool)>();
        var views = ImmutableArray.CreateBuilder<ExportSetView>();
        foreach (var found in _found)
            views.Add(await JudgeAsync(engine, project, folder!, found, unread));
        Unread = [.. unread.Distinct()];
        _judged = views.ToImmutable();
        return Publish(_judged);
    }

    /// <summary>Answers whether that is something new.</summary>
    private bool Publish(ImmutableArray<ExportSetView> sets)
    {
        if (sets == _view.Sets || sets.SequenceEqual(_view.Sets))
            return false;
        _view = new Published(sets);
        return true;
    }

    /// <summary>The set last made of each playlist of the show whose file is called this. One that was here in this session and is gone is still spoken
    /// of.</summary>
    private ImmutableArray<Found> Find(string folder, string show, string file, ImmutableArray<Found> before)
    {
        var there = All(folder);
        foreach (var found in there.Where(f => f.Set is not null))
            _known[found.Folder] = found.Set!;
        var sets = there.Select(f => f.Set is null && _known.TryGetValue(f.Folder, out var was) ? f with { Was = was } : f).Where(f => f.Known is null || f.Known.IsOf(folder, show, file)).ToList();
        return
        [
            // One whose folder is there is what the folder says now: only one that is gone is spoken of from before.
            .. sets.Concat(before.Where(b => there.All(f => f.Folder != b.Folder) && sets.All(f => f.Known?.Playlist != b.Known!.Playlist)).Select(b => new Found(b.Folder, b.Known, "")))
                .GroupBy(f => f.Known?.Playlist ?? f.Folder, StringComparer.Ordinal)
                // A copy is as old as what it is a copy of: the folder that has the name it was given comes first.
                .Select(g => g.OrderByDescending(f => f.Known?.Folder == f.Folder).ThenByDescending(f => f.Known?.MadeUnixMs ?? 0).ThenBy(f => f.Folder, StringComparer.Ordinal).First())
                .OrderBy(f => f.Known?.PlaylistName ?? f.Folder, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>The folders beside the show that nobody is writing into.</summary>
    private IEnumerable<string> Folders(string exports)
    {
        try
        {
            return Directory.Exists(exports) ? [.. Directory.GetDirectories(exports).Where(p => !p.EndsWith(ExportService.PartEnding, StringComparison.OrdinalIgnoreCase))] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The show's exports folder does not read.");
            return [];
        }
    }

    private List<Found> All(string folder)
    {
        var sets = new List<Found>();
        foreach (var place in Folders(Path.Combine(folder, ExportService.FolderName)))
        {
            var name = Path.GetFileName(place);
            if (name.EndsWith(OldEnding, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                if (ExportSet.Read(place) is { } set)
                    sets.Add(new Found(name, set, ""));
                else if (_known.ContainsKey(name))
                    sets.Add(new Found(name, null, "its set.json is missing"));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                log.LogWarning(ex, "The export set {Folder} does not read.", name);
                sets.Add(new Found(name, null, ex is InvalidDataException ? ex.Message : "its set.json cannot be read"));
            }
        }
        return sets;
    }

    /// <summary>Takes away every set of a show file's playlist but the one that has just landed, in the folder this node gave it: its own files, its sheet and its set.json
    /// last, and the folder with them when nothing else is in it. A copy under another name is a person's, and stays. Answers the folders that are in
    /// use, each whole.</summary>
    public ImmutableArray<string> Replace(string folder, ExportSet landed)
    {
        var kept = ImmutableArray.CreateBuilder<string>();
        foreach (var place in Folders(Path.Combine(folder, ExportService.FolderName)))
        {
            var name = Path.GetFileName(place);
            if (name == landed.Folder)
                continue;
            var going = place;
            try
            {
                if (ExportSet.Read(place) is not { } set || !set.IsOf(folder, landed.Show, landed.ShowFile) || set.Playlist != landed.Playlist || (name != set.Folder && name != set.Folder + OldEnding))
                    continue;
                // Renamed first: a folder with a file that is open keeps its name on Windows, and then none of its files goes.
                if (!name.EndsWith(OldEnding, StringComparison.OrdinalIgnoreCase))
                {
                    going = place + OldEnding;
                    Directory.Move(place, going);
                }
                foreach (var file in set.Files)
                    File.Delete(Path.Combine(going, file.Name));
                File.Delete(Path.Combine(going, ExportSheet.FileName));
                File.Delete(Path.Combine(going, ExportSet.FileName));
                if (!Directory.EnumerateFileSystemEntries(going).Any())
                    Directory.Delete(going);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning(ex, "The older export set {Folder} could not be taken away.", name);
                kept.Add(name);
            }
            catch (InvalidDataException ex)
            {
                log.LogDebug(ex, "{Folder} is no set this node made.", name);
            }
        }
        return kept.ToImmutable();
    }

    private async Task<ExportSetView> JudgeAsync(EngineCore engine, Project project, string folder, Found found, List<(string, bool)> unread)
    {
        var place = $"{ExportService.FolderName}/{found.Folder}";
        if (found.Set is not { } set)
        {
            return found.Was is not { } was ? new ExportSetView(place, "", found.Folder, 0, 0, 0, "unreadable", found.Fault, "")
                : new ExportSetView(place, was.Playlist, Name(was), was.MadeUnixMs, was.Files.Length, Outputs(was), "unreadable", found.Fault, LineOf(was));
        }
        var words = new List<string>();
        int gone = 0, other = 0, since = 0;
        foreach (var file in set.Files)
        {
            var path = Path.Combine(folder, ExportService.FolderName, found.Folder, file.Name);
            var seen = await SeeAsync(path, false);
            if (seen.Size < 0)
                gone++;
            else if (seen.Size != file.Size || (seen.Hash is not null && seen.Hash != file.Sha256))
                other++;
            else if (seen.Hash is null)
            {
                since++;
                unread.Add((path, false));
            }
        }
        if (gone > 0)
            words.Add(string.Create(CultureInfo.InvariantCulture, $"{gone} of {set.Files.Length} files {(gone == 1 ? "is" : "are")} missing"));
        if (other > 0)
            words.Add(string.Create(CultureInfo.InvariantCulture, $"{other} of {set.Files.Length} files {(other == 1 ? "is not the one" : "are not the ones")} it was made with"));
        var (state, why, plan) = await StaleAsync(engine, project, folder, set, unread);
        if (since > 0 && gone == 0 && other == 0 && state != "stale")
        {
            state = "unknown";
            words.Add(string.Create(CultureInfo.InvariantCulture,
                $"{since} of {set.Files.Length} files {(since == 1 ? "was" : "were")} written since and not read yet. A full preflight reads {(since == 1 ? "it" : "them")}"));
        }
        if (why.Length > 0)
            words.Add(why);
        state = gone > 0 ? "missing" : other > 0 ? "changed" : state;
        var outputs = Outputs(set);
        if (words.Count == 0)
        {
            words.Add(string.Create(CultureInfo.InvariantCulture,
                $"current, made {Made(engine, set.MadeUnixMs)}, {outputs} output{(outputs == 1 ? "" : "s")}, {set.Files.Length} file{(set.Files.Length == 1 ? "" : "s")}"));
            words.AddRange(Renamed(project, set, plan!));
        }
        return new ExportSetView(place, set.Playlist, Name(set), set.MadeUnixMs, set.Files.Length, outputs, state, string.Join("; ", words), LineOf(set));

        string Name(ExportSet of) => project.FindPlaylist(of.Playlist)?.Name ?? of.PlaylistName;
        string LineOf(ExportSet of) => project.FindPlaylist(of.Playlist) is null ? "" : ExportReport.ShowLine(of.Playlist, of.UntilToldSeconds, of.Format);
        static int Outputs(ExportSet of) => of.Files.Select(f => f.Output).Distinct(StringComparer.Ordinal).Count();
    }

    /// <summary>What the pictures do not show and a person with the sheet in the hand would trip over: names that are others now, and the sound in the files of
    /// another screen than the one a set made now would have it in.</summary>
    private static IEnumerable<string> Renamed(Project project, ExportSet set, ExportSetPlan plan)
    {
        var items = plan.List.Items.ToLookup(i => i.Id, i => i.Label, StringComparer.Ordinal);
        List<string> names =
        [
            .. new[] { (Was: set.PlaylistName, Now: plan.List.Name) }
                .Concat(set.Files.DistinctBy(f => f.Output).Select(f => (Was: f.OutputName, Now: project.FindOutput(f.Output)?.Name ?? f.OutputName)))
                .Concat(set.Runs.Select(r => (Was: r.Name, Now: items[r.From].FirstOrDefault() ?? r.Name)))
                .Where(n => n.Was != n.Now).Select(n => $"{n.Was}, now {n.Now}").Distinct(),
        ];
        if (names.Count > 0)
            yield return "its sheet says " + Some(names, "; ");
        var moved = set.Files.Where(f => f.Sound).Select(f => (Was: f, Now: plan.Runs.FirstOrDefault(r => r.Number == f.Run)?.Outputs[0])).Where(f => f.Now is not null && f.Now.Id != f.Was.Output).ToList();
        if (moved.Count > 0)
        {
            yield return $"its sound is in the files of {Some([.. moved.Select(f => f.Was.OutputName).Distinct()])}; made now it would be in those of "
                + Some([.. moved.Select(f => f.Now!.Name).Distinct()]);
        }
    }

    /// <summary>Whether the set is the show's as it is, and why it is not, or is not known to be; and what a set made now would be, where its playlist is in the
    /// show.</summary>
    private async Task<(string State, string Words, ExportSetPlan? Plan)> StaleAsync(EngineCore engine, Project project, string folder, ExportSet set, List<(string, bool)> unread)
    {
        if (project.FindPlaylist(set.Playlist) is not { Items.IsEmpty: false } list)
            return ("stale", $"stale: {set.PlaylistName} is not in the show any more", null);
        var plan = ExportReport.Set(project, list, set.UntilToldSeconds, engine.Services.Quarantine.Hashes);
        var made = set.Inputs.ToDictionary(i => i.Id, i => i.Sha256, StringComparer.Ordinal);
        var files = new List<StampFile>();
        var inputs = engine.ExportInputs(project, plan.Used, folder);
        // One that is drawn from no more, or for the first time, is another picture whatever is in it.
        List<string> changed = [.. set.Inputs.Where(i => inputs.All(n => n.Id != i.Id)).Select(i => i.Name), .. inputs.Where(i => !made.ContainsKey(i.Id)).Select(i => i.Name)], unknown = [], away = [];
        foreach (var input in inputs)
        {
            var seen = await SeeAsync(input.Path, input.Sequence);
            // What is not known stands as it was, so what else changed is still said.
            var was = made.GetValueOrDefault(input.Id, "");
            files.Add(new StampFile(input.Id, input.Part, seen.Hash ?? was));
            if (seen.Size < 0)
            {
                // One that was not there when the set was made either is as it was.
                if (was.Length > 0)
                    away.Add(input.Name);
            }
            else if (seen.Hash is null)
            {
                unread.Add((input.Path, input.Sequence));
                unknown.Add(input.Name);
            }
            else if (seen.Hash != was && was.Length > 0)
                changed.Add(input.Name);
        }
        if (_read is not { } read || !ReferenceEquals(read.Project, project))
            _read = read = (project, ExportStampShow.Of(project));
        if (set.Stamp.Changed(read.Show.Stamp(plan.Used, files, plan.Judged)) is { Length: > 0 } parts)
            return ("stale", $"stale: {parts} changed since it was made" + (changed.Count == 0 ? "" : $" ({Some(changed)})"), plan);
        if (away.Count > 0)
            return ("unknown", $"not known to be current: {Some(away)} {(away.Count == 1 ? "is" : "are")} not on this machine", plan);
        return unknown.Count == 0 ? ("current", "", plan)
            : ("unknown", $"not known to be current: {Some(unknown)} {(unknown.Count == 1 ? "was" : "were")} written since and not read yet. A full preflight reads {(unknown.Count == 1 ? "it" : "them")}", plan);
    }

    private async Task<Seen> SeeAsync(string path, bool sequence)
    {
        if (_seen.TryGetValue(path, out var seen))
            return seen;
        seen = new Seen(-1, null);
        try
        {
            var file = sequence ? null : ContentHasher.Followed(path);
            if (file is not { Exists: false })
            {
                seen = new Seen(file?.Length ?? 0, null);
                seen = seen with { Hash = await hashes.KnownAsync(path, sequence) };
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or MediaOpenException)
        {
            log.LogDebug(ex, "A file of a set is not there.");
            seen = new Seen(-1, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Something has it open: it is there, and what is in it is not known.
            log.LogDebug(ex, "A file of a set could not be looked at.");
        }
        return _seen[path] = seen;
    }

    private static string Some(List<string> names, string between = ", ") => names.Count <= 3 ? string.Join(between, names)
        : string.Join(between, names.Take(3)) + string.Create(CultureInfo.InvariantCulture, $" and {names.Count - 3} more");

    /// <summary>The time a set was made, on this machine's clock; its day too, unless that is today.</summary>
    private static string Made(EngineCore engine, long unixMs)
    {
        var (made, now) = (DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime(), DateTimeOffset.FromUnixTimeMilliseconds(engine.Services.Wall.UnixMs).ToLocalTime());
        return made.ToString(made.Date == now.Date ? "HH:mm" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }
}
