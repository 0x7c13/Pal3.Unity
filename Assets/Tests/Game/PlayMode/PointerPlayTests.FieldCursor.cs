// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using GamePlay;
    using Input;
    using NUnit.Framework;
    using Scene;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;

    public sealed partial class PointerPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleLoadConsumesOnlyTheSecondMousePressOnTheSameSpot()
        {
            yield return BootAndEnter();
            var gameplay = Get<PlayerGamePlayManager>();
            var mouse = CreateTestDevice<Mouse>();
            try
            {
                Vector2 point = new(400, 300);
                gameplay.RememberLoadClick(mouse, point, 1);
                Assert.That(gameplay.ConsumeLoadDoubleClick(mouse, point + Vector2.one, 1.1), Is.True);
                Assert.That(gameplay.ConsumeLoadDoubleClick(mouse, point, 1.15), Is.False);
                gameplay.RememberLoadClick(mouse, point, 2);
                Assert.That(gameplay.ConsumeLoadDoubleClick(mouse, point + Vector2.right * 50, 2.1), Is.False);
                gameplay.RememberLoadClick(mouse, point, 3);
                Assert.That(gameplay.ConsumeLoadDoubleClick(mouse, point, 4), Is.False);
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator VirtualInvestigationUsesTheFarSideOfThePointerBox()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q08", "qn08");
            var target = scene.GetSceneObject(4);
            var tile = new Vector2Int(3, 11);
#elif PAL3A
            var scene = SceneStorageLoad("q07", "n04y");
            var target = scene.GetSceneObject(4);
            var tile = new Vector2Int(8, 15);
#endif
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
            var bounds = new Bounds(target.ObjectInfo.GameBoxBoundsMin.ToUnityPosition(), Vector3.zero);
            bounds.Encapsulate(target.ObjectInfo.GameBoxBoundsMax.ToUnityPosition());
            player.Transform.LookAt(new Vector3(bounds.center.x, player.Transform.Position.y, bounds.center.z));
            yield return null;
            Assert.That(PlayerGamePlayManager.PointerInteractionBounds(target), Is.EqualTo(bounds));
            Assert.That(target.GetRendererBounds(), Is.EqualTo(bounds));

            // Keep the exact same reach and facing while moving the box to the other floor.
            var original = target.ObjectInfo;
            var otherFloor = original;
            otherFloor.LayerIndex = (byte)(1 - original.LayerIndex);
            target.ObjectInfo = otherFloor;
            try
            {
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                // Q07/2004 can finish on the next update, so check the runner in this frame.
                Assert.That(Get<Script.ScriptManager>().CreateInteractionScriptWaiter(original.ScriptId), Is.Null);
            }
            finally
            {
                target.ObjectInfo = original;
            }

            Pal3.Instance.Execute(new PlayerInteractionRequest());
            for (int frame = 0; frame < 180; frame++)
            {
                if (Get<Script.ScriptManager>().CreateInteractionScriptWaiter(target.ObjectInfo.ScriptId) != null)
                    yield break;
                yield return null;
            }
            Assert.Fail("The interaction key did not start the investigation script.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator ForwardNpcTakesPriorityInsideVirtualInvestigationBox()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q08", "qn08");
            var tile = new Vector2Int(3, 11);
            const uint talk = 1306;
#elif PAL3A
            var scene = SceneStorageLoad("q07", "n04y");
            var tile = new Vector2Int(8, 15);
            const uint talk = 4026;
#endif
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
            var npc = scene.GetActorGameEntity(11);
            scene.GetActor(11).ChangeScriptId(talk);
            npc.GetComponent<ActorController>().IsActive = true;
            yield return null;

            var box = scene.GetSceneObject(4);
            var info = box.ObjectInfo;
            Vector3 center = player.GetComponent<ActorActionController>().GetRendererBounds().center;
            info.GameBoxBoundsMin = (center - Vector3.one).ToGameBoxPosition();
            info.GameBoxBoundsMax = (center + Vector3.one).ToGameBoxPosition();
            box.ObjectInfo = info;
            Assert.That(box.GetRendererBounds().Contains(center), Is.True);
            Assert.That(box.IsDirectlyInteractable(0f), Is.True);
            npc.Transform.Position = player.Transform.Position + Vector3.forward;
            player.Transform.Forward = Vector3.forward;
            Physics.SyncTransforms();
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            var scripts = Get<Script.ScriptManager>();
            Assert.That(scripts.CreateInteractionScriptWaiter(talk), Is.Not.Null);
            Assert.That(scripts.CreateInteractionScriptWaiter(info.ScriptId), Is.Null);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorTracksStationaryMouseWithoutStartingDialogue()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var cursor = Get<CursorManager>();
            var gameplay = Get<PlayerGamePlayManager>();
            Mouse mouse = CreateTestDevice<Mouse>();
            var actor = world.Scene.GetActor(world.NpcId);
            // Batch mode has no focused window. Supply the window state while retaining
            // the production mouse, UI raycast, world selection and cursor application.
            FieldCursor Sample(bool allowHover = true)
            {
                cursor.Update(gameplay, allowHover);
                return cursor.Current;
            }

            try
            {
                yield return null;
                Vector2 point = world.PointAtNpc();
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                yield return null;
                Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Talk));
                Assert.That(Sample(), Is.EqualTo(FieldCursor.Talk),
                    $"focus={Application.isFocused} visible={Cursor.visible} mouse={Mouse.current?.position.ReadValue()} point={point}");
                Assert.That(Sample(allowHover: false), Is.EqualTo(FieldCursor.Normal));
                Assert.That(Sample(), Is.EqualTo(FieldCursor.Talk));
                var pad = CreateTestDevice<Gamepad>();
                try
                {
                    cursor.Execute(new ActiveInputDeviceChangedNotification(pad));
                    Assert.That(Sample(), Is.EqualTo(FieldCursor.Normal));
                }
                finally
                {
                    cursor.Execute(new ActiveInputDeviceChangedNotification(mouse));
                    InputSystem.RemoveDevice(pad);
                }
                Assert.That(Sample(), Is.EqualTo(FieldCursor.Talk));
                Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
                Assert.That(world.Player.GetComponent<ActorMovementController>().IsMovementInProgress(), Is.False);
                actor.ChangeScriptId(ScriptConstants.InvalidScriptId);
                yield return null;
                Assert.That(Sample(), Is.EqualTo(FieldCursor.Normal));
                actor.ChangeScriptId(world.Script);
                yield return null;
                Assert.That(Sample(), Is.EqualTo(FieldCursor.Talk));
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                yield return null;
                Assert.That(Sample(), Is.EqualTo(FieldCursor.Normal));
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                yield return null;
                // Resuming gameplay restores camera follow. Frame the NPC under the
                // stationary mouse again before expecting the dialogue cursor.
                world.PutNpcBehindScreenPoint(point);
                Assert.That(Sample(), Is.EqualTo(FieldCursor.Talk));

                var controls = (FieldControlView)Field(Get<TouchControlUIManager>(), "_view");
                Vector2 ui = controls.MenuButton.Bounds.center;
                world.PutNpcBehindScreenPoint(ui);
                Assert.That(gameplay.GetFieldCursor(ui), Is.EqualTo(FieldCursor.Normal));
                AssertQaAudioMuted();
            }
            finally
            {
                actor.ChangeScriptId(world.Script);
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorPatrolWaitsForPlayerAndResumesAfterCancelAndDialogue()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            using var events = new NpcPointerEvents(world.Script, world.Speaker);
            var gameplay = Get<PlayerGamePlayManager>();
            var controller = world.Npc.GetComponent<ActorController>();
            var patrol = world.Npc.GetComponent<ActorMovementController>();
            var actor = controller.GetActor();
            // Give the real dialogue NPC an ordinary back-and-forth patrol.
            var behaviour = typeof(ActorController).GetField("_currentBehaviour", Members);
            behaviour.SetValue(controller, Core.Contract.Enums.ActorBehaviourType.PathFollow);
            actor.SetNoTurn(0);
            Vector3 start = world.Npc.Transform.Position;
            Vector3 direction = Vector3.Cross(Vector3.up, start - world.Player.Transform.Position).normalized;
            var mouse = CreateTestDevice<Mouse>();
            try
            {
                yield return null;
                foreach (bool cancel in new[] { true, false })
                {
                    patrol.CancelMovement();
                    world.Npc.Transform.Position = start;
                    patrol.SetupPath(new[] { start, start + direction * 10f }, Core.Contract.Enums.MovementMode.Walk,
                        Engine.Navigation.EndOfPathActionType.WaitAndReverse, ignoreObstacle: true);
                    Vector2 point = world.PointAtNpc();
                    Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Talk));
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                    yield return null;
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                    Assert.That(gameplay.IsApproachingNpcByPointer, Is.True);
                    Vector3 waiting = world.Npc.Transform.Position;
                    yield return null;
                    yield return null;
                    Assert.That(Vector3.Distance(world.Npc.Transform.Position, waiting), Is.LessThan(.001f),
                        "The selected patrol must wait at the point the player is walking to.");
                    if (cancel)
                    {
                        Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                        Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                        Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
                        Assert.That(events.MatchingDialogues, Is.Zero);
                    }
                    else
                    {
                        yield return Wait(() => events.MatchingDialogues > 0 || !gameplay.IsApproachingNpcByPointer,
                            "the player reaches the waiting patrol");
                        yield return NpcPointerFinishDialogue(events, 1);
                        Assert.That(events.MatchingDialogues, Is.Positive);
                    }
                    yield return Wait(() => Vector3.Distance(world.Npc.Transform.Position, waiting) > .1f,
                        "resume the same patrol route");
                    Assert.That(patrol.IsMovementInProgress(), Is.True);
                }
            }
            finally
            {
                behaviour.SetValue(controller, Core.Contract.Enums.ActorBehaviourType.None);
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoubleClickDoesNotRetargetOnRelease()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var gameplay = Get<PlayerGamePlayManager>();
            var input = Get<PlayerInputActions>().Gameplay;
            var mouse = CreateTestDevice<Mouse>();
            int doubles = 0;
            int presses = 0;
            object pending = null;
            void ObserveDouble(InputAction.CallbackContext _) => doubles++;

            void ObservePress(InputAction.CallbackContext _)
            {
                presses++;
                pending = Field(gameplay, "_pointerOwner");
            }

            input.OnTap.performed += ObservePress;
            input.OnDoubleTap.performed += ObserveDouble;
            try
            {
                Vector2 npc = world.PointAtNpc();
                Vector2 empty = npc + Vector2.right * (Screen.width * .16f);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = npc });
                yield return null;
                Assert.That(gameplay.GetFieldCursor(npc), Is.EqualTo(FieldCursor.Talk));
                Assert.That(gameplay.GetFieldCursor(empty), Is.EqualTo(FieldCursor.Normal));

                // Both presses are on the actor. Only the final release is over empty space.
                InputSystem.QueueStateEvent(mouse, new MouseState { position = npc, buttons = 1 });
                InputSystem.QueueStateEvent(mouse, new MouseState { position = npc });
                InputSystem.QueueStateEvent(mouse, new MouseState { position = npc, buttons = 1 });
                InputSystem.QueueStateEvent(mouse, new MouseState { position = empty });
                yield return null;

                Assert.That(presses, Is.EqualTo(2));
                Assert.That(doubles, Is.EqualTo(1));
                Assert.That(pending, Is.Not.Null);
                Assert.That(Field(gameplay, "_pointerOwner"), Is.SameAs(pending),
                    "Releasing a double click must not replace the approach selected on the second press.");
                AssertQaAudioMuted();
            }
            finally
            {
                input.OnTap.performed -= ObservePress;
                input.OnDoubleTap.performed -= ObserveDouble;
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorKeyReleasePreservesGroundWalk()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var mouse = CreateTestDevice<Mouse>();
            var keyboard = CreateTestDevice<Keyboard>();
            try
            {
                Vector3 destination = NpcPointerOwnershipGround(world);
                Vector2 point = world.FrameLeft(destination);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.UpArrow));
                yield return null;

                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;

                var movement = world.Player.GetComponent<ActorMovementController>();
                var action = world.Player.GetComponent<ActorActionController>();
                var player = world.Scene.GetActor(0);
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(action.GetCurrentAction(),
                    Is.EqualTo(player.GetMovementAction(Core.Contract.Enums.MovementMode.Walk)).IgnoreCase);

                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.UpArrow));
                yield return null;
                Assert.That(movement.IsMovementInProgress(), Is.False);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(action.GetCurrentAction(), Is.EqualTo(player.GetIdleAction()).IgnoreCase);
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorLoadReleaseCannotUpgradeTheNextGroundClickToRun()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var mouse = CreateTestDevice<Mouse>();
            try
            {
                Vector2 point = world.FrameLeft(NpcPointerOwnershipGround(world));
                Vector2 row = point + Vector2.right * 60f;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = row });
                yield return null;
                double time = Time.realtimeSinceStartupAsDouble;
                Get<PlayerGamePlayManager>().RememberLoadClick(mouse, row, time - .04);
                foreach (var position in new[] { row, point })
                {
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = position, buttons = 1 }, time);
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = position }, time + .01);
                    time += .02;
                }
                yield return null;
                var movement = world.Player.GetComponent<ActorMovementController>();
                var path = (Engine.Navigation.Path)Field(movement, "_currentPath");
                Assert.That(path.MovementMode, Is.EqualTo(Core.Contract.Enums.MovementMode.Walk));

                // The first real click must still start its own double click.
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 }, time);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point }, time + .01);
                yield return null;
                path = (Engine.Navigation.Path)Field(movement, "_currentPath");
                Assert.That(path.MovementMode, Is.EqualTo(Core.Contract.Enums.MovementMode.Run));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoubleClickRunsToPressedGround()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var mouse = CreateTestDevice<Mouse>();
            try
            {
                Vector3 destination = NpcPointerOwnershipGround(world);
                Vector2 point = world.FrameLeft(destination);
                yield return DoubleClickAndReleaseAway(mouse, point);
                var movement = world.Player.GetComponent<ActorMovementController>();
                var path = (Engine.Navigation.Path)Field(movement, "_currentPath");
                Assert.That(path.MovementMode, Is.EqualTo(Core.Contract.Enums.MovementMode.Run));
                Assert.That(Vector3.ProjectOnPlane(path.GetCurrentWayPoint() - destination, Vector3.up).magnitude, Is.LessThan(.8f));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorHoldFollowsCameraAndMouseUntilRelease()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var mouse = CreateTestDevice<Mouse>();
            var movement = world.Player.GetComponent<ActorMovementController>();
            try
            {
                var path = (Engine.Navigation.Path)Field(movement, "_currentPath");
                Vector3 start = world.Player.Transform.Position;
                Vector3 end = NpcPointerOwnershipGround(world);
                for (int presses = 1; presses <= 3; presses++)
                {
                    // Keep short runs from finishing and clearing the path before we inspect the mode.
                    movement.PauseMovement();
                    Vector2 point = world.FrameLeft(Vector3.Lerp(start, end, .5f));
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                    yield return null;
                    for (int click = 1; click < presses; click++)
                    {
                        InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                        InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                    }
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                    yield return null;
                    var mode = presses > 1 ? Core.Contract.Enums.MovementMode.Run : Core.Contract.Enums.MovementMode.Walk;
                    Assert.That(path.MovementMode, Is.EqualTo(mode));

                    // Same pixel, new ground under the cursor as the camera moves.
                    int version = movement.PathVersion;
                    world.FrameLeft(end);
                    yield return Wait(() => movement.PathVersion != version, "follow the camera without another click");
                    Assert.That(path.MovementMode, Is.EqualTo(mode));
                    movement.ResumeMovement();
                    yield return Wait(() => !movement.IsMovementInProgress(), "reach the new destination");
                    Assert.That(Vector3.Distance(world.Player.Transform.Position, end), Is.LessThan(.4f));

                    movement.PauseMovement();
                    Vector2 back = Camera.main.WorldToScreenPoint(start);
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = back, buttons = 1 });
                    yield return Wait(() => movement.IsMovementInProgress(), "turn back while still holding");
                    Assert.That(path.MovementMode, Is.EqualTo(mode));
                    movement.ResumeMovement();
                    yield return Wait(() => !movement.IsMovementInProgress(), "return to the starting point");
                    Assert.That(Vector3.Distance(world.Player.Transform.Position, start), Is.LessThan(.4f));

                    InputSystem.QueueStateEvent(mouse, new MouseState { position = back });
                    yield return null;
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                    yield return new WaitForSeconds(.25f);
                    Assert.That(Vector3.Distance(world.Player.Transform.Position, start), Is.LessThan(.4f));
                }
            }
            finally
            {
                movement.ResumeMovement();
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorHoldYieldsToScriptedMovementDuringGameplay()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var movement = world.Player.GetComponent<ActorMovementController>();
            var mouse = CreateTestDevice<Mouse>();
            try
            {
                Vector3 start = world.Player.Transform.Position;
                Vector3 end = NpcPointerOwnershipGround(world);
                Vector2 point = world.FrameLeft(Vector3.Lerp(start, end, .5f));
                movement.PauseMovement();
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
                Assert.That(movement.IsMovementInProgress(), Is.True);

                movement.Execute(new ActorStopActionAndStandCommand(0));
                world.FrameLeft(end);
                yield return new WaitForSeconds(.7f);
                Assert.That(movement.IsMovementInProgress(), Is.False, "A held mouse must yield to a scripted stop.");
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                point = world.FrameLeft(Vector3.Lerp(start, end, .5f));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
                Assert.That(movement.IsMovementInProgress(), Is.True);

                // Q05/2054 moves the player back before opening dialogue with input still enabled.
                Vector2Int tile = world.Scene.GetTilemap().GetTilePosition(end, 0);
                movement.Execute(new ActorMoveToCommand(0, tile.x, tile.y, 0));
                movement.PauseMovement();
                int version = movement.PathVersion;
                world.FrameLeft(start);
                yield return new WaitForSeconds(.7f);
                Assert.That(movement.PathVersion, Is.EqualTo(version));
                movement.ResumeMovement();
                yield return Wait(() => !movement.IsMovementInProgress(), "finish scripted movement");
                world.FrameLeft(Vector3.Lerp(start, end, .5f));
                yield return new WaitForSeconds(.25f);
                Assert.That(Vector3.Distance(world.Player.Transform.Position, end), Is.LessThan(.4f));
            }
            finally
            {
                movement.ResumeMovement();
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorHoldResumesAfterBlockerLeavesWithoutMovingMouse()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var movement = world.Player.GetComponent<ActorMovementController>();
            var mouse = CreateTestDevice<Mouse>();
            try
            {
                var destination = NpcPointerOwnershipGround(world);
                Vector2 point = world.FrameLeft(destination);
                movement.PauseMovement();
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
                Assert.That(movement.IsMovementInProgress(), Is.True);
                movement.ResumeMovement();

                var blocker = Engine.Core.Implementation.GameEntityFactory.Create("Temporary ground obstacle",
                    Get<SceneManager>().GetSceneRootGameEntity(), worldPositionStays: false);
                try
                {
                    var box = blocker.AddComponent<BoxCollider>();
                    box.size = new Vector3(.5f, 3f, .5f);
                    Vector3 start = world.Player.Transform.Position;
                    float radius = world.Player.GetComponent<ActorActionController>().GetCollider().radius;
                    blocker.Transform.Position = start + Vector3.up + (destination - start).normalized * (radius + .25f);
                    Physics.SyncTransforms();
                    Call(movement, "OnCollisionEnterGameEntity", blocker);
                    Call(movement, "OnUpdateGameEntity", .05f);
                    Assert.That(movement.IsMovementInProgress(), Is.False);
                }
                finally
                {
                    Call(movement, "OnCollisionExitGameEntity", blocker);
                    blocker.Destroy();
                    // The contact count stays the same when a nonblocking NPC takes its place.
                    Call(movement, "OnCollisionEnterGameEntity", world.Npc);
                }

                yield return new WaitForSeconds(1.5f);
                Assert.That(Vector3.Distance(world.Player.Transform.Position, destination), Is.LessThan(.4f));
                int version = movement.PathVersion;
                yield return new WaitForSeconds(.25f);
                Assert.That(movement.PathVersion, Is.EqualTo(version), "Do not restart a completed route.");
            }
            finally
            {
                Call(movement, "OnCollisionExitGameEntity", world.Npc);
                movement.ResumeMovement();
                InputSystem.RemoveDevice(mouse);
            }
        }

        private static IEnumerator DoubleClickAndReleaseAway(Mouse mouse, Vector2 point, Vector2? secondPress = null)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            InputSystem.QueueStateEvent(mouse, new MouseState { position = secondPress ?? point, buttons = 1 });
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point + Vector2.right * (Screen.width * .16f) });
            yield return null;
        }

        private static Vector2 FrameCursorObject(GameScene scene, int id)
        {
            Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
            Camera camera = Camera.main;
            Vector3 center = scene.GetSceneObject(id).GetRendererBounds().center;
            camera.transform.position = center + new Vector3(4, 12, -5);
            camera.transform.LookAt(center);
            return camera.WorldToScreenPoint(center);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorPortalUsesCurrentMousePositionAfterInputResumes()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var mouse = CreateTestDevice<Mouse>();
            var keyboard = CreateTestDevice<Keyboard>();
            try
            {
                Vector3 destination = NpcPointerOwnershipGround(world);
                Vector2 ground = world.FrameLeft(destination);
                var previous = new Vector2(Screen.width * .85f, Screen.height * .5f);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = previous });
                yield return null;
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = ground });
                yield return null;
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                yield return null;
                world.FrameLeft(destination);
#if !UNITY_EDITOR
                Vector3 start = world.Player.Transform.Position;
                Assert.That(Vector3.Distance(start, destination), Is.GreaterThan(1f));
#endif
                // No mouse motion between regaining control and pressing the button.
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftCtrl));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = ground, buttons = 2 });
                yield return null;
#if UNITY_EDITOR
                Assert.That(Vector3.Distance(world.Player.Transform.Position, destination), Is.LessThan(.8f));
#else
                Assert.That(Vector3.Distance(world.Player.Transform.Position, start), Is.LessThan(.1f));
#endif
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorPortalDoesNotPassThroughMenu()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var mouse = CreateTestDevice<Mouse>();
            var keyboard = CreateTestDevice<Keyboard>();
            try
            {
                var controls = (FieldControlView)Field(Get<TouchControlUIManager>(), "_view");
                Vector2 point = controls.MenuButton.Bounds.center;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                Vector3 start = world.Player.Transform.Position;
                Vector3 destination = NpcPointerOwnershipGround(world);
                Call(world, "FrameAt", destination, point);
                Assert.That((bool)Call(Get<PlayerGamePlayManager>(), "IsPointerOverUi", point), Is.True);
                Assert.That(Get<Engine.Services.IPhysicsManager>().TryCameraRaycastFromScreenPoint(point, out var hit), Is.True);
                Assert.That(Vector3.Distance(hit.hitPoint, destination), Is.LessThan(.8f));
                Assert.That(Vector3.Distance(start, destination), Is.GreaterThan(1f));

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftCtrl));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 2 });
                yield return null;
                Assert.That(Vector3.Distance(world.Player.Transform.Position, start), Is.LessThan(.1f));
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.RemoveDevice(mouse);
            }
        }

#if UNITY_EDITOR
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorPortalCancelsPendingApproach()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            var gameplay = Get<PlayerGamePlayManager>();
            var mouse = CreateTestDevice<Mouse>();
            var keyboard = CreateTestDevice<Keyboard>();
            try
            {
                yield return null;
                Vector3 destination = NpcPointerOwnershipGround(world);
                Vector2 ground = world.FrameLeft(destination);
                Vector2 npc = world.PointAtNpc();
                bool pending = false;
                void Reframe(InputAction.CallbackContext _)
                {
                    pending = gameplay.IsApproachingNpcByPointer;
                    world.FrameLeft(destination);
                }

                var tap = Get<PlayerInputActions>().Gameplay.OnTap;
                tap.performed += Reframe;
                try
                {
                    // Deliver both commands before any async path search can resume.
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = npc, buttons = 1 });
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = ground });
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftCtrl));
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = ground, buttons = 2 });
                    yield return null;
                }
                finally
                {
                    tap.performed -= Reframe;
                }
                Assert.That(pending, Is.True);
                Assert.That(Vector3.Distance(world.Player.Transform.Position, destination), Is.LessThan(.8f));
                Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
                yield return null;
                Assert.That(world.Player.GetComponent<ActorMovementController>().IsMovementInProgress(), Is.False);
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.RemoveDevice(mouse);
            }
        }

#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldCursorDoorStopsRunningBeforeTheOpeningAnimation()
        {
            yield return BootAndEnter();
#if PAL3
            yield return FieldCursorHoldStickThroughDoor("q03", "q03", 441, "n03");
#elif PAL3A
            yield return FieldCursorHoldStickThroughDoor("q01", "q01", 1003, "n02");
#endif
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldCursorDoorWaitsForScriptedOpeningBeforeTransfer()
        {
            yield return BootAndEnter();
            Pal3.Instance.Execute(new ScriptVarSetValueCommand(32768, 120100));
            // This door's script opens the model and waits another 0.2 seconds before loading.
            yield return FieldCursorHoldStickThroughDoor("q09", "d", 1023, "dn01");
        }
#endif

        private static IEnumerator FieldCursorHoldStickThroughDoor(string city, string room, int scriptId, string destination)
        {
            var scene = ObjectMovementLoad(city, room);
            var door = scene.GetAllSceneObjects().Values.OfType<Scene.SceneObjects.DoorObject>()
                .First(obj => obj.IsActivated && obj.ObjectInfo.ScriptId == scriptId);
            var action = FieldCursorRunIntoTrigger(scene, door);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            Assert.That(action.IsCurrentActionIdleAction(), Is.True, action.GetCurrentAction());
            var pad = CreateTestDevice<Gamepad>();
            try
            {
                var player = scene.GetActorGameEntity(0);
                Vector3 threshold = player.Transform.Position;
                float deadline = Time.realtimeSinceStartup + 15f;
                while (ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene))
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "door script transfers the player");
                    Assert.That(action.IsCurrentActionIdleAction(), Is.True, action.GetCurrentAction());
                    Assert.That(Vector3.Distance(player.Transform.Position, threshold), Is.LessThan(.001f));
#if PAL3A
                    Assert.That((bool)Call(Get<PlayerGamePlayManager>(), "CanAcceptPointerMovement"), Is.False,
                        "A new click must not restart movement while the door script waits.");
#endif
                    InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.up });
                    yield return null;
                }

                // Removing the device may itself cancel movement and mask a running arrival.
                var destinationScene = Get<SceneManager>().GetCurrentScene();
                Assert.That(destinationScene.GetSceneInfo().Is(city, destination), Is.True);
                var arrival = destinationScene.GetActorGameEntity(0).GetComponent<ActorActionController>();
                Assert.That(arrival.IsCurrentActionIdleAction(), Is.True, arrival.GetCurrentAction());
            }
            finally
            {
                InputSystem.RemoveDevice(pad);
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldCursorElevatorInterruptedDuringApproachReleasesOnlyItsOwnWalk()
        {
            yield return BootAndEnter();
            using var isolation = new Pal3SpecialIsolation();
            foreach (bool scripted in new[] { false, true })
            {
                var scene = ObjectMovementLoad("m15", "2");
                IsolateCameraResumeFieldSampling(scene);
                var lift = (Scene.SceneObjects.ElevatorObject)scene.GetSceneObject(8);
                if (!lift.IsActivated)
                    Pal3.Instance.Execute(new SceneActivateObjectCommand(8, 1));
                var action = FieldCursorRunIntoTrigger(scene, lift);
                Assert.That(action.GetCurrentAction(), Is.EqualTo(ActorConstants.ActionToNameMap[Core.Contract.Enums.ActorActionType.Walk]));
                Pal3.Instance.Execute(new SceneActivateObjectCommand(8, 0));
                if (scripted)
                    Pal3.Instance.Execute(new ActorPerformActionCommand(0, action.GetCurrentAction(), -1));

                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "lift releases control");
                Assert.That(action.IsCurrentActionIdleAction(), Is.EqualTo(!scripted));
                Assert.That(action.IsPerformingScriptAction, Is.EqualTo(scripted));
            }
        }

#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldCursorCutsceneStopsGroundTapButPreservesScriptedRun()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("q03", "q03");
#elif PAL3A
            var scene = ObjectMovementLoad("q01", "q01");
#endif
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var action = player.GetComponent<ActorActionController>();
            var states = Get<GameStateManager>();
            var goal = player.Transform.Position + Vector3.forward;
            Assert.That(movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
            {
                [0] = (goal, false),
            }, isDoubleTap: true), Is.True);
            Assert.That(movement.IsMovementInProgress(), Is.True);
            string run = action.GetCurrentAction();
            Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
            Assert.That(movement.IsMovementInProgress(), Is.False);
            Assert.That(action.IsCurrentActionIdleAction(), Is.True);

            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
            Pal3.Instance.Execute(new ActorPerformActionCommand(0, run, -1));
            Assert.That(action.IsPerformingScriptAction, Is.True);
            Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
            Assert.That(action.GetCurrentAction(), Is.EqualTo(run));
            Assert.That(action.IsPerformingScriptAction, Is.True);
        }

        private static ActorActionController FieldCursorRunIntoTrigger(GameScene scene, Scene.SceneObjects.SceneObject target)
        {
            var trigger = target.GetGameEntity().GetComponent<Scene.SceneObjects.Common.TilemapTriggerController>();
            var rect = target.ObjectInfo.TileMapTriggerRect;
            int layer = target.ObjectInfo.LayerIndex;
            int x = (rect.Left + rect.Right) / 2;
            int y = (rect.Top + rect.Bottom) / 2;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
            var action = scene.GetActorGameEntity(0).GetComponent<ActorActionController>();
            action.PerformAction(Core.Contract.Enums.ActorActionType.Run);
            Assert.That(action.IsCurrentActionIdleAction(), Is.False);

            // A held stick has no movement path and no release event before the interaction takes control.
            trigger.Init(rect, layer);
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(x, y, layer, movedByScript: false));
            Assert.That(trigger.WasTriggered, Is.True);
            return action;
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoorCanBeClickedWhileStandingOnItsTriggerAfterArrival()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("q01", "x");
            var arrival = new Vector2Int(236, 49);
            const string destination = "xn01";
#elif PAL3A
            var scene = ObjectMovementLoad("q01", "q01");
            var arrival = new Vector2Int(76, 256);
            const string destination = "n02";
#endif
            var door = scene.GetSceneObject(2);
            var trigger = door.GetGameEntity().GetComponent<Scene.SceneObjects.Common.TilemapTriggerController>();
            int entries = 0;
            trigger.OnPlayerActorEntered += (_, _) => entries++;
            // Simulate a scene arrival on the target tile while automatic re-entry is suppressed.
            trigger.Init(door.ObjectInfo.TileMapTriggerRect, door.ObjectInfo.LayerIndex,
                Engine.Services.GameTimeProvider.Instance.RealTimeSinceStartup + 1);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, arrival.x, arrival.y));
            Physics.SyncTransforms();
            yield return new WaitForSecondsRealtime(1.1f);
            Assert.That(entries, Is.Zero, "Standing still must not bounce the player back into the previous scene.");
            Assert.That(scene.GetActorGameEntity(0).GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(arrival));
            // Keep the gate closed until control is revoked, even on a slow test machine.
            trigger.Init(door.ObjectInfo.TileMapTriggerRect, door.ObjectInfo.LayerIndex,
                Engine.Services.GameTimeProvider.Instance.RealTimeSinceStartup + 30);
            var gameplay = Get<PlayerGamePlayManager>();
            yield return NpcPointerMouseClick(FrameCursorObject(scene, 2));
            Assert.That(entries, Is.Zero);
            Assert.That(gameplay.IsApproachingNpcByPointer, Is.True);
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            yield return null;
            trigger.Init(door.ObjectInfo.TileMapTriggerRect, door.ObjectInfo.LayerIndex);
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            yield return null;
            Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
            Assert.That(entries, Is.Zero, "A canceled click must not fire when the entry delay expires.");

            Vector2 point = FrameCursorObject(scene, 2);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
            yield return NpcPointerMouseClick(point);
            Assert.That(entries, Is.EqualTo(1), "Clicking the same tile must recheck the selected door exactly once.");
            yield return Wait(() => Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("q01", destination) == true,
                "same-tile click runs the real transfer script");
            Assert.That(entries, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoorRoutesAroundCornerAndTriggersTransfer()
        {
            return RunFieldCursorDoor(doubleClick: false);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoorDoubleClickRunsAndCanBeCancelled()
        {
            return RunFieldCursorDoor(doubleClick: true);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoorSecondPressOnMenuDoesNotAccelerate()
        {
            return RunFieldCursorDoor(doubleClick: true, menuPress: true);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoorUsesAnotherEntranceTileWhenAnActorBlocksTheFirst()
        {
            return RunFieldCursorDoor(doubleClick: false, occupyFirst: true);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoorLeavesAnOccupiedStartWithoutWalkingBackIntoAnActor()
        {
            return RunFieldCursorDoor(doubleClick: false, besideActor: true);
        }

        private IEnumerator RunFieldCursorDoor(bool doubleClick, bool menuPress = false, bool occupyFirst = false,
            bool besideActor = false)
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("q01", "x");
            var start = new Vector2Int(230, 58);
            const string destination = "xn01";
#elif PAL3A
            var scene = ObjectMovementLoad("q01", "q01");
            var start = new Vector2Int(83, 261);
            const string destination = "n02";
#endif
            var door = scene.GetSceneObject(2);
            var gameplay = Get<PlayerGamePlayManager>();
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, start.x, start.y));
            Physics.SyncTransforms();
            // The native door trigger ignores the first second after scene entry.
            yield return new WaitForSecondsRealtime(1.1f);
            if (occupyFirst || besideActor)
            {
#if PAL3
                var first = new Vector2Int(236, 49);
#elif PAL3A
                var first = new Vector2Int(76, 256);
#endif
                int layer = door.ObjectInfo.LayerIndex;
                var blocker = scene.GetAllActorGameEntities().Values.First(entity =>
                    entity.GetComponent<ActorController>().IsActive &&
                    entity.GetComponent<ActorController>().GetActor().Info.Type != Core.Contract.Enums.ActorType.MainActor &&
                    !entity.GetComponent<ActorActionController>().AllowsActorOverlap);
                var npc = blocker.GetComponent<ActorMovementController>();
                npc.CancelMovement();
                npc.SetNavLayer(layer);
                var player = scene.GetActorGameEntity(0);
                var capsule = player.GetComponent<ActorActionController>().GetCollider();
                if (besideActor)
                {
                    // The player is clear on the near edge but would collide if
                    // the route sent them back to the center before walking out.
                    var other = blocker.GetComponent<ActorActionController>().GetCollider();
                    Vector3 center = scene.GetTilemap().GetWorldPosition(start, layer);
                    player.Transform.Position = center - Vector3.forward * .25f;
                    Vector3 offset = other.transform.TransformVector(other.center);
                    offset.y = 0;
                    blocker.Transform.Position = center + Vector3.forward * (other.radius + capsule.radius - .18f) - offset;
                }
                else
                {
                    blocker.Transform.Position = scene.GetTilemap().GetWorldPosition(first + Vector2Int.up, layer);
                }
                Physics.SyncTransforms();
                Assert.That(scene.GetAllActiveActorBlockingTilePositions(layer, new[] { 0 }, capsule),
                    Does.Contain(besideActor ? start : first));
            }
            Vector2 point = FrameCursorObject(scene, 2);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
            Assert.That(movement.GetTilePosition(), Is.EqualTo(start));
            if (doubleClick)
            {
                var mouse = CreateTestDevice<Mouse>();
                try
                {
                    Vector2? secondPress = null;
                    if (menuPress)
                    {
                        var controls = (FieldControlView)Field(Get<TouchControlUIManager>(), "_view");
                        secondPress = controls.MenuButton.Bounds.center;
                        Assert.That((bool)Call(gameplay, "IsPointerOverUi", secondPress.Value), Is.True);
                    }
                    yield return DoubleClickAndReleaseAway(mouse, point, secondPress);
                    yield return Wait(() => movement.IsMovementInProgress(), "start the door route");
                    var action = scene.GetActorGameEntity(0).GetComponent<ActorActionController>();
                    var mode = menuPress ? Core.Contract.Enums.MovementMode.Walk : Core.Contract.Enums.MovementMode.Run;
                    Assert.That(action.GetCurrentAction(), Is.EqualTo(scene.GetActor(0).GetMovementAction(mode)).IgnoreCase);
                    Assert.That(gameplay.IsApproachingNpcByPointer, Is.True);
                    Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                    yield return null;
                    Assert.That(movement.IsMovementInProgress(), Is.False);
                    Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
                    Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                }
                finally
                {
                    InputSystem.RemoveDevice(mouse);
                }
                yield break;
            }

            yield return NpcPointerMouseClick(point);
            yield return Wait(() => !ReferenceEquals(scene, Get<SceneManager>().GetCurrentScene()) ||
                !gameplay.IsApproachingNpcByPointer && !movement.IsMovementInProgress(), "finish the door route");
            if (ReferenceEquals(scene, Get<SceneManager>().GetCurrentScene()))
            {
                var end = movement.GetTilePosition();
                Assert.That(door.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(end.x, end.y), Is.True,
                    $"Clicking the door must route around the wall, stopped at {end}.");
            }
            yield return Wait(() => Get<SceneManager>().GetCurrentScene() is { } next && !ReferenceEquals(scene, next),
                "the real door trigger runs the authored scene transfer");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q01", destination), Is.True);
            Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldPickupsCanBeTakenFromTheNearestAisle()
        {
            yield return BootAndEnter();
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            foreach (var (city, room, id, x, y, item) in new[]
            {
#if PAL3
                ("q05", "n14", 1, 6, 5, 6206),
                ("q05", "n14a", 2, 6, 5, 6212),
                ("q13", "n01a", 2, 5, 18, 6211),
                ("q10", "q10", 9, 116, 131, 6401),
#elif PAL3A
                ("q01", "n01", 2, 13, 4, 6341),
                ("q02", "hn05", 2, 11, 11, 6331),
                ("q09", "bn02b", 2, 24, 6, 6406),
                ("q04", "wnn08y", 4, 30, 9, 6422),
#endif
            })
            {
                var scene = SceneStorageLoad(city, room);
                var target = scene.GetSceneObject(id);
                var player = scene.GetActorGameEntity(0);
                Vector3 origin = target.GetGameEntity().Transform.Position;
                int before = inventory.GetQuantity(item);
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
                player.Transform.LookAt(new Vector3(origin.x, player.Transform.Position.y, origin.z));
                player.GetComponent<ActorActionController>().PerformAction("c01");
                Physics.SyncTransforms();
                yield return null;
                Assert.That(player.GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(new Vector2Int(x, y)));
                Assert.That(target.IsDirectlyInteractable(5.5f), Is.False);
#if PAL3A
                if (item == 6422)
                {
                    Assert.That(target.CanInteractNativeChest41FromPointer(scene, player), Is.True);
                    player.Transform.Position += Vector3.right * 2f;
                    Assert.That(target.CanInteractNativeChest41FromPointer(scene, player), Is.False);
                    player.Transform.Position -= Vector3.right * 2f;
                }
#endif
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return Native17WaitForRendered(() => !target.IsActivated, $"collect {item} in {city}/{room}");
                Assert.That(inventory.GetQuantity(item), Is.EqualTo(before + 1), room);
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldPickupPointerReachesTheConnectedAisleFromTheDoor()
        {
            yield return BootAndEnter();
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            foreach (var (city, room, id, x, y, item) in new[]
            {
                ("q09", "cn02b", 2, 16, 24, 6231),
                ("q16", "n02c", 2, 18, 15, 6202),
                ("q16", "n09", 4, 19, 35, 6230),
            })
            {
                var scene = SceneStorageLoad(city, room);
                var target = scene.GetSceneObject(id);
                int before = inventory.GetQuantity(item);
                FaceFieldObject(scene, id, x, y);
                yield return null;
                Vector2 point = FrameCursorObject(scene, id);
                Assert.That(Get<PlayerGamePlayManager>().GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
                yield return NpcPointerMouseClick(point);
                yield return Wait(() => !Get<PlayerGamePlayManager>().IsApproachingNpcByPointer, room);
                yield return null;
                Assert.That(target.IsActivated, Is.False, room);
                Assert.That(inventory.GetQuantity(item), Is.EqualTo(before + 1), room);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator HeavenGateGuardCanTalkBesideHisSpear()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q10", "q10");
            var player = scene.GetActorGameEntity(0);
            var guard = scene.GetActorGameEntity(11);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 92, 220));
            player.Transform.LookAt(guard.Transform.Position);
            yield return null;
            var controller = guard.GetComponent<ActorController>();
            var center = player.GetComponent<ActorActionController>().GetRendererBounds().center;
            Assert.That(controller.IsDirectlyInteractable(Vector3.Distance(center, controller.GetInteractionCenter())), Is.True);
            Assert.That(controller.IsDirectlyInteractable(4.1f), Is.False);
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(Get<Script.ScriptManager>().CreateInteractionScriptWaiter(1009), Is.Not.Null);
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator FieldInscriptionUsesTheVisibleBoxOnTheUpperPath()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m18", "2");
            var player = scene.GetActorGameEntity(0);
            var stone = scene.GetSceneObject(10);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 128, 464));
            Vector3 point = stone.GetRendererBounds().center;
            player.Transform.LookAt(new Vector3(point.x, player.Transform.Position.y, point.z));
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(Get<Script.ScriptManager>().CreateInteractionScriptWaiter(1301), Is.Not.Null);
        }
#endif

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator YuzhouJadeCupCanBeCollectedAtTheTableAfterTakingThePill()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q01", "bn07");
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            var cup = scene.GetSceneObject(3);
            var pill = scene.GetSceneObject(4);
            Assert.That(inventory.GetQuantity(6005), Is.Zero);
            Assert.That(pill.IsDirectlyInteractable(4.6f), Is.False);
            FaceFieldObject(scene, 4, 15, 12);
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => !pill.IsActivated, "take the nearby pill");
            Assert.That(cup.IsActivated, Is.True);

            FaceFieldObject(scene, 3, 21, 10);
            Assert.That(Get<PlayerGamePlayManager>().CanReachFieldObject(cup, 1), Is.False);
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => !cup.IsActivated, "take the jade cup from the right chair");
            Assert.That(inventory.GetQuantity(6005), Is.EqualTo(1));
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return null;
            Assert.That(inventory.GetQuantity(6005), Is.EqualTo(1));
            Assert.That(SceneStorageLoad("q01", "bn07").GetSceneObject(3).IsActivated, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator YuzhouJadeCupPointerApproachesFromAcrossTheRoom()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q01", "bn07");
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            var cup = scene.GetSceneObject(3);
            FaceFieldObject(scene, 3, 16, 17);
            yield return null;
            var player = scene.GetActorGameEntity(0);
            Vector3 start = player.Transform.Position;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return null;
            Assert.That(inventory.GetQuantity(6005), Is.Zero);
            Vector2 point = FrameCursorObject(scene, 3);
            Assert.That(Get<PlayerGamePlayManager>().GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
            yield return NpcPointerMouseClick(point);
            yield return Wait(() => !cup.IsActivated, "click the hidden cup and approach the table");
            Assert.That(Vector3.Distance(start, player.Transform.Position), Is.GreaterThan(1f));
            Assert.That(inventory.GetQuantity(6005), Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(4).IsActivated, Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorSluiceOnlyRespondsFromTheUpperBank()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m01", "1");
            var gameplay = Get<PlayerGamePlayManager>();
            var sluice = scene.GetSceneObject(9);
            var water = scene.GetSceneObject(30);
            foreach (var lower in new[] { new Vector2Int(182, 158), new Vector2Int(183, 159) })
            {
                FaceFieldObject(scene, 9, lower.x, lower.y);
                yield return null;
                Vector2 point = FrameCursorObject(scene, 9);
                Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Normal), $"Lower bank {lower}");
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)point);
                Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.False);
                Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
                Assert.That(water.IsActivated, Is.True);
                Assert.That(sluice.ObjectInfo.Times, Is.EqualTo(1));
            }

            FaceFieldObject(scene, 9, 190, 159);
            yield return null;
            Vector2 upper = FrameCursorObject(scene, 9);
            Assert.That(gameplay.GetFieldCursor(upper), Is.EqualTo(FieldCursor.Check));
            yield return NpcPointerMouseClick(upper);
            yield return Wait(() => !water.IsActivated, "upper-bank click runs water release script 500");
            Assert.That(sluice.ObjectInfo.Times, Is.Zero);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorSkipsAnActiveRareChestWithThreeRecordedFailures()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m02", "1");
            var chest = scene.GetSceneObject(35);
            var states = Get<State.SceneStateManager>();
            var gameplay = Get<PlayerGamePlayManager>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, chest.ObjectInfo.LayerIndex));
            yield return null;
            Vector2 point = FrameCursorObject(scene, 35);
            states.SetRareChestFailures(scene.GetSceneInfo(), 35, 2);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));

            // An archive can retain the model independently of its attempt counter.
            states.SetRareChestFailures(scene.GetSceneInfo(), 35, 3);
            Assert.That(chest.IsActivated, Is.True);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Normal));
            typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)point);
            Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.False);
            Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoorRearmsOnlyAfterLeavingItsTrigger()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("q01", "x");
            var door = scene.GetSceneObject(2);
            // Keep the actual door and animation but suppress its scene transfer.
            var info = door.ObjectInfo;
            info.ScriptId = ScriptConstants.InvalidScriptId;
            door.ObjectInfo = info;
            var trigger = door.GetGameEntity().GetComponent<Scene.SceneObjects.Common.TilemapTriggerController>();
            var gameplay = Get<PlayerGamePlayManager>();
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 230, 58));
            yield return null;
            // The animation moves the visible leaves away from the authored hit box.
            // Sample the same ray before entry, while latched and after leaving.
            Vector2 point = FrameCursorObject(scene, 2);
            var camera = Camera.main;
            var position = camera.transform.position;
            var rotation = camera.transform.rotation;
            FieldCursor SampleDoor()
            {
                Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
                camera.transform.SetPositionAndRotation(position, rotation);
                return gameplay.GetFieldCursor(point);
            }

            Assert.That(SampleDoor(), Is.EqualTo(FieldCursor.Check), "door before entry");
            trigger.Init(info.TileMapTriggerRect, info.LayerIndex);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 236, 49));
            yield return Wait(() => trigger.WasTriggered && NaturalOpeningCanControl() &&
                !(bool)Field(door, "_isInteractionInProgress"), "finish a door interaction without a scene transfer");
            Assert.That(SampleDoor(), Is.EqualTo(FieldCursor.Normal), "door while still on its trigger");

            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 230, 58));
            yield return Wait(() => !trigger.WasTriggered, "leaving the trigger rearms the door");
            Assert.That(SampleDoor(), Is.EqualTo(FieldCursor.Check), "door after leaving");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoorFindsAnEntranceWhenTheFirstIsIsolated()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("q11", "q11");
            var map = scene.GetTilemap();
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            var gameplay = Get<PlayerGamePlayManager>();
            int layer = scene.GetSceneObject(8).ObjectInfo.LayerIndex;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 79, 298));
            yield return new WaitForSecondsRealtime(1.1f);

            // Block the narrow diagonal into the preferred cell, leaving the
            // cell itself clear and the east side of the doorway reachable.
            var blocker = scene.GetActorGameEntity(14);
            var npc = blocker.GetComponent<ActorMovementController>();
            npc.CancelMovement();
            npc.SetNavLayer(layer);
            blocker.Transform.Position = map.GetWorldPosition(new Vector2Int(72, 300), layer);
            Physics.SyncTransforms();
            var capsule = scene.GetActorGameEntity(0).GetComponent<ActorActionController>().GetCollider();
            var obstacles = scene.GetAllActiveActorBlockingTilePositions(layer, new[] { 0 }, capsule);
            var snapshot = map.CapturePointerMap(layer, obstacles);
            var first = new Vector2Int(72, 303);
            var start = movement.GetTilePosition();
            Assert.That(obstacles.Contains(first), Is.False);
            Assert.That(snapshot.FindPointerRoute(start, first, layer, obstacles, default), Is.Empty);
            Assert.That(snapshot.FindPointerRoute(start, new Vector2Int(74, 301), layer, obstacles, default), Is.Not.Empty);

            var point = FrameCursorObject(scene, 8);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
            yield return NpcPointerMouseClick(point);
            yield return Wait(() => !ReferenceEquals(scene, Get<SceneManager>().GetCurrentScene()) ||
                !gameplay.IsApproachingNpcByPointer && !movement.IsMovementInProgress(), "finish the door route");
            if (ReferenceEquals(scene, Get<SceneManager>().GetCurrentScene()))
                Assert.That(movement.GetTilePosition(), Is.Not.EqualTo(start));
            yield return Wait(() => Get<SceneManager>().GetCurrentScene() is { } next && !ReferenceEquals(scene, next),
                "enter through the reachable side of the doorway");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q11", "n06c"), Is.True);
            Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDoorWithoutWalkableTriggerDoesNotConsumeClick()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("q08", "q08f");
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 127, 401));
            yield return null;
            var gameplay = Get<PlayerGamePlayManager>();
            var point = FrameCursorObject(scene, 8);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Normal));
            typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)point);
            Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorOpensChestOnActualFloor()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m11", "2");
            var chest = scene.GetSceneObject(64);
            Assert.That(chest.ObjectInfo.LayerIndex, Is.EqualTo(1));
            FaceFieldObject(scene, 64, 258, 82);
            yield return null;
            Assert.That(scene.GetActorGameEntity(0).GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.Zero);
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            int before = inventory.GetQuantity(84111);
            var point = FrameCursorObject(scene, 64);
            Assert.That(Get<PlayerGamePlayManager>().GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
            yield return NpcPointerMouseClick(point);
            yield return Wait(() => !chest.IsActivated, "open the real layer-zero chest");
            Assert.That(inventory.GetQuantity(84111), Is.EqualTo(before + 1));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorInvestigatesOnActualFloor()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("q08", "q08f");
            Assert.That(scene.GetSceneObject(19).ObjectInfo.LayerIndex, Is.Zero);
            FaceFieldObject(scene, 19, 127, 401, 1);
            yield return null;
            Assert.That(scene.GetActorGameEntity(0).GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.EqualTo(1));
            var point = FrameCursorObject(scene, 19);
            Assert.That(Get<PlayerGamePlayManager>().GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorKeepsBoxTopWalkable()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m24", "3");
            var box = scene.GetSceneObject(15).GetGameEntity();
            var platform = box.GetComponent<Scene.SceneObjects.Common.StandingPlatformController>();
            var player = scene.GetActorGameEntity(0);
            yield return null;
            var gameplay = Get<PlayerGamePlayManager>();
            var point = FrameCursorObject(scene, 15);
            Vector3 ground = box.Transform.Position + 4f * Vector3.left;
            player.Transform.Position = ground;
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
            player.Transform.Position = new Vector3(ground.x, platform.GetPlatformHeight(), ground.z);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Normal),
                "At deck height the player walks on the box instead of pushing it.");
            typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)point);
            Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.False);
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorOpensSaveMenuOnActualFloor()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m11", "4");
            var point = scene.GetSceneObject(30);
            Assert.That(point.ObjectInfo.LayerIndex, Is.Zero);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 85, 227));
            Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
            yield return null;
            var camera = Camera.main;
            Vector3 center = point.GetGameEntity().Transform.Position + Vector3.up * .4f;
            camera.transform.position = center + new Vector3(6, 7, -9);
            camera.transform.LookAt(center);
            Vector2 screen = camera.WorldToScreenPoint(center);
            var gameplay = Get<PlayerGamePlayManager>();
            Assert.That(gameplay.GetFieldCursor(screen), Is.EqualTo(FieldCursor.Check));
            yield return NpcPointerMouseClick(screen);
            yield return Wait(() => !gameplay.IsApproachingSavingPoint, "finish the upper-floor approach");
            Assert.That(Get<UI.MainMenu>().IsOpen, Is.True);
            Assert.That(Get<State.SaveManager>().SystemMenuAllowsSave, Is.True);
            Assert.That(point.ObjectInfo.LayerIndex, Is.Zero);
            Get<UI.MainMenu>().CloseServiceMenu();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorChecksTheFrontOfTheRareChest()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var world = new RareChestWorldScope();
            var scene = ObjectMovementLoad("m09", "1");
            var chest = scene.GetSceneObject(11);
            Assert.That(chest.UsesNativeChest && chest.IsActivated, Is.True);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(1, chest.ObjectInfo.LayerIndex));
            Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
            var camera = Camera.main;
            Vector3 center = chest.GetRendererBounds().center;
            camera.transform.position = center + new Vector3(6, 7, -9);
            camera.transform.LookAt(center);
            Vector2 point = camera.WorldToScreenPoint(center);
            var gameplay = Get<PlayerGamePlayManager>();
            var player = scene.GetActorGameEntity(1);
            // A real height step separates the two sides of the M09/1 chest.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(1, 293, 277));
            Assert.That(chest.TryFindNativeChestApproach(scene, player, out _), Is.False);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Normal));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(1, 278, 277));
            Assert.That(chest.TryFindNativeChestApproach(scene, player, out _), Is.True);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
            Assert.That(chest.HasNativeChestAction, Is.False);
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorApproachesLiftSwitchAcrossTheDeck() => RunFieldCursorLift(false);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDescendsFromCarriedSwitchTile() => RunFieldCursorLift(true);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorApproachesLiftSwitchFromCorridor() => RunFieldCursorLift(false, fromCorridor: true);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDescendsFromLiftRim() => RunFieldCursorLift(true, atRim: true);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorDescendsAfterRestoringLegacyLiftRim() =>
            RunFieldCursorLift(true, atRim: true, restoreLegacyRim: true);

        private IEnumerator RunFieldCursorLift(bool descendBesideSwitch, bool fromCorridor = false, bool atRim = false,
            bool restoreLegacyRim = false)
        {
            yield return BootAndEnter();
            using var storage = restoreLegacyRim ? new SceneStorageSlotScope() : null;
            var scene = ObjectMovementLoad("m11", "4");
            var rider = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
            var movement = rider.GetComponent<ActorMovementController>();
            var deck = scene.GetSceneObject(8).GetGameEntity().GetComponent<Scene.SceneObjects.Common.StandingPlatformController>();
            var carried = scene.GetSceneObject(14);
            var gameplay = Get<PlayerGamePlayManager>();
            foreach (int layer in new[] { 0, 1 })
            {
                Vector3 start = scene.GetTilemap().GetWorldPosition(new Vector2Int(320, 278), layer);
                start.y = deck.GetPlatformHeight();
                if (fromCorridor && layer == 1)
                    start = scene.GetTilemap().GetWorldPosition(new Vector2Int(307, 274), layer);
                bool besideSwitch = descendBesideSwitch && layer == 1;
                if (besideSwitch)
                {
                    // Approach from the side, as the switch blocks the direct path.
                    var end = atRim ? new Vector2Int(316, 262) : new Vector2Int(318, 265);
                    foreach (var tile in new[] { new Vector2Int(316, 273), new Vector2Int(316, 265), end })
                    {
                        var goal = scene.GetTilemap().GetWorldPosition(tile, layer);
                        for (int i = 0; i < 55; i++)
                        {
                            goal.y = movement.GetWorldPosition().y;
                            if (Vector3.Distance(goal, movement.GetWorldPosition()) < .01f)
                                break;
                            movement.MoveTowards(goal, Core.Contract.Enums.MovementMode.Walk, false, .125f, 1f);
                            Physics.SyncTransforms();
                            yield return new WaitForFixedUpdate();
                        }
                    }
                    var map = Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
                    var at = movement.GetTilePosition();
                    if (atRim)
                    {
                        // The old padded trigger reaches row 262 over the shaft.
                        // Walk towards it but operate the switch from the last supported row.
                        Assert.That(deck.AllowsStandingAt(scene.GetTilemap().GetWorldPosition(end, layer), layer), Is.False);
                        Assert.That(deck.AllowsStandingAt(movement.GetWorldPosition(), layer), Is.True);
                        Assert.That(map.TryGetObjectOwnerId(layer, end.x, end.y, out _), Is.False);
                        Assert.That(at, Is.EqualTo(new Vector2Int(316, 263)));
                    }
                    else
                    {
                        Assert.That(at, Is.EqualTo(end));
                    }
                    Assert.That(map.TryGetObjectOwnerId(layer, at.x, at.y, out int owner), Is.True);
                    Assert.That(owner, Is.EqualTo(atRim ? 8 : 14));

                    if (restoreLegacyRim)
                    {
                        // Earlier versions let the player save in the unsupported part of row 262.
                        Vector3 old = scene.GetTilemap().GetWorldPosition(end, layer);
                        old.y = deck.GetPlatformHeight();
                        old.z += .18f;
                        Assert.That(deck.ContainsStandingPoint(old), Is.True);
                        Assert.That(deck.AllowsStandingAt(old, layer), Is.False);
                        var saves = Get<SaveManager>();
                        var slots = (SaveSlotStore)Field(saves, "_slots");
                        var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                        var actor = snapshot.Actors[snapshot.Player];
                        actor.X = old.x;
                        actor.Y = old.y;
                        actor.Z = old.z;
                        Assert.That(slots.Write(99, snapshot, s => (bool)Call(saves, "ValidateSnapshot", s)), Is.True);
                        Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
                        yield return Wait(() => !saves.IsRestoring, "legacy lift edge restore");

                        scene = Get<SceneManager>().GetCurrentScene();
                        rider = scene.GetActorGameEntity(snapshot.Player);
                        movement = rider.GetComponent<ActorMovementController>();
                        deck = scene.GetSceneObject(8).GetGameEntity().GetComponent<Scene.SceneObjects.Common.StandingPlatformController>();
                        carried = scene.GetSceneObject(14);
                        Assert.That(movement.GetTilePosition(), Is.EqualTo(at));
                        Assert.That(deck.AllowsStandingAt(rider.Transform.Position, layer), Is.True);
                        Assert.That(rider.Transform.Position.x, Is.EqualTo(old.x).Within(.001f));
                    }
                }
                else
                {
                    rider.Transform.Position = start;
                }
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return null;
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(layer));
                Assert.That(carried.ObjectInfo.LayerIndex, Is.EqualTo(layer));
                Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
                var camera = Camera.main;
                Vector3 center = carried.GetRendererBounds().center;
                camera.transform.position = center + new Vector3(6, 7, -9);
                camera.transform.LookAt(center);
                Vector2 point = new(Screen.width * .3f, Screen.height * .5f);
                float depth = camera.WorldToScreenPoint(center).z;
                camera.transform.position += center - camera.ScreenToWorldPoint(new Vector3(point.x, point.y, depth));
                Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
                yield return NpcPointerMouseClick(point);
                yield return Wait(() => !gameplay.IsApproachingNpcByPointer, "finish the approach on the lift");
                if (!besideSwitch)
                    Assert.That(Vector3.ProjectOnPlane(rider.Transform.Position - start, Vector3.up).magnitude, Is.GreaterThan(.3f));
                yield return Wait(() => carried.ObjectInfo.LayerIndex != layer &&
                    Get<State.GameStateManager>().GetCurrentState() == State.GameState.Gameplay, "operate the carried switch");
                yield return new WaitForFixedUpdate();
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1 - layer));
                Assert.That(deck.LayerIndex, Is.EqualTo(1 - layer));
                Assert.That(rider.Transform.Position.y, Is.EqualTo(deck.GetPlatformHeight()).Within(.05f));
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorChecksSwitchWithoutActivatingIt()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("m01", "1");
            var source = scene.GetSceneObject(9);
            FaceFieldObject(scene, 9, 190, 159);
            yield return null;
            Vector3 center = source.GetRendererBounds().center;
#elif PAL3A
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            var scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 10);
            ThreePhasePositionPlayer(scene, source);
            Assert.That(source.TryGetNativeRawBox(out var box), Is.True);
            var rotation = new Core.Primitives.GameBoxVector3(source.ObjectInfo.GameBoxXRotation,
                source.ObjectInfo.GameBoxYRotation, source.ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
            Vector3 center = source.ScriptMovementPosition + rotation *
                new Core.Primitives.GameBoxVector3(box.Transform.m03, box.Transform.m13, box.Transform.m23).ToUnityPosition();
#endif
            var camera = Camera.main;
            camera.transform.position = center + new Vector3(6, 7, -9);
            camera.transform.LookAt(center);
            Vector2 point = camera.WorldToScreenPoint(center);
            var before = source.ObjectInfo;
            Assert.That(Get<PlayerGamePlayManager>().GetFieldCursor(point), Is.EqualTo(FieldCursor.Check));
            Assert.That(source.ObjectInfo.Times, Is.EqualTo(before.Times));
            Assert.That(source.ObjectInfo.SwitchState, Is.EqualTo(before.SwitchState));
#if PAL3A
            Assert.That(source.HasNativeThreePhaseActions, Is.False);
#endif
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorClickApproachesAndCollectsThePointedItem()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("m01", "1");
            var item = scene.GetSceneObject(16);
#elif PAL3A
            var scene = ObjectMovementLoad("m03", "1");
            var item = scene.GetSceneObject(38);
#endif
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            int id = item.ObjectInfo.Parameters[0];
            int before = inventory.GetQuantity(id);
            int layer = item.ObjectInfo.LayerIndex;
            var map = scene.GetTilemap();
            Vector3 target = item.GetRendererBounds().center;
            var tile = map.GetTilePosition(target, layer);
            var player = scene.GetActorGameEntity(0);
            bool found = false;
            for (int x = -12; x <= 12 && !found; x++)
            {
                for (int y = -12; y <= 12; y++)
                {
                    Vector2Int start = tile + new Vector2Int(x, y);
                    if (!map.TryGetTile(start, layer, out var nav) || nav.DistanceToNearestObstacle <= 1 || nav.IsObstacle ||
                        !SavingPointInteractionRules.IsStraightLineClear(start, tile,
                            (a, b) => map.TryGetTile(new Vector2Int(a, b), layer, out var floor) && floor.IsWalkable()))
                        continue;
                    var position = map.GetWorldPosition(start, layer);
                    if (Vector3.Distance(position, target) is < 6f or > 9f)
                        continue;
                    player.Transform.Position = position;
                    found = true;
                    break;
                }
            }
            Assert.That(found, Is.True);
            Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
            yield return null;
            var camera = Camera.main;
            camera.transform.position = target + new Vector3(6, 7, -9);
            camera.transform.LookAt(target);
            Vector2 screen = camera.WorldToScreenPoint(target);
            var gameplay = Get<PlayerGamePlayManager>();
            Assert.That(gameplay.GetFieldCursor(screen), Is.EqualTo(FieldCursor.Check));
            Vector3 origin = player.Transform.Position;
            Assert.That(item.IsActivated, Is.True);
            yield return NpcPointerMouseClick(screen);
            yield return Wait(() => !item.IsActivated, "pointer approaches the actual SCN pickup");
            Assert.That(Vector3.Distance(origin, player.Transform.Position), Is.GreaterThan(.3f));
            Assert.That(inventory.GetQuantity(id), Is.EqualTo(before + 1));
            yield return null;
            Assert.That(gameplay.GetFieldCursor(screen), Is.EqualTo(FieldCursor.Normal));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldCursorUsesPersistentTexturesAndChecksTheSavingPointWithoutMoving()
        {
            yield return BootAndEnter();
            var cursor = Get<CursorManager>();
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene);
            yield return null;
            foreach (string name in new[] { "_normal", "_talk", "_check" })
            {
                var texture = (Texture2D)((ITexture2D)Field(cursor, name)).NativeObject;
                Assert.That(texture != null && texture.isReadable && texture.width == 32 && texture.height == 32, Is.True, name);
            }
            var camera = Camera.main;
            Vector3 target = point.GetGameEntity().Transform.Position + Vector3.up * .4f;
            camera.transform.position = target + new Vector3(6, 7, -9);
            camera.transform.LookAt(target);
            Vector2 screen = camera.WorldToScreenPoint(target);
            var gameplay = Get<PlayerGamePlayManager>();
            Assert.That(gameplay.GetFieldCursor(screen), Is.EqualTo(FieldCursor.Check));
            Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
            Vector3 before = player.Transform.Position;
            player.Transform.Position = before + Vector3.right * 40f;
            Assert.That(gameplay.GetFieldCursor(screen), Is.EqualTo(FieldCursor.Normal), "Outside the native save selection range");
            player.Transform.Position = before;
            Assert.That(player.GetComponent<ActorMovementController>().IsMovementInProgress(), Is.False);
            AssertQaAudioMuted();
        }
    }
}
