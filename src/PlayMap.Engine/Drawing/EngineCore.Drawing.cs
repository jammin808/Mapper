using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Drawing;
using PlayMap.Core.Model;
using PlayMap.Core.Wire;

namespace PlayMap.Engine;

/// <summary>A stage drawing (MVR) as the node sees it: the file by its name, <c>reading</c>, <c>ready</c> (its proposal can be listed and
/// taken from), <c>accepting</c> or <c>refused</c>, how far, and in words. <paramref name="Path"/> is told to nobody.</summary>
public sealed record DrawingView(string File, string Path, string ProjectId, string State, double Progress, string Words, DrawingProposal? Proposal)
{
    /// <summary>The first surface <paramref name="Words"/> say was added, and name the line that shows; "" when they say so of none.</summary>
    public string Added { get; init; } = "";

    /// <summary>The file a READ looks for while this proposal is still held; "" when none is.</summary>
    public string LookedFor { get; init; } = "";

    /// <summary>The file of the work that runs.</summary>
    public string WorkedOn => LookedFor.Length > 0 ? LookedFor : File;
}

/// <summary>DRAWING READ, LIST, ACCEPT and DISCARD. READ checks the line and the node as SURVEY IMPORT does and answers accepted, whether the
/// file is there or not: a worker below the lane's priority looks for it, hashes, reads and measures the drawing, one shape at a time, and
/// makes a proposal held in memory only: the project is not touched, and a restart or another project drops it. The proposal held before gives
/// way once the new file is open, so a path that leads to none leaves it as it was. One read or accept runs at a time. One that runs hears the show arm, the
/// node stop and DISCARD at once, inside a large shape too, and ends without a trace but its words. Names from a drawing are a
/// stranger's: they are shown cleaned, and the file's folder is told in no row this writes and in no STATE.</summary>
public sealed partial class EngineCore
{
    private const double DrawingProgressStep = 0.02;
    private const int DrawingListRows = 100;
    private const int DrawingStateRows = 64;
    private const string DrawingArmedWords = "stopped: the show armed";

    private readonly Lock _drawingGate = new();
    private DrawingView? _drawing;
    private DrawingRun? _drawingRun;
    private Task? _drawingTask;
    private DrawingPlan? _drawingPlan;
    private (double BoundMs, int Slices) _drawingHeld;

    /// <summary>The drawing read or being read (null when there is none).</summary>
    public DrawingView? Drawing => Volatile.Read(ref _drawing);

    /// <summary>Completes when no drawing is being read or taken in.</summary>
    public Task WhenDrawn => Volatile.Read(ref _drawingTask) ?? Task.CompletedTask;

    /// <summary>The longest one of the drawing's slices held the lane, by the lesser of its readings (ms), and how many there were.</summary>
    internal (double BoundMs, int Slices) DrawingHeld
    {
        get
        {
            lock (_drawingGate)
                return _drawingHeld;
        }
    }

    /// <summary>How long a node that closes waits for a drawing's or a survey's work to end: a stop is heard in a moment, but for one that waits
    /// in the system for a file which does not answer.</summary>
    internal TimeSpan FileWorkEndsWithin { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Whether a drawing's or a survey's file is there. Asked on a worker only, as nothing stops what waits in it for a share whose
    /// machine has gone; a test stands for such a share here.</summary>
    internal Func<string, bool> FileIsThere { get; set; } = File.Exists;

    /// <summary>Called on the worker as it begins a step ("open", "read", "shape 1", "piece 1"): a test holds it there.</summary>
    internal Action<string>? DrawingStepForTests { get; set; }

    private void RouteDrawing(VerbRoutes routes)
    {
        routes.Lane("DRAWING READ", DrawingRead);
        routes.OffLane("DRAWING LIST", c => Task.FromResult(DrawingList(c.Args)));
        routes.Lane("DRAWING ACCEPT", DrawingAccept);
        routes.Lane("DRAWING DISCARD", DrawingDiscard);
    }

    /// <summary>One read or accept while it runs, stopped once with the first words given.</summary>
    private sealed class DrawingRun(EngineCore engine, string projectId) : IDisposable
    {
        private readonly Lock _gate = new();
        private readonly CancellationTokenSource _stop = new();
        private string _why = "";
        private bool _ended;
        private bool _settled;

        /// <summary>A person stopped it.</summary>
        public bool Discarded { get; private set; }

        public CancellationToken Token => _stop.Token;

        public string Why
        {
            get
            {
                lock (_gate)
                    return _why;
            }
        }

        public bool Stop(string why)
        {
            lock (_gate)
            {
                if (_ended || _settled || _why.Length > 0)
                    return false;
                _why = why;
                _stop.Cancel();
                return true;
            }
        }

        /// <summary>The work is about to be done for good: nothing stops it from here. False when it was stopped before.</summary>
        public bool Settle()
        {
            lock (_gate)
            {
                _settled = _why.Length == 0;
                return _settled;
            }
        }

        public bool Discard(string why)
        {
            if (!Stop(why))
                return false;
            Discarded = true;
            return true;
        }

        /// <summary>Looks at the node as it is now: what may never run into a show ends as the show arms.</summary>
        public void Look()
        {
            if (engine._showMode.Armed)
                Stop(DrawingArmedWords);
            else if (engine.Stopping)
                Stop("the node is stopping");
            else if (engine.Store.Project.Id != projectId)
                Stop("another project was opened — DRAWING READ again in that one");
        }

        public void Heard(long key) => Look();

        public void Dispose()
        {
            lock (_gate)
            {
                _ended = true;
                _stop.Dispose();
            }
        }
    }

    /// <summary>Why the file at a path cannot be read, asked before it is opened; "" when it can. What is no file has no length: a pipe is not
    /// opened, since that waits for its writer and nothing stops it.</summary>
    private string NoFileAt(string path)
    {
        var shown = DrawingProposal.Shown(Path.GetFileName(path));
        if (!FileIsThere(path))
            return $"no file {shown} on this machine";
        return ((FileInfo?)File.ResolveLinkTarget(path, returnFinalTarget: true) ?? new FileInfo(path)).Length > 0 ? "" : $"{shown} is empty, or is no file";
    }

    /// <summary>What READ and ACCEPT are refused for alike, in SURVEY IMPORT's order: the node stopping, a blind draft, the show armed.</summary>
    private string? DrawingRefused(VerbCall call)
    {
        if (Stopping)
            return "the node is stopping — no drawing is read or taken in";
        if (OwnsDraft(call.Session) || DraftForTests?.Invoke(call.Session) is not null)
            return "a drawing is heavy work and is not staged in a blind draft: its pieces land on the stage — BLIND COMMIT or BLIND DISCARD first";
        return _showMode.Armed ? "the show is armed — a drawing is read and taken in before it (SHOW DISARM)" : null;
    }

    /// <summary>What holds the stage (LOCK AREA mapping) in the lock's words: asked before a byte is read, since it would refuse the edit
    /// the work ends in.</summary>
    private string? StageHeld()
    {
        var live = Store.Project;
        return Store.Guard?.Invoke(live, live.WithStage(st => st with { Surfaces = st.Surfaces.Add(DrawnSurface(live.NewId(Ids.Surface), "", "", Transform3.Identity, false, "drawing", null)) }));
    }

    /// <summary>A surface over all of a mesh with nothing on it.</summary>
    private static Surface DrawnSurface(string id, string name, string meshId, Transform3 at, bool visible, string tag, DrawnFrom? from) =>
        new(id, name, meshId, at, [], SurfaceContent.Empty, 1, [], visible, false, "#9AA5B1", [tag]) { Drawing = from };

    private CommandReply DrawingRead(VerbCall call)
    {
        var held = LaneSlice.Start();
        if (call.Args.Count != 1)
            return CommandReply.Fail("DRAWING READ <path>");
        if (DrawingRefused(call) is { } refused)
            return CommandReply.Fail(refused);
        var path = call.Args[0];
        var file = DrawingProposal.Shown(Path.GetFileName(path));
        if (!Path.GetExtension(path).Equals(".mvr", StringComparison.OrdinalIgnoreCase))
            return CommandReply.Fail($"no drawing reader for '{DrawingProposal.Shown(Path.GetExtension(path))}' — a stage drawing is an MVR file; a model on its own is SURVEY IMPORT's");
        if (ProjectFolderForFiles is null)
            return CommandReply.Fail("the project has no folder yet — PROJECT SAVE it first: the drawing's meshes are written beside it");
        if (StageHeld() is { } locked)
            return CommandReply.Fail(locked);
        var projectId = Store.Project.Id;
        var view = new DrawingView(file, path, projectId, "reading", 0, $"reading {file}", null);
        DrawingView? before = null;
        if (BeginDrawing(projectId, now =>
        {
            before = now is { Proposal: not null } && now.ProjectId == projectId ? now : null;
            return before is null ? view : before with { State = "reading", Progress = 0, Words = "looking for " + file, Added = "", LookedFor = file };
        }) is not { } run)
        {
            return CommandReply.Fail(DrawingRunning());
        }
        StartDrawing(run, r => Task.FromResult(ReadDrawing(r, view, before, call.Session)));
        var payload = JsonOut(w =>
        {
            w.WriteStartObject();
            w.WriteString("stage", "accepted");
            w.WriteString("file", file);
            w.WriteString("effect", view.Words);
            w.WriteEndObject();
        });
        NoteDrawingSlice(held);
        return CommandReply.Success(payload, view.Words) with { Applied = false };
    }

    /// <summary>Why no other read or accept begins while one runs, or was stopped and waits for the system still.</summary>
    private string DrawingRunning()
    {
        lock (_drawingGate)
        {
            if (Drawing is not { State: "reading" or "accepting" } v)
                return "a drawing is being read or taken in — DRAWING DISCARD stops it";
            return _drawingRun is { Discarded: true } ? $"{WorkOf(v)} was stopped and has not ended yet — STATE.stage.drawing says when it has"
                : string.Create(SiteInv, $"{v.WorkedOn} is being {(v.State == "reading" ? "read" : "taken in")} ({v.Progress:P0}) — one at a time; STATE.stage.drawing follows it, DRAWING DISCARD stops it");
        }
    }

    private static string WorkOf(DrawingView v) => (v.State == "accepting" ? "the taking in from " : "the read of ") + v.WorkedOn;

    /// <summary>Takes the drawing's place for a new read or accept, showing what <paramref name="shown"/> makes of the one that is there; null
    /// while one runs.</summary>
    private DrawingRun? BeginDrawing(string projectId, Func<DrawingView?, DrawingView> shown)
    {
        lock (_drawingGate)
        {
            if (_drawingRun is not null)
                return null;
            var run = new DrawingRun(this, projectId);
            _drawingRun = run;
            _drawingHeld = default;
            Volatile.Write(ref _drawing, shown(Volatile.Read(ref _drawing)));
            StateChanged += run.Heard;
            return run;
        }
    }

    /// <summary>Begins the work behind the line's row, on a thread of its own: the replies every other line awaits continue on the pool.
    /// A stop waits for it from now. The work answers what its end leaves to be seen, which is shown in one step with the place being free
    /// again: who sees a proposal ready can take from it.</summary>
    private void StartDrawing(DrawingRun run, Func<DrawingRun, Task<Func<DrawingView, DrawingView?>>> work)
    {
        async Task WorkAsync()
        {
            Func<DrawingView, DrawingView?> end = v => v with { State = v.Proposal is null ? "refused" : "ready", Words = "the work ended on a fault of the node's own", LookedFor = "" };
            try
            {
                run.Look();
                end = await work(run).ConfigureAwait(false);
            }
            finally
            {
                StateChanged -= run.Heard;
                lock (_drawingGate)
                {
                    if (Volatile.Read(ref _drawing) is { } v)
                        Volatile.Write(ref _drawing, end(v));
                    _drawingRun = null;
                }
                run.Dispose();
                FactsChanged();
            }
        }

        var begun = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Its thread is the work's until the work first waits for the lane; what is left then is short.
        var thread = new Thread(() => begun.SetResult(WorkAsync())) { IsBackground = true, Name = "stage drawing", Priority = ThreadPriority.BelowNormal };
        Volatile.Write(ref _drawingTask, begun.Task.Unwrap());
        AfterRow(thread.Start);
        FactsChanged();
    }

    /// <summary>The node is being disposed: the read or accept that runs is stopped.</summary>
    private void CancelDrawing()
    {
        lock (_drawingGate)
            _drawingRun?.Stop("the node is stopping");
    }

    private void SetDrawing(Func<DrawingView, DrawingView?> change, bool shown = true)
    {
        lock (_drawingGate)
        {
            if (Volatile.Read(ref _drawing) is { } v)
                Volatile.Write(ref _drawing, change(v));
        }
        if (shown)
            FactsChanged();
    }

    private void NoteDrawingSlice(LaneSlice start)
    {
        var (threadMs, wallMs, _) = start.Read();
        lock (_drawingGate)
            _drawingHeld = (Math.Max(_drawingHeld.BoundMs, Math.Min(threadMs + Core.Time.ThreadTime.ResolutionNs / 1e6, wallMs)), _drawingHeld.Slices + 1);
    }

    /// <summary>The read's progress: STATE's revision moves every <see cref="DrawingProgressStep"/>, and the node is looked at between two
    /// shapes.</summary>
    private sealed class DrawingProgress(EngineCore engine, DrawingRun run, double span) : IProgress<double>
    {
        private double _shown;
        private int _done;

        public void Report(double value)
        {
            run.Look();
            engine.DrawingStepForTests?.Invoke("shape " + (++_done).ToString(CultureInfo.InvariantCulture));
            var v = Math.Clamp(value, 0, 1) * span;
            if (v - _shown < DrawingProgressStep)
                return;
            _shown = v;
            engine.SetDrawing(d => d with { Progress = v });
        }
    }

    /// <summary>A drawing's file, open from its hash to its last shape: others may read it meanwhile and not write it, so the bytes hashed
    /// are the bytes read.</summary>
    private FileStream OpenDrawing(string path) =>
        NoFileAt(path) is { Length: > 0 } why ? throw new FormatException(why) : new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);

    /// <summary>The worker of READ. A read nobody wants any more leaves nothing behind, asked where its end is shown, so that a DISCARD answered
    /// before that is kept; any other end is said until the next read or a DISCARD. One that ends before its file is open leaves the drawing
    /// that was read <paramref name="before"/>, with that end said of it unless a person stopped it.</summary>
    private Func<DrawingView, DrawingView?> ReadDrawing(DrawingRun run, DrawingView view, DrawingView? before, SessionInfo session)
    {
        string why;
        try
        {
            DrawingProposal proposal;
            using (var stream = OpenDrawing(view.Path))
            {
                run.Look();
                DrawingStepForTests?.Invoke("open");
                // A DISCARD is answered under the same gate, so it finds the proposal still held or the new file in its place, and never neither.
                if (before is not null)
                {
                    SetDrawing(v =>
                    {
                        if (run.Token.IsCancellationRequested)
                            return v;
                        before = null;
                        return view;
                    });
                }
                run.Token.ThrowIfCancellationRequested();
                DrawingStepForTests?.Invoke("read");
                proposal = DrawingProposal.Read(stream, view.File, null, new DrawingProgress(this, run, 1), run.Token);
            }
            run.Look();
            run.Token.ThrowIfCancellationRequested();
            var words = DrawingPlan.Against(proposal, Store.Project).Words;
            Journal.Add("verb", $"read {view.File} ({proposal.Mark}): {words}", session.ClientName, "DRAWING READ", true);
            return v => run.Discarded ? null : v with { State = "ready", Progress = 1, Words = "", Proposal = proposal };
        }
        catch (OperationCanceledException)
        {
            why = run.Why;
        }
        catch (OutOfMemoryException)
        {
            why = "it is too large for this machine's memory";
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            why = Sayable(ex.Message, view.Path);
        }
        if (!Stopping)
            Journal.Add("refused", $"{view.File} was not read: {why}", session.ClientName, "DRAWING READ", false);
        if (before is { } held)
            return _ => run.Discarded ? held : held with { State = "ready", Words = $"{view.File} was not read: {why}", Added = "" };
        return v => run.Discarded ? null : v with { State = "refused", Words = why };
    }

    private CommandReply DrawingDiscard(VerbCall call)
    {
        if (call.Args.Count != 0)
            return CommandReply.Fail("DRAWING DISCARD");
        var stopping = "";
        lock (_drawingGate)
        {
            if (_drawingRun is { } run && Drawing is { } on)
            {
                var again = run.Discarded;
                if (!run.Discard("stopped by " + call.Session.ClientName))
                    return CommandReply.Fail(again ? DrawingRunning() + (on.LookedFor.Length > 0 ? $"; DRAWING DISCARD then drops {on.File}" : "") : WorkOf(on) + " is ending already");
                stopping = "stopping " + WorkOf(on);
                SetDrawing(v => v with { Words = stopping }, shown: false);
            }
        }
        if (stopping.Length > 0)
        {
            FactsChanged();
            return CommandReply.Success(effect: stopping);
        }
        if (DrawingNow() is not { } v)
            return CommandReply.Fail("no drawing is read — DRAWING READ <path>");
        SetDrawing(_ => null);
        return CommandReply.Success(effect: "dropped " + v.File + (v.Proposal is { } p ? $" ({p.Mark})" : ""));
    }

    /// <summary>The drawing as it stands for the project that is open: another project's is dropped as it is found.</summary>
    private DrawingView? DrawingNow()
    {
        var id = Store.Project.Id;
        lock (_drawingGate)
        {
            if (Volatile.Read(ref _drawing) is { } v && v.ProjectId != id && _drawingRun is null)
                Volatile.Write(ref _drawing, null);
            return Volatile.Read(ref _drawing) is { } now && now.ProjectId == id ? now : null;
        }
    }

    /// <summary>The proposal told against the stage as it is now, kept while neither changes.</summary>
    private DrawingPlan PlanOf(DrawingProposal proposal)
    {
        var project = Store.Project;
        if (Volatile.Read(ref _drawingPlan) is { } plan && ReferenceEquals(plan.Proposal, proposal) && plan.TellsOf(project))
            return plan;
        plan = DrawingPlan.Against(proposal, project);
        Volatile.Write(ref _drawingPlan, plan);
        return plan;
    }
}
