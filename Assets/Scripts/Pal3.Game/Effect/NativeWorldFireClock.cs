// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using System;

    internal sealed class NativeWorldFireClock
    {
        internal const int FrameCount = 16;
        internal const float FrameSeconds = .1f;

        internal int Frame
        {
            get; private set;
        }

        internal float Remainder
        {
            get; private set;
        }

        internal void Advance(float delta)
        {
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
            Remainder += delta;
            if (Remainder > FrameSeconds)
            {
                Remainder -= FrameSeconds;
                Frame++;
            }
            if (Frame >= FrameCount)
                Frame = 0;
        }
    }
}
