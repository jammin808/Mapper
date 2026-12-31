using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using PlayMap.Core.Bus;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Rendering;
using PlayMap.Render.Effects;
using PlayMap.Render.Engine;
using PlayMap.Render.Generators;

namespace PlayMap.Engine.Export;

/// <summary>Why an export cannot go on, in words that name what was not there and when.</summary>
public sealed class ExportException(string words, Exception? inner = null) : Exception(words, inner);

/// <summary>A show drawn frame by frame, off the air: an engine and a render host of its own on a clock set by hand, headless, built from an
/// <see cref="ExportRequest"/> alone. A frame is the air's for the same instant to the byte. One that lacks anything (a source's frame, an
/// effect, a generator, a map) throws an <see cref="ExportException"/> that names it; nothing is drawn black or held in its place.
///
/// <para>Before the first frame the show's own first instant is drawn, unseen, until its meshes, blend and measured maps are in use, every
/// effect any cue could draw is compiled and every generator has settled; then what effects fed back is let go of. One caller at a
/// time.</para></summary>
internal sealed class ExportEngine : IAsyncDisposable
{
    /// <summary>How long the show has to be ready to draw, and a generator met later to settle.</summary>
    private static readonly TimeSpan ReadyWait = TimeSpan.FromSeconds(30);

    private readonly ExportRequest _request;
    private readonly ManualClock _clock;
    private readonly EngineCore _engine;
    private readonly RenderHost _host;
    private readonly Project _project;
    private readonly ImmutableArray<FxSlot> _slots;
    private readonly byte[][] _pictures;

    // The frame the lanes were last moved to; -1 before the run's GO.
    private long _at = -1;

    private ExportEngine(ExportRequest request, ManualClock clock, EngineCore engine, RenderHost host)
    {
        (_request, _clock, _engine, _host) = (request, clock, engine, host);
        _project = engine.Store.Project;
        _slots = [.. _project.FxChains().SelectMany(c => c.IsEmpty ? [] : c.Slots)];
        _pictures = [.. request.Outputs.Select(id => _project.FindOutput(id) is { } o ? new byte[o.Width * o.Height * 4]
            : throw new ExportException($"the show has no output {id}"))];
    }

    /// <summary>What draws it: the graphics driver by its own name.</summary>
    public string Renderer => _host.RendererName;

    /// <summary>The engine once the show is ready to draw its first frame.</summary>
    public static async Task<ExportEngine> StartAsync(ExportRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var project = ProjectJson.Deserialize(request.Project);
        var host = RenderHost.TryCreate(RenderHostOptions.Default with
        {
            Windows = false,
            Steps = true,
            Engine = new RenderEngineOptions { GpuTiming = false },
        }, out var why) ?? throw new ExportException(why);
        EngineCore? core = null;
        try
        {
            var clock = new ManualClock();
            core = new EngineCore(new EngineServices(NodeSettings.CreateDefault("Export") with { NodeId = request.NodeId, Token = "" }, clock,
                new ShowWallClock(clock, 0), new NetworkClock(clock), new ExportMedia(request.Files), host, NullBackends.Instance,
                NullBackends.Instance, null, null, request.ProjectFolder), project);
            host.Start(core);
            var engine = new ExportEngine(request, clock, core, host);
            await engine.ReadyAsync(ct).ConfigureAwait(false);
            return engine;
        }
        catch
        {
            await CloseAsync(host, core).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Frame k of the run, at <see cref="FrameRate.TimeOf"/>: each output asked for as BGRA bytes, top row first, in the request's
    /// order, good until the next call. Frames are asked for in any order; what feeds back is right only in theirs.</summary>
    public async Task<IReadOnlyList<byte[]>> FrameAsync(long frame, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        await MoveAsync(frame).ConfigureAwait(false);
        var waited = Stopwatch.StartNew();
        // A field of particles met in a later cue runs its past in over several draws of the one instant, where the air would hold a picture.
        while (await StepAsync(Look, ct).ConfigureAwait(false) is { } unsettled)
        {
            if (waited.Elapsed > ReadyWait)
                throw new ExportException($"{unsettled} at {Instant(frame)} after {ReadyWait.TotalSeconds:0} s");
        }
        return _pictures;
    }

    private async Task ReadyAsync(CancellationToken ct)
    {
        await MoveAsync(0).ConfigureAwait(false);
        var waited = Stopwatch.StartNew();
        while (await StepAsync(LookReady, ct).ConfigureAwait(false) is { } missing)
        {
            if (waited.Elapsed > ReadyWait)
                throw new ExportException($"the show was not ready to draw after {ReadyWait.TotalSeconds:0} s: {missing}");
            await Task.Delay(5, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The run's playlists as the lane has them at a frame's instant, ticked at every frame up to it; from the GO again when the frame
    /// is before the last.</summary>
    private Task MoveAsync(long frame) => _engine.Lane.RunAsync(() =>
    {
        if (_at < 0 || frame < _at)
        {
            foreach (var (listId, first) in _request.Starts)
            {
                var list = _project.FindPlaylist(listId) ?? throw new ExportException($"the show has no playlist {listId}");
                // Cued first: a GO on a cued item cuts in, whatever its transition and whatever played before.
                _engine.Playback.Cue(list, first, 0);
                var (ok, words) = _engine.Playback.Go(list, first, 0);
                if (!ok)
                    throw new ExportException(words);
            }
            _at = 0;
        }
        while (_at < frame)
            _engine.Playback.Tick(_project, _request.Rate.TimeOf(++_at));
        _clock.NowNs = _request.Rate.TimeOf(frame);
    });

    private async Task<string?> StepAsync(Func<RenderEngine, string?> look, CancellationToken ct)
    {
        try
        {
            return await _host.StepAsync(look).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ExportException(NoFolder(ex is ExportException ? ex.Message : $"the frame at {Instant(_at)} could not be drawn: {ex.Message}"), ex);
        }
    }

    /// <summary>Words that go to everyone who sees the job: a file by its name, not where this machine keeps it.</summary>
    private string NoFolder(string words) =>
        NoFolder(words, [.. _request.Files.Select(f => f.Location), .. _request.ProjectFolder is { Length: > 0 } show ? [show.TrimEnd('/', '\\') + "/."] : Array.Empty<string>()]);

    /// <summary>The words without the folders those files are in. A folder is taken out as it was written, with either separator: a decoder
    /// says a path as it was given, the system says it its own way, and on Windows both are one folder.</summary>
    internal static string NoFolder(string words, IEnumerable<string> files)
    {
        var folders = files.Select(f => f.TrimEnd('/', '\\')).Select(f => f[..(f.LastIndexOfAny(['/', '\\']) + 1)]).Where(f => f.Trim('/', '\\').Length > 0);
        // The longest first: a folder's own parent, taken out before it, would leave its name.
        foreach (var folder in folders.SelectMany(f => new[] { f, f.Replace('/', '\\'), f.Replace('\\', '/') }).Distinct().OrderByDescending(f => f.Length))
            words = words.Replace(folder, "", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        return words;
    }

    // ---- on the render thread, on the frame just drawn -----------------------------------------------------

    /// <summary>Reads the outputs of a frame with nothing wrong in it; what is still settling, else null.</summary>
    private string? Look(RenderEngine renderer)
    {
        Healthy(renderer);
        if (Drawn(renderer, FxSlotState.Compiling) is { } late)
            throw new ExportException($"the effect {Named(late)} was not compiled at {Instant(_at)}");
        if (Settling(renderer) is { } settling)
            return _slots.Any(s => Fx.Stats.TryGet(s.Id, out var live) && live.LastFrame == renderer.Frame && live.History)
                ? throw new ExportException($"{settling} at {Instant(_at)}, and an effect that feeds back is drawn with it: each frame of that is drawn once")
                : settling;
        for (var i = 0; i < _pictures.Length; i++)
            if (!renderer.ReadOutput(_request.Outputs[i], _pictures[i]))
                throw new ExportException($"{_request.Outputs[i]} drew nothing at {Instant(_at)}");
        return null;
    }

    /// <summary>What the show still waits for before its first frame, or null, with what its effects fed back let go of.</summary>
    private string? LookReady(RenderEngine renderer)
    {
        Healthy(renderer);
        if (Waits(renderer) is { } waits)
            return waits;
        Fx.Restart();
        return null;
    }

    private string? Waits(RenderEngine renderer)
    {
        if (!Fx.HoldsAll)
        {
            Fx.HoldsAll = true;
            return "its effects";
        }
        var stage = _host.Stage!;
        if (stage.LastProblem is { } problem)
            throw new ExportException(problem);
        if (_project.Stage.Meshes.Select(m => _engine.Meshes.Problem(m) is { } why ? $"{m.Name}: {why}" : null).FirstOrDefault(w => w is not null) is { } mesh)
            throw new ExportException(mesh);
        var measured = _engine.AlignFiles;
        if (measured.Settled.IsCompleted && measured.Current.Faults.FirstOrDefault() is { Key: { } output, Value: var fault })
            throw new ExportException($"{_project.FindOutput(output)?.Name ?? output}: {fault}");
        var blend = BlendInputs.Of(_project);
        return !stage.WhenSettledAsync(_engine.Store.Current.Revision).IsCompleted ? "its meshes"
            : !blend.IsEmpty && !blend.Equals(stage.BlendInUseFor) ? "its blend"
            : !measured.Settled.IsCompleted ? "its measured maps"
            : Fx.Lane.Pending > 0 || Drawn(renderer, FxSlotState.Compiling) is not null ? "its effects"
            : Settling(renderer);
    }

    /// <summary>Throws, naming it, when the frame lacks a picture, an effect or a generator, on any output: a blend's neighbour too.</summary>
    private void Healthy(RenderEngine renderer)
    {
        if (_host.Missed is { } missed)
            throw new ExportException(missed);
        if (renderer.SourceFault is { } dark)
            throw new ExportException($"{dark} at {Instant(_at)}");
        if (renderer.GeneratorFaults() is [var broken, ..])
            throw new ExportException($"{_project.Generators.FirstOrDefault(g => g.Id == broken.GeneratorId)?.Name ?? broken.GeneratorId} could not be drawn at {Instant(_at)}: {broken.Message}");
        if ((Drawn(renderer, FxSlotState.Faulted) ?? Drawn(renderer, FxSlotState.Missing)) is { } slot)
            throw new ExportException($"the effect {Named(slot)} could not be drawn at {Instant(_at)}: {(Fx.Stats.TryGet(slot.Id, out var live) ? live.Words : "")}");
    }

    private FxPass Fx => _engine.Fx.Pass!;

    /// <summary>The first effect this frame met in a state.</summary>
    private FxSlot? Drawn(RenderEngine renderer, FxSlotState state) =>
        _slots.FirstOrDefault(s => Fx.Stats.TryGet(s.Id, out var live) && live.LastFrame == renderer.Frame && live.State == state);

    private string? Settling(RenderEngine renderer) =>
        _project.Generators.FirstOrDefault(g => _engine.Content.Frame!.Stats.TryGet(g.Id, out var live) && live.LastFrame == renderer.Frame
            && live.State == GeneratorState.Warming) is { } g ? $"{g.Name} was still settling" : null;

    private static string Named(FxSlot slot) => slot.Name.Length > 0 ? slot.Name : slot.Kind;

    private string Instant(long frame) => string.Create(CultureInfo.InvariantCulture, $"{_request.Rate.TimeOf(frame) / 1e9:0.000} s");

    public ValueTask DisposeAsync() => CloseAsync(_host, _engine);

    private static async ValueTask CloseAsync(RenderHost host, EngineCore? engine)
    {
        await host.DisposeAsync().ConfigureAwait(false);
        if (engine is not null)
            await engine.DisposeAsync().ConfigureAwait(false);
    }
}
