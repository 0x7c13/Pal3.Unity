// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Actor;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Core.DataReader.Nav;
    using Core.Primitives;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class BattlePlayTests : PlayTestBase
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MonsterReturnUsesTheWalkableSpawnWhenTheAuthoredHomeIsOnTheMargin()
        {
            yield return BootAndEnter();
            var gameplay = Get<PlayerGamePlayManager>();
            var returns = (Dictionary<int, Queue<Vector3>>)Field(gameplay, "_returningMonsters");
            foreach (var (city, room, id) in new[] { ("m16", "5", 11), ("m23", "2", 13) })
            {
                var scene = SceneStorageLoad(city, room);
                var entity = scene.GetActorGameEntity(id);
                var movement = entity.GetComponent<ActorMovementController>();
                movement.CancelMovement();
                var map = scene.GetTilemap();
                var layer = movement.GetCurrentLayerIndex();
                var info = scene.GetActor(id).Info;
                var raw = new GameBoxVector3(info.GameBoxXPosition, info.GameBoxYPosition, info.GameBoxZPosition).ToUnityPosition();
                Assert.That(map.TryGetTile(raw, layer, out var authored) && authored.DistanceToNearestObstacle == 1, Is.True);
                var spawn = entity.Transform.Position;
                Assert.That(PatrolOwnershipTryFindChaseTarget(map, layer, spawn, out var away), Is.True);
                entity.Transform.Position = away;
                scene.GetActorGameEntity(0).Transform.Position = spawn + Vector3.right * 200f;
                Camera.main.transform.position = away + new Vector3(0f, 15f, 15f);
                Camera.main.transform.LookAt(away);
                returns[id] = new Queue<Vector3>();
                for (int step = 0; step < 120 && returns.ContainsKey(id); step++)
                    Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                Assert.That(returns.ContainsKey(id), Is.False, city);
                Assert.That(Vector3.Distance(entity.Transform.Position, spawn), Is.LessThan(.01f), city);
            }
        }
#endif

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NalinMonstersUseIndividualSightAndEvasionRanges()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m06", "2");
            var gameplay = Get<PlayerGamePlayManager>();
            var pursuits = (IDictionary)Field(gameplay, "_pursuingMonsters");
            var player = scene.GetActorGameEntity(0);

            // These three actors have a clear corridor along positive Z.
            // Levels 0 and 1 detect only inside the 120-unit close radius.
            var samples = new[] { (id: 11, sight: 100f), (id: 12, sight: 100f), (id: 29, sight: 200f) };
            foreach (var (id, sight) in samples)
            {
                float threshold = Mathf.Max(120f, sight);
                Check(id, threshold + 1f, false);
                Check(id, threshold - 1f, true);
            }

            Assert.That(Get<GameSystems.Inventory.InventoryManager>().TryAdd(6404, 1), Is.True);
            Assert.That(Get<GameSystems.Team.PlayerProgressManager>().TryUseFieldItem(6404, null), Is.True);
            foreach (var (id, sight) in samples)
            {
                // Another sample may have led this enemy back home. Reacquire at close
                // range before testing the 1.4 multiplier on its own sight radius.
                Check(id, 110f, true);
                Check(id, sight * 1.4f - 1f, true);
                Check(id, sight * 1.4f + 1f, false);
            }

            void Check(int id, float distance, bool detected)
            {
                var enemy = scene.GetActorGameEntity(id);
                var position = enemy.Transform.Position;
                enemy.Transform.Forward = Vector3.forward;
                player.Transform.Position = position + Vector3.forward * distance.ToUnityDistance();
                Camera.main.transform.position = position + new Vector3(0f, 15f, 15f);
                Camera.main.transform.LookAt(position);
                Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                Assert.That(pursuits.Contains(id), Is.EqualTo(detected), $"Monster {id} at {distance} GameBox units.");
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NalinPlayerAndPursuerUseTheStepsInsteadOfCrossingTheBank()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m06", "1");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Vector3 At(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);

            foreach (int row in new[] { 318, 320, 321, 337 })
            {
                foreach (var (x, target) in new[] { (188, 181), (181, 188) })
                {
                    var start = At(x, row);
                    var end = At(target, row);
                    bool stairs = row == 337;
                    Assert.That(map.HasDirectMonsterRoute(0, start, end), Is.EqualTo(stairs));
                    foreach (float step in new[] { .16f, .33f, .87f })
                    {
                        player.Transform.Position = start;
                        for (int i = 0; i < 40; i++)
                            if (movement.MoveTowards(end, MovementMode.Run, false, step, Mathf.PI) != MovementResult.InProgress)
                                break;
                        Assert.That(movement.GetTilePosition().x == target, Is.EqualTo(stairs));
                        Assert.That(map.TryGetTile(movement.GetTilePosition(), 0, out var tile) && tile.IsWalkable(), Is.True);
                    }
                }
            }

            var monster = scene.GetActorGameEntity(20);
            var patrol = monster.GetComponent<ActorMovementController>();
            var gameplay = Get<PlayerGamePlayManager>();
            monster.Transform.Position = At(188, 318);
            player.Transform.Position = At(181, 318);
            bool usedSteps = false;
            for (int frame = 0; frame < 400; frame++)
            {
                Camera.main.transform.position = monster.Transform.Position + new Vector3(0f, 15f, 15f);
                Camera.main.transform.LookAt(monster.Transform.Position);
                Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                Vector2Int tile = patrol.GetTilePosition();
                Assert.That(map.IsMonsterTileWalkable(tile, 0), Is.True, tile.ToString());
                usedSteps |= tile.y >= 335;
                if (tile == movement.GetTilePosition())
                    break;
            }
            Assert.That(usedSteps, Is.True);
            Assert.That(patrol.GetTilePosition(), Is.EqualTo(movement.GetTilePosition()));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NalinPatrolCanRecoverFromALegacyWallSave()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m06", "2");
            var movement = scene.GetActorGameEntity(49).GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            var wall = map.GetWorldPosition(new Vector2Int(55, 149), 0);
            Assert.That(map.TryGetTile(wall, 0, out var floor) && floor.DistanceToNearestObstacle == 0, Is.True);
            Assert.That(movement.RestoreMonsterPosition(wall), Is.EqualTo(movement.SpawnPosition));
            var bank = map.GetWorldPosition(new Vector2Int(55, 147), 0);
            Assert.That(movement.RestoreMonsterPosition(bank), Is.EqualTo(bank));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NalinPatrolRejoinsItsRouteViaTheSteps()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m06", "2");
            var map = scene.GetTilemap();
            var enemy = scene.GetActorGameEntity(49);
            var movement = enemy.GetComponent<ActorMovementController>();
            foreach (var start in new[] { new Vector2Int(55, 147), new Vector2Int(56, 149), new Vector2Int(57, 149) })
            {
                movement.CancelMovement();
                enemy.Transform.Position = map.GetWorldPosition(start, 0);
                enemy.GetComponent<ActorController>().ResumeAuthoredPatrol();
                bool usedSteps = false;
                for (int frame = 0; frame < 700; frame++)
                {
                    float previous = enemy.Transform.Position.y;
                    Call(movement, "OnUpdateGameEntity", .05f);
                    Vector2Int tile = movement.GetTilePosition();
                    if (tile != start)
                        Assert.That(map.IsMonsterTileWalkable(tile, 0), Is.True, tile.ToString());
                    Assert.That(Mathf.Abs(previous - enemy.Transform.Position.y), Is.LessThanOrEqualTo(scene.MaxWalkingStep));
                    usedSteps |= tile.y <= 132;
                    if (tile == new Vector2Int(49, 151))
                        break;
                }
                Assert.That(usedSteps, Is.True);
                Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(49, 151)));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WallMarginPatrolCannotHandAnInvalidStartToPursuit()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m14", "2");
            var enemy = scene.GetActorGameEntity(22);
            var movement = enemy.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            enemy.Transform.Position = scene.GetActor(22).Info.Path.GameBoxWaypoints[3].ToUnityPosition();
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(116, 274)));
            Assert.That(movement.IsMovementInProgress(), Is.True);
            scene.GetActorGameEntity(0).Transform.Position = map.GetWorldPosition(new Vector2Int(119, 274), 0);
            Camera.main.transform.position = enemy.Transform.Position + new Vector3(0f, 15f, 15f);
            Camera.main.transform.LookAt(enemy.Transform.Position);
            var gameplay = Get<PlayerGamePlayManager>();
            Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
            Assert.That(((IDictionary)Field(gameplay, "_pursuingMonsters")).Contains(22), Is.False);
            Assert.That(movement.IsMovementInProgress(), Is.True);
        }
#endif

#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterStairGuardReturnsWithoutAnIdlePatrol()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = SceneStorageLoad("m18", "2");
            var gameplay = Get<PlayerGamePlayManager>();
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var guard = scene.GetActorGameEntity(37);
            var movement = guard.GetComponent<ActorMovementController>();
            Assert.That(scene.GetActor(37).PatrolSpeed, Is.Zero);
            Assert.That(scene.GetActor(37).CanReturnFromPursuit, Is.True);
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
            var entrance = map.GetWorldPosition(new Vector2Int(125, 177), 0);
            Assert.That(map.TryProjectPortal(0, entrance, 1, out var landing), Is.True);
            void Tick()
            {
                Camera.main.transform.position = guard.Transform.Position + new Vector3(0, 15, 15);
                Camera.main.transform.LookAt(guard.Transform.Position);
                Call(gameplay, "UpdateFieldMonsters", .05f);
            }

            guard.Transform.Position = entrance;
            player.Transform.Position = entrance;
            Tick();
            Assert.That(((IDictionary)Field(gameplay, "_pursuingMonsters")).Contains(37), Is.True);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
            player.Transform.Position = landing;
            Tick();
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
            Assert.That(movement.MonsterReturnPortal, Is.EqualTo(1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            player.Transform.Position = entrance + Vector3.right * 200f;
            for (int frame = 0; frame < 120 && movement.MonsterReturnPortal.HasValue; frame++)
                Tick();
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
            Assert.That(Vector3.Distance(guard.Transform.Position, movement.SpawnPosition), Is.GreaterThan(.1f));

            // The return continues after crossing back onto the home floor,
            // even for a stationary guard without a patrol to restart.
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
            player.Transform.Position = map.GetWorldPosition(new Vector2Int(135, 407), 1);
            Assert.That(Get<State.SaveManager>().SaveGameStateToSlot(99), Is.True);
            var saved = ObjectMovementRead99();
            Assert.That(saved.Version, Is.EqualTo(State.GameSaveSnapshot.MonsterReturnVersion));
            Assert.That(saved.Actors[37].MonsterReturningHome, Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            guard = scene.GetActorGameEntity(37);
            movement = guard.GetComponent<ActorMovementController>();
            Assert.That(Vector3.Distance(guard.Transform.Position, movement.SpawnPosition), Is.GreaterThan(.1f));
            for (int frame = 0; frame < 300 && Vector3.Distance(guard.Transform.Position, movement.SpawnPosition) > .001f; frame++)
                Tick();
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
            Assert.That(Vector3.Distance(guard.Transform.Position, movement.SpawnPosition), Is.LessThan(.01f));
            Assert.That(movement.MonsterReturnPortal, Is.Null);
            Tick();
            Assert.That(movement.IsMovementInProgress(), Is.False);
            var animation = guard.GetComponent<ActorActionController>();
            Assert.That(animation.IsCurrentActionIdleAction(), Is.True);

            // A script may switch the guard to another floor mid-chase.
            // With no ambient patrol, nothing else will stop the walk loop.
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            guard.Transform.Position = entrance;
            scene.GetActorGameEntity(0).Transform.Position = entrance + Vector3.right;
            Tick();
            Assert.That(gameplay.HasPendingMonsterReturn(37), Is.True);
            Assert.That(animation.IsCurrentActionIdleAction(), Is.False);
            movement.Execute(new ActorSetNavLayerCommand(37, 1));
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
            Assert.That(gameplay.HasPendingMonsterReturn(37), Is.False);
            Assert.That(animation.IsCurrentActionIdleAction(), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterGuardUsesTheOnlyLayerMatchingItsAuthoredWaypoints()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m01", "2");
            var guard = scene.GetActor(15);
            var movement = scene.GetActorGameEntity(15).GetComponent<ActorMovementController>();
            Assert.That(guard.Info.LayerIndex, Is.Zero);
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(13, 25)));
            Assert.That(movement.SpawnPosition.y, Is.EqualTo(1369.2295f / 20f).Within(.001f));
            Assert.That(movement.IsMovementInProgress(), Is.False);

            movement.SetNavLayer(0);
            var different = movement.SpawnPosition + Vector3.right;
            different.y = 0f;
            Assert.That(movement.RestoreMonsterPosition(different), Is.EqualTo(different));
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
            var old = movement.SpawnPosition;
            old.y = 0f;
            Assert.That(movement.RestoreMonsterPosition(old), Is.EqualTo(movement.SpawnPosition));
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));

            movement.SetNavLayer(0);
            var points = guard.Info.Path.GameBoxWaypoints;
            var midway = Vector3.Lerp(points[0].ToUnityPosition(), points[1].ToUnityPosition(), .5f);
            midway.y = 0f;
            var grounded = movement.RestoreMonsterPosition(midway);
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
            Assert.That(grounded.x, Is.EqualTo(midway.x));
            Assert.That(grounded.z, Is.EqualTo(midway.z));
            Assert.That(grounded.y, Is.EqualTo(movement.SpawnPosition.y).Within(.1f));
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MonsterReturnKeepsItsRouteOutsideThePursuitRange()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "3");
            var outside = new Vector2Int(53, 76);
            var inside = new Vector2Int(53, 68);
#elif PAL3A
            var scene = SceneStorageLoad("m12", "1");
            var outside = new Vector2Int(3, 236);
            var inside = new Vector2Int(10, 236);
#endif
            const int id = 12;
            var gameplay = Get<PlayerGamePlayManager>();
            var returns = (Dictionary<int, Queue<Vector3>>)Field(gameplay, "_returningMonsters");
            var pursuits = (IDictionary)Field(gameplay, "_pursuingMonsters");
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            movement.CancelMovement();
            var map = scene.GetTilemap();
            var start = map.GetWorldPosition(outside, 0);
            enemy.Transform.Position = start;
            scene.GetActorGameEntity(0).Transform.Position = map.GetWorldPosition(inside, 0);
            Camera.main.transform.position = start + new Vector3(0f, 15f, 15f);
            Camera.main.transform.LookAt(start);
            var route = new Queue<Vector3>();
            map.BuildMonsterRoute(0, start, movement.SpawnPosition, route);
            Assert.That(route, Is.Not.Empty);
            returns[id] = route;

            // The player is inside the detection radius and close enough for
            // contact, but the monster has just overshot its pursuit limit.
            Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
            Assert.That(returns[id], Is.SameAs(route));
            Assert.That(Vector3.Distance(enemy.Transform.Position, movement.SpawnPosition),
                Is.LessThan(Vector3.Distance(start, movement.SpawnPosition)));
            for (int frame = 0; frame < 60 && !pursuits.Contains(id); frame++)
                Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
            Assert.That(pursuits.Contains(id), Is.True);
            Assert.That(returns.ContainsKey(id), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterStairChaseRequiresContactAndReturnsOnThePairedStairsAfterReload()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
#if PAL3
            var scene = SceneStorageLoad("m03", "1");
            const int layer = 0;
            const int portal = 0;
#elif PAL3A
            var scene = SceneStorageLoad("m12", "1");
            const int layer = 1;
            const int portal = 7;
#endif
            const int id = 28;
            var map = scene.GetTilemap();
            var gameplay = Get<PlayerGamePlayManager>();
            var player = scene.GetActorGameEntity(0);
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            var pursuits = (IDictionary)Field(gameplay, "_pursuingMonsters");
            var home = movement.SpawnPosition;
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(layer));
            Assert.That(map.FindPortal(layer, home, out var entrance, out var landing), Is.EqualTo(portal));
            void Tick()
            {
                Camera.main.transform.position = enemy.Transform.Position + new Vector3(0, 15, 15);
                Camera.main.transform.LookAt(enemy.Transform.Position);
                Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
            }

            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1 - layer));
            player.Transform.Position = landing;
            Tick();
            Assert.That(pursuits.Contains(id), Is.False, "An unseen player cannot be detected across floors.");

            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            player.Transform.Position = Vector3.MoveTowards(home, entrance, .5f);
            Tick();
            Assert.That(pursuits.Contains(id), Is.True);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1 - layer));
            player.Transform.Position = landing;
            for (int frame = 0; frame < 120 && movement.GetCurrentLayerIndex() == layer; frame++)
                Tick();
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1 - layer));
            Assert.That(enemy.Transform.Position, Is.EqualTo(landing));
            Assert.That(movement.MonsterReturnPortal, Is.EqualTo(portal));
            Assert.That(movement.IsFollowingAuthoredPatrol, Is.False);

            // Reapplying the tile cancels pursuit, but the patrol still needs the stairs.
            var currentTile = movement.GetTilePosition();
            movement.Execute(new ActorSetTilePositionCommand(id, currentTile.x, currentTile.y));
            Assert.That(movement.MonsterReturnPortal, Is.EqualTo(portal));
            Assert.That(pursuits.Contains(id), Is.False);

            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            player.Transform.Position = home;
            Assert.That(Get<State.SaveManager>().SaveGameStateToSlot(99), Is.True);
            var snapshot = ObjectMovementRead99();
            Assert.That(snapshot.Version, Is.EqualTo(State.GameSaveSnapshot.MonsterReturnVersion));
            Assert.That(snapshot.Actors[id].MonsterReturnPortal, Is.EqualTo(portal));
            snapshot.Actors[id].MonsterReturningHome = true;
            Assert.That((bool)Call(Get<State.SaveManager>(), "ValidateSnapshot", snapshot), Is.False);
            snapshot.Actors[id].MonsterReturningHome = false;
            snapshot.Actors[id].MonsterReturnPortal = 8;
            Assert.That((bool)Call(Get<State.SaveManager>(), "ValidateSnapshot", snapshot), Is.False);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            enemy = scene.GetActorGameEntity(id);
            movement = enemy.GetComponent<ActorMovementController>();
            scene.GetActorGameEntity(0).Transform.Position = home + Vector3.right * 200f;
            for (int frame = 0; frame < 180 && !movement.IsFollowingAuthoredPatrol; frame++)
                Tick();
            Assert.That(movement.MonsterReturnPortal, Is.Null);
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(layer));
            Assert.That(movement.IsFollowingAuthoredPatrol, Is.True);
            Assert.That(Vector3.Distance(enemy.Transform.Position, home), Is.LessThan(.1f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterGuardRestoresALegacyChasePositionWithoutStartingAPatrol()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m01", "1");
#if PAL3
            const int id = 11;
            var margin = new Vector2Int(211, 49);
#elif PAL3A
            const int id = 15;
            var margin = new Vector2Int(209, 137);
#endif
            var map = scene.GetTilemap();
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            int layer = movement.GetCurrentLayerIndex();
            Assert.That(scene.GetActor(id).CanWander, Is.False);
            Assert.That(scene.GetActor(id).HasFixedPatrol, Is.False);
            var saved = map.GetWorldPosition(margin, layer);
            Assert.That(map.IsMonsterTileWalkable(margin, layer), Is.False);
            var restored = movement.RestoreMonsterPosition(saved);
            Assert.That(map.CanLeavePatrolMargin(layer, saved, restored), Is.True);
            Assert.That(movement.RestoreMonsterPosition(restored), Is.EqualTo(restored));

            var player = scene.GetActorGameEntity(0);
            var gameplay = Get<PlayerGamePlayManager>();
            enemy.Transform.Position = restored;
            Camera.main.transform.position = restored + new Vector3(0f, 15f, 15f);
            Camera.main.transform.LookAt(restored);
            player.Transform.Position = restored + Vector3.right * 200f;
            Call(gameplay, "UpdateFieldMonsters", .1f);
            Assert.That(enemy.Transform.Position, Is.EqualTo(restored));
            player.Transform.Position = Vector3.MoveTowards(restored, movement.SpawnPosition, 1f);
            for (int i = 0; i < 10; i++)
                Call(gameplay, "UpdateFieldMonsters", .1f);
            Assert.That(enemy.Transform.Position, Is.Not.EqualTo(restored));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterWanderRecoversALegacyMarginAndTurnsAtTheWall()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "1");
            const int id = 14;
            var margin = new Vector2Int(215, 151);
            var corner = new Vector2Int(214, 152);
#elif PAL3A
            var scene = SceneStorageLoad("m12", "1");
            const int id = 13;
            var margin = new Vector2Int(7, 168);
            var corner = new Vector2Int(8, 164);
#endif
            var gameplay = Get<PlayerGamePlayManager>();
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            int layer = movement.GetCurrentLayerIndex();
            var map = scene.GetTilemap();
            Assert.That(movement.RestoreMonsterPosition(map.GetWorldPosition(corner, layer)), Is.EqualTo(movement.SpawnPosition));
            Vector3 wall = map.GetWorldPosition(margin, layer);
            Vector3 safe = movement.RestoreMonsterPosition(wall);
            Assert.That(map.CanLeavePatrolMargin(layer, wall, safe), Is.True);
            Assert.That(movement.RestoreMonsterPosition(safe), Is.EqualTo(safe));

            scene.GetActorGameEntity(0).Transform.Position = safe + Vector3.right * 200f;
            Camera.main.transform.position = safe + new Vector3(0, 15, 15);
            Camera.main.transform.LookAt(safe);
            var heading = wall - safe;
            heading.y = 0f;
            heading.Normalize();
            var edge = safe + heading * .299f;
            enemy.Transform.Position = edge;
            enemy.Transform.Forward = heading;
            Call(gameplay, "UpdateFieldMonsters", .1f);
            Assert.That(enemy.Transform.Position, Is.EqualTo(edge));
            Assert.That(movement.FieldVelocity, Is.EqualTo(Vector3.zero));
            Assert.That(Vector3.Dot(enemy.Transform.Forward, heading), Is.Negative);
            Call(gameplay, "UpdateFieldMonsters", .1f);
            Assert.That(Vector3.Dot(enemy.Transform.Position - edge, heading), Is.Negative);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterWanderKeepsItsHeadingUntilTheNextTurn()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "3");
            const int id = 11;
#elif PAL3A
            var scene = SceneStorageLoad("m06", "2");
            const int id = 14;
#endif
            var gameplay = Get<PlayerGamePlayManager>();
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            var spawn = movement.SpawnPosition;
            scene.GetActorGameEntity(0).Transform.Position = spawn + Vector3.right * 200f;
            Camera.main.transform.position = spawn + new Vector3(0, 15, 15);
            Camera.main.transform.LookAt(spawn);
            enemy.Transform.Position = spawn;
            enemy.Transform.Forward = Vector3.forward;

            // Both starts face a wall. Walk into it, turn once, then make progress
            // away from it instead of reversing every tick on the same tile.
            int turns = 0;
            float distance = 0f;
            for (int frame = 0; frame < 240; frame++)
            {
                var before = enemy.Transform.Position;
                var heading = enemy.Transform.Forward;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);
                if (Vector3.Dot(heading, enemy.Transform.Forward) < 0f)
                    turns++;
                distance += Vector3.Distance(before, enemy.Transform.Position);
            }
            Assert.That(turns, Is.EqualTo(1));
            Assert.That(distance, Is.GreaterThan(2.8f));
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterWanderDoesNotOrbitInOpenGround()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m01", "3");
            const int id = 14;
            var gameplay = Get<PlayerGamePlayManager>();
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            var start = movement.SpawnPosition;
            Assert.That(scene.GetTilemap().HasDirectMonsterRoute(movement.GetCurrentLayerIndex(), start, start + Vector3.forward * 2f), Is.True);
            scene.GetActorGameEntity(0).Transform.Position = start + Vector3.right * 200f;
            Camera.main.transform.position = start + new Vector3(0, 15, 15);
            Camera.main.transform.LookAt(start);
            enemy.Transform.Position = start;
            enemy.Transform.Forward = Vector3.forward;

            // Small, repeated turns can form a circle without a single sharp reversal.
            // This slow monster cannot reach the end of its first leg in two seconds.
            for (int tick = 0; tick < 120; tick++)
            {
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);
                Assert.That(Vector3.Dot(enemy.Transform.Forward, Vector3.forward), Is.GreaterThan(.999f));
            }
            Assert.That(enemy.Transform.Position.z - start.z, Is.GreaterThan(1.4f));

            // At 1 ms the first step falls below Unity's Vector3 equality tolerance.
            Call(gameplay, "ForgetFieldMonster", id);
            enemy.Transform.Position = start;
            enemy.Transform.Forward = Vector3.forward;
            for (int tick = 0; tick < 120; tick++)
                Call(gameplay, "UpdateFieldMonsters", .001f);
            Assert.That(enemy.Transform.Position.z - start.z, Is.GreaterThan(.035f));
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterWanderKeepsLocalCenterAcrossRepeatedSlotRestores()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
#if PAL3
            var scene = SceneStorageLoad("m01", "3");
            const int id = 14;
#elif PAL3A
            var scene = SceneStorageLoad("m12", "1");
            const int id = 25;
#endif
            var gameplay = Get<PlayerGamePlayManager>();
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            int layer = movement.GetCurrentLayerIndex();
            var nav = map.GetLayer(layer);
            // A displaced legacy actor beyond its leash must patrol locally.
            Vector3 FindLocalCenter()
            {
                for (int i = 0; i < nav.Tiles.Length; i += 3)
                {
                    var cell = new Vector2Int(i % nav.Width, i / nav.Width);
                    if (!map.IsMonsterTileWalkable(cell, layer))
                        continue;
                    var point = map.GetWorldPosition(cell, layer);
                    if (Vector3.Distance(point, movement.SpawnPosition) > 30f &&
                        Vector3.Distance(point, scene.GetActorGameEntity(0).Transform.Position) > 30f &&
                        map.HasDirectMonsterRoute(layer, point, point + Vector3.forward * 2f) &&
                        map.HasDirectMonsterRoute(layer, point, point + Vector3.right * 2f))
                        return point;
                }
                throw new AssertionException("Expected an open area outside the pursuit leash.");
            }

            Vector3 center = FindLocalCenter();
            enemy.Transform.Position = center;
            void Tick()
            {
                Camera.main.transform.position = center + new Vector3(0, 15, 15);
                Camera.main.transform.LookAt(center);
                Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
            }

            Tick();
            for (int pass = 0; pass < 2; pass++)
            {
                float Distance() => Vector2.Distance(new Vector2(center.x, center.z),
                    new Vector2(enemy.Transform.Position.x, enemy.Transform.Position.z));
                for (int tick = 0; tick < 360 && Distance() < .8f; tick++)
                    Tick();
                Assert.That(Distance(), Is.InRange(.8f, 2.01f));
                if (pass == 1)
                    Call(gameplay, "StandDownFieldMonsters", true);
                Assert.That(Get<State.SaveManager>().SaveGameStateToSlot(99), Is.True);
                var snapshot = ObjectMovementRead99();
                Assert.That(snapshot.Version, Is.EqualTo(State.GameSaveSnapshot.WanderCenterVersion));
                var actor = snapshot.Actors[id];
                Assert.That(actor.HasMonsterReturn, Is.False);
                Assert.That(actor.GameBoxWanderCenter.HasValue, Is.True);
                actor.MonsterReturningHome = true;
                Assert.That((bool)Call(Get<State.SaveManager>(), "ValidateSnapshot", snapshot), Is.False);
                actor.MonsterReturningHome = false;
                actor.GameBoxWanderCenter = (center + Vector3.right * 20f).ToGameBoxPosition();
                Assert.That((bool)Call(Get<State.SaveManager>(), "ValidateSnapshot", snapshot), Is.False);
                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                enemy = scene.GetActorGameEntity(id);
                Tick();
                var local = gameplay.GetWanderCenter(id, enemy.Transform.Position, layer);
                Assert.That(local.HasValue, Is.True);
                var restored = local.Value;
                Assert.That(Vector2.Distance(new Vector2(center.x, center.z), new Vector2(restored.x, restored.z)),
                    Is.LessThan(.001f), $"Local center drifted on restore {pass + 1}");
                Assert.That(gameplay.HasPendingMonsterReturn(id), Is.False);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterWanderResumesInsideItsRadius()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "3");
            const int id = 14;
#elif PAL3A
            var scene = SceneStorageLoad("m12", "1");
            const int id = 25;
#endif
            const float radius = 2f;
            var gameplay = Get<PlayerGamePlayManager>();
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            var home = movement.SpawnPosition;
            var map = scene.GetTilemap();
            int layer = movement.GetCurrentLayerIndex();
            var heading = Vector3.forward;
            for (int i = 1; i < 16 && !map.HasDirectMonsterRoute(layer, home, home + heading * (radius + .3f)); i++)
                heading = Quaternion.Euler(0, i * 22.5f, 0) * Vector3.forward;
            Assert.That(map.HasDirectMonsterRoute(layer, home, home + heading * (radius + .3f)), Is.True);
            scene.GetActorGameEntity(0).Transform.Position = home + Vector3.right * 200f;
            Camera.main.transform.position = home + new Vector3(0, 15, 15);
            Camera.main.transform.LookAt(home);
            enemy.Transform.Position = home + heading * radius;
            enemy.Transform.Forward = heading;
            for (int i = 0; i < 4; i++)
            {
                movement.PauseMovement();
                Call(gameplay, "UpdateFieldMonsters", .1f);
                movement.ResumeMovement();
                // A very short frame must not cache an outward probe for the next tick.
                if (i == 0)
                    Call(gameplay, "UpdateFieldMonsters", .0001f);
                Call(gameplay, "UpdateFieldMonsters", .1f);
                var offset = enemy.Transform.Position - home;
                offset.y = 0;
                Assert.That(offset.magnitude, Is.LessThanOrEqualTo(radius + .001f));
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MonsterWanderRetriesTheShortBendWhenABarrierOpens()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m01", "1");
            const int id = 14;
            var gameplay = Get<PlayerGamePlayManager>();
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            int layer = movement.GetCurrentLayerIndex();
            var saved = map.GetWorldPosition(new Vector2Int(221, 154), layer);
            enemy.Transform.Position = movement.RestoreMonsterPosition(saved);
            scene.GetActorGameEntity(0).Transform.Position = saved + Vector3.right * 200f;
            Camera.main.transform.position = saved + new Vector3(0, 15, 15);
            Camera.main.transform.LookAt(saved);
            var layers = (NavLayer[])Field(map, "_layers");
            var original = (NavLayer[])layers.Clone();
            try
            {
                // Toggle the floor under the spawn without opening a line of sight.
                var tile = map.GetTilePosition(movement.SpawnPosition, layer);
                layers[layer].Tiles = (NavTile[])original[layer].Tiles.Clone();
                int index = tile.x + tile.y * layers[layer].Width;
                layers[layer].Tiles[index].FloorType = FloorType.Soil;
                layers[layer].Tiles[index].IsObstacle = true;
                Assert.That(map.IsMonsterTileWalkable(tile, layer), Is.False);
                Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                Assert.That(gameplay.HasPendingMonsterReturn(id), Is.False);
                Call(gameplay, "StandDownFieldMonsters", true);
                map.MarkFloorTypeAsObstacle(FloorType.Soil, false);
                Assert.That(map.IsMonsterTileWalkable(tile, layer), Is.True);
                Assert.That(map.HasDirectMonsterRoute(layer, saved, movement.SpawnPosition), Is.False);
                Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                Assert.That(gameplay.HasPendingMonsterReturn(id), Is.True);
                Assert.That(gameplay.ShouldSaveMonsterReturn(id), Is.False);
            }
            finally
            {
                original.CopyTo(layers, 0);
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterWanderRecoversAroundACornerWithoutTakingALongDetour()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "1");
            const int id = 14;
            var savedTile = new Vector2Int(221, 154);
#elif PAL3A
            var scene = SceneStorageLoad("m12", "1");
            const int id = 25;
            var savedTile = new Vector2Int(188, 224);
#endif
            var gameplay = Get<PlayerGamePlayManager>();
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            int layer = movement.GetCurrentLayerIndex();
            var saved = map.GetWorldPosition(savedTile, layer);
            Assert.That(movement.RestoreMonsterPosition(saved), Is.EqualTo(saved));
            Assert.That(map.HasDirectMonsterRoute(layer, saved, movement.SpawnPosition), Is.False);
#if PAL3A
            var route = new Queue<Vector3>();
            map.BuildMonsterRoute(layer, saved, movement.SpawnPosition, route, searchRange: 20f);
            Assert.That(route, Is.Empty);
            map.BuildMonsterRoute(layer, saved, movement.SpawnPosition, route);
            Assert.That(route, Is.Not.Empty, "The long route must still be available to pursuit and patrol.");
#endif
            enemy.Transform.Position = saved;
            enemy.Transform.Forward = Vector3.forward;
            scene.GetActorGameEntity(0).Transform.Position = saved + Vector3.right * 200f;
            var wander = (IDictionary)Field(gameplay, "_wanderTargets");
#if PAL3A
            // Open a short way home, then close it while the game is paused.
            var layers = (NavLayer[])Field(map, "_layers");
            var original = layers[layer];
            var homeTile = map.GetTilePosition(movement.SpawnPosition, layer);
            try
            {
                layers[layer].Tiles = (NavTile[])original.Tiles.Clone();
                for (int x = Math.Min(savedTile.x, homeTile.x); x <= Math.Max(savedTile.x, homeTile.x); x++)
                {
                    for (int y = Math.Min(savedTile.y, homeTile.y); y <= Math.Max(savedTile.y, homeTile.y); y++)
                        layers[layer].Tiles[x + y * original.Width] = original.Tiles[savedTile.x + savedTile.y * original.Width];
                }
                Assert.That(Call(gameplay, "TryStartWanderReturn", id, map, movement, saved, 20f), Is.True);
                Assert.That(gameplay.ShouldSaveMonsterReturn(id), Is.False, "Reload must not promote a local route to a chase.");
                Call(gameplay, "StandDownFieldMonsters", true);
            }
            finally
            {
                layers[layer] = original;
            }
#endif
            bool routed = false;
            float distance = 0f;
            for (int tick = 0; tick < 600; tick++)
            {
                var position = enemy.Transform.Position;
                Camera.main.transform.position = position + new Vector3(0, 15, 15);
                Camera.main.transform.LookAt(position);
                Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(layer));
                Assert.That(map.IsMonsterTileWalkable(movement.GetTilePosition(), layer), Is.True);
                distance += Vector3.Distance(position, enemy.Transform.Position);
#if PAL3A
                // Interrupt immediately and again in mid-stride. Each resume must
                // keep the original center, even if the actor is now at its edge.
                if (tick % 31 == 0)
                {
                    Call(gameplay, "StandDownFieldMonsters", tick % 2 == 0);
                    Assert.That(gameplay.HasPendingMonsterReturn(id), Is.False);
                    movement.PauseMovement();
                    Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                    movement.ResumeMovement();
                }
                // The other side of this wall is about 190 units away by road.
                Assert.That(Vector3.Distance(enemy.Transform.Position, saved), Is.LessThan(2.1f));
#endif
                if (gameplay.HasPendingMonsterReturn(id))
                {
                    routed = true;
                    Assert.That(wander.Contains(id), Is.False);
                }
                else if (routed)
                    break;
            }
            Assert.That(distance, Is.GreaterThan(2f));
            Assert.That(wander.Contains(id), Is.True);
#if PAL3
            Assert.That(routed, Is.True);
            Assert.That(Vector3.Distance(enemy.Transform.Position, movement.SpawnPosition), Is.LessThan(.1f));
            Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
            Assert.That(movement.FieldVelocity.magnitude, Is.Positive);
#elif PAL3A
            Assert.That(routed, Is.False);
            foreach (bool combat in new[] { true, false })
            {
                Call(gameplay, "StandDownFieldMonsters", combat);
                Assert.That(gameplay.HasPendingMonsterReturn(id), Is.False, "A local patrol must not save a cross-map return.");
                for (int tick = 0; tick < 60; tick++)
                {
                    Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                    Assert.That(gameplay.HasPendingMonsterReturn(id), Is.False);
                }
                Assert.That(wander.Contains(id), Is.True);
            }
#endif
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterWanderStaysOnFloorAndYieldsToScriptAndPursuit()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "1");
            const int id = 14;
            const float cap = 25f;
#elif PAL3A
            var scene = SceneStorageLoad("m12", "1");
            const int id = 25;
            const float cap = 50f;
#endif
            var gameplay = Get<PlayerGamePlayManager>();
            var wander = (IDictionary)Field(gameplay, "_wanderTargets");
            var player = scene.GetActorGameEntity(0);
            var enemy = scene.GetActorGameEntity(id);
            var movement = enemy.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            int layer = movement.GetCurrentLayerIndex();
            var home = map.GetWorldPosition(movement.GetTilePosition(), layer);
            Assert.That(scene.GetActor(id).Info.Path.NumberOfWaypoints, Is.Zero);
            enemy.Transform.Position = home;
            player.Transform.Position = home + Vector3.right * 200f;
            Camera.main.transform.position = home + new Vector3(0f, 15f, 15f);
            Camera.main.transform.LookAt(home);
            void Tick() => Call(gameplay, "UpdateFieldMonsters", 1f / 30f);

            Tick();
            Assert.That(wander.Contains(id), Is.True);
            Assert.That(enemy.Transform.Position, Is.Not.EqualTo(home));
            Assert.That(movement.FieldVelocity.magnitude, Is.InRange(.1f, 4.01f));
            // Direct placement does not enter scripted locomotion. It must
            // still retire the previous destination before a same-frame pause.
            var tile = map.GetTilePosition(home, layer);
            movement.Execute(new ActorSetTilePositionCommand(id, tile.x, tile.y));
            Assert.That(wander.Contains(id), Is.False);
            Assert.That(movement.FieldVelocity, Is.EqualTo(Vector3.zero));
            Tick();
            Assert.That(wander.Contains(id), Is.True);
            var paused = enemy.Transform.Position;
            Camera.main.transform.Rotate(0f, 180f, 0f);
            Tick();
            Assert.That(enemy.Transform.Position, Is.EqualTo(paused));
            Camera.main.transform.LookAt(home);
            Call(gameplay, "StandDownFieldMonsters", false);
            Assert.That(wander.Contains(id), Is.False);
            Assert.That(movement.FieldVelocity, Is.EqualTo(Vector3.zero));
            Assert.That(((IDictionary)Field(gameplay, "_returningMonsters")).Contains(id), Is.True);

            Call(movement, "BeginScriptedMovement");
            Tick();
            Assert.That(enemy.Transform.Position, Is.EqualTo(paused));
            Assert.That(wander.Contains(id), Is.False);
            Call(movement, "CompletePathSearch", Engine.Navigation.EndOfPathActionType.Idle, false);
            string walk = scene.GetActor(id).GetMovementAction(MovementMode.Walk);
            Pal3.Instance.Execute(new ActorPerformActionCommand(id, walk, -1));
            Tick();
            Assert.That(enemy.Transform.Position, Is.EqualTo(paused));
            Assert.That(wander.Contains(id), Is.False);
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(id));
            for (int i = 0; i < 180; i++)
            {
                Tick();
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(layer));
                Assert.That(map.IsMonsterTileWalkable(movement.GetTilePosition(), layer), Is.True);
                Assert.That(movement.FieldVelocity.magnitude, Is.LessThanOrEqualTo(cap + .001f));
            }

            Assert.That(wander.Contains(id), Is.True);
            enemy.Transform.Position = home;
            Tick();
            player.Transform.Position = home + Vector3.right;
            Tick();
            Assert.That(wander.Contains(id), Is.False);
            Assert.That(((IDictionary)Field(gameplay, "_pursuingMonsters")).Contains(id), Is.True);
            Assert.That(gameplay.ShouldSaveMonsterReturn(id), Is.True);
            player.Transform.Position = home + Vector3.right * 200f;
            Call(gameplay, "StandDownFieldMonsters", false);
            for (int frame = 0; frame < 180 && !wander.Contains(id); frame++)
                Tick();
            Assert.That(wander.Contains(id), Is.True, "Roaming resumes after the chase ends.");
            Assert.That(((IDictionary)Field(gameplay, "_returningMonsters")).Contains(id), Is.False);
            Assert.That(Vector3.Distance(enemy.Transform.Position, movement.SpawnPosition), Is.LessThan(.1f));
            Tick();
            Assert.That(movement.FieldVelocity.magnitude, Is.Positive);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterChaseAndReturnTakeTheOpenSideOfASteepLedge()
        {
            yield return BootAndEnter();
            var scene = PatrolOwnershipLoadMazeScene();
            using var fixture = new MonsterReturnFixture(scene);
            fixture.Prepare();
            var movement = fixture.Entity.GetComponent<ActorMovementController>();
            int layer = movement.GetCurrentLayerIndex();
            var map = scene.GetTilemap();
            var nav = map.GetLayer(layer);
            var home = map.GetTilePosition(fixture.Home, layer);
            var start = map.GetWorldPosition(home, layer);
            var ledge = home + Vector2Int.right;
            var goal = ledge + Vector2Int.right;

            // Modify only the fixture's copy of the NAV. The middle cell
            // has ground but cannot be stepped onto from either side.
            var floor = nav.Tiles[home.x + home.y * nav.Width];
            for (int x = home.x; x <= goal.x; x++)
            {
                for (int y = home.y - 1; y <= home.y + 1; y++)
                    nav.Tiles[x + y * nav.Width] = floor;
            }
            nav.Tiles[ledge.x + ledge.y * nav.Width].GameBoxYPosition += 80f;
            fixture.Entity.Transform.Position = start;
            // A previously queued step can become invalid when the floor changes.
            var raised = map.GetWorldPosition(ledge, layer);
            Assert.That(movement.MoveTowardsOnCurrentLayer(raised, MovementMode.Walk, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Blocked));
            Assert.That(fixture.Entity.Transform.Position, Is.EqualTo(start));
            fixture.Player.Transform.Position = map.GetWorldPosition(goal, layer);
            fixture.FocusMonster();
            Approach(fixture.Player.Transform.Position);
            Assert.That(fixture.Pursuits.Contains(fixture.Enemy.Id), Is.True);

            fixture.Player.Transform.Position = fixture.Home + Vector3.right * 200f;
            Call(fixture.Gameplay, "StandDownFieldMonsters", false);
            Approach(fixture.Home);
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);

            void Approach(Vector3 target)
            {
                for (int frame = 0; frame < 100; frame++)
                {
                    Call(fixture.Gameplay, "UpdateFieldMonsters", .05f);
                    var position = fixture.Entity.Transform.Position;
                    Assert.That(map.GetTilePosition(position, layer), Is.Not.EqualTo(ledge));
                    if (Vector3.Distance(position, target) < .001f)
                        return;
                }
                Assert.Fail($"Monster stalled at {fixture.Entity.Transform.Position} instead of reaching {target}.");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterReturnRecoversWhenATemporaryNavigationBlockIsRemoved()
        {
            yield return BootAndEnter();
            using var fixture = new MonsterReturnFixture(PatrolOwnershipLoadMazeScene());
            fixture.Prepare();
            fixture.BlockHome(true);
            var originalRoute = new Queue<Vector3>(new[] { fixture.Home });
            fixture.Returns[fixture.Enemy.Id] = originalRoute;

            Vector3 blockedPosition = fixture.Entity.Transform.Position;
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
            Assert.That(Vector3.Distance(fixture.Entity.Transform.Position, blockedPosition), Is.LessThan(0.001f),
                "The temporary NAV obstacle must actually block the already-planned return step.");
            Assert.That(fixture.Animation.IsCurrentActionIdleAction(), Is.True);
            Assert.That(fixture.Returns[fixture.Enemy.Id], Is.SameAs(originalRoute));
            Assert.That(originalRoute.Count, Is.EqualTo(1));
            Assert.That(originalRoute.Peek(), Is.EqualTo(fixture.Home),
                "A transient blocker must retain the next waypoint instead of launching another full-grid path search.");

            fixture.BlockHome(false);
            var idleToken = PatrolOwnershipAnimationToken(fixture.Animation);
            for (int i = 0; i < 100; i++)
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
            Assert.That(fixture.Entity.Transform.Position, Is.EqualTo(blockedPosition),
                "The blocked step must wait for its cooldown even when it becomes traversable within the same Unity frame.");
            Assert.That(PatrolOwnershipAnimationToken(fixture.Animation), Is.SameAs(idleToken),
                "Cooldown ticks must not repeatedly restart walk/idle animations.");
            float deadline = Time.realtimeSinceStartup + 3f;
            while (Time.realtimeSinceStartup < deadline && fixture.Returns.Contains(fixture.Enemy.Id))
            {
                fixture.FocusMonster();
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 30f);
                if (fixture.Returns.Contains(fixture.Enemy.Id))
                {
                    Assert.That(fixture.Returns[fixture.Enemy.Id], Is.SameAs(originalRoute));
                    Assert.That(originalRoute.Count, Is.EqualTo(1));
                    Assert.That(originalRoute.Peek(), Is.EqualTo(fixture.Home),
                        "Recovery must not insert another start-tile waypoint or allocate a replacement path.");
                }
                yield return null;
            }

            Assert.That(Vector3.Distance(fixture.Entity.Transform.Position, fixture.Home), Is.LessThan(0.001f),
                "A blocked existing route must finish returning home after its temporary obstruction clears.");
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(originalRoute.Count, Is.Zero);
            Assert.That(((IDictionary)Field(fixture.Gameplay, "_monsterReturnReplanAt")).Contains(fixture.Enemy.Id), Is.False,
                "Normal arrival must clear a previously active retry deadline.");
            Assert.That(fixture.Animation.IsCurrentActionIdleAction(), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterReturnReleasesAPermanentlyBlockedWaypointAfterRetry()
        {
            yield return BootAndEnter();
            using var fixture = new MonsterReturnFixture(PatrolOwnershipLoadMazeScene());
            fixture.Prepare();
            fixture.BlockHome(true);
            fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>(new[] { fixture.Home });
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 30f);
            var retry = (IDictionary)Field(fixture.Gameplay, "_monsterReturnReplanAt");
            Assert.That(retry.Contains(fixture.Enemy.Id), Is.True);
            retry[fixture.Enemy.Id] = Time.time;
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 30f);
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(retry.Contains(fixture.Enemy.Id), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterReturnPreservesZeroSpeedArrivalDetectionAndStandDownBoundaries()
        {
            yield return BootAndEnter();
            using var fixture = new MonsterReturnFixture(PatrolOwnershipLoadMazeScene());
            fixture.Prepare();
            var retryTimes = (IDictionary)Field(fixture.Gameplay, "_monsterReturnReplanAt");

            fixture.SetMoveSpeed(0);
            var movement = fixture.Entity.GetComponent<ActorMovementController>();
            movement.FieldVelocity = Vector3.forward * 160f;
            fixture.Gameplay.RestoreMonsterReturn(fixture.Enemy.Id);
            Vector3 stationary = fixture.Entity.Transform.Position;
            for (int i = 0; i < 10; i++)
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 30f);
            Assert.That(fixture.Entity.Transform.Position, Is.EqualTo(stationary));
            Assert.That(movement.FieldVelocity, Is.EqualTo(Vector3.zero));
            Assert.That(fixture.Animation.IsCurrentActionIdleAction(), Is.True);
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);

            fixture.SetMoveSpeed(3);
            fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>(new[] { fixture.Home });
            for (int step = 0; step < 6 && fixture.Returns.Contains(fixture.Enemy.Id); step++)
            {
                Vector3 before = fixture.Entity.Transform.Position;
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
                Assert.That(Vector3.Distance(before, fixture.Entity.Transform.Position), Is.LessThanOrEqualTo(.901f));
            }
            Assert.That(Vector3.Distance(fixture.Entity.Transform.Position, fixture.Home), Is.LessThan(0.001f));
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);

            BlockReturnStep();
            fixture.Player.Transform.Position = fixture.Away + Vector3.right;
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 60f);
            Assert.That(fixture.Pursuits.Contains(fixture.Enemy.Id), Is.True,
                "A live return cooldown must not starve close-range reacquisition.");
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);

            BlockReturnStep();
            Call(fixture.Gameplay, "StandDownFieldMonsters", false);
            Assert.That(fixture.Pursuits.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(fixture.Animation.IsCurrentActionIdleAction(), Is.True);
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False,
                "Stand-down must clear an active cooldown before the empty route is rebuilt.");

            BlockReturnStep();
            Call(fixture.Gameplay, "ResetFieldItemPresentation");
            Assert.That(fixture.Pursuits.Count, Is.Zero);
            Assert.That(fixture.Returns.Count, Is.Zero);
            Assert.That(retryTimes.Count, Is.Zero);

            BlockReturnStep();
            try
            {
                fixture.Enemy.IsActive = false;
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 60f);
                Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);
                Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);
            }
            finally
            {
                fixture.Enemy.IsActive = true;
            }

            void BlockReturnStep()
            {
                fixture.Pursuits.Clear();
                fixture.Entity.Transform.Position = fixture.Away;
                fixture.Player.Transform.Position = fixture.Home + Vector3.right * 200f;
                fixture.BlockHome(true);
                fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>(new[] { fixture.Home });
                fixture.FocusMonster();
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
                Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.True);
                Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.True,
                    "The cleanup probes must begin with an actual blocked move and a live retry deadline.");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterReturnInitiallyUnreachableHomeKeepsLegacyReleaseWithoutRepeatedSearches()
        {
            yield return BootAndEnter();
            using var fixture = new MonsterReturnFixture(PatrolOwnershipLoadMazeScene());
            fixture.Prepare();
            fixture.BlockHome(true);
            fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>();
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 60f);
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False,
                "An initially unreachable home retains the legacy release policy; this patch only recovers interrupted existing routes.");
            var retryTimes = (IDictionary)Field(fixture.Gameplay, "_monsterReturnReplanAt");
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);
            Vector3 stationary = fixture.Entity.Transform.Position;
            fixture.BlockHome(false);
            for (int i = 0; i < 100; i++)
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 60f);
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(fixture.Entity.Transform.Position, Is.EqualTo(stationary));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterReturnFailedHomeDoesNotStarveAuthoredPatrol()
        {
            yield return BootAndEnter();
            using var fixture = new MonsterReturnFixture(PatrolOwnershipLoadMazeScene());
            fixture.Prepare();
            fixture.RestoreAuthoredBehaviour();
            fixture.BlockHome(true);
            fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>(new[] { fixture.Home });
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False,
                "A failed return must hand an authored patrol back to its existing controller.");
            Assert.That(fixture.AuthoredMovementInProgress, Is.True,
                "An existing authored route remains available even if the exact SCN home is temporarily blocked.");
            Assert.That(((IDictionary)Field(fixture.Gameplay, "_monsterReturnReplanAt")).Contains(fixture.Enemy.Id), Is.False);
        }

        private sealed class MonsterReturnFixture : IDisposable
        {
            private readonly ActorController _controller;
            private readonly ActorMovementController _movement;
            private readonly ActorBehaviourType _behaviour;
            private readonly IDictionary<int, CombatActorInfo> _monsterTypes;
            private readonly int _monsterType;
            private readonly CombatActorInfo _monsterInfo;
            private readonly Tilemap _map;
            private readonly NavLayer[] _layers;
            private readonly int _layer;
            private readonly NavLayer _originalLayer;
            private readonly Vector3 _originalEnemy;
            private readonly Vector3 _originalPlayer;
            private readonly int _originalPlayerLayer;
            private readonly Camera _camera;
            private readonly Vector3 _cameraPosition;
            private readonly Quaternion _cameraRotation;

            internal readonly PlayerGamePlayManager Gameplay;
            internal readonly GameActor Enemy;
            internal readonly IGameEntity Entity;
            internal readonly IGameEntity Player;
            internal readonly ActorActionController Animation;
            internal readonly IDictionary Pursuits;
            internal readonly IDictionary Returns;
            internal readonly Vector3 Home;
            internal readonly Vector3 Away;

            internal bool AuthoredMovementInProgress => _movement.IsMovementInProgress();

            internal MonsterReturnFixture(GameScene scene)
            {
                Gameplay = Get<PlayerGamePlayManager>();
                (Enemy, _) = PatrolOwnershipFindPatrolMonster(scene);
                Entity = scene.GetActorGameEntity(Enemy.Id);
                _controller = Entity.GetComponent<ActorController>();
                _movement = Entity.GetComponent<ActorMovementController>();
                _behaviour = _controller.GetCurrentBehaviour();
                Animation = Entity.GetComponent<ActorActionController>();
                Player = scene.GetActorGameEntity(0);
                _originalEnemy = Entity.Transform.Position;
                _originalPlayer = Player.Transform.Position;
                _originalPlayerLayer = Player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
                _layer = _movement.GetCurrentLayerIndex();
                _map = scene.GetTilemap();
                _layers = (NavLayer[])Field(_map, "_layers");
                _originalLayer = _layers[_layer];
                Vector3 home = new GameBoxVector3(Enemy.Info.GameBoxXPosition, Enemy.Info.GameBoxYPosition,
                    Enemy.Info.GameBoxZPosition).ToUnityPosition();
                Vector2Int homeTile = _map.GetTilePosition(home, _layer);
                Assert.That(_map.TryGetTile(homeTile, _layer, out NavTile homeNav) && homeNav.IsWalkable(), Is.True,
                    "The real monster's SCN home must be a walkable NAV tile.");
                home.y = _map.GetWorldPosition(homeTile, _layer).y;
                Home = home;
                Assert.That(PatrolOwnershipTryFindChaseTarget(_map, _layer, Home, out Vector3 away), Is.True,
                    "Expected a clear return corridor near the SCN home, independent of the current authored patrol position.");
                Away = away;
                _monsterTypes = Get<GameResourceProvider>().GetCombatActorInfos();
                _monsterType = (int)Array.Find(Enemy.Info.MonsterIds, id => id != 0);
                _monsterInfo = _monsterTypes[_monsterType];
                Pursuits = (IDictionary)Field(Gameplay, "_pursuingMonsters");
                Returns = (IDictionary)Field(Gameplay, "_returningMonsters");
                _camera = Camera.main;
                _cameraPosition = _camera.transform.position;
                _cameraRotation = _camera.transform.rotation;
            }

            internal void Prepare()
            {
                Assert.That(Vector3.Distance(Home, Away), Is.InRange(0.2f, 4f));
                Vector2Int homeTile = _map.GetTilePosition(Home, _layer);
                Assert.That(_map.TryGetTile(homeTile, _layer, out NavTile nav) && nav.IsWalkable(), Is.True);
                NavLayer isolated = _originalLayer;
                isolated.Tiles = (NavTile[])isolated.Tiles.Clone();
                _layers[_layer] = isolated;
                Pursuits.Clear();
                Returns.Clear();
                _movement.CancelMovement();
                // This fixture isolates the non-authored-patrol branch using a real active monster/model/NAV.
                typeof(ActorController).GetField("_currentBehaviour", Members).SetValue(_controller, ActorBehaviourType.None);
                Entity.Transform.Position = Away;
                Animation.PerformAction(Enemy.GetIdleAction());
                SetMoveSpeed(3);
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, _layer));
                Player.Transform.Position = Home + Vector3.right * 200f;
                FocusMonster();
            }

            internal void FocusMonster()
            {
                _camera.transform.position = Entity.Transform.Position + new Vector3(0f, 15f, 15f);
                _camera.transform.LookAt(Entity.Transform.Position);
            }

            internal void SetMoveSpeed(byte speed)
            {
                CombatActorInfo info = _monsterTypes[_monsterType];
                info.MoveSpeedLevel = speed;
                _monsterTypes[_monsterType] = info;
            }

            internal void RestoreAuthoredBehaviour()
            {
                typeof(ActorController).GetField("_currentBehaviour", Members).SetValue(_controller, _behaviour);
            }

            internal void BlockHome(bool blocked)
            {
                Vector2Int tile = _map.GetTilePosition(Home, _layer);
                NavLayer layer = _layers[_layer];
                layer.Tiles[tile.x + tile.y * layer.Width].IsObstacle = blocked;
            }

            public void Dispose()
            {
                Call(Gameplay, "ResetFieldItemPresentation");
                _layers[_layer] = _originalLayer;
                _monsterTypes[_monsterType] = _monsterInfo;
                _movement.CancelMovement();
                Entity.Transform.Position = _originalEnemy;
                typeof(ActorController).GetField("_currentBehaviour", Members).SetValue(_controller, _behaviour);
                Animation.PerformAction(Enemy.GetIdleAction());
                _controller.ResumeAuthoredPatrol();
                Player.Transform.Position = _originalPlayer;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, _originalPlayerLayer));
                _camera.transform.position = _cameraPosition;
                _camera.transform.rotation = _cameraRotation;
            }
        }
    }
}
