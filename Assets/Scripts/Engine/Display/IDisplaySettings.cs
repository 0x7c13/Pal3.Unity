// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Display
{
    using System;
    using System.Collections.Generic;

    // Read-only menu contract. Preferences belong to the game's settings store.
    public interface IDisplaySettings
    {
        event Action Changed;

        DisplayCapabilities Capabilities
        {
            get;
        }

        IReadOnlyList<int> AvailableRates
        {
            get;
        }

        FrameRatePlan Plan
        {
            get;
        }

        double AdaptedFrameRate
        {
            get;
        }
    }
}
