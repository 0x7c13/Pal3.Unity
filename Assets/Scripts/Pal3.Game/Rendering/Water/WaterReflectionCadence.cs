// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using UnityEngine;

    // Schedule only mirror draws. Selection, material weights, wakes and wave time still advance every frame.
    internal struct WaterReflectionCadence
    {
        // Allow a slightly early display frame to avoid alternating long and short
        // gaps near an exact refresh divisor. Repay the advance on subsequent frames.
        private const float TimingTolerance = 0.0025f;
        private float _phase;
        private float _stallRecovery;

        internal bool TrySkip(float deltaTime, int rateLimit, bool reusable)
        {
            if (!reusable || !(deltaTime > 0f))
            {
                this = default;
                return false;
            }

            float step = deltaTime * rateLimit;
            float tolerance = TimingTolerance * rateLimit;
            if (step >= 2f)
            {
                // Ignore an isolated hitch. For repeated hitches, allow the short
                // frames between them to use at most two missed mirror periods.
                float missed = Mathf.Min(step - 1f, 2f);
                _phase = _stallRecovery > 0f ? missed : 0f;
                _stallRecovery = missed + tolerance;
                return false;
            }

            _stallRecovery = Mathf.Max(0f, _stallRecovery - step);
            _phase += step;
            if (_phase < 1f - tolerance)
            {
                return true;
            }

            // Only carry more than the usual one period during recovery.
            _phase = Mathf.Min(_phase - 1f, Mathf.Max(1f, _stallRecovery));
            return false;
        }
    }
}
