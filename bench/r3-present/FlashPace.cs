using System;

namespace PlayMap.Bench.Present
{
    /// <summary>Which frames are white: one in every so many, and by the clock no two nearer than those frames last at the rate given. A swap
    /// that does not wait for its display (a driver told to ignore it, a virtual display) draws hundreds of frames a second, and counted by
    /// frames alone would flash many times in one. C# 5 and nothing of Windows', so that tools/lab-kit/selfcheck.ps1 compiles it by itself.</summary>
    internal sealed class FlashPace
    {
        private readonly int _frames;
        private readonly double _seconds;
        private long _lastFrame;
        private double _lastAt = double.NegativeInfinity;

        public FlashPace(int frames, int hz)
        {
            _frames = frames;
            _seconds = (double)frames / hz;
        }

        /// <summary>Whether the frame about to be drawn, <paramref name="at"/> seconds into the run, is white. Asked once for each frame, in
        /// their order; the first is white.</summary>
        public bool White(long frame, double at)
        {
            if (!double.IsNegativeInfinity(_lastAt) && (frame - _lastFrame < _frames || at - _lastAt < _seconds))
                return false;
            _lastFrame = frame;
            _lastAt = at;
            return true;
        }
    }
}
