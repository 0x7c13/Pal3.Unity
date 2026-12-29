// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game
{
    using UnityEngine;

    internal static class GameViewport
    {
        // Layout and hit testing share screen pixels, including the mobile gesture area.
        internal static Rect Bounds => Application.isMobilePlatform
            ? new Rect(0, 0, Screen.width, Screen.height)
            : Screen.safeArea;
    }
}
