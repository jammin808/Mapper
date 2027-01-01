using System.Collections.Immutable;
using PlayMap.Core.Led;
using PlayMap.Core.Threading;
using PlayMap.Render.Engine;
using PlayMap.Render.Led;

namespace PlayMap.Engine.Rendering;

/// <summary>wp2-led's hooks into the render host: the LED pass in every frame (sampling after every output is drawn, before the
/// presents), handed the plan of the published rig, the rig's live air and the monotonic instant of the frame's light; its GPU
/// objects made with the context and let go with it. What it sampled before this machine's output went off is never handed to the
/// sender, however late the card reads it back (<see cref="LedReads"/>).</summary>
public sealed partial class RenderHost
{
#pragma warning disable CA2213 // Disposed by OnContextLostLed on the render thread that made it, never from DisposeAsync's thread.
    private LedPass? _led;
#pragma warning restore CA2213
    private LedReads? _ledReads;

    /// <summary>Held as a read is handed to the sender and as the output is seen to go off, so the one is wholly before the other.</summary>
    private readonly Lock _ledHanding = LockWaits.Prepared();

    private EngineCore? _ledEngine;
    private ImmutableArray<IFramePass> _ledGiven;
    private ImmutableArray<IFramePass> _ledPasses;

    partial void ComposeLed(EngineCore engine, EngineSnapshot snap, ref FrameInputs inputs)
    {
        if (_led is not { } led)
            return;
        var board = engine.Led;
        if (!ReferenceEquals(_ledEngine, engine))
        {
            _ledEngine = engine;
            board.Attach(led);
        }
        var plan = board.Current;
        var output = board.Output;
        // Nothing to sample, nowhere to send, or this machine not sending: nothing is sampled, and the pass stays in the frame only until
        // the card has handed back what it still holds.
        var samples = output is { Master: true } && !(plan.Pixels == 0 && plan.Rows.IsEmpty);
        if (_ledReads is null)
        {
            if (!samples)
                return;
            _ledReads = new LedReads(engine, led, output!, _ledHanding);
        }
        if (!_ledReads.Begin(samples ? plan : LedPlan.Empty))
            return;
        led.Live = board.Live;
        led.Raw = inputs.Raw;
        // The light of this frame comes (leader instant − leader now) after now, on the clock the sender schedules with.
        led.LightMonoNs = engine.Services.Mono.NowNs + (inputs.LeaderNs - engine.LeaderNowNs);
        if (_ledPasses.IsDefault || inputs.Passes != _ledGiven)
        {
            _ledGiven = inputs.Passes;
            _ledPasses = inputs.Passes.IsDefaultOrEmpty ? [led] : inputs.Passes.Add(led);
        }
        inputs = inputs with { Passes = _ledPasses };
    }

    partial void OnContextLed(RenderEngine renderer)
    {
        _led = new LedPass(renderer.Device, new RendererPictures(renderer));
    }

    partial void OnContextLostLed()
    {
        _ledReads?.Close();
        _ledReads = null;
        _ledEngine?.Led.Attach(null);
        _led?.Dispose();
        _led = null;
        _ledEngine = null;
        _ledGiven = default;
        _ledPasses = default;
    }

    /// <summary>The pass's way to the sender. The pass reads its slots back in the order it asked, and asks <see cref="Rent"/> once for each
    /// read, so counting both says which frame a read is of: one asked for before the output last went off is dropped, and every other goes
    /// to the sender's own sink. A frame under way as the output goes off samples nothing, though the output is on again by then: what it
    /// draws is the picture of an instant before. Made with the first frame a context samples.
    ///
    /// Threading: the render thread, but the watch on the engine's state, which runs on whichever thread moved it. The engine says the state
    /// moved once the output is off, and again once it is on, so each OFF is noted here once, even between two frames. The state moving while
    /// the output stays off is no OFF of its own: the frame the output comes back on is sampled.</summary>
    private sealed class LedReads : ILedFrameSink
    {
        private readonly EngineCore _engine;
        private readonly LedPass _pass;
        private readonly ILedOutput _output;
        private readonly Action<long> _watch;
        private readonly Lock _handing;
        private bool _wentOff;
        private bool _isOff;
        private bool _rows;
        private long _sampled;
        private long _skipped;
        private long _asked;
        private long _read;
        private long _void;

        public LedReads(EngineCore engine, LedPass pass, ILedOutput output, Lock handing)
        {
            (_engine, _pass, _output, _handing) = (engine, pass, output, handing);
            (_sampled, _skipped) = (pass.Frames, pass.Skipped);
            _watch = _ => Hear();
            pass.Sink = this;
            engine.StateChanged += _watch;
        }

        public void Close()
        {
            _engine.StateChanged -= _watch;
            _pass.Sink = null;
        }

        /// <summary>Notes whether the output is on, and as it is found off, that it went off: read and noted in one step, so of two threads
        /// that hear at once neither writes down what the other has seen pass.</summary>
        private void Hear()
        {
            lock (_handing)
            {
                var off = !_output.Master;
                if (off && !_isOff)
                    Volatile.Write(ref _wentOff, true);
                Volatile.Write(ref _isOff, off);
            }
        }

        /// <summary>Hands the pass the plan of the frame to come; <see cref="LedPlan.Empty"/> has it sample nothing and hand back what the
        /// card still holds. False when there is neither: the pass stays out of the frame.</summary>
        public bool Begin(LedPlan plan)
        {
            var (sampled, skipped) = (_pass.Frames, _pass.Skipped);
            if (_rows)
                _asked += sampled - _sampled - (skipped - _skipped);
            (_sampled, _skipped) = (sampled, skipped);
            // Heard here too, for the engine may say only later what the output does already. Whether it is off is read before the note of its
            // going is taken, so a note is never left behind for the frame the output comes back on.
            if (Volatile.Read(ref _isOff) == _output.Master)
                Hear();
            var off = Volatile.Read(ref _isOff);
            var wentOff = Interlocked.Exchange(ref _wentOff, false);
            if (wentOff || off)
            {
                // It went off since the frame before began, and if it is on again, that may be since this frame took its instant.
                _void = _asked;
                plan = LedPlan.Empty;
            }
            _rows = !plan.Rows.IsEmpty;
            _pass.Offer(plan);
            return _rows || plan.Pixels > 0 || _read < _asked;
        }

        public LedFrame? Rent(int rows) => ++_read <= _void || Volatile.Read(ref _wentOff) ? null : _output.Sink.Rent(rows);

        /// <summary>Hands a filled frame over unless the output went off since it was rented: then its buffer goes back to the sender's pool,
        /// which has only as many as it was made with.</summary>
        public void Submit(LedFrame frame)
        {
            var sink = _output.Sink;
            lock (_handing)
            {
                if (!Volatile.Read(ref _wentOff))
                {
                    sink.Submit(frame);
                    return;
                }
            }
            (sink as LedFramePool)?.Return(frame);
        }
    }
}
