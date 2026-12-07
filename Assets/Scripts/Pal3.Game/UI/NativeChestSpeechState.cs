// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI
{
    using System;

    // 403504 Update and the mode2 branch of 40352F Render are separate
    // callbacks. Render consumes accumulated age, not just this frame's dt.
    internal sealed class NativeChestSpeechState
    {
        internal float Age;
        internal float Hold = 8.6f;
        internal byte Alpha = 255;
        internal bool Fading;
        internal bool Active = true;

        internal void Update(float delta)
        {
            if (Active)
                Age += delta;
        }

        internal void Render()
        {
            if (!Active)
                return;
            if (!Fading)
            {
                Hold -= Age;
                if (Hold <= 0f)
                {
                    Hold = 0f;
                    Fading = true;
                }
                Alpha = 255;
            }
            else
            {
                // 42126666=36.6 is rounded before multiplying age.
                int speed = (int)Math.Round(36.6f, MidpointRounding.ToEven);
                int value = (int)Math.Round((double)Alpha - speed * (double)Age, MidpointRounding.ToEven);
                Alpha = (byte)Math.Max(0, value);
            }
            if (Alpha == 0)
            {
                Active = false;
                Fading = false;
            }
        }
    }
}
#endif
