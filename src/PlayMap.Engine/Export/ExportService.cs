using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using PlayMap.Core;
using PlayMap.Core.Export;
using PlayMap.Core.Led;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Core.Storage;
using PlayMap.Engine.Host;
using PlayMap.Engine.Install;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.VideoIo;
using PlayMap.Media;
using PlayMap.Media.Export;
using PlayMap.Media.Ffmpeg;
using PlayMap.Render.Passes;

namespace PlayMap.Engine.Export;

/// <summary>What the export service is made with.</summary>
public sealed record ExportOptions
{
    public WorkerLaunch Worker { get; init; } = WorkerLaunch.ThisProcess();

    /// <summary>How often the show and the disk are looked at.</summary>
    public TimeSpan Step { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long a killed worker is waited for before the node goes on without it.</summary>
    public TimeSpan KillWait { get; init; } = TimeSpan.FromSeconds(5);

    internal Action<Process> Kill { get; init; } = static p => p.Kill(entireProcessTree: true);

    /// <summary>Told as a set's job comes to each of its steps ("read", "drawn 1", "run 1", "written", "landed", "replaced"): what is on the disk then is
    /// what a node killed there leaves.</summary>
    internal Action<string> Reached { get; init; } = static _ => { };

    /// <summary>Why this node makes no AV1 file, "" when it does; a test stands in an FFmpeg without its encoder.</summary>
    internal Func<string> NoAv1 { get; init; } = () => Av1File.Refusal;

    /// <summary>Whether a supervisor keeps this machine's PlayMap, which a set's sheet has to have stopped first.</summary>
    internal Func<bool> Supervised { get; init; } = InstallFacts.SupervisedMachine;

    /// <summary>The bytes free on a folder's disk; a test stands in a disk that fills.</summary>
    internal Func<string, long> Free { get; init; } = FreeOf;

    /// <summary>Windows is asked of the folder itself: a folder on another machine (\\server\share\show) has no drive to ask.</summary>
    private static long FreeOf(string folder) => !OperatingSystem.IsWindows() ? new DriveInfo(folder).AvailableFreeSpace
        : GetDiskFreeSpaceExW(Path.TrimEndingDirectorySeparator(folder) + "\\", out var free, 0, 0) ? free : throw new IOException(null, Marshal.GetHRForLastWin32Error());

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceExW(string folder, out long free, nint total, nint totalFree);
}

public static class ExportStates
{
    public const string Queued = "queued";
    public const string Drawing = "drawing";

    /// <summary>Its worker says it waits between two frames.</summary>
    public const string Held = "held";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";

    public static bool IsOver(string state) => state is Done or Failed or Cancelled;
}

/// <summary>One worker's work: a run, drawn once for all its files.</summary>
/// <param name="Files">What its files are called in the job's folder, in the order of the request's outputs.</param>
public sealed record ExportPart(ExportRequest Request, long Frames, ImmutableArray<string> Files)
{
    /// <summary>The bytes its sound takes beside the files while they are made.</summary>
    internal long SoundBytes => Request.Sound.IsEmpty ? 0 : ExportSound.Bytes(Request.Rate, Frames);
}

/// <summary>What EXPORT SHOW asks for beside its parts: all its set.json says but what only making it tells.</summary>
/// <param name="Project">The show as it was asked for, which the stamp is of.</param>
/// <param name="Files">Every part's files, in their order, their sizes and hashes still to come.</param>
/// <param name="Inputs">The files it is drawn from.</param>
/// <param name="ShowFile">What the show's file is called; "" when it has none.</param>
public sealed record ExportSetAsk(Project Project, ExportSetPlan Plan, ImmutableArray<ExportPart> Parts, ImmutableArray<ExportSetFile> Files,
    ImmutableArray<ExportInput> Inputs, string Rate, double UntilToldSeconds, ImmutableArray<string> NotInFiles, string ShowFile);

/// <summary>A file asked for, or a playlist's whole set of them.</summary>
/// <param name="Request">What the file is drawn from; of a set, its first run's.</param>
/// <param name="Frames">All it draws.</param>
/// <param name="Name">What a person calls it: the output, and the run.</param>
/// <param name="Line">The line that asks for it.</param>
/// <param name="Folder">The show's folder; the file lands in its <see cref="ExportService.FolderName"/>.</param>
/// <param name="File">The file's name, or the set's folder's, without its time and its ending.</param>
public sealed record ExportAsk(ExportRequest Request, long Frames, string Name, string Line, string Folder, string File)
{
    public ExportFormat Format { get; init; } = ExportFormat.HapQ;

    /// <summary>The whole set asked for; null for one file.</summary>
    public ExportSetAsk? Set { get; init; }

    /// <summary>What one file is called while it is made.</summary>
    internal string Picture => "picture" + Format.Ending;

    /// <summary>The same set of the same show as one asked for before; a file alone is as many as are asked for.</summary>
    internal bool IsAgain(ExportAsk before) => Set is { } now && before.Set is { } then && Line == before.Line && Folder == before.Folder
        && now.Project.Id == then.Project.Id && now.ShowFile == then.ShowFile;

    internal ImmutableArray<ExportPart> Parts => Set?.Parts ?? [new ExportPart(Request, Frames, [Picture])];
}

/// <summary>An export as STATE says it. <paramref name="Fps"/> is the worker's own measured speed, 0 while none is known.</summary>
/// <param name="File">The finished file's place in the show's folder, or the set's folder there.</param>
/// <param name="Note">What is weaker in what was made ("soft at 0:01 (27 dB)").</param>
public sealed record ExportJobView(string Id, string Name, string Line, string State, string Words, long Frames, long Of, double Fps, string File, string Note)
{
    /// <summary>The files it makes, and how many of them are whole.</summary>
    public int Files { get; init; } = 1;

    public int Made { get; init; }

    /// <summary>What there is to say of a file of its set, by its name, <see cref="ExportService.MostSaid"/> at most.</summary>
    public ImmutableArray<string> Said { get; init; } = [];

    /// <summary>The seconds left at the measured speed; null when there is none to go by.</summary>
    public double? LeftS => State == ExportStates.Drawing && Fps > 0 ? Math.Round((Of - Frames) / Fps, 1) : null;
}

/// <param name="State">"idle", "waits", or the state of the job being made.</param>
/// <param name="Words">What is being made, or why nothing is just now.</param>
/// <param name="Jobs">The one being made first, then those that wait in their order, then the latest that ended.</param>
public sealed record ExportView(string State, string Words, ImmutableArray<ExportJobView> Jobs)
{
    /// <summary>The backup files beside the show, each playlist's last set.</summary>
    public ImmutableArray<ExportSetView> Sets { get; init; } = [];

    /// <summary>The job being made, or the next.</summary>
    public ExportJobView? Job => Jobs.FirstOrDefault(j => !ExportStates.IsOver(j.State));

    /// <summary>The failed jobs nothing asked for since has put right.</summary>
    public IEnumerable<ExportJobView> Failures => Jobs.Where((j, i) => j.State == ExportStates.Failed
        && !Jobs.Take(i).Any(later => later.Line == j.Line && later.State is ExportStates.Done or ExportStates.Failed));
}

/// <summary>EXPORT OUTPUT and EXPORT SHOW on this node: a queue in memory, one job at a time, each file or run by a worker process of its
/// own (<see cref="ExportWorker"/>). Nothing of the show waits for it.
///
/// <para>A job works in a folder of its own beside the show, <c>exports/&lt;job&gt;-&lt;node&gt;.part</c>, and its file takes its name in
/// <c>exports</c> only once it is whole and read back; however a job ends that folder goes with it, and one a node that was killed left
/// goes when that node next has the show. The worker is held between frames while anything moves in front of people, while a version of a clip
/// is made, and for a minute after the node dropped a frame beside it; it is ended when the show is armed, its job first in the queue
/// again. A failure the worker names ends the job, for the same request fails the same way; a worker that ends without a word is started
/// again, <see cref="MostAttempts"/> times in all.</para>
///
/// <para>A set is one job: the show's files are read for its stamp, each run is drawn into all its files at once, and the folder, its set.json in
/// it, is renamed whole into <c>exports</c>. Until then the set before it is as it was, and only then is that taken away; an arming keeps the
/// runs already made. What is read or written for it beside a worker is off the loop, and ended by a cancel, by an arming, and by whatever
/// holds a worker.</para></summary>
public sealed class ExportService(ILogger log, ExportOptions? options = null, string? home = null) : IAsyncDisposable
{
    public const string FolderName = "exports";

    /// <summary>The space a show's disk is left with: an export that comes to it ends.</summary>
    public const long LeastFree = 10_000_000_000;

    public const int MostAttempts = 3;

    /// <summary>The most jobs open at a time, for each holds a copy of its show.</summary>
    public const int MostOpen = 50;

    /// <summary>The most ended jobs remembered.</summary>
    public const int EndedKept = 12;

    /// <summary>The most files of a set that STATE has words of.</summary>
    public const int MostSaid = 12;

    internal const string PartEnding = ".part";

    private const string RequestName = "request.json";

    /// <summary>A job's end by a fault that has no words of its own.</summary>
    private const string Unforeseen = "something nobody foresaw ended it: the node's log says what";

    /// <summary>How often a finished set asks for its place, a step apart.</summary>
    private const int PlaceTries = 10;

    private readonly ExportOptions _options = options ?? new ExportOptions();
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Ends the loop's wait early; a new one for each step, laid before it looks.</summary>
    private volatile TaskCompletionSource _kick = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>An output with nothing over its source: what a source alone shows is read through it.</summary>
    private static readonly Output Bare = Project.CreateDefault("").Outputs[0] with { Mode = OutputMode.Source, Fx = FxChain.Empty };

    // The optimiser's own rule for work beside a show; its trickle is a hold here.
    private readonly Governor _governor = new(GovernorSettings.Default);

    /// <summary>Those not over, in their order (the one being made first), and those over, the latest first. Under the gate.</summary>
    private readonly List<Job> _open = [];
    private readonly List<Job> _over = [];

    // The loop's own.
    private Job? _making;
    private string? _swept;
    private ExportSets? _sets;
    private ExportHashes? _hashes;

    private bool _landed;

    /// <summary>The files of the sets being read for a full preflight, and what ends that.</summary>
    private (Task Over, CancellationTokenSource Stop)? _reading;

    /// <summary>Those who wait for a look at the sets, and those who wait for every file of theirs to be read. Under the gate.</summary>
    private readonly List<TaskCompletionSource> _lookers = [], _readers = [];

    private EngineCore? _engine;
    private Task _loop = Task.CompletedTask;
    private string? _waits;

    /// <summary>What the journal gets: the words, and whether it went well.</summary>
    public event Action<string, bool>? Said;

    private sealed class Job(string id, ExportAsk ask)
    {
        public string Id => id;
        public ExportAsk Ask => ask;
        public required string Folder { get; init; }

        /// <summary>Where the worker writes: what is in it is of no use once that ends early. A set's finished runs are beside it.</summary>
        public string Work => ask.Set is null ? Folder : Path.Combine(Folder, "run");

        /// <summary>The part being made, or the next. The end of them once all are.</summary>
        public int At { get; set; }

        public ExportPart Part => ask.Parts[At];

        /// <summary>The frames of the parts before this one.</summary>
        public long Before => ask.Parts.Take(At).Sum(p => p.Frames);

        /// <summary>The part's files are drawn and wait to be read and set beside those before them.</summary>
        public bool Drawn { get; set; }

        /// <summary>The hashes of the files a set is drawn from, once they are read.</summary>
        public ImmutableArray<ExportSetInput> Read { get; set; }

        /// <summary>A set's files so far, whole.</summary>
        public List<ExportSetFile> Made { get; } = [];

        /// <summary>What the worker said of each output's file.</summary>
        public Dictionary<string, string> Notes { get; } = new(StringComparer.Ordinal);

        public string Renderer { get; set; } = "";

        /// <summary>What is read or written for the job beside its worker: its end, or null for the next step; and what ends it early.</summary>
        public Task<(string State, string Words)?>? Side { get; set; }
        public CancellationTokenSource? SideStop { get; set; }

        /// <summary>Words of what it is at, with the run they are of where it has several.</summary>
        public string Of(string words) => ask.Set is null || ask.Parts.Length == 1 ? words
            : string.Create(CultureInfo.InvariantCulture, $"run {Math.Min(At + 1, ask.Parts.Length)} of {ask.Parts.Length}: {words}");

        public required ExportJobView View { get; set; }

        /// <summary>Its verb's row is in the journal: it may be made.</summary>
        public bool Released { get; set; }
        public int Attempts { get; set; }
        public ExportSupervisor? Worker { get; set; }

        /// <summary>How its worker, killed, leaves it.</summary>
        public (string State, string Words)? Fate { get; set; }

        /// <summary>What its worker was last told: true to hold.</summary>
        public bool Holds { get; set; }

        /// <summary>The worker's last line: true for done, false for failed.</summary>
        public bool? Whole { get; set; }
        public string FailedWords { get; set; } = "";
        public TaskCompletionSource Over { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public ExportView View
    {
        get
        {
            lock (_gate)
            {
                ImmutableArray<ExportJobView> jobs = [.. _open.Concat(_over).Select(j => j.View)];
                var sets = _sets?.View ?? [];
                if (_open.Count == 0)
                    return new ExportView("idle", "", jobs) { Sets = sets };
                var first = _open[0].View;
                return (first.State == ExportStates.Queued ? new ExportView("waits", _waits ?? $"{first.Name} is next", jobs)
                    : new ExportView(first.State, first.State == ExportStates.Held ? _waits ?? $"{first.Name} goes on" : first.Words, jobs)) with { Sets = sets };
            }
        }
    }

    /// <summary>The running worker's process (null when none runs).</summary>
    internal int? Pid
    {
        get
        {
            lock (_gate)
                return _open.Select(j => j.Worker?.Pid).FirstOrDefault(p => p is not null);
        }
    }

    /// <summary>Why this node makes no file of a kind; "" when it does.</summary>
    public string Refusal(ExportFormat format) => format == ExportFormat.Av1 ? _options.NoAv1() : "";

    public void Attach(EngineCore engine)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _hashes = new ExportHashes(home);
        _sets = new ExportSets(_hashes, log);
        _loop = LoopAsync(engine);
    }

    /// <summary>Takes a job into the queue; it waits there for <see cref="Release"/>, so nothing it journals comes before its verb's row. Answers no
    /// id, and why, with <see cref="MostOpen"/> open, and for a set that is asked for already.</summary>
    public (string? Id, string Refused) Add(ExportAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        var id = "ex" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        lock (_gate)
        {
            if (_open.FirstOrDefault(j => ask.IsAgain(j.Ask))?.View is { } same)
                return (null, Asked(same.Name, same.Id, same.State, same.Frames, same.Of));
            if (_open.Count >= MostOpen)
                return (null, $"{MostOpen} exports are asked for already: EXPORT CANCEL takes one off");
            _open.Add(new Job(id, ask)
            {
                Folder = Path.Combine(ask.Folder, FolderName, $"{id}-{ask.Request.NodeId}{PartEnding}"),
                View = new ExportJobView(id, ask.Name, ask.Line, ExportStates.Queued, "", 0, ask.Frames, 0, "", "") { Files = ask.Parts.Sum(p => p.Files.Length) },
            });
        }
        Changed();
        return (id, "");
    }

    /// <summary>What a second press of a set is told; the desk says the same before it.</summary>
    public static string Asked(string name, string id, string state, long frames, long of) =>
        (state == ExportStates.Queued ? $"the {name} are asked for already" : string.Create(CultureInfo.InvariantCulture, $"the {name} are being made: {frames} of {of} frames"))
        + $". EXPORT CANCEL {id} first, to make them of the show as it is now";

    public void Release(string id)
    {
        lock (_gate)
            if (_open.FirstOrDefault(j => j.Id == id) is { } job)
                job.Released = true;
        Kick();
    }

    /// <summary>Stops the job named, or every one: a waiting one leaves the queue, a running one's worker is killed, and a failed one is let
    /// go. Answers their names once nothing of them is left, or, where a killed worker does not go, <c>Over</c> false.</summary>
    public async Task<(ImmutableArray<string> Names, bool Over)> CancelAsync(string? id)
    {
        bool Named(Job j) => id is null || string.Equals(j.Id, id, StringComparison.OrdinalIgnoreCase);
        List<Job> open, failed;
        var waiting = new List<Job>();
        lock (_gate)
        {
            open = [.. _open.Where(Named)];
            failed = [.. _over.Where(j => j.View.State == ExportStates.Failed && Named(j))];
            foreach (var job in failed)
                job.View = job.View with { State = ExportStates.Cancelled, Words = "let go" };
            foreach (var job in open)
            {
                job.Fate = (ExportStates.Cancelled, "cancelled");
                if (job.Worker is null && job != _making)
                {
                    End(job, ExportStates.Cancelled, "cancelled");
                    waiting.Add(job);
                }
                else
                    job.Worker?.Kill();
                job.SideStop?.Cancel();
            }
        }
        // The runs an arming left a set with.
        await Task.Run(() => waiting.ForEach(j => Delete(j.Folder)), CancellationToken.None);
        Changed();
        Kick();
        var over = Task.WhenAll(open.Select(j => j.Over.Task));
        await Task.WhenAny(over, Task.Delay(_options.KillWait * 2, CancellationToken.None));
        // One whose file was whole before the kill reached it is done, not cancelled.
        lock (_gate)
            return ([.. open.Concat(failed).Where(j => j.View.State != ExportStates.Done).Select(j => j.Ask.Name)], over.IsCompleted);
    }

    private async Task LoopAsync(EngineCore engine)
    {
        var fault = "";
        while (!_stop.IsCancellationRequested)
        {
            var was = fault;
            fault = "";
            var kick = _kick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                Sweep(engine);
                await StepAsync(engine);
                await LookAtSetsAsync(engine);
            }
            catch (Exception ex) when (!_stop.IsCancellationRequested)
            {
                // One that stays is one line.
                fault = $"{ex.GetType()} {ex.Message}";
                if (fault != was)
                    log.LogWarning(ex, "The export step faulted.");
            }
            // After a fault only the time is waited for: what ended before it has ended still.
            if (fault.Length > 0)
                await Task.WhenAny(Task.Delay(_options.Step, _stop.Token));
            else
                await Task.WhenAny(kick.Task, (Task?)_making?.Worker?.Gone ?? _making?.Side ?? _reading?.Over ?? kick.Task, Task.Delay(_options.Step, _stop.Token));
        }
    }

    private async Task StepAsync(EngineCore engine)
    {
        var armed = engine.Services.ShowGate.Armed;
        var waits = Waits(engine, armed);
        bool moved;
        lock (_gate)
        {
            moved = _waits != waits;
            _waits = waits;
        }
        if (_making is { Worker: { } worker } job)
        {
            if (worker.Gone.IsCompleted)
            {
                var exit = await worker.Gone;
                Sure(job, () => Ended(job, exit));
            }
            else
            {
                (string, string)? fate = armed ? (ExportStates.Queued, "") : DiskFull(job) is { } full ? (ExportStates.Failed, full) : null;
                lock (_gate)
                {
                    if (fate is not null)
                        job.Fate ??= fate;
                }
                if (fate is not null)
                    worker.Kill();
                else if (job.Holds != waits is not null)
                {
                    job.Holds = waits is not null;
                    worker.Hold(job.Holds);
                }
            }
        }
        if (_making is { Side: { } side } beside)
        {
            if (side.IsCompleted)
                await SideEndedAsync(beside, side);
            else if (waits is not null)
                await beside.SideStop!.CancelAsync();
        }
        if (_making is { Worker: null, Side: null } idle)
        {
            (string, string)? fate;
            lock (_gate)
            {
                fate = armed ? idle.Fate ?? (ExportStates.Queued, "") : idle.Fate;
                if (fate is null && waits is not null)
                    idle.View = idle.View with { State = ExportStates.Held, Fps = 0 };
            }
            if (fate is { } left)
                Leave(idle, left);
            else if (waits is null)
                Sure(idle, () => Go(idle));
        }
        if (_making is null && waits is null)
        {
            lock (_gate)
                _making = _open.FirstOrDefault(j => j.Released);
            if (_making is { } next)
                Sure(next, () => Go(next));
        }
        if (moved)
            Changed();
    }

    /// <summary>Why no frame is drawn just now, and what lets it go on; null when one may be.</summary>
    private string? Waits(EngineCore engine, bool armed)
    {
        var moving = Moving(engine);
        long dropped = engine.Led.Output?.View().Dropped ?? 0, late = 0;
        foreach (var output in engine.Services.Outputs.Health())
            dropped += output.Dropped;
        if (engine.Services.Media is MediaBackend media)
            foreach (var decoder in media.OpenDecoders())
                late += decoder.Source.Health.FramesLate;
        bool working;
        lock (_gate)
            working = _open.Any(j => j.View.State == ExportStates.Drawing);
        var knobs = _governor.Step(new GovernorInputs(armed, moving is not null, dropped, late, working, engine.Services.Mono.NowNs));
        return knobs.State switch
        {
            GovernorState.Waiting => "waits: the show is armed",
            GovernorState.Paused => knobs.Words,
            GovernorState.Trickle => moving is not null ? "waits: " + moving : "waits: what people see stopped moving a moment ago",
            _ => engine.Services.Optimise?.View.Running > 0 ? "waits: a version of a clip is being made" : null,
        };
    }

    /// <summary>What moves in front of people, by name; null when nothing does. A playlist that plays always counts. A blackout stops the
    /// rest: an output in an open window or on the network, a send, the LEDs. An output nobody can see is no show.</summary>
    private static string? Moving(EngineCore engine)
    {
        const string Until = " Black out, or export after the show";
        var p = engine.Store.Project;
        var playback = engine.Playback.Snapshot;
        var now = engine.LeaderNowNs;
        var air = engine.Air;
        if (playback.Playlists.FirstOrDefault(l => l.Value.Clip.State == TransportState.Playing).Key is { } playing)
            return $"{p.FindPlaylist(playing)?.Name ?? "a playlist"} plays. Stop it, or export after the show";
        if (air.EffectiveBlackout)
            return null;
        bool Moves(Output output) => OutputPicture.Of(p, output, playback, now).Moves
            || (air.Panic is { } panic && panic.Outputs.Any(x => x.OutputId == output.Id && x.Safe is { } look && Shows(look)));
        bool Shows(SourceRef source) => OutputPicture.Of(p, Bare with { Source = source }, playback, now).Moves;
        bool Taps(LedBinding binding, string key, SourceRef source) => binding switch
        {
            LedBinding.Canvas => Shows(SourceRef.Canvas(key)),
            LedBinding.Source => Shows(source),
            LedBinding.Output => p.FindOutput(key) is { } tapped && Moves(tapped),
            _ => false,
        };
        var open = engine.Services.Outputs.Health().Where(h => h.Open).Select(h => h.OutputId).ToHashSet(StringComparer.Ordinal);
        if (p.Outputs.FirstOrDefault(o => o.Enabled && (o.Kind == OutputKind.Ndi || open.Contains(o.Id)) && Moves(o)) is { } output)
            return $"{output.Name} shows a moving picture.{Until}";
        if (p.Sends.FirstOrDefault(s => s.Enabled && SendShape.TryTap(s.Tap, out var kind, out var target, out var source, out _) && Taps(kind switch
            {
                SendTapKind.Canvas => LedBinding.Canvas,
                SendTapKind.Source => LedBinding.Source,
                _ => LedBinding.Output,
            }, target, source ?? SourceRef.None)) is { } send)
            return $"the send {send.Name} is a moving picture.{Until}";
        return engine.Led.Master && engine.Led.PlanFor(p).Groups.Any(g => Taps(g.Binding, g.Key, g.Source)) ? $"the LEDs show a moving picture.{Until}" : null;
    }

    /// <summary>A job's own step, and its end where that faults: the next one is made all the same.</summary>
    private void Sure(Job job, Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "An export's step faulted.");
            if (_making == job)
                Leave(job, (ExportStates.Failed, Unforeseen));
        }
    }

    /// <summary>The job's next step: a worker for its next part, or what a set does beside one.</summary>
    private void Go(Job job)
    {
        if (job.Ask.Set is not { } set || (!job.Read.IsDefault && !job.Drawn && job.At < set.Parts.Length))
        {
            Start(job);
            return;
        }
        var stop = new CancellationTokenSource();
        lock (_gate)
        {
            job.SideStop = stop;
            if (job.Fate is not null)
                stop.Cancel();
            job.View = job.View with { State = ExportStates.Drawing, Words = job.View.Words.Length > 0 ? job.View.Words : "making ready", Fps = 0 };
        }
        job.Side = Task.Run(() => BesideAsync(job, set, stop.Token), CancellationToken.None);
        Changed();
    }

    private async Task SideEndedAsync(Job job, Task<(string State, string Words)?> side)
    {
        (string, string)? end = null;
        try
        {
            end = await side;
        }
        finally
        {
            lock (_gate)
            {
                job.Side = null;
                job.SideStop!.Dispose();
                job.SideStop = null;
            }
        }
        if (end is { } fate)
            Leave(job, fate);
    }

    /// <summary>What a set needs beside its workers: the hashes of the files it is drawn from, first of all; those of a run's files, which are then
    /// set beside the runs before them; and, after the last, its folder's place. Answers how the job ends, or null where it goes on, or was
    /// ended before it was through.</summary>
    private async Task<(string State, string Words)?> BesideAsync(Job job, ExportSetAsk set, CancellationToken ct)
    {
        try
        {
            if (job.Read.IsDefault)
            {
                job.Read = await ReadAsync(job, set, ct);
                _options.Reached("read");
                return null;
            }
            if (!job.Drawn)
                return await LandAsync(job, set, ct);
            foreach (var name in job.Part.Files)
            {
                Words(job, job.Of("reading its files back"));
                var (path, place) = (Path.Combine(job.Work, name), Path.Combine(job.Folder, name));
                // One that an arming came after is there already.
                if (job.Made.Any(f => f.Name == name))
                    continue;
                var hash = await ContentHasher.ComputeAsync(path, null, ct);
                var file = set.Files.First(f => f.Name == name);
                var note = job.Notes.GetValueOrDefault(file.Output, "");
                File.Move(path, place, overwrite: true);
                lock (_gate)
                {
                    job.Made.Add(file with { Size = new FileInfo(place).Length, Sha256 = hash, Note = note });
                    var said = job.Made.Where(f => f.Note.Length > 0).Select(f => $"{f.Name}: {f.Note}").ToList();
                    job.View = job.View with
                    {
                        Made = job.Made.Count,
                        Said = [.. said.Take(MostSaid), .. said.Count > MostSaid ? [string.Create(CultureInfo.InvariantCulture, $"and {said.Count - MostSaid} more")] : Array.Empty<string>()],
                    };
                }
                if (note.Length > 0)
                    Said?.Invoke($"{job.Ask.Name}: {name}: {note}", true);
            }
            lock (_gate)
            {
                (job.Drawn, job.Attempts) = (false, 0);
                job.At++;
            }
            Delete(job.Work);
            _options.Reached(string.Create(CultureInfo.InvariantCulture, $"run {job.At}"));
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (ExportException ex)
        {
            return (ExportStates.Failed, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "A set's files could not be read or written.");
            return (ExportStates.Failed, $"its files in the show's {FolderName} folder could not be read or written");
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "A set's step beside its workers faulted.");
            return (ExportStates.Failed, Unforeseen);
        }
    }

    /// <summary>The hash of each file a set is drawn from. A mesh or a map that is not there has none, for it may be of no output here; what plays
    /// has to be.</summary>
    private async Task<ImmutableArray<ExportSetInput>> ReadAsync(Job job, ExportSetAsk set, CancellationToken ct)
    {
        var read = ImmutableArray.CreateBuilder<ExportSetInput>();
        foreach (var input in set.Inputs)
        {
            Words(job, string.Create(CultureInfo.InvariantCulture, $"reading the show's files: {read.Count + 1} of {set.Inputs.Length}"));
            var hash = "";
            try
            {
                hash = await _hashes!.ReadAsync(input.Path, input.Sequence, ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MediaOpenException)
            {
                log.LogWarning(ex, "A file the set is drawn from could not be read.");
                if (input.Part == StampPart.Media)
                    throw new ExportException($"{input.Name} is not on this machine, or could not be read", ex);
            }
            read.Add(new ExportSetInput(input.Id, input.Name, hash));
        }
        await KeepHashesAsync();
        return read.ToImmutable();
    }

    /// <summary>The set whole: what it was drawn from read once more where it was written since, its set.json, its place, and then the sets before
    /// it taken away.</summary>
    private async Task<(string State, string Words)?> LandAsync(Job job, ExportSetAsk set, CancellationToken ct)
    {
        var drawnFrom = job.Read;
        var now = await ReadAsync(job, set, ct);
        if (now.Zip(drawnFrom).FirstOrDefault(f => f.First.Sha256 != f.Second.Sha256) is { First: { } changed })
            return (ExportStates.Failed, $"{changed.Name} was changed while its files were made");
        Words(job, "taking its place");
        var wall = _engine!.Services.Wall.UnixMs;
        var exports = Path.GetDirectoryName(job.Folder)!;
        var stamp = ExportStamp.Of(set.Project, set.Plan.Used, set.Inputs.Zip(drawnFrom, (i, r) => new StampFile(i.Id, i.Part, r.Sha256)), set.Plan.Judged);
        var name = FreeName(exports, job.Ask.File, "");
        var made = new ExportSet(ExportSet.Current, BuildInfo.Current.Version, job.Renderer, name, set.Project.Id, set.Project.Name, set.Plan.List.Id, set.Plan.List.Name,
            wall, set.Rate, job.Ask.Format.Id, set.UntilToldSeconds,
            [.. set.Plan.Runs.Zip(set.Parts, (r, part) => new ExportSetRun(r.Number, r.Of.Items[0].Item.Id, r.Of.Items[0].Item.Label,
                Math.Round(part.Request.Rate.TimeOf(part.Frames) / 1e9, 3), part.Frames, ExportReport.EndWord(r.Of.End), r.Words))],
            [.. job.Made], set.Plan.Without, set.NotInFiles, drawnFrom, stamp, set.ShowFile) { Skipped = set.Plan.Skipped };
        await File.WriteAllTextAsync(Path.Combine(job.Folder, ExportSet.FileName), made.Json(), ct);
        var sheet = ExportSheets.Of(made, set.Plan, set.Project, _engine.Services.Outputs, _options.Supervised()).Text();
        await File.WriteAllTextAsync(Path.Combine(job.Folder, ExportSheet.FileName), sheet, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);
        _options.Reached("written");
        await PlaceAsync(job.Folder, Path.Combine(exports, name), ct);
        // From here it is made, whatever comes.
        ImmutableArray<string> kept = [];
        try
        {
            foreach (var file in made.Files)
                _hashes!.Remember(Path.Combine(exports, name, file.Name), file.Sha256, file.Size);
            await KeepHashesAsync();
            _options.Reached("landed");
            kept = _sets!.Replace(job.Ask.Folder, made);
            _options.Reached("replaced");
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "The new set is in its place, and not all that follows was done.");
        }
        var place = $"{FolderName}/{name}";
        var weak = made.Files.Count(f => f.Note.Length > 0);
        lock (_gate)
        {
            _landed = true;
            job.View = job.View with
            {
                File = place,
                Frames = job.View.Of,
                Note = weak == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"{weak} of {made.Files.Length} files {(weak == 1 ? "has" : "have")} something said of {(weak == 1 ? "it" : "them")}"),
            };
        }
        var left = ExportReport.LeftOut(made.Without);
        return (ExportStates.Done, string.Create(CultureInfo.InvariantCulture, $"{place}, {made.Files.Length} file{(made.Files.Length == 1 ? "" : "s")}")
            + (job.View.Note.Length > 0 ? $", {job.View.Note}" : "") + (left.Length > 0 ? $"; not in them: {left}" : "")
            + (kept.IsEmpty ? "" : $"; the older {string.Join(", ", kept)} could not be taken away: something has it open"));
    }

    /// <summary>The folder to its place, at once. On Windows it does not go while anything has a file of it open, a virus scan of what was just
    /// written among them, so it is tried for a while.</summary>
    private async Task PlaceAsync(string folder, string place, CancellationToken ct)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                DurableFile.MoveFolderIntoPlace(folder, place);
                return;
            }
            catch (NotFlushedException ex)
            {
                log.LogWarning(ex, "The set is in its place, and the disk did not say it keeps it.");
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning(ex, "The set's folder could not take its name, try {Try} of {Of}.", tries, PlaceTries);
                if (tries == PlaceTries)
                    throw new ExportException($"its finished folder could not be moved into the show's {FolderName} folder: something has it open. The set before it is as it was", ex);
            }
            await Task.Delay(_options.Step, ct);
        }
    }

    private async Task KeepHashesAsync()
    {
        try
        {
            await _hashes!.SaveAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Lost time only: a hash that is not kept is made again.
            log.LogWarning(ex, "The exports' hashes could not be kept.");
        }
    }

    private void Words(Job job, string words)
    {
        lock (_gate)
            job.View = job.View with { Words = words };
        Changed();
    }

    /// <summary>What is known of the sets beside the show, looked at again where that is due, and for those who asked.</summary>
    private async Task LookAtSetsAsync(EngineCore engine)
    {
        var armed = engine.Services.ShowGate.Armed;
        List<TaskCompletionSource> lookers, readers;
        bool look;
        lock (_gate)
        {
            (lookers, readers) = ([.. _lookers], [.. _readers]);
            _lookers.Clear();
            look = _landed || lookers.Count > 0;
            _landed = false;
        }
        var read = false;
        if (_reading is { } reading)
        {
            if (armed)
                await reading.Stop.CancelAsync();
            if (reading.Over.IsCompleted)
            {
                reading.Stop.Dispose();
                _reading = null;
                read = true;
            }
        }
        try
        {
            if (await _sets!.StepAsync(engine, look || read || (_reading is null && readers.Count > 0), armed))
                Changed();
        }
        finally
        {
            lookers.ForEach(l => l.TrySetResult());
        }
        if (_reading is not null || readers.Count == 0)
            return;
        // What the reading could not read stays unknown: nobody waits for it twice.
        if (read || armed || _sets.Unread.IsEmpty)
        {
            lock (_gate)
                _readers.RemoveAll(readers.Contains);
            foreach (var reader in readers)
                reader.TrySetResult();
            return;
        }
        var stop = new CancellationTokenSource();
        var unread = _sets.Unread;
        _reading = (Task.Run(() => ReadUnreadAsync(unread, stop.Token), CancellationToken.None), stop);
    }

    private async Task ReadUnreadAsync(ImmutableArray<(string Path, bool Sequence)> files, CancellationToken ct)
    {
        try
        {
            foreach (var (path, sequence) in files)
            {
                try
                {
                    await _hashes!.ReadAsync(path, sequence, ct);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MediaOpenException)
                {
                    log.LogWarning(ex, "A file of an export set could not be read.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The show was armed: what was read by then is known.
        }
        await KeepHashesAsync();
    }

    /// <summary>Looks at the sets beside the show. With <paramref name="whole"/> every file of theirs that is not known is read, off every lane, and
    /// that goes on where the one who asked does not wait for it.</summary>
    public Task LookAsync(bool whole, CancellationToken ct)
    {
        if (_engine is null || _stop.IsCancellationRequested)
            return Task.CompletedTask;
        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
            (whole ? _readers : _lookers).Add(over);
        Kick();
        return over.Task.WaitAsync(ct);
    }

    private void Start(Job job)
    {
        string? failed;
        try
        {
            var part = job.Part;
            Directory.CreateDirectory(job.Work);
            failed = DiskFull(job, part.SoundBytes);
            if (failed is null)
            {
                var request = Path.Combine(job.Work, RequestName);
                new ExportJob(part.Request, part.Frames, part.Files) { Format = job.Ask.Format.Id }.Write(request);
                lock (_gate)
                {
                    (job.Holds, job.Whole, job.FailedWords) = (false, null, "");
                    job.Notes.Clear();
                    job.Attempts++;
                    job.View = job.View with { State = ExportStates.Drawing, Words = job.Of("making ready"), Frames = job.Before, Fps = 0 };
                }
                var worker = ExportSupervisor.Start(_options, request, e => Heard(job, e), log);
                bool cancelled;
                lock (_gate)
                {
                    job.Worker = worker;
                    cancelled = job.Fate is not null;
                }
                if (cancelled)
                    worker.Kill();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The export's folder could not be written.");
            failed = $"the show's {FolderName} folder could not be written";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            log.LogWarning(ex, "The export worker did not start.");
            failed = "its worker did not start";
        }
        if (failed is not null)
            Leave(job, (ExportStates.Failed, failed));
        else
            Changed();
    }

    /// <summary>Why the disk takes no more; null while it does.</summary>
    /// <param name="wants">What the job is about to write whose size is known.</param>
    private string? DiskFull(Job job, long wants = 0)
    {
        try
        {
            var free = _options.Free(job.Folder);
            return free <= LeastFree ? string.Create(CultureInfo.InvariantCulture, $"the disk has {free / 1e9:0.0} GB left, and an export leaves it {LeastFree / 1e9:0}")
                : free - wants <= LeastFree ? string.Create(CultureInfo.InvariantCulture,
                    $"the disk has {free / 1e9:0.0} GB left, its sound takes {wants / 1e9:0.0} while the file is made, and an export leaves it {LeastFree / 1e9:0}")
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            log.LogWarning(ex, "The free space beside the show could not be read.");
            return "how much room the show's disk has could not be read";
        }
    }

    private static string Drawn(long frames, long of) => string.Create(CultureInfo.InvariantCulture, $"{frames} of {of} frames");

    /// <summary>A worker's line, on its reader's thread.</summary>
    private void Heard(Job job, WorkerEvent e)
    {
        string? said = null;
        lock (_gate)
        {
            var v = job.View;
            var (before, of) = (job.Before, job.Part.Frames);
            switch (e.Kind)
            {
                case "hello" when e.Gl is { Length: > 0 } renderer:
                    job.Renderer = renderer;
                    break;
                case "progress":
                    v = v with
                    {
                        Frames = before + e.Frames,
                        Fps = e.Fps,
                        Words = job.Of(e.Frames == e.Of ? job.Part.Files.Length == 1 ? "reading its file back" : "reading its files back" : Drawn(e.Frames, e.Of)),
                    };
                    break;
                case "held":
                    v = v with { State = e.On ? ExportStates.Held : ExportStates.Drawing, Frames = before + e.Frames, Fps = 0, Words = job.Of(Drawn(e.Frames, of)) };
                    said = $"{v.Name} " + job.Of(string.Create(CultureInfo.InvariantCulture, $"{(e.On ? "held" : "goes on")} at frame {e.Frames}")) + (e.On && _waits is { } why ? " — " + why : "");
                    break;
                case "done":
                    // One line for each output: the part is whole with the last of them.
                    job.Notes[e.Job] = e.Note;
                    job.Whole = job.Notes.Count == job.Part.Files.Length;
                    if (job.Ask.Set is null)
                        v = v with { Note = e.Note };
                    break;
                case "failed":
                    job.Whole = false;
                    job.FailedWords = e.Words;
                    break;
            }
            job.View = v;
        }
        if (said is not null)
            Said?.Invoke(said, true);
        Changed();
    }

    /// <summary>A job whose worker has gone.</summary>
    private void Ended(Job job, int? exit)
    {
        (string State, string Words)? fate;
        bool whole;
        var drawn = false;
        lock (_gate)
        {
            job.Worker = null;
            fate = job.Fate;
            whole = fate?.State != ExportStates.Cancelled && exit == 0 && job.Whole == true;
            // A set's files are read and set beside the others next, and a show armed meanwhile finds it so. What was meant for the worker ends with it: a cancel
            // is read here, or comes to a job without one.
            if (whole && job.Ask.Set is not null)
                (drawn, job.Drawn, job.Fate) = (true, true, null);
        }
        if (drawn)
        {
            _options.Reached(string.Create(CultureInfo.InvariantCulture, $"drawn {job.At + 1}"));
            return;
        }
        if (whole)
            fate = Land(job);
        else if (fate?.State == ExportStates.Queued)
            job.Attempts--;
        else if (fate is null && job.Whole == false)
            fate = (ExportStates.Failed, Here(job, job.Of(job.FailedWords)));
        else if (fate is null)
        {
            var code = exit is { } c ? string.Create(CultureInfo.InvariantCulture, $" (exit code {c})") : "";
            fate = job.Attempts < MostAttempts ? (ExportStates.Queued, $"its worker ended without a word{code}: it starts again")
                : (ExportStates.Failed, job.Of(string.Create(CultureInfo.InvariantCulture, $"its worker ended without a word {MostAttempts} times{code}")));
        }
        Leave(job, fate.Value);
    }

    /// <summary>The whole file to its name among the show's exports, never over another.</summary>
    private (string, string) Land(Job job)
    {
        var folder = Path.GetDirectoryName(job.Folder)!;
        var name = FreeName(folder, job.Ask.File, job.Ask.Format.Ending);
        try
        {
            DurableFile.MoveIntoPlace(Path.Combine(job.Folder, job.Ask.Picture), Path.Combine(folder, name), overwrite: false);
            lock (_gate)
                job.View = job.View with { File = $"{FolderName}/{name}", Made = 1 };
            return (ExportStates.Done, $"{FolderName}/{name}" + (job.View.Note.Length > 0 ? $", {job.View.Note}" : ""));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The finished export could not take its name.");
            return (ExportStates.Failed, $"its finished file could not be moved into the show's {FolderName} folder");
        }
    }

    /// <summary>A name with the time in it that nothing in a folder has.</summary>
    private string FreeName(string folder, string word, string ending)
    {
        var name = word + "-" + DateTimeOffset.FromUnixTimeMilliseconds(_engine!.Services.Wall.UnixMs).ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var free = name + ending;
        for (var n = 2; Path.Exists(Path.Combine(folder, free)); n++)
            free = string.Create(CultureInfo.InvariantCulture, $"{name}-{n}{ending}");
        return free;
    }

    /// <summary>What a worker said without the folders of this machine.</summary>
    private static string Here(Job job, string words) =>
        words.Replace(job.Work + Path.DirectorySeparatorChar, "", StringComparison.Ordinal).Replace(job.Folder + Path.DirectorySeparatorChar, "", StringComparison.Ordinal)
            .Replace(job.Ask.Folder + Path.DirectorySeparatorChar, "", StringComparison.Ordinal);

    /// <summary>The job let go of: its folder deleted, then its end said, or its place in the queue taken again, a set's with the runs it has.</summary>
    private void Leave(Job job, (string State, string Words) fate)
    {
        // A run that is drawn and not yet read is whole: its worker has gone.
        if (ExportStates.IsOver(fate.State) || !job.Drawn)
            Delete(ExportStates.IsOver(fate.State) ? job.Folder : job.Work);
        lock (_gate)
        {
            _making = null;
            // A cancel that came while it ended.
            if (job.Fate is { State: ExportStates.Cancelled } cancelled)
                fate = fate.State == ExportStates.Done ? fate : cancelled;
            job.Fate = null;
            if (ExportStates.IsOver(fate.State))
                End(job, fate.State, fate.Words);
            else
                job.View = job.View with { State = fate.State, Words = fate.Words, Frames = job.Before, Fps = 0 };
        }
        if (fate.State != ExportStates.Queued)
            Said?.Invoke($"{job.Ask.Name} {fate.State}: {fate.Words}", fate.State == ExportStates.Done);
        else
            Said?.Invoke($"{job.Ask.Name} " + (fate.Words.Length > 0 ? fate.Words : "ended: the show is armed; it starts again once it is not"), false);
        Changed();
        Kick();
    }

    /// <summary>Under the gate.</summary>
    private void End(Job job, string state, string words)
    {
        _open.Remove(job);
        job.View = job.View with { State = state, Words = words };
        _over.Insert(0, job);
        if (_over.Count > EndedKept)
            _over.RemoveAt(EndedKept);
        job.Over.TrySetResult();
    }

    /// <summary>Deletes what this node, killed, left beside the show: folders of its own naming that belong to no job here.</summary>
    private void Sweep(EngineCore engine)
    {
        var show = engine.ProjectFolderForFiles;
        if (show is null || show == _swept)
            return;
        var folder = Path.Combine(show, FolderName);
        HashSet<string> mine;
        lock (_gate)
            mine = [.. _open.Select(j => j.Folder)];
        var gone = !Directory.Exists(folder) || Directory.GetDirectories(folder, $"ex*-{engine.Services.Settings.NodeId}{PartEnding}")
            .Where(left => !mine.Contains(left)).Aggregate(true, (all, left) => Delete(left) && all);
        if (gone)
            _swept = show;
    }

    private bool Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Its worker did not go, or something reads it: the next step tries again.
            log.LogDebug(ex, "An export's folder could not be deleted yet.");
            _swept = null;
            return false;
        }
    }

    private void Kick() => _kick.TrySetResult();

    private void Changed() => _engine?.FactsChanged();

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _loop;
        if (_reading is { } reading)
        {
            await reading.Stop.CancelAsync();
            await reading.Over;
            reading.Stop.Dispose();
        }
        if (_making is { } job)
        {
            if (job.Worker is { } worker)
            {
                worker.Kill();
                await worker.Gone;
            }
            if (job.Side is { } side)
            {
                await job.SideStop!.CancelAsync();
                await ((Task)side).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                job.SideStop.Dispose();
            }
        }
        List<Job> open;
        lock (_gate)
        {
            open = [.. _open];
            _lookers.Concat(_readers).ToList().ForEach(w => w.TrySetResult());
        }
        open.ForEach(j => Delete(j.Folder));
        _hashes?.Dispose();
        _stop.Dispose();
    }
}
