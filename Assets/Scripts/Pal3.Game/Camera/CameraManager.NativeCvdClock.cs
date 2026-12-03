// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Camera
{
    using System;

    /// <summary>
    /// The latest completed render interval, consumed by subsequent model Updates.
    /// PAL3's BeginScene/GetDeltaTime source defines this rule; PAL3A is a
    /// same-source engine assumption, not an independently recovered engine body.
    /// </summary>
    internal sealed class NativeCvdRenderClock
    {
        private double _previousRenderTime;
        private int? _previousFrame;

        internal double Delta
        {
            get; private set;
        }

        internal int RenderFrameCount
        {
            get; private set;
        }

        internal bool Record(double timestamp, int frame)
        {
            if (double.IsNaN(timestamp) || double.IsInfinity(timestamp) || timestamp < 0d)
                throw new ArgumentOutOfRangeException(nameof(timestamp));
            // Built-in/SRP callbacks and camera-stack duplicates must not turn
            // one rendered Unity frame into multiple model-clock intervals.
            if (_previousFrame == frame)
                return false;
            double interval = Math.Max(0d, timestamp - _previousRenderTime);
            Delta = interval >= .5d ? (double).1f : interval;
            _previousRenderTime = timestamp;
            _previousFrame = frame;
            RenderFrameCount++;
            return true;
        }
    }
}
