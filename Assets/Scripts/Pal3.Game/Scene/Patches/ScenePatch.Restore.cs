// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Services;
    using SceneObjects;
    using State;

    internal readonly partial struct ScenePatch
    {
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

#if PAL3
        private static readonly HashSet<string> UnmarkedBridgeRooms =
            new(StringComparer.OrdinalIgnoreCase) { "A", "B", "C", "D", "A1", "B1", "C1", "D1" };
#endif

        internal bool MarksScriptObjectMoved()
        {
#if PAL3
            return !_scene.Is("m08", "3") &&
                !(_scene.IsCity("m15") && UnmarkedBridgeRooms.Contains(_scene.SceneName));
#elif PAL3A
            return true;
#endif
        }

        internal static float? LegacyActorScale(GameSaveSnapshot snapshot, int actorId)
        {
#if PAL3A
            if (actorId == (int)PlayerActorId.WangPengXu &&
                snapshot.Variables.GetValueOrDefault(ScriptConstants.MainStoryVariableId) is 41300 or 41400)
                return .3f;
#endif
            return null;
        }

#if PAL3
        internal static GameSystems.Special.SpecialGameplayState InferLegacyUnlocks(GameSaveSnapshot snapshot)
        {
            // Earlier v2 checkpoints lack both flags. The original story unlocks purification
            // at 40100 and sword travel in Q11 script 1001 at 111000.
            int story = snapshot.Variables.GetValueOrDefault(ScriptConstants.MainStoryVariableId);
            return new GameSystems.Special.SpecialGameplayState
            {
                SwordPurifyingEnabled = story >= 40100,
                SwordSkillEnabled = story >= 111000,
                SwordFacesKnown = snapshot.Battle?.MagicSword?.PurificationCount is null or 0,
            };
        }

        // Native archive names have their own comparison rules.
        internal bool ArchiveUnchangedTrigger => NativeArchiveQueryNames.Matches(_scene.CityName, "m22") &&
            NativeArchiveQueryNames.Matches(_scene.SceneName, "4");

        internal void BeforeRestore(SceneStateManager state, bool restoreCheckpointObjects, HashSet<int> skip)
        {
            // Creating the master switch synchronizes the native flower flag.
            var master = DivineTreeMaster;
            if (_scene.Is(master.City, master.Room))
                state.NativeDivineTreeFlowersOpen = null;

            // M15/C entry 1502 repositions both bridges from the D1 switch.
            // Match the exclusions in transitions 105, 109 and 112 so loading
            // a checkpoint cannot add that offset to an already moved bridge.
            if (restoreCheckpointObjects && _scene.Is("m15", "c"))
            {
                skip.Add(10);
                skip.Add(14);
            }
        }

        // M17/6 script 182 resets the puzzle only on this transition.
        // Ordinary restores and the entrance from M17/8 retain the saved stops.
        internal void AfterRestore(SceneStateManager state, bool saveCurrentScene, HashSet<int> skipped)
        {
            if (!saveCurrentScene || !IsFourthTowerFloor)
                return;

            foreach (int id in skipped)
            {
                if (id is >= 3 and <= 27)
                    state.RemoveSceneObjectStateOverride(_scene, id);
            }
        }
#elif PAL3A
        // The ghost frame replays pre-copy Info with native name matching.
        internal static bool CopyGhostPushable(string city) => !NativeArchiveQueryNames.Matches(city, "m02");

        internal static void RestoreLegacyPickup(GameSaveSnapshot snapshot, Script.IUserVariableStore<ushort, int> variables)
        {
            // Older builds gave item 6649 without running Q09 script 3014.
            // Entry 6007 exposes the pickup at stage 1, but 1021 requires
            // stage 2 AND the item. Never rewind later stages or infer a
            // pickup from visibility alone. Do not mutate the source slot.
            if (snapshot.Variables.TryGetValue(0x800F, out int pickupStage) && pickupStage == 1 &&
                snapshot.Items.GetValueOrDefault(6649) > 0 &&
                snapshot.World.Any(item => item.Id == 3 && item.City.Equals("q09", StringComparison.OrdinalIgnoreCase) &&
                    item.Scene.Equals("sn01c", StringComparison.OrdinalIgnoreCase) &&
                    item.State is { TimesCount: 0, RewardCollected: false }))
                variables.Set(0x800F, 2);
        }

        // M17/2001 starts P23 indefinitely. The portal and Pangu use their
        // own scene music, including when entered through an older save.
        internal static bool IsStaleWindMusic(string city, string room, string cue, int loop) =>
            loop == 0 && string.Equals(cue, "P23", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(city, "m18", StringComparison.OrdinalIgnoreCase) ||
             (string.Equals(city, "m02", StringComparison.OrdinalIgnoreCase) && room == "2"));

        // The original archive keeps the tree and the invisible return triggers,
        // but not the three portal effects. Read their progress after record copy.
        internal void RestorePortals(GameScene scene)
        {
            if (!_scene.Is("q02", "ht") ||
                scene.GetSceneObject(29)?.ObjectInfo is not { ScriptId: 1301, Times: 0 } tree)
                return;

            // 1302 disables the tree upon transfer. 1303 disables both fallback
            // triggers on return, after which none of the portals should reopen.
            if (tree.InitActive != 0)
            {
                OpenPortal(30, 1302);
            }
            else if (scene.GetSceneObject(33)?.ObjectInfo is { ScriptId: 1303, InitActive: 1, Times: > 0 } &&
                scene.GetSceneObject(34)?.ObjectInfo is { ScriptId: 1303, InitActive: 1, Times: > 0 })
            {
                OpenPortal(31, 1303);
                OpenPortal(32, 1303);
            }

            void OpenPortal(int id, uint scriptId)
            {
                if (scene.GetSceneObject(id) is AutoTriggerObject { IsActivated: false } portal &&
                    portal.ObjectInfo.ScriptId == scriptId && portal.ObjectInfo.Times > 0 &&
                    !NativeArchiveQueryEligibility.IsEligible(portal.ObjectInfo))
                    scene.Execute(new SceneActivateObjectCommand(id, 1));
            }
        }

        internal bool TryGetProgressActivation(in ScnObjectInfo info, out bool active)
        {
            int id = info.Id;
            // PAL3A 41ECE9 reads the ten gift flags, independently of crafting
            // success or the saved room activation, for every Shushan garden.
            if (id is >= 60 and <= 69 && info.Type == SceneObjectType.General &&
                string.Equals(info.Name, "jc57.pol", StringComparison.OrdinalIgnoreCase) &&
                _scene.IsCity("q02"))
            {
                active = id - 60 < ServiceLocator.Instance.Get<GameSystems.Special.CraftingManager>().ReceivedFlowerSeedCount;
                return true;
            }

            active = false;
            if (id != 163 || !_scene.Is("q01", "q01"))
                return false;

            var titles = ServiceLocator.Instance.GetAllRegisteredServices()
                .OfType<GameSystems.Special.TitleAchievementManager>().FirstOrDefault();
            // Native activation is determined by the separate C1C33C byte,
            // overriding the SCN default and any saved scene-object activation.
            active = titles?.IsGoldenStatueActive == true;
            return true;
        }
#endif
    }
}
