// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using Core.Contract.Enums;

    internal static class SceneStorageRules
    {
        internal static bool AllowsOrdinarySave(SceneType type, bool allowMazeSaving) =>
            type is SceneType.OutDoor or SceneType.InDoor || type == SceneType.Maze && allowMazeSaving;

        internal static bool AllowsUserLoad(string city) => Scene.ScenePatch.AllowsUserLoad(city);
    }
}
