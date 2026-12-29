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
    using Core.Contract.Enums;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class BattlePlayTests : PlayTestBase
    {
        private static void FaultEncounter(BattleManager manager, string reason)
        {
            var context = (BattleContext)Field(manager, "_context");
            LogAssert.Expect(LogType.Error, $"[BattleManager] Battle fault at tick {manager.Session.Tick}, {context}: {reason}");
            manager.Session.Fault(reason);
            manager.Update(0f);
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MonsterContactWaitsForControlAndChecksPlayerFloorUntilSeparation()
        {
            yield return BootAndEnter();
            using var scope = new TitleBattleScope();
            var states = Get<GameStateManager>();
            PrepareRuntimeBattleField(states);
            var scene = Get<SceneManager>().GetCurrentScene();
            var player = scene.GetActorGameEntity(0);
            var guard = scene.GetAllActors().Values.First(actor => actor.Info.Type == ActorType.CombatNpc && actor.IsActive);
            var enemy = scene.GetActorGameEntity(guard.Id);
            var controller = enemy.GetComponent<ActorController>();
            var movement = player.GetComponent<ActorMovementController>();
            var floor = scene.GetTilemap().GetLayer(movement.GetCurrentLayerIndex());
            int index = System.Array.FindIndex(floor.Tiles, tile => tile.DistanceToNearestObstacle == 1);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            var blocked = scene.GetTilemap().GetWorldPosition(new Vector2Int(index % floor.Width, index / floor.Width), movement.GetCurrentLayerIndex());
            Vector3 initialPosition = enemy.Transform.Position;
            blocked.y = player.Transform.Position.y;
            var simulation = Physics.simulationMode;
            try
            {
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                enemy.Transform.Position = blocked;
                Assert.That(movement.CanEncounterAt(blocked), Is.False);
                Call(controller, "OnCollisionEnterGameEntity", player);
                Assert.That(Field(controller, "_deferredEncounterPlayer"), Is.SameAs(player.GetComponent<ActorController>()));
                Call(controller, "OnCollisionExitGameEntity", player);
                enemy.Transform.Position = initialPosition;
                Assert.That(Field(controller, "_deferredEncounterPlayer"), Is.Null);

                // Opcode 204 can make the player dynamic before gameplay resumes. A sleeping
                // contact must then be retried by OnCollisionStay without a second entry.
                Physics.simulationMode = SimulationMode.Script;
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                var body = player.GetComponent<ActorActionController>().GetRigidBody();
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(body.isKinematic, Is.False);
                enemy.Transform.Position = player.Transform.Position + Vector3.right * .1f;
                Assert.That(movement.CanEncounterAt(enemy.Transform.Position), Is.True);
                Physics.SyncTransforms();
                Physics.Simulate(Time.fixedDeltaTime);
                Assert.That(Field(controller, "_deferredEncounterPlayer"), Is.SameAs(player.GetComponent<ActorController>()));
                body.Sleep();
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(body.IsSleeping(), Is.False);
                Physics.Simulate(Time.fixedDeltaTime);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));
                Assert.That(Field(controller, "_deferredEncounterPlayer"), Is.Null);
            }
            finally
            {
                enemy.Transform.Position = initialPosition;
                Physics.SyncTransforms();
                Physics.simulationMode = simulation;
            }
        }
#endif

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PilitangWallEncounterKeepsTheLastWalkablePosition()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m09", "1");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var guard = scene.GetActorGameEntity(27);
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            var settings = Get<GameSettings>();
            bool oldCombat = settings.IsTurnBasedCombatEnabled;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                Vector3 edge = map.GetWorldPosition(new Vector2Int(186, 219), 0);
                Vector3 inward = (map.GetWorldPosition(new Vector2Int(187, 219), 0) - edge).normalized;
                Vector3 start = edge - inward * 0.295f;
                Assert.That(map.TryGetTile(start, 0, out var tile) && tile.IsWalkable(), Is.True);

                // Overlap the real capsules so the solver pushes the player away from the corridor.
                guard.GetComponent<ActorMovementController>().CancelMovement();
                player.Transform.Position = start;
                guard.Transform.Position = edge + inward * 0.18f;
                Physics.SyncTransforms();
                yield return Wait(() => coordinator.HasActiveBattle, "contact at the corridor wall");
                Assert.That(((BattleContext)Field(coordinator, "_activeBattle")).MazeActorId, Is.EqualTo(27));
                var session = manager.Session;
                var actors = (IDictionary)Field(session, "_byId");
                foreach (var enemy in session.Actors.Where(actor => actor.Side == global::Pal3.Battle.BattleSide.Enemy))
                {
                    Call(session, "ChangeHp", actors[enemy.Id], -100000, null, 0L, "wall contact", false, false, false);
                }

                for (int i = 0; i < 3000 && coordinator.HasActiveBattle; i++)
                {
                    if (manager.Results != null)
                        manager.SkipResultStep();
                    manager.Update(0.25f);
                    if (i % 4 == 0)
                        yield return null;
                }

                Assert.That(coordinator.HasActiveBattle, Is.False);
                Assert.That(session.Result.Winner, Is.EqualTo(global::Pal3.Battle.BattleSide.Ally));
                yield return new WaitForFixedUpdate();
                Assert.That(Vector3.Distance(player.Transform.Position, start), Is.LessThan(0.01f));
                Call(Get<PlayerGamePlayManager>(), "PlayerActorMoveTowards", inward, MovementMode.Run, 1f / 60f);
                Assert.That(Vector3.Dot(player.Transform.Position - start, inward), Is.GreaterThan(0.1f));
            }
            finally
            {
                settings.IsTurnBasedCombatEnabled = oldCombat;
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PilitangWallSaveCanReturnToTheCorridorWithManualRecovery()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = SceneStorageLoad("m09", "1");
            var saves = Get<SaveManager>();
            var map = scene.GetTilemap();
            Vector3 edge = map.GetWorldPosition(new Vector2Int(186, 219), 0);
            Vector3 inward = (map.GetWorldPosition(new Vector2Int(187, 219), 0) - edge).normalized;
            Vector3 stuck = edge - inward * 0.495f;
            Assert.That(map.TryGetTile(stuck, 0, out var tile) && !tile.IsWalkable(), Is.True);
            scene.GetActorGameEntity(0).Transform.Position = stuck;
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "reload the displaced player");
            scene = Get<SceneManager>().GetCurrentScene();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Assert.That(movement.RecoverStuckPlayer(scene), Does.Contain("已移至"));
            Call(Get<PlayerGamePlayManager>(), "PlayerActorMoveTowards", inward, MovementMode.Run, 1f / 60f);
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(186, 219)));
            Assert.That(player.Transform.Position.y, Is.EqualTo(edge.y).Within(0.01f));

            player.Transform.Position = stuck;
            Assert.That(movement.RecoverStuckPlayer(scene), Does.Contain("已移至"));
            movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
            {
                [0] = (edge + inward, false)
            }, false);
            Call(movement, "OnUpdateGameEntity", 1f / 60f);
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(186, 219)));
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NavEdgeRecoveryStaysOnTheNearSideAndAtPlayerHeight()
        {
            yield return BootAndEnter();
            PrepareRuntimeBattleField(Get<GameStateManager>());
            var scene = Get<SceneManager>().GetCurrentScene();
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var layer = map.GetLayer(0);
            for (int y = 1; y < layer.Height - 1; y++)
            {
                for (int x = 1; x < layer.Width - 1; x++)
                {
                    Vector2Int edge = new(x, y);
                    Vector2Int wall = edge + Vector2Int.right;
                    if (!map.TryGetTile(edge, 0, out var tile) || !tile.IsWalkable() ||
                        !map.TryGetTile(wall, 0, out var obstacle) || obstacle.DistanceToNearestObstacle > 1 ||
                        obstacle.IsObstacle || obstacle.FloorType == FloorType.Jumpable)
                        continue;

                    Vector3 start = map.GetWorldPosition(edge, 0);
                    Vector3 center = map.GetWorldPosition(wall, 0);
                    center.y = start.y;
                    Vector3 displaced = Vector3.Lerp(start, center, 0.8f);
                    if (map.IsPositionInsidePortalArea(displaced, 0) ||
                        (map.GetLayerCount() > 1 && map.IsPositionInsidePortalArea(displaced, 1)))
                        continue;

                    // Simulate a solid edge even in rooms with a continuous one-tile margin.
                    int index = wall.y * layer.Width + wall.x;
                    layer.Tiles[index].DistanceToNearestObstacle = 0;
                    try
                    {
                    player.Transform.Position = displaced;
                    movement.RecoverPlayerAtNavEdge();
                    Assert.That(movement.GetTilePosition(), Is.EqualTo(edge));
                    foreach (Vector3 unchanged in new[] { start, center, displaced + Vector3.up })
                    {
                        player.Transform.Position = unchanged;
                        movement.RecoverPlayerAtNavEdge();
                        Assert.That(player.Transform.Position, Is.EqualTo(unchanged));
                    }

                    }
                    finally
                    {
                        layer.Tiles[index] = obstacle;
                    }
                    yield break;
                }
            }

            Assert.Fail("Expected a solid floor adjoining a wall in the encounter scene.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FailedFieldEncounterPreservesDeadPartyProgressAndOtherEncounterAccess()
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            var settings = Get<GameSettings>();
            var team = Get<TeamManager>();
            var progress = Get<PlayerProgressManager>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            var savedProgress = progress.CaptureProgress();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                PrepareRuntimeBattleField(states);
                ClearTeamMembers(team);
                team.AddActor((PlayerActorId)0);
                team.AddActor((PlayerActorId)1);
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand(0, (int)ActorAttributeType.Hp));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(1, (int)ActorAttributeType.Hp, 0));
                int hp = progress.GetCurrentAttributes(0)[0];
                int money = Get<InventoryManager>().GetTotalMoney();
                var scene = Get<SceneManager>().GetCurrentScene();
                var enemies = scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc && actor.IsActive).Take(2).ToArray();
                Assert.That(enemies.Length, Is.EqualTo(2));
                var player = scene.GetActorGameEntity(0);
                player.Transform.Position = scene.GetActorGameEntity(enemies[0].Id).Transform.Position;
                Physics.SyncTransforms();
                coordinator.Execute(new BattleActorCollideWithPlayerActorNotification(enemies[0].Id, 0));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));
                Assert.That(manager.Session, Is.Not.Null);
                FaultEncounter(manager, "encounter recovery progress regression");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True);
                Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(hp));
                Assert.That(progress.GetCurrentAttributes(1)[0], Is.Zero);
                Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
                Assert.That(enemies[0].IsActive, Is.True);
                coordinator.Execute(new BattleActorCollideWithPlayerActorNotification(enemies[0].Id, 0));
                Assert.That(coordinator.HasActiveBattle, Is.False);
                var failedMonster = scene.GetActorGameEntity(enemies[0].Id);
                Vector3 failedMonsterPosition = failedMonster.Transform.Position;
                failedMonster.Transform.Position += new Vector3(20f, 0f, 0f);
                Physics.SyncTransforms();
                yield return null;
                failedMonster.Transform.Position = failedMonsterPosition;
                Physics.SyncTransforms();
                coordinator.Execute(new BattleActorCollideWithPlayerActorNotification(enemies[0].Id, 0));
                Assert.That(coordinator.HasActiveBattle, Is.False,
                    "The monster moving away and back must not rearm an encounter for a stationary player.");
                coordinator.Execute(new BattleActorCollideWithPlayerActorNotification(enemies[1].Id, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(((BattleContext)Field(coordinator, "_activeBattle")).MazeActorId, Is.EqualTo(enemies[1].Id));
                Call(coordinator, "CancelActiveBattle", true, false);
                states.TryGoToState(GameState.Gameplay);
                player.Transform.Position += new Vector3(20f, 0f, 0f);
                Physics.SyncTransforms();
                yield return null;
                coordinator.Execute(new BattleActorCollideWithPlayerActorNotification(enemies[0].Id, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True, "Separating must allow the original monster to be retried.");
                Assert.That(((BattleContext)Field(coordinator, "_activeBattle")).MazeActorId, Is.EqualTo(enemies[0].Id));
            }
            finally
            {
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                states.TryGoToState(GameState.Gameplay);
                progress.RestoreProgress(savedProgress);
                settings.IsTurnBasedCombatEnabled = previousCombat;
            }
        }
    }
}
