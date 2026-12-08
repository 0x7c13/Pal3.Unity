// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Display
{
    public readonly struct FrameRatePlan
    {
        public FrameRatePlan(int frameRate, int vSyncCount, DisplayMode mode, double presentationRate = 0)
        {
            FrameRate = frameRate;
            VSyncCount = vSyncCount;
            Mode = mode;
            PresentationRate = presentationRate > 0 ? presentationRate : frameRate;
        }

        public int FrameRate
        {
            get;
        }

        public double PresentationRate
        {
            get;
        }

        public int VSyncCount
        {
            get;
        }

        public DisplayMode Mode
        {
            get;
        }
    }
}
