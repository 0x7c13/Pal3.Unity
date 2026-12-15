// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Sce;
    using Data;
    using Dev;
    using Engine.Core.Abstraction;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class MazeRunningScriptScope : IDisposable
        {
            private const uint ScriptId = 60906;
            private readonly ScriptManager _scripts;
            private readonly SceFile _file;

            internal MazeRunningScriptScope(bool includeNativeSystemMenu = false)
            {
                _scripts = Get<ScriptManager>();
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(_file.ScriptBlocks.ContainsKey(ScriptId), Is.False);

                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
#if PAL3A
                if (includeNativeSystemMenu)
                {
                    writer.Write((ushort)180);
                    writer.Write((ushort)0);
                }
#endif
                // ScriptRunnerWaitUntilTimeCommand(30f) keeps the script alive without altering gameplay state.
                writer.Write((ushort)1);
                writer.Write((ushort)0);
                writer.Write(30f);

                _file.ScriptBlocks.Add(ScriptId, new SceScriptBlock
                {
                    Id = ScriptId,
                    Description = "Controlled F06 running script fixture",
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                });

                Assert.That(_scripts.AddScript(ScriptId), Is.True);
            }

            public void Dispose()
            {
                Call(_scripts, "ClearScripts");
                _file.ScriptBlocks.Remove(ScriptId);
            }
        }

        private sealed class MazeSceneTransitionSaveProbe : IDisposable,
            ICommandExecutor<SceneLeavingCurrentSceneNotification>,
            ICommandExecutor<ScenePreLoadingNotification>,
            ICommandExecutor<ScenePostLoadingNotification>
        {
            private readonly SaveManager _saves;
            private readonly SceneManager _scenes;

            internal int LeavingCount
            {
                get; private set;
            }

            internal int PreLoadingCount
            {
                get; private set;
            }

            internal int PostLoadingCount
            {
                get; private set;
            }

            internal bool AllBlockedDuringTransition { get; private set; } = true;

            internal MazeSceneTransitionSaveProbe(SaveManager saves, SceneManager scenes)
            {
                _saves = saves;
                _scenes = scenes;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(SceneLeavingCurrentSceneNotification command)
            {
                LeavingCount++;
                Sample();
            }

            public void Execute(ScenePreLoadingNotification command)
            {
                PreLoadingCount++;
                Sample();
            }

            public void Execute(ScenePostLoadingNotification command)
            {
                PostLoadingCount++;
                Sample();
            }

            private void Sample()
            {
                if (!_scenes.IsLoadingScene ||
                    _saves.CanSave() ||
                    _saves.CanSaveWithoutShortcut() ||
                    _saves.CanUseNativeSaveShortcut() ||
                    _saves.SaveGameStateToSlot(99))
                {
                    AllBlockedDuringTransition = false;
                }
            }

            public void Dispose()
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }

        private static GameScene LoadMazeWithoutCombatNpcs(string city, string room)
        {
            GameScene scene = SceneStorageLoad(city, room);
            foreach (var actor in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc))
            {
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            }

            return scene;
        }

        private static Vector2Int FindWalkableTileOnLayer(GameScene scene, int layerIndex)
        {
            NavLayer layer = scene.GetTilemap().GetLayer(layerIndex);
            int spawn = Array.FindIndex(layer.Tiles, tile => tile.IsWalkable() && tile.DistanceToNearestObstacle > 1);
            if (spawn < 0)
            {
                spawn = Array.FindIndex(layer.Tiles, tile => tile.IsWalkable());
            }

            Assert.That(spawn, Is.GreaterThanOrEqualTo(0), $"Expected a walkable tile on layer {layerIndex}.");
            return new Vector2Int(spawn % layer.Width, spawn / layer.Width);
        }

        private static SceneObject FindMazeSaveStateTarget(GameScene scene)
        {
            SceneObject fallback = null;
            foreach (SceneObject candidate in scene.GetAllSceneObjects().Values.OrderBy(item => item.ObjectInfo.Id))
            {
                SceneObjectType type = candidate.ObjectInfo.Type;
                if (type is SceneObjectType.StaticOrAnimated or SceneObjectType.Chest or SceneObjectType.RareChest
                    or SceneObjectType.Door or SceneObjectType.SavingPoint or SceneObjectType.LiftingPlatform)
                {
                    continue;
                }

#if PAL3A
                // This round trip needs a persistent 85 target. M11/4 starts
                // with two temporary '+' effects that reset on room entry.
                if (!NativeArchiveQueryEligibility.IsEligible(candidate.ObjectInfo) ||
                    type is SceneObjectType.RoadElevatorOrBlocker or SceneObjectType.ThreePhaseBridge or SceneObjectType.ThreePhaseSwitch ||
                    (int)type == 53)
                {
                    continue;
                }
#endif
                if (candidate.IsActivated)
                {
                    return candidate;
                }

                fallback ??= candidate;
            }

            Assert.That(fallback, Is.Not.Null, "Expected an ordinary scene object in the maze fixture.");
            return fallback;
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator SceneStorageMazeSaveAnywhereRoundTripRestoresLayerPositionPartyAndSceneStateAndCapturesNativeUi()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var team = Get<TeamManager>();
            var inventory = Get<InventoryManager>();
            var variables = Get<IUserVariableStore<ushort, int>>();
            var states = Get<GameStateManager>();

#if PAL3
            const string mazeCity = "m17";
            const string mazeRoom = "7";
#elif PAL3A
            const string mazeCity = "m11";
            const string mazeRoom = "4";
#endif
            Action restoreSize = SetRenderSize(new Vector2Int(800, 600));
            try
            {
                yield return WaitForRenderSize(new Vector2Int(800, 600));
                GameScene maze = LoadMazeWithoutCombatNpcs(mazeCity, mazeRoom);
                Assert.That(maze.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
                Assert.That(maze.GetTilemap().GetLayerCount(), Is.GreaterThanOrEqualTo(2),
                    "Use an actual multi-layer maze so layer restoration is exercised.");

                // Place the leader on layer 1 at a real walkable tile with a non-default facing.
                const int targetLayer = 1;
                Vector2Int targetTile = FindWalkableTileOnLayer(maze, targetLayer);
                Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, targetLayer));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, targetTile.x, targetTile.y));
                Pal3.Instance.Execute(new ActorRotateFacingCommand(0, 135));
                Physics.SyncTransforms();

                IGameEntity leader = maze.GetActorGameEntity(0);
                ActorMovementController leaderMovement = leader.GetComponent<ActorMovementController>();
                Assert.That(leaderMovement.GetCurrentLayerIndex(), Is.EqualTo(targetLayer));
                Vector3 savedPosition = leader.Transform.Position;
                float savedFacing = leader.Transform.EulerAngles.y;

                // Configure a distinctive 2-member party, formation, money, and inventory item.
                team.RemoveActor((PlayerActorId)2);
                team.RemoveActor((PlayerActorId)3);
                team.AddActor((PlayerActorId)0);
                team.AddActor((PlayerActorId)1);
                Assert.That(team.TrySetFormationPosition((PlayerActorId)0, ElementPosition.AllyFire), Is.True);
                Assert.That(team.TrySetFormationPosition((PlayerActorId)1, ElementPosition.AllyThunder), Is.True);
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(321));
                int savedMoney = inventory.GetTotalMoney();
                int testItemId = checked((int)Get<GameResourceProvider>().GetGameItemInfos().Values
                    .Where(item => item.Id > 0)
                    .OrderBy(item => item.Id)
                    .First().Id);
                int itemCountBefore = inventory.GetQuantity(testItemId);
                Pal3.Instance.Execute(new InventoryAddItemCommand(testItemId, 3));
                int savedItemCount = inventory.GetQuantity(testItemId);
                Assert.That(savedItemCount, Is.EqualTo(itemCountBefore + 3));

                // Mutate real maze scene state and a global variable.
                SceneObject sceneTarget = FindMazeSaveStateTarget(maze);
                int targetObjectId = sceneTarget.ObjectInfo.Id;
                bool expectedObjectActive = !sceneTarget.IsActivated;
                Pal3.Instance.Execute(new SceneActivateObjectCommand(targetObjectId, expectedObjectActive ? 1 : 0));
                Assert.That(sceneTarget.IsActivated, Is.EqualTo(expectedObjectActive));
                const ushort customGlobalVar = ScriptConstants.GlobalVariableFlag | 906;
                variables.Set(customGlobalVar, 42);

                Assert.That(saves.NativeSystemSaveEnabled, Is.False);
                Assert.That(saves.CanSaveWithoutShortcut(), Is.True);
                Assert.That(saves.CanSave(), Is.True);

                // Open the normal gameplay menu via ToggleMainMenuRequest and enter the System tab.
                Pal3.Instance.Execute(new ToggleMainMenuRequest());
                yield return null;
                Assert.That(menu.IsOpen, Is.True);
                Assert.That(menu.IsServiceMenuOpen, Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(saves.NativeSystemSaveEnabled, Is.False);
                Assert.That(saves.CanSave(), Is.True);

                yield return Activate(ButtonFor("系统"), "mouse");
                yield return null;
                Assert.That(View().Title, Is.EqualTo("存储进度"));
                Button saveTabButton = View().Content.GetComponentsInChildren<NativeMenuControl>()
                    .Single(control => control.Label is "存储进度" or "储存进度").GetComponent<Button>();
                Assert.That(saveTabButton.interactable, Is.True);
                Assert.That(saves.NativeSystemSaveEnabled, Is.False);

                // Capture native UI AFTER screenshot for maze save entry.
                Canvas.ForceUpdateCanvases();
                yield return null;
                Capture(View(), "F06-maze-save-entry");

                // Navigate to group 90-99 and save into manual slot 99 through the native UI.
                Button groupButton = View().Content.GetComponentsInChildren<NativeMenuControl>()
                    .Single(control => control.Label.StartsWith("存档 ", StringComparison.Ordinal)).GetComponent<Button>();
                yield return Activate(groupButton, "mouse");
                yield return Activate(ButtonFor("90–99"), "mouse");
                yield return WaitForSaveRows();
                Button slot99Button = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
                Assert.That(slot99Button.interactable, Is.True);
                yield return Activate(slot99Button, "pad");
                yield return null;

                SaveManager.SaveSlotCardData card = saves.GetSlotCardData(99);
                Assert.That(card.Readable, Is.True);
                Assert.That(card.Money, Is.EqualTo(savedMoney));
                Assert.That(card.Party.Select(member => member.ActorId).ToArray(), Is.EqualTo(new[] { 0, 1 }));
                Assert.That(card.Screenshot, Is.Not.Null.And.Not.Empty);

                // Capture native UI AFTER screenshot showing the rendered maze saved card.
                Canvas.ForceUpdateCanvases();
                yield return null;
                Capture(View(), "F06-maze-saved-card");

                menu.HideMenu();
                states.TryGoToState(GameState.Gameplay);
                Assert.That(saves.NativeSystemSaveEnabled, Is.False);
                Assert.That(saves.CanSave(), Is.True);

                // Mutate scene, position/layer, party, inventory, money, and scene state before loading.
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(777));
                Pal3.Instance.Execute(new InventoryAddItemCommand(testItemId, 2));
                team.AddActor((PlayerActorId)2);
                team.TrySetFormationPosition((PlayerActorId)0, ElementPosition.AllyWater);
                variables.Set(customGlobalVar, 7);
                Pal3.Instance.Execute(new SceneActivateObjectCommand(targetObjectId, !expectedObjectActive ? 1 : 0));
                LoadMazeWithoutCombatNpcs("m02", "1");
                Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m02", "1"), Is.True);

                // Load slot 99 through the production save loader and verify full restoration.
                Assert.That(saves.TryLoadSlot(99, card.Revision, menu.HideMenu, out bool changed), Is.True);
                Assert.That(changed, Is.False);
                yield return Wait(() => !saves.IsRestoring, "maze save-anywhere round-trip restore");

                GameScene reloaded = Get<SceneManager>().GetCurrentScene();
                Assert.That(reloaded.GetSceneInfo().Is(mazeCity, mazeRoom), Is.True);
                Assert.That(reloaded.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));

                IGameEntity reloadedLeader = reloaded.GetActorGameEntity(0);
                ActorMovementController reloadedMovement = reloadedLeader.GetComponent<ActorMovementController>();
                Assert.That(reloadedMovement.GetCurrentLayerIndex(), Is.EqualTo(targetLayer));
                Assert.That(Vector3.Distance(reloadedLeader.Transform.Position, savedPosition), Is.LessThan(0.05f));
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(reloadedLeader.Transform.EulerAngles.y, savedFacing)), Is.LessThan(1f));

                Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.Zero);
                Assert.That(team.GetActorsInTeam().Select(id => (int)id).OrderBy(id => id).ToArray(),
                    Is.EqualTo(new[] { 0, 1 }));
                Assert.That(team.GetFormationPosition((PlayerActorId)0), Is.EqualTo(ElementPosition.AllyFire));
                Assert.That(team.GetFormationPosition((PlayerActorId)1), Is.EqualTo(ElementPosition.AllyThunder));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(savedMoney));
                Assert.That(inventory.GetQuantity(testItemId), Is.EqualTo(savedItemCount));

                Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride(mazeCity, mazeRoom, targetObjectId,
                    out SceneObjectStateOverride restoredOverride), Is.True);
                Assert.That(restoredOverride.IsActivated, Is.EqualTo(expectedObjectActive));
                Assert.That(reloaded.GetSceneObject(targetObjectId).IsActivated, Is.EqualTo(expectedObjectActive));
                Assert.That(variables.Get(customGlobalVar), Is.EqualTo(42));
                Assert.That(saves.NativeSystemSaveEnabled, Is.False);
                Assert.That(saves.CanSave(), Is.True);
            }
            finally
            {
                menu.HideMenu();
                restoreSize();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator SceneStorageMazeSaveAnywhereKeepsSavePointAndScriptedSaveCompatibility()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var gameplay = Get<PlayerGamePlayManager>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();

            // 1. Existing real SavingPointObject remains functional and retains approach protection.
            GameScene scene = LoadSavingPointScene();
            Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
            foreach (var actor in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc))
            {
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            }

            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.CanSave(), Is.True);

            var (point, player) = PositionForSavingPoint(scene);
            StartSavingPointFixture(scene, point, player);
            Assert.That(gameplay.IsApproachingSavingPoint, Is.True);
            Assert.That(saves.CanSave(), Is.False, "Approach locks control and must block saving until arrival.");
            yield return Wait(() => !gameplay.IsApproachingSavingPoint, "saving-point approach completes");

            Assert.That(menu.IsOpen, Is.True);
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            Assert.That(saves.NativeSystemSaveEnabled, Is.True);
            Assert.That(saves.CanSave(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            SaveManager.SaveSlotCardData pointCard = saves.GetSlotCardData(99);
            Assert.That(pointCard.Readable, Is.True);
            Vector3 savedPointPosition = player.Transform.Position;

            menu.CloseServiceMenu();
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.CanSave(), Is.True);

            // Load the save-point slot back after moving to another maze.
            LoadMazeWithoutCombatNpcs("m02", "1");
            Assert.That(saves.TryLoadSlot(99, pointCard.Revision, menu.HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "save-point slot restore");
            IGameEntity restoredPlayer = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(0);
            Assert.That(Vector3.Distance(restoredPlayer.Transform.Position, savedPointPosition), Is.LessThan(0.05f));

            // 2. NativeSystemSaveEnabled keeps scripted save-point saving working even while its owning script is still running.
            GameScene maze = LoadMazeWithoutCombatNpcs("m02", "1");
            Assert.That(maze.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
            using (new MazeRunningScriptScope(includeNativeSystemMenu: true))
            {
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.GreaterThan(0));
#if PAL3
                Assert.That(saves.NativeSystemSaveEnabled, Is.False);
                Assert.That(saves.CanSave(), Is.False, "Running script must block ordinary saving.");
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);

                menu.OpenNativeSystemMenu();
                yield return null;
#elif PAL3A
                // Let the real owning script run opcode 180 and pause on its trailing wait while still active.
                yield return Wait(() => menu.IsServiceMenuOpen, "owning script opens PAL3A system save menu");
#endif
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.GreaterThan(0),
                    "The owning script remains running while the scripted save menu is open.");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(saves.NativeSystemSaveEnabled, Is.True);
                Assert.That(saves.CanSaveWithoutShortcut(), Is.True);
                Assert.That(saves.CanSave(), Is.True);
                Assert.That(saves.SaveGameStateToSlot(99), Is.True);

                menu.CloseServiceMenu();
                Assert.That(saves.NativeSystemSaveEnabled, Is.False);
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.GreaterThan(0));
                Assert.That(saves.CanSave(), Is.False,
                    "Once the scripted save point closes, the still-running script blocks saving again.");
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            }

            states.TryGoToState(GameState.Gameplay);
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(saves.CanSave(), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator SceneStorageMazeSaveAnywherePreservesAllProtectedStates()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var scenes = Get<SceneManager>();
            var states = Get<GameStateManager>();
            var playerActors = Get<PlayerActorManager>();

            GameScene maze = LoadMazeWithoutCombatNpcs("m02", "1");
            Assert.That(maze.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
            Assert.That(saves.CanSave(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            SaveManager.SaveSlotCardData baselineCard = saves.GetSlotCardData(99);

            // 1. Battle protection (Combat state and battle overworld suspension).
            Func<bool> previousCombatHold = states.HoldsCombatState;
            try
            {
                states.HoldsCombatState = () => true;
                Assert.That(states.TryGoToState(GameState.Combat), Is.True);
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.CanSaveWithoutShortcut(), Is.False);
                Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);

                states.HoldsCombatState = () => false;
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                scenes.SuspendOverworldForBattle(maze);
                Assert.That(scenes.IsOverworldSuspendedForBattle, Is.True);
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
                bool previousNativeSave = saves.NativeSystemSaveEnabled;
                try
                {
                    saves.NativeSystemSaveEnabled = true;
                    states.TryGoToState(GameState.UI);
                    Assert.That(saves.CanSave(), Is.False, "Battle suspension overrides even NativeSystemSaveEnabled.");
                }
                finally
                {
                    saves.NativeSystemSaveEnabled = previousNativeSave;
                }
            }
            finally
            {
                if (scenes.IsOverworldSuspendedForBattle)
                {
                    scenes.ResumeOverworldAfterBattle(maze, restoreScene: true);
                }

                states.HoldsCombatState = previousCombatHold;
                states.TryGoToState(GameState.Gameplay);
            }

            Assert.That(saves.CanSave(), Is.True);

            // 2. Scripts, cutscenes, and control/input locks.
            Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

            using (new MazeRunningScriptScope())
            {
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.CanSaveWithoutShortcut(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
                states.TryGoToState(GameState.UI);
                Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);
                Assert.That(saves.CanSave(), Is.False);
            }

            states.TryGoToState(GameState.Gameplay);
            Guid controlLocker = Guid.NewGuid();
            playerActors.AddControlLocker(controlLocker);
            try
            {
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            }
            finally
            {
                playerActors.RemoveControlLocker(controlLocker);
            }

            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            try
            {
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            }
            finally
            {
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                states.TryGoToState(GameState.Gameplay);
            }

            // 3. Scene transitions (leaving, pre-loading, post-loading).
            using (var transitionProbe = new MazeSceneTransitionSaveProbe(saves, scenes))
            {
                scenes.LoadScene("m02", "1");
                Assert.That(transitionProbe.LeavingCount, Is.EqualTo(1));
                Assert.That(transitionProbe.PreLoadingCount, Is.EqualTo(1));
                Assert.That(transitionProbe.PostLoadingCount, Is.EqualTo(1));
                Assert.That(transitionProbe.AllBlockedDuringTransition, Is.True);
            }

            Assert.That(scenes.IsLoadingScene, Is.False);
            LoadMazeWithoutCombatNpcs("m02", "1");
            Assert.That(saves.CanSave(), Is.True);

            // 4. Save restore protection.
            bool blockedDuringRestore = false;
            Assert.That(saves.TryLoadSlot(99, baselineCard.Revision, () =>
            {
                bool previousNativeSave = saves.NativeSystemSaveEnabled;
                try
                {
                    saves.NativeSystemSaveEnabled = true;
                    blockedDuringRestore = saves.IsRestoring &&
                        !saves.CanSave() &&
                        !saves.CanSaveWithoutShortcut() &&
                        !saves.CanUseNativeSaveShortcut() &&
                        !saves.SaveGameStateToSlot(99);
                }
                finally
                {
                    saves.NativeSystemSaveEnabled = previousNativeSave;
                }

                menu.HideMenu();
            }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            Assert.That(blockedDuringRestore, Is.True);
            yield return Wait(() => !saves.IsRestoring, "protected save restore finishes");
            Assert.That(saves.CanSave(), Is.True);

            // 5. Title/gallery replay and video playback protection.
            bool previousTitleReplay = saves.IsTitleReplayActive;
            try
            {
                saves.IsTitleReplayActive = true;
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
                bool previousNativeSave = saves.NativeSystemSaveEnabled;
                try
                {
                    saves.NativeSystemSaveEnabled = true;
                    states.TryGoToState(GameState.UI);
                    Assert.That(saves.CanSave(), Is.False);
                }
                finally
                {
                    saves.NativeSystemSaveEnabled = previousNativeSave;
                    states.TryGoToState(GameState.Gameplay);
                }
            }
            finally
            {
                saves.IsTitleReplayActive = previousTitleReplay;
            }

            Assert.That(states.TryGoToState(GameState.VideoPlaying), Is.True);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

            // 6. Virtual scenes without full snapshot adapters.
            Func<NativeArchiveQueryScene> previousProvider = scenes.NativeArchiveQuerySceneProvider;
            try
            {
                scenes.NativeArchiveQuerySceneProvider = () => null;
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.CanSaveWithoutShortcut(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
                bool previousNativeSave = saves.NativeSystemSaveEnabled;
                try
                {
                    saves.NativeSystemSaveEnabled = true;
                    states.TryGoToState(GameState.UI);
                    Assert.That(saves.CanSave(), Is.False);
                }
                finally
                {
                    saves.NativeSystemSaveEnabled = previousNativeSave;
                    states.TryGoToState(GameState.Gameplay);
                }
            }
            finally
            {
                scenes.NativeArchiveQuerySceneProvider = previousProvider;
            }

            // 7. Gallery opened from Title has no playable world and denies saving.
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && menu.IsInInitView, "return to title for gallery check");
            Call(menu, "ShowNativeGallery");
            yield return null;
            Assert.That(scenes.GetCurrentScene(), Is.Null);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            menu.HideMenu();
        }
    }
}
