using PlayMap.Core.Gpu;
using PlayMap.Core.Media;
using PlayMap.Core.Model;

namespace PlayMap.Render.Passes;

/// <summary>Which point of the pipeline a send reads.</summary>
public enum SendTapKind { Output, Canvas, Source }

/// <summary>One send as the render thread runs it: what it taps, at what size, format and rate, and the sender it offers packed
/// frames to. Built off the render thread when the project or a sender changes and published whole (an immutable array of these);
/// the render thread reads the fields and writes only the counters, which STATE reads. The sink arrives later than the entry (a
/// sender binds sockets off the render thread): an entry with no sink yet is skipped.</summary>
public sealed class SendPlanEntry
{
    private ISendSink? _sink;
    private long _packed;
    private long _skippedUnwatched;
    private long _busy;
    private long _blank;

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required SendTapKind Kind { get; init; }

    /// <summary>The output or canvas id the tap reads (Output, Canvas).</summary>
    public string Target { get; init; } = "";

    /// <summary>The source the tap draws (Source).</summary>
    public SourceRef? Source { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    /// <summary>Uyvy, Uyva, P216, Pa16 or Bgra8 (resolved from the send's own format and the tap).</summary>
    public required SendFormat Format { get; init; }

    public required int FpsN { get; init; }

    public required int FpsD { get; init; }

    public required SendFit Fit { get; init; }

    /// <summary>Pack and read back only while a receiver is connected.</summary>
    public bool OnlyWhenWatched { get; init; } = true;

    /// <summary>A canvas or source tap takes what the air does to the outputs: blackout, the pattern, the safe look, holds and the
    /// air's gain (an output tap is the output's own picture, which has them already).</summary>
    public bool FollowAir { get; init; } = true;

    /// <summary>The sender, once made; null while it binds.</summary>
    public ISendSink? Sink
    {
        get => Volatile.Read(ref _sink);
        set => Volatile.Write(ref _sink, value);
    }

    /// <summary>The leader-time frame index last sent (render thread).</summary>
    internal long LastK { get; set; } = long.MinValue;

    /// <summary>The picture it keeps is older than the air: a frame fell due while nobody watched and the air was not one the send
    /// holds, so a hold that begins packs once rather than repeat that older picture (render thread).</summary>
    internal bool Stale { get; set; }

    /// <summary>Frames packed and handed to the sender.</summary>
    public long Packed => Volatile.Read(ref _packed);

    /// <summary>Frames due while nobody watched (no pack, no read-back).</summary>
    public long SkippedUnwatched => Volatile.Read(ref _skippedUnwatched);

    /// <summary>Frames due while every read-back slot was still held by the sender.</summary>
    public long Busy => Volatile.Read(ref _busy);

    /// <summary>Why the send cannot be packed on this GPU (its packed target is larger than the GPU's largest texture), or "": set once
    /// by the render thread, read by STATE.</summary>
    public string Refused { get; private set; } = "";

    internal void Refuse(string words) => Refused = words;

    /// <summary>Frames due while the tap had no picture (an output off, a canvas not drawn): sent black.</summary>
    public long Blank => Volatile.Read(ref _blank);

    internal void CountPacked() => Interlocked.Increment(ref _packed);

    internal void CountUnwatched() => Interlocked.Increment(ref _skippedUnwatched);

    internal void CountBusy() => Interlocked.Increment(ref _busy);

    internal void CountBlank() => Interlocked.Increment(ref _blank);

    /// <summary>The bytes of one packed frame of this entry, as the sender receives it.</summary>
    public long FrameBytes => Format switch
    {
        SendFormat.Uyvy => LivePlanes.FrameBytes(PixelLayout.Uyvy, Width, Height),
        SendFormat.Uyva => LivePlanes.FrameBytes(PixelLayout.Uyva, Width, Height),
        SendFormat.P216 => LivePlanes.FrameBytes(PixelLayout.P216, Width, Height),
        SendFormat.Pa16 => LivePlanes.FrameBytes(PixelLayout.Pa16, Width, Height),
        _ => 4L * Width * Height,
    };

    /// <summary>How far back leader time may jitter before it counts as a step that re-arms the grid: a tenth of a second, and at least
    /// two of the send's frames.</summary>
    public const long RearmNs = 100_000_000;

    /// <summary>Whether a frame is due at a leader instant: frame k = ⌊leaderNs·N / (D·10⁹)⌋ fires once, when k passes the last
    /// sent, so nodes on one show clock send on one grid and a slower send decimates exactly. Render thread.</summary>
    public bool Due(long leaderNs)
    {
        if (FpsN <= 0 || FpsD <= 0)
            return false;
        var k = (long)Math.Floor(leaderNs * (double)FpsN / (FpsD * 1e9));
        // Leader time that went back further than jitter (a node that joined a leader with an earlier epoch) re-arms the grid at once,
        // rather than holding the send until time passes where it was.
        if (k <= LastK && LastK - k <= Math.Max(2, (long)(RearmNs * (double)FpsN / (FpsD * 1e9))))
            return false;
        LastK = k;
        return true;
    }
}

/// <summary>The sends at the end of every frame (after every output is drawn, before any present): for each entry of the published
/// plan, finished read-backs are offered to its sender; a frame due on the leader-time grid is tapped (an output's final picture, a
/// canvas, a source), scaled, packed and queued for read-back — unless nobody watches and the send packs only for watchers (counted,
/// no GPU work), or every read-back slot is still with the sender (counted busy). An output tap that has no picture this frame (an
/// output disabled, or not drawn) sends black (counted blank), and so does one whose output shows a raw frame (a scan or an align
/// run's measurement pattern, not the show: that output's LED fixtures go dark too, and a send's light must not spoil the camera's
/// capture either). A canvas or source tap that follows the air takes what the outputs do
/// to the show (<see cref="ReadAir"/>): black in blackout, the live show at the brightest gain of the outputs that show it, a hold
/// when none does and one holds, the pattern or safe look when every output shows it, black for a mixed plan. A send too large for
/// this GPU's textures is refused in words before anything is made for it. Render thread; never blocks; nothing is allocated per
/// frame once warm (a ring is made once per entry and retired once the plan drops it and its sender let go of every frame).</summary>
public sealed class SendStage(Engine.RenderEngine renderer) : Engine.IFramePass
{
    private readonly Video.PackPass _pack = new(renderer.Device);
    private readonly Dictionary<SendPlanEntry, Video.SendReadbackRing> _rings = new(ReferenceEqualityComparer.Instance);
    private readonly List<SendPlanEntry> _gone = [];
    private readonly List<Video.SendReadbackRing> _retiring = [];
    private readonly HashSet<SendPlanEntry> _live = new(ReferenceEqualityComparer.Instance);
    private bool _disposed;
    private Air _air = new(1, null, null, false, false);
    /// <summary>What the show was as the hold the sends are in began, on the frame that draws it: a send keeps that. Null on every other
    /// frame.</summary>
    private Air? _taken;
    /// <summary>The sends keep the picture of the hold the air is in, not a blackout's black.</summary>
    private bool _keeps;

    /// <summary>What the air does to the show for a send: the gain, the safe look or the pattern every output shows instead, black, and
    /// whether it holds.</summary>
    private readonly record struct Air(float Gain, SourceRef? Safe, SourceRef? Pattern, bool Black, bool Held);

    public string Name => "videoio.sends";

    /// <summary>After every pass that changes a picture (the overlay draws in its final call, before any FrameEnd): a send carries
    /// what the air shows.</summary>
    public int Order => 1_000;

    /// <summary>The plan this frame runs (set by the render host each frame from the published plan; a struct copy).</summary>
    public System.Collections.Immutable.ImmutableArray<SendPlanEntry> Plan { get; set; } = [];

    /// <summary>The outputs showing a raw frame this frame (scan and align runs); set by the render host before each frame.</summary>
    public Engine.IRawOutputs? Raw { get; set; }

    /// <summary>Whether anything is still held for a send (a ring with frames out, or retiring).</summary>
    public bool Busy => _rings.Count > 0 || _retiring.Count > 0;

    public void FrameEnd(in Engine.PassFrame frame)
    {
        if (_disposed)
            return;
        RetireGone();
        var plan = Plan;
        if (plan.IsDefaultOrEmpty)
        {
            // No send left: the shared scale and black pictures go with it.
            _pack.Trim();
            return;
        }
        _pack.BeginFrame(frame.Frame);
        _air = ReadAir(in frame, taken: false);
        if (frame.Take is { Dark: true })
            _air = _air with { Gain = 0 };
        // A freeze's own frame is the sends' too only when their hold began with it.
        _taken = _air.Held && !frame.Blackout && frame.Take is not { Sends: false } ? Met(ReadAir(in frame, taken: true), in frame) : null;
        // A blackout over a frozen air lies over what the sends keep, as it does over what the outputs keep; a freeze that met one keeps black.
        _keeps = _air.Held && (!frame.Blackout || (_keeps && OutputsKeep(in frame)));
        foreach (var entry in plan)
        {
            if (!_rings.TryGetValue(entry, out var ring))
            {
                ring = new Video.SendReadbackRing(frame.Device);
                _rings[entry] = ring;
            }
            var sink = entry.Sink;
            ring.Collect(sink);
            // A packed target larger than this GPU's textures is refused once, in words, as soon as the entry is seen — before any
            // receiver connects — and never thrown on the render thread.
            if (entry.Refused.Length > 0 || TooLarge(entry, frame.Device))
                continue;
            // The hold's own picture is taken as the outputs take it, whether or not a frame of the send's is due (black when it met a
            // blackout, which is what they keep). A send that keeps none yet, with nobody watching, makes none for it.
            var follows = entry.Kind != SendTapKind.Output && entry.FollowAir;
            var watched = !entry.OnlyWhenWatched || sink is { Connections: > 0 };
            if (follows && (watched || _pack.HasKept(entry)))
            {
                if (_air.Held && !_keeps)
                {
                    _pack.Keep(frame.List, entry, null, entry.Width, entry.Height, entry.Fit);
                    entry.Stale = false;
                }
                else if (_taken is { } taken)
                {
                    var met = Tap(entry, in frame, in taken, out var metFit);
                    _pack.Keep(frame.List, entry, met, entry.Width, entry.Height, metFit);
                    entry.Stale = false;
                }
            }
            if (!entry.Due(frame.LeaderNs) || sink is null)
                continue;
            if (!watched)
            {
                entry.CountUnwatched();
                if (!_air.Held)
                    entry.Stale = true;
                continue;
            }
            if (!ring.HasFree)
            {
                entry.CountBusy();
                continue;
            }
            // When no output shows the live show and one holds (FREEZE, or a FREEZE outcome), a send that follows the air holds as the
            // output does: the picture it keeps goes out again at the held outputs' gain, unchanged while that has not moved — when that
            // picture is the air's. A send first packed during the hold, or whose picture is older than the air (nobody watched as the
            // hold began), packs once and holds that.
            var packed = follows && _air.Held && !frame.Blackout && !entry.Stale
                ? _pack.Repeat(frame.List, entry, entry.Width, entry.Height, entry.Format, _air.Gain)
                : null;
            if (packed is null)
            {
                var picture = Tap(entry, in frame, in _air, out var fit);
                if (picture is null)
                    entry.CountBlank();
                // A blackout's black over a held air is sent and not kept: what the send keeps of it is settled above.
                var keep = follows && !(_air.Held && frame.Blackout);
                packed = _pack.Pack(frame.List, entry, picture, entry.Width, entry.Height, entry.Format, fit, follows ? _air.Gain : 1f, keep);
                if (keep)
                    entry.Stale = false;
            }
            var (bytes, stride) = Video.PackPass.WireShape(entry.Format, entry.Width, entry.Height);
            ring.Request(packed, entry.Format, entry.Width, entry.Height, bytes, stride, frame.LeaderNs, entry.FpsN, entry.FpsD);
            entry.CountPacked();
        }
    }

    /// <summary>Whether, under a blackout, the outputs still hold the picture they were frozen on (true with no output to ask).</summary>
    private bool OutputsKeep(in Engine.PassFrame frame)
    {
        var any = false;
        foreach (var o in frame.Project.Outputs)
        {
            if (!o.Enabled || Raw?.For(o.Id) is { IsNone: false })
                continue;
            if (renderer.HeldPicture(o.Id) is not null)
                return true;
            any = true;
        }
        return !any && frame.Take is not { Sends: true };
    }

    /// <summary>What the outputs that drew the picture they hold drew, or null when none did. A freeze that took hold of the sends and of no
    /// output (the last that showed the live show went) met the live show.</summary>
    private static Air? Met(Air took, in Engine.PassFrame frame) =>
        !took.Held ? took : frame.Take is { Outputs.IsEmpty: true } ? took with { Held = false } : null;

    /// <summary>What the air does to the show this frame, decided per enabled output not on a raw frame as the output decides it — a
    /// hold first (FREEZE
    /// or a FREEZE outcome: the output keeps its last picture), then a safe look, then the test pattern (on every output or on this
    /// one), else the live show — and then for the send: the live show at the brightest gain of the outputs that show it, while any
    /// does; else a hold, while any output holds, at the brightest gain of those; else the pattern while every output shows it, or the
    /// safe look while every output shows the same one, at the brightest of their gains; else black (a mixed panic plan). With no output
    /// to decide (none enabled, or every one on a raw frame) the send takes the master alone, and FREEZE. With <paramref name="taken"/> an
    /// output that drew the picture it holds on this frame counts by what it drew, not as held, and so does the air of a freeze's own frame
    /// with no output to decide. Allocation-free.</summary>
    private Air ReadAir(in Engine.PassFrame frame, bool taken)
    {
        var levels = frame.Levels;
        var any = false;
        var showing = false;
        var showGain = 0f;
        var anyHeld = false;
        var heldGain = 0f;
        var lookGain = 0f;
        SourceRef? safe = null;
        var oneLook = true;
        var anySafe = false;
        var anyPattern = false;
        foreach (var o in frame.Project.Outputs)
        {
            // An output on a raw frame shows a measurement, neither the show nor the air's look: it decides nothing for a send.
            if (!o.Enabled || Raw?.For(o.Id) is { IsNone: false })
                continue;
            any = true;
            var gain = levels?.Gain(o.Id, frame.LeaderNs) ?? 1f;
            if (frame.Held(o.Id) && !(taken && renderer.TookPicture(o.Id)))
            {
                anyHeld = true;
                heldGain = Math.Max(heldGain, gain);
                continue;
            }
            if (frame.Look(o.Id) is { IsNone: false } look)
            {
                anySafe = true;
                lookGain = Math.Max(lookGain, gain);
                if (safe is null)
                    safe = look;
                else if (!Equals(safe, look))
                    oneLook = false;
                continue;
            }
            if (Engine.FrameInputs.PatternCovers(frame.PatternOverride, frame.PatternOutputs, o.Id))
            {
                anyPattern = true;
                lookGain = Math.Max(lookGain, gain);
                continue;
            }
            showing = true;
            showGain = Math.Max(showGain, gain);
        }
        // No output decides (none on, or every one on a raw frame): the master is the air's one level, as the LED rig takes it.
        if (!any)
            return new Air(Math.Clamp(levels?.Gain("", frame.LeaderNs) ?? 1f, 0f, 1f), null, null, false, frame.Freeze && !(taken && frame.Take is not null));
        if (showing)
            return new Air(Math.Clamp(showGain, 0f, 1f), null, null, false, false);
        if (anyHeld)
            return new Air(Math.Clamp(heldGain, 0f, 1f), null, null, false, true);
        var level = Math.Clamp(lookGain, 0f, 1f);
        if (anyPattern && !anySafe)
            return new Air(level, null, frame.PatternOverride, false, false);
        return anySafe && !anyPattern && oneLook ? new Air(level, safe, null, false, false) : new Air(level, null, null, true, false);
    }

    /// <summary>Whether this entry's targets (its packed target, and the picture scaled to its size) are larger than this GPU's
    /// largest texture; refuses it once, in words, when they are.</summary>
    private static bool TooLarge(SendPlanEntry entry, IGpuDevice device)
    {
        var (tw, th) = Video.PackPass.TargetSize(entry.Format, entry.Width, entry.Height);
        var most = device.Features.MaxTextureSize;
        if (Math.Max(Math.Max(tw, th), Math.Max(entry.Width, entry.Height)) <= most)
            return false;
        entry.Refuse(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{entry.Name}: {entry.Width}×{entry.Height} packs into a {tw}×{th} target, larger than this GPU's {most}"));
        return true;
    }

    /// <summary>The tap's picture this frame, or null for black. An output tap is the output's final raster (after its output stage:
    /// warp, mask, blend, the measured correction, trim), so blackout, a test pattern or a safe look on it, its gain and a hold reach
    /// the send exactly as they reach the output; a disabled output, and one on a raw frame, sends black. A canvas or source tap that
    /// follows the air is black in blackout and shows the air's test pattern or safe look while it covers every output, drawn as the
    /// outputs draw it: as its source is, through no pass.</summary>
    private GpuTexture? Tap(SendPlanEntry entry, in Engine.PassFrame frame, in Air air, out SendFit fit)
    {
        fit = entry.Fit;
        if (entry.Kind != SendTapKind.Output && entry.FollowAir)
        {
            if (frame.Blackout || air.Black)
                return null;
            // What every output shows instead of the show, drawn as the outputs draw it (through no pass) and stretched over the whole
            // picture as the output stage stretches it.
            if ((air.Safe ?? air.Pattern) is { IsNone: false } look)
            {
                fit = SendFit.Stretch;
                return renderer.LookPicture(look, entry.Width, entry.Height);
            }
        }
        return entry.Kind switch
        {
            SendTapKind.Output => frame.Project.Outputs.Find(entry.Target) is { Enabled: true } && Raw?.For(entry.Target) is not { IsNone: false }
                ? renderer.OutputPicture(entry.Target)
                : null,
            SendTapKind.Canvas => renderer.CanvasPicture(entry.Target),
            _ => entry.Source is { } source ? renderer.SourcePicture(source, entry.Width, entry.Height) : null,
        };
    }

    /// <summary>Rings whose entry left the plan: collected once more (frames released by a closed sender), then freed once no frame
    /// is out.</summary>
    private void RetireGone()
    {
        if (_rings.Count > 0)
        {
            _live.Clear();
            foreach (var e in Plan)
                _live.Add(e);
            foreach (var (entry, ring) in _rings)
            {
                if (_live.Contains(entry))
                    continue;
                ring.Collect(null);
                _retiring.Add(ring);
                _gone.Add(entry);
            }
            foreach (var e in _gone)
            {
                _rings.Remove(e);
                _pack.Forget(e);
            }
            _gone.Clear();
        }
        for (var i = _retiring.Count - 1; i >= 0; i--)
        {
            _retiring[i].Collect(null);
            if (_retiring[i].TryDispose())
                _retiring.RemoveAt(i);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // A sender lets go of a frame within a fraction of a second (its worker sends the next or flushes an idle one); the GL objects
        // go only after, so no sender reads memory that is no longer mapped. A sender that never lets go is waited for a second.
        SpinWait.SpinUntil(() => _rings.Values.All(r => r.Handed == 0) && _retiring.All(r => r.Handed == 0), TimeSpan.FromSeconds(1));
        foreach (var ring in _rings.Values)
            ring.Dispose();
        _rings.Clear();
        foreach (var ring in _retiring)
            ring.Dispose();
        _retiring.Clear();
        _pack.Dispose();
    }
}
