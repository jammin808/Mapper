using System.Collections.Immutable;
using System.Text.Json;
using PlayMap.Core.Bus;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Model;
using PlayMap.Core.Show;
using PlayMap.Core.Threading;
using PlayMap.Core.Wire;
using PlayMap.Engine.Host;
using PlayMap.Engine.Packages;
using PlayMap.Engine.Show;
using PlayMap.Media;
using PlayMap.Media.Packages;

namespace PlayMap.Engine;

/// <summary>The last import of a delivery package: <c>importing</c>, <c>done</c> or <c>refused</c>, how far, and in words that hold no path and
/// no person.</summary>
public sealed record PackageJob(string State, double Progress, string Words);

/// <summary>PACKAGE IMPORT, LIST and USE. An import's line is judged on the lane and answers accepted; a worker below the lane's priority copies the package
/// into the node's folder, checks the copy whole and looks at one picture of each output; the lane then adds the titles and the package's record
/// as one edit, which one UNDO takes back. No item that is there is changed. Any other end leaves neither a folder that was not here before nor
/// an item. One import runs at a time, and never into an armed show. A person in a package is told by number, here and everywhere.</summary>
public sealed partial class EngineCore
{
    private const double PackageProgressStep = 0.02;
    private const int PackageStateRows = 16;

    /// <summary>With more new titles than this, the line that makes their versions names them no longer.</summary>
    private const int PackageIdsMost = 8;

    private readonly Lock _packageGate = new();
    private PackageJob? _packageJob;
    private PackageRun? _packageRun;
    private Task _packageTask = Task.CompletedTask;
    private double _packageHeldMs;

    /// <summary>The import that runs or ran last; null when none did.</summary>
    public PackageJob? PackageImport => Volatile.Read(ref _packageJob);

    /// <summary>Completes when no package is being taken in.</summary>
    public Task WhenPackaged => Volatile.Read(ref _packageTask);

    /// <summary>The longest that the last import held the lane at once, in ms.</summary>
    internal double PackageHeldMs => Volatile.Read(ref _packageHeldMs);

    /// <summary>Called on the worker when the copy is whole and here, before the edit: a test comes between the two.</summary>
    internal Action? PackageLandedForTests { get; set; }

    private void RoutePackages(VerbRoutes routes)
    {
        routes.Lane("PACKAGE IMPORT", ImportPackage);
        routes.OffLane("PACKAGE LIST", _ => Task.FromResult(ListPackages()));
        routes.OffLane("PACKAGE USE", UsePackageAsync);
    }

    /// <summary>One import while it runs, stopped once with the first words given.</summary>
    private sealed class PackageRun(EngineCore engine, string projectId) : IDisposable
    {
        private readonly Lock _gate = new();
        private readonly CancellationTokenSource _stop = new();
        private string? _why;
        private bool _settled;

        public CancellationToken Token => _stop.Token;

        public string Why
        {
            get
            {
                lock (_gate)
                    return _why ?? "it was stopped";
            }
        }

        /// <summary>False when it is stopped already, or is being done for good.</summary>
        public bool Stop(string why)
        {
            lock (_gate)
            {
                if (_settled || _why is not null)
                    return false;
                _why = why;
                // What the import does on hearing it, it does on a thread of its own and never on the one that stops it, which may be the lane's.
                _ = _stop.CancelAsync();
                return true;
            }
        }

        /// <summary>Nothing stops it from here. False when it was stopped before.</summary>
        public bool Settle()
        {
            lock (_gate)
            {
                _settled = true;
                return _why is null;
            }
        }

        public void Look()
        {
            if (engine._showMode.Armed)
                Stop("stopped: the show is armed");
            else if (engine.Store.Project.Id != projectId)
                Stop("stopped: another project was opened");
        }

        public void Heard(long key) => Look();

        public void Dispose()
        {
            Settle();
            _stop.Dispose();
        }
    }

    private CommandReply ImportPackage(VerbCall call)
    {
        if (call.Args.Count != 1)
            return CommandReply.Fail("PACKAGE IMPORT <path> | PACKAGE IMPORT CANCEL");
        PackageRun? running;
        lock (_packageGate)
            running = _packageRun;
        if (call.Args[0].Equals("CANCEL", StringComparison.OrdinalIgnoreCase))
        {
            return running is null ? CommandReply.Fail("no package is being taken in")
                : running.Stop("stopped by " + call.Session.ClientName) ? CommandReply.Success(effect: "stopping the import")
                : CommandReply.Fail("the import is ending already");
        }
        if (OwnsDraft(call.Session) || DraftForTests?.Invoke(call.Session) is not null)
            return CommandReply.Fail("a package is not taken in within a blind draft — BLIND COMMIT or BLIND DISCARD first");
        if (_showMode.Armed)
            return CommandReply.Fail("the show is armed — a package is taken in before it (SHOW DISARM)");
        if (Services.Media is not MediaBackend media)
            return CommandReply.Fail("no media engine on this node");
        if (running is not null)
            return CommandReply.Fail("a package is being taken in already — one at a time; STATE.packages follows it, PACKAGE IMPORT CANCEL stops it");
        // Asked before a byte is copied: a lock would refuse the edit that the import ends in.
        var live = Store.Project;
        if (Store.Guard?.Invoke(live, live with { Packages = live.Packages.Add(new MediaPackage(live.NewId(Ids.Package), "", 0, "", [])) }) is { } locked)
            return CommandReply.Fail(locked);

        var run = new PackageRun(this, live.Id);
        const string Words = "taking a package in";
        lock (_packageGate)
        {
            _packageRun = run;
            _packageHeldMs = 0;
            _packageJob = new PackageJob("importing", 0, Words);
        }
        StateChanged += run.Heard;
        var begun = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Its thread is the work's for as long as it copies; what is left after its first wait is short.
        var thread = new Thread(() => begun.SetResult(TakeInAsync(run, media, call.Args[0], call.Session))) { IsBackground = true, Name = "package import", Priority = ThreadPriority.BelowNormal };
        Volatile.Write(ref _packageTask, begun.Task.Unwrap());
        AfterRow(thread.Start);
        FactsChanged();
        return CommandReply.Success(JsonOut(w =>
        {
            w.WriteStartObject();
            w.WriteString("stage", "accepted");
            w.WriteString("effect", Words);
            w.WriteEndObject();
        }), Words) with { Applied = false };
    }

    /// <summary>The worker of IMPORT, from the first look at the package to the row that says how it ended.</summary>
    private async Task TakeInAsync(PackageRun run, MediaBackend media, string path, SessionInfo session)
    {
        PackageImported? came = null;
        var (taken, words) = (false, "");
        try
        {
            run.Look();
            came = media.Packages.Import(path, ShowPackageProgress, run.Token);
            if (came.Package is { } package)
            {
                await media.RememberAsync(package, run.Token).ConfigureAwait(false);
                var made = await TitlesOfAsync(package, run.Token).ConfigureAwait(false);
                PackageLandedForTests?.Invoke();
                (taken, words) = await _lane.RunAsync(() => AddTitles(run, came, made)).ConfigureAwait(false);
            }
            else
            {
                words = came.Words;
            }
        }
        catch (OperationCanceledException)
        {
            words = run.Why;
        }
        catch (Exception ex)
        {
            words = ex is OutOfMemoryException ? "it is too large for this machine's memory" : Sayable(ex.Message, path);
        }
        if (!taken)
        {
            if (came is { New: true, Package: { } here })
                media.Packages.TakeBack(here);
            words += came is { ApprovalNew: true } ? ". Its approval was taken in, and nothing else" : ". Nothing was taken in";
        }
        media.LookAgain();
        if (!Stopping)
            Journal.Add(taken ? "verb" : "refused", taken ? words : "a package was not taken in: " + words, session.ClientName, "PACKAGE IMPORT", taken);
        StateChanged -= run.Heard;
        lock (_packageGate)
        {
            _packageRun = null;
            _packageJob = new PackageJob(taken ? "done" : "refused", taken ? 1 : _packageJob!.Progress, words);
        }
        run.Dispose();
        FactsChanged();
    }

    private void ShowPackageProgress(PackageProgress at)
    {
        var done = at.Of > 0 ? Math.Round((double)at.Done / at.Of, 2) : 0;
        lock (_packageGate)
        {
            if (done - _packageJob!.Progress < PackageProgressStep)
                return;
            _packageJob = _packageJob with { Progress = done };
        }
        FactsChanged();
    }

    /// <summary>Each output as the item it would be, in the outputs' order, and what keeps the first that cannot be shown here from it. What it
    /// is comes from the hashes that were checked, its size, rate and length from the list, and the rest from one look at its first
    /// picture.</summary>
    private static async Task<(ImmutableArray<MediaItem> Items, string Unplayable)> TitlesOfAsync(StoredPackage package, CancellationToken ct)
    {
        var manifest = package.Manifest;
        var identities = manifest.Identities();
        var sizes = manifest.Sizes();
        var items = ImmutableArray.CreateBuilder<MediaItem>(identities.Length);
        var unplayable = "";
        for (var i = 0; i < identities.Length; i++)
        {
            var output = manifest.Outputs[i];
            var place = package.PlaceOf(output);
            var probe = await (manifest.Rate is { } r ? MediaProbe.ProbeSequenceAsync(place, r, ct) : MediaProbe.ProbeAsync(place, ct)).ConfigureAwait(false);
            if (!probe.Decodable && unplayable.Length == 0)
                unplayable = $"{output.Person} cannot be shown here: {Sayable(probe.Message, place)}";
            var info = probe.Info with { Width = output.Width, Height = output.Height };
            if (manifest.Rate is { } rate)
                info = info with { FrameRate = SequenceRate.Word(rate), DurationNs = rate.TimeOf(manifest.Frames) };
            items.Add(new MediaItem("", $"{manifest.Name} r{manifest.Release} {output.Person} {output.Size}", manifest.IsStill ? MediaKind.Image : MediaKind.ImageSequence,
                place, identities[i], sizes[i], info, []));
        }
        return (items.MoveToImmutable(), unplayable);
    }

    /// <summary>On the lane: the items that are not in the library yet and the package's record, as one edit. Answers what was done, or why
    /// nothing was.</summary>
    private (bool Taken, string Words) AddTitles(PackageRun run, PackageImported came, (ImmutableArray<MediaItem> Items, string Unplayable) made)
    {
        var held = LaneSlice.Start();
        try
        {
            // The last look, where no arm can come between it and the edit.
            run.Look();
            if (!run.Settle())
                return (false, run.Why);
            var manifest = came.Package!.Manifest;
            var record = new MediaPackage("", manifest.Name, manifest.Release, manifest.Hash, []);
            var added = new List<MediaItem>();
            var nothingNew = false;
            var r = Store.Apply(record.ShortWords + " taken in", p =>
            {
                var ids = new HashSet<string>(p.AllIds(), StringComparer.Ordinal);
                string Id(string prefix)
                {
                    var id = Ids.New(prefix);
                    while (!ids.Add(id))
                        id = Ids.New(prefix);
                    return id;
                }
                // What an output is, and not where it lies or who made it: a title that no release changed stays the item it was.
                static (MediaKind, string, string) What(MediaItem m) => (m.Kind, m.ContentHash, m.Kind == MediaKind.Image ? "" : m.Info.FrameRate);
                var here = p.Media.Where(m => ContentHasher.IsValid(m.ContentHash)).ToLookup(What);
                // Two people's stills may be one picture, and are two titles: a release may mend one of them.
                var whose = p.Packages.SelectMany(k => k.Items).ToLookup(i => i.MediaId, i => (i.Person, i.Width, i.Height), StringComparer.Ordinal);
                var taken = new HashSet<string>(StringComparer.Ordinal);
                var outputs = ImmutableArray.CreateBuilder<PackageItem>(made.Items.Length);
                foreach (var (output, item) in manifest.Outputs.Zip(made.Items))
                {
                    // Its own before one that is nobody's title yet.
                    var id = here[What(item)].Where(m => !taken.Contains(m.Id) && whose[m.Id].All(w => w == (output.Person, output.Width, output.Height)))
                        .OrderByDescending(m => whose.Contains(m.Id)).FirstOrDefault()?.Id;
                    if (id is null)
                    {
                        id = Id(Ids.Media);
                        added.Add(item with { Id = id });
                    }
                    taken.Add(id);
                    outputs.Add(new PackageItem(output.Person, output.Width, output.Height, id));
                }
                var old = p.Packages.FirstOrDefault(k => k.Hash == manifest.Hash);
                record = record with { Id = old?.Id ?? Id(Ids.Package), Items = outputs.MoveToImmutable() };
                nothingNew = old is not null && old.Items.SequenceEqual(record.Items);
                return nothingNew ? p : p with { Media = p.Media.AddRange(added), Packages = old is null ? p.Packages.Add(record) : p.Packages.Update(old.Id, _ => record) };
            });
            if (!r.Changed && !(nothingNew && (came.New || came.ApprovalNew)))
                return (false, nothingNew ? $"{record.Words} is here already, and its titles are in the library" : r.Effect);
            return (true, PackageWords(came, record, added, made.Unplayable));
        }
        finally
        {
            var (threadMs, wallMs, _) = held.Read();
            Volatile.Write(ref _packageHeldMs, Math.Min(threadMs + Core.Time.ThreadTime.ResolutionNs / 1e6, wallMs));
        }
    }

    private static string PackageWords(PackageImported came, MediaPackage record, List<MediaItem> added, string unplayable)
    {
        var words = string.Create(SiteInv, $"{record.Words} is in: {added.Count} new, {record.Items.Length - added.Count} as they were; ")
            + (came.ApprovalNew ? "its approval came with it" : ApprovalWords(came.Package!.Standing));
        if (added.Count > 0 && !came.Package!.Manifest.IsStill)
            words += "; to play them from the GPU, " + OptimiseLine([.. added.Select(m => m.Id)]);
        if (came.Package!.Manifest.Files.Any(f => f.Path.StartsWith("ograf/", StringComparison.Ordinal)))
            words += "; its OGraf graphics are not played here";
        return unplayable.Length > 0 ? words + "; " + unplayable : words;
    }

    /// <summary>The line that makes the versions of these items that play from the GPU.</summary>
    internal static string OptimiseLine(IReadOnlyCollection<string> ids) =>
        "MEDIA OPTIMISE " + (ids.Count > PackageIdsMost ? "ALL (every clip and sequence of the library)" : string.Join(' ', ids));

    /// <summary>PACKAGE USE: off the lane, whether the release's files are here and who its numbers are; on it, the one edit
    /// (<see cref="PackageSwap"/>).</summary>
    private async Task<CommandReply> UsePackageAsync(VerbCall call)
    {
        var (args, atOnce, byNumber) = (call.Args.ToList(), false, false);
        while (args.Count > 1)
        {
            if (!atOnce && args[^1].Equals("NOW", StringComparison.OrdinalIgnoreCase))
                (atOnce, args) = (true, args[..^1]);
            else if (!byNumber && args.Count > 2 && args[^2].Equals("BY", StringComparison.OrdinalIgnoreCase) && args[^1].Equals("NUMBER", StringComparison.OrdinalIgnoreCase))
                (byNumber, args) = (true, args[..^2]);
            else
                break;
        }
        if (args.Count != 1)
            return CommandReply.Fail("PACKAGE USE <package> [NOW] [BY NUMBER]");
        if (Store.Project.FindPackage(args[0]) is not { } package)
            return CommandReply.Fail($"no package {args[0]} in the show — PACKAGE LIST names them");
        if (Services.Media is not MediaBackend media)
            return CommandReply.Fail("no media engine on this node");
        StoredPackage? Here(MediaPackage k) => media.Packages.Packages.FirstOrDefault(s => s.Manifest.Hash == k.Hash);
        if (Here(package) is not { } here)
            return CommandReply.Fail(media.Packages.IsRead ? MediaBackend.NotHere(package) : "this node still reads its packages — again in a moment");

        var people = new Dictionary<string, PackagePeople>(StringComparer.Ordinal);
        var seen = await Compute.RunAsync(() =>
        {
            if (!byNumber)
                foreach (var one in Store.Project.Packages.Where(k => k.Name == package.Name).Select(Here).OfType<StoredPackage>())
                    people.TryAdd(one.Manifest.Hash, PackagePeople.Of(one, call.Ct));
            return PackageCheck.Quick(here.Folder, call.Ct);
        }, call.Ct).ConfigureAwait(false);
        if (seen.State != PackageState.Complete || seen.Manifest!.Hash != package.Hash)
            return CommandReply.Fail($"{package.Words} is not whole on this machine: {(seen.State == PackageState.Complete ? "its list is another" : seen.Words)}");

        var words = "";
        var r = await EditAsync(call.Session, "use " + package.ShortWords, p =>
        {
            // The show may have armed, and a draft may have opened, while the disk was read.
            if (OwnsDraft(call.Session) || DraftForTests?.Invoke(call.Session) is not null)
                throw new EditRefusedException("another release is not brought within a blind draft — BLIND COMMIT or BLIND DISCARD first");
            if (DecideShow(call.Spec, call.Line, call.Session) is { Verdict: not ShowVerdict.Allow } no)
                throw new EditRefusedException(no.Words ?? "refused by Show Mode");
            if (p.FindPackage(package.Id) is not { } to || to.Hash != package.Hash)
                throw new EditRefusedException($"{package.Words} left the show meanwhile");
            var mine = people.GetValueOrDefault(to.Hash, PackagePeople.Nobody);
            (var next, words) = PackageSwap.Of(p, to, atOnce, (other, person) => byNumber || mine.Same(people.GetValueOrDefault(other.Hash, PackagePeople.Nobody), person),
                Playback, LeaderNowNs);
            return next;
        }).ConfigureAwait(false);
        return r.Changed ? CommandReply.Success(effect: words) : FromEdit(r);
    }

    private static string ApprovalWord(PackageStanding standing) => standing switch
    {
        PackageStanding.Approved => "approved",
        PackageStanding.Unproved => "unproved",
        PackageStanding.ForAnother => "another",
        PackageStanding.Unreadable => "unreadable",
        _ => "none",
    };

    internal static string ApprovalWords(PackageStanding standing) => standing switch
    {
        PackageStanding.Approved => "approved",
        PackageStanding.Unproved => "approved; its files were read whole when it came in, and not since this start",
        PackageStanding.ForAnother => "not approved: the approval beside it is of another package",
        PackageStanding.Unreadable => "not approved: the approval beside it cannot be read",
        _ => "not approved",
    };

    /// <summary>A package as it stands on this node: one the show took in, or one whose files are here only.</summary>
    private sealed record PackageRow(MediaPackage Package, StoredPackage? Here, int Used, Light Light, string Words);

    /// <summary>The show's packages, those it uses first and the newest first among each; then those that are only in this node's folder. No disk.
    /// </summary>
    private List<PackageRow> PackageRows()
    {
        var p = Store.Project;
        var store = (Services.Media as MediaBackend)?.Packages;
        var stored = store?.Packages ?? [];
        if (p.Packages.IsEmpty && stored.IsEmpty)
            return [];
        // One package twice in the folder, when somebody copied one there by hand, is one package.
        var here = stored.DistinctBy(s => s.Manifest.Hash).ToDictionary(s => s.Manifest.Hash, StringComparer.Ordinal);
        var used = MediaCheck.UsedMedia(p);
        var library = p.Media.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var rows = p.Packages.Reverse().Select(k =>
        {
            var (inUse, removed) = (k.Items.Count(i => used.Contains(i.MediaId)), k.Items.Count(i => !library.Contains(i.MediaId)));
            var its = here.GetValueOrDefault(k.Hash);
            var light = inUse == 0 ? Light.Grey
                : its is null ? store is { IsRead: false } || (Services.Media is MediaBackend media && PackagePreflight.PlayedFromPictures(media, p, k, used).Count == 0) ? Light.Amber : Light.Red
                : its.Standing is PackageStanding.Approved or PackageStanding.Unproved ? Light.Green : Light.Amber;
            var words = string.Create(SiteInv, $"{k.Items.Length} {(k.Items.Length == 1 ? "title" : "titles")}, {inUse} in use{(removed > 0 ? $", {removed} removed" : "")}; ")
                + (its is not null ? ApprovalWords(its.Standing) : store is { IsRead: false } ? "looking for its files" : MediaBackend.NotHere(k));
            return new PackageRow(k, its, inUse, light, words);
        }).OrderByDescending(r => r.Used > 0).ToList();
        rows.AddRange(here.Values.ExceptBy(p.Packages.Select(k => k.Hash), s => s.Manifest.Hash).Select(s => new PackageRow(
            new MediaPackage("", s.Manifest.Name, s.Manifest.Release, s.Manifest.Hash, []), s, 0, Light.Grey, "in this node's folder, and not in this show")));
        return rows;
    }

    private static void WritePackage(Utf8JsonWriter w, PackageRow row)
    {
        w.WriteString("id", row.Package.Id);
        w.WriteString("name", row.Package.Name);
        w.WriteNumber("release", row.Package.Release);
        w.WriteString("digits", PackageManifest.IsHash(row.Package.Hash) ? PackageManifest.Digits(row.Package.Hash) : "");
        w.WriteString("approval", row.Here is { } here ? ApprovalWord(here.Standing) : "");
        w.WriteNumber("outputs", row.Here?.Manifest.Outputs.Length ?? row.Package.Items.Length);
        w.WriteNumber("used", row.Used);
        w.WriteString("light", LightWord(row.Light));
        w.WriteString("words", row.Words);
    }

    /// <summary>STATE.packages: only while the show has one or an import has something to say.</summary>
    private void StatePackages(Utf8JsonWriter w)
    {
        var job = PackageImport;
        var rows = PackageRows().Where(r => r.Package.Id.Length > 0).ToList();
        if (job is null && rows.Count == 0)
            return;
        w.WriteStartObject("packages");
        w.WriteString("state", job?.State ?? "");
        w.WriteNumber("progress", job?.Progress ?? 0);
        w.WriteString("words", job?.Words ?? "");
        w.WriteStartArray("rows");
        foreach (var row in rows.Take(PackageStateRows))
        {
            w.WriteStartObject();
            WritePackage(w, row);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteNumber("more", Math.Max(0, rows.Count - PackageStateRows));
        w.WriteEndObject();
    }

    /// <summary>What the Eye and an AI read of the packages: nothing while each one the show uses is here and approved.</summary>
    private void ContextPackages(List<ContextItem> items)
    {
        var rows = PackageRows().Where(r => r.Light is Light.Red or Light.Amber).OrderByDescending(r => r.Light == Light.Red).ToList();
        if (rows.Count > 0)
            items.Add(new ContextItem("packages", "media", "Packages", rows[0].Light,
                string.Create(SiteInv, $"{rows[0].Package.ShortWords}: {rows[0].Words}{(rows.Count > 1 ? $"; and {rows.Count - 1} more" : "")}")));
    }

    /// <summary>Every package, each with its folder's name and its size: a person deletes one by hand.</summary>
    private CommandReply ListPackages() => CommandReply.Success(JsonOut(w =>
    {
        w.WriteStartArray();
        foreach (var row in PackageRows())
        {
            w.WriteStartObject();
            WritePackage(w, row);
            w.WriteString("folder", row.Here is { } here ? "packages/" + Path.GetFileName(here.Folder) : "");
            w.WriteNumber("bytes", row.Here?.Manifest.Files.Sum(f => f.Size) ?? 0);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }));

    /// <summary>The node closes: the import that runs is stopped, and waited for no longer than <see cref="FileWorkEndsWithin"/>, since nothing
    /// stops a wait in the system.</summary>
    private async Task EndPackagesAsync()
    {
        lock (_packageGate)
            _packageRun?.Stop("the node is stopping");
        if (await EndedAsync(WhenPackaged, "a package", "its disk does not answer").ConfigureAwait(false))
            _packageRun?.Dispose();
    }
}
