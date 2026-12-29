// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using Script;
    using Actor.Controllers;
    using Command.Extensions;
    using Engine.Services;
    using Core.Command.SceCommands;
    using UI;
    using GamePlay;
    using Input;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using CameraManager = global::Pal3.Game.Camera.CameraManager;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RealDivineWellElevatorAllowsCameraOrbitDuringVerticalTravel()
        {
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var isolation = new Pal3SpecialIsolation();
            using var devices = new ClimbCameraInputDevices();
            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                var camera = Get<CameraManager>();
                var states = Get<GameStateManager>();
                foreach (int objectId in new[] { 8, 12 })
                {
                    GameScene scene = SceneStorageLoad("m15", "2");
                    IsolateCameraResumeFieldSampling(scene);
                    var player = scene.GetActorGameEntity(0);
                    var elevator = (ElevatorObject)scene.GetSceneObject(objectId);
                    camera.ReturnToPlayer();
                    camera.SynchronizeAfterGameplayResume();
                    yield return EnterDivineWellElevator(elevator, player);
                    Assert.That(Get<PlayerInputActions>().Gameplay.enabled, Is.False);
                    Assert.That(Get<MainMenu>().IsOpen, Is.False);
                    Vector3 anchor = player.Transform.Position;
                    yield return AssertRealOrbitMovesYaw(camera,
                        () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.A)),
                        () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState()),
                        frames: 8, expectedPositiveSign: true, label: $"elevator {objectId} keyboard");
                    yield return AssertRealOrbitMovesYaw(camera,
                        () => InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState { rightStick = Vector2.right }),
                        () => InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState()),
                        frames: 6, expectedPositiveSign: true, label: $"elevator {objectId} gamepad");
                    yield return AssertRealOrbitMovesYaw(camera,
                        () => InputSystem.QueueStateEvent(devices.Mouse, new MouseState { scroll = new Vector2(0f, 120f) }),
                        () => InputSystem.QueueStateEvent(devices.Mouse, new MouseState()),
                        frames: 4, expectedPositiveSign: true, label: $"elevator {objectId} wheel");
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                    Assert.That(Get<InputManager>().IsClimbCameraOrbitMapEnabled, Is.True);
                    Assert.That(Get<UI.TouchControlUIManager>().AllowsCameraDrag(
                        new Vector2(Screen.width * .75f, Screen.height * .5f), true), Is.True);
                    Vector3 beforeLeftTouch = GetCameraOffset(camera);
                    yield return DragTouchDuringClimb(devices.Touch, 1,
                        new Vector2(Screen.width * .25f, Screen.height * .5f), 40f, 3);
                    Assert.That(Mathf.Abs(SignedHorizontalAngleDelta(beforeLeftTouch, GetCameraOffset(camera))), Is.LessThan(.05f));
                    Vector3 beforeTouch = GetCameraOffset(camera);
                    yield return DragTouchDuringClimb(devices.Touch, 1,
                        new Vector2(Screen.width * .75f, Screen.height * .5f), 40f, 5);
                    Assert.That(Mathf.Abs(SignedHorizontalAngleDelta(beforeTouch, GetCameraOffset(camera))), Is.GreaterThan(5f));
                    Vector3 beforeBlockedInputs = player.Transform.Position;
                    InputSystem.QueueStateEvent(devices.Keyboard,
                        new KeyboardState(Key.UpArrow, Key.Space, Key.Escape, Key.U, Key.M, Key.Tab));
                    InputSystem.QueueStateEvent(devices.Gamepad,
                        new GamepadState { leftStick = Vector2.up }.WithButton(GamepadButton.South, true)
                            .WithButton(GamepadButton.Start, true).WithButton(GamepadButton.RightShoulder, true));
                    yield return null;
                    yield return null;
                    devices.ResetAll();
                    yield return null;
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                    Assert.That(Get<MainMenu>().IsOpen, Is.False);
                    Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(0));
                    Assert.That(Get<GameSystems.Battle.BattleManager>().Session, Is.Null);
                    Assert.That(Vector2.Distance(new Vector2(beforeBlockedInputs.x, beforeBlockedInputs.z),
                        new Vector2(player.Transform.Position.x, player.Transform.Position.z)), Is.LessThan(.01f));
                    Assert.That(Mathf.Abs(player.Transform.Position.y - anchor.y), Is.GreaterThan(.1f));
                    CaptureElevatorCamera($"PAL3-elevator-{objectId}-moving");
                    yield return WaitForElevatorCompletion(elevator, player);
                    Assert.That(player.GetComponent<ActorMovementController>().GetCurrentLayerIndex(),
                        Is.EqualTo(elevator.ObjectInfo.Parameters[0]));
                    Assert.That(Get<InputManager>().IsClimbCameraOrbitMapEnabled, Is.False);
                    states.TryGoToState(GameState.Cutscene);
                    yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "ordinary cutscene after elevator");
                    states.TryGoToState(GameState.Gameplay);
                }
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
                SceneStorageLoad("q01", "b");
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineWellElevatorLeaseRespectsExplicitCameraAndCleansUpOnDeactivateResetAndSceneLeave()
        {
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var isolation = new Pal3SpecialIsolation();
            using var devices = new ClimbCameraInputDevices();
            float previousCapture = Time.captureDeltaTime;
            var exceptions = new List<string>();
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            void Record(string message, string stack, LogType type)
            {
                if (type == LogType.Exception)
                    exceptions.Add(message + "\n" + stack);
            }
            Application.logMessageReceived += Record;
            var camera = Get<CameraManager>();
            var states = Get<GameStateManager>();
            var inputs = Get<InputManager>();
            try
            {
                Time.captureDeltaTime = 1f / 120f;
                foreach (string termination in new[] { "deactivate", "reset", "scene" })
                {
                    GameScene scene = SceneStorageLoad("m15", "2");
                    IsolateCameraResumeFieldSampling(scene);
                    var player = scene.GetActorGameEntity(0);
                    var elevator = (ElevatorObject)scene.GetSceneObject(8);
                    camera.ReturnToPlayer();
                    camera.SynchronizeAfterGameplayResume();
                    yield return EnterDivineWellElevator(elevator, player);
                    Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.True);
                    if (termination == "deactivate")
                    {
                        object lease = Field(camera, "_climbCameraLease");
                        clock.PauseRequested = () => true;
                        yield return null;
                        yield return null;
                        Assert.That(Field(camera, "_climbCameraLease"), Is.SameAs(lease));
                        clock.PauseRequested = previousPause;
                        states.EnterDebugState();
                        yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "debug during elevator");
                        Assert.That(Field(camera, "_climbCameraLease"), Is.SameAs(lease));
                        states.LeaveDebugState();
                        yield return null;
                        Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.True);
                        Pal3.Instance.Execute(new CameraFocusOnPositionCommand(0f, 0f, 0f));
                        yield return null;
                        Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.False);
                        yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "explicit scripted camera focus");
                        camera.ReturnToPlayer();
                        yield return null;
                        Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
                        yield return null;
                        yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "explicit follow disabled");
                        Pal3.Instance.Execute(new CameraFollowPlayerCommand(1));
                        Pal3.Instance.Execute(new CameraSetDefaultTransformCommand(1));
                        yield return null;
                        yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "explicit locked camera option");
                        Pal3.Instance.Execute(new CameraSetDefaultTransformCommand(0));
                        yield return null;
                        Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.True);
                        Pal3.Instance.Execute(new SceneActivateObjectCommand(8, 0));
                    }
                    else if (termination == "reset")
                        Pal3.Instance.Execute(new ResetGameStateCommand());
                    else
                        SceneStorageLoad("q01", "b");
                    Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.False,
                        termination + " must synchronously release camera-only input");
                    Assert.That(Field(camera, "_climbCameraLease"), Is.Null);
                    GameScene next = SceneStorageLoad("q01", "b");
                    Guid nextStoryLocker = Guid.NewGuid();
                    states.AddGamePlayStateLocker(nextStoryLocker);
                    states.TryGoToState(GameState.Cutscene);
                    Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
                    var nextPlayer = next.GetActorGameEntity(0);
                    Vector3 nextPosition = nextPlayer.Transform.Position;
                    int nextLayer = nextPlayer.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
                    try
                    {
                        for (int frame = 0; frame < 60; frame++)
                            yield return null;
                        Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(next));
                        Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                        Assert.That(nextPlayer.Transform.Position, Is.EqualTo(nextPosition));
                        Assert.That(nextPlayer.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.EqualTo(nextLayer));
                        Assert.That((bool)Field(camera, "_cameraFollowPlayer"), Is.False);
                        yield return AssertRealOrbitBlocked(camera, devices.Keyboard, termination + " must not leak into a new cutscene");
                    }
                    finally
                    {
                        states.RemoveGamePlayStateLocker(nextStoryLocker);
                    }
                    states.TryGoToState(GameState.Gameplay);
                }
                Assert.That(exceptions, Is.Empty);
            }
            finally
            {
                clock.PauseRequested = previousPause;
                if (states.IsDebugging)
                    states.LeaveDebugState();
                Application.logMessageReceived -= Record;
                Time.captureDeltaTime = previousCapture;
                SceneStorageLoad("q01", "b");
            }
            AssertQaAudioMuted();
        }

        private static IEnumerator EnterDivineWellElevator(ElevatorObject elevator, Engine.Core.Abstraction.IGameEntity player)
        {
            // Deactivation is itself persisted; each termination case must
            // reactivate its fixture before testing a fresh real trigger.
            if (!elevator.IsActivated)
                Pal3.Instance.Execute(new SceneActivateObjectCommand(elevator.ObjectInfo.Id, 1));
            var rect = elevator.ObjectInfo.TileMapTriggerRect;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, elevator.ObjectInfo.LayerIndex));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, (rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2));
            float startY = player.Transform.Position.y;
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Cutscene &&
                Mathf.Abs(player.Transform.Position.y - startY) > .1f,
                "real tile trigger starts elevator vertical travel");
        }

        private static IEnumerator WaitForElevatorCompletion(ElevatorObject elevator, Engine.Core.Abstraction.IGameEntity player)
        {
            var samples = new List<string>();
            float deadline = Time.realtimeSinceStartup + 45;
            float sampleAt = 0;
            var states = Get<GameStateManager>();
            var movement = player.GetComponent<ActorMovementController>();
            while (states.GetCurrentState() != GameState.Gameplay && Time.realtimeSinceStartup < deadline)
            {
                if (Time.realtimeSinceStartup >= sampleAt)
                {
                    sampleAt = Time.realtimeSinceStartup + 1f;
                    samples.Add($"time={GameTimeProvider.Instance.TimeSinceStartup:F3} delta={GameTimeProvider.Instance.DeltaTime:F5} paused={GameTimeProvider.Instance.IsPaused} pos={player.Transform.Position} layer={movement.GetCurrentLayerIndex()} moving={movement.IsMovementInProgress()} action={player.GetComponent<ActorActionController>().GetCurrentAction()} lease={elevator.GetType().GetField("_cameraOrbitLease", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(elevator) != null} lockers={((HashSet<Guid>)Field(states, "_gamePlayStateLockers")).Count} scripts={Get<ScriptManager>().GetNumberOfRunningScripts()}");
                }
                yield return null;
            }
            string folder = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!string.IsNullOrEmpty(folder))
                File.WriteAllLines(Path.Combine(folder, $"elevator-{elevator.ObjectInfo.Id}-completion.txt"), samples);
            Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay), "elevator completes");
        }

        private static void CaptureElevatorCamera(string name)
        {
            string folder = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!string.IsNullOrEmpty(folder))
                Capture(name);
        }
    }
}
#endif
