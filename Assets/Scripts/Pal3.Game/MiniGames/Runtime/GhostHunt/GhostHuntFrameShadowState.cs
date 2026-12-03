// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using Core.Primitives;

    // A 41CFFF/41D0F6/41D145/41D154. The story owner retains this state across
    // hosts; the mirror timer and the texture array have separate owners.
    internal sealed class GhostHuntFrameShadowState
    {
        internal bool Active
        {
            get; private set;
        }

        internal int FrameCount
        {
            get; private set;
        }

        internal int FrameIndex
        {
            get; private set;
        }

        internal int Rate { get; private set; } = 26;

        internal float Accumulator
        {
            get; private set;
        }

        // Original GameBox units, in native quad order. No Unity conversion or
        // mutable array escapes this cache. A failed query must retain it.
        internal GameBoxVector3 Point0
        {
            get; private set;
        }

        internal GameBoxVector3 Point1
        {
            get; private set;
        }

        internal GameBoxVector3 Point2
        {
            get; private set;
        }

        internal GameBoxVector3 Point3
        {
            get; private set;
        }

        internal void Start(int count, int rate)
        {
            FrameCount = count;
            Rate = rate;
            Active = true;
        }

        internal void Tick(float delta)
        {
            // Native stores Single but compares the retained sum against 1/rate.
            // Double intermediates are the managed compatibility boundary;
            // they do not claim bit-exact emulation of the A x87 backend.
            double sum = (double)Accumulator + delta;
            Accumulator = (float)sum;
            if (sum > 1d / Rate)
            {
                Accumulator = 0f;
                FrameIndex++;
            }
            // Native checks wrap even when this callback did not advance.
            if (FrameIndex >= FrameCount)
            {
                FrameIndex = 0;
            }
        }

        internal void Disable()
        {
            Active = false;
            FrameIndex = 0;
        }

        internal void Clear()
        {
            Disable();
            FrameCount = 0;
        }

        internal void UpdateCachedQuad(bool querySucceeded, GameBoxVector3 point0,
            GameBoxVector3 point1, GameBoxVector3 point2, GameBoxVector3 point3)
        {
            if (!querySucceeded)
            {
                return;
            }
            Point0 = point0;
            Point1 = point1;
            Point2 = point2;
            Point3 = point3;
        }
    }
}
#endif
