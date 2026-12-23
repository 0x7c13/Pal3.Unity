// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Camera;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Core.Primitives;
    using Data;
    using Dev;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    using BattleModel = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator CameraLockedReturnRestoresNearbyFocus()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m17", "2");
            var camera = Get<CameraManager>();
            const float step = 1f / 60f;
            var player = scene.GetActorGameEntity(0).Transform.Position;
            camera.Execute(new CameraLockLegacyPositionCommand(1f, 2f, 3f));
            camera.SynchronizeAfterGameplayResume();
            Vector3 Focus() => camera.CaptureCheckpointFocus().ToUnityPosition();
            var start = Focus();
            var point = (player + Vector3.right * 5f).ToGameBoxPosition();
            camera.Execute(new CameraMoveToLookAtPointCommand(point.X, point.Y, point.Z, 0));
            for (int i = 0; i < 90; i++)
                camera.LateUpdate(step);
            camera.Execute(new CameraMoveToDefaultLookAtPointCommand(1));
            camera.LateUpdate(step);
            var saved = camera.CaptureCheckpointFocus();
            float gap = Vector3.Distance(Focus(), start);
            Assert.That(gap, Is.InRange(3f, 6f));
            camera.LateUpdate(step);
            var expected = Focus();
            camera.ReturnToPlayer();
            camera.RestoreCheckpointFocus(saved);
            camera.LateUpdate(step);
            Assert.That(Vector3.Distance(Focus(), saved.ToUnityPosition()), Is.LessThan(.01f));
            camera.LateUpdate(step);
            Assert.That(Vector3.Distance(Focus(), expected), Is.LessThan(.01f));
            camera.Execute(new CameraUnlockLegacyPositionCommand());
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ConstrainedIndoorCameraPreservesFocusAcrossRepeatedRestores()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q01", "n01");
            Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.InDoor));
            var camera = Get<CameraManager>();
            Vector3 player = scene.GetActorGameEntity(0).Transform.Position;
            Vector3 target = player + new Vector3(1f, 1.6f, -.5f);
            GameBoxVector3 focus = target.ToGameBoxPosition();
            try
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    camera.RestoreCheckpointView(player, new Vector3(35f, 60f, 0f), 1, 20f, 30f);
                    camera.Execute(new CameraSetHorizontalDirectionCommand(0f, 0f, 100f, 0f));
                    camera.RestoreCheckpointFocus(focus);
                    focus = camera.CaptureCheckpointFocus();
                    Assert.That(Vector3.Distance(focus.ToUnityPosition(), target), Is.LessThan(.001f));
                    var view = camera.GetCameraTransform();
                    Assert.That(Vector3.Angle(target - view.Position, view.Forward), Is.LessThan(.05f));
                }
            }
            finally
            {
                camera.Execute(new CameraResetHorizontalDirectionCommand());
            }
            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator CameraRestoresSavedFocusBeforeFollowingAndClearsItOnLegacyLoad()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var camera = Get<CameraManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            bool Valid(GameSaveSnapshot state) => (bool)Call(saves, "ValidateSnapshot", state);
            snapshot.Camera.GameBoxLookAt = new GameBoxVector3(0f, float.NaN, 0f);
            Assert.That(Valid(snapshot), Is.False);

            var leader = snapshot.Actors[snapshot.Player];
            Vector3 centered = new Vector3(leader.X.Value, leader.Y.Value, leader.Z.Value) +
                Vector3.up * (float)Field(camera, "_lookAtPointYOffset");
            Vector3 savedFocus = centered + new Vector3(1.7f, .2f, -.4f);
            snapshot.Camera.GameBoxLookAt = savedFocus.ToGameBoxPosition();
            Assert.That(slots.Write(99, snapshot, Valid), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                Get<MainMenu>().HideMenu, out bool changed), Is.True);
            yield return Wait(() => !saves.IsRestoring, "restore saved camera focus");
            var recaptured = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Vector3 restored = recaptured.Camera.GameBoxLookAt.Value.ToUnityPosition();
            Assert.That(Vector3.Distance(restored, savedFocus), Is.LessThan(.001f));
            yield return Wait(() => Vector3.Distance(camera.CaptureCheckpointFocus().ToUnityPosition(), centered) < .05f,
                "restored camera resumes following the leader");

            snapshot.Camera.GameBoxLookAt = null;
            Assert.That(slots.Write(99, snapshot, Valid), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                Get<MainMenu>().HideMenu, out changed), Is.True);
            yield return Wait(() => !saves.IsRestoring, "legacy camera without focus");
            Assert.That(Vector3.Distance(camera.CaptureCheckpointFocus().ToUnityPosition(), centered), Is.LessThan(.001f));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator CameraResumesAnUnfinishedReturnAfterLoading()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var camera = Get<CameraManager>();
            camera.SynchronizeAfterGameplayResume();
            Vector3 Focus() => camera.CaptureCheckpointFocus().ToUnityPosition();
            Vector3 start = Focus();
            Vector3 target = start + Vector3.right * 60f;
#if PAL3
            using var focus = camera.BeginMechanismFocus(target);
#elif PAL3A
            var point = target.ToGameBoxPosition();
            camera.Execute(new CameraMoveToLookAtPointCommand(point.X, point.Y, point.Z, 0));
#endif
            for (int i = 0; i < 90; i++)
                camera.LateUpdate(1f / 60f);
#if PAL3
            focus.Complete();
#elif PAL3A
            camera.Execute(new CameraMoveToDefaultLookAtPointCommand(1));
#endif
            camera.LateUpdate(1f / 60f);
            Vector3 saved = Focus();
            Assert.That(Vector3.Distance(saved, start), Is.GreaterThan(40f));
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(slots.Write(99, snapshot, state => (bool)Call(saves, "ValidateSnapshot", state)), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                Get<MainMenu>().HideMenu, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "return pan restored");
            Assert.That(Vector3.Distance(Focus(), saved), Is.LessThan(.01f));
            bool intermediate = false;
            yield return Wait(() =>
            {
                float distance = Vector3.Distance(Focus(), start);
                intermediate |= distance > 5f && Vector3.Distance(Focus(), saved) > 5f;
                return distance < .1f;
            }, "return pan resumed");
            Assert.That(intermediate, Is.True, "Loading must not snap a distant focus to the leader.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator CameraPreservesOrdinarySmoothingCentersAfterMenuInteractionControlSwitchAndProtectsOwnedModes()
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var cameraManager = Get<CameraManager>();
            var playerActorManager = Get<PlayerActorManager>();
            var teamManager = Get<TeamManager>();
            var menu = Get<MainMenu>();
            float previousCaptureDelta = Time.captureDeltaTime;
            Func<bool> previousPause = GameTimeProvider.Instance.PauseRequested;
            float previousFov = cameraManager.GetFieldOfView();
            Vector3 previousOffset = (Vector3)Field(cameraManager, "_cameraOffset");
            Quaternion previousRotation = cameraManager.GetCameraTransform().Rotation;

#if PAL3
            const PlayerActorId primaryActor = PlayerActorId.JingTian;
            const PlayerActorId secondaryActor = PlayerActorId.XueJian;
#elif PAL3A
            const PlayerActorId primaryActor = PlayerActorId.NanGongHuang;
            const PlayerActorId secondaryActor = PlayerActorId.WenHui;
#endif

            try
            {
                Time.captureDeltaTime = 1f / 60f;
                PrepareRuntimeBattleField(states);
                ClearTeamMembers(teamManager);
                teamManager.AddActor(primaryActor);
                teamManager.AddActor(secondaryActor);
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)primaryActor));
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                GameScene scene = Get<SceneManager>().GetCurrentScene();
                IsolateCameraResumeFieldSampling(scene);
                IGameEntity player = scene.GetActorGameEntity((int)primaryActor);
                (Vector3 origin, Vector3 walkStep) = FindClearInteriorWalkPath(scene, 0, player.Transform.Position, 14, 0.18f);
                player.Transform.Position = origin;
                cameraManager.SynchronizeAfterGameplayResume();

                yield return null;

                // 1. Ordinary walking and stopping preserve SmoothDamp smoothing.
                Vector3 followOffset = (Vector3)Field(cameraManager, "_cameraOffset");
                yield return BuildCameraFollowLag(cameraManager, player, origin, walkStep, 14);

                Vector3 stoppedPosition = player.Transform.Position;
                Vector3 targetAfterWalk = stoppedPosition + followOffset;
                float lagAfterWalk = Vector3.Distance(cameraManager.GetCameraTransform().Position, targetAfterWalk);
                Vector3 velocityAfterWalk = (Vector3)Field(cameraManager, "_cameraMoveVelocity");
                Assert.That(lagAfterWalk, Is.GreaterThan(0.15f).And.LessThan(6.5f),
                    "Ordinary continuous movement must retain SmoothDamp follow lag.");
                Assert.That(velocityAfterWalk.magnitude, Is.GreaterThan(0.5f),
                    "Ordinary continuous movement must build non-zero damping velocity.");

                // Stop walking without any interruption: camera must keep decelerating smoothly.
                yield return null;
                float lagOneFrameAfterStop = Vector3.Distance(cameraManager.GetCameraTransform().Position, targetAfterWalk);
                Vector3 velocityOneFrameAfterStop = (Vector3)Field(cameraManager, "_cameraMoveVelocity");
                Assert.That(lagOneFrameAfterStop, Is.GreaterThan(0.01f).And.LessThan(lagAfterWalk),
                    "Ordinary stopping must continue smooth damping rather than snapping.");
                Assert.That(velocityOneFrameAfterStop.magnitude, Is.GreaterThan(0.05f),
                    "Ordinary stopping must retain non-zero damping velocity while settling.");

                // 2. Mid-movement Menu open/close snaps directly onto live actor and preserves view yaw/distance/FOV.
                Call(cameraManager, "RotateToOrbitPoint", 28f);
                Pal3.Instance.Execute(new CameraSetFieldOfViewCommand(31.5f));
                Vector3 customOffset = (Vector3)Field(cameraManager, "_cameraOffset");
                Quaternion customRotation = cameraManager.GetCameraTransform().Rotation;
                float customFov = cameraManager.GetFieldOfView();

                yield return BuildCameraFollowLag(cameraManager, player, origin, walkStep, 14);
                Vector3 menuStopPos = player.Transform.Position;
                Vector3 expectedMenuCamPos = menuStopPos + customOffset;
                Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, expectedMenuCamPos), Is.GreaterThan(0.15f));
                Assert.That(((Vector3)Field(cameraManager, "_cameraMoveVelocity")).magnitude, Is.GreaterThan(0.5f));

                menu.ShowMenu();
                yield return null;
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(GameTimeProvider.Instance.IsPaused, Is.True);
                Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, expectedMenuCamPos), Is.GreaterThan(0.15f),
                    "Paused menu must not advance camera damping.");

                menu.HideMenu();
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                AssertCenteredWithZeroVelocity(cameraManager, menuStopPos, customOffset, customRotation, customFov,
                    "immediately upon closing menu");

                yield return null;
                AssertCenteredWithZeroVelocity(cameraManager, menuStopPos, customOffset, customRotation, customFov,
                    "on first visible resumed frame after menu");

                yield return null;
                AssertCenteredWithZeroVelocity(cameraManager, menuStopPos, customOffset, customRotation, customFov,
                    "on subsequent resumed frame with stopped actor");

                UnityEngine.Color32[] afterMenuPixels = ScreenEffectsPlayTests.CaptureCamera(UnityEngine.Camera.main, "F09-camera-resume-menu");
                Assert.That(afterMenuPixels.Distinct().Count(), Is.GreaterThan(16),
                    "Resumed menu camera capture must render the live scene.");

                // Walking again after menu resume must re-engage ordinary smoothing.
                yield return BuildCameraFollowLag(cameraManager, player, menuStopPos, -walkStep, 10);
                Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, player.Transform.Position + customOffset),
                    Is.GreaterThan(0.1f), "Ordinary walking smoothing must remain active after menu resume.");

                // 3. Interaction / Cutscene interruption with cleared LastKnownPosition aligns to live actor.
                Vector3 interactionActorPos = origin + new Vector3(1.2f, 0f, -0.7f);
                Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                Assert.That(playerActorManager.LastKnownPosition, Is.Null);
                player.Transform.Position = interactionActorPos;
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));

                AssertCenteredWithZeroVelocity(cameraManager, interactionActorPos, customOffset, customRotation, customFov,
                    "immediately after Cutscene/interaction resume with null LastKnownPosition");

                yield return null;
                AssertCenteredWithZeroVelocity(cameraManager, interactionActorPos, customOffset, customRotation, customFov,
                    "on first visible frame after Cutscene/interaction resume");

                // 4. Control switch during suspension aligns to the newly controlled live actor.
                yield return BuildCameraFollowLag(cameraManager, player, origin, new Vector3(0.18f, 0f, 0f), 12);
                menu.ShowMenu();
                yield return null;

                IGameEntity secondEntity = scene.GetActorGameEntity((int)secondaryActor);
                Vector3 secondPosition = origin + new Vector3(-1.5f, 0f, 1.1f);
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)secondaryActor));
                secondEntity.Transform.Position = secondPosition;
                playerActorManager.LastKnownPosition = origin + new Vector3(4f, 0f, 4f);

                menu.HideMenu();
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                AssertCenteredWithZeroVelocity(cameraManager, secondPosition, customOffset, customRotation, customFov,
                    "immediately after control switch during menu suspension");
                yield return null;
                AssertCenteredWithZeroVelocity(cameraManager, secondPosition, customOffset, customRotation, customFov,
                    "on first frame after control switch with stale LastKnownPosition");

                // Switch back to primary actor for remaining checks.
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)primaryActor));
                player.Transform.Position = origin;
                cameraManager.SynchronizeAfterGameplayResume();
                yield return null;

                // 5. Game clock pause-resume without GameState transition synchronizes cleanly.
                yield return BuildCameraFollowLag(cameraManager, player, origin, new Vector3(0.18f, 0f, 0f), 12);
                Vector3 clockPauseActorPos = player.Transform.Position;
                Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, clockPauseActorPos + customOffset),
                    Is.GreaterThan(0.15f));

                GameTimeProvider.Instance.PauseRequested = () => true;
                yield return null;
                GameTimeProvider.Instance.PauseRequested = previousPause;
                yield return null;
                AssertCenteredWithZeroVelocity(cameraManager, clockPauseActorPos, customOffset, customRotation, customFov,
                    "after GameTimeProvider pause-resume in Gameplay");

                // 6. Stale TransitionGeneration notification must not override camera state.
                yield return BuildCameraFollowLag(cameraManager, player, origin, new Vector3(0.18f, 0f, 0f), 10);
                Vector3 posBeforeStale = cameraManager.GetCameraTransform().Position;
                Vector3 velBeforeStale = (Vector3)Field(cameraManager, "_cameraMoveVelocity");
                long staleGen = states.TransitionGeneration - 1;
                Assert.That(staleGen, Is.GreaterThan(0));
                cameraManager.Execute(new GameStateChangedNotification(GameState.UI, GameState.Gameplay, staleGen));
                Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, posBeforeStale), Is.LessThan(1e-5f),
                    "Stale TransitionGeneration notification must be ignored.");
                Assert.That(Vector3.Distance((Vector3)Field(cameraManager, "_cameraMoveVelocity"), velBeforeStale), Is.LessThan(1e-5f));

                // 7. Protected ownership: nested BeginManualView, explicit focus, scripted animation, PAL3A spring/lock.
                Action releaseOuter = cameraManager.BeginManualView(52f);
                Action releaseInner = cameraManager.BeginManualView(61f);
                Vector3 manualPose = origin + new Vector3(3f, 8f, -4f);
                Quaternion manualRot = Quaternion.Euler(20f, 15f, 0f);
                cameraManager.SetManualView(manualPose, manualRot, 61f);
                try
                {
                    menu.ShowMenu();
                    yield return null;
                    menu.HideMenu();
                    Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                    Assert.That((int)Field(cameraManager, "_manualViewDepth"), Is.EqualTo(2));
                    Assert.That((bool)Field(cameraManager, "_cameraFollowPlayer"), Is.False);
                    Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, manualPose), Is.LessThan(1e-4f));
                    Assert.That(cameraManager.GetFieldOfView(), Is.EqualTo(61f).Within(0.01f));

                    releaseInner();
                    releaseInner = null;
                    Assert.That((int)Field(cameraManager, "_manualViewDepth"), Is.EqualTo(1));
                    Assert.That((bool)Field(cameraManager, "_cameraFollowPlayer"), Is.False);
                    Assert.That(cameraManager.GetFieldOfView(), Is.EqualTo(52f).Within(0.01f));
                }
                finally
                {
                    releaseInner?.Invoke();
                    releaseOuter?.Invoke();
                }

                Assert.That((int)Field(cameraManager, "_manualViewDepth"), Is.Zero);
                Assert.That((bool)Field(cameraManager, "_cameraFollowPlayer"), Is.True);
                Assert.That(cameraManager.GetFieldOfView(), Is.EqualTo(customFov).Within(0.01f));
                AssertCenteredWithZeroVelocity(cameraManager, player.Transform.Position, customOffset, customRotation, customFov,
                    "after releasing outer BeginManualView lease");

                // Explicit fixed-point focus must not be stolen on menu resume.
                Vector3 focusTarget = origin + new Vector3(2.5f, 0f, 2.5f);
                GameBoxVector3 gbFocus = focusTarget.ToGameBoxPosition();
                Pal3.Instance.Execute(new CameraFocusOnPositionCommand(gbFocus.X, gbFocus.Y, gbFocus.Z));
                yield return null;
                menu.ShowMenu();
                yield return null;
                menu.HideMenu();
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(Field(cameraManager, "_fixedLookAtPoint"), Is.Not.Null,
                    "Explicit fixed-point focus must remain active across menu resume.");
                cameraManager.ReturnToPlayer();
                yield return null;

                // Scripted camera animation in progress must not be overwritten.
                FieldInfo animField = typeof(CameraManager).GetField("_cameraAnimationsInProgress", Members);
                Vector3 animSentinelPos = origin + new Vector3(1.1f, 5f, -2.2f);
                cameraManager.GetCameraTransform().Position = animSentinelPos;
                animField.SetValue(cameraManager, 1);
                try
                {
                    menu.ShowMenu();
                    yield return null;
                    menu.HideMenu();
                    Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                    Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, animSentinelPos), Is.LessThan(1e-4f),
                        "Active scripted camera animation must not be snapped or cancelled.");
                }
                finally
                {
                    animField.SetValue(cameraManager, 0);
                }

#if PAL3A
                // PAL3A active native three-phase bridge point focus must stay protected on menu resume.
                FieldInfo springLookAtField = typeof(CameraManager).GetField("_actualLookAtPoint", Members);
                Vector3 bridgeFocusPoint = origin + new Vector3(4f, 0f, 2f);
                Vector3 midSpringPoint = origin + new Vector3(1.5f, 0f, 0.75f);
                cameraManager.BindNativeThreePhasePoint(bridgeFocusPoint);
                springLookAtField.SetValue(cameraManager, midSpringPoint);
                menu.ShowMenu();
                yield return null;
                menu.HideMenu();
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(cameraManager.IsNativeSpringActive, Is.True,
                    "PAL3A native three-phase spring mode must remain active across menu resume.");
                Assert.That(Field(cameraManager, "_fixedLookAtPoint"), Is.EqualTo(bridgeFocusPoint),
                    "PAL3A active three-phase point focus must not be cleared on menu resume.");
                Assert.That(Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), midSpringPoint),
                    Is.LessThan(1e-4f), "PAL3A active three-phase point focus must not snap to player.");

                // Once returned to player-bound spring with no explicit focus, menu resume centers cleanly
                // while retaining spring mode and ordinary post-resume spring smoothing.
                cameraManager.BindNativeThreePhasePlayer();
                yield return BuildCameraFollowLag(cameraManager, player, origin, walkStep, 14);
                Vector3 springStopPos = player.Transform.Position;
                Assert.That(Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), springStopPos),
                    Is.GreaterThan(0.15f), "Player-bound three-phase spring must build ordinary follow lag.");
                menu.ShowMenu();
                yield return null;
                menu.HideMenu();
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(cameraManager.IsNativeSpringActive, Is.True,
                    "Player-bound three-phase spring mode must be retained after menu resume.");
                Assert.That(Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), springStopPos),
                    Is.LessThan(1e-4f), "Player-bound three-phase spring look-at must center immediately on menu resume.");
                AssertCenteredWithZeroVelocity(cameraManager, springStopPos, customOffset, customRotation, customFov,
                    "immediately after menu resume in player-bound three-phase spring mode");
                yield return null;
                Assert.That(Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), springStopPos),
                    Is.LessThan(1e-4f), "Player-bound three-phase spring must remain centered on first resumed frame.");
                AssertCenteredWithZeroVelocity(cameraManager, springStopPos, customOffset, customRotation, customFov,
                    "on first visible frame after menu resume in player-bound three-phase spring mode");
                yield return BuildCameraFollowLag(cameraManager, player, springStopPos, -walkStep, 10);
                Assert.That(cameraManager.IsNativeSpringActive, Is.True);
                Assert.That(Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), player.Transform.Position),
                    Is.GreaterThan(0.1f), "Ordinary player-bound three-phase spring smoothing must continue after resume.");
                cameraManager.ReturnToPlayer();

                // PAL3A legacy position lock must keep locked position while updating look-at.
                Vector3 lockedPos = player.Transform.Position + new Vector3(0f, 12f, -15f);
                FieldInfo legacyLockField = typeof(CameraManager).GetField("_legacyPositionLocked", Members);
                FieldInfo legacyPosField = typeof(CameraManager).GetField("_legacyConstraintPosition", Members);
                legacyLockField.SetValue(cameraManager, true);
                legacyPosField.SetValue(cameraManager, lockedPos);
                try
                {
                    cameraManager.SynchronizeAfterGameplayResume();
                    Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, lockedPos), Is.LessThan(1e-4f),
                        "PAL3A legacy position lock must preserve its locked camera position.");
                    Assert.That((Vector3)Field(cameraManager, "_cameraMoveVelocity"), Is.EqualTo(Vector3.zero));
                }
                finally
                {
                    legacyLockField.SetValue(cameraManager, false);
                }
#endif
            }
            finally
            {
                GameTimeProvider.Instance.PauseRequested = previousPause;
                Time.captureDeltaTime = previousCaptureDelta;
                if (menu.IsOpen)
                {
                    menu.HideMenu();
                }

                cameraManager.ReturnToPlayer();
                Pal3.Instance.Execute(new CameraSetFieldOfViewCommand(previousFov));
                typeof(CameraManager).GetField("_cameraOffset", Members).SetValue(cameraManager, previousOffset);
                cameraManager.GetCameraTransform().Rotation = previousRotation;
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator CameraCentersImmediatelyWithoutFollowTailAfterActualBattleReturn()
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var cameraManager = Get<CameraManager>();
            var resources = Get<GameResourceProvider>();
            var settings = Get<GameSettings>();
            var teamManager = Get<TeamManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();

            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            float previousMusic = settings.MusicVolume;
            float previousSfx = settings.SfxVolume;
            float previousCaptureDelta = Time.captureDeltaTime;

#if PAL3
            const PlayerActorId primaryActor = PlayerActorId.JingTian;
#elif PAL3A
            const PlayerActorId primaryActor = PlayerActorId.NanGongHuang;
#endif

            try
            {
                Time.captureDeltaTime = 1f / 60f;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;

                PrepareRuntimeBattleField(states);
                ClearTeamMembers(teamManager);
                teamManager.AddActor(primaryActor);
                Assert.That(teamManager.TrySetFormationPosition(primaryActor, ElementPosition.AllyCenter), Is.True);
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)primaryActor));
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Hp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Sp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Mp));
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                GameScene scene = Get<SceneManager>().GetCurrentScene();
                IsolateCameraResumeFieldSampling(scene);
                IGameEntity player = scene.GetActorGameEntity((int)primaryActor);
                (Vector3 origin, Vector3 walkStep) = FindClearInteriorWalkPath(scene, 0, player.Transform.Position, 14, 0.18f);
                player.Transform.Position = origin;
                cameraManager.SynchronizeAfterGameplayResume();

                yield return null;

                Call(cameraManager, "RotateToOrbitPoint", -22f);
                Vector3 expectedOffset = (Vector3)Field(cameraManager, "_cameraOffset");
                Quaternion expectedRotation = cameraManager.GetCameraTransform().Rotation;
                float expectedFov = cameraManager.GetFieldOfView();

                yield return BuildCameraFollowLag(cameraManager, player, origin, walkStep, 14);
                Vector3 preBattleActorPos = player.Transform.Position;
                Vector3 expectedResumedCamPos = preBattleActorPos + expectedOffset;
                Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, expectedResumedCamPos),
                    Is.GreaterThan(0.15f), "Pre-battle mid-movement lag must exist before entering combat.");
                Assert.That(((Vector3)Field(cameraManager, "_cameraMoveVelocity")).magnitude, Is.GreaterThan(0.5f));

                IDictionary<int, CombatActorInfo> actorsInfo = resources.GetCombatActorInfos();
                IDictionary<int, SkillInfo> skillsInfo = resources.GetSkillInfos();
                CombatActorInfo enemyInfo = actorsInfo.Values
                    .Where(info => info.Type != CombatActorType.MainActor &&
                        !string.IsNullOrEmpty(info.ModelId) &&
                        !info.ModelId.StartsWith("b", StringComparison.OrdinalIgnoreCase) &&
                        info.Id != 7366 &&
                        skillsInfo.TryGetValue((int)info.NormalAttackModeId, out SkillInfo mode) &&
                        mode.TargetRangeType is TargetRangeType.FirstPartySingle or TargetRangeType.EnemyPartySingle &&
                        mode.CombatStateImpactTypes.Count == 0 &&
                        mode.SpecialSkillId == 0)
                    .OrderBy(info => info.Id)
                    .First();

                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyInfo.Id, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));
                Assert.That(manager.Session, Is.Not.Null);
                MuteRuntimeBattleAudio(manager);

                BattleModel.BattleSession session = manager.Session;
                session.SetAutomatic(BattleModel.BattleSide.Ally, false);
                session.SetAutomatic(BattleModel.BattleSide.Enemy, false);

                var liveById = (IDictionary)Field(session, "_byId");
                object liveEnemy = liveById["enemy:0"];
                liveEnemy.GetType().GetField("Hp", Members).SetValue(liveEnemy, 1);
                ((int[])Field(liveEnemy, "Attributes"))[(int)ActorAttributeType.Defense] = 0;

                for (int step = 0; step < 1200 && coordinator.HasActiveBattle; step++)
                {
                    if (manager.Results != null)
                    {
                        manager.SkipResultStep();
                    }
                    else if (session.WaitingActor is { } waiting)
                    {
                        var command = waiting.StartsWith("party:", StringComparison.Ordinal)
                            ? new BattleModel.BattleCommand(waiting, BattleModel.BattleAction.Attack, "enemy:0")
                            : new BattleModel.BattleCommand(waiting, BattleModel.BattleAction.Defend);
                        if (session.CanSubmit(command) == null)
                        {
                            session.Submit(command);
                        }
                    }

                    manager.Update(0.25f);
                    if (step % 4 == 0 && coordinator.HasActiveBattle)
                    {
                        yield return null;
                    }
                }

                Assert.That(coordinator.HasActiveBattle, Is.False, "Actual battle must complete and return to overworld.");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(UnityEngine.Camera.main.enabled, Is.True);

                AssertCenteredWithZeroVelocity(cameraManager, preBattleActorPos, expectedOffset, expectedRotation, expectedFov,
                    "immediately upon actual battle exit");

                yield return null;
                AssertCenteredWithZeroVelocity(cameraManager, preBattleActorPos, expectedOffset, expectedRotation, expectedFov,
                    "on first visible overworld frame after battle");

                yield return null;
                AssertCenteredWithZeroVelocity(cameraManager, preBattleActorPos, expectedOffset, expectedRotation, expectedFov,
                    "on second visible overworld frame after battle with no follow tail");

                Assert.That(UnityEngine.Camera.main, Is.SameAs(Field(cameraManager, "_camera")),
                    "The rendered post-battle camera must be the resumed gameplay camera.");
                UnityEngine.Color32[] afterBattlePixels = ScreenEffectsPlayTests.CaptureCamera(UnityEngine.Camera.main, "F09-camera-resume-battle");
                Assert.That(afterBattlePixels.Distinct().Count(), Is.GreaterThan(16),
                    "Post-battle resumed gameplay capture must render the live overworld.");

                // Ordinary walking smoothing must still work after battle return.
                yield return BuildCameraFollowLag(cameraManager, player, preBattleActorPos, -walkStep, 10);
                Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, player.Transform.Position + expectedOffset),
                    Is.GreaterThan(0.1f), "Ordinary walking smoothing must remain active after battle return.");
            }
            finally
            {
                if (coordinator.HasActiveBattle)
                {
                    Call(coordinator, "CancelActiveBattle", true, false);
                }

                Time.captureDeltaTime = previousCaptureDelta;
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                settings.MusicVolume = previousMusic;
                settings.SfxVolume = previousSfx;
                states.TryGoToState(GameState.Gameplay);
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator CameraCentersAfterCompletedNativeThreePhaseBridgeMenuResumeAndRetainsSpringSmoothing()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            using var formation = new GhostFrameDomainFormationScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 23);
            source.NativePhase = 0;
            ThreePhaseTouch(scene, source);
            yield return ThreePhaseFinish(source);

            var states = Get<GameStateManager>();
            var cameraManager = Get<CameraManager>();
            var players = Get<PlayerActorManager>();
            var menu = Get<MainMenu>();
            IsolateCameraResumeFieldSampling(scene);
            int leaderId = players.GetPlayerActorId();
            IGameEntity leader = scene.GetActorGameEntity(leaderId);
            Vector3 originalPosition = leader.Transform.Position;
            Vector3 originalOffset = (Vector3)Field(cameraManager, "_cameraOffset");
            float previousCaptureDelta = Time.captureDeltaTime;

            try
            {
                Time.captureDeltaTime = 1f / 60f;
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(cameraManager.IsNativeSpringActive, Is.True,
                    "Completed native three-phase bridge retains spring player-follow mode.");
                Assert.That(Field(cameraManager, "_fixedLookAtPoint"), Is.Null,
                    "Completed native three-phase bridge clears explicit point focus.");
                Assert.That(Field(cameraManager, "_lookAtGameEntity"), Is.Null);

                (Vector3 origin, Vector3 walkStep) = FindClearInteriorWalkPath(scene, 0, leader.Transform.Position, 14, 0.18f);
                leader.Transform.Position = origin;
                cameraManager.SynchronizeAfterGameplayResume();
                yield return null;

                Vector3 followOffset = (Vector3)Field(cameraManager, "_cameraOffset");
                Quaternion followRotation = cameraManager.GetCameraTransform().Rotation;
                float followFov = cameraManager.GetFieldOfView();
                FieldInfo springLookAtField = typeof(CameraManager).GetField("_actualLookAtPoint", Members);

                yield return BuildCameraFollowLag(cameraManager, leader, origin, walkStep, 14);
                Vector3 stoppedPosition = leader.Transform.Position;
                float springLagBeforeMenu = Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), stoppedPosition);
                Assert.That(springLagBeforeMenu, Is.GreaterThan(0.15f),
                    "Post-bridge movement must build real player-follow spring lag before menu interruption.");
                Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, stoppedPosition + followOffset),
                    Is.GreaterThan(0.15f));

                menu.ShowMenu();
                yield return null;
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(GameTimeProvider.Instance.IsPaused, Is.True);

                menu.HideMenu();
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(cameraManager.IsNativeSpringActive, Is.True,
                    "Menu resume after completed bridge must retain native spring mode.");
                Assert.That(Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), stoppedPosition),
                    Is.LessThan(1e-4f), "Spring look-at must center immediately on menu resume.");
                AssertCenteredWithZeroVelocity(cameraManager, stoppedPosition, followOffset, followRotation, followFov,
                    "immediately after completed-bridge menu resume");

                yield return null;
                Assert.That(Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), stoppedPosition),
                    Is.LessThan(1e-4f), "First visible resumed frame after completed-bridge menu must have zero spring lag.");
                AssertCenteredWithZeroVelocity(cameraManager, stoppedPosition, followOffset, followRotation, followFov,
                    "on first visible frame after completed-bridge menu resume");

                yield return null;
                Assert.That(Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), stoppedPosition),
                    Is.LessThan(1e-4f), "Second resumed frame with stopped actor must have zero spring tail.");

                // Ordinary spring smoothing must continue working when walking again afterward.
                yield return BuildCameraFollowLag(cameraManager, leader, stoppedPosition, -walkStep, 10);
                Assert.That(cameraManager.IsNativeSpringActive, Is.True);
                Assert.That(Vector3.Distance((Vector3)springLookAtField.GetValue(cameraManager), leader.Transform.Position),
                    Is.GreaterThan(0.1f), "Ordinary spring smoothing must remain active after post-bridge resume.");
                Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, leader.Transform.Position + followOffset),
                    Is.GreaterThan(0.1f));
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                if (menu.IsOpen)
                {
                    menu.HideMenu();
                }

                if (ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene))
                {
                    leader.Transform.Position = originalPosition;
                }

                typeof(CameraManager).GetField("_cameraOffset", Members).SetValue(cameraManager, originalOffset);
                states.TryGoToState(GameState.Gameplay);
            }
        }
#endif

        private static (Vector3 Origin, Vector3 WalkStep) FindClearInteriorWalkPath(
            GameScene scene, int layerIndex, Vector3 fallbackOrigin, int frames, float stepLength)
        {
            Tilemap map = scene.GetTilemap();
            if (map == null || layerIndex < 0 || layerIndex >= map.GetLayerCount())
            {
                return (fallbackOrigin, new Vector3(stepLength, 0f, 0f));
            }

            var layer = map.GetLayer(layerIndex);
            var activeTriggers = scene.GetAllSceneObjects().Values
                .Where(item => item.IsActivated && item.ObjectInfo.LayerIndex == layerIndex && !item.ObjectInfo.TileMapTriggerRect.IsEmpty)
                .Select(item => item.ObjectInfo.TileMapTriggerRect)
                .ToArray();

            Vector3[] directions =
            {
                new Vector3(1f, 0f, 0f),
                new Vector3(-1f, 0f, 0f),
                new Vector3(0f, 0f, 1f),
                new Vector3(0f, 0f, -1f),
            };

            bool found = false;
            int bestScore = -1;
            Vector3 bestOrigin = fallbackOrigin;
            Vector3 bestStep = new Vector3(stepLength, 0f, 0f);

            for (int index = 0; index < layer.Tiles.Length; index++)
            {
                int startClearance = layer.Tiles[index].DistanceToNearestObstacle;
                if (!layer.Tiles[index].IsWalkable() || startClearance < 3 || startClearance <= bestScore)
                {
                    continue;
                }

                var startTile = new Vector2Int(index % layer.Width, index / layer.Width);
                if (activeTriggers.Any(rect => rect.IsPointInsideRect(startTile.x, startTile.y)))
                {
                    continue;
                }

                Vector3 startWorld = map.GetWorldPosition(startTile, layerIndex);
                foreach (Vector3 direction in directions)
                {
                    int minClearance = startClearance;
                    bool validPath = true;
                    for (int frame = 1; frame <= frames; frame++)
                    {
                        Vector3 sample = startWorld + direction * (stepLength * frame);
                        if (!map.TryGetTile(sample, layerIndex, out var sampleNavTile) ||
                            !sampleNavTile.IsWalkable() || sampleNavTile.DistanceToNearestObstacle < 2 ||
                            Mathf.Abs(sampleNavTile.GameBoxYPosition / 20f - startWorld.y) > 0.05f)
                        {
                            validPath = false;
                            break;
                        }

                        Vector2Int sampleTile = map.GetTilePosition(sample, layerIndex);
                        if (activeTriggers.Any(rect => rect.IsPointInsideRect(sampleTile.x, sampleTile.y)))
                        {
                            validPath = false;
                            break;
                        }

                        if (sampleNavTile.DistanceToNearestObstacle < minClearance)
                        {
                            minClearance = sampleNavTile.DistanceToNearestObstacle;
                        }
                    }

                    if (validPath && minClearance > bestScore)
                    {
                        found = true;
                        bestScore = minClearance;
                        bestOrigin = startWorld;
                        bestStep = direction * stepLength;
                    }
                }
            }

            return found ? (bestOrigin, bestStep) : (fallbackOrigin, new Vector3(stepLength, 0f, 0f));
        }

        private static void IsolateCameraResumeFieldSampling(GameScene scene)
        {
            // Numerical follow samples use a controlled walkable path. Isolate
            // those samples from incidental encounters and automatic scene
            // transfers. The battle regression still enters and completes a
            // real battle through its command.
            foreach (var enemy in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc).ToArray())
            {
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 0));
            }

            foreach (var trigger in scene.GetAllSceneObjects().Values.OfType<AutoTriggerObject>()
                .Where(item => item.IsActivated).ToArray())
            {
                Pal3.Instance.Execute(new SceneActivateObjectCommand(trigger.ObjectInfo.Id, 0));
            }
        }

        private static IEnumerator BuildCameraFollowLag(CameraManager cameraManager, IGameEntity actor,
            Vector3 start, Vector3 stepPerFrame, int frames)
        {
            actor.Transform.Position = start;
            cameraManager.SynchronizeAfterGameplayResume();
            for (int frame = 1; frame <= frames; frame++)
            {
                actor.Transform.Position = start + stepPerFrame * frame;
                yield return null;
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay),
                    "Controlled camera movement must remain in ordinary gameplay.");
            }
        }

        private static void AssertCenteredWithZeroVelocity(CameraManager cameraManager, Vector3 expectedActorPosition,
            Vector3 expectedOffset, Quaternion expectedRotation, float expectedFov, string context)
        {
            Vector3 expectedCameraPosition = expectedActorPosition + expectedOffset;
            Assert.That(Vector3.Distance(cameraManager.GetCameraTransform().Position, expectedCameraPosition),
                Is.LessThan(1e-4f), $"Camera transform position must be centered {context}.");
            Assert.That(Vector3.Distance((Vector3)Field(cameraManager, "_actualPosition"), expectedCameraPosition),
                Is.LessThan(1e-4f), $"Camera _actualPosition must match target {context}.");
            Assert.That(Vector3.Distance((Vector3)Field(cameraManager, "_actualLookAtPoint"), expectedActorPosition),
                Is.LessThan(1e-4f), $"Camera _actualLookAtPoint must match live actor {context}.");
            Assert.That(Vector3.Distance((Vector3)Field(cameraManager, "_lastLookAtPoint"), expectedActorPosition),
                Is.LessThan(1e-4f), $"Camera _lastLookAtPoint must match live actor {context}.");
            Assert.That(((Vector3)Field(cameraManager, "_cameraMoveVelocity")).magnitude,
                Is.LessThan(1e-5f), $"Camera _cameraMoveVelocity must be zero {context}.");
            Assert.That(Quaternion.Angle(cameraManager.GetCameraTransform().Rotation, expectedRotation),
                Is.LessThan(0.05f), $"Camera orientation must be preserved {context}.");
            Assert.That(cameraManager.GetFieldOfView(),
                Is.EqualTo(expectedFov).Within(0.01f), $"Camera FOV must be preserved {context}.");
            Assert.That(((Vector3)Field(cameraManager, "_cameraOffset")).magnitude,
                Is.EqualTo(expectedOffset.magnitude).Within(1e-4f), $"Camera distance must be preserved {context}.");
        }
    }
}
