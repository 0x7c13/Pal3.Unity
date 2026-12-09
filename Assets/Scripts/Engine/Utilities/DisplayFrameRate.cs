// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Utilities
{
    using UnityEngine;

    public static class DisplayFrameRate
    {
        public static double RefreshRate => ValidRefreshRate(Screen.currentResolution.refreshRateRatio.value);

        public static double ValidRefreshRate(double refreshRate) =>
            double.IsFinite(refreshRate) && refreshRate >= 1 && refreshRate <= int.MaxValue ? refreshRate : 60;
    }

    // A presentation clock only: simulation and audio must advance separately.
    public sealed class DisplayFramePacer
    {
        private double _lastFrame = double.NegativeInfinity;

        public bool TryAdvance(double now, double refreshRate)
        {
            if (!double.IsFinite(now))
                return false;
            // Floating-point rounding must not defer a callback that arrives
            // exactly one display period after the previous frame.
            const double timestampTolerance = 1e-9;
            if (now >= _lastFrame && now - _lastFrame + timestampTolerance < 1 / DisplayFrameRate.ValidRefreshRate(refreshRate))
                return false;
            _lastFrame = now;
            return true;
        }
    }
}
