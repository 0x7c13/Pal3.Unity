// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using UI;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using State;
    using UnityEngine.TestTools;
#if PAL3A
    using System;
    using System.Collections.Generic;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Scene.SceneObjects;
#endif

    public sealed partial class ScenePlayTests : PlayTestBase
    {
#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRareChestSubState4SceneReentryAndSlotRestoreCompleteOpenPoseAndAwardOnce()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new RareChestUnexpectedErrors();
            using var slots = new SceneStorageSlotScope(allowMazeSaving: true);

            // Leg 1: Leave the room during SubState4 (including the queued-reward window) and re-enter.
            using (var world = new RareChestWorldScope())
            {
                RareChestObject chest = RareChestActualFixture(1, out _);
                InventoryManager items = Get<InventoryManager>();
                PlayerProgressManager progress = Get<PlayerProgressManager>();
                Dictionary<int, int> before = chest.ObjectInfo.Parameters.ToDictionary(id => id, items.GetQuantity);
                int oldExp = progress.GetExperience(1);
                int oldLevel = progress.GetLevel(1);

                NativeBattleRandom.Restore(0, 31);
                RareChestRunFormalCoordinator(chest);
                yield return Native17WaitForRendered(() => chest.NativeChestRecord.SubState == 4,
                    "Rare chest reaches opening SubState4 before its CVD animation finishes.");
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);

                GameScene otherRoom = ObjectMovementLoad("m11", "4");

                foreach (KeyValuePair<int, int> item in before)
                    Assert.That(items.GetQuantity(item.Key), Is.EqualTo(item.Value + 1),
                        "Leaving during SubState4 must not lose queued chest items.");
                Assert.That(progress.GetExperience(1), Is.EqualTo(oldExp + oldLevel * 50),
                    "Leaving during SubState4 must not lose queued chest experience.");
                Assert.That(otherRoom.TryGetScriptChestState("5", 15, out byte archivedInOtherRoom), Is.True);
                Assert.That(archivedInOtherRoom, Is.EqualTo(1),
                    "Leaving during SubState4 must publish completed SubState1 to the native archive.");

                GameScene reenteredScene = ObjectMovementLoad("m11", "5");
                var reentered = (RareChestObject)reenteredScene.GetSceneObject(15);
                Assert.That(reentered.IsActivated, Is.True);
                Assert.That(reentered.NativeChestRecord.SubState, Is.EqualTo(1));
                Assert.That(reentered.NativeChestRecord.SubBoxState, Is.EqualTo(1));
                Assert.That(reentered.IsDirectlyInteractable(0f), Is.False);
                Assert.That(reenteredScene.TryGetScriptChestState("5", 15, out byte queriedState), Is.True);
                Assert.That(queriedState, Is.EqualTo(1));

                float duration = reentered.GetCvdModelRenderer().GetDefaultAnimationDuration();
                Assert.That(reentered.GetCvdModelRenderer().GetCurrentAnimationTime(),
                    Is.EqualTo(duration * .99f).Within(.005f),
                    "Re-entering a chest saved in SubState4 must display the open pose rather than staying closed.");

                for (int frame = 0; frame < 5; frame++)
                    yield return null;
                foreach (KeyValuePair<int, int> item in before)
                    Assert.That(items.GetQuantity(item.Key), Is.EqualTo(item.Value + 1));
                Assert.That(progress.GetExperience(1), Is.EqualTo(oldExp + oldLevel * 50));
            }

            // Leg 2: Save to a slot while in SubState4 (via saving-point menu) and restore the slot.
            using (var world = new RareChestWorldScope())
            {
                RareChestObject chest = RareChestActualFixture(1, out _);
                InventoryManager items = Get<InventoryManager>();
                PlayerProgressManager progress = Get<PlayerProgressManager>();
                Dictionary<int, int> before = chest.ObjectInfo.Parameters.ToDictionary(id => id, items.GetQuantity);
                int oldExp = progress.GetExperience(1);
                int oldLevel = progress.GetLevel(1);

                NativeBattleRandom.Restore(0, 31);
                RareChestRunFormalCoordinator(chest);
                yield return Native17WaitForRendered(() => chest.NativeChestRecord.SubState == 4,
                    "Rare chest reaches opening SubState4 before manual save.");

                MainMenu menu = Get<MainMenu>();
                Assert.That(menu.TryOpenSavingPointMenu(), Is.True,
                    "Player control is unlocked in SubState4 so saving-point save is reachable.");
                Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
                Assert.That(chest.NativeChestRecord.SubState, Is.EqualTo(1));
                foreach (KeyValuePair<int, int> item in before)
                    Assert.That(items.GetQuantity(item.Key), Is.EqualTo(item.Value + 1),
                        "Saving during SubState4 must flush queued chest items before snapshot capture.");
                Assert.That(progress.GetExperience(1), Is.EqualTo(oldExp + oldLevel * 50),
                    "Saving during SubState4 must flush queued chest experience before snapshot capture.");
                menu.CloseServiceMenu();

                yield return ObjectMovementRestore99();
                GameScene restoredScene = Get<SceneManager>().GetCurrentScene();
                var restored = (RareChestObject)restoredScene.GetSceneObject(15);
                Assert.That(restored.IsActivated, Is.True);
                Assert.That(restored.NativeChestRecord.SubState, Is.EqualTo(1));
                Assert.That(restored.NativeChestRecord.SubBoxState, Is.EqualTo(1));
                Assert.That(restored.IsDirectlyInteractable(0f), Is.False);
                Assert.That(restoredScene.TryGetScriptChestState("5", 15, out byte restoredQueriedState), Is.True);
                Assert.That(restoredQueriedState, Is.EqualTo(1),
                    "Restoring a slot saved in SubState4 must preserve completed SubState1 in the native archive.");

                float duration = restored.GetCvdModelRenderer().GetDefaultAnimationDuration();
                Assert.That(restored.GetCvdModelRenderer().GetCurrentAnimationTime(),
                    Is.EqualTo(duration * .99f).Within(.005f),
                    "Restoring a slot saved in SubState4 must hold the open pose instead of stalling at frame 0.");

                for (int frame = 0; frame < 5; frame++)
                    yield return null;
                foreach (KeyValuePair<int, int> item in before)
                    Assert.That(items.GetQuantity(item.Key), Is.EqualTo(item.Value + 1));
                Assert.That(progress.GetExperience(1), Is.EqualTo(oldExp + oldLevel * 50));
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChest41LegacySlotCommitsSwitchOnlyAfterSuccessfulOpening()
        {
            yield return BootAndEnter();
            using var economy = new RareChestWorldScope();
            using var world = new NativeChestAllocationWorldScope();
            var states = Get<SceneStateManager>();
            GameScene scene = ObjectMovementLoad("m04", "1");
            states.GetSceneObjectStateOverrides()[("m04", "1", 68)] = new SceneObjectStateOverride { ChestState = 0 };
            scene.RestoreObjectState(68, restoreCheckpointObjects: true);
            var chest = (ChestObject)scene.GetSceneObject(68);
            Assert.That(chest.UsesLegacyChestCheckpoint, Is.True);
            var context = new InteractionContext
            {
                CurrentScene = scene,
                InitObjectId = 68,
                StartedByPlayer = true,
                PlayerActorGameEntity = scene.GetActorGameEntity(0),
            };
            var opening = chest.InteractAsync(context);
            Assert.That(opening.MoveNext(), Is.True);
            var animation = (IEnumerator)opening.Current;
            Assert.That(animation.MoveNext(), Is.True);
            Assert.That(chest.InteractAsync(context).MoveNext(), Is.False, "Ignore a second opening during playback.");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(68, 0));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(68, 1));
            Assert.That(animation.MoveNext(), Is.False);
            Assert.That(opening.MoveNext(), Is.False);
            Assert.That(chest.ObjectInfo.SwitchState, Is.Zero);
            Assert.That(chest.ObjectInfo.Times, Is.EqualTo(1));

            yield return chest.InteractAsync(context);
            Assert.That(states.TryGetSceneObjectStateOverride("m04", "1", 68, out var opened), Is.True);
            Assert.That(opened.SwitchState, Is.EqualTo(1));
            Assert.That(opened.TimesCount, Is.Zero);
            Assert.That(opened.ChestState, Is.EqualTo(2));
            Assert.That(opened.NativeChestRecord, Is.Null);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChest41InterruptedByHideCancelOrSceneLeaveCleansUpAndAwardsExactlyOnce()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new RareChestUnexpectedErrors();
            using var economy = new RareChestWorldScope();
            using var world = new NativeChestAllocationWorldScope();

            GameScene scene = ObjectMovementLoad("m04", "1");
            var chest = (ChestObject)scene.GetSceneObject(68);
            Assert.That((int)chest.ObjectInfo.Type, Is.EqualTo(41));
            Assert.That(chest.UsesNativeChest && chest.IsActivated, Is.True);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);

            PlayerActorManager playerManager = Get<PlayerActorManager>();
            PlayerGamePlayManager gameplay = Get<PlayerGamePlayManager>();
            InventoryManager inventory = Get<InventoryManager>();
            int beforeMoney = inventory.GetTotalMoney();
            Dictionary<int, int> beforeItems = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);

            void StartChest41(ChestObject target)
            {
                var routine = (IEnumerator)Call(gameplay, "InteractWithSceneObjectAsync", target, true);
                Call(gameplay, "StartInteraction", routine);
            }

            void AssertNoRewardsYet()
            {
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(beforeMoney));
                Assert.That(inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value),
                    Is.EquivalentTo(beforeItems));
            }

            Assert.That(chest.ObjectInfo.SwitchState, Is.Zero);
            // Path A: Hide mid-animation via SceneActivateObjectCommand(68, 0).
            StartChest41(chest);
            Assert.That(chest.NativeChestRecord.InteractionState, Is.EqualTo(1));
            Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.False);

            Pal3.Instance.Execute(new SceneActivateObjectCommand(68, 0));
            yield return Wait(() => playerManager.IsPlayerActorControlEnabled(),
                "Hiding a type 41 chest during opening must release player control.");
            Assert.That(chest.IsActivated, Is.False);
            Assert.That(chest.ObjectInfo.InitActive, Is.Zero, "Script hide activation state must be preserved.");
            Assert.That(chest.NativeChestRecord.InteractionState, Is.Zero);
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
            AssertNoRewardsYet();

            Pal3.Instance.Execute(new SceneActivateObjectCommand(68, 1));
            Assert.That(chest.IsActivated, Is.True);
            Assert.That(chest.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.EqualTo(0f).Within(.001f));

            // Path B: Interrupt coroutine mid-animation via generation invalidation.
            StartChest41(chest);
            Assert.That(chest.NativeChestRecord.InteractionState, Is.EqualTo(1));
            Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.False);

            gameplay.InvalidateWorldInteractionWritersForNativeFrame();
            yield return Wait(() => playerManager.IsPlayerActorControlEnabled(),
                "Canceling type 41 interaction must release control and reset InteractionState.");
            Assert.That(chest.IsActivated, Is.True);
            Assert.That(chest.NativeChestRecord.InteractionState, Is.Zero);
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m04", "1", 68, out SceneObjectStateOverride savedAfterCancel),
                Is.True);
            Assert.That(savedAfterCancel.NativeChestRecord.InteractionState, Is.Zero);
            Assert.That(savedAfterCancel.NativeChestRecord.Info.SwitchState, Is.Zero);
            AssertNoRewardsYet();

            // Path C: Leave scene mid-animation, re-enter, then open to completion once.
            StartChest41(chest);
            Assert.That(chest.NativeChestRecord.InteractionState, Is.EqualTo(1));
            Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.False);

            ObjectMovementLoad("m11", "5");
            yield return null;
            Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.True,
                "Leaving the scene mid-open must release control.");
            AssertNoRewardsYet();

            GameScene reenteredScene = ObjectMovementLoad("m04", "1");
            var reenteredChest = (ChestObject)reenteredScene.GetSceneObject(68);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            Assert.That(reenteredChest.IsActivated, Is.True);
            Assert.That(reenteredChest.NativeChestRecord.InteractionState, Is.Zero);
            Assert.That(reenteredChest.NativeChestRecord.SubState, Is.Zero);

            StartChest41(reenteredChest);
            yield return Wait(() => reenteredChest.NativeChestRecord.SubState == 2 && !reenteredChest.IsActivated,
                "Re-opening the previously interrupted chest completes normally.");
            Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.True);
            Assert.That(reenteredChest.NativeChestRecord.InteractionState, Is.Zero);

            Assert.That(reenteredChest.ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m04", "1", 68, out var opened), Is.True);
            Assert.That(opened.SwitchState, Is.EqualTo(1));
            Assert.That(opened.NativeChestRecord.Info.SwitchState, Is.EqualTo(1));

            foreach (IGrouping<int, float> item in Enumerable.Range(0, 4)
                .Select(reenteredChest.ObjectInfo.GetParameterValue)
                .Where(value => value > 0f)
                .GroupBy(value => (int)value))
            {
                int previousCount = beforeItems.TryGetValue(item.Key, out int count) ? count : 0;
                Assert.That(inventory.GetQuantity(item.Key), Is.EqualTo(previousCount + item.Count()));
            }

            Assert.That(inventory.GetTotalMoney(),
                Is.EqualTo(beforeMoney + Math.Max(0, (int)reenteredChest.ObjectInfo.GetParameterValue(5))));
            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachInterruptedByNonStoppingCutsceneRestoresIdleWithoutOverwritingSuccessorAction()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            foreach (Actor.GameActor combatNpc in scene.GetAllActors().Values
                .Where(value => value.Info.Type == ActorType.CombatNpc))
                Pal3.Instance.Execute(new ActorActivateCommand(combatNpc.Id, 0));
            var (point, player) = PositionForSavingPoint(scene, 7f, 10f);
            PlayerGamePlayManager gameplay = Get<PlayerGamePlayManager>();
            GameStateManager stateManager = Get<GameStateManager>();
            ActorMovementController movement = player.GetComponent<ActorMovementController>();
            ActorActionController actionController = player.GetComponent<ActorActionController>();
            Actor.GameActor actor = scene.GetActor(0);

            try
            {
                // Case 1: Non-stopping transition to Cutscene cancels approach and restores idle immediately.
                StartSavingPointFixture(scene, point, player);
                yield return null;
                Assert.That(gameplay.IsApproachingSavingPoint, Is.True);
                Assert.That(actionController.GetCurrentAction(),
                    Is.EqualTo(actor.GetMovementAction(MovementMode.Walk)).IgnoreCase);

                Assert.That(stateManager.TryGoToState(GameState.Cutscene), Is.True);
                Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
                Assert.That(actionController.GetCurrentAction(), Is.EqualTo(actor.GetIdleAction()).IgnoreCase,
                    "Canceling an active saving-point approach on state change must restore the idle action.");

                yield return null;
                yield return null;
                Assert.That(actionController.GetCurrentAction(), Is.EqualTo(actor.GetIdleAction()).IgnoreCase);
                Assert.That(Get<MainMenu>().IsOpen, Is.False);

                Assert.That(stateManager.TryGoToState(GameState.Gameplay), Is.True);

                // Case 2: When a successor cancels movement and starts a scripted action before state change,
                // stale saving-point cancellation and coroutine cleanup must not overwrite that action.
                StartSavingPointFixture(scene, point, player);
                yield return null;
                Assert.That(gameplay.IsApproachingSavingPoint, Is.True);

                movement.CancelMovement();
                string checkAction = ActorConstants.ActionToNameMap[ActorActionType.Check];
                actionController.PerformAction(ActorActionType.Check, overwrite: true, loopCount: -1);
                Assert.That(actionController.GetCurrentAction(), Is.EqualTo(checkAction).IgnoreCase);

                Assert.That(stateManager.TryGoToState(GameState.Cutscene), Is.True);
                Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
                Assert.That(actionController.GetCurrentAction(), Is.EqualTo(checkAction).IgnoreCase,
                    "Stale saving-point cancellation must not overwrite a successor scripted action.");

                yield return null;
                yield return null;
                Assert.That(actionController.GetCurrentAction(), Is.EqualTo(checkAction).IgnoreCase);
            }
            finally
            {
                stateManager.TryGoToState(GameState.Gameplay);
                movement.CancelMovement();
                if (actor.IsActive)
                    actionController.PerformAction(actor.GetIdleAction());
            }

            AssertQaAudioMuted();
        }
    }
}
