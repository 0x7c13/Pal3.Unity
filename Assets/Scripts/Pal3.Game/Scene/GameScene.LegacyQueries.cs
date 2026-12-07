// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using State;

    public sealed partial class GameScene
    {
        private byte GetCompatibleScriptSwitchState(string sceneName, int objectId)
        {
            // Same-room126 is always the live low-WORD lookup, independent of
            // old-remake policy or whether this room has been published.
            if (NativeArchiveQueryNames.Matches(sceneName, ScnFile.SceneInfo.SceneName))
                return FindNativeQueryLive(unchecked((ushort)objectId))?.ObjectInfo.SwitchState ?? 0;

            string city = ScnFile.SceneInfo.CityName;
            NativeArchiveQueryResult result = _sceneStateManager.NativeArchiveQueries.Lookup(city, sceneName, objectId);
            if (result.Status == NativeArchiveQueryStatus.Found)
                return result.Record.Switch;
            if (result.Status == NativeArchiveQueryStatus.Absent)
                return 0;

            if ((_sceneStateManager.Compatibility & LegacySaveCompatibility.SceneQueryCheckpoint) != 0)
            {
                if (_sceneStateManager.TryGetSceneObjectStateOverride(city, sceneName, objectId, out var saved) &&
                    saved.SwitchState.HasValue)
                    return saved.SwitchState.Value;
                return FindObjectInRoom(sceneName, objectId)?.SwitchState ?? 0;
            }

            return NativeArchiveQueryValues.ReadSwitch(_sceneStateManager.NativeArchiveQueries, city, sceneName, objectId);
        }

#if PAL3A
        private bool TryGetCompatibleScriptChestState(string sceneName, int objectId, out byte state)
        {
            state = 0;
            // Preserve A163's no-write result for an empty native C string.
            if (NativeArchiveQueryNames.Matches(sceneName, string.Empty))
                return false;

            string city = ScnFile.SceneInfo.CityName;
            NativeArchiveQueryResult result = _sceneStateManager.NativeArchiveQueries.Lookup(city, sceneName, objectId);
            if (result.Status == NativeArchiveQueryStatus.Absent)
                return false;
            if (result.Status == NativeArchiveQueryStatus.Found)
            {
                if (result.Record.Type is not (26 or 41))
                    return false;
                if (result.Record.LegacyChestCheckpoint)
                {
                    // This is the published old-remake result. Later live
                    // changes and the global unknown-room policy do not apply.
                    state = result.Record.LegacyChestState ?? 0;
                    return true;
                }
            }
            else if ((_sceneStateManager.Compatibility & LegacySaveCompatibility.SceneQueryCheckpoint) != 0)
            {
                // Reuse the historical lookup: current-room first live ID,
                // otherwise first authored SCN ID, before consulting World.
                var info = FindObjectInRoom(sceneName, objectId);
                if (!info.HasValue || (int)info.Value.Type is not (26 or 41))
                    return false;
                if (_sceneStateManager.TryGetSceneObjectStateOverride(city, sceneName, objectId, out var saved))
                    state = saved.ChestState ?? 0;
                return true;
            }

            return NativeArchiveQueryValues.TryReadChest(_sceneStateManager.NativeArchiveQueries,
                city, sceneName, objectId, out state);
        }
#endif
    }
}
