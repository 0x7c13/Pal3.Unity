// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Data;
    using GamePlay;
    using Input;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;

    public sealed partial class PointerPlayTests : PlayTestBase
    {
        private sealed class NpcPointerOwnershipScripts : IDisposable, ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private readonly uint _script;
            internal int Completions;

            internal NpcPointerOwnershipScripts(uint script)
            {
                _script = script;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (command.ScriptType == PalScriptType.Scene && command.ScriptId == _script)
                    Completions++;
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        [UnityTest, Category("LocalGameData"), Timeout(360000)]
        public IEnumerator NpcWorldPointerPendingApproachYieldsToGroundKeyboardAndReset()
        {
            foreach (string interruption in new[] { "ground", "keyboard", "reset" })
            {
                yield return BootAndEnter();
                yield return NpcPointerLoadScene();
                using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
                using var events = new NpcPointerEvents(world.Script, world.Speaker);
                using var scripts = new NpcPointerOwnershipScripts(world.Script);
                var gameplay = Get<PlayerGamePlayManager>();
                yield return NpcPointerOwnershipPressNpc(world);
                Assert.That(gameplay.IsApproachingNpcByPointer, Is.True,
                    "Observe the owned NPC path one frame after Mouse down, before a low-FPS fixture can arrive.");
                Assert.That(events.Taps, Is.EqualTo(1));
                Assert.That(events.MatchingDialogues, Is.Zero);
                Assert.That(events.Runner, Is.Null);
                Assert.That(events.FacingRequests, Is.Zero);
                Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
                Debug.Log("NPC pointer ownership actual pending: " + interruption + ", player=" +
                    world.Player.Transform.Position + ", npc=" + world.Npc.Transform.Position);

                if (interruption == "reset")
                {
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                    Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
                    Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null,
                        "A genuine global Reset disposes the scene; do not re-enable disposed fixture actors.");
                    yield return NpcPointerOwnershipObserveNoLateDialogue(gameplay, events, scripts);
                    AssertQaAudioMuted();
                    continue;
                }

                if (interruption == "keyboard")
                {
                    Vector3 start = world.Player.Transform.Position;
                    Vector3 destination = NpcPointerOwnershipGround(world);
                    Vector3 direction = Vector3.ProjectOnPlane(destination - start, Vector3.up);
                    var camera = Get<global::Pal3.Game.Camera.CameraManager>().GetCameraTransform();
                    float forward = Vector3.Dot(direction, Vector3.ProjectOnPlane(camera.Forward, Vector3.up).normalized);
                    float right = Vector3.Dot(direction, Vector3.ProjectOnPlane(camera.Right, Vector3.up).normalized);
                    Key key = Mathf.Abs(forward) >= Mathf.Abs(right)
                        ? forward >= 0 ? Key.UpArrow : Key.DownArrow
                        : right >= 0 ? Key.RightArrow : Key.LeftArrow;
                    Keyboard keyboard = NaturalOpeningKeyboard();
                    try
                    {
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                        yield return null;
                        yield return null;
                        Assert.That(Get<PlayerInputActions>().Gameplay.Movement.ReadValue<Vector2>().sqrMagnitude, Is.GreaterThan(.1f));
                        yield return Wait(() => !gameplay.IsApproachingNpcByPointer &&
                            Vector3.ProjectOnPlane(world.Player.Transform.Position - start, Vector3.up).magnitude > .15f,
                            "nonzero real keyboard cancels only the old NPC approach and moves the player");
                        Vector3 continued = world.Player.Transform.Position;
                        yield return new WaitForSecondsRealtime(.2f);
                        Assert.That(Vector3.ProjectOnPlane(world.Player.Transform.Position - continued, Vector3.up).magnitude,
                            Is.GreaterThan(.05f), "The old approach completion must not cancel the new held keyboard movement.");
                    }
                    finally
                    {
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    }
                    yield return null;
                }
                else
                {
                    Vector3 start = world.Player.Transform.Position;
                    Vector3 destination = NpcPointerOwnershipGround(world);
                    Vector2 groundPoint = world.FrameLeft(destination);
                    NpcPointerOwnershipAssertNoActorRay(world.Scene, groundPoint);
                    NpcPointerAssertNoFacingUi(groundPoint);
                    int previousTaps = events.Taps;
                    yield return NpcPointerOwnershipGroundClick(groundPoint);
                    yield return Wait(() => events.Taps == previousTaps + 1 && !gameplay.IsApproachingNpcByPointer &&
                        Vector3.ProjectOnPlane(world.Player.Transform.Position - start, Vector3.up).magnitude > .3f,
                        "new ground click replaces the old NPC approach without losing its movement: " + interruption);
                    yield return Wait(() => !world.Player.GetComponent<ActorMovementController>().IsMovementInProgress() &&
                        Vector3.ProjectOnPlane(world.Player.Transform.Position - destination, Vector3.up).magnitude <= .8f,
                        "new movement completes after the old NPC owner is canceled: " + interruption);
                }
                yield return NpcPointerOwnershipObserveNoLateDialogue(gameplay, events, scripts);
                Assert.That(NaturalOpeningCanControl(), Is.True);
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world.Scene));
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NpcWorldPointerInactiveTargetReactivationDoesNotReviveTheOldApproach()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            using var events = new NpcPointerEvents(world.Script, world.Speaker);
            using var scripts = new NpcPointerOwnershipScripts(world.Script);
            var gameplay = Get<PlayerGamePlayManager>();
            yield return NpcPointerOwnershipPressNpc(world);
            Assert.That(gameplay.IsApproachingNpcByPointer, Is.True);
            Assert.That(events.Taps, Is.EqualTo(1));
            Assert.That(events.MatchingDialogues, Is.Zero);
            Pal3.Instance.Execute(new ActorActivateCommand(world.NpcId, 0));
            yield return null;
            Assert.That(world.Npc.GetComponent<ActorController>().IsActive, Is.False);
            Assert.That(gameplay.IsApproachingNpcByPointer, Is.False,
                "A genuine inactive target cancels its pending intent during the next ordinary update.");
            Pal3.Instance.Execute(new ActorActivateCommand(world.NpcId, 1));
            Assert.That(world.Npc.GetComponent<ActorController>().IsActive, Is.True);
            Vector3 start = world.Player.Transform.Position;
            Vector3 destination = NpcPointerOwnershipGround(world);
            Vector2 point = world.FrameLeft(destination);
            NpcPointerOwnershipAssertNoActorRay(world.Scene, point);
            NpcPointerAssertNoFacingUi(point);
            yield return NpcPointerOwnershipGroundClick(point);
            yield return Wait(() => events.Taps == 2 && !gameplay.IsApproachingNpcByPointer &&
                Vector3.ProjectOnPlane(world.Player.Transform.Position - start, Vector3.up).magnitude > .3f,
                "a fresh ground click remains usable after the genuine target is reactivated");
            yield return Wait(() => !world.Player.GetComponent<ActorMovementController>().IsMovementInProgress() &&
                Vector3.ProjectOnPlane(world.Player.Transform.Position - destination, Vector3.up).magnitude <= .8f,
                "the retired NPC intention must not stop the new ground movement");
            yield return NpcPointerOwnershipObserveNoLateDialogue(gameplay, events, scripts);
            Assert.That(NaturalOpeningCanControl(), Is.True);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world.Scene));
            AssertQaAudioMuted();
        }

        private static IEnumerator NpcPointerOwnershipPressNpc(NpcPointerWorld world)
        {
            Vector2 point = world.PointAtNpc();
            NpcPointerAssertNoFacingUi(point);
            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.native)
                mouse = CreateTestDevice<Mouse>();
            try
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point + Vector2.one * 2 });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
            }
            finally
            {
                // Queue release without waiting another frame; the caller immediately installs its cancellation input.
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            }
        }

        private static IEnumerator NpcPointerOwnershipGroundClick(Vector2 point)
        {
            Mouse mouse = Mouse.current;
            Assert.That(mouse, Is.Not.Null);
            Assert.That(mouse.native, Is.False);
            try
            {
                // The release of the preceding NPC press and this exact move are consumed together.
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
            }
            finally
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            }
            yield return null;
        }

        private static Vector3 NpcPointerOwnershipGround(NpcPointerWorld world)
        {
            Vector2Int away = new(Math.Sign(world.PlayerTile.x - world.NpcTile.x), Math.Sign(world.PlayerTile.y - world.NpcTile.y));
            Vector2Int goal = world.PlayerTile + away * 4;
            Tilemap map = world.Scene.GetTilemap();
            Assert.That(map.TryGetTile(goal, 0, out var tile) && tile.IsWalkable(), Is.True);
            var movement = world.Player.GetComponent<ActorMovementController>();
            Vector2Int[] path = map.FindPathToTilePositionThreadSafe(movement.GetTilePosition(), goal, 0,
                world.Scene.GetAllActiveActorBlockingTilePositions(0, new[] { 0 }), requireReachable: true);
            Assert.That(path, Is.Not.Empty, "Use the real reachable ground after the actual approach has started.");
            Assert.That(path.Any(step => NpcPointerInsideTrigger(world.Scene, step)), Is.False);
            return map.GetWorldPosition(goal, 0);
        }

        private static void NpcPointerOwnershipAssertNoActorRay(GameScene scene, Vector2 point)
        {
            Ray ray = Get<global::Pal3.Game.Camera.CameraManager>().GetScreenPointRay(point);
            var geometry = new NativeActorInteractionGeometry(Get<GameResourceProvider>());
            foreach (var actor in scene.GetAllActorGameEntities().Where(item => item.Key != 0 && item.Key != 5 &&
                item.Value.GetComponent<ActorController>().IsActive))
            {
                if (geometry.TryGetBounds(scene.GetActor(actor.Key), actor.Value.GetComponent<ActorActionController>(),
                    initial: false, out var bounds))
                    Assert.That(NativeActorInteractionGeometry.RayHits(bounds, actor.Value.Transform.Position, ray), Is.False,
                        "The replacement must be a ground click, not a click on actor " + actor.Key);
            }
        }

        private static IEnumerator NpcPointerOwnershipObserveNoLateDialogue(PlayerGamePlayManager gameplay,
            NpcPointerEvents events, NpcPointerOwnershipScripts scripts)
        {
            float until = Time.realtimeSinceStartup + 1f;
            int frames = 0;
            do
            {
                yield return null;
                frames++;
                Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
                Assert.That(events.MatchingDialogues, Is.Zero, "A canceled or ineligible pointer owner must never call the old NPC script.");
                Assert.That(events.Runner, Is.Null);
                Assert.That(events.FacingRequests, Is.Zero);
                Assert.That(scripts.Completions, Is.Zero,
                    "A late empty target script is still wrong, even when Reset has made its story condition false.");
                Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
            }
            while (frames < 3 || Time.realtimeSinceStartup < until);
        }
    }
}
