using System.Collections.Concurrent;
using System.Collections.Immutable;
using PlayMap.Core.Model;
using PlayMap.Engine.Rendering;

namespace PlayMap.Engine.Tests.Stills;

/// <summary>A renderer for the verb's tests: it makes small flat pictures at once, or holds a set half made until it is let, and keeps what
/// it was asked for. A cancel is heard while it holds, as the real one hears it.</summary>
internal sealed class StillsRenderer : IRenderHost, IStageStills
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource? _held;

    public ConcurrentQueue<ImmutableArray<StillShot>> Asked { get; } = new();

    /// <summary>Completes when a set has got as far as the drawing.</summary>
    public Task Reached => _reached.Task;

    public ImmutableArray<SourceRef> Missing { get; set; } = [];

    public string? Unready { get; set; }

    /// <summary>The surfaces it says are too large to bring in.</summary>
    public ImmutableHashSet<string> LeftOut { get; set; } = [];

    /// <summary>Whether the last set asked for the hidden surfaces' models.</summary>
    public bool Hidden { get; private set; }

    public string? Failed { get; set; }

    /// <summary>The size the last set was asked for.</summary>
    public (int Width, int Height) Size { get; private set; }

    /// <summary>From here a set waits, its pictures not made, until <see cref="Let"/>.</summary>
    public StillsRenderer Hold()
    {
        _held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return this;
    }

    public void Let() => _held?.TrySetResult();

    public Task<StageInUse> StageInUseAsync(long revision, bool hidden, StillLimits limits, CancellationToken ct)
    {
        Hidden = hidden;
        return Task.FromResult(new StageInUse(Unready is null ? LeftOut : [], Unready));
    }

    public async Task<StillSet> MakeStillsAsync(long revision, ImmutableArray<StillShot> shots, int width, int height, StillLimits limits, CancellationToken ct)
    {
        Asked.Enqueue(shots);
        Size = (width, height);
        _reached.TrySetResult();
        if (_held is { } held)
            await held.Task.WaitAsync(ct);
        return Failed is { } why ? new StillSet([], [], [], why)
            : new StillSet([.. shots.Select((s, i) => new StillPicture(s.Name, [.. Enumerable.Repeat((byte)(40 * (i + 1)), 16 * 9 * 4)], 16, 9))], Missing, LeftOut, null);
    }

    public string RendererName => "pictures only";

    public IReadOnlyList<DisplayInfo> Displays() => [];

    public IReadOnlyList<OutputHealth> Health() => [];

    public Task<long> ShowAsync(string outputId, ReadOnlyMemory<byte> gray8, int width, int height, CancellationToken ct) => Task.FromResult(0L);

    public void Release()
    {
        // Nothing to give back.
    }

    public void Start(EngineCore engine)
    {
        // It draws nothing of the engine's.
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
