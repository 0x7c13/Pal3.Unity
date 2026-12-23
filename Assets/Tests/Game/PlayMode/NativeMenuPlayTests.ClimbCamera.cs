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
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Dev;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.WorldMap;
    using Input;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using CameraManager = global::Pal3.Game.Camera.CameraManager;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class ClimbCameraFixture
        {
            internal ClimbableObject Object;
            internal Vector3 LowerStanding;
            internal Vector3 UpperStanding;
            internal Vector2Int LowerTile;
            internal Vector2Int UpperTile;
            internal int LowerLayer;
            internal int UpperLayer;
        }

        private sealed class ClimbCameraInputDevices : IDisposable
        {
            private readonly FieldInputScope _input = FieldInputScope.Begin();
            internal readonly Keyboard Keyboard;
            internal readonly Gamepad Gamepad;
            internal readonly Mouse Mouse;
            internal readonly Touchscreen Touch;

            internal ClimbCameraInputDevices()
            {
                Keyboard = CreateTestDevice<Keyboard>();
                Gamepad = CreateTestDevice<Gamepad>();
                Mouse = CreateTestDevice<Mouse>();
                Touch = CreateTestDevice<Touchscreen>();
            }

            internal void ResetAll()
            {
                InputSystem.QueueStateEvent(Keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(Gamepad, new GamepadState());
                InputSystem.QueueStateEvent(Mouse, new MouseState());
                InputSystem.QueueStateEvent(Touch, new TouchState
                {
                    touchId = 1,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = Vector2.zero,
                });
                InputSystem.QueueStateEvent(Touch, new TouchState
                {
                    touchId = 2,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = Vector2.zero,
                });
            }

            public void Dispose()
            {
                ResetAll();
                InputSystem.Update();
                _input.Dispose();
                InputSystem.Update();
            }
        }

        private static (GameScene Scene, SceneObject Carrier) LoadCarrierForOrbit()
        {
#if PAL3
            var scene = LoadMazeWithoutCombatNpcs("m17", "6");
            var carrier = scene.GetSceneObject(7);
#elif PAL3A
            var scene = LoadMazeWithoutCombatNpcs("m10", "2");
            var carrier = scene.GetSceneObject(19);
#endif
            return (scene, carrier);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator CarrierRideAllowsOrbitWithoutUnlockingMovementOrMenus()
        {
            yield return BootAndEnter();
            using var devices = new ClimbCameraInputDevices();
            var states = Get<GameStateManager>();
            var inputs = Get<InputManager>();
            var camera = Get<CameraManager>();
            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                var (scene, carrier) = LoadCarrierForOrbit();
                var actor = scene.GetActorGameEntity(0);
                var deck = carrier.GetGameEntity().Transform;
                Vector3 start = deck.Position;
                actor.Transform.Position = start;
                Physics.SyncTransforms();
                camera.ReturnToPlayer();
                camera.SynchronizeAfterGameplayResume();
                yield return Wait(() => Vector3.Distance(deck.Position, start) > .2f, "carrier departure");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.True);
                Assert.That(Get<PlayerInputActions>().Gameplay.Get().enabled, Is.False);
                yield return AssertRealOrbitMovesYaw(camera,
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.A, Key.UpArrow, Key.Space, Key.Escape)),
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState()),
                    frames: 5, expectedPositiveSign: true, label: "platform keyboard");
                yield return AssertRealOrbitMovesYaw(camera,
                    () => InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState { rightStick = Vector2.left, leftStick = Vector2.up }),
                    () => InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState()),
                    frames: 5, expectedPositiveSign: false, label: "platform gamepad");
                Vector3 beforeTouch = GetCameraOffset(camera);
                yield return DragTouchDuringClimb(devices.Touch, 1, new Vector2(Screen.width * .75f, Screen.height * .5f), 40f, 4);
                Assert.That(Mathf.Abs(SignedHorizontalAngleDelta(beforeTouch, GetCameraOffset(camera))), Is.GreaterThan(3f));
                Assert.That(Get<MainMenu>().IsOpen, Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(Vector3.ProjectOnPlane(actor.Transform.Position - deck.Position, Vector3.up).magnitude, Is.LessThan(.3f));
                Vector3 orbit = GetCameraOffset(camera);
                yield return Wait(() => states.GetCurrentState() == GameState.Gameplay, "carrier arrival");
                Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.False);
                Assert.That(Mathf.Abs(SignedHorizontalAngleDelta(orbit, GetCameraOffset(camera))), Is.LessThan(.1f));
                states.TryGoToState(GameState.Cutscene);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "ordinary cutscene after carrier");
                states.TryGoToState(GameState.Gameplay);
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator RideCameraStopsImmediatelyWhenCarrierIsHidden() => HideMovingCarrier(false);

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator RideCameraInterruptionPreservesAScriptTeleport() => HideMovingCarrier(true);

        private static IEnumerator HideMovingCarrier(bool teleport)
        {
            yield return BootAndEnter();
            var (scene, carrier) = LoadCarrierForOrbit();
            var deck = carrier.GetGameEntity().Transform;
            var passenger = scene.GetActorGameEntity(0).Transform;
            Vector3 bank = passenger.Position;
            Vector3 start = deck.Position;
            passenger.Position = start;
            Physics.SyncTransforms();
            var camera = Get<CameraManager>();
            camera.ReturnToPlayer();
            camera.SynchronizeAfterGameplayResume();
            var inputs = Get<InputManager>();
            yield return Wait(() => Vector3.Distance(deck.Position, start) > 2f, "under way");
            Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.True);
            // The contact list still refers to the old deck until the next physics tick.
            if (teleport)
                passenger.Position = bank;
            Pal3.Instance.Execute(new SceneActivateObjectCommand(carrier.ObjectInfo.Id, 0));
            Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.False);
            if (teleport)
                Assert.That(passenger.Position, Is.EqualTo(bank));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "hidden carrier releases control");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(carrier.ObjectInfo.Id, 1));
            Assert.That(Vector3.Distance(carrier.GetGameEntity().Transform.Position, start), Is.LessThan(.01f), "restore the departure dock");
            Vector3 expected = teleport ? bank : start;
            Assert.That(Vector3.ProjectOnPlane(passenger.Position - expected, Vector3.up).magnitude, Is.LessThan(.3f), "passenger stranded in transit");
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator RideCameraYieldsToScriptEvenAtTheSameLiftFocus()
        {
            yield return BootAndEnter();
            using var devices = new ClimbCameraInputDevices();
#if PAL3
            var scene = LoadMazeMechanismScene("m17", "7");
            const int id = 3;
            yield return StandOnMazePlatform(scene, id);
#elif PAL3A
            var scene = ObjectMovementLoad("m11", "4");
            const int id = 8;
            var deck = scene.GetSceneObject(id).GetGameEntity().GetComponent<Scene.SceneObjects.Common.StandingPlatformController>();
            var position = scene.GetTilemap().GetWorldPosition(new Vector2Int(318, 265), 0);
            position.y = deck.GetPlatformHeight();
            scene.GetActorGameEntity(0).Transform.Position = position;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
#endif
            var camera = Get<CameraManager>();
            camera.ReturnToPlayer();
            camera.SynchronizeAfterGameplayResume();
            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(id));
                yield return Wait(() => Field(camera, "_fixedLookAtPoint") != null, "lift focus");
                var point = ((Vector3)Field(camera, "_fixedLookAtPoint")).ToGameBoxPosition();
                var inputs = Get<InputManager>();
                Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.True);
                yield return AssertRealOrbitMovesYaw(camera,
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.A)),
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState()),
                    frames: 3, expectedPositiveSign: true, label: "lift passenger");
                Pal3.Instance.Execute(new CameraFocusOnPositionCommand(point.X, point.Y, point.Z));
                yield return null;
                Assert.That(inputs.IsClimbCameraOrbitMapEnabled, Is.False);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "script focus during lift");
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "lift arrival");
        }

#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator DengyunChainsKeepArrowsAndClimbersOnTheInclinedModel()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m01", "2");
            var player = scene.GetActorGameEntity(0);
            var action = player.GetComponent<ActorActionController>();
            var movement = player.GetComponent<ActorMovementController>();
            foreach (int id in new[] { 2, 5, 6, 7, 8, 9, 10, 11, 13, 14, 16 })
            {
                var chain = scene.GetSceneObject(id);
                if (!chain.IsActivated)
                    Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
                Transform model = chain.GetGameEntity().GetComponent<Transform>();
                // Once activated, GetRendererBounds also includes the animated arrows.
                Bounds bounds = model.GetComponentsInChildren<MeshRenderer>()
                    .Single(mesh => mesh.GetComponentInParent<Rendering.Renderer.CvdModelRenderer>() == null).bounds;
                foreach (string end in new[] { "Upper", "Lower" })
                {
                    Transform arrow = model.Find("Climbable_Interaction_Indicator_" + end);
                    Assert.That(arrow, Is.Not.Null, $"chain {id} {end}");
                    float height = end == "Upper" ? bounds.max.y : bounds.min.y + 1f;
                    Assert.That(arrow.position.y, Is.EqualTo(height).Within(.001f), $"chain {id} {end}");
                    var local = model.InverseTransformPoint(arrow.position);
                    Assert.That(Mathf.Abs(local.x), Is.LessThan(.02f), $"chain {id} {end}");
                    Assert.That(Mathf.Abs(local.z), Is.LessThan(.25f), $"chain {id} {end}");
                }
                if (id != 7 && id != 8)
                    continue;

                int[] p = chain.ObjectInfo.Parameters;
                var fixture = new ClimbCameraFixture
                {
                    LowerTile = new Vector2Int(p[0], p[1]),
                    UpperTile = new Vector2Int(p[2], p[3]),
                };
                float lowerY = scene.GetTilemap().GetWorldPosition(fixture.LowerTile, 0).y;
                float upperY = scene.GetTilemap().GetWorldPosition(fixture.UpperTile, 0).y;
                foreach (bool up in new[] { true, false })
                {
                    PlaceActorForClimbCamera(fixture, up);
                    if (id == 8 && !up)
                    {
                        // The upper landing is outside interaction range. Start three
                        // walkable tiles closer to the chain, facing its upper arrow.
                        for (int step = 1; step <= 3; step++)
                        {
                            Vector2Int tile = fixture.UpperTile + Vector2Int.up * step;
                            Vector3 position = scene.GetTilemap().GetWorldPosition(tile, 0);
                            Assert.That(scene.GetTilemap().TryGetTile(position, 0, out var ground) && ground.IsWalkable(), Is.True);
                            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
                        }
                    }
                    yield return null;
                    if (id == 8)
                    {
                        string end = up ? "Lower" : "Upper";
                        Vector3 toward = model.Find("Climbable_Interaction_Indicator_" + end).position - player.Transform.Position;
                        toward.y = 0f;
                        player.Transform.Forward = toward.normalized;
                        Pal3.Instance.Execute(new PlayerInteractionRequest());
                        Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene), end);
                    }
                    else
                    {
                        Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(id));
                    }
                    string expected = GetExpectedClimbActionName(up);
                    yield return Wait(() => action.GetCurrentAction() == expected, "climbing the inclined chain");
                    float low = float.MaxValue;
                    float high = float.MinValue;
                    while (action.GetCurrentAction() == expected)
                    {
                        Assert.That(player.Transform.Position.y, Is.InRange(lowerY - .001f, upperY + .001f));
                        Vector3 feet = model.InverseTransformPoint(player.Transform.Position);
                        low = Mathf.Min(low, feet.y);
                        high = Mathf.Max(high, feet.y);
                        Assert.That(Mathf.Abs(feet.x), Is.LessThan(.05f));
                        Assert.That(feet.z, Is.InRange(.8f, 1.1f));
                        yield return null;
                    }
                    Assert.That(high - low, Is.GreaterThan((upperY - lowerY) * .9f), $"chain {id}");
                    yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "climb ends");
                    Assert.That(movement.GetTilePosition(), Is.EqualTo(up ? fixture.UpperTile : fixture.LowerTile));
                }
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator ClimbCameraActualClimbAllowsAllOrbitInputsBlocksGameplayControlsPreservesYawAndCaptures()
        {
#if PAL3
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var isolation = new Pal3SpecialIsolation();
#elif PAL3A
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var encounter = new GhostSpecialEncounterIsolation();
            using var errors = new GhostSpecialExceptionIsolation();
#endif
            var camera = Get<CameraManager>();
            var inputManager = Get<InputManager>();
            var actions = Get<PlayerInputActions>();
            var stateManager = Get<GameStateManager>();
            var playerManager = Get<PlayerActorManager>();
            var touchUi = Get<TouchControlUIManager>();
            var touchView = (FieldControlView)Field(touchUi, "_view");
            var roleCanvas = (Canvas)Field(touchView, "_roleCanvas");
            var menu = Get<MainMenu>();
            var worldMap = Get<WorldMapManager>();
            float previousCaptureDelta = Time.captureDeltaTime;

            using var devices = new ClimbCameraInputDevices();
            yield return null;

            try
            {
                GameScene ladderScene = SceneStorageLoad("m03", "1");
                IsolateCameraResumeFieldSampling(ladderScene);
                ClimbCameraFixture ladder = FindClimbCameraFixtureForM03(ladderScene);
                IGameEntity player = ladderScene.GetActorGameEntity(0);
                var actionController = player.GetComponent<ActorActionController>();

                if (camera.IsScreenFadedOut)
                    yield return camera.FadeForRest(fadeIn: true, out _);

                foreach (bool up in new[] { true, false })
                {
                    Time.captureDeltaTime = 1f / 120f;
                    PlaceActorForClimbCamera(ladder, up);
                    camera.ReturnToPlayer();
                    camera.SynchronizeAfterGameplayResume();
                    yield return null;

                    int actorIdBefore = playerManager.GetPlayerActorId();
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ladder.Object.ObjectInfo.Id));
                    string expectedClimbAction = GetExpectedClimbActionName(up);
                    yield return Wait(
                        () => string.Equals(actionController.GetCurrentAction(), expectedClimbAction, StringComparison.OrdinalIgnoreCase),
                        "actual climb reaches vertical action");

                    Assert.That(stateManager.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                    Assert.That(actions.Gameplay.enabled, Is.False, "Original Gameplay map must remain disabled during climb.");
                    Assert.That(actions.Cutscene.enabled, Is.True);
                    string[] enabledAssetMaps = actions.asset.actionMaps.Where(map => map.enabled).Select(map => map.name).ToArray();
                    Assert.That(enabledAssetMaps, Is.EqualTo(new[] { actions.Cutscene.Get().name }));
                    Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.True);
                    Assert.That(roleCanvas.enabled, Is.False, "Field menu HUD must stay hidden during climb.");
                    Assert.That(touchView.TouchVisible, Is.False, "Touch joystick/interaction overlay must stay hidden during climb.");
                    Assert.That(touchView.MenuButton.interactable, Is.False);

                    Vector3 anchorPosition = player.Transform.Position;
                    float yBefore = anchorPosition.y;

                    if (up)
                    {
                        // Keyboard A (clockwise) and D (counter-clockwise)
                        yield return AssertRealOrbitMovesYaw(camera,
                            () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.A)),
                            () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState()),
                            frames: 8,
                            expectedPositiveSign: true,
                            label: "keyboard A clockwise");

                        yield return AssertRealOrbitMovesYaw(camera,
                            () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.D)),
                            () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState()),
                            frames: 6,
                            expectedPositiveSign: false,
                            label: "keyboard D counter-clockwise");

                        // Gamepad right stick right & left
                        yield return AssertRealOrbitMovesYaw(camera,
                            () => InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState { rightStick = Vector2.right }),
                            () => InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState()),
                            frames: 8,
                            expectedPositiveSign: true,
                            label: "gamepad rightStick right");

                        yield return AssertRealOrbitMovesYaw(camera,
                            () => InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState { rightStick = Vector2.left }),
                            () => InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState()),
                            frames: 6,
                            expectedPositiveSign: false,
                            label: "gamepad rightStick left");

                        // Mouse scroll wheel
                        yield return AssertRealOrbitMovesYaw(camera,
                            () => InputSystem.QueueStateEvent(devices.Mouse, new MouseState { scroll = new Vector2(0f, 120f) }),
                            () => InputSystem.QueueStateEvent(devices.Mouse, new MouseState { scroll = Vector2.zero }),
                            frames: 4,
                            expectedPositiveSign: true,
                            label: "mouse scroll");

                        // Blocked gameplay controls must NOT move horizontally, interact, switch actor, or open menus
                        InputSystem.QueueStateEvent(devices.Keyboard,
                            new KeyboardState(Key.UpArrow, Key.Space, Key.Escape, Key.U, Key.M, Key.Tab));
                        InputSystem.QueueStateEvent(devices.Gamepad,
                            new GamepadState { leftStick = Vector2.up }
                                .WithButton(GamepadButton.South, true)
                                .WithButton(GamepadButton.Start, true)
                                .WithButton(GamepadButton.Select, true)
                                .WithButton(GamepadButton.RightShoulder, true));
                        InputSystem.QueueStateEvent(devices.Mouse,
                            new MouseState { position = new Vector2(Screen.width * .5f, Screen.height * .5f) }
                                .WithButton(MouseButton.Left, true)
                                .WithButton(MouseButton.Right, true));
                        yield return null;
                        yield return null;
                        devices.ResetAll();
                        yield return null;

                        Assert.That(stateManager.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                        Assert.That(menu.IsOpen, Is.False, "Menu must stay closed during climb.");
                        Assert.That(worldMap.IsVisible(), Is.False, "World map must stay closed during climb.");
                        Assert.That(playerManager.GetPlayerActorId(), Is.EqualTo(actorIdBefore),
                            "Role switching must stay disabled during climb.");
                        Assert.That(roleCanvas.enabled, Is.False);
                        Assert.That(touchView.TouchVisible, Is.False);

                        Vector3 afterBlockedInputs = player.Transform.Position;
                        Assert.That(afterBlockedInputs.y, Is.GreaterThan(yBefore + .05f),
                            "Protagonist must continue actual vertical ascent while orbiting.");
                        Assert.That(
                            Vector2.Distance(
                                new Vector2(anchorPosition.x, anchorPosition.z),
                                new Vector2(afterBlockedInputs.x, afterBlockedInputs.z)),
                            Is.LessThan(.01f),
                            "Manual movement inputs must not displace the protagonist horizontally off the climb.");
                    }
                    else
                    {
                        // Climb down leg: touch left-half blocked, right-half drag, multitouch drag, keyboard D
                        Vector2 leftStart = new(Screen.width * .25f, Screen.height * .5f);
                        Vector2 rightStart = new(Screen.width * .75f, Screen.height * .5f);

                        Vector3 beforeLeftDrag = GetCameraOffset(camera);
                        yield return DragTouchDuringClimb(devices.Touch, touchId: 1, leftStart, deltaX: 50f, frames: 3);
                        float leftDragDelta = SignedHorizontalAngleDelta(beforeLeftDrag, GetCameraOffset(camera));
                        Assert.That(Mathf.Abs(leftDragDelta), Is.LessThan(.05f),
                            "Left-half touch drag must not rotate the camera during climb.");

                        Vector3 beforeRightDrag = GetCameraOffset(camera);
                        yield return DragTouchDuringClimb(devices.Touch, touchId: 1, rightStart, deltaX: 40f, frames: 5);
                        float rightDragDelta = SignedHorizontalAngleDelta(beforeRightDrag, GetCameraOffset(camera));
                        Assert.That(Mathf.Abs(rightDragDelta), Is.GreaterThan(5f),
                            "Right-half touch drag (touch0) must rotate the camera during climb.");

                        Vector3 beforeMultiTouch = GetCameraOffset(camera);
                        yield return DragMultiTouchDuringClimb(devices.Touch, leftStart, rightStart, deltaX: 40f, frames: 5);
                        float multiTouchDelta = SignedHorizontalAngleDelta(beforeMultiTouch, GetCameraOffset(camera));
                        Assert.That(Mathf.Abs(multiTouchDelta), Is.GreaterThan(5f),
                            "Right-half second finger drag (touch1) while left finger holds must rotate the camera during climb.");

                        yield return AssertRealOrbitMovesYaw(camera,
                            () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.D)),
                            () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState()),
                            frames: 8,
                            expectedPositiveSign: false,
                            label: "climb-down keyboard D");

                        Assert.That(player.Transform.Position.y, Is.LessThan(yBefore - .02f),
                            "Protagonist must descend vertically while orbiting.");
                    }

                    Vector3 orbitedOffsetBeforeFinish = GetCameraOffset(camera);
                    Time.captureDeltaTime = previousCaptureDelta;
                    yield return Wait(() => stateManager.GetCurrentState() == GameState.Gameplay,
                        up ? "climb up completes back to Gameplay" : "climb down completes back to Gameplay");
                    yield return null;

                    Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False,
                        "Climb camera map must be disabled once climb finishes.");
                    Assert.That(actions.Gameplay.enabled, Is.True);
                    Assert.That(Vector3.Distance(player.Transform.Position, up ? ladder.UpperStanding : ladder.LowerStanding), Is.LessThan(.001f));
                    float postClimbYawDrift = Vector3.Angle(
                        Vector3.ProjectOnPlane(orbitedOffsetBeforeFinish, Vector3.up),
                        Vector3.ProjectOnPlane(GetCameraOffset(camera), Vector3.up));
                    Assert.That(postClimbYawDrift, Is.LessThan(.5f),
                        "Completed orbit yaw must persist after climb exits back to Gameplay.");
                }

#if PAL3A
                // Capture PAL3A actual m03/1 ladder climb at a clearly orbited new angle.
                Time.captureDeltaTime = 1f / 120f;
                PlaceActorForClimbCamera(ladder, up: true);
                camera.ReturnToPlayer();
                camera.SynchronizeAfterGameplayResume();
                yield return null;

                Vector3 ladderInitialOffset = GetCameraOffset(camera);
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ladder.Object.ObjectInfo.Id));
                string pal3AClimbAction = GetExpectedClimbActionName(up: true);
                yield return Wait(
                    () => string.Equals(actionController.GetCurrentAction(), pal3AClimbAction, StringComparison.OrdinalIgnoreCase),
                    "PAL3A capture climb enters vertical action");

                yield return AssertRealOrbitMovesYaw(camera,
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.A)),
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState()),
                    frames: 24,
                    expectedPositiveSign: true,
                    label: "PAL3A ladder capture angle");

                Assert.That(stateManager.GetCurrentState(), Is.EqualTo(GameState.Cutscene),
                    "PAL3A capture must occur during active climb.");
                Assert.That(string.Equals(actionController.GetCurrentAction(), pal3AClimbAction, StringComparison.OrdinalIgnoreCase),
                    Is.True, "PAL3A capture must show live climb pose.");
                Vector3 ladderOrbitedOffset = GetCameraOffset(camera);
                Assert.That(
                    Vector3.Angle(
                        Vector3.ProjectOnPlane(ladderInitialOffset, Vector3.up),
                        Vector3.ProjectOnPlane(ladderOrbitedOffset, Vector3.up)),
                    Is.GreaterThan(15f),
                    "PAL3A ladder capture must reflect a clearly orbited new angle.");

                foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1600, 900) })
                {
                    yield return CaptureClimbSceneFrame(size, $"F15-climb-ladder-{size.x}x{size.y}");
                }

                Time.captureDeltaTime = previousCaptureDelta;
                yield return Wait(() => stateManager.GetCurrentState() == GameState.Gameplay,
                    "PAL3A capture climb completes back to Gameplay");
                yield return null;
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);
#elif PAL3
                // Actual PAL3 m25/2 vine climb verification & after-only screenshots (ids 3/4/5, scriptId=0).
                Time.captureDeltaTime = 1f / 120f;
                GameScene vineScene = SceneStorageLoad("m25", "2");
                IsolateCameraResumeFieldSampling(vineScene);
                ClimbCameraFixture vine = FindPal3M25VineFixture(vineScene);
                IGameEntity vinePlayer = vineScene.GetActorGameEntity(0);
                var vineAction = vinePlayer.GetComponent<ActorActionController>();
                if (camera.IsScreenFadedOut)
                    yield return camera.FadeForRest(fadeIn: true, out _);

                PlaceActorForClimbCamera(vine, up: true);
                camera.ReturnToPlayer();
                camera.SynchronizeAfterGameplayResume();
                yield return null;

                Vector3 vineInitialOffset = GetCameraOffset(camera);
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(vine.Object.ObjectInfo.Id));
                yield return Wait(
                    () => string.Equals(vineAction.GetCurrentAction(), "c05", StringComparison.OrdinalIgnoreCase),
                    "PAL3 actual m25/2 vine reaches climb action");

                float vineStartY = vinePlayer.Transform.Position.y;
                yield return AssertRealOrbitMovesYaw(camera,
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.D)),
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState()),
                    frames: 30,
                    expectedPositiveSign: false,
                    label: "PAL3 m25/2 vine orbit");

                Assert.That(vinePlayer.Transform.Position.y, Is.GreaterThan(vineStartY + .1f),
                    "PAL3 m25/2 vine climb must visibly ascend while camera orbits.");
                Assert.That(stateManager.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(actions.Gameplay.enabled, Is.False);
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.True);

                Vector3 vineOrbitedOffset = GetCameraOffset(camera);
                Assert.That(
                    Vector3.Angle(
                        Vector3.ProjectOnPlane(vineInitialOffset, Vector3.up),
                        Vector3.ProjectOnPlane(vineOrbitedOffset, Vector3.up)),
                    Is.GreaterThan(20f),
                    "PAL3 m25/2 vine capture must reflect a clearly orbited new angle.");

                // Sample real wheel-controlled azimuths to retain a clear exterior view of the vine.
                for (int angle = 0; angle < 4; angle++)
                {
                    if (angle > 0)
                    {
                        yield return AssertRealOrbitMovesYaw(camera,
                            () => InputSystem.QueueStateEvent(devices.Mouse, new MouseState { scroll = new Vector2(0f, 120f) }),
                            () => InputSystem.QueueStateEvent(devices.Mouse, new MouseState()),
                            frames: 10,
                            expectedPositiveSign: true,
                            label: $"PAL3 vine capture wheel angle {angle}");
                    }
                    foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1600, 900) })
                    {
                        yield return CaptureClimbSceneFrame(size, $"F15-climb-vine-angle{angle}-{size.x}x{size.y}");
                    }
                }
                vineOrbitedOffset = GetCameraOffset(camera);

                // Restore normal frame pacing so tall vines finish promptly.
                Time.captureDeltaTime = previousCaptureDelta;
                yield return Wait(() => stateManager.GetCurrentState() == GameState.Gameplay,
                    "PAL3 m25/2 vine climb completes back to Gameplay");
                yield return null;

                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);
                Assert.That(Vector3.Distance(vinePlayer.Transform.Position, vine.UpperStanding), Is.LessThan(.001f));
                float vinePostYawDrift = Vector3.Angle(
                    Vector3.ProjectOnPlane(vineOrbitedOffset, Vector3.up),
                    Vector3.ProjectOnPlane(GetCameraOffset(camera), Vector3.up));
                Assert.That(vinePostYawDrift, Is.LessThan(.5f),
                    "PAL3 m25/2 vine orbited yaw must persist after climb completion.");
#endif
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                stateManager.TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator ClimbCameraPreservesOtherCutscenesLocksAndCleansUpOnInterruption()
        {
#if PAL3
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var isolation = new Pal3SpecialIsolation();
#elif PAL3A
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var encounter = new GhostSpecialEncounterIsolation();
            using var errors = new GhostSpecialExceptionIsolation();
#endif
            var camera = Get<CameraManager>();
            var inputManager = Get<InputManager>();
            var actions = Get<PlayerInputActions>();
            var stateManager = Get<GameStateManager>();
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            float previousCaptureDelta = Time.captureDeltaTime;

            using var devices = new ClimbCameraInputDevices();
            yield return null;

            try
            {
                Time.captureDeltaTime = 1f / 120f;
                GameScene scene = SceneStorageLoad("m03", "1");
                IsolateCameraResumeFieldSampling(scene);
                ClimbCameraFixture ladder = FindClimbCameraFixtureForM03(scene);
                IGameEntity player = scene.GetActorGameEntity(0);
                var actionController = player.GetComponent<ActorActionController>();

                // 1. Unrelated bare Cutscene must NOT allow camera orbit.
                PlaceActorForClimbCamera(ladder, up: true);
                stateManager.TryGoToState(GameState.Cutscene);
                yield return null;
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);
                Assert.That(actions.Gameplay.enabled, Is.False);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "unrelated cutscene");
                stateManager.TryGoToState(GameState.Gameplay);

                // 2. Scripted opcode 74 (ActorPerformClimbActionCommand) must stay blocked.
                PlaceActorForClimbCamera(ladder, up: true);
                stateManager.TryGoToState(GameState.Cutscene);
#if PAL3
                using (var script = new Pal3SpecialClimbScript(ladder.Object.ObjectInfo.Id))
#elif PAL3A
                using (var script = new GhostSpecialClimbScript(ladder.Object.ObjectInfo.Id, up: true))
#endif
                {
                    script.Poll();
                    string climbUpAction = GetExpectedClimbActionName(up: true);
                    yield return Wait(
                        () => string.Equals(actionController.GetCurrentAction(), climbUpAction, StringComparison.OrdinalIgnoreCase),
                        "scripted opcode74 reaches climb action");
                    Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False,
                        "Scripted opcode 74 climb must not acquire climb camera lease.");
                    yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "scripted opcode 74");
                    Time.captureDeltaTime = previousCaptureDelta;
                    yield return Wait(() => script.Complete, "scripted opcode 74 finishes");
                }
                stateManager.TryGoToState(GameState.Gameplay);

                // 3a. Debug + ManualView + stale-token guards during actual climb.
                Time.captureDeltaTime = 1f / 120f;
                PlaceActorForClimbCamera(ladder, up: true);
                camera.ReturnToPlayer();
                camera.SynchronizeAfterGameplayResume();
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ladder.Object.ObjectInfo.Id));
                string expectedClimbAction = GetExpectedClimbActionName(up: true);
                yield return Wait(
                    () => string.Equals(actionController.GetCurrentAction(), expectedClimbAction, StringComparison.OrdinalIgnoreCase),
                    "actual climb enters vertical phase for Debug/ManualView guards");
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.True);

                stateManager.EnterDebugState();
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False,
                    "Debug state must immediately disable climb camera map.");
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "Debug state during climb");
                stateManager.LeaveDebugState();
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.True,
                    "Leaving Debug state while still climbing must restore climb camera map.");
                yield return AssertRealOrbitMovesYaw(camera,
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.A)),
                    () => InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState()),
                    frames: 6,
                    expectedPositiveSign: true,
                    label: "post-Debug climb orbit resume");

                Action releaseManualView = camera.BeginManualView(CameraManager.HorizontalToVerticalFov(50f, 4f / 3f));
                try
                {
                    Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False,
                        "BeginManualView must disable climb camera map.");
                    yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "ManualView during climb");
                }
                finally
                {
                    releaseManualView();
                }
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.True);

                // Stale lease token cannot clobber the active climb lease.
                object activeLease = Field(camera, "_climbCameraLease");
                Assert.That(activeLease, Is.Not.Null);
                camera.EndClimbCameraOrbitLease(new object());
                Assert.That(Field(camera, "_climbCameraLease"), Is.SameAs(activeLease),
                    "Unrelated/stale lease token must not release the current climb lease.");

                Time.captureDeltaTime = previousCaptureDelta;
                yield return Wait(() => stateManager.GetCurrentState() == GameState.Gameplay,
                    "Debug/ManualView guard climb completes cleanly");
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);

                // 3b. Scripted focus, non-follow, non-rotatable indoor option, and PAL3A constraints during actual climb.
                Time.captureDeltaTime = 1f / 120f;
                PlaceActorForClimbCamera(ladder, up: true);
                camera.ReturnToPlayer();
                camera.SynchronizeAfterGameplayResume();
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ladder.Object.ObjectInfo.Id));
                yield return Wait(
                    () => string.Equals(actionController.GetCurrentAction(), expectedClimbAction, StringComparison.OrdinalIgnoreCase),
                    "actual climb enters vertical phase for camera lock guards");
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.True);

                Pal3.Instance.Execute(new CameraFocusOnPositionCommand(0f, 0f, 0f));
                yield return null;
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "CameraFocusOnPosition during climb");
                camera.ReturnToPlayer();
                yield return null;

                Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
                yield return null;
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "CameraFollowPlayer(0) during climb");
                Pal3.Instance.Execute(new CameraFollowPlayerCommand(1));
                yield return null;

                Pal3.Instance.Execute(new CameraSetDefaultTransformCommand(1));
                yield return null;
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "non-rotatable camera option 1 during climb");
                Pal3.Instance.Execute(new CameraSetDefaultTransformCommand(0));
                yield return null;

#if PAL3A
                Pal3.Instance.Execute(new CameraSetHorizontalDirectionCommand(0f, 0f, 100f, 0f));
                yield return null;
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "PAL3A HorizontalDirectionConstraint during climb");
                Pal3.Instance.Execute(new CameraResetHorizontalDirectionCommand());
                yield return null;

                Pal3.Instance.Execute(new CameraLockLegacyPositionCommand(0f, 100f, 0f));
                yield return null;
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "PAL3A legacy position lock during climb");
                Pal3.Instance.Execute(new CameraUnlockLegacyPositionCommand());
                yield return null;
#endif

                Time.captureDeltaTime = previousCaptureDelta;
                yield return Wait(() => stateManager.GetCurrentState() == GameState.Gameplay,
                    "camera lock guard climb completes cleanly");
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False);

                // 4. Synchronous cleanup on interrupted pending approach (ActorEnablePlayerControlCommand).
                Time.captureDeltaTime = 1f / 60f;
                PlaceActorForClimbCamera(ladder, up: true);
                clock.PauseRequested = () => true;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ladder.Object.ObjectInfo.Id));
                Assert.That(stateManager.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.True,
                    "Active approach must hold climb camera lease.");
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False,
                    "ActorEnablePlayerControlCommand must synchronously release climb camera lease.");
                Assert.That(Field(camera, "_climbCameraLease"), Is.Null);
                clock.PauseRequested = previousPause;
                yield return Wait(() => stateManager.TryGoToState(GameState.Gameplay),
                    "rebind-canceled approach releases interaction locker");
                stateManager.TryGoToState(GameState.Cutscene);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "post-rebind canceled approach");
                stateManager.TryGoToState(GameState.Gameplay);

                // 5. Synchronous cleanup on PlayerEnableInputCommand(0) during climb.
                PlaceActorForClimbCamera(ladder, up: true);
                clock.PauseRequested = () => true;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ladder.Object.ObjectInfo.Id));
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.True);
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False,
                    "PlayerEnableInputCommand(0) must synchronously revoke climb camera lease.");
                clock.PauseRequested = previousPause;
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "post-PlayerEnableInput(0)");
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                yield return Wait(() => stateManager.TryGoToState(GameState.Gameplay),
                    "input-disabled climb releases interaction locker");

                // 6. Synchronous cleanup on ResetGameStateCommand & scene leave during climb.
                PlaceActorForClimbCamera(ladder, up: true);
                clock.PauseRequested = () => true;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ladder.Object.ObjectInfo.Id));
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.True);
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(inputManager.IsClimbCameraOrbitMapEnabled, Is.False,
                    "ResetGameStateCommand must synchronously clear climb camera lease.");
                Assert.That(Field(camera, "_climbCameraLease"), Is.Null);
                clock.PauseRequested = previousPause;

#if PAL3
                SceneStorageLoad("q01", "b");
#elif PAL3A
                SceneStorageLoad("q01", "n04");
#endif
                stateManager.TryGoToState(GameState.Cutscene);
                yield return AssertRealOrbitBlocked(camera, devices.Keyboard, "post-reset new scene cutscene");
                stateManager.TryGoToState(GameState.Gameplay);
            }
            finally
            {
                clock.PauseRequested = previousPause;
                Time.captureDeltaTime = previousCaptureDelta;
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                if (stateManager.IsDebugging)
                    stateManager.LeaveDebugState();
                stateManager.TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [Test]
        public void ClimbCameraInputManagerDisposeBlocksLateClimbAndActionMapReenable()
        {
            PlayerInputActions actions = new();
            InputManager manager = new(actions);
            try
            {
                InputActionMap climbMap = (InputActionMap)Field(manager, "_climbCameraActionMap");
                Assert.That(actions.UI.enabled, Is.True);
                Assert.That(manager.IsClimbCameraOrbitMapEnabled, Is.False);
                Assert.That(climbMap.enabled, Is.False);

                // Ordinary input switching and climb camera activation work prior to Dispose.
                manager.SwitchCurrentActionMap(GameState.Cutscene);
                manager.SetClimbCameraOrbitRequested(true);
                Assert.That(actions.Cutscene.enabled, Is.True);
                Assert.That(actions.Gameplay.enabled, Is.False);
                Assert.That(manager.IsClimbCameraOrbitMapEnabled, Is.True);
                Assert.That(climbMap.enabled, Is.True);
                Assert.That(Field(climbMap, "m_State"), Is.Not.Null,
                    "Enabling the runtime climb camera map allocates its live InputActionState.");

                manager.SwitchCurrentActionMap(GameState.Gameplay);
                Assert.That(actions.Gameplay.enabled, Is.True);
                Assert.That(climbMap.enabled, Is.False);
                manager.SwitchCurrentActionMap(GameState.Cutscene);
                Assert.That(climbMap.enabled, Is.True);

                manager.Dispose();
                Assert.That(manager.IsClimbCameraOrbitMapEnabled, Is.False);
                Assert.That(climbMap.enabled, Is.False);
                Assert.That(Field(climbMap, "m_State"), Is.Null,
                    "Disposing InputManager must dispose the runtime climb camera InputActionState.");

                actions.Disable();

                // Late requests, state switches, disable calls, and repeated Dispose must stay terminal no-ops.
                manager.SetClimbCameraOrbitRequested(true);
                manager.SwitchCurrentActionMap(GameState.Cutscene);
                manager.SetClimbCameraOrbitRequested(true);
                manager.SwitchCurrentActionMap(GameState.Gameplay);
                manager.SwitchCurrentActionMap(GameState.Debug);
                manager.DisablePlayerInput();
                manager.SetClimbCameraOrbitRequested(true);
                manager.Dispose();

                Assert.That(manager.IsClimbCameraOrbitMapEnabled, Is.False);
                Assert.That(climbMap.enabled, Is.False,
                    "Late calls after InputManager.Dispose must not re-enable the runtime climb camera map.");
                Assert.That(Field(climbMap, "m_State"), Is.Null,
                    "Late calls after InputManager.Dispose must not reallocate unmanaged InputActionState.");
                Assert.That(actions.Cutscene.enabled, Is.False,
                    "Late SwitchCurrentActionMap after Dispose must not re-enable Cutscene actions.");
                Assert.That(actions.Gameplay.enabled, Is.False,
                    "Late SwitchCurrentActionMap after Dispose must not re-enable Gameplay actions.");
                Assert.That(actions.UI.enabled, Is.False);
                Assert.That(actions.Debug.enabled, Is.False);
            }
            finally
            {
                manager.Dispose();
                actions.Disable();
                actions.Dispose();
            }
        }

        private static string GetExpectedClimbActionName(bool up) =>
            ActorConstants.ActionToNameMap[up ? ActorActionType.Climb : ActorActionType.ClimbDown];

        private static Vector3 GetCameraOffset(CameraManager camera) =>
            (Vector3)Field(camera, "_cameraOffset");

        private static float SignedHorizontalAngleDelta(Vector3 before, Vector3 after) =>
            Vector3.SignedAngle(
                Vector3.ProjectOnPlane(before, Vector3.up),
                Vector3.ProjectOnPlane(after, Vector3.up),
                Vector3.up);

        private static ClimbCameraFixture FindClimbCameraFixtureForM03(GameScene scene)
        {
#if PAL3
            Pal3SpecialClimbGeometry data = Pal3SpecialClimbVector(scene);
            return new ClimbCameraFixture
            {
                Object = data.Object,
                LowerStanding = data.LowerStanding,
                UpperStanding = data.UpperStanding,
                LowerTile = data.LowerTile,
                UpperTile = data.UpperTile,
                LowerLayer = data.LowerLayer,
                UpperLayer = data.UpperLayer,
            };
#elif PAL3A
            GhostSpecialClimbGeometry data = GhostSpecialFindClimb(scene);
            return new ClimbCameraFixture
            {
                Object = data.Object,
                LowerStanding = data.LowerStanding,
                UpperStanding = data.UpperStanding,
                LowerTile = data.LowerTile,
                UpperTile = data.UpperTile,
                LowerLayer = data.LowerLayer,
                UpperLayer = data.UpperLayer,
            };
#endif
        }

#if PAL3
        private static ClimbCameraFixture FindPal3M25VineFixture(GameScene scene)
        {
            Tilemap map = scene.GetTilemap();
            ClimbCameraFixture fallback = null;
            foreach (ClimbableObject vine in scene.GetAllSceneObjects().Values
                         .OfType<ClimbableObject>()
                         .OrderBy(item => item.ObjectInfo.Id))
            {
                if (!vine.IsActivated || vine.ObjectInfo.ScriptId != ScriptConstants.InvalidScriptId)
                    continue;

                int[] p = vine.ObjectInfo.Parameters;
                int lowerLayer = 0;
                int upperLayer = p[4] == 1 ? 1 : 0;
                if (upperLayer >= map.GetLayerCount())
                    continue;

                Vector2Int fromTile = new(p[0], p[1]);
                Vector2Int toTile = new(p[2], p[3]);
                if (!map.TryGetTile(fromTile, lowerLayer, out var fromTileInfo) || !fromTileInfo.IsWalkable() ||
                    !map.TryGetTile(toTile, upperLayer, out var toTileInfo) || !toTileInfo.IsWalkable())
                    continue;

                Vector3 fromPos = map.GetWorldPosition(fromTile, lowerLayer);
                Vector3 toPos = map.GetWorldPosition(toTile, upperLayer);
                if (Mathf.Abs(fromPos.y - toPos.y) < 1f)
                    continue;

                bool fromIsLower = fromPos.y <= toPos.y;
                ClimbCameraFixture candidate = new()
                {
                    Object = vine,
                    LowerStanding = fromIsLower ? fromPos : toPos,
                    UpperStanding = fromIsLower ? toPos : fromPos,
                    LowerTile = fromIsLower ? fromTile : toTile,
                    UpperTile = fromIsLower ? toTile : fromTile,
                    LowerLayer = fromIsLower ? lowerLayer : upperLayer,
                    UpperLayer = fromIsLower ? upperLayer : lowerLayer,
                };
                if (lowerLayer == upperLayer || fromIsLower)
                    return candidate;
                fallback ??= candidate;
            }

            if (fallback != null)
                return fallback;

            Assert.Fail("PAL3 actual m25/2 must contain an active direct ClimbableObject vine (ids 3/4/5).");
            return null;
        }
#endif

        private static void PlaceActorForClimbCamera(ClimbCameraFixture data, bool up)
        {
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, up ? data.LowerLayer : data.UpperLayer));
#if PAL3A
            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 0f));
#endif
            Vector2Int tile = up ? data.LowerTile : data.UpperTile;
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
        }

        private static IEnumerator AssertRealOrbitMovesYaw(
            CameraManager camera,
            Action pressInput,
            Action releaseInput,
            int frames,
            bool expectedPositiveSign,
            string label)
        {
            Vector3 beforeOffset = GetCameraOffset(camera);
            Quaternion beforeRotation = camera.GetCameraTransform().Rotation;
            try
            {
                for (int frame = 0; frame < frames; frame++)
                {
                    pressInput();
                    yield return null;
                }
            }
            finally
            {
                releaseInput();
            }

            yield return null;

            Vector3 afterOffset = GetCameraOffset(camera);
            float signedDelta = SignedHorizontalAngleDelta(beforeOffset, afterOffset);
            float rotationDelta = Quaternion.Angle(beforeRotation, camera.GetCameraTransform().Rotation);
            Assert.That(Mathf.Abs(signedDelta), Is.GreaterThan(2f),
                $"{label}: expected camera orbit yaw change during climb, got {signedDelta:F3} deg.");
            Assert.That(signedDelta > 0f, Is.EqualTo(expectedPositiveSign),
                $"{label}: unexpected orbit direction ({signedDelta:F3} deg).");
            Assert.That(rotationDelta, Is.GreaterThan(2f),
                $"{label}: installed camera transform orientation must visibly change.");
        }

        private static IEnumerator AssertRealOrbitBlocked(CameraManager camera, Keyboard keyboard, string label)
        {
            Vector3 beforeOffset = GetCameraOffset(camera);
            try
            {
                for (int frame = 0; frame < 4; frame++)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.A));
                    yield return null;
                }
            }
            finally
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            }

            yield return null;

            float delta = Mathf.Abs(SignedHorizontalAngleDelta(beforeOffset, GetCameraOffset(camera)));
            Assert.That(delta, Is.LessThan(.05f), $"{label}: camera orbit must remain blocked (moved {delta:F3} deg).");
        }

        private static IEnumerator DragTouchDuringClimb(Touchscreen touch, int touchId, Vector2 start, float deltaX, int frames)
        {
            Vector2 current = start;
            try
            {
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = touchId,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = start,
                    startPosition = start,
                });
                yield return null;

                for (int frame = 0; frame < frames; frame++)
                {
                    current += new Vector2(deltaX, 0f);
                    InputSystem.QueueStateEvent(touch, new TouchState
                    {
                        touchId = touchId,
                        phase = UnityEngine.InputSystem.TouchPhase.Moved,
                        position = current,
                        startPosition = start,
                        delta = new Vector2(deltaX, 0f),
                    });
                    yield return null;
                }
            }
            finally
            {
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = touchId,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = current,
                    startPosition = start,
                    delta = Vector2.zero,
                });
            }

            yield return null;
        }

        private static IEnumerator DragMultiTouchDuringClimb(
            Touchscreen touch,
            Vector2 leftStart,
            Vector2 rightStart,
            float deltaX,
            int frames)
        {
            Vector2 rightCurrent = rightStart;
            try
            {
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 1,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = leftStart,
                    startPosition = leftStart,
                });
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 2,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = rightStart,
                    startPosition = rightStart,
                });
                yield return null;

                for (int frame = 0; frame < frames; frame++)
                {
                    rightCurrent += new Vector2(deltaX, 0f);
                    InputSystem.QueueStateEvent(touch, new TouchState
                    {
                        touchId = 1,
                        phase = UnityEngine.InputSystem.TouchPhase.Stationary,
                        position = leftStart,
                        startPosition = leftStart,
                        delta = Vector2.zero,
                    });
                    InputSystem.QueueStateEvent(touch, new TouchState
                    {
                        touchId = 2,
                        phase = UnityEngine.InputSystem.TouchPhase.Moved,
                        position = rightCurrent,
                        startPosition = rightStart,
                        delta = new Vector2(deltaX, 0f),
                    });
                    yield return null;
                }
            }
            finally
            {
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 2,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = rightCurrent,
                    startPosition = rightStart,
                    delta = Vector2.zero,
                });
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 1,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = leftStart,
                    startPosition = leftStart,
                    delta = Vector2.zero,
                });
            }

            yield return null;
        }

        private static IEnumerator CaptureClimbSceneFrame(Vector2Int size, string name)
        {
            Action restoreSize = SetRenderSize(size);
            Canvas menuCanvas = View().Viewport.GetComponentInParent<Canvas>();
            UnityEngine.Camera camera = UnityEngine.Camera.main;
            int previousMask = camera != null ? camera.cullingMask : 0;
            var overlayRestore = new List<(Canvas Canvas, RenderMode Mode, UnityEngine.Camera WorldCamera, float PlaneDistance)>();
            try
            {
                yield return WaitForRenderSize(size);
                Canvas.ForceUpdateCanvases();
                ServiceLocator.GetExisting<TouchControlUIManager>()?.Update();
                if (camera != null)
                {
                    foreach (Canvas canvas in UnityEngine.Object.FindObjectsByType<Canvas>(
                                 FindObjectsInactive.Exclude))
                    {
                        if (canvas == menuCanvas || !canvas.isActiveAndEnabled ||
                            canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                            continue;

                        overlayRestore.Add((canvas, canvas.renderMode, canvas.worldCamera, canvas.planeDistance));
                        canvas.renderMode = RenderMode.ScreenSpaceCamera;
                        canvas.worldCamera = camera;
                        canvas.planeDistance = Mathf.Max(1f, camera.nearClipPlane + .1f);
                        camera.cullingMask |= 1 << canvas.gameObject.layer;
                    }
                }

                Canvas.ForceUpdateCanvases();
                Capture(View(), name);
            }
            finally
            {
                for (int i = overlayRestore.Count - 1; i >= 0; i--)
                {
                    var saved = overlayRestore[i];
                    if (saved.Canvas != null)
                    {
                        saved.Canvas.renderMode = saved.Mode;
                        saved.Canvas.worldCamera = saved.WorldCamera;
                        saved.Canvas.planeDistance = saved.PlaneDistance;
                    }
                }

                if (camera != null)
                    camera.cullingMask = previousMask;
                Canvas.ForceUpdateCanvases();
                restoreSize();
            }
            yield return null;
            yield return null;
        }
    }
}
