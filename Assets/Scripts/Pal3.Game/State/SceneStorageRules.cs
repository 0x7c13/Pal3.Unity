// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using Core.Contract.Enums;

    internal static class SceneStorageRules
    {
        internal static bool AllowsOrdinarySave(SceneType type, string city)
        {
#if PAL3
            // Allow ordinary saving during normal free gameplay across all valid scene types, including mazes.
            return type is SceneType.OutDoor or SceneType.InDoor or SceneType.Maze;
#elif PAL3A
            // Allow ordinary saving during normal free gameplay across all valid scene types, including mazes.
            return type is SceneType.OutDoor or SceneType.InDoor or SceneType.Maze;
#endif
        }

        internal static bool AllowsUserLoad(string city)
        {
#if PAL3
            // Native SystemUI rejects loading within both ship mazes.
            return !string.Equals(city, "m04", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(city, "m05", StringComparison.OrdinalIgnoreCase);
#elif PAL3A
            // PAL3A SystemUI.LoadNote has no corresponding source-city test.
            return true;
#endif
        }
    }
}
