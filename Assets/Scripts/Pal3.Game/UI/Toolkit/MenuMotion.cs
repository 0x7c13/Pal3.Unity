// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using UnityEngine;

    internal static class MenuMotion
    {
        // Peak speed at one third of the journey. Both ends come to rest.
        internal static float Sweep(float time)
        {
            float t = Mathf.Clamp01(time);
            return Mathf.Min(1, t * t * (6 + t * (3 * t - 8)));
        }

        internal static float EaseOut(float time)
        {
            float remaining = 1 - Mathf.Clamp01(time);
            return 1 - remaining * remaining * remaining;
        }

        // A single small overshoot for entrances, never for counters or opacity.
        internal static float Settle(float time)
        {
            float t = Mathf.Clamp01(time) - 1;
            return 1 + t * t * (2.4f * t + 1.4f);
        }
    }
}
