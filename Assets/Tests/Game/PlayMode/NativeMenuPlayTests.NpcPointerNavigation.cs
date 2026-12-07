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
    using Core.DataReader.Nav;
    using Core.Primitives;
    using Engine.Services;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using UI;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NpcWorldPointerRightMouseReleaseApproachesWithoutFacingRequest()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            using var events = new NpcPointerEvents(world.Script, world.Speaker, world.NpcId);
            Vector3 start = world.Player.Transform.Position;
            float range = world.Scene.GetActor(world.NpcId).GetInteractionMaxDistance();
            Assert.That(Vector3.Distance(start, world.Npc.Transform.Position), Is.GreaterThan(range + 1));
            // Controlled camera framing preserves the actual actors and NAV. Only Mouse input starts interaction.
            Vector2 point = new(Screen.width * .7f, Screen.height * .5f);
            world.PutNpcBehindScreenPoint(point);
            yield return NpcPointerNavigationActivateMouse(point);
            var view = (FieldControlView)Field(Get<TouchControlUIManager>(), "_view");
            Assert.That(view.TouchVisible, Is.False,
                "Actual Mouse activity hides the touch regions before a right-half world click.");
            NpcPointerAssertNoFacingUi(point);
            yield return NpcPointerMouseClick(point);
            Assert.That(events.Taps, Is.EqualTo(1));
            Assert.That(events.FacingRequests, Is.Zero,
                "Full Mouse release must not become a right-half touch facing request and cancel the approach.");
            yield return Wait(() => events.MatchingDialogues > 0 && NpcPointerDialogueVisible(world.Speaker),
                "right-half real Mouse approaches and starts the original NPC dialogue");
            Assert.That(events.Runner, Is.Not.Null);
            Assert.That(events.LastWorldPoint.HasValue, Is.True);
            Assert.That(Vector2.Distance(events.LastWorldPoint.Value, point), Is.LessThan(.01f));
            Assert.That(events.AdmissionDistance.HasValue, Is.True);
            Assert.That(events.AdmissionLimit, Is.EqualTo(range));
            Assert.That(events.AdmissionDistance.Value, Is.LessThanOrEqualTo(range),
                "Use actual talk admission before Stop/LookAt changes renderer bounds.");
            Assert.That(events.AdmissionAction,
                Is.EqualTo(world.Scene.GetActor(0).GetIdleAction()).IgnoreCase);
            Assert.That(Vector3.ProjectOnPlane(events.AdmissionPosition - start, Vector3.up).magnitude,
                Is.GreaterThan(.3f), "The distant NPC must be reached through actual movement.");
            yield return NpcPointerFinishDialogue(events, 1);
            Assert.That(events.FacingRequests, Is.Zero);
            Assert.That(events.Taps, Is.EqualTo(1));
            Assert.That(Get<PlayerGamePlayManager>().IsApproachingNpcByPointer, Is.False);
            AssertQaAudioMuted();
        }

        [Test]
        public void NpcWorldPointerStrictNavigationRejectsDisconnectedAndCornerOnlyTargets()
        {
            // Independent miniature NAVs exercise the production planner, never replace a live scene map.
            Vector2Int from = new(1, 2);
            Vector2Int counter = new(5, 2);
            Tilemap counterMap = NpcPointerNavigationMap(7, 5, (x, y) => x != counter.x || y != counter.y);
            Vector3 target = counterMap.GetWorldPosition(counter, 0);
            Vector2Int[] path = NpcPointerApproachPath.FindPath(counterMap, 0, from, target, .61f,
                new HashSet<Vector2Int>());
            Assert.That(path, Is.Not.Empty,
                "An unwalkable counter containing the NPC still permits a reachable adjacent shore within range.");
            Vector2Int endpoint = path[^1];
            Assert.That(endpoint, Is.Not.EqualTo(counter));
            Assert.That(counterMap.TryGetTile(endpoint, 0, out var endTile) && endTile.IsWalkable(), Is.True);
            Assert.That(Vector3.Distance(counterMap.GetWorldPosition(endpoint, 0), target), Is.LessThanOrEqualTo(.61f));
            Assert.That(path.All(tile => counterMap.TryGetTile(tile, 0, out var data) && data.IsWalkable()), Is.True);

            Tilemap wall = NpcPointerNavigationMap(7, 5, (x, _) => x != 3);
            Assert.That(NpcPointerApproachPath.FindPath(wall, 0, from, wall.GetWorldPosition(counter, 0), .3f,
                new HashSet<Vector2Int>()), Is.Empty,
                "The entire reachable bank is outside range; do not return an unreachable or nearest fallback path.");

            Vector2Int cornerStart = Vector2Int.zero;
            Vector2Int cornerTarget = Vector2Int.one;
            Tilemap corner = NpcPointerNavigationMap(3, 3, (x, y) => x == 0 && y == 0 || x == 1 && y == 1);
            Assert.That(NpcPointerApproachPath.FindPath(corner, 0, cornerStart,
                corner.GetWorldPosition(cornerTarget, 0), .1f, new HashSet<Vector2Int>()), Is.Empty,
                "A diagonal-only connection through two blocked cardinal sides is not a strict reachable path.");
            Tilemap opened = NpcPointerNavigationMap(3, 3, (x, y) => x <= 1 && y <= 1);
            Vector2Int[] reachable = NpcPointerApproachPath.FindPath(opened, 0, cornerStart,
                opened.GetWorldPosition(cornerTarget, 0), .1f, new HashSet<Vector2Int>());
            Assert.That(reachable, Is.Not.Empty, "Opening the two cardinal sides restores a legal approach.");
            Assert.That(reachable[^1], Is.EqualTo(cornerTarget));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NpcWorldPointerNoProgressCancelsWithoutLateDialogue()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            using var events = new NpcPointerEvents(world.Script, world.Speaker, world.NpcId);
            using var scripts = new NpcPointerOwnershipScripts(world.Script);
            var actor = world.Scene.GetActor(0);
            uint? oldSpeed = (uint?)Field(actor, "_overwrittenMoveSpeed");
            var gameplay = Get<PlayerGamePlayManager>();
            Vector3 start = world.Player.Transform.Position;
            try
            {
                // Controlled setup: a real movement-speed override stalls normal Mouse-owned movement.
                // No owner, cancellation token, position or game clock is replaced by the fixture.
                actor.ChangeMoveSpeed(0);
                Assert.That(actor.GetMovementSpeed(Core.Contract.Enums.MovementMode.Walk), Is.Zero);
                double beforeClick = GameTimeProvider.Instance.TimeSinceStartup;
                yield return NpcPointerOwnershipPressNpc(world);
                Assert.That(gameplay.IsApproachingNpcByPointer, Is.True);
                Assert.That(events.Taps, Is.EqualTo(1));
                Assert.That(events.MatchingDialogues, Is.Zero);
                float deadline = Time.realtimeSinceStartup + 12;
                while (gameplay.IsApproachingNpcByPointer)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline),
                        "Actual no-XZ-progress cancels the NPC intention instead of remaining pending forever.");
                    Assert.That(Vector3.ProjectOnPlane(world.Player.Transform.Position - start, Vector3.up).magnitude,
                        Is.LessThan(.01f));
                    Assert.That(events.MatchingDialogues, Is.Zero);
                    yield return null;
                }
                Assert.That(GameTimeProvider.Instance.TimeSinceStartup - beforeClick, Is.GreaterThanOrEqualTo(1d),
                    "A valid path with zero speed must reach the real one-game-second progress deadline, not reject immediately.");
                Assert.That(world.Player.GetComponent<ActorMovementController>().IsMovementInProgress(), Is.False);
                Assert.That(events.AdmissionDistance.HasValue, Is.False);
                Assert.That(Vector3.ProjectOnPlane(world.Player.Transform.Position - start, Vector3.up).magnitude,
                    Is.LessThan(.01f));
                if (oldSpeed.HasValue)
                    actor.ChangeMoveSpeed(oldSpeed.Value);
                else
                    actor.ResetMoveSpeed();
                yield return NpcPointerOwnershipObserveNoLateDialogue(gameplay, events, scripts);
                Assert.That(Vector3.ProjectOnPlane(world.Player.Transform.Position - start, Vector3.up).magnitude,
                    Is.LessThan(.01f), "Restoring normal speed must not revive the canceled path.");
                Assert.That(NaturalOpeningCanControl(), Is.True);
                AssertQaAudioMuted();
            }
            finally
            {
                if (oldSpeed.HasValue)
                    actor.ChangeMoveSpeed(oldSpeed.Value);
                else
                    actor.ResetMoveSpeed();
            }
        }

        private static IEnumerator NpcPointerNavigationActivateMouse(Vector2 point)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.native)
                mouse = InputSystem.AddDevice<Mouse>();
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point + Vector2.one * 2 });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            yield return null;
        }

        private static Tilemap NpcPointerNavigationMap(int width, int height, Func<int, int, bool> walkable)
        {
            var tiles = new NavTile[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    tiles[x + y * width] = new NavTile
                    {
                        DistanceToNearestObstacle = 7,
                        IsObstacle = !walkable(x, y),
                    };
                }
            }
            var layer = new NavLayer
            {
                Width = width,
                Height = height,
                Tiles = tiles,
                Portals = Array.Empty<GameBoxRect>(),
                GameBoxMinWorldPosition = new GameBoxVector3(0, 0, 0),
                GameBoxMaxWorldPosition = new GameBoxVector3(width * 12, 0, height * 12),
            };
            return new Tilemap(new NavFile(new[] { layer }, Array.Empty<NavMeshData>()));
        }
    }
}
