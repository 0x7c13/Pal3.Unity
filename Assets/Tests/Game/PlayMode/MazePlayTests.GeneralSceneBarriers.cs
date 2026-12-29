// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;
    using Actor.Controllers;
    using Core.Command.SceCommands;
#if PAL3
    using UI;
    using Scene;
    using State;
#endif
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MazePlayTests : PlayTestBase
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GroundTapLeavesTheBenchBesideTheGuestInYuzhouInn()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q01", "xn01a");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var origin = new Vector2Int(9, 24);
            var exit = new Vector2Int(9, 22);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, origin.x, origin.y));
            yield return new WaitForFixedUpdate();

            var occupied = scene.GetAllActiveActorBlockingTilePositions(0, new[] { 0 },
                player.GetComponent<ActorActionController>().GetCollider());
            Assert.That(occupied, Does.Contain(new Vector2Int(10, 24)));
            var scenery = new HashSet<Vector2Int>();
            map.CapturePointerMap(0, scenery);
            Assert.That(scenery, Does.Contain(origin));
            Assert.That(scenery, Does.Contain(new Vector2Int(8, 23)));
            Assert.That(scenery.Contains(new Vector2Int(9, 23)), Is.False);

            var target = map.GetWorldPosition(exit, 0);
            Assert.That(movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (target, false) }, false), Is.True);
            yield return Wait(() => movement.GetTilePosition() == exit, "Ground tap from the bench past the guest");
            Assert.That(map.TryResolvePlayerStep(0, map.GetWorldPosition(new Vector2Int(9, 23), 0),
                map.GetWorldPosition(origin, 0), out _), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator ManzhouInnLegacySaveCanPassTheEndOfTheBenchBesideTheGuest()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            SceneStorageLoad("q11", "n04");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 20, 2));
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();

            var scene = Get<SceneManager>().GetCurrentScene();
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var start = player.GetComponent<ActorMovementController>().GetTilePosition();
            Assert.That(start, Is.EqualTo(new Vector2Int(20, 2)));
            Assert.That(scene.GetSceneObject(8).IsActivated, Is.True);
            var obstacles = scene.GetAllActiveActorBlockingTilePositions(0, new[] { 0, 12 },
                player.GetComponent<ActorActionController>().GetCollider());
            Assert.That(obstacles, Does.Contain(new Vector2Int(19, 4)), "The seated guest must be present.");
            var snapshot = map.CapturePointerMap(0, obstacles, start);
            var exit = new Vector2Int(26, 18);
            var path = NpcPointerApproachPath.FindPath(snapshot, 0, start, map.GetWorldPosition(exit, 0), .2f, obstacles);
            Assert.That(obstacles.Contains(new Vector2Int(18, 2)), Is.False);
            Assert.That(path, Is.Not.Empty);
            Assert.That(path[^1], Is.EqualTo(exit));
            // The NPC also occupies part of the bench. Verify the prop alone.
            var scenery = new HashSet<Vector2Int>();
            map.CapturePointerMap(0, scenery);
            for (int y = 3; y <= 6; y++)
                Assert.That(scenery, Does.Contain(new Vector2Int(18, y)));
            Vector3 previous = map.GetWorldPosition(start, 0);
            foreach (var step in path)
            {
                Vector3 next = map.GetWorldPosition(step, 0);
                Assert.That(map.TryResolvePlayerStep(0, previous, next, out _), Is.True);
                previous = next;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NavEdgeRecoveryPrefersTheOpenTileBesideTheM15Prop()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m15", "b");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var covered = new Vector2Int(50, 12);
            var open = new Vector2Int(49, 12);
            var blocked = new HashSet<Vector2Int>();
            map.CapturePointerMap(0, blocked);
            Assert.That(blocked, Does.Contain(covered));
            Assert.That(blocked.Contains(open), Is.False);

            Vector3 edge = map.GetWorldPosition(covered, 0) - Vector3.forward * .4f;
            Vector3 corner = edge + Vector3.right * .27f;
            Vector2Int Recover(Vector3 position)
            {
                player.Transform.Position = position;
                Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(50, 11)));
                movement.RecoverPlayerAtNavEdge();
                return movement.GetTilePosition();
            }

            // Check both enumeration orders relative to the covered tile.
            Assert.That(Recover(corner), Is.EqualTo(open));
            Assert.That(Recover(edge - Vector3.right * .27f), Is.EqualTo(new Vector2Int(51, 12)));

            // If the prop covers the only nearby tile, still let the player
            // regain a foothold and use the one-way exit for legacy saves.
            Assert.That(Recover(edge), Is.EqualTo(covered));
            scene.DeactivateSceneObject(6);
            Assert.That(Recover(corner), Is.EqualTo(covered));
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneryPreservesTheWayOutBesideSeatedGuests()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q16", "n06");
            var origin = new Vector2Int(18, 22);
            var exit = new Vector2Int(18, 19);
            const int prop = 5;
#elif PAL3A
            var scene = SceneStorageLoad("q06", "n12");
            var origin = new Vector2Int(26, 43);
            var exit = new Vector2Int(26, 46);
            const int prop = 9;
#endif
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, origin.x, origin.y));
            Assert.That(scene.GetSceneObject(prop).IsActivated, Is.True);
            var obstacles = scene.GetAllActiveActorBlockingTilePositions(0, new[] { 0 },
                player.GetComponent<ActorActionController>().GetCollider());
            Assert.That(obstacles.Contains(origin), Is.False);
            Assert.That(obstacles.Contains(exit), Is.False);
            var snapshot = map.CapturePointerMap(0, obstacles, origin);
            var path = NpcPointerApproachPath.FindPath(snapshot, 0, origin, map.GetWorldPosition(exit, 0), .2f, obstacles);
            Assert.That(path, Is.Not.Empty);
            Assert.That(path[^1], Is.EqualTo(exit));
            var previous = map.GetWorldPosition(origin, 0);
            foreach (var step in path)
            {
                var point = map.GetWorldPosition(step, 0);
                Assert.That(map.TryResolvePlayerStep(0, previous, point, out _), Is.True);
                previous = point;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GeneralSceneBarrierRoutesAroundPropsAndLetsLegacyPositionsExit()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m17", "4");
            const int id = 5;
            var inside = new Vector2Int(214, 80);
            var start = new Vector2Int(212, 80);
            var end = new Vector2Int(217, 80);
#elif PAL3A
            var scene = SceneStorageLoad("m13", "3");
            const int id = 15;
            var inside = new Vector2Int(75, 125);
            var start = new Vector2Int(74, 128);
            var end = new Vector2Int(76, 122);
#endif
            var map = scene.GetTilemap();
            Vector3 Point(Vector2Int tile) => map.GetWorldPosition(tile, 0);
            scene.ActivateSceneObject(id);
            var captured = new HashSet<Vector2Int>();
            map.CapturePointerMap(0, captured);
            Assert.That(captured, Does.Contain(inside));
            Assert.That(map.TryResolvePlayerStep(0, Point(start), Point(end), out _), Is.False);
            Assert.That(map.TryResolvePlayerStep(0, Point(start), Point(inside), out _), Is.False);

            var route = new List<Vector3>();
            Assert.That(map.AppendStairRoute(0, Point(start), Point(end), Scene.SceneBase.DefaultWalkingStep, route), Is.True);
            Assert.That(route.Count, Is.GreaterThan(1));
            foreach (var point in route)
                Assert.That(captured.Contains(map.GetTilePosition(point, 0)), Is.False);

            route.Clear();
            Assert.That(map.AppendStairRoute(0, Point(inside), Point(end), Scene.SceneBase.DefaultWalkingStep, route), Is.True);
            Vector3 previous = Point(inside);
            foreach (var point in route)
            {
                Assert.That(map.TryResolvePlayerStep(0, previous, point, out _), Is.True);
                if (!captured.Contains(map.GetTilePosition(point, 0)))
                {
                    Assert.That(map.TryResolvePlayerStep(0, point, previous, out _), Is.False);
                    break;
                }
                previous = point;
            }

#if PAL3A
            // The room initializer activates all three props after the puzzle.
            // There is no free cardinal neighbour of (75,125) in this state.
            scene.ActivateSceneObject(16);
            scene.ActivateSceneObject(17);
#endif
            var blocked = new HashSet<Vector2Int>();
            var snapshot = map.CapturePointerMap(0, blocked, inside);
            foreach (bool door in new[] { false, true })
            {
                var search = NpcPointerApproachPath.FindPathAsync(snapshot, 0, inside, Point(end), .2f, blocked,
                    default, door ? new List<Vector2Int> { end } : null);
                yield return Wait(() => search.IsCompleted, "Pointer path from a legacy position");
                var path = search.Result;
                Assert.That(path, Is.Not.Empty);
#if PAL3A
                Assert.That(blocked.Contains(path[0]), Is.True);
#endif
                Assert.That(path[^1], Is.EqualTo(end));
                previous = Point(inside);
                for (int index = 0; index < path.Length; index++)
                {
                    Vector3 point = Point(path[index]);
                    Assert.That(map.TryResolvePlayerStep(0, previous, point, out _), Is.True);
                    previous = point;
                }
            }

#if PAL3A
            // An NPC blocks the only nearest exit. The first step north is
            // level in the static distance field but closer to a usable exit.
            var crowded = new HashSet<Vector2Int>();
            for (int y = 123; y <= 125; y++)
            {
                for (int x = 77; x <= 79; x++)
                    crowded.Add(new Vector2Int(x, y));
            }
            var edge = new Vector2Int(76, 124);
            var rerouted = map.CapturePointerMap(0, crowded, edge);
            var bypass = NpcPointerApproachPath.FindPath(rerouted, 0, edge, Point(end), .2f, crowded);
            Assert.That(bypass, Is.EqualTo(new[] { new Vector2Int(76, 123), end }));
            Assert.That(map.TryResolvePlayerStep(0, Point(edge), Point(bypass[0]), out _), Is.False);
            previous = Point(edge);
            foreach (var step in bypass)
            {
                Assert.That(map.TryResolvePlayerStep(0, previous, Point(step), out _, pointerExit: rerouted.PointerExit), Is.True);
                previous = Point(step);
            }
            Assert.That(map.TryResolvePlayerStep(0, Point(end), Point(bypass[0]), out _, pointerExit: rerouted.PointerExit), Is.False);

            // An NPC either occupies the west exit or cuts it off just
            // beyond the prop. In both cases the southern exit still works.
            foreach (int center in new[] { 128, 129 })
            {
                var occupied = new HashSet<Vector2Int>();
                for (int y = center - 1; y <= center + 1; y++)
                {
                    for (int x = 70; x <= 72; x++)
                        occupied.Add(new Vector2Int(x, y));
                }
                var origin = new Vector2Int(73, 126);
                var destination = new Vector2Int(74, 128);
                var nearby = map.CapturePointerMap(0, occupied, origin);
                var detour = NpcPointerApproachPath.FindPath(nearby, 0, origin, Point(destination), .2f, occupied);
                Assert.That(detour, Is.EqualTo(new[] { new Vector2Int(73, 127), new Vector2Int(73, 128), destination }));
            }

            // At (72,126) the closest opening leads into a two-tile pocket.
            // The NPC blocks the far side of the pocket, not the opening itself.
            var pocket = new Vector2Int(72, 126);
            var goal = new Vector2Int(74, 128);
            var blockers = new HashSet<Vector2Int>();
            for (int y = 128; y <= 130; y++)
            {
                for (int x = 70; x <= 72; x++)
                    blockers.Add(new Vector2Int(x, y));
            }
            // A five-unit search can see a tile in the pocket even though
            // the actual pickup needs a closer approach. Compare all exits.
            var pickup = new Vector2Int(79, 128);
            var pickupObstacles = new HashSet<Vector2Int>(blockers);
            var pickupMap = map.CapturePointerMap(0, pickupObstacles, pocket);
            var approach = NpcPointerApproachPath.FindPath(pickupMap, 0, pocket, Point(pickup), 5f, pickupObstacles);
            Assert.That(approach, Is.Not.Empty);
            Assert.That(approach[^1], Is.EqualTo(pickup));
            previous = Point(pocket);
            foreach (var step in approach)
            {
                Assert.That(blockers.Contains(step), Is.False);
                Assert.That(map.TryResolvePlayerStep(0, previous, Point(step), out _, pointerExit: pickupMap.PointerExit), Is.True);
                previous = Point(step);
            }

            foreach (bool door in new[] { false, true })
            {
                var occupied = new HashSet<Vector2Int>(blockers);
                var isolated = map.CapturePointerMap(0, occupied, pocket);
                Assert.That(occupied, Does.Contain(pocket));
                Assert.That(NpcPointerApproachPath.FindPath(isolated, -1, pocket, Point(goal), .2f, occupied), Is.Empty);
                var search = NpcPointerApproachPath.FindPathAsync(isolated, 0, pocket, Point(goal), .2f, occupied,
                    default, door ? new List<Vector2Int> { goal } : null);
                yield return Wait(() => search.IsCompleted, "Leave scenery past a cut-off opening");
                var path = search.Result;
                Assert.That(path, Is.Not.Empty);
                Assert.That(path[^1], Is.EqualTo(goal));
                previous = Point(pocket);
                foreach (var step in path)
                {
                    Assert.That(blockers.Contains(step), Is.False);
                    Assert.That(map.TryResolvePlayerStep(0, previous, Point(step), out _, pointerExit: isolated.PointerExit), Is.True);
                    previous = Point(step);
                }
            }

            // Cover every way out of #16. The blocked start cannot be a destination.
            var sealedStart = new Vector2Int(79, 118);
            var sealedTiles = new HashSet<Vector2Int>();
            for (int y = 120; y <= 122; y++)
            {
                for (int x = 78; x <= 80; x++)
                    sealedTiles.Add(new Vector2Int(x, y));
            }
            var enclosed = map.CapturePointerMap(0, sealedTiles, sealedStart);
            Assert.That(sealedTiles, Does.Contain(sealedStart));
            Assert.That(NpcPointerApproachPath.FindPath(enclosed, 0, sealedStart, Point(sealedStart), .2f, sealedTiles), Is.Empty);
#endif

            var unreachable = NpcPointerApproachPath.FindPathAsync(snapshot, 0, inside, Point(inside), .2f, blocked,
                default, new List<Vector2Int> { inside });
            yield return Wait(() => unreachable.IsCompleted, "Reject a blocked doorway");
            Assert.That(unreachable.Result, Is.Empty);
            var cancelled = NpcPointerApproachPath.FindPathAsync(snapshot, 0, inside, Point(end), .2f, blocked,
                new CancellationToken(true));
            yield return Wait(() => cancelled.IsCompleted, "Cancel the complete pointer route");
            Assert.That(cancelled.Result, Is.Empty);
#if PAL3A
            scene.DeactivateSceneObject(16);
            scene.DeactivateSceneObject(17);
#endif

            var pose = scene.GetSceneObject(id).GetGameEntity().Transform;
            Vector3 position = pose.Position;
            pose.Position = position + Vector3.up * 10f;
            Assert.That(map.TryResolvePlayerStep(0, Point(start), Point(end), out _), Is.True);
            pose.Position = position;
            Assert.That(map.TryResolvePlayerStep(0, Point(start), Point(end), out _), Is.False);
            scene.DeactivateSceneObject(id);
            Assert.That(map.TryResolvePlayerStep(0, Point(start), Point(end), out _), Is.True);
            Assert.That(captured, Does.Contain(inside), "Existing worker snapshots must remain immutable.");
            scene.ActivateSceneObject(id);
            Assert.That(map.TryResolvePlayerStep(0, Point(start), Point(end), out _), Is.False);
        }
    }
}
