using System.Collections.Immutable;
using System.Globalization;
using PlayMap.Core.Media;
using PlayMap.Core.Model;
using PlayMap.Core.Site;
using PlayMap.Core.Time;
using PlayMap.Render.Engine;
using PlayMap.Render.Projection;

namespace PlayMap.Engine.Rendering;

/// <summary>How long a set of stills may take over each of its steps.</summary>
public sealed record StillLimits
{
    public static readonly StillLimits Default = new();

    /// <summary>The longest any one wait lasts: the stage's models, a draw, a picture's read-back, a step of the show's disk.</summary>
    public TimeSpan Wait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long clips are given to show their first frame before the pictures are drawn without them.</summary>
    public TimeSpan SettleFor { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>The least time between two draws that only ask whether every clip has a frame.</summary>
    public TimeSpan SettleEvery { get; init; } = TimeSpan.FromMilliseconds(100);
}

/// <summary>One picture to make: its name in the set's words, the eye, and whether its edges are averaged.</summary>
public sealed record StillShot(string Name, EditorCamera Camera, bool Smooth)
{
    /// <summary>A stage camera's picture as people are shown it: the content, a surface without any in its own colour, and nothing
    /// drawn over the stage. <paramref name="crew"/>: every surface in its colour, the floor's grid and the projectors' lines, and no
    /// content; its lines are one pixel wide, so it is not averaged.</summary>
    public static StillShot Of(string name, StageCamera camera, StillLook look, bool crew = false, bool hidden = false)
    {
        ArgumentNullException.ThrowIfNull(camera);
        return new StillShot(name, new EditorCamera(camera.Intrinsics, camera.Pose, ShowContent: !crew, ShowFrusta: crew, ShowFloor: crew)
        {
            EmptyInColour = !crew,
            ShowHidden = hidden,
            NearM = camera.NearM,
            Look = look,
        }, Smooth: !crew);
    }
}

/// <summary>A picture made: BGRA, top row first, rows tightly packed.</summary>
public sealed record StillPicture(string Name, byte[] Bgra, int Width, int Height);

/// <summary>What became of a set: every picture asked for, the sources they show that had no frame yet and the surfaces they leave out; or
/// why there is none.</summary>
/// <param name="Failed">Null when every picture was made; else why not, and there are no pictures.</param>
/// <param name="LeftOut">As <see cref="StageInUse.LeftOut"/>.</param>
public sealed record StillSet(ImmutableArray<StillPicture> Pictures, ImmutableArray<SourceRef> Missing, ImmutableHashSet<string> LeftOut, string? Failed);

/// <summary>The stage as the renderer has it for a set.</summary>
/// <param name="LeftOut">The surfaces, by id, whose models are too large to take in while a picture leaves this node.</param>
/// <param name="Unready">Null when the rest is in use; else why not.</param>
public sealed record StageInUse(ImmutableHashSet<string> LeftOut, string? Unready);

/// <summary>Pictures of the stage, made by what draws the show: a node without a renderer has none.</summary>
public interface IStageStills
{
    /// <summary>Waits until every model of the project's revision (or a later one) has been tried and is in use by the renderer, those of
    /// the hidden surfaces too where <paramref name="hidden"/>. The models reach the GPU a few at a frame; one that would hold a frame by
    /// itself is left out while a picture leaves this node, unless it is there already.</summary>
    Task<StageInUse> StageInUseAsync(long revision, bool hidden, StillLimits limits, CancellationToken ct);

    /// <summary>Makes the pictures of the stage at a revision, one after another, each of its own moment. Ends as a failure, never as an
    /// exception, when the show is armed, a limit passes, a draw faults or the renderer stops; throws only for <paramref name="ct"/>.</summary>
    Task<StillSet> MakeStillsAsync(long revision, ImmutableArray<StillShot> shots, int width, int height, StillLimits limits, CancellationToken ct);
}

/// <summary>Stills of the stage, drawn between frames through the host's own queue: no line of the frame is theirs, a node that makes
/// none pays nothing, and a fault in one is the set's.
///
/// <para>A set is drawn into a view and a ring of its own, under an id no desk view can spell. First a small draw is repeated until no
/// surface asks for a frame that is not there, which is what makes a clip open; then each picture is drawn and read back before the next
/// one. Two draws never fall in one frame: a canvas is composed once a frame, so a second draw in it would show the first one's and
/// name nothing missing. Whether the show is armed is read on the render thread before each draw, from the gate's published state.</para>
///
/// <para>The ring outlives the set until the renderer has let the view go, since a read under way is delivered into it.</para></summary>
public sealed partial class RenderHost : IStageStills
{
    /// <summary>A view id no desk view has ('~' is not a view id's character).</summary>
    private const string StillView = "~still";

    /// <summary>The settling draws are this much smaller than the pictures: they are looked at by nobody.</summary>
    private const int SettleShrink = 4;

    private const string StoppedWords = "the renderer has stopped";
    private const string ArmedWords = "stopped: the show armed";

    private int _stillSets;
    private Task _stillsLeaving = Task.CompletedTask;

    /// <summary>In place of the room left on the disk of a folder (a test).</summary>
    internal Func<string, long>? StillRoomForTests { get; set; }

    /// <summary>Completes once the last set's ring has gone.</summary>
    internal Task StillsLeft => Volatile.Read(ref _stillsLeaving);

    private enum StillDraw
    {
        Drawn,

        /// <summary>This frame has had its draw; the next one is asked again.</summary>
        SameFrame,
        Armed,
    }

    /// <summary>One set under way. <see cref="Over"/>: nobody waits for it any more, so what is still queued draws nothing.</summary>
    private sealed class StillRun(EngineCore engine, string view, PreviewRingWriter ring)
    {
        public EngineCore Engine { get; } = engine;
        public string View { get; } = view;
        public PreviewRingWriter Ring { get; } = ring;
        public volatile bool Over;

        // Render thread.
        public long DrawnFrame = -1;
    }

    async Task<StageInUse> IStageStills.StageInUseAsync(long revision, bool hidden, StillLimits limits, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (_stopping || _stage is not { } stage || Volatile.Read(ref _engine) is not { } engine)
            return new StageInUse([], StoppedWords);
        if (await StageLoadedAsync(stage, revision, limits, ct).ConfigureAwait(false) is { } unready)
            return new StageInUse([], unready);
        var left = new HashSet<string>(StringComparer.Ordinal);
        return await EachFrameAsync("the stage's models", engine, renderer => renderer.BringInStage(hidden, leaveLarge: IsSending(engine), left), limits, ct)
            .ConfigureAwait(false) is { } why ? new StageInUse([], why) : new StageInUse([.. left], null);
    }

    /// <summary>Does a part of some work between frames, once a frame, until it says that all is done; null then, or why the set ends.</summary>
    private async Task<string?> EachFrameAsync(string name, EngineCore engine, Func<RenderEngine, bool> part, StillLimits limits, CancellationToken ct)
    {
        while (true)
        {
            var (all, failed) = await OnRendererAsync(name, renderer => engine.Services.ShowGate.Armed ? (bool?)null : part(renderer), limits, ct).ConfigureAwait(false);
            if (failed is null && all == true)
                return null;
            if ((failed ?? (all is null ? ArmedWords : await FrameAfterAsync(name, limits, ct).ConfigureAwait(false))) is { } why)
                return why;
        }
    }

    /// <summary>Whether a picture leaves this node: a frame that takes long would be seen in a window, a sender's picture or the LEDs.</summary>
    private bool IsSending(EngineCore engine)
    {
        var project = engine.Store.Project;
        return Health().Any(h => h.Open) || project.Outputs.Any(o => o is { Enabled: true, Kind: OutputKind.Ndi }) || project.Sends.Any(s => s.Enabled)
            || (engine.Led.Output is { Master: true } && engine.Led.Current.Pixels > 0);
    }

    private async Task<string?> StageLoadedAsync(StageResources stage, long revision, StillLimits limits, CancellationToken ct)
    {
        try
        {
            await stage.WhenSettledAsync(revision).WaitAsync(limits.Wait, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return $"the stage's models did not load within {Seconds(limits.Wait)}";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return StoppedWords;
        }
        // The frame being drawn now may have taken the tables before these: the one after it has them.
        return await FramesWithinAsync(2, limits.Wait, ct).ConfigureAwait(false) switch
        {
            true => null,
            false => $"the renderer drew no frame within {Seconds(limits.Wait)}",
            null => StoppedWords,
        };
    }

    async Task<StillSet> IStageStills.MakeStillsAsync(long revision, ImmutableArray<StillShot> shots, int width, int height, StillLimits limits,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, SettleShrink);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, SettleShrink);
        var stage = await ((IStageStills)this).StageInUseAsync(revision, shots.Any(s => s.Camera.ShowHidden), limits, ct).ConfigureAwait(false);
        if (stage.Unready is { } unready)
            return NoStills(unready);
        if (stage.LeftOut.Count > 0)
            shots = [.. shots.Select(s => s with { Camera = s.Camera with { LeftOut = stage.LeftOut } })];
        if (Volatile.Read(ref _engine) is not { } engine)
            return NoStills(StoppedWords);
        PreviewRingWriter ring;
        try
        {
            if (RingWith(engine.Previews, width, height) is not { } made)
                return NoStills("the pictures' ring could not be made: the disk of the runtime folder has no room for it");
            ring = made;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return NoStills("the pictures' ring could not be made: its disk is full, or its folder cannot be written");
        }
        catch (Exception ex)
        {
            return NoStills("the set failed" + Told(ex));
        }
        var run = new StillRun(engine, StillView + Interlocked.Increment(ref _stillSets).ToString(CultureInfo.InvariantCulture), ring);
        try
        {
            using var reader = new PreviewRingReader(ring.Path);
            return await MakeAsync(run, reader, shots, width, height, limits, ct).ConfigureAwait(false) with { LeftOut = stage.LeftOut };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Whatever a draw throws is this set's: the frame's own faults are counted where the frame is drawn.
            return NoStills("the set failed" + Told(ex));
        }
        finally
        {
            run.Over = true;
            Volatile.Write(ref _stillsLeaving, LeaveAsync(ring));
        }
    }

    private async Task<StillSet> MakeAsync(StillRun run, PreviewRingReader reader, ImmutableArray<StillShot> shots, int width, int height,
        StillLimits limits, CancellationToken ct)
    {
        if (shots.FirstOrDefault(s => s.Camera.ShowContent) is { } showing && await SettleAsync(run, showing, width, height, limits, ct).ConfigureAwait(false) is { } unsettled)
            return NoStills(unsettled);
        var pictures = ImmutableArray.CreateBuilder<StillPicture>(shots.Length);
        var missing = ImmutableArray.CreateBuilder<SourceRef>();
        long have = -1;
        foreach (var shot in shots)
        {
            var without = new HashSet<SourceRef>();
            var request = new PreviewRequest(run.View, run.Ring, width, height, Editor: shot.Camera, Smooth: shot.Smooth, Missing: without);
            if (await DrawAsync(run, request, shot.Name, limits, ct).ConfigureAwait(false) is { } undrawn)
                return NoStills(undrawn);
            var bgra = new byte[width * height * 4];
            var asked = MonoClock.Instance.NowNs;
            while (true)
            {
                // A settling draw's read is of another size; a picture's own is the next of this one.
                if (reader.TryRead(bgra, have, out var info))
                {
                    have = info.Sequence;
                    if (info.Width == width && info.Height == height)
                        break;
                }
                var left = limits.Wait - TimeSpan.FromMilliseconds((MonoClock.Instance.NowNs - asked) / 1e6);
                if (left <= TimeSpan.Zero)
                    return NoStills($"{shot.Name}: no picture came within {Seconds(limits.Wait)}");
                switch (await FramesWithinAsync(1, left, ct).ConfigureAwait(false))
                {
                    case null:
                        return NoStills(StoppedWords);
                    case false:
                        return NoStills($"{shot.Name}: no picture came within {Seconds(limits.Wait)}");
                }
            }
            pictures.Add(new StillPicture(shot.Name, bgra, width, height));
            foreach (var source in without)
                if (!missing.Contains(source))
                    missing.Add(source);
        }
        return new StillSet(pictures.ToImmutable(), missing.ToImmutable(), [], null);
    }

    /// <summary>Makes the content the pictures show, then draws the stage small until a draw finds every clip it shows with a frame, or the
    /// time for it has passed; null, or why the set ends. Every surface is asked for its source whatever the eye sees, so one eye settles them all.</summary>
    private async Task<string?> SettleAsync(StillRun run, StillShot shot, int width, int height, StillLimits limits, CancellationToken ct)
    {
        if (await EachFrameAsync("the stage's content", run.Engine, renderer => run.Over || renderer.BringInContent(shot.Camera, width, height), limits, ct)
                .ConfigureAwait(false) is { } unmade)
            return unmade;
        var (w, h) = (width / SettleShrink, height / SettleShrink);
        var started = MonoClock.Instance.NowNs;
        while (true)
        {
            var missing = new HashSet<SourceRef>();
            if (await DrawAsync(run, new PreviewRequest(run.View, run.Ring, w, h, Editor: shot.Camera, Missing: missing, Content: (width, height)), shot.Name, limits, ct).ConfigureAwait(false) is { } failed)
                return failed;
            if (missing.Count == 0 || MonoClock.Instance.NowNs - started >= (long)limits.SettleFor.TotalNanoseconds)
                return null;
            await Task.Delay(limits.SettleEvery, ct).ConfigureAwait(false);
        }
    }

    /// <summary>One draw, in a frame no other draw of the set is in; null once it is drawn, or why the set ends.</summary>
    private async Task<string?> DrawAsync(StillRun run, PreviewRequest request, string name, StillLimits limits, CancellationToken ct)
    {
        while (true)
        {
            var (drawn, failed) = await OnRendererAsync(name, renderer => Draw(run, renderer, request), limits, ct).ConfigureAwait(false);
            if (failed is not null)
                return failed;
            switch (drawn)
            {
                case StillDraw.Drawn:
                    return null;
                case StillDraw.Armed:
                    return ArmedWords;
            }
            if (await FrameAfterAsync(name, limits, ct).ConfigureAwait(false) is { } none)
                return none;
        }
    }

    /// <summary>One piece of work on the render thread between frames: its answer, or why the set ends.</summary>
    private async Task<(T? Answer, string? Failed)> OnRendererAsync<T>(string name, Func<RenderEngine, T> work, StillLimits limits, CancellationToken ct)
    {
        try
        {
            return (await InvokeAsync(work).WaitAsync(limits.Wait, ct).ConfigureAwait(false), null);
        }
        catch (TimeoutException)
        {
            return (default, $"{name}: the renderer did not answer within {Seconds(limits.Wait)}");
        }
        catch (ObjectDisposedException) when (_stopping)
        {
            return (default, StoppedWords);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return (default, $"{name}: the draw failed{Told(ex)}");
        }
    }

    /// <summary>Waits for the next frame; null, or why the set ends.</summary>
    private async Task<string?> FrameAfterAsync(string name, StillLimits limits, CancellationToken ct) =>
        await FramesWithinAsync(1, limits.Wait, ct).ConfigureAwait(false) switch
        {
            true => null,
            false => $"{name}: the renderer drew no frame within {Seconds(limits.Wait)}",
            null => StoppedWords,
        };

    /// <summary>Render thread, between frames.</summary>
    private static StillDraw Draw(StillRun run, RenderEngine renderer, PreviewRequest request)
    {
        if (run.Engine.Services.ShowGate.Armed)
            return StillDraw.Armed;
        if (run.Over || renderer.Frame == run.DrawnFrame)
            return StillDraw.SameFrame;
        if (!renderer.Device.Features.Readback)
            throw new InvalidOperationException("this GPU context reads no picture back");
        run.DrawnFrame = renderer.Frame;
        renderer.Preview(request);
        return StillDraw.Drawn;
    }

    /// <summary>Waits for frames: true once they are drawn, false when the limit passes first, null when the renderer stops.</summary>
    private async Task<bool?> FramesWithinAsync(int count, TimeSpan limit, CancellationToken ct)
    {
        try
        {
            await FramesAsync(count).WaitAsync(limit, ct).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Lets the ring go once no read can be delivered into it: the renderer has dropped the view, or is gone itself.</summary>
    private async Task LeaveAsync(PreviewRingWriter ring)
    {
        var dropped = FramesAsync(RetireFrames);
        await Task.WhenAny(dropped, _exited.Task).ConfigureAwait(false);
        if (!dropped.IsCompletedSuccessfully)
            await _exited.Task.ConfigureAwait(false);
        ring.Dispose();
    }

    /// <summary>A ring with all its room on the disk; null when the disk has not that much twice. The other half is left to the desk's
    /// views, whose rings take theirs only as they are drawn into.</summary>
    private PreviewRingWriter? RingWith(PreviewViews views, int width, int height)
    {
        var bytes = PreviewRing.FileBytes(width, height);
        var folder = PreviewRing.DefaultFolder();
        if ((StillRoomForTests?.Invoke(folder) ?? new DriveInfo(folder).AvailableFreeSpace) < 2 * bytes)
            return null;
        var ring = views.NewRing(StillView, width, height);
        try
        {
            Reserve(ring.Path, bytes);
            return ring;
        }
        catch
        {
            ring.Dispose();
            throw;
        }
    }

    /// <summary>Takes a new ring's room on its disk, beyond its header; an <see cref="IOException"/> when the disk cannot give it. On
    /// Windows a file made longer has its room at once. Elsewhere it has it only page by page as they are first written, and a write
    /// into the map that the disk cannot give ends the process, the outputs with it.</summary>
    internal static void Reserve(string path, long bytes)
    {
        if (OperatingSystem.IsWindows())
            return;
        using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var zeros = new byte[1 << 20];
        for (long at = PreviewRing.HeaderBytes; at < bytes; at += zeros.Length)
            RandomAccess.Write(file, zeros.AsSpan(0, (int)Math.Min(zeros.Length, bytes - at)), at);
    }

    /// <summary>What went wrong, as STATE and the journal may carry it: the system's words name files by their whole place on this
    /// machine, a person's name in it, so words that may hold a place are left out and only what kind of fault it was is said.</summary>
    private static string Told(Exception ex) =>
        ex is IOException or UnauthorizedAccessException || ex.Message.AsSpan().ContainsAny('/', '\\') ? $" ({ex.GetType().Name})" : $" ({ex.GetType().Name}: {ex.Message})";

    private static StillSet NoStills(string why) => new([], [], [], why);

    private static string Seconds(TimeSpan limit) => string.Create(CultureInfo.InvariantCulture, $"{limit.TotalSeconds:0.###} s");
}
