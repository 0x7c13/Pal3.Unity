// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using Engine.Display;

    // Select among the existing spatial scale presets. Transitions and pauses
    // must not cost a quality tier, and recovery must be slower than reduction.
    internal sealed class AdaptiveResolution
    {
        private int _frames;
        private double _elapsed;
        private int _healthyWindows;
        private double _target;

        internal UpscalingQuality Quality { get; private set; } = UpscalingQuality.Quality;

        internal bool Sample(double seconds, IDisplaySettings display)
        {
            // A requested refresh mode may be pending or denied by the device.
            double target = display.AdaptedFrameRate;
            if (target != _target || !(seconds > 0 && seconds < .15) || target <= 0)
            {
                _target = target;
                ClearWindow();
                return false;
            }

            _frames++;
            _elapsed += seconds;
            if (_elapsed < 2)
                return false;
            double ratio = _frames / (_elapsed * target);
            _elapsed = 0;
            _frames = 0;
            _healthyWindows = ratio >= .97 ? _healthyWindows + 1 : 0;
            if (ratio < .85 && Quality != UpscalingQuality.Performance)
            {
                Quality = Quality == UpscalingQuality.Quality ? UpscalingQuality.Balanced : UpscalingQuality.Performance;
                return true;
            }
            if (_healthyWindows >= 5 && Quality != UpscalingQuality.Quality)
            {
                Quality = Quality == UpscalingQuality.Performance ? UpscalingQuality.Balanced : UpscalingQuality.Quality;
                _healthyWindows = 0;
                return true;
            }
            return false;
        }

        internal void Reset()
        {
            ResetSamples();
            Quality = UpscalingQuality.Quality;
        }

        // Discard the first delta spanning a transition, without changing the preset.
        internal void ResetSamples()
        {
            _target = 0;
            ClearWindow();
        }

        private void ClearWindow()
        {
            _frames = 0;
            _elapsed = 0;
            _healthyWindows = 0;
        }
    }
}
