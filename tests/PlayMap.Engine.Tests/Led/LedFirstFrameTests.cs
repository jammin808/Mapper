using System.Globalization;
using System.Runtime.CompilerServices;
using PlayMap.Core.Bus;
using PlayMap.Core.Fleet;
using PlayMap.Core.Gpu;
using PlayMap.Core.Led;
using PlayMap.Core.Model;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Engine.Rendering;
using PlayMap.Engine.Tests.Rendering;
using PlayMap.Render.Led;

namespace PlayMap.Engine.Tests.Led;

/// <summary>What the card still reads back as this machine's LED output goes off never reaches the rig, not as the first frame after the
/// next ON either, whether frames were drawn in between or not and whether the card answered by then; what is sampled after the ON
/// does.</summary>
[Collection("render host")]
public sealed class LedFirstFrameTests
{
    private const long S = 1_000_000_000;

    /// <summary>The pass's own ring: the seam a test's card stands behind, set before the pass first asks for one.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_ring")]
    private static extern ref IReadbackRing? RingOf(LedPass pass);

    /// <summary>A place the render thread comes by, where it can be held once it does.</summary>
    private sealed class Halt : IDisposable
    {
        private readonly ManualResetEventSlim _held = new(false);
        private readonly ManualResetEventSlim _go = new(true);
        private volatile bool _hold;

        /// <summary>Holds the next to come by.</summary>
        public void Arm()
        {
            _held.Reset();
            _go.Reset();
            _hold = true;
        }

        public void Held(string what) => Assert.True(_held.Wait(HostRig.Patience), what + " never came by");

        public void LetGo()
        {
            _hold = false;
            _go.Set();
        }

        public void Pass()
        {
            if (!_hold)
                return;
            _hold = false;
            _held.Set();
            Assert.True(_go.Wait(HostRig.Patience), "never let go");
        }

        public void Dispose()
        {
            _held.Dispose();
            _go.Dispose();
        }
    }

    /// <summary>A card that answers when it is told to, in order, and can hold the render thread as it is asked. Black throughout: which
    /// frames go out is what is read here.</summary>
    private sealed class Card : IReadbackRing
    {
        private const int Slots = 3;
        private readonly Queue<(int Width, int Height, long Stamp)> _asked = new();
        private readonly Halt _asking = new();
        private long _looks;

        /// <summary>The card has nothing ready.</summary>
        public volatile bool Slow;

        /// <summary>How often the pass looked for a finished read.</summary>
        public long Looks => Interlocked.Read(ref _looks);

        public int Pending => _asked.Count;

        /// <summary>Holds the render thread in the middle of its next sampled frame: sampled, not yet asked back.</summary>
        public void Hold()
        {
            _asking.Arm();
            _asking.Held("a sampled frame");
        }

        public void LetGo() => _asking.LetGo();

        public bool Request(RenderTarget target, long stamp)
        {
            _asking.Pass();
            if (_asked.Count == Slots)
                return false;
            _asked.Enqueue((target.Color.Width, target.Color.Height, stamp));
            return true;
        }

        public bool TryCollect<TState>(TState state, ReadbackConsumer<TState> consume)
        {
            Interlocked.Increment(ref _looks);
            if (Slow || !_asked.TryDequeue(out var read))
                return false;
            consume(state, new byte[read.Width * read.Height * 4], read.Width, read.Height, read.Stamp);
            return true;
        }

        /// <summary>By the pass, on the render thread, with the context.</summary>
        public void Dispose() => _asking.Dispose();
    }

    /// <summary>A sender that keeps the instant of every frame it would send: as the real one, none that comes while it is off, and out of a
    /// pool of its own. It can hold the render thread as that comes for the pool, and once that has been told whether the output is on.</summary>
    private sealed class Recorder : ILedOutput
    {
        private readonly Lock _gate = new();
        private readonly List<long> _sent = [];
        private readonly LedFramePool _pool = new();
        private volatile bool _master;

        public Recorder() => _pool.Submitted = Take;

        public Halt Handing { get; } = new();

        public Halt Told { get; } = new();

        /// <summary>Runs on the render thread as it asks whether the output is on, before it is told.</summary>
        public Action? Asked { get; set; }

        public ILedFrameSink Sink
        {
            get
            {
                Handing.Pass();
                return _pool;
            }
        }

        public bool Master
        {
            get
            {
                if (Thread.CurrentThread.Name == "render")
                    Asked?.Invoke();
                var on = _master;
                if (Thread.CurrentThread.Name == "render")
                    Told.Pass();
                return on;
            }
        }

        /// <summary>Frames not taken because the pool had none free.</summary>
        public long Skipped => _pool.Skipped;

        public long[] Sent
        {
            get
            {
                lock (_gate)
                    return [.. _sent];
            }
        }

        private void Take()
        {
            while (_pool.Take() is { } frame)
            {
                if (_master)
                {
                    lock (_gate)
                        _sent.Add(frame.LeaderNs);
                }
                _pool.Return(frame);
            }
        }

        public void SetMaster(bool on, bool blackFirst) => _master = on;

        public void Apply(LedSendProgram program)
        {
            // The program is the sender's own business: these tests read what the render thread hands over.
        }

        public void StopNode(string nodeId, bool blackFirst)
        {
            // As Apply: no node of its own.
        }

        public LedOutputView View() => LedOutputView.Off with { Output = _master };

        public bool TryMonitor(string nodeId, int universe, Span<byte> slots, out long leaderNs)
        {
            leaderNs = 0;
            return false;
        }

        public ValueTask DisposeAsync()
        {
            Handing.Dispose();
            Told.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private static Project Strip() => Project.CreateDefault("LED") with
    {
        Canvases = [new Canvas("cv00000001", "Wall", 64, 32, "#C08040", [])],
        Leds = new LedRig
        {
            Nodes = [new LedNode("ln00000001", "Bar", LedProtocol.Ddp, "127.0.0.1", 0, true, 0, 0, LedSync.Latch, 510, "#FFFFFF")],
            Fixtures =
            [
                new LedFixture("lf00000001", "Strip", "builtin:rgb", LedSpace.Canvas, "cv00000001", Transform3.Identity,
                    new LedLayout(LedShape.Line, 16, 1, new Vec3d(63, 0, 0), LedStart.TopLeft, false, false, []), new LedPatch("ln00000001", 0, 1),
                    LedSampling.Point, 0, LedColor.Neutral, true, false, false, "#FF8800", []),
            ],
        },
    };

    /// <summary>How the output goes off and comes back.</summary>
    public enum Way
    {
        Verb,
        FleetRole,
        VerbWhileTheRigIsEmpty,
    }

    /// <summary>What happens between the OFF and the ON.</summary>
    public enum Meanwhile
    {
        NoFrame,
        TheCardAnswers,
        TheCardDoesNotAnswer,
    }

    private static Task Turn(EngineCore engine, Way way, bool on) => way == Way.FleetRole
        ? engine.Lane.RunAsync(() =>
        {
            engine.SetNetworkAir(on ? NetworkAir.Live : NetworkAir.Silent, "");
            return true;
        })
        : LedVerbTests.Ok(engine, on ? "LED OUTPUT ON" : "LED OUTPUT OFF");

    public static TheoryData<Way, Meanwhile, bool> Cases()
    {
        var all = new TheoryData<Way, Meanwhile, bool>();
        foreach (var way in Enum.GetValues<Way>())
            foreach (var meanwhile in Enum.GetValues<Meanwhile>())
                foreach (var full in new[] { false, true })
                    all.Add(way, meanwhile, full);
        return all;
    }

    /// <param name="full">The card was so late before the OFF that the pass had frames it could not ask back.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task NothingSampledBeforeAnOffIsSentAfterTheNextOn(Way way, Meanwhile meanwhile, bool full)
    {
        var clock = new ManualClock(5 * S);
        await using var recorder = new Recorder();
        var services = EngineServices.ForTests(clock);
        await using var host = RenderHost.TryCreate(RenderHostOptions.Default with { Windows = false }, out var why) ?? throw new InvalidOperationException(why);
        services = services with { LedOutput = recorder, Outputs = host, Settings = services.Settings with { Led = LedSettings.Default with { Output = false } } };
        await using var engine = new EngineCore(services, Strip());
        host.Start(engine);
        await LedVerbTests.UntilTrue(() => engine.Led.Pass is not null, "the pass");
        var pass = engine.Led.Pass!;
#pragma warning disable CA2000 // The pass's to dispose, as every ring it asks back through.
        var card = new Card();
#pragma warning restore CA2000
        RingOf(pass) = card;
        // Output was never on: the pass is in no frame.
        await host.FramesAsync(3).WaitAsync(HostRig.Patience);
        Assert.Equal((0, 0), (card.Looks, pass.Frames));
        await LedVerbTests.Ok(engine, "LED OUTPUT ON");
        try
        {
            for (var round = 0; round < 3; round++)
                await OffAndOn(round);
        }
        finally
        {
            card.Slow = false;
            card.LetGo();
        }

        async Task OffAndOn(int round)
        {
            await LedVerbTests.UntilTrue(() => recorder.Sent.LastOrDefault() >= clock.NowNs, "a frame of this round");
            card.Slow = true;
            var skipped = pass.Skipped;
            if (full)
                await LedVerbTests.UntilTrue(() => pass.Skipped > skipped + 2, "a frame with no slot left");
            card.Hold();
            var before = recorder.Sent.Length;
            await Turn(engine, way, on: false);
            if (way == Way.VerbWhileTheRigIsEmpty)
                Assert.True((await engine.EditAsync(Show.ShowRig.Desk, "empty", p => p with { Leds = p.Leds with { Fixtures = [] } })).Changed);
            clock.Advance(10 * S);
            if (meanwhile != Meanwhile.NoFrame)
            {
                card.LetGo();
                // The frame that was held is over, its read the card's, before the card answers.
                await host.FramesAsync(2).WaitAsync(HostRig.Patience);
                card.Slow = meanwhile == Meanwhile.TheCardDoesNotAnswer;
                await host.FramesAsync(4).WaitAsync(HostRig.Patience);
                var (sampled, looks) = (pass.Frames, card.Looks);
                await host.FramesAsync(2).WaitAsync(HostRig.Patience);
                Assert.Equal((before, sampled), (recorder.Sent.Length, pass.Frames));
                // Once the card has handed back what it held, the pass is in no frame again.
                if (meanwhile == Meanwhile.TheCardAnswers)
                    Assert.Equal((0, looks), (card.Pending, card.Looks));
                clock.Advance(10 * S);
            }
            if (way == Way.VerbWhileTheRigIsEmpty)
                await LedVerbTests.Ok(engine, "UNDO");
            await Turn(engine, way, on: true);
            var on = clock.NowNs;
            card.Slow = false;
            card.LetGo();
            await LedVerbTests.UntilTrue(() => recorder.Sent.Length >= before + 3, "a frame after the output came back");
            Assert.All(recorder.Sent[before..], leader =>
                Assert.True(leader >= on, string.Create(CultureInfo.InvariantCulture, $"round {round}: a frame of {(on - leader) / 1e9:0.0} s before the output came back")));
        }
    }

    /// <summary>Where in a frame the output goes off and comes back.</summary>
    public enum Within
    {
        /// <summary>The frame has its instant and has been told that the output is on.</summary>
        AsItBegins,

        /// <summary>A read has come back and its buffer is being fetched.</summary>
        AsAReadIsHandedOver,
    }

    /// <summary>An OFF and the ON after it inside one frame, more often than the sender's pool has frames: what is dropped is given back to
    /// the pool.</summary>
    [Theory]
    [InlineData(Within.AsItBegins)]
    [InlineData(Within.AsAReadIsHandedOver)]
    public async Task AFrameTheOffFindsUnderWayIsNotSentAfterTheOn(Within within)
    {
        var clock = new ManualClock(5 * S);
        await using var recorder = new Recorder();
        var services = EngineServices.ForTests(clock);
        await using var host = RenderHost.TryCreate(RenderHostOptions.Default with { Windows = false }, out var why) ?? throw new InvalidOperationException(why);
        services = services with { LedOutput = recorder, Outputs = host, Settings = services.Settings with { Led = LedSettings.Default with { Output = false } } };
        await using var engine = new EngineCore(services, Strip());
        host.Start(engine);
        await LedVerbTests.UntilTrue(() => engine.Led.Pass is not null, "the pass");
#pragma warning disable CA2000 // The pass's to dispose, as every ring it asks back through.
        var card = new Card();
#pragma warning restore CA2000
        RingOf(engine.Led.Pass!) = card;
        await LedVerbTests.Ok(engine, "LED OUTPUT ON");
        var halt = within == Within.AsItBegins ? recorder.Told : recorder.Handing;
        try
        {
            for (var round = 0; round < LedFramePool.Size + 2; round++)
            {
                await LedVerbTests.UntilTrue(() => recorder.Sent.LastOrDefault() >= clock.NowNs, string.Create(CultureInfo.InvariantCulture, $"round {round}: a frame"));
                // Armed while the render thread stands in the middle of a frame, so the next to come by is this frame's read, or the next frame.
                card.Hold();
                halt.Arm();
                card.LetGo();
                halt.Held("the render thread");
                var before = recorder.Sent.Length;
                await LedVerbTests.Ok(engine, "LED OUTPUT OFF");
                clock.Advance(10 * S);
                await LedVerbTests.Ok(engine, "LED OUTPUT ON");
                var on = clock.NowNs;
                halt.LetGo();
                await LedVerbTests.UntilTrue(() => recorder.Sent.Length >= before + 3, string.Create(CultureInfo.InvariantCulture, $"round {round}: a frame after the ON"));
                Assert.All(recorder.Sent[before..], leader =>
                    Assert.True(leader >= on, string.Create(CultureInfo.InvariantCulture, $"round {round}: a frame of {(on - leader) / 1e9:0.0} s before the output came back")));
            }
            Assert.Equal(0, recorder.Skipped);
        }
        finally
        {
            halt.LetGo();
            card.LetGo();
        }
    }

    /// <summary>A render host at work on the rig with its output on, and what is done as a frame that has its instant first asks whether the
    /// output is on, one frame after another.</summary>
    private sealed class Frames : IAsyncDisposable
    {
        private readonly RenderHost _host;

        private Frames(RenderHost host, EngineCore engine, Recorder recorder) => (_host, Engine, Recorder) = (host, engine, recorder);

        public EngineCore Engine { get; }

        public Recorder Recorder { get; }

        public static async Task<Frames> OnAsync(ManualClock clock)
        {
#pragma warning disable CA2000 // Let go in DisposeAsync.
            var recorder = new Recorder();
            var services = EngineServices.ForTests(clock);
            var host = RenderHost.TryCreate(RenderHostOptions.Default with { Windows = false }, out var why) ?? throw new InvalidOperationException(why);
            services = services with { LedOutput = recorder, Outputs = host, Settings = services.Settings with { Led = LedSettings.Default with { Output = false } } };
            var engine = new EngineCore(services, Strip());
#pragma warning restore CA2000
            host.Start(engine);
            await LedVerbTests.UntilTrue(() => engine.Led.Pass is not null, "the pass");
            await LedVerbTests.Ok(engine, "LED OUTPUT ON");
            await LedVerbTests.UntilTrue(() => recorder.Sent.Length > 3, "frames");
            return new Frames(host, engine, recorder);
        }

        public Task DrawnAsync(int frames) => _host.FramesAsync(frames).WaitAsync(HostRig.Patience);

        /// <summary>Does each of these within a frame of its own, the frames in a row; the render thread waits for it.</summary>
        public async Task InEachAsync(params Func<Task>[] work)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var (last, next) = (-1L, 0);
            Recorder.Asked = () =>
            {
                var frame = _host.Stats.Frames;
                // The frame this is first seen in may have asked before.
                var starts = last >= 0 && frame != last;
                last = frame;
                if (!starts || next == work.Length)
                    return;
                try
                {
                    Assert.True(Task.Run(work[next++]).Wait(HostRig.Patience));
                }
                catch (Exception ex)
                {
                    next = work.Length;
                    done.TrySetException(ex);
                    return;
                }
                if (next == work.Length)
                    done.TrySetResult();
            };
            await done.Task.WaitAsync(HostRig.Patience);
            Recorder.Asked = null;
        }

        public async ValueTask DisposeAsync()
        {
            Recorder.Asked = null;
            await Engine.DisposeAsync();
            await _host.DisposeAsync();
            await Recorder.DisposeAsync();
        }
    }

    /// <summary>OFF and ON inside each of two frames in a row, or of three: none of them is the first of a return, for the output went off
    /// again after each had its instant.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FramesInARowThatEachHoldAnOffAndAnOnAreNotSent(int frames)
    {
        var clock = new ManualClock(5 * S);
        await using var rig = await Frames.OnAsync(clock);
        var before = 0;
        async Task OffAndOn()
        {
            await LedVerbTests.Ok(rig.Engine, "LED OUTPUT OFF");
            clock.Advance(10 * S);
            before = rig.Recorder.Sent.Length;
            await LedVerbTests.Ok(rig.Engine, "LED OUTPUT ON");
        }
        await rig.InEachAsync([.. Enumerable.Repeat<Func<Task>>(OffAndOn, frames)]);
        var on = clock.NowNs;
        await LedVerbTests.UntilTrue(() => rig.Recorder.Sent.Length >= before + 3, "a frame after the output came back");
        Assert.All(rig.Recorder.Sent[before..], leader =>
            Assert.True(leader >= on, string.Create(CultureInfo.InvariantCulture, $"a frame of {(on - leader) / 1e9:0.0} s before the output came back")));
    }

    /// <summary>The engine's state moves while the output is off, and it comes back between two frames: the very next one is sampled.</summary>
    [Fact]
    public async Task TheFirstFrameThatFindsTheOutputOnAgainIsSampled()
    {
        var clock = new ManualClock(5 * S);
        await using var rig = await Frames.OnAsync(clock);
        await LedVerbTests.Ok(rig.Engine, "LED OUTPUT OFF");
        await rig.DrawnAsync(4);
        var pass = rig.Engine.Led.Pass!;
        long off = 0, back = 0;
        await rig.InEachAsync(
            async () =>
            {
                off = pass.Frames;
                rig.Engine.FactsChanged();
                await LedVerbTests.Ok(rig.Engine, "LED OUTPUT ON");
            },
            () =>
            {
                back = pass.Frames;
                return Task.CompletedTask;
            });
        Assert.Equal(off + 1, back);
    }
}
