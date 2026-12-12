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
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using GamePlay;
    using Engine.Extensions;
    using Scene;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeSecondFloorBranchRequiresFourthFloorSwitch()
        {
            yield return BootAndEnter();
            for (int visit = 0; visit < 3; visit++)
            {
                int state = visit % 2;
                if (visit > 0)
                {
                    GameScene fourth = SceneStorageLoad("m16", "4");
                    var master = fourth.GetSceneObject(22);
                    yield return master.InteractAsync(new InteractionContext
                    {
                        CurrentScene = fourth,
                        InitObjectId = 22,
                        PlayerActorGameEntity = fourth.GetActorGameEntity(0)
                    });
                    Assert.That(master.ObjectInfo.SwitchState, Is.EqualTo(state));
                }

                GameScene scene = SceneStorageLoad("m16", "2");
                Assert.That(scene.GetScriptSwitchState("4", 22), Is.EqualTo(state));
                var map = scene.GetTilemap();
                var actor = scene.GetActorGameEntity(0);
                actor.Transform.Position = map.GetWorldPosition(new Vector2Int(52, 207), 0);
                Assert.That(Get<Script.ScriptManager>().AddScript(1502), Is.True);
                yield return Wait(() => scene.GetSceneObject(6).IsActivated == (state == 0) &&
                    scene.GetSceneObject(27).IsActivated == (state == 1), "second floor flower selection");

                Assert.That(WalkDivineTreeBranch(scene, (42, 192), (42, 186)), Is.EqualTo(state == 1),
                    $"Fourth floor switch {state}");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeSecondFloorOldSaveCanReturnWithoutOpeningTheShortcut()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var scene = SceneStorageLoad("m16", "2");
            // Recreate the position a pre-fix save could contain on the chest side.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 51, 181));
            var scripts = Get<Script.ScriptManager>();
            Assert.That(scripts.AddScript(1502), Is.True);
            yield return Wait(() => scene.GetSceneObject(6).IsActivated && !scene.GetSceneObject(27).IsActivated &&
                scripts.GetNumberOfRunningScripts() == 0, "closed branch");

            var saves = Get<State.SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "restore the chest-side save");
            scene = Get<SceneManager>().GetCurrentScene();
            var moves = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Assert.That(moves.GetTilePosition(), Is.EqualTo(new Vector2Int(51, 181)));
            Assert.That(WalkDivineTreeBranch(scene, (46, 186), (42, 186)), Is.True);
            Assert.That(WalkDivineTreeBranch(scene, (46, 186), (51, 181)), Is.False,
                "A save under the petals must not allow walking back to the chest.");
            Assert.That(WalkDivineTreeBranch(scene, (42, 186), (42, 192), (52, 207)), Is.True);
            Assert.That(scene.GetScriptSwitchState("4", 22), Is.Zero);
            Assert.That(WalkDivineTreeBranch(scene, (42, 192), (42, 186)), Is.False);
        }

        private static bool WalkDivineTreeBranch(GameScene scene, params (int x, int y)[] path)
        {
            var moves = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            foreach (var (x, y) in path)
            {
                Vector3 target = scene.GetTilemap().GetWorldPosition(new Vector2Int(x, y), 0);
                MovementResult result = MovementResult.InProgress;
                for (int step = 0; step < 150 && result == MovementResult.InProgress; step++)
                    result = moves.MoveTowards(target, MovementMode.Run, false, .12f, Mathf.PI);
                if (result != MovementResult.Completed)
                    return false;
            }
            return true;
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeFlowerCannotWalkAcrossBoxCornerVoidOutsideNativeCircle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "5");
            var flower = scene.GetSceneObject(11) as DivineTreeFlowerObject;
            Assert.That(flower, Is.Not.Null);
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            Assert.That(platform, Is.Not.Null);
            var tilemap = scene.GetTilemap();
            Vector2Int center = tilemap.GetTilePosition(flower.GetGameEntity().Transform.Position, 0);
            Assert.That(center, Is.EqualTo(new Vector2Int(60, 7)));
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Vector3 start = tilemap.GetWorldPosition(new Vector2Int(47, 12), 0);
            start.y = platform.GetPlatformHeight();
            Vector3 goal = tilemap.GetWorldPosition(new Vector2Int(46, 13), 0);
            goal.y = start.y;
            Assert.That(tilemap.TryGetTile(goal, 0, out var goalTile), Is.True);
            Assert.That(goalTile.IsWalkable(), Is.False, "The shortcut must cross actual void NAV.");
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            var entered = ((IEnumerable)Field(movement, "_activeStandingPlatforms")).Cast<object>();
            Assert.That(entered.Any(info => ReferenceEquals(Field(info, "Platform"), platform)), Is.True,
                "The real broad-phase trigger must register the flower through physics.");
            var samples = new List<string> { $"center={center} start={start} goal={goal} platform={platform.GetPlatformHeight()}" };
            bool walkedAcrossVoid = false;
            for (int frame = 0; frame < 20; frame++)
            {
                MovementResult result = movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Walk, 0.08f, Mathf.PI);
                yield return null;
                Vector3 position = player.Transform.Position;
                Vector2Int tile = tilemap.GetTilePosition(position, 0);
                Vector2Int offset = tile - center;
                bool outside = offset.sqrMagnitude > 14 * 14;
                bool isVoid = tilemap.TryGetTile(position, 0, out var info) && !info.IsWalkable();
                samples.Add($"frame={frame} result={result} position={position} tile={tile} radiusSquared={offset.sqrMagnitude} void={isVoid}");
                walkedAcrossVoid |= outside && isVoid;
            }
            movement.CancelMovement();
            WriteFlowerGroundSamples("flower-void-steps.txt", samples);
            ScreenEffectsPlayTests.CaptureCamera(Camera.main, "flower-void-movement");
            Assert.That(walkedAcrossVoid, Is.False, "Actual obstacle-checked movement must reject box-corner void outside the native r14 NAV circle.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeFlowerAllowsInteriorMovementAndClosedFlowerRemovesGround()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "5");
            var flower = scene.GetSceneObject(11) as DivineTreeFlowerObject;
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var tilemap = scene.GetTilemap();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Vector3 start = tilemap.GetWorldPosition(new Vector2Int(47, 12), 0);
            start.y = platform.GetPlatformHeight();
            Vector3 goal = tilemap.GetWorldPosition(new Vector2Int(48, 12), 0);
            goal.y = start.y;
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            for (int frame = 0; frame < 16; frame++)
            {
                movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Walk, 0.08f, Mathf.PI);
                yield return null;
            }
            Assert.That(Vector3.Distance(player.Transform.Position, goal), Is.LessThan(0.02f));
            // A real master switch state refresh disposes the old controller.
            // Its captured footprint must not keep granting ground this frame.
            Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m16", "4", 22, 1));
            scene.RefreshDivineTreeFlowers();
            Vector3 closedGoal = tilemap.GetWorldPosition(new Vector2Int(47, 12), 0);
            closedGoal.y = start.y;
            Vector3 before = player.Transform.Position;
            movement.MoveTowardsOnCurrentLayer(closedGoal, MovementMode.Walk, 0.08f, Mathf.PI);
            Assert.That(player.Transform.Position, Is.EqualTo(before));
            yield return null;
            Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.False);
            Assert.That(flower.GetGameEntity().GetComponent<StandingPlatformController>(), Is.Null);
            Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m16", "4", 22, 0));
            scene.RefreshDivineTreeFlowers();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeFlowerKeepsOutsideNavHeightAndAllowsEnteringNativeCircle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "1");
            var flower = scene.GetSceneObject(7) as DivineTreeFlowerObject;
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            var tilemap = scene.GetTilemap();
            var center = tilemap.GetTilePosition(flower.GetGameEntity().Transform.Position, 0);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            (Vector3 start, Vector3 goal) = FlowerNativeNavEntry(scene, flower);
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(Mathf.Abs(player.Transform.Position.y - start.y), Is.LessThan(0.1f),
                "Broad-phase overlap outside the native circle must preserve the ordinary NAV height.");
            Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.False);
            var samples = new List<string> { $"center={center} start={start} goal={goal}" };
            for (int frame = 0; frame < 20; frame++)
            {
                movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Walk, 0.08f, Mathf.PI);
                yield return null;
                samples.Add($"frame={frame} pos={player.Transform.Position}");
            }
            WriteFlowerGroundSamples("flower-nav-entry.txt", samples);
            Assert.That(Vector3.Distance(player.Transform.Position, goal), Is.LessThan(0.03f));
            Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeFlowerBroadPhaseDoesNotInterceptOutsideNavTapOrPortal()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "1");
            var flower = (DivineTreeFlowerObject)scene.GetSceneObject(7);
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            var (target, _) = FlowerNativeNavEntry(scene, flower);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var gameplay = Get<PlayerGamePlayManager>();
            var camera = Camera.main;
            Vector3 cameraPosition = camera.transform.position;
            Quaternion cameraRotation = camera.transform.rotation;
            object previousTap = Field(gameplay, "_lastInputTapPosition");
            try
            {
                camera.transform.position = target + Vector3.up * 15f;
                camera.transform.rotation = Quaternion.Euler(90, 0, 0);
                Physics.SyncTransforms();
                Vector2 screen = camera.WorldToScreenPoint(target);
                var hits = new (Vector3 point, IGameEntity entity)[10];
                int count = Get<Engine.Services.IPhysicsManager>().CameraRaycastFromScreenPoint(screen, hits);
                Assert.That(hits.Take(count).Any(hit => ReferenceEquals(hit.entity.GetComponent<StandingPlatformController>(), platform)), Is.True,
                    "The actual ray must hit the flower's broad-phase over the outside NAV cell.");
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)screen);
                Call(gameplay, "MoveToTapPosition", false);
                var points = (Dictionary<int, (Vector3 point, bool isPlatform)>)Field(gameplay, "_validTapPoints");
                Assert.That(points.ContainsKey(0), Is.True, "The underlying real NAV must remain a valid tap destination.");
                var selected = points[0];
                movement.CancelMovement();
                Vector3 beforePortal = player.Transform.Position;
                Call(gameplay, "PortalToTapPosition");
                Vector3 afterPortal = player.Transform.Position;
                WriteFlowerGroundSamples("flower-ray-target.txt", new[]
                {
                    $"target={target} selected={selected.point} isPlatform={selected.isPlatform} hits={count}",
                    $"beforePortal={beforePortal} afterPortal={afterPortal}",
                });
                Assert.That(selected.isPlatform, Is.False, "An excluded broad-phase hit must not steal the underlying NAV tap.");
                Assert.That(selected.point.y, Is.EqualTo(target.y).Within(0.03f));
                Assert.That(afterPortal, Is.EqualTo(beforePortal), "An excluded broad-phase hit must not grant a standing-platform portal destination.");
            }
            finally
            {
                movement.CancelMovement();
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, previousTap);
                camera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeTiltedFlowerGroundDoesNotFollowBroadPhaseBounds()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "4");
            var flower = (DivineTreeFlowerObject)scene.GetSceneObject(3);
            Assert.That(flower.ObjectInfo.GameBoxXRotation, Is.EqualTo(1f).Within(0.001f));
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            float expectedY = flower.GetGameEntity().Transform.Position.y - 0.05f;
            Assert.That(platform.GetCollider().bounds.max.y, Is.GreaterThan(expectedY + 0.1f),
                "This real tilted flower distinguishes detection-box bounds from authored ground.");
            var tilemap = scene.GetTilemap();
            var center = tilemap.GetTilePosition(flower.GetGameEntity().Transform.Position, 0);
            Vector3 start = default, goal = default;
            bool found = false;
            for (int y = -10; y <= 10 && !found; y++)
                for (int x = -10; x < 10 && !found; x++)
                {
                    var tile = center + new Vector2Int(x, y);
                    var next = tile + Vector2Int.right;
                    if ((tile - center).sqrMagnitude > 100 || (next - center).sqrMagnitude > 100 ||
                        !tilemap.TryGetTile(tile, 0, out var one) || one.IsWalkable() ||
                        !tilemap.TryGetTile(next, 0, out var two) || two.IsWalkable())
                        continue;
                    start = tilemap.GetWorldPosition(tile, 0);
                    goal = tilemap.GetWorldPosition(next, 0);
                    start.y = goal.y = expectedY;
                    found = true;
                }
            Assert.That(found, Is.True);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            for (int frame = 0; frame < 16; frame++)
            {
                movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Walk, 0.08f, Mathf.PI);
                yield return null;
            }
            Assert.That(Vector3.Distance(player.Transform.Position, goal), Is.LessThan(0.03f));
            Assert.That(player.Transform.Position.y, Is.EqualTo(expectedY).Within(0.01f));
            Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.True);
        }

        private static (Vector3 Start, Vector3 Goal) FlowerNativeNavEntry(GameScene scene, DivineTreeFlowerObject flower)
        {
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            var tilemap = scene.GetTilemap();
            var center = tilemap.GetTilePosition(flower.GetGameEntity().Transform.Position, 0);
            Vector3 start = default, goal = default;
            bool found = false;
            for (int x = center.x - 14; x <= center.x + 14 && !found; x++)
                for (int y = center.y - 14; y <= center.y + 14 && !found; y++)
                {
                    var inside = new Vector2Int(x, y);
                    if ((inside - center).sqrMagnitude > 14 * 14)
                        continue;
                    foreach (var step in new[] { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down })
                    {
                        var outside = inside + step;
                        if ((outside - center).sqrMagnitude <= 14 * 14 ||
                            !tilemap.TryGetTile(outside, 0, out var tile) || !tile.IsWalkable())
                            continue;
                        start = tilemap.GetWorldPosition(outside, 0);
                        float heightDifference = platform.GetPlatformHeight() - start.y;
                        if (heightDifference < 0.15f || heightDifference > 1.8f)
                            continue;
                        goal = tilemap.GetWorldPosition(inside, 0);
                        goal.y = platform.GetPlatformHeight();
                        found = true;
                        break;
                    }
                }
            Assert.That(found, Is.True, "The actual native bridge must expose a NAV-to-flower boundary.");
            return (start, goal);

        }

        private static void WriteFlowerGroundSamples(string filename, IEnumerable<string> samples)
        {
            string folder = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            if (string.IsNullOrEmpty(folder))
                return;
            Directory.CreateDirectory(folder);
            File.WriteAllLines(Path.Combine(folder, filename), samples);
        }
    }
}
#endif
