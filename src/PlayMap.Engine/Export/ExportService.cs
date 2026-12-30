using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using PlayMap.Core.Export;
using PlayMap.Core.Led;
using PlayMap.Core.Media.Optimise;
using PlayMap.Core.Model;
using PlayMap.Core.Playback;
using PlayMap.Core.Storage;
using PlayMap.Engine.Host;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.VideoIo;
using PlayMap.Media.Export;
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

    /// <summary>Why this node makes no AV1 file, "" when it does; a test stands in an FFmpeg without its encoder.</summary>
    internal Func<string> NoAv1 { get; init; } = () => Av1File.Refusal;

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

/// <summary>One output asked for as a file.</summary>
/// <param name="Name">What a person calls it: the output, and the run.</param>
/// <param name="Line">The line that asks for it.</param>
/// <param name="Folder">The show's folder; the file lands in its <see cref="ExportService.FolderName"/>.</param>
/// <param name="File">The file's name without its time and its ending.</param>
public sealed record ExportAsk(ExportRequest Request, long Frames, string Name, string Line, string Folder, string File)
{
    public ExportFormat Format { get; init; } = ExportFormat.HapQ;

    /// <summary>What its file is called while it is made.</summary>
    internal string Picture => "picture" + Format.Ending;

    /// <summary>The bytes its sound takes beside the file while that is made.</summary>
    internal long SoundBytes => Request.Sound.IsEmpty ? 0 : ExportSound.Bytes(Request.Rate, Frames);
}

/// <summary>An export as STATE says it. <paramref name="Fps"/> is the worker's own measured speed, 0 while none is known.</summary>
/// <param name="File">The finished file's place in the show's folder.</param>
/// <param name="Note">What is weaker in a finished file ("soft at 0:01 (27 dB)").</param>
public sealed record ExportJobView(string Id, string Name, string Line, string State, string Words, long Frames, long Of, double Fps, string File, string Note)
{
    /// <summary>The seconds left at the measured speed; null when there is none to go by.</summary>
    public double? LeftS => State == ExportStates.Drawing && Fps > 0 ? Math.Round((Of - Frames) / Fps, 1) : null;
}

/// <param name="State">"idle", "waits", or the state of the job being made.</param>
/// <param name="Words">What is being made, or why nothing is just now.</param>
/// <param name="Jobs">The one being made first, then those that wait in their order, then the latest that ended.</param>
public sealed record ExportView(string State, string Words, ImmutableArray<ExportJobView> Jobs)
{
    /// <summary>The job being made, or the next.</summary>
    public ExportJobView? Job => Jobs.FirstOrDefault(j => !ExportStates.IsOver(j.State));

    /// <summary>The failed jobs nothing asked for since has put right.</summary>
    public IEnumerable<ExportJobView> Failures => Jobs.Where((j, i) => j.State == ExportStates.Failed
        && !Jobs.Take(i).Any(later => later.Line == j.Line && later.State is ExportStates.Done or ExportStates.Failed));
}

/// <summary>EXPORT OUTPUT on this node: a queue in memory, one job at a time, each by a worker process of its own
/// (<see cref="ExportWorker"/>). Nothing of the show waits for it.
///
/// <para>A job works in a folder of its own beside the show, <c>exports/&lt;job&gt;-&lt;node&gt;.part</c>, and its file takes its name in
/// <c>exports</c> only once it is whole and read back; however a job ends that folder goes with it, and one a node that was killed left
/// goes when that node next has the show. The worker is held between frames while anything moves in front of people, while a version of a clip
/// is made, and for a minute after the node dropped a frame beside it; it is ended when the show is armed, its job first in the queue
/// again. A failure the worker names ends the job, for the same request fails the same way; a worker that ends without a word is started
/// again, <see cref="MostAttempts"/> times in all.</para></summary>
public sealed class ExportService(ILogger log, ExportOptions? options = null) : IAsyncDisposable
{
    public const string FolderName = "exports";

    /// <summary>The space a show's disk is left with: an export that comes to it ends.</summary>
    public const long LeastFree = 10_000_000_000;

    public const int MostAttempts = 3;

    /// <summary>The most jobs open at a time, for each holds a copy of its show.</summary>
    public const int MostOpen = 50;

    /// <summary>The most ended jobs remembered.</summary>
    public const int EndedKept = 12;

    private const string PartEnding = ".part", RequestName = "request.json";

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
                if (_open.Count == 0)
                    return new ExportView("idle", "", jobs);
                var first = _open[0].View;
                return first.State == ExportStates.Queued ? new ExportView("waits", _waits ?? $"{first.Name} is next", jobs)
                    : new ExportView(first.State, first.State == ExportStates.Held ? _waits ?? $"{first.Name} goes on" : first.Words, jobs);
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
        _loop = LoopAsync(engine);
    }

    /// <summary>Takes a job into the queue; it waits there for <see cref="Release"/>, so nothing it journals comes before its verb's row.
    /// Answers null, and takes nothing, with <see cref="MostOpen"/> open.</summary>
    public string? Add(ExportAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        var id = "ex" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        lock (_gate)
        {
            if (_open.Count >= MostOpen)
                return null;
            _open.Add(new Job(id, ask)
            {
                Folder = Path.Combine(ask.Folder, FolderName, $"{id}-{ask.Request.NodeId}{PartEnding}"),
                View = new ExportJobView(id, ask.Name, ask.Line, ExportStates.Queued, "", 0, ask.Frames, 0, "", ""),
            });
        }
        Changed();
        return id;
    }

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
                    End(job, ExportStates.Cancelled, "cancelled");
                else
                    job.Worker?.Kill();
            }
        }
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
        while (!_stop.IsCancellationRequested)
        {
            var kick = _kick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                Sweep(engine);
                await StepAsync(engine);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "The export step faulted.");
            }
            await Task.WhenAny(kick.Task, (Task?)_making?.Worker?.Gone ?? kick.Task, Task.Delay(_options.Step, _stop.Token));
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
                Ended(job, await worker.Gone);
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
        if (_making is null && waits is null)
        {
            lock (_gate)
                _making = _open.FirstOrDefault(j => j.Released);
            if (_making is { } next)
                Start(next);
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

    private void Start(Job job)
    {
        string? failed;
        try
        {
            Directory.CreateDirectory(job.Folder);
            failed = DiskFull(job, job.Ask.SoundBytes);
            if (failed is null)
            {
                var request = Path.Combine(job.Folder, RequestName);
                new ExportJob(job.Ask.Request, job.Ask.Frames, [job.Ask.Picture]) { Format = job.Ask.Format.Id }.Write(request);
                lock (_gate)
                {
                    (job.Holds, job.Whole, job.FailedWords) = (false, null, "");
                    job.Attempts++;
                    job.View = job.View with { State = ExportStates.Drawing, Words = "making ready", Frames = 0, Fps = 0 };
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
            switch (e.Kind)
            {
                case "progress":
                    v = v with
                    {
                        Frames = e.Frames,
                        Fps = e.Fps,
                        Words = e.Frames == e.Of ? "reading its file back" : Drawn(e.Frames, e.Of),
                    };
                    break;
                case "held":
                    v = v with { State = e.On ? ExportStates.Held : ExportStates.Drawing, Frames = e.Frames, Fps = 0, Words = Drawn(e.Frames, v.Of) };
                    said = string.Create(CultureInfo.InvariantCulture, $"{v.Name} {(e.On ? "held" : "goes on")} at frame {e.Frames}") + (e.On && _waits is { } why ? " — " + why : "");
                    break;
                case "done":
                    job.Whole = true;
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
        lock (_gate)
        {
            job.Worker = null;
            fate = job.Fate;
        }
        if (fate?.State != ExportStates.Cancelled && exit == 0 && job.Whole == true)
            fate = Land(job);
        else if (fate?.State == ExportStates.Queued)
            job.Attempts--;
        else if (fate is null && job.Whole == false)
            fate = (ExportStates.Failed, Here(job, job.FailedWords));
        else if (fate is null)
        {
            var code = exit is { } c ? string.Create(CultureInfo.InvariantCulture, $" (exit code {c})") : "";
            fate = job.Attempts < MostAttempts ? (ExportStates.Queued, $"its worker ended without a word{code}: it starts again")
                : (ExportStates.Failed, string.Create(CultureInfo.InvariantCulture, $"its worker ended without a word {MostAttempts} times{code}"));
        }
        Leave(job, fate.Value);
    }

    /// <summary>The whole file to its name among the show's exports, never over another.</summary>
    private (string, string) Land(Job job)
    {
        var time = DateTimeOffset.FromUnixTimeMilliseconds(_engine!.Services.Wall.UnixMs).ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var folder = Path.GetDirectoryName(job.Folder)!;
        try
        {
            for (var n = 1; ; n++)
            {
                var name = string.Create(CultureInfo.InvariantCulture, $"{job.Ask.File}-{time}{(n == 1 ? "" : $"-{n}")}{job.Ask.Format.Ending}");
                if (Path.Exists(Path.Combine(folder, name)))
                    continue;
                DurableFile.MoveIntoPlace(Path.Combine(job.Folder, job.Ask.Picture), Path.Combine(folder, name), overwrite: false);
                lock (_gate)
                    job.View = job.View with { File = $"{FolderName}/{name}" };
                return (ExportStates.Done, $"{FolderName}/{name}" + (job.View.Note.Length > 0 ? $", {job.View.Note}" : ""));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The finished export could not take its name.");
            return (ExportStates.Failed, $"its finished file could not be moved into the show's {FolderName} folder");
        }
    }

    /// <summary>What a worker said without the folders of this machine.</summary>
    private static string Here(Job job, string words) =>
        words.Replace(job.Folder + Path.DirectorySeparatorChar, "", StringComparison.Ordinal).Replace(job.Ask.Folder + Path.DirectorySeparatorChar, "", StringComparison.Ordinal);

    /// <summary>The job let go of: its folder deleted, then its end said, or its place in the queue taken again.</summary>
    private void Leave(Job job, (string State, string Words) fate)
    {
        Delete(job.Folder);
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
                job.View = job.View with { State = fate.State, Words = fate.Words, Frames = 0, Fps = 0 };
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
        if (_making is { Worker: { } worker } job)
        {
            worker.Kill();
            await worker.Gone;
            Delete(job.Folder);
        }
        _stop.Dispose();
    }
}
