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
            // PAL3 SystemUI directly consumes the SceneMgr save flag.
            return type != SceneType.Maze && !string.Equals(city, "m02", StringComparison.OrdinalIgnoreCase);
#elif PAL3A
            // PAL3A's button rejects only type2 with a cleared save flag.
            // Its real m02 scenes are both type2, unlike PAL3's interiors.
            return type != SceneType.Maze;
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
