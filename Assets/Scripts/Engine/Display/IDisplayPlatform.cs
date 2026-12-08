// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Display
{
    using System;

    public interface IDisplayPlatform : IDisposable
    {
        DisplayCapabilities ReadCapabilities();

        // Idempotent: reconcile the latest intent and any pending native receipt.
        void Apply(FrameRatePlan plan);

        void Invalidate();
    }
}
