// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Engine.Services;
    using GameSystems.Inventory;
    using GameSystems.WorldMap;
    using Script;
    using UnityEngine;

    internal readonly partial struct ScenePatch
    {
        internal string ManualFlightRestriction(bool traditional)
        {
            string T(string simplified, string alternate) => traditional ? alternate : simplified;
#if PAL3
            return _scene.IsCity("Q14") ? T("鬼界外围不能御剑飞行", "鬼界外圍不能御劍飛行") : null;
#elif PAL3A
            // BigMap 106 and 109 have no return route. Q11 is only entered from Q06 script 2011.
            if (_scene.IsCity("Q04"))
                return T("里蜀山不能御剑飞行", "裡蜀山不能御劍飛行");
            if (_scene.IsCity("Q06"))
                return T("京城不能御剑飞行", "京城不能御劍飛行");
            if (_scene.IsCity("Q11"))
                return T("此处不能御剑飞行", "此處不能御劍飛行");

            // Q02/1123, Q07/1033 and Q10/1050 prohibit leaving at night.
            // Q02/Y is the daytime terrace. Its night variant is YY.
            if ((_scene.IsCity("Q02") || _scene.IsCity("Q07") || _scene.IsCity("Q10")) &&
                _scene.SceneName is { Length: > 1 } && _scene.SceneName.EndsWith("y", StringComparison.OrdinalIgnoreCase))
                return T("夜间不能御剑离开此地", "夜間不能御劍離開此地");

            // Q02/1008 shares the temple interior between day and night.
            if (_scene.Is("Q02", "QN03") && StoryStage is >= 20900 and < 21200 or >= 60400 and < 61100
                or >= 71500 and < 71600 or >= 100400 and < 100700)
                return T("夜间不能御剑离开此地", "夜間不能御劍離開此地");

            // Q03/6002 leaves the exit inactive until the meeting in Q03/2001.
            if (_scene.IsCity("Q03") && StoryStage is >= 30700 and < 30900)
                return T("暂时不能离开绿萝山", "暫時不能離開綠蘿山");

            // Match the temporary exit locks in Q05/1501 and Q08/1401–1402.
            if (_scene.IsCity("Q05") && StoryStage is >= 50600 and < 60100)
                return T("胜州诸事未了，暂时不能离开", "勝州諸事未了，暫時不能離開");
            if (_scene.IsCity("Q08") && StoryStage is >= 90700 and < 91000)
                return T("救温慧要紧，暂时不能离开军营", "救溫慧要緊，暫時不能離開軍營");

            return null;
#endif
        }

        private static int StoryStage =>
            ServiceLocator.Instance.Get<IUserVariableStore<ushort, int>>().Get(ScriptConstants.MainStoryVariableId);

#if PAL3A
        // A shortcut bypasses the route to the exit as well as script 1501.
        // Apply the same region changes only on entry, never in a capability query.
        internal void ApplyManualDepartureRegions(WorldMapManager world)
        {
            if (_scene.IsCity("Q10"))
            {
                world.Execute(new WorldMapEnableRegionCommand(14, 2));
            }
            else if ((_scene.IsCity("Q05") && StoryStage == 60100) ||
                (_scene.IsCity("Q02") && StoryStage == 180500))
            {
                // Q02/6027 normally hides both destinations on entering the rear mountain.
                world.Execute(new WorldMapEnableRegionCommand(0, 0));
                world.Execute(new WorldMapEnableRegionCommand(1, 0));
            }
            else if (_scene.IsCity("Q02") && StoryStage >= 21200)
            {
                world.Execute(new WorldMapEnableRegionCommand(0, 2));
                world.Execute(new WorldMapEnableRegionCommand(1, 2));
                world.Execute(new WorldMapEnableRegionCommand(2, 2));
                world.Execute(new WorldMapEnableRegionCommand(4, 2));
            }
        }
#endif

        internal bool CanUseEarthOrb(IUserVariableStore<ushort, int> variables)
        {
#if PAL3
            return !_scene.IsCity("m22");
#elif PAL3A
            const int lockedMountShuStory = 170900;
            return !_scene.IsCity("m08") && !_scene.IsCity("m10") && !_scene.IsCity("m11") && !_scene.IsCity("m18") &&
                (!_scene.IsCity("m02") || variables.Get(ScriptConstants.MainStoryVariableId) != lockedMountShuStory);
#endif
        }

#if PAL3
        // M22/107, M23/108 and the reunion at M25/1001 must run first.
        internal bool BlockMazeReturn(int region) =>
            region is 4 or 14 && StoryStage < 110900 || region == 33 && StoryStage < 151100;

        internal bool IsWolfReplay => _scene.Is("m18", "_b");

        internal bool WaitForDockFade => _scene.Is("m06", "1");

        internal bool RefreshAntiques => _scene.Is("q01", "1n07a");

        internal bool CompletedStealth(InventoryManager inventory, Vector2Int tile) =>
            _scene.IsCity("q01")
                ? inventory.HaveItem(6308) || inventory.HaveItem(6309) || inventory.HaveItem(6310)
                : tile.x is >= 23 and < 30 && tile.y is >= 93 and < 96;
#elif PAL3A
        // M06/1401 and 1601 lead back to Shengzhou before flight unlocks.
        internal bool BlockMazeReturn(int region) => region == 8 && StoryStage < 60100;

        internal bool UnlockBeforeDeparture => _scene.IsCity("Q02") && StoryStage == 30101;
#endif
    }
}
