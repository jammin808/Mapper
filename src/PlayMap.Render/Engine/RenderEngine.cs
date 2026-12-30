using System.Globalization;
using System.Numerics;
using PlayMap.Core.Content;
using PlayMap.Core.Gpu;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Presentation;
using PlayMap.Core.Time;
using PlayMap.Render.Generators;
using PlayMap.Render.Generators.Skia;
using PlayMap.Render.Passes;
using PlayMap.Render.Projection;
using PlayMap.Render.Timing;
using SkiaSharp;

namespace PlayMap.Render.Engine;

/// <summary>How the engine renders.</summary>
public sealed record RenderEngineOptions(
    /// <summary>Dither the 8-bit output under half a code (exact codes stay exact).</summary>
    bool Dither = true,
    /// <summary>Stream video planes through pixel-unpack buffers.</summary>
    bool StreamUploads = true,
    /// <summary>Measure the GPU time of each output and generator (and of the effects of a pass made with the renderer's choice)
    /// between timestamps; off, the renderer writes no timestamp.</summary>
    bool GpuTiming = true);

/// <summary>A preview a viewer asked for: a view id, the ring it goes to, its size (at most the ring's), and
/// what it shows — an output's finished picture (<see cref="OutputId"/>), the editor's free view (<see cref="Editor"/>), or what a
/// projector puts on the wall (<see cref="ProjectorId"/>: its picture of the stage through the lens lookup of the output that drives
/// it, before that output's warp, blend, mask and trim, black where it lights nothing). An editor's view with
/// <see cref="Smooth"/> is drawn at twice the size and averaged into its picture, its content still asked for at the picture's size;
/// <see cref="Missing"/> takes the sources it shows that have no picture.</summary>
public sealed record PreviewRequest(string ViewId, PreviewRingWriter Ring, int Width, int Height, string? OutputId = null, EditorCamera? Editor = null,
    string? ProjectorId = null, bool Smooth = false, ISet<SourceRef>? Missing = null, (int Width, int Height)? Content = null);

/// <summary>The renderer the engine drives: once a frame, <see cref="Render"/> draws every enabled output of
/// the project snapshot — sources, canvases, the projector pass, the output stage — into the output's
/// finished picture, records it into the output's presenter (<see cref="IOutputPresenter"/>), if one is attached, submits the
/// frame's list and presents; then <see cref="Preview"/> renders the views viewers asked for and reads them back without
/// stalling. Every output keeps a <see cref="PresentClock"/>: the pacing presenter's is fitted to its vblanks, the others count
/// against their own refresh (<see cref="Present"/>).
///
/// It draws through the device's frame list (<see cref="IGpuDevice.BeginFrame"/> to <see cref="IGpuDevice.Submit"/>): each draw a
/// program and one <see cref="DrawState"/>, in a pass over its target, its constants set by name through the program's layout; a
/// preview asked for after the frame draws in a frame of its own.
///
/// Threading: everything here runs on the render thread that made the device; providers are called on it and must not block.
/// Blackout is checked before any content code runs. A faulting generator draws its error card; nothing a source or generator
/// throws escapes a frame. The frame path reuses its targets, buffers and arrays; it allocates nothing once warm.</summary>
public sealed class RenderEngine : IDisposable
{
    private const int PreviewIdleFrames = 120;

    private sealed class OutputState : IDisposable
    {
        public RenderTarget? Final;
        /// <summary>The picture a hold keeps, at full level: the output's finished picture is made from it at each frame's gain. Made
        /// with <see cref="Final"/>, so a freeze makes nothing.</summary>
        public RenderTarget? Held;
        public RenderTarget? Projector;
        public IOutputPresenter? Window;
        public FramePacer Pacer = new(60);
        /// <summary>The output's vblank truth and ledger: measured on the pacing presenter, counted against the output's own
        /// refresh otherwise (offscreen included).</summary>
        public PresentClock Clock = new(60, measured: false, PresentPath.Offscreen);
        /// <summary>The refresh an offscreen output is measured against (its configured rate).</summary>
        public double OffscreenHz;
        public GpuSpanTimer? Timer;
        public bool HasPicture;
        /// <summary><see cref="Held"/> is the picture this output holds, also under a blackout or a raw frame that lies over it.</summary>
        public bool Holding;
        /// <summary>The air itself holds it, not only a line that waits.</summary>
        public bool Kept;
        /// <summary>The picture up is a blackout's black.</summary>
        public bool Blacked;
        /// <summary>The frame the picture it holds was drawn on for the hold.</summary>
        public long TookFrame = -1;
        /// <summary>The frame its picture was last drawn on, for a hold or not.</summary>
        public long DrewFrame = -1;
        /// <summary>The air's gain in <see cref="Final"/>; NaN while something else lies over the picture it holds.</summary>
        public float FinalGain = 1;
        /// <summary>The picture up is a raw frame, not the show's: a freeze has nothing of the show to hold.</summary>
        public bool Raw;
        public long LastFrame;
        public double RenderMs;
        public GpuTexture? IdentifyCard;
        public GeneratorContext IdentifyKey;
        /// <summary>Whole frames the output's picture is held back to light with the slowest display, and what is left over (ms).</summary>
        public int DelayFrames;
        public double ResidualMs;
        /// <summary>The pictures the delay holds (d + 1 of the output's size; none at 0).</summary>
        public readonly DelayRing<RenderTarget> Ring = new();
        /// <summary>The renderer's frame the ring was last written in (a frame between that and this one breaks its sequence).</summary>
        public long RingFrame = -1;
        /// <summary>The picture presented this frame (the ring's tail, or the finished picture with no delay).</summary>
        public GpuTexture? Shown;
        public RenderTarget? ShownTarget;
        /// <summary>The window holds this frame's picture, recorded and not yet presented.</summary>
        public bool Recorded;

        public void Dispose()
        {
            Ring.Dispose();
            Final?.Dispose();
            Held?.Dispose();
            Projector?.Dispose();
            IdentifyCard?.Dispose();
        }
    }

    private sealed class PreviewState : IDisposable
    {
        public required RenderTarget Target { get; init; }
        public required IReadbackRing Readback { get; init; }
        public required PreviewRingWriter Ring { get; set; }
        public long LastFrame;

        /// <summary>A projector view's own picture before the lens lookup (at the view's size), or a smooth editor view's before it is
        /// averaged (at twice the view's size); made on the first frame that needs it.</summary>
        public RenderTarget? Picture;

        public void Dispose()
        {
            Readback.Dispose();
            Target.Dispose();
            Picture?.Dispose();
        }
    }

    /// <summary>A copy of a picture into a delay ring's or a preview's target: opaque, every texel written.</summary>
    private static readonly DrawState Copied = DrawState.Opaque;

    /// <summary>The identify card over an output: premultiplied, as Skia draws it.</summary>
    private static readonly DrawState Card = FrameLists.Quads(BlendMode.Premultiplied);

    /// <summary>The engine's own draws: an output's picture copied into its delay ring and into a preview, an identify card over an
    /// output's final picture.</summary>
    internal static void Pipelines(PipelineList keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        keys.Add("blit", Copied, TargetShape.Rgba8, TargetShape.Rgba8Depth);
        keys.Add("quad", Card, TargetShape.Rgba8);
    }

    private readonly IGpuDevice _device;
    private readonly RenderEngineOptions _options;
    private readonly ProgramId _blit;
    private readonly RenderServices _services;
    private readonly GeneratorHost _generators;
    private readonly SourceResolver _sources;
    private readonly GpuCaches _caches;
    private readonly StageRenderer _stage;
    private readonly OutputStage _outputStage;
    private readonly Dictionary<string, OutputState> _outputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PreviewState> _previews = new(StringComparer.Ordinal);
    private readonly List<string> _stale = [];
    private readonly List<string> _paceOrder = [];
    private Project? _project;
    private System.Collections.Immutable.ImmutableArray<IFramePass> _passesGiven;
    private IFramePass[] _passes = [];
    private IStageResources _resources = EmptyStageResources.Instance;
    private GeneratorFrame _generatorFrame;
    private long _leaderNs;
    private bool _disposed;

    public RenderEngine(IGpuDevice device, RenderEngineOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
        _options = options ?? new RenderEngineOptions();
        _blit = device.Programs.Id("blit");
        _services = new RenderServices(device) { GpuTiming = _options.GpuTiming };
        _generators = new GeneratorHost(_services);
        _sources = new SourceResolver(_services, _generators, _options.StreamUploads);
        _caches = new GpuCaches(_services);
        _stage = new StageRenderer(_services, _caches);
        _outputStage = new OutputStage(_services);
    }

    /// <summary>The device the renderer draws on.</summary>
    public IGpuDevice Device => _device;

    /// <summary>Whether the renderer times its GPU work (outputs, generators, and the effects a pass made with it): only a renderer
    /// that does writes the device's timestamps.</summary>
    public bool GpuTiming => _options.GpuTiming;

    /// <summary>The value the last frame's submit signalled (<see cref="FenceValue.None"/> before the first frame): a wait on it is a
    /// wait for every output that frame drew.</summary>
    public FenceValue Submitted { get; private set; } = FenceValue.None;

    /// <summary>Frames rendered.</summary>
    public long Frame { get; private set; }

    /// <summary>The node's frame code tag, on every output's context and preview; 0 until the host says it. Render thread.</summary>
    public int NodeTag { get; set; }

    /// <summary>Video uploads done (all sources; a repeated generation is not one).</summary>
    public int VideoUploads => _sources.VideoUploads;

    /// <summary>Meshes uploaded (a mesh instance the stage keeps handing back is uploaded once).</summary>
    public int MeshUploads => _caches.MeshUploads;

    /// <summary>Generators made and in use, each size of one by itself.</summary>
    public int Generators => _sources.Generators;

    /// <summary>Warp meshes uploaded (a warp instance the stage keeps handing back is uploaded once).</summary>
    public int WarpUploads => _caches.WarpUploads;

    /// <summary>The generators faulted now (each shows its error card until its settings change).</summary>
    public IReadOnlyList<GeneratorFault> GeneratorFaults() => _generators.Faults();

    /// <summary>The first output of the last frame that is black because its picture could not be drawn, and why; null when every one was.
    /// Render thread.</summary>
    public string? SourceFault { get; private set; }

    /// <summary>How long <see cref="WarmUp"/> waits for the device's warm-up; what it has not made by then its first draw makes.</summary>
    public static readonly TimeSpan WarmUpBound = TimeSpan.FromSeconds(20);

    /// <summary>Makes now every pipeline the frame's passes list (<see cref="FramePipelines"/>), so the first show frame makes none. The
    /// device's warm-up moves on frame by frame, so empty frames are submitted until it answers or <see cref="WarmUpBound"/> passes,
    /// numbered from <see cref="long.MinValue"/> up: below every frame the engine draws, each above the last. A pipeline the device
    /// could not make (a program its driver refuses) fails the warm-up with the device's words (a <see cref="GpuException"/>): the
    /// renderer does not start with a pipeline a pass will draw that no frame could make. Past the bound the warm-up is let go and null
    /// answered: what it had not made, its first draw makes (counted). Render thread, before the first frame.</summary>
    public PipelineWarmResult? WarmUp()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var keys = FramePipelines.Of(_device).Keys;
        using var stop = new CancellationTokenSource();
        var warm = _device.Pipelines.WarmAsync(keys, stop.Token);
        var until = MonoClock.Instance.NowNs + (long)(WarmUpBound.TotalMilliseconds * 1e6);
        var spin = default(SpinWait);
        var label = long.MinValue;
        while (!warm.IsCompleted && MonoClock.Instance.NowNs < until)
        {
            _device.Submit(_device.BeginFrame(++label));
            spin.SpinOnce(sleep1Threshold: 10);
        }
        if (!warm.IsCompleted)
        {
            stop.Cancel();
            return null;
        }
        if (!warm.IsCompletedSuccessfully)
            throw new GpuException(string.Create(CultureInfo.InvariantCulture,
                $"the device's warm-up of {keys.Count} pipelines did not finish: {warm.Exception?.GetBaseException().Message ?? "cancelled"}"));
#pragma warning disable VSTHRD002 // The warm-up has completed (IsCompletedSuccessfully): Result reads it, it never waits.
        var result = warm.Result;
#pragma warning restore VSTHRD002
        if (result.Failed.Length > 0)
            throw new GpuException(string.Create(CultureInfo.InvariantCulture,
                $"the device could not make {result.Failed.Length} of the {result.Asked} pipelines the passes draw: {string.Join("; ", result.Failed)}"));
        return result;
    }

    /// <summary>Shows an output through a presenter (a window). The first presenter attached paces the loop (its present waits
    /// for the vertical blank); the others present at once, so one thread driving several windows waits once a frame.
    /// The output's presents are measured against <paramref name="refreshHz"/>, its display's refresh (60 when the
    /// platform does not say).</summary>
    public void Attach(string outputId, IOutputPresenter window, double refreshHz = 0)
    {
        ArgumentNullException.ThrowIfNull(window);
        var st = State(outputId);
        st.Window = window;
        st.Recorded = false;
        var hz = refreshHz > 1 && double.IsFinite(refreshHz) ? refreshHz : 60;
        if (Math.Abs(st.Pacer.NominalHz - hz) > 1e-6)
            st.Pacer = new FramePacer(hz);
        st.Clock = new PresentClock(hz, measured: false, window.Path);
        if (!_paceOrder.Contains(outputId))
            _paceOrder.Add(outputId);
        RepickPacer();
    }

    /// <summary>Stops presenting an output into its window (the caller disposes the window); it counts offscreen from now.</summary>
    public void Detach(string outputId)
    {
        if (_outputs.TryGetValue(outputId, out var st) && st.Window is not null)
        {
            st.Window = null;
            st.Recorded = false;
            st.Clock = new PresentClock(st.OffscreenHz > 1 ? st.OffscreenHz : 60, measured: false, PresentPath.Offscreen);
        }
        _paceOrder.Remove(outputId);
        RepickPacer();
    }

    private void RepickPacer()
    {
        var first = true;
        foreach (var id in _paceOrder)
        {
            if (!_outputs.TryGetValue(id, out var st) || st.Window is null)
                continue;
            st.Window.SetSwapInterval(first ? 1 : 0);
            st.Clock.SetMeasured(first);
            first = false;
        }
    }

    /// <summary>An output's finished picture this frame (8-bit, top row first) — what a pass that taps the output (a send, an LED
    /// map) reads, whatever delay its display has; null before it was drawn.</summary>
    public GpuTexture? OutputPicture(string outputId) =>
        _outputs.TryGetValue(outputId, out var st) && st.HasPicture ? st.Final?.Color : null;

    /// <summary>The picture an output holds, at full level: its <see cref="OutputPicture"/> before the air's gain. Null while it holds
    /// none.</summary>
    public GpuTexture? HeldPicture(string outputId) =>
        _outputs.TryGetValue(outputId, out var st) && st.HasPicture && st.Holding ? st.Held?.Color : null;

    /// <summary>True on the frame an output drew the picture it holds from then on.</summary>
    public bool TookPicture(string outputId) => _outputs.TryGetValue(outputId, out var st) && st.Holding && st.TookFrame == Frame;

    /// <summary>True on a frame that drew the output's picture, also under a hold: the one it keeps from then on, or its first.</summary>
    public bool DrewPicture(string outputId) => _outputs.TryGetValue(outputId, out var st) && st.DrewFrame == Frame;

    /// <summary>An output's picture as it went to its display this frame: with a delay, the one drawn that many frames ago — what the
    /// previews show; null before it was drawn.</summary>
    public GpuTexture? PresentedPicture(string outputId) =>
        _outputs.TryGetValue(outputId, out var st) && st.HasPicture ? st.Shown ?? st.Final?.Color : null;

    /// <summary>Holds an output's picture back whole frames (per-output latency: the faster displays wait for the slowest), with the
    /// residual its clock reports. Render thread; the ring's pictures are made at its next frame when the delay changes.</summary>
    public void SetDelay(string outputId, int frames, double residualMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        var st = State(outputId);
        st.DelayFrames = Math.Min(frames, LatencyPlan.MaxDelayFrames);
        st.ResidualMs = residualMs;
    }

    /// <summary>Reads an output's finished picture back synchronously as BGRA (tests and snapshots only).</summary>
    public bool ReadOutput(string outputId, Span<byte> bgra)
    {
        if (!_outputs.TryGetValue(outputId, out var st) || st.Final is null || !st.HasPicture)
            return false;
        _device.ReadNow(st.Final, bgra);
        return true;
    }

    /// <summary>Reads back the picture an output presented this frame (its delay ring's tail; the finished picture with no delay),
    /// BGRA, synchronously (tests only).</summary>
    public bool ReadPresented(string outputId, Span<byte> bgra)
    {
        if (!_outputs.TryGetValue(outputId, out var st) || st.ShownTarget is null || !st.HasPicture)
            return false;
        _device.ReadNow(st.ShownTarget, bgra);
        return true;
    }

    /// <summary>An output's presentation now (numbers only); null for an output the renderer has not drawn.</summary>
    public PresentSnapshot? Present(string outputId) =>
        _outputs.TryGetValue(outputId, out var st) ? st.Clock.Snapshot(MonoClock.Instance.NowNs) : null;

    /// <summary>Pictures the windows' displays have taken in all, over every window this renderer has presented through: it only grows (a
    /// counter reset, a window that opens or closes never takes it back) and stands still when no display takes a picture. A present the
    /// queue could not take, or the platform dropped, is not one.</summary>
    public long ShownFrames { get; private set; }

    /// <summary>The windows the last frame presented through whose pictures could be seen: one the platform says is covered or hidden is not
    /// among them, since it takes none.</summary>
    public int ShowingWindows { get; private set; }

    /// <summary>The time the last frame spent in present calls, ms (the pacing presenter's wait for the vblank included).</summary>
    public double LastPresentMs { get; private set; }

    /// <summary>The output's next vblank after <paramref name="nowNs"/> from its fitted clock, or null when its clock is not
    /// measured (offscreen, or a presenter that does not wait).</summary>
    public long? NextVblankNs(string outputId, long nowNs) =>
        _outputs.TryGetValue(outputId, out var st) && st.Window is not null && st.Clock.Measured && st.Clock.Vblank.HasPhase
            ? st.Clock.Vblank.NextVblank(nowNs)
            : null;

    /// <summary>The presenter an output shows through, or null (offscreen).</summary>
    public IOutputPresenter? PresenterOf(string outputId) => _outputs.TryGetValue(outputId, out var st) ? st.Window : null;

    /// <summary>Zeroes an output's presentation counters (PRESENT RESET); answers the totals that were there, or null for an output
    /// the renderer has not drawn.</summary>
    public PresentSnapshot? ResetPresent(string outputId) =>
        _outputs.TryGetValue(outputId, out var st) ? st.Clock.Reset(MonoClock.Instance.NowNs) : null;

    public OutputStats Stats(string outputId)
    {
        if (!_outputs.TryGetValue(outputId, out var st))
            return default;
        var p = st.Pacer;
        return new OutputStats(p.Fps, p.Presented, p.Missed, p.FrameMs, p.FrameMsP95, st.RenderMs, st.Timer?.LastMs ?? 0, p.RefreshHz);
    }

    /// <summary>Renders every enabled output for one frame into the frame's list, records the ones with windows into their
    /// presenters, submits the list, and presents.</summary>
    public void Render(in FrameInputs inputs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(inputs.Project);
        Frame++;
        SourceFault = null;
        var list = _device.BeginFrame(Frame);
        _services.Begin(list, Frame);
        try
        {
            Draw(list, in inputs);
        }
        finally
        {
            _services.End();
            Submitted = _device.Submit(list);
        }
        PresentFrame(inputs.Project.Outputs);
    }

    /// <summary>The frame's draws, in its one order, into the frame's list, up to each windowed output's picture recorded into its
    /// presenter.</summary>
    private void Draw(ICommandList list, in FrameInputs inputs)
    {
        _project = inputs.Project;
        _resources = inputs.Stage ?? EmptyStageResources.Instance;
        _leaderNs = inputs.LeaderNs;
        var rate = FrameRateOf(inputs.Project.Settings.FrameRate);
        var seconds = inputs.LeaderSeconds;
        _generatorFrame = new GeneratorFrame(seconds, (long)Math.Floor(Math.Max(0, seconds) * rate + 1e-6), rate, inputs.Impulse, inputs.Project.Settings.FlashGuard)
        {
            LeaderNs = inputs.LeaderNs,
            Modulation = inputs.Modulation,
            Audio = inputs.Audio,
        };
        OrderPasses(inputs.Passes);
        var passFrame = new PassFrame(Frame, inputs.LeaderNs, inputs.Project, _generatorFrame, _device, list, inputs.Blackout, inputs.Freeze)
        {
            PatternOverride = inputs.PatternOverride,
            PatternOutputs = inputs.PatternOutputs,
            Levels = inputs.Levels,
            Take = inputs.Take,
        };
        _caches.BeginFrame(Frame);
        _sources.BeginFrame(inputs.Project, inputs.Sources ?? NoSources.Instance, inputs.LeaderNs, Frame, in _generatorFrame);
        _sources.SetPasses(_passes, in passFrame);
        var (chainWidth, chainHeight) = SurfaceChainSize(inputs.Project);
        _stage.BeginFrame(Frame, chainWidth, chainHeight);
        CollectPreviews();

        var (held, took) = (0, 0);
        var outputs = inputs.Project.Outputs;
        var frameStart = MonoClock.Instance.NowNs;
        foreach (var id in _paceOrder)
            if (_outputs.TryGetValue(id, out var paced) && paced.Window is not null)
                paced.Clock.BeginFrame(frameStart);
        for (var i = 0; i < outputs.Length; i++)
        {
            var output = outputs[i];
            if (!output.Enabled || output.Width < 1 || output.Height < 1)
                continue;
            var start = MonoClock.Instance.NowNs;
            var st = State(output.Id);
            if (st.Window is null)
                KeepOffscreenClock(st, output);
            // An output that drew nothing on the frame before (it was off) has no picture a hold could begin on: its last is of a show long gone.
            var shown = st.LastFrame == Frame - 1;
            st.LastFrame = Frame;
            EnsureFinal(st, output.Width, output.Height);
            var fresh = inputs.Take?.Covers(output.Id) == true;
            // The air still keeps the picture the output holds: a blackout or a raw frame lies over it, and it is there once that goes.
            var keeps = st.HasPicture && st.Holding && st.Kept && !fresh && passFrame.Kept(output.Id);
            if (inputs.Blackout)
            {
                // Black before any content code runs.
                list.BeginPass(st.Final!, PassDesc.ClearBlack);
                list.EndPass();
                st.HasPicture = true;
                st.Raw = false;
                st.Holding = keeps;
                st.Blacked = !keeps;
                st.FinalGain = keeps ? float.NaN : 1;
            }
            else if (inputs.Raw?.For(output.Id) is { IsNone: false } raw)
            {
                DrawRaw(list, output, st, raw);
                if (inputs.Take is { Dark: true } || inputs.Levels?.IsBlack(inputs.LeaderNs) == true)
                {
                    // Drawn first, so its owner is answered as ever, then black: a blackout that waits darkens this frame too.
                    list.BeginPass(st.Final!, PassDesc.ClearBlack);
                    list.EndPass();
                }
                st.HasPicture = true;
                st.Raw = true;
                st.Holding = keeps;
                st.Blacked = false;
                st.FinalGain = keeps ? float.NaN : 1;
            }
            else
            {
                var gain = inputs.Take is { Dark: true } ? 0f : inputs.Levels?.Gain(output.Id, inputs.LeaderNs) ?? 1f;
                var holds = passFrame.Held(output.Id) && (fresh || keeps || (st.HasPicture && !st.Raw && (shown || st.Holding)));
                var kept = holds && passFrame.Kept(output.Id);
                var take = holds && (fresh || Takes(st, kept));
                if (!holds || take)
                {
                    if (_options.GpuTiming)
                        (st.Timer ??= new GpuSpanTimer(_device)).Begin(list, Frame);
                    st.FinalGain = holds ? 1f : gain;
                    DrawOutput(list, output, i, st, in inputs, in passFrame, st.FinalGain);
                    st.Timer?.End(list);
                    st.DrewFrame = Frame;
                    st.HasPicture = true;
                }
                if (holds)
                {
                    Hold(list, st, gain, take);
                    held++;
                    if (take)
                    {
                        st.TookFrame = Frame;
                        took++;
                    }
                }
                st.Raw = false;
                st.Blacked = false;
                st.Holding = holds;
                st.Kept = kept;
            }
            st.RenderMs = (MonoClock.Instance.NowNs - start) / 1e6;
        }

        // What an output that is off holds goes with the freeze it is of.
        foreach (var (id, st) in _outputs)
            if (st.Holding && st.LastFrame != Frame && (inputs.Take?.Covers(id) == true || !passFrame.Kept(id)))
                st.Holding = false;

        passFrame = passFrame with { Takes = inputs.Take is { } own ? own.Rig : took > 0 && took == held };
        foreach (var pass in _passes)
            pass.FrameEnd(in passFrame);

        // The delay rings: each output's finished picture goes in, the one drawn d frames ago comes out (a scan's raw frame is never
        // delayed: its present stamp is the frame's own).
        for (var i = 0; i < outputs.Length; i++)
        {
            if (outputs[i].Enabled && _outputs.TryGetValue(outputs[i].Id, out var st) && st.LastFrame == Frame && st.Final is not null)
            {
                st.ShownTarget = Delayed(list, st);
                st.Shown = st.ShownTarget.Color;
            }
        }

        // Each window's picture into its next buffer; the presents follow the submit.
        foreach (var id in _paceOrder)
        {
            if (!_outputs.TryGetValue(id, out var st) || st.Window is null || st.Final is null)
                continue;
            st.Window.Record(list, st.Shown ?? st.Final.Color);
            st.Recorded = true;
        }
    }

    /// <summary>After the frame's submit: presents every window recorded this frame in pace order, reads each display's own
    /// statistics, counts the offscreen outputs, and lets go of what the frame no longer holds.</summary>
    private void PresentFrame(System.Collections.Immutable.ImmutableArray<Output> outputs)
    {
        var presentStart = MonoClock.Instance.NowNs;
        var showing = 0;
        foreach (var id in _paceOrder)
        {
            if (!_outputs.TryGetValue(id, out var st) || st.Window is null || !st.Recorded)
                continue;
            st.Recorded = false;
            var presented = st.Window.Present();
            if (presented.Queued)
            {
                st.Pacer.OnPresented(presented.ReturnedNs);
                ShownFrames++;
            }
            if (presented.Problem != PresentProblem.Occluded)
                showing++;
            st.Clock.OnPresented(in presented);
        }
        ShowingWindows = showing;
        foreach (var id in _paceOrder)
            if (_outputs.TryGetValue(id, out var st) && st.Window is not null)
                st.Window.Observe(st.Clock);
        LastPresentMs = (MonoClock.Instance.NowNs - presentStart) / 1e6;

        // Offscreen outputs: their picture moved on now; each is counted against its own refresh.
        var finished = PresentResult.Done(MonoClock.Instance.NowNs);
        for (var i = 0; i < outputs.Length; i++)
        {
            var output = outputs[i];
            if (output.Enabled && _outputs.TryGetValue(output.Id, out var st) && st.Window is null && st.LastFrame == Frame)
                st.Clock.OnPresented(in finished);
        }

        _sources.EndFrame();
        _caches.EndFrame();
        _services.Pool.Trim();
        EvictOutputs(outputs);
    }

    /// <summary>The size a chained surface's content is made at: the largest raster (by pixels, the first in output order on a tie)
    /// of the enabled projector outputs, so every projector samples one picture at the best resolution any of them needs; 0 × 0
    /// with no projector output.</summary>
    private static (int Width, int Height) SurfaceChainSize(Project project)
    {
        var (w, h) = (0, 0);
        foreach (var o in project.Outputs)
            if (o.Enabled && o.Mode == OutputMode.Projector && o.ProjectorId is not null && (long)o.Width * o.Height > (long)w * h)
                (w, h) = (o.Width, o.Height);
        return (w, h);
    }

    /// <summary>The frame's passes in their order, sorted again only when a different set is handed in (no allocation per frame).</summary>
    private void OrderPasses(System.Collections.Immutable.ImmutableArray<IFramePass> given)
    {
        if (given == _passesGiven)
            return;
        _passesGiven = given;
        _passes = given.IsDefaultOrEmpty ? [] : [.. given.OrderBy(p => p.Order)];
    }

    /// <summary>Whether a held output draws its picture once more, at full level, for the hold to keep, on a frame that is not a freeze's
    /// own (whose picture is always drawn: what the output held until then, or showed last, may be older than the freeze): as a hold begins
    /// on a darkened picture, or a waiting line's on a blackout's black (a freeze keeps that black); and as the air takes over from a line
    /// that waited. Otherwise it keeps the one drawn last.</summary>
    private static bool Takes(OutputState st, bool kept) =>
        st.Holding ? kept && !st.Kept : st.FinalGain < 1f || (st.Blacked && !kept);

    /// <summary>A held output's frame: its picture kept as the hold begins or is taken again, and its finished picture made from that at the
    /// air's gain whenever the gain has moved, so a panic, the master and a degrade darken a frozen output as any other.</summary>
    private void Hold(ICommandList list, OutputState st, float gain, bool take)
    {
        if (take || !st.Holding)
        {
            using (list.Pass(st.Held!, PassDesc.Keep))
                list.Draw(_blit, Copied).Set("uSrc", 0, 0, 1, 1).Texture("uTex", st.Final!.Color).Fullscreen();
        }
        if (st.FinalGain == gain)
            return;
        _outputStage.Draw(list, st.Final!, new OutputStageInputs(st.Held!.Color, new Vector4(0, 0, 1, 1), _caches.Warp(null), null, null, null,
            ColorTrim.Neutral, 0, 0f, Frame) { Gain = gain });
        st.FinalGain = gain;
    }

    private void DrawOutput(ICommandList list, Output output, int index, OutputState st, in FrameInputs inputs, in PassFrame passFrame, float gain)
    {
        var project = inputs.Project;
        var projector = output.ProjectorId is { } pid ? project.FindProjector(pid) : null;
        var context = new GeneratorContext(output.Name, index + 1, projector?.Color ?? "#3EC1F3", true) { Node = NodeTag };
        GpuTexture picture;
        var src = new Vector4(0, 0, 1, 1);
        try
        {
            if (passFrame.Look(output.Id) is { IsNone: false } safe)
            {
                // The safe look a panic shows on this output, drawn like a pattern override: as its source is, through no chain.
                picture = _sources.ResolvePlain(safe, output.Width, output.Height, context);
            }
            else if (inputs.PatternCovers(output.Id))
            {
                picture = _sources.ResolvePlain(inputs.PatternOverride!, output.Width, output.Height, context);
            }
            else
            {
                switch (output.Mode)
                {
                    case OutputMode.Projector when projector is not null:
                        EnsureProjector(st, output.Width, output.Height);
                        _stage.RenderProjector(st.Projector!, project, projector, _resources, _sources, in _generatorFrame, context with { NativeRaster = false });
                        picture = st.Projector!.Color;
                        break;
                    case OutputMode.Canvas:
                        picture = _sources.Canvas(output.Source.Id) ?? _services.Black;
                        if (project.FindCanvas(output.Source.Id) is { } canvas && !output.SourceRect.IsEmpty)
                        {
                            var r = output.SourceRect;
                            src = new Vector4((float)(r.X / canvas.Width), (float)(r.Y / canvas.Height), (float)(r.W / canvas.Width), (float)(r.H / canvas.Height));
                        }
                        break;
                    case OutputMode.Source:
                        picture = _sources.Resolve(output.Source, output.Width, output.Height, context);
                        break;
                    default:
                        picture = _services.Black;
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is GpuException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // A source that could not be drawn this frame shows black; the generators keep their own faults. A device call that threw
            // part way has let go of what it assumed of its state, so what follows sets its own.
            picture = _services.Black;
            SourceFault ??= $"{output.Name}: {ex.Message}";
        }

        foreach (var pass in _passes)
            picture = pass.Picture(in passFrame, output, picture);

        var warp = _caches.Warp(_resources.Warp(output.Id));
        var mask = _resources.OutputMask(output.Id) is { } m ? _caches.Coverage(m) : null;
        var blend = _resources.Blend(output.Id) is { } b ? _caches.Blend(b) : null;
        var lens = _resources.LensPredistortion(output.Id) is { } l ? _caches.Lens(l) : null;
        // The dither is seeded by the show frame, a function of the leader instant: a backup's picture is the primary's to the byte.
        _outputStage.Draw(list, st.Final!, new OutputStageInputs(picture, src, warp, mask, blend, lens, output.Color,
            OutputStage.Quarters(output.Rotation), _options.Dither ? 0.49f : 0f, _generatorFrame.ShowFrame)
        {
            Gain = gain,
            Measured = inputs.Measured?.For(output.Id),
        });
        if (inputs.Identify)
            DrawIdentify(list, st, context, output.Width, output.Height);
        foreach (var pass in _passes)
            pass.Final(in passFrame, output, st.Final!);
    }

    /// <summary>A canvas's picture this frame, for a pass that taps it (a send, an LED map); null when the canvas is not drawn.
    /// Render thread, during a frame.</summary>
    public GpuTexture? CanvasPicture(string canvasId) => _sources.Canvas(canvasId);

    /// <summary>A source's picture this frame at a size, for a pass that taps it. Render thread, during a frame.</summary>
    public GpuTexture? SourcePicture(SourceRef source, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.IsNone ? null : _sources.Resolve(source, width, height, GeneratorContext.None);
    }

    /// <summary>What the air shows instead of the show (a safe look, a test pattern) at a size, for a pass that taps it: resolved as
    /// an output resolves it, through no pass (a canvas or playlist in it composed or mixed without its layers' and items' calls).
    /// Render thread, during a frame.</summary>
    public GpuTexture? LookPicture(SourceRef look, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(look);
        return look.IsNone ? null : _sources.ResolvePlain(look, width, height, GeneratorContext.None);
    }

    /// <summary>A raw picture over the whole raster: the identity warp, no mask, blend or lens, a neutral trim,
    /// no rotation and no dither, so an 8-bit code in is the same code out at the same pixel.</summary>
    private void DrawRaw(ICommandList list, Output output, OutputState st, SourceRef raw)
    {
        GpuTexture picture;
        try
        {
            picture = _sources.ResolvePlain(raw, output.Width, output.Height, new GeneratorContext(output.Name, 0, "#FFFFFF", true) { Node = NodeTag });
        }
        catch (Exception ex) when (ex is GpuException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            picture = _services.Black;
        }
        _outputStage.Draw(list, st.Final!, new OutputStageInputs(picture, new Vector4(0, 0, 1, 1), _caches.Warp(null), null, null, null,
            ColorTrim.Neutral, 0, 0f, Frame));
    }

    /// <summary>The identification card over an output: number, name and colour, drawn once per change at
    /// a modest size and scaled over the picture.</summary>
    private void DrawIdentify(ICommandList list, OutputState st, GeneratorContext context, int width, int height)
    {
        if (st.IdentifyCard is null || st.IdentifyKey != context)
        {
            st.IdentifyCard?.Dispose();
            var scale = Math.Min(1.0, 540.0 / height);
            var w = Math.Max(16, (int)(width * scale));
            var h = Math.Max(16, (int)(height * scale));
            using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(bitmap))
            {
                IdentifyPattern.DrawCard(canvas, _services.Kit, w, h, context, grid: false, frame: true, ground: false);
                canvas.Flush();
            }
            st.IdentifyCard = _device.CreateTexture(new TextureDesc(w, h, TextureFormat.Rgba8, FrameLists.Uploaded));
            RenderServices.Upload(list, st.IdentifyCard, bitmap);
            st.IdentifyKey = context;
        }
        using (list.Pass(st.Final!, PassDesc.Keep))
            _services.DrawQuad(list, st.Final!, st.IdentifyCard, 0, 0, width, height, 4, 1, in Card);
    }

    /// <summary>Renders a preview and queues its read-back; the picture reaches the ring a frame or two later
    /// (finished reads are collected here and at the start of every <see cref="Render"/>). Call after
    /// <see cref="Render"/> in the same frame: it draws in a frame of its own. A view not asked for in a while is let go.</summary>
    public void Preview(PreviewRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var frame = _services.Frame();
        var list = _services.List;
        var w = Math.Clamp(request.Width, 1, request.Ring.MaxWidth);
        var h = Math.Clamp(request.Height, 1, request.Ring.MaxHeight);
        if (!_previews.TryGetValue(request.ViewId, out var pv) || pv.Target.Width != w || pv.Target.Height != h)
        {
            pv?.Dispose();
            pv = new PreviewState
            {
                Target = _device.CreateTarget(new TargetDesc(w, h, TextureFormat.Rgba8, Depth: true)),
                Readback = _device.CreateReadbackRing(),
                Ring = request.Ring,
            };
            _previews[request.ViewId] = pv;
        }
        pv.Ring = request.Ring;
        pv.LastFrame = Frame;
        CollectPreview(pv);

        if (request.ProjectorId is { } projectorId && _project?.FindProjector(projectorId) is { } projector)
        {
            PreviewProjector(list, pv, _project, projector, w, h);
        }
        else if (request.Editor is { } camera && _project is not null)
        {
            PreviewEditor(list, pv, _project, camera, request, w, h);
        }
        else
        {
            var picture = request.OutputId is { } id ? PresentedPicture(id) : null;
            using (list.Pass(pv.Target, picture is null ? PassDesc.ClearBlack : PassDesc.Keep))
            {
                if (picture is not null)
                    list.Draw(_blit, Copied).Set("uSrc", 0, 0, 1, 1).Texture("uTex", picture).Fullscreen();
            }
        }
        pv.Readback.Request(pv.Target, _leaderNs);
    }

    /// <summary>The vertices and triangles of new models one call of <see cref="BringInStage"/> takes to the GPU: a few milliseconds.</summary>
    internal const long BringInMost = 150_000;

    /// <summary>Takes a part of the last frame's stage to the GPU ahead of an editor view of it, the hidden surfaces too where asked: true
    /// when all of it is there. Call it between frames, once a frame, until it is. With <paramref name="leaveLarge"/> a model that would
    /// hold the frame by itself is not taken, and its surfaces are named in <paramref name="left"/> for the view to leave out.</summary>
    public bool BringInStage(bool hidden, bool leaveLarge, ISet<string> left)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_project is not { } project)
            return true;
        using var frame = _services.Frame();
        return _stage.BringIn(project, _resources, hidden, BringInMost, leaveLarge, left);
    }

    /// <summary>Makes the generators of an editor view of the last frame's stage ahead of it, one a call: true when all are there. The size
    /// is that of the view's content. Call it between frames, once a frame, until it is: a card is painted whole as it is made.</summary>
    public bool BringInContent(EditorCamera camera, int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_project is not { } project)
            return true;
        using var frame = _services.Frame();
        return _stage.BringInContent(project, camera, _sources, width, height);
    }

    /// <summary>The editor's free view into the preview's target: straight, smooth where the device has room for twice the size, or as a
    /// still, whose lines are drawn as its picture is brought to its size.</summary>
    private void PreviewEditor(ICommandList list, PreviewState pv, Project project, EditorCamera camera, PreviewRequest request, int w, int h)
    {
        var smooth = request.Smooth && Math.Max(w, h) * 2 <= _device.Features.MaxTextureSize;
        var times = smooth ? 2 : 1;
        var apart = smooth || camera.Look is not null;
        var (contentW, contentH) = request.Content ?? (w, h);
        if (apart && (pv.Picture is null || pv.Picture.Width != w * times || pv.Picture.Height != h * times))
        {
            pv.Picture?.Dispose();
            pv.Picture = _device.CreateTarget(new TargetDesc(w * times, h * times, TextureFormat.Rgba8, Depth: true));
        }
        _sources.Missing = request.Missing;
        try
        {
            _stage.RenderEditor(apart ? pv.Picture! : pv.Target, project, camera, _resources, _sources, in _generatorFrame, contentW, contentH);
        }
        finally
        {
            _sources.Missing = null;
        }
        if (camera.Look is not null)
        {
            _stage.Finish(pv.Target, pv.Picture!.Color, times);
            return;
        }
        if (!smooth)
            return;
        // Each pixel's centre is the corner four of the larger picture's texels share: the linear copy is their average.
        using (list.Pass(pv.Target, PassDesc.Keep))
            list.Draw(_blit, Copied).Set("uSrc", 0, 0, 1, 1).Texture("uTex", pv.Picture!.Color).Fullscreen();
    }

    /// <summary>A projector's view: the stage as the projector lights it (at the view's size, so the picture fills the raster as the
    /// output's does), then through the lens lookup of the first enabled output that drives it — no warp, mask, blend, trim or dither —
    /// so it equals that output's picture before those, and is black wherever the projector lights nothing.</summary>
    private void PreviewProjector(ICommandList list, PreviewState pv, Project project, Projector projector, int w, int h)
    {
        if (pv.Picture is null || pv.Picture.Width != w || pv.Picture.Height != h)
        {
            pv.Picture?.Dispose();
            pv.Picture = _device.CreateTarget(new TargetDesc(w, h, _device.TargetFormat(TextureFormat.Rgba16F), Depth: true));
        }
        Output? output = null;
        var index = 0;
        for (var i = 0; i < project.Outputs.Length && output is null; i++)
        {
            var o = project.Outputs[i];
            if (o.Enabled && o.Mode == OutputMode.Projector && string.Equals(o.ProjectorId, projector.Id, StringComparison.Ordinal))
                (output, index) = (o, i);
        }
        var context = new GeneratorContext(output?.Name ?? projector.Name, index + 1, projector.Color, true) { Node = NodeTag };
        _stage.RenderProjector(pv.Picture, project, projector, _resources, _sources, in _generatorFrame, context with { NativeRaster = false });
        var lens = output is not null && _resources.LensPredistortion(output.Id) is { } l ? _caches.Lens(l) : null;
        _outputStage.Draw(list, pv.Target, new OutputStageInputs(pv.Picture.Color, new Vector4(0, 0, 1, 1), _caches.Warp(null), null, null, lens,
            ColorTrim.Neutral, 0, 0f, Frame));
    }

    /// <summary>Delivers every finished preview read to its ring (never waits).</summary>
    public void CollectPreviews()
    {
        foreach (var (id, pv) in _previews)
        {
            if (Frame - pv.LastFrame > PreviewIdleFrames)
            {
                _stale.Add(id);
                continue;
            }
            CollectPreview(pv);
        }
        foreach (var id in _stale)
        {
            _previews[id].Dispose();
            _previews.Remove(id);
        }
        _stale.Clear();
    }

    private static void CollectPreview(PreviewState pv)
    {
        while (pv.Readback.TryCollect(pv.Ring, WriteToRing))
        {
            // Each pass delivers one finished read; the loop drains the ones that are done.
        }
    }

    private static void WriteToRing(PreviewRingWriter ring, ReadOnlySpan<byte> bgra, int width, int height, long stamp) =>
        ring.Write(bgra, width, height, width * 4, stamp);

    /// <summary>An offscreen output's clock counts against its configured refresh (60 when it names none); a changed refresh starts
    /// its count again.</summary>
    private static void KeepOffscreenClock(OutputState st, Output output)
    {
        var hz = output.RefreshHz is > 1 and <= 1000 && double.IsFinite(output.RefreshHz) ? output.RefreshHz : 60;
        if (Math.Abs(st.OffscreenHz - hz) < 1e-9 && st.Clock.Path == PresentPath.Offscreen)
            return;
        st.OffscreenHz = hz;
        st.Clock = new PresentClock(hz, measured: false, PresentPath.Offscreen);
    }

    private OutputState State(string outputId)
    {
        if (!_outputs.TryGetValue(outputId, out var st))
        {
            st = new OutputState();
            _outputs[outputId] = st;
        }
        return st;
    }

    /// <summary>A ring let go makes nothing (a static maker: nothing is captured, so the frame path allocates no closure).</summary>
    private static RenderTarget NoPicture() => throw new InvalidOperationException("a ring with no delay makes no pictures");

    /// <summary>The picture an output shows this frame through its delay ring (the finished one itself with no delay or a raw frame).</summary>
    private RenderTarget Delayed(ICommandList list, OutputState st)
    {
        var final = st.Final!;
        st.Clock.DelayFrames = st.DelayFrames;
        st.Clock.LatencyResidualMs = st.ResidualMs;
        // Frames the output skipped (switched off, or not drawn) break the sequence: what the ring held from before them is never
        // shown after them.
        var unbroken = st.RingFrame == Frame - 1;
        st.RingFrame = Frame;
        if (st.DelayFrames == 0 || st.Raw)
        {
            if (st.DelayFrames == 0 && st.Ring.Delay > 0)
                st.Ring.Configure(0, NoPicture);
            // A raw frame breaks the sequence: what the ring held from before it is never shown after it.
            st.Ring.Restart();
            return final;
        }
        var resized = st.Ring.First is { } held && (held.Width != final.Width || held.Height != final.Height);
        if (st.Ring.Delay != st.DelayFrames || resized)
            RemakeRing(st, final.Width, final.Height);
        if (!unbroken)
            st.Ring.Restart();
        var head = st.Ring.Next();
        using (list.Pass(head, PassDesc.Keep))
            list.Draw(_blit, Copied).Set("uSrc", 0, 0, 1, 1).Texture("uTex", final.Color).Fullscreen();
        return st.Ring.Presented();
    }

    /// <summary>Makes an output's delay pictures again at its delay and size. Its own method: the maker's closure (it captures the
    /// size) is made only when the ring is remade. Written in <see cref="Delayed"/>, an optimised build would allocate that closure
    /// at the method's entry, on every frame of every output, whichever branch the frame takes.</summary>
    private void RemakeRing(OutputState st, int width, int height) =>
        st.Ring.Configure(st.DelayFrames, () => _device.CreateTarget(new TargetDesc(width, height, TextureFormat.Rgba8)), remake: true);

    private void EnsureFinal(OutputState st, int width, int height)
    {
        if (st.Final is not null && st.Final.Width == width && st.Final.Height == height)
            return;
        st.Final?.Dispose();
        st.Final = _device.CreateTarget(new TargetDesc(width, height, TextureFormat.Rgba8));
        st.Held?.Dispose();
        st.Held = _device.CreateTarget(new TargetDesc(width, height, TextureFormat.Rgba8));
        st.HasPicture = false;
    }

    private void EnsureProjector(OutputState st, int width, int height)
    {
        if (st.Projector is not null && st.Projector.Width == width && st.Projector.Height == height)
            return;
        st.Projector?.Dispose();
        // RGBA16F where the device renders float colour; RGBA8 where it does not (an ES context without EXT_color_buffer_float).
        st.Projector = _device.CreateTarget(new TargetDesc(width, height, _device.TargetFormat(TextureFormat.Rgba16F), Depth: true));
    }

    /// <summary>Outputs gone from the project (and with no window) are let go after a while.</summary>
    private void EvictOutputs(System.Collections.Immutable.ImmutableArray<Output> outputs)
    {
        foreach (var (id, st) in _outputs)
            if (st.Window is null && Frame - st.LastFrame > PreviewIdleFrames && outputs.Find(id) is null)
                _stale.Add(id);
        foreach (var id in _stale)
        {
            _outputs[id].Dispose();
            _outputs.Remove(id);
        }
        _stale.Clear();
    }

    /// <summary>The show's frame rate from the project's setting ("50", "59.94", "60000/1001").</summary>
    public static double FrameRateOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 60;
        var slash = text.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0
            && double.TryParse(text.AsSpan(0, slash), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var num)
            && double.TryParse(text.AsSpan(slash + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var den)
            && den > 0)
            return Math.Clamp(num / den, 1, 1000);
        return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0
            ? Math.Clamp(v, 1, 1000)
            : 60;
    }

    /// <summary>Deletes every GPU object the engine made; on the render thread with the context current.
    /// Windows attached stay the caller's to dispose.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        foreach (var pv in _previews.Values)
            pv.Dispose();
        _previews.Clear();
        foreach (var st in _outputs.Values)
            st.Dispose();
        _outputs.Clear();
        _stage.Dispose();
        _caches.Dispose();
        _sources.Dispose();
        _generators.Dispose();
        _services.Dispose();
        _disposed = true;
    }
}
