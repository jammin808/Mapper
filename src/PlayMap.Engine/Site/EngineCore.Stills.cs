using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PlayMap.Core.Drawing;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Site;
using PlayMap.Core.Storage;
using PlayMap.Core.Threading;
using PlayMap.Core.Wire;
using PlayMap.Engine.Companion;
using PlayMap.Engine.Rendering;
using PlayMap.Render.Projection;

namespace PlayMap.Engine;

/// <summary>A set of pictures of the stage as the node sees it: <c>making</c>, <c>done</c> or <c>failed</c>, in words, and the files made,
/// each by its place in the show's folder.</summary>
public sealed record StillsView(string Id, string State, string Words, ImmutableArray<string> Files);

/// <summary>STAGE STILL: pictures of the stage from the front, the side and the audience, as files beside the show. The line is checked and
/// answered accepted from what is in memory; the set is made behind its row, off the lane, its folder looked at there too, so nothing any
/// connection or control says waits for it or for a disk. One set is made at a time and never into a show: arming ends it, as another
/// project and the node's stop do, and a set that ends that way, or on a fault, leaves no file. A disk that does not answer ends it at its
/// limit, and until that disk answers no other set is taken. The project is not touched. The end is said once in the journal and stays in STATE.stage.stills until the next set. What
/// the pictures hold is told to nobody: words and file names only, and no name out of the project in a file's name.</summary>
public sealed partial class EngineCore
{
    /// <summary>The most files the show's <c>stills</c> folder may hold for another set to be made.</summary>
    internal const int StillsMost = 300;

    private const string StillsFolder = "stills";

    /// <summary>How old half a picture is when nobody can still be writing it: every step of a set ends within seconds.</summary>
    private static readonly TimeSpan StillLeftFor = TimeSpan.FromHours(1);

    /// <summary>The most names listed in a set's words.</summary>
    private const int StillsNamed = 5;

    private readonly Lock _stillsGate = new();
    private readonly CancellationTokenSource _stillsStop = new();
    private StillsView? _stills;
    private Task? _stillsTask;
    private Task? _stillsSilent;
    private int _stillSets;

    /// <summary>The set being made or the last one (null before the first).</summary>
    public StillsView? Stills => Volatile.Read(ref _stills);

    /// <summary>Completes when no set is being made.</summary>
    public Task WhenStilled => Volatile.Read(ref _stillsTask) ?? Task.CompletedTask;

    /// <summary>How long a set may take over each of its steps.</summary>
    internal StillLimits StillsWithin { get; set; } = StillLimits.Default;

    /// <summary>Called on the disk's thread as a step of the set begins ("folder", "write front", "land front"): a test holds it there, as a
    /// disk that does not answer would.</summary>
    internal Action<string>? StillStepForTests { get; set; }

    /// <summary>What a line asks for: the views in the order they are made.</summary>
    private sealed record StillsAsk(ImmutableArray<StageView> Views, string? From, bool Crew, bool Hidden);

    private sealed record StillsRequest(string Id, StillsAsk Ask, Project Project, long Revision, Viewpoint? Viewpoint, string Folder, string Stamp,
        IStageStills Renderer, StillLimits Limits, SessionInfo Session, string Line);

    /// <summary>The stage as a set takes it: where the pictures are taken from and how they look, or why nowhere, and the pieces whose
    /// model did not load or was left out for its size.</summary>
    private sealed record StillsStage(StageCameras? Cameras, StillLook? Look, string Why, ImmutableArray<string> Unloaded, ImmutableArray<string> TooLarge);

    private static StillsAsk? ParseStills(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
            return null;
        ImmutableArray<StageView> views;
        switch (args[0].ToUpperInvariant())
        {
            case "FRONT":
                views = [StageView.Front];
                break;
            case "OBLIQUE":
                views = [StageView.Oblique];
                break;
            case "AUDIENCE":
                views = [StageView.Audience];
                break;
            case "ALL":
                views = [StageView.Front, StageView.Oblique, StageView.Audience];
                break;
            default:
                return null;
        }
        string? from = null;
        var (crew, hidden) = (false, false);
        for (var i = 1; i < args.Count; i++)
        {
            switch (args[i].ToUpperInvariant())
            {
                case "FROM" when from is null && i + 1 < args.Count && views.Contains(StageView.Audience):
                    from = args[++i];
                    break;
                case "CREW" when !crew:
                    crew = true;
                    break;
                case "HIDDEN" when !hidden:
                    hidden = true;
                    break;
                default:
                    return null;
            }
        }
        return new StillsAsk(views, from, crew, hidden);
    }

    /// <summary>A surface the stage's pictures can hold: one in the room, not one that lives in a projector's own raster.</summary>
    private static bool Stands(Surface s) => s.Pixel is null && s.Opacity > 0;

    /// <summary>A picture half written: no other file's name.</summary>
    [GeneratedRegex(@"^stage-\d{8}-\d{6}(-\d+)?-(front|oblique|audience)(-crew)?\.png\.part$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HalfWritten();

    /// <summary>The files in the folder but for the halves of pictures: those older than <paramref name="old"/> are what a node that was
    /// killed left, and go; a younger one may be another node's, writing into the same folder now.</summary>
    private static int StillsHeld(string folder, DateTime old)
    {
        var held = 0;
        try
        {
            if (!Directory.Exists(folder))
                return 0;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                if (!HalfWritten().IsMatch(file.Name))
                {
                    if (++held == StillsMost)
                        return held;
                }
                else if (file.LastWriteTimeUtc < old)
                    file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be read refuses the first file too, and the set ends with the system's reason; a half that cannot be
            // deleted now is met again by the next set.
            return held;
        }
        return held;
    }

    private CommandReply StageStill(VerbCall call)
    {
        if (ParseStills(call.Args) is not { } ask)
            return CommandReply.Fail(VerbCatalog.Find("STAGE STILL")!.Syntax);
        if (Stopping)
            return CommandReply.Fail("the node is stopping — no pictures are made");
        if (OwnsDraft(call.Session) || DraftForTests?.Invoke(call.Session) is not null)
            return CommandReply.Fail("a picture of the stage is heavy work and shows the live stage, not a blind draft — BLIND COMMIT or BLIND DISCARD first");
        if (ProjectFolderForFiles is not { } folder)
            return CommandReply.Fail("the project has no folder yet — PROJECT SAVE it first: the pictures are written beside it");
        if (Services.Outputs is not IStageStills renderer)
            return CommandReply.Fail("this node has no renderer: nothing here can draw the stage");
        var now = Store.Current;
        var stage = now.Project.Stage;
        Viewpoint? viewpoint = null;
        if (ask.From is { } from)
        {
            viewpoint = stage.Viewpoints.Find(from);
            if (viewpoint is null)
                return CommandReply.Fail("no viewpoint " + from);
        }
        viewpoint ??= stage.Viewpoints.FirstOrDefault();
        if (!stage.Surfaces.Any(s => Stands(s) && (s.Visible || ask.Hidden)))
        {
            return CommandReply.Fail(stage.Surfaces.Any(Stands)
                ? "every surface of the stage is hidden — HIDDEN draws the hidden ones too"
                : "the stage has no surface to draw");
        }
        StillsRequest request;
        string words;
        var begin = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_stillsGate)
        {
            if (Volatile.Read(ref _stills) is { State: "making" } running)
                return CommandReply.Fail($"{running.Id} is being made — one set at a time; STATE.stage.stills says when it has ended");
            // A disk asked again before it has answered would hold one more thread each time.
            if (Volatile.Read(ref _stillsSilent) is { IsCompleted: false })
                return CommandReply.Fail($"the show's disk has not answered since {Stills?.Id} — no pictures are made until it does");
            var id = "st" + (++_stillSets).ToString(SiteInv);
            words = ask.Views.Length == 1 ? "making 1 picture of the stage" : string.Create(SiteInv, $"making {ask.Views.Length} pictures of the stage");
            var stamp = DateTimeOffset.FromUnixTimeMilliseconds(Services.Wall.UnixMs).ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            request = new StillsRequest(id, ask, now.Project, now.Revision, viewpoint, folder, stamp, renderer, StillsWithin, call.Session,
                "STAGE STILL " + string.Join(' ', call.Args.Select(WireGrammar.Quote)));
            Volatile.Write(ref _stills, new StillsView(id, "making", words, []));
            // Waited for by a stop from now, begun behind this line's row.
            Volatile.Write(ref _stillsTask, RunStillsAsync(request, begin.Task));
        }
        AfterRow(begin.SetResult);
        FactsChanged();
        return CommandReply.Success(JsonOut(w =>
        {
            w.WriteStartObject();
            w.WriteString("stage", "accepted");
            w.WriteString("still", request.Id);
            w.WriteString("effect", words);
            w.WriteEndObject();
        }), words) with { Applied = false };
    }

    /// <summary>Why a set asked for a moment ago is not made any more; null while it is.</summary>
    private string? StillsOver(StillsRequest r)
    {
        if (Stopping)
            return "stopped: the node is stopping";
        if (Services.ShowGate.Armed)
            return "stopped: the show armed";
        if (Store.Project.Id != r.Project.Id)
            return "stopped: another project was opened";
        return string.Equals(ProjectFolderForFiles, r.Folder, StringComparison.Ordinal) ? null : "stopped: the show was saved into another folder";
    }

    /// <summary>The set from its line's row to its end: whatever happens, it ends done with its files there, or failed with none.</summary>
    private async Task RunStillsAsync(StillsRequest r, Task begun)
    {
        await begun.ConfigureAwait(false);
        var files = new StillFiles(Path.Combine(r.Folder, StillsFolder));
        var disk = new StillDisk(r.Limits.Wait);
        string? failed;
        var words = "";
        var silent = false;
        try
        {
            (failed, words) = await MakeStillsAsync(r, files, disk, _stillsStop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            failed = "stopped: the node is stopping";
        }
        catch (TimeoutException)
        {
            silent = true;
            failed = "";
        }
        catch (OutOfMemoryException)
        {
            failed = "this machine has no memory left for them";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failed = Sayable(ex.Message, Path.Combine(files.Folder, "."), r.Folder);
        }
        if (failed is not null && !silent)
        {
            try
            {
                failed += string.Concat((await disk.DoAsync(files.Remove).ConfigureAwait(false)).Select(left => $" ({StillsFolder}/{left} could not be deleted)"));
            }
            catch (TimeoutException)
            {
                silent = true;
            }
        }
        if (silent)
        {
            failed = string.Create(SiteInv, $"the show's disk did not answer within {r.Limits.Wait.TotalSeconds:0.###} s; what was written is removed when it does");
            // Behind the step the disk still holds, so what that one writes goes too.
            disk.Later(() => files.Remove());
        }
        if (failed is not null)
            words = "no pictures were made — " + failed;
        var ended = disk.End();
        if (silent)
            Volatile.Write(ref _stillsSilent, ended);
        if (!Stopping)
            Journal.Add(failed is null ? "verb" : "refused", words, r.Session.ClientName, r.Line, failed is null);
        Volatile.Write(ref _stills, new StillsView(r.Id, failed is null ? "done" : "failed", words,
            failed is null ? [.. files.Landed.Select(f => StillsFolder + "/" + f)] : []));
        FactsChanged();
    }

    private async Task<(string? Failed, string Words)> MakeStillsAsync(StillsRequest r, StillFiles files, StillDisk disk, CancellationToken ct)
    {
        if (StillsOver(r) is { } already)
            return (already, "");
        var old = DateTimeOffset.FromUnixTimeMilliseconds(Services.Wall.UnixMs).UtcDateTime - StillLeftFor;
        if (await disk.DoAsync(() => StillStep("folder", () => StillsHeld(files.Folder, old))).ConfigureAwait(false) >= StillsMost)
            return (string.Create(SiteInv, $"{StillsFolder}/ holds {StillsMost} files: move some away first"), "");
        var inUse = await r.Renderer.StageInUseAsync(r.Revision, r.Ask.Hidden, r.Limits, ct).ConfigureAwait(false);
        if (inUse.Unready is { } unready)
            return (StillsOver(r) ?? unready, "");
        var stage = await Compute.RunAsync(() => StageOf(r, inUse.LeftOut), ct).ConfigureAwait(false);
        if (stage is not { Cameras: { } cameras, Look: { } look })
            return (StillsOver(r) ?? stage.Why, "");
        ImmutableArray<StillShot> shots = [.. r.Ask.Views.Select(v => StillShot.Of(NameOf(v), cameras.Of(v), look, r.Ask.Crew, r.Ask.Hidden))];
        var set = await r.Renderer.MakeStillsAsync(r.Revision, shots, StageViews.Width, StageViews.Height, r.Limits, ct).ConfigureAwait(false);
        if (set.Failed is { } failed)
            return (StillsOver(r) ?? failed, "");
        ImmutableArray<string> names = [.. shots.Select(s => s.Name + (r.Ask.Crew ? "-crew" : ""))];
        for (var i = 0; i < set.Pictures.Length; i++)
        {
            if (StillsOver(r) is { } stopped)
                return (stopped, "");
            var (at, picture) = (i, set.Pictures[i]);
            var png = await Compute.RunAsync(() => Posters.Encode(picture.Bgra, picture.Width, picture.Height, jpeg: false), ct).ConfigureAwait(false);
            await disk.DoAsync(() => StillStep("write " + picture.Name, () =>
            {
                if (at == 0)
                    files.Begin(r.Stamp, names);
                files.Write(at, png);
                return true;
            })).ConfigureAwait(false);
        }
        for (var i = 0; i < set.Pictures.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var at = i;
            // The pictures were drawn a moment ago: the show may have armed since.
            var over = await disk.DoAsync(() => StillStep("land " + set.Pictures[at].Name, () =>
            {
                if (StillsOver(r) is { } late)
                    return late;
                files.Land(at);
                return null;
            })).ConfigureAwait(false);
            if (over is not null)
                return (over, "");
        }
        return (null, StillsWords(r, stage, cameras, set.Missing, files.Landed));
    }

    /// <summary>On the disk's thread: one step, where a test may hold it.</summary>
    private T StillStep<T>(string name, Func<T> step)
    {
        StillStepForTests?.Invoke(name);
        return step();
    }

    /// <summary>On the compute threads: the boxes of what will be drawn, and the cameras they give.</summary>
    private StillsStage StageOf(StillsRequest r, ImmutableHashSet<string> leftOut)
    {
        var stage = r.Project.Stage;
        var boxes = new List<StageBox>();
        var (screens, others) = (new List<(Surface, MeshData)>(), new List<(Surface, MeshData)>());
        var shapes = ImmutableDictionary.CreateBuilder<string, double>(StringComparer.Ordinal);
        var unloaded = new List<string>();
        string? why = null;
        ImmutableArray<Surface> asked = [.. stage.Surfaces.Where(s => Stands(s) && (s.Visible || r.Ask.Hidden))];
        ImmutableArray<string> tooLarge = [.. asked.Where(s => leftOut.Contains(s.Id)).Select(s => DrawingProposal.Shown(s.Name))];
        foreach (var s in asked.Where(s => !leftOut.Contains(s.Id)))
        {
            var asset = stage.Meshes.Find(s.MeshId);
            if (asset is null || Meshes.Get(asset) is not { } mesh)
            {
                unloaded.Add(DrawingProposal.Shown(s.Name));
                why ??= asset is null ? "its model is not in the project" : Meshes.Problem(asset);
                continue;
            }
            if (StageBox.Of(s, mesh) is { } box)
                boxes.Add(box);
            (StageViews.IsScreen(s) ? screens : others).Add((s, mesh));
            shapes[s.Id] = StageViews.ShapeOf(s, stage, mesh);
        }
        var told = StageViews.Told(boxes, () => others.SelectMany(o => StageBox.PiecesOf(o.Item1, o.Item2)));
        ImmutableArray<StageLight> lights = r.Ask.Crew && StageViews.Frame(told) is { } frame
            ? [.. stage.Projectors.Select(p => StageLight.Of(p, screens, (frame.Min + frame.Max) * 0.5))] : [];
        var cameras = StageViews.Of(told, r.Viewpoint, [.. lights.SelectMany(l => l.Lines).SelectMany(line => new[] { line.From, line.To })]);
        var look = cameras is null ? null : new StillLook(cameras.Rigged.Min, cameras.Rigged.Max, cameras.Towards) { Lights = lights, Shapes = shapes.ToImmutable() };
        return new StillsStage(cameras, look, cameras is not null ? "" : tooLarge.Length > 0 ? "what there is to draw is " + TooLargeWords + ": " + Listed(tooLarge)
            : unloaded.Count > 0 ? $"no model of the stage loads: {unloaded[0]}: {why}"
            : "no model of the stage has a shape a picture can hold", [.. unloaded], tooLarge);
    }

    private const string TooLargeWords = "too large to load while a picture leaves this node";

    /// <summary>A view's name in a picture's file.</summary>
    private static string NameOf(StageView view) => view switch
    {
        StageView.Front => "front",
        StageView.Oblique => "oblique",
        _ => "audience",
    };

    private static string StillsWords(StillsRequest r, StillsStage stage, StageCameras cameras, ImmutableArray<SourceRef> missing, IReadOnlyList<string> files)
    {
        var words = new List<string>
        {
            string.Create(SiteInv, $"{files.Count} {(files.Count == 1 ? "picture" : "pictures")} in {StillsFolder}/: {string.Join(", ", files)}"),
            "front is " + cameras.Front,
        };
        if (cameras.Frame.Min.Y > 0)
            words.Add(string.Create(SiteInv, $"the floor is taken at {cameras.Frame.Min.Y:0.#} m, the lowest of what is framed"));
        if (r.Ask.Views.Contains(StageView.Audience))
        {
            var name = r.Viewpoint is { } v ? DrawingProposal.Shown(v.Name) : "";
            words.Add(r.Viewpoint is null ? "audience from the front: no viewpoint is set"
                : cameras.FromAudience.ViewpointId is null ? $"audience from the front: \"{name}\" cannot be looked through"
                : $"audience from \"{name}\"");
        }
        if (missing.Length > 0)
            words.Add("no picture yet, drawn black: " + Listed([.. missing.Select(m => DrawingProposal.Shown(MissingName(r.Project, m))).Distinct(StringComparer.Ordinal)]));
        if (stage.Unloaded.Length > 0)
            words.Add("model not loaded, left out: " + Listed(stage.Unloaded));
        if (stage.TooLarge.Length > 0)
            words.Add(TooLargeWords + ", left out: " + Listed(stage.TooLarge));
        var hidden = r.Ask.Hidden ? 0 : r.Project.Stage.Surfaces.Count(s => Stands(s) && !s.Visible);
        if (hidden > 0)
            words.Add(string.Create(SiteInv, $"{hidden} hidden {(hidden == 1 ? "piece" : "pieces")} left out"));
        return string.Join(" · ", words);
    }

    private static string Listed(ImmutableArray<string> names) =>
        names.Length <= StillsNamed ? string.Join(", ", names)
            : string.Create(SiteInv, $"{string.Join(", ", names.Take(StillsNamed))} and {names.Length - StillsNamed} more");

    /// <summary>A source by the name a person gave it. An item of a playlist that mixes is asked for as "playlist/item".</summary>
    private static string MissingName(Project project, SourceRef source)
    {
        var cut = source.Kind == SourceKind.Playlist ? source.Id.IndexOf('/', StringComparison.Ordinal) : -1;
        if (cut < 0)
            return SourceName(project, source);
        var list = project.FindPlaylist(source.Id[..cut]);
        var item = list?.Items.FirstOrDefault(i => i.Id == source.Id[(cut + 1)..]);
        return item is null ? list?.Name ?? "an item of a playlist" : SourceName(project, item.Source);
    }

    /// <summary>The node is being disposed: the set being made ends at its next step.</summary>
    private void CancelStills() => _stillsStop.Cancel();

    /// <summary>Once the lane has stopped: the set has ended, and removed what it wrote, before disposal goes on.</summary>
    private async Task EndStillsAsync()
    {
        if (await EndedAsync(WhenStilled, "the pictures of the stage", "their disk does not answer").ConfigureAwait(false))
            _stillsStop.Dispose();
    }

    /// <summary>stage.stills: absent until a set was asked for.</summary>
    private void WriteStills(Utf8JsonWriter w)
    {
        if (Stills is not { } v)
            return;
        w.WriteStartObject("stills");
        w.WriteString("id", v.Id);
        w.WriteString("state", v.State);
        w.WriteString("words", v.Words);
        w.WriteStartArray("files");
        foreach (var file in v.Files)
            w.WriteStringValue(file);
        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// <summary>A set's work on the show's disk: one step after another on a thread of its own, since a disk that has gone answers no call
    /// and nothing takes a call back. A step is waited for no longer than the limit; one the disk holds past it stays with this thread, and
    /// the steps behind it are done when it lets go.</summary>
    private sealed class StillDisk
    {
        private readonly BlockingCollection<Action> _steps = [];
        private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TimeSpan _limit;

        public StillDisk(TimeSpan limit)
        {
            _limit = limit;
            new Thread(Work) { IsBackground = true, Name = "stills disk", Priority = ThreadPriority.BelowNormal }.Start();
        }

        /// <summary>The step's answer, or its exception; a <see cref="TimeoutException"/> once the limit has passed.</summary>
        public Task<T> DoAsync<T>(Func<T> step)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _steps.Add(() =>
            {
                try
                {
                    done.SetResult(step());
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                    // Seen here: nobody waits any more for a step that outlasted its limit.
                    _ = done.Task.Exception;
                }
            });
            return done.Task.WaitAsync(_limit);
        }

        /// <summary>Does <paramref name="step"/>, which throws nothing, behind the others; nobody waits for it.</summary>
        public void Later(Action step) => _steps.Add(step);

        /// <summary>Takes no more steps; completes once the last one is done.</summary>
        public Task End()
        {
            _steps.CompleteAdding();
            return _ended.Task;
        }

        private void Work()
        {
            using (_steps)
                foreach (var step in _steps.GetConsumingEnumerable())
                    step();
            _ended.SetResult();
        }
    }

    /// <summary>A set's files, on the disk's thread: written whole under names of their own, then renamed, so no one ever finds half a picture; none replaces a
    /// file that is there. Kept count of, so a set that fails leaves none.</summary>
    private sealed class StillFiles(string folder)
    {
        private readonly HashSet<string> _made = new(StringComparer.Ordinal);
        private readonly List<string> _landed = [];
        private ImmutableArray<string> _names = [];

        public string Folder { get; } = folder;

        /// <summary>The names of the files in place.</summary>
        public IReadOnlyList<string> Landed => _landed;

        /// <summary>Names the files: the second set of one second is numbered.</summary>
        public void Begin(string stamp, ImmutableArray<string> views)
        {
            Directory.CreateDirectory(Folder);
            var n = 1;
            do
            {
                var set = n == 1 ? stamp : stamp + "-" + n.ToString(SiteInv);
                _names = [.. views.Select(v => $"stage-{set}-{v}.png")];
                n++;
            }
            while (_names.Any(name => Path.Exists(Path.Combine(Folder, name))));
        }

        private string Part(int i) => _names[i] + ".part";

        public void Write(int i, byte[] png)
        {
            _made.Add(Part(i));
            File.WriteAllBytes(Path.Combine(Folder, Part(i)), png);
        }

        public void Land(int i)
        {
            try
            {
                DurableFile.MoveIntoPlace(Path.Combine(Folder, Part(i)), Path.Combine(Folder, _names[i]), overwrite: false);
            }
            catch (NotFlushedException)
            {
                _made.Add(_names[i]);
                throw;
            }
            _made.Add(_names[i]);
            _made.Remove(Part(i));
            _landed.Add(_names[i]);
        }

        /// <summary>Deletes what the set wrote; answers the names of what is left.</summary>
        public IReadOnlyList<string> Remove()
        {
            var left = new List<string>();
            foreach (var name in _made)
            {
                try
                {
                    File.Delete(Path.Combine(Folder, name));
                }
                catch (DirectoryNotFoundException)
                {
                    // The folder went, and the file with it.
                    continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    left.Add(name);
                }
            }
            return left;
        }
    }
}
