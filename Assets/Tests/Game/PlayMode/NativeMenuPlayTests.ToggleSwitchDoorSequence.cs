// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using Engine.Services;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class ToggleSwitchDoorUnexpectedErrors : IDisposable
        {
            private readonly List<string> _errors = new();

            internal ToggleSwitchDoorUnexpectedErrors() => Application.logMessageReceived += Record;

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception)
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Record;
                Assert.That(_errors, Is.Empty, "ToggleSwitch linked door interaction must not log unexpected errors.");
            }
        }

        private sealed class ToggleSwitchDoorProbe : IDisposable,
            ICommandExecutor<SceneActivateObjectCommand>,
            ICommandExecutor<DialogueRenderTextCommand>
        {
            private DoorObject _trackedDoor;
            private int _trackedDoorId = -1;

            internal int DoorHideCount
            {
                get; private set;
            }

            internal int DoorHideFrame
            {
                get; private set;
            } = -1;

            internal bool DoorWasCompletedAtHide
            {
                get; private set;
            }

            internal bool DoorHadActionAtHide
            {
                get; private set;
            }

            internal bool DoorWasNonBlockingAtHide
            {
                get; private set;
            }

            internal bool ControlEnabledAtHide
            {
                get; private set;
            }

            internal int DialogueCount
            {
                get; private set;
            }

            internal ToggleSwitchDoorProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            internal void TrackDoor(DoorObject door)
            {
                _trackedDoor = door;
                _trackedDoorId = door.ObjectInfo.Id;
                DoorHideCount = 0;
                DoorHideFrame = -1;
                DoorWasCompletedAtHide = false;
                DoorHadActionAtHide = false;
                DoorWasNonBlockingAtHide = false;
                ControlEnabledAtHide = false;
                DialogueCount = 0;
            }

            public void Execute(SceneActivateObjectCommand command)
            {
                if (command.ObjectId != _trackedDoorId || command.IsActive != 0)
                    return;

                DoorHideCount++;
                DoorHideFrame = Time.frameCount;
                if (_trackedDoor != null)
                {
                    DoorWasCompletedAtHide = _trackedDoor.NativeDoorCompleted;
                    DoorHadActionAtHide = _trackedDoor.HasNativeDoorAction;
                    DoorWasNonBlockingAtHide = _trackedDoor.RuntimeNonBlocking;
                }

                ControlEnabledAtHide = Get<PlayerActorManager>().IsPlayerActorControlEnabled();
            }

            public void Execute(DialogueRenderTextCommand command)
            {
                DialogueCount++;
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private static UnityEngine.Random.State CreateToggleSwitchPassingRandomState()
        {
            UnityEngine.Random.State previous = UnityEngine.Random.state;
            try
            {
                UnityEngine.Random.State passingState;
                int seed = 0;
                do
                {
                    UnityEngine.Random.InitState(seed++);
                    passingState = UnityEngine.Random.state;
                }
                while (UnityEngine.Random.Range(0, 1024) >= 32);

                return passingState;
            }
            finally
            {
                UnityEngine.Random.state = previous;
            }
        }

        private static void PositionPlayerInFrontOfToggleSwitch(GameScene scene, ToggleSwitchObject toggleSwitch)
        {
            IGameEntity playerEntity = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
            Assert.That(playerEntity, Is.Not.Null);

            Vector3 switchPosition = toggleSwitch.GetGameEntity().Transform.Position;
            Bounds switchBounds = toggleSwitch.GetRendererBounds();
            float approachOffset = Mathf.Max(0.6f, switchBounds.extents.z + 0.5f);
            playerEntity.Transform.Position = new Vector3(
                switchBounds.center.x,
                switchPosition.y,
                switchBounds.center.z - approachOffset);
            playerEntity.Transform.Forward = Vector3.forward;

            ActorActionController actionController = playerEntity.GetComponent<ActorActionController>();
            Assert.That(actionController, Is.Not.Null);
            Vector3 actorCenter = actionController.GetRendererBounds().center;
            float distance = Vector3.Distance(actorCenter, switchBounds.ClosestPoint(actorCenter));
            Assert.That(toggleSwitch.IsDirectlyInteractable(distance), Is.True,
                $"Player must stand within direct field interaction range of switch {toggleSwitch.ObjectInfo.Id} (distance={distance:F2}).");
            Assert.That((bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), Is.False);
        }

        private static IEnumerator TriggerToggleSwitchFieldInteractionAndCommitRoll(
            GameScene scene,
            ToggleSwitchObject toggleSwitch)
        {
            PositionPlayerInFrontOfToggleSwitch(scene, toggleSwitch);

            UnityEngine.Random.State previous = UnityEngine.Random.state;
            UnityEngine.Random.State passingState = CreateToggleSwitchPassingRandomState();
            try
            {
                UnityEngine.Random.state = passingState;
                // Real field interaction entry (PlayerInteractionRequest -> InteractWithFacingInteractable).
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene),
                    $"Field interaction on switch {toggleSwitch.ObjectInfo.Id} must start its interaction cutscene.");

                float deadline = Time.realtimeSinceStartup + 20f;
                while (toggleSwitch.ObjectInfo.Times > 0 && Time.realtimeSinceStartup < deadline)
                {
                    // Keep a legal positive element-mechanism roll while Check finishes.
                    UnityEngine.Random.state = passingState;
                    yield return null;
                }

                Assert.That(toggleSwitch.ObjectInfo.Times, Is.Zero,
                    $"Switch {toggleSwitch.ObjectInfo.Id} must commit its one-time element roll and begin its sequence.");
            }
            finally
            {
                UnityEngine.Random.state = previous;
            }
        }

        private static IEnumerator WaitGameSecondsForStaleCallbackCheck(float seconds)
        {
            float elapsed = 0f;
            float deadline = Time.realtimeSinceStartup + 20f;
            while (elapsed < seconds && Time.realtimeSinceStartup < deadline)
            {
                if (!GameTimeProvider.Instance.IsPaused)
                    elapsed += GameTimeProvider.Instance.DeltaTime;
                yield return null;
            }

            Assert.That(elapsed, Is.GreaterThanOrEqualTo(seconds),
                "World clock must advance during stale-callback observation window.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ToggleSwitchDoorSequenceM02AndM11ActualFieldInteractionsCompleteDoorBeforeOwnScriptHidesIt()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new ToggleSwitchDoorUnexpectedErrors();
            using var world = new NativeChestAllocationWorldScope();
            using var probe = new ToggleSwitchDoorProbe();

            var cases = new[]
            {
                (City: "m02", Room: "1", SwitchId: 35, Param1: 1, DoorId: 36, DoorModel: "_b.cvd", ScriptId: 1301u),
                (City: "m11", Room: "7", SwitchId: 4, Param1: 0, DoorId: 3, DoorModel: "_i.cvd", ScriptId: 1301u),
            };

            PlayerActorManager playerManager = Get<PlayerActorManager>();
            GameStateManager gameStateManager = Get<GameStateManager>();
            ScriptManager scriptManager = Get<ScriptManager>();

            try
            {
                foreach (var entry in cases)
                {
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                    GameScene scene = ObjectMovementLoad(entry.City, entry.Room);

                    var toggleSwitch = scene.GetSceneObject(entry.SwitchId) as ToggleSwitchObject;
                    var door = scene.GetSceneObject(entry.DoorId) as DoorObject;
                    Assert.That(toggleSwitch, Is.Not.Null, $"{entry.City}/{entry.Room} switch {entry.SwitchId} must be ToggleSwitchObject.");
                    Assert.That(door, Is.Not.Null, $"{entry.City}/{entry.Room} door {entry.DoorId} must be DoorObject.");
                    Assert.That(toggleSwitch.ObjectInfo.Type, Is.EqualTo(SceneObjectType.ToggleSwitch));
                    Assert.That(toggleSwitch.ObjectInfo.Parameters[1], Is.EqualTo(entry.Param1));
                    Assert.That(toggleSwitch.ObjectInfo.LinkedObjectId, Is.EqualTo(entry.DoorId));
                    Assert.That(toggleSwitch.ObjectInfo.ScriptId, Is.EqualTo(entry.ScriptId));
                    Assert.That(toggleSwitch.ObjectInfo.CanOnlyBeTriggeredOnce, Is.EqualTo(1));
                    Assert.That(door.ObjectInfo.Name, Is.EqualTo(entry.DoorModel).IgnoreCase);
                    Assert.That(door.IsActivated, Is.True);
                    Assert.That(door.NativeDoorCompleted, Is.False);
                    Assert.That(door.RuntimeNonBlocking, Is.False);
                    Assert.That(door.HasNativeDoorAction, Is.False);

                    probe.TrackDoor(door);

                    yield return TriggerToggleSwitchFieldInteractionAndCommitRoll(scene, toggleSwitch);

                    // Linked door must begin and advance while still visible, before own script 1301 runs.
                    yield return Wait(() => door.HasNativeDoorAction && door.NativeAnimationTime > 0f,
                        $"{entry.City}/{entry.Room} door {entry.DoorId} must start and advance its CVD model while visible.");
                    Assert.That(door.IsActivated, Is.True,
                        $"{entry.City}/{entry.Room} door {entry.DoorId} must remain visible during native animation.");
                    Assert.That(probe.DoorHideCount, Is.Zero,
                        $"{entry.City}/{entry.Room} script {entry.ScriptId} must not hide door {entry.DoorId} before completion.");
                    Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.False,
                        $"{entry.City}/{entry.Room} native door action must hold player control while opening.");

                    // Linked door must finish its native animation and release control BEFORE own script 1301 hides it.
                    yield return Wait(() => door.NativeDoorCompleted,
                        $"{entry.City}/{entry.Room} door {entry.DoorId} must complete its native animation.");
                    Assert.That(door.IsActivated, Is.True,
                        $"{entry.City}/{entry.Room} door {entry.DoorId} must still be visible when its native animation completes.");
                    Assert.That(door.HasNativeDoorAction, Is.False);
                    Assert.That(door.RuntimeNonBlocking, Is.True);
                    Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.True,
                        $"{entry.City}/{entry.Room} door {entry.DoorId} completion must unlock player control.");

                    // Own script 1301 must then run to hide the already-completed door and return to Gameplay.
                    yield return Wait(() => probe.DoorHideCount == 1 &&
                        !door.IsActivated &&
                        gameStateManager.GetCurrentState() == GameState.Gameplay &&
                        scriptManager.GetNumberOfRunningScripts() == 0,
                        $"{entry.City}/{entry.Room} own script {entry.ScriptId} must hide completed door {entry.DoorId} and return to Gameplay.");

                    Assert.That(probe.DoorWasCompletedAtHide, Is.True,
                        $"{entry.City}/{entry.Room} door {entry.DoorId} must already be completed when script {entry.ScriptId} hides it.");
                    Assert.That(probe.DoorHadActionAtHide, Is.False,
                        $"{entry.City}/{entry.Room} door {entry.DoorId} must have no pending native action when script {entry.ScriptId} hides it.");
                    Assert.That(probe.DoorWasNonBlockingAtHide, Is.True);
                    Assert.That(probe.ControlEnabledAtHide, Is.True,
                        $"{entry.City}/{entry.Room} player control must already be unlocked before script {entry.ScriptId} hides door {entry.DoorId}.");
                    Assert.That(door.ObjectInfo.InitActive, Is.Zero);
                    Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.True);
                    Assert.That(playerManager.IsPlayerInputEnabled(), Is.True);
                    Assert.That(gameStateManager.GetCurrentState(), Is.EqualTo(GameState.Gameplay));

                    SceneObjectStateOverride savedSwitch = ObjectMovementSaved(scene, entry.SwitchId);
                    Assert.That(savedSwitch.SwitchState, Is.EqualTo(1));
                    Assert.That(savedSwitch.TimesCount, Is.Zero);
                    Assert.That(savedSwitch.InteractionAnimationCompleted, Is.True);

                    SceneObjectStateOverride savedDoor = ObjectMovementSaved(scene, entry.DoorId);
                    Assert.That(savedDoor.IsActivated, Is.False);
                    Assert.That(savedDoor.InteractionAnimationCompleted, Is.True);
                    Assert.That(savedDoor.DoorNonBlocking, Is.True);

                    // Re-entering the scene must preserve persisted switch/door flags without relocking control.
                    GameScene reentered = ObjectMovementLoad(entry.City, entry.Room);
                    var reenteredSwitch = (ToggleSwitchObject)reentered.GetSceneObject(entry.SwitchId);
                    var reenteredDoor = (DoorObject)reentered.GetSceneObject(entry.DoorId);
                    Assert.That(reenteredSwitch.ObjectInfo.SwitchState, Is.EqualTo(1));
                    Assert.That(reenteredSwitch.ObjectInfo.Times, Is.Zero);
                    Assert.That(reenteredSwitch.IsDirectlyInteractable(0f), Is.False);
                    Assert.That(reenteredDoor.IsActivated, Is.False);
                    Assert.That(reenteredDoor.NativeDoorCompleted, Is.True);
                    Assert.That(reenteredDoor.RuntimeNonBlocking, Is.True);
                    Assert.That(reenteredDoor.HasNativeDoorAction, Is.False);
                    Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.True);
                }
            }
            finally
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ToggleSwitchDoorSequenceSceneChangeCancelsWithoutFiringStaleOwnScript()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new ToggleSwitchDoorUnexpectedErrors();
            using var world = new NativeChestAllocationWorldScope();
            using var probe = new ToggleSwitchDoorProbe();

            PlayerActorManager playerManager = Get<PlayerActorManager>();
            GameStateManager gameStateManager = Get<GameStateManager>();
            ScriptManager scriptManager = Get<ScriptManager>();
            SceneStateManager sceneStateManager = Get<SceneStateManager>();

            try
            {
                // Leg 1: Interrupt m02/1 switch 35 -> door 36 while door 36 is actively animating,
                // switching into m19/2 (where script 1301 is a DialogueRenderTextCommand).
                Pal3.Instance.Execute(new ResetGameStateCommand());
                GameScene m02Scene = ObjectMovementLoad("m02", "1");
                var m02Switch = (ToggleSwitchObject)m02Scene.GetSceneObject(35);
                var m02Door = (DoorObject)m02Scene.GetSceneObject(36);
                probe.TrackDoor(m02Door);

                yield return TriggerToggleSwitchFieldInteractionAndCommitRoll(m02Scene, m02Switch);
                yield return Wait(() => m02Door.HasNativeDoorAction && m02Door.NativeAnimationTime > 0f,
                    "m02/1 door 36 begins opening before scene change cancellation.");
                Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.False);

                ObjectMovementLoad("m19", "2");
                Assert.That(m02Door.HasNativeDoorAction, Is.False);
                Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.True);

                yield return WaitGameSecondsForStaleCallbackCheck(1.5f);

                Assert.That(probe.DialogueCount, Is.Zero,
                    "Stale m02/1 switch coroutine must not execute m19's script 1301 after scene change.");
                Assert.That(probe.DoorHideCount, Is.Zero,
                    "Stale m02/1 switch coroutine must not execute SceneActivateObject(36, 0) after scene change.");
                Assert.That(scriptManager.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.True);
                Assert.That(gameStateManager.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(
                    !sceneStateManager.TryGetSceneObjectStateOverride("m02", "1", 36, out SceneObjectStateOverride m02SavedDoor) ||
                    m02SavedDoor.IsActivated != false,
                    Is.True,
                    "Canceled m02/1 switch must not persist door 36 as hidden.");

                // Leg 2: Interrupt m11/7 switch 4 -> door 3 during the post-door camera hold
                // right before ResetCamera() and own script 1301, switching into m11/4
                // (same city where script 1301 is SceneActivateObject(3, 0) and object 3 is active).
                Pal3.Instance.Execute(new ResetGameStateCommand());
                GameScene m11Scene = ObjectMovementLoad("m11", "7");
                var m11Switch = (ToggleSwitchObject)m11Scene.GetSceneObject(4);
                var m11Door = (DoorObject)m11Scene.GetSceneObject(3);
                probe.TrackDoor(m11Door);

                yield return TriggerToggleSwitchFieldInteractionAndCommitRoll(m11Scene, m11Switch);
                yield return Wait(() => m11Door.NativeDoorCompleted && m11Door.IsActivated && probe.DoorHideCount == 0,
                    "m11/7 door 3 completes and enters post-door hold before own script 1301.");

                GameScene m11Room4 = ObjectMovementLoad("m11", "4");
                SceneObject m11Room4Object3 = m11Room4.GetSceneObject(3);
                Assert.That(m11Room4Object3, Is.Not.Null);
                Assert.That(m11Room4Object3.IsActivated, Is.True);
                Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.True);

                yield return WaitGameSecondsForStaleCallbackCheck(1.5f);

                Assert.That(probe.DialogueCount, Is.Zero);
                Assert.That(probe.DoorHideCount, Is.Zero,
                    "Stale m11/7 switch coroutine must not execute SceneActivateObject(3, 0) after scene change during post-door hold.");
                Assert.That(m11Room4Object3.IsActivated, Is.True,
                    "Stale m11/7 script 1301 must not hide m11/4's unrelated object 3.");
                Assert.That(scriptManager.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(playerManager.IsPlayerActorControlEnabled(), Is.True);
                Assert.That(gameStateManager.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(
                    !sceneStateManager.TryGetSceneObjectStateOverride("m11", "7", 3, out SceneObjectStateOverride m11SavedDoor) ||
                    m11SavedDoor.IsActivated != false,
                    Is.True,
                    "Canceled m11/7 switch must not persist door 3 as hidden.");
            }
            finally
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
            }

            AssertQaAudioMuted();
        }
    }
}
#endif
