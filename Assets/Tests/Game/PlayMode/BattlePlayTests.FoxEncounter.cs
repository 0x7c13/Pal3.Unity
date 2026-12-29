// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using GamePlay;
    using GameSystems.Battle;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class BattlePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator Pal3GuTengLinM10_5FoxPursuitContactStartsRealBattle()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m10", "5");

            var settings = Get<GameSettings>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            float previousMusic = settings.MusicVolume;
            float previousSfx = settings.SfxVolume;
            var coordinator = Get<BattleCoordinator>();
            var battleManager = Get<BattleManager>();
            var stateManager = Get<GameStateManager>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();

            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;

                GameActor fox = scene.GetActor(25);
                Assert.That(fox, Is.Not.Null, "Expected m10/5 Layer 1 fox NPC 25.");
                Assert.That(fox.Info.Type, Is.EqualTo(ActorType.CombatNpc));
                Assert.That(fox.Name, Is.EqualTo("343"));
                Assert.That(fox.Info.LayerIndex, Is.EqualTo(1));
                Assert.That(fox.Info.MonsterIds[0], Is.EqualTo(7343u));
                Assert.That(fox.IsActive, Is.True);

                var foxEntity = scene.GetActorGameEntity(25);
                var foxAction = foxEntity.GetComponent<ActorActionController>();
                CapsuleCollider foxCollider = foxAction.GetCollider();
                Assert.That(foxCollider, Is.Not.Null);
                Bounds foxIdleBounds = foxAction.GetMeshBounds();
                Assert.That(Mathf.Abs(foxIdleBounds.center.z), Is.GreaterThan(2f),
                    "Real PAL3 343 fox mesh bounds are shifted behind the pivot by its tail.");
                Assert.That(foxCollider.center.x, Is.Zero);
                Assert.That(foxCollider.center.y, Is.EqualTo(foxIdleBounds.center.y).Within(0.001f));
                Assert.That(foxCollider.center.z, Is.Zero,
                    "CombatNpc capsule must stay horizontally centered on the actor origin.");

                // Also verify the other two m10/5 fox actors (NPC 21 and NPC 22) keep centered colliders.
                foreach (int otherFoxId in new[] { 21, 22 })
                {
                    CapsuleCollider otherCollider = scene.GetActorGameEntity(otherFoxId)
                        .GetComponent<ActorActionController>()
                        .GetCollider();
                    Assert.That(otherCollider, Is.Not.Null);
                    Assert.That(otherCollider.center.x, Is.Zero);
                    Assert.That(otherCollider.center.z, Is.Zero);
                }

                // Place Jingtian on the exact sloped Layer 1 tree trunk 6 tiles (3.60 Unity units) from NPC 25:
                // separated beyond the combined capsule radii (2.00) yet inside close detection (6.00).
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, 1));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(playerId, 49, 129));
                Physics.SyncTransforms();

                Assert.That(stateManager.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(coordinator.HasActiveBattle, Is.False);

                yield return new WaitForFixedUpdate();

                // Let normal UpdateFieldMonsters pursuit and real Unity Physics OnCollisionEnter start the battle.
                yield return Wait(
                    () => coordinator.HasActiveBattle &&
                          stateManager.GetCurrentState() == GameState.Combat &&
                          battleManager.Session != null,
                    "m10/5 fox NPC 25 pursuit contact enters real battle");

                var activeContext = (BattleContext)Field(coordinator, "_activeBattle");
                Assert.That(activeContext, Is.Not.Null);
                Assert.That(activeContext.MazeActorId, Is.EqualTo(25));
                Assert.That(activeContext.BattleSceneName, Is.EqualTo("Z24"));
                Assert.That(activeContext.EnemyIds.Any(id => id is 7343u or 7342u), Is.True,
                    "Battle must contain authored monsters from m10/5 NPC 25.");

                AssertQaAudioMuted();
            }
            finally
            {
                if (coordinator.HasActiveBattle)
                {
                    Call(coordinator, "CancelActiveBattle", true, false);
                }

                battleManager.ExitBattle();
                stateManager.TryGoToState(GameState.Gameplay);
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.MusicVolume = previousMusic;
                settings.SfxVolume = previousSfx;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FoxContactDuringCutsceneRequiresContinuedContactWhenPlayerControlResumes()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m10", "5");
            var settings = Get<GameSettings>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            var coordinator = Get<BattleCoordinator>();
            var states = Get<GameStateManager>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            var player = scene.GetActorGameEntity(playerId);
            var fox = scene.GetActorGameEntity(25).GetComponent<ActorController>();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, 1));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(playerId));
                Rigidbody body = player.GetComponent<ActorActionController>().GetRigidBody();
                Assert.That(body.isKinematic, Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));

                foreach (bool separate in new[] { true, false })
                {
                    player.Transform.Position = fox.Transform.Position + Vector3.right * .1f;
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                    Assert.That(coordinator.HasActiveBattle, Is.False);
                    Assert.That(Field(fox, "_deferredEncounterPlayer"), Is.SameAs(player.GetComponent<ActorController>()));
                    if (separate)
                    {
                        // Use the walkable trunk. A blind offset can land outside NAV
                        // and be corrected back into contact before the physics step.
                        Pal3.Instance.Execute(new ActorSetTilePositionCommand(playerId, 49, 129));
                        Physics.SyncTransforms();
                        yield return new WaitForFixedUpdate();
                        Assert.That(Vector3.Distance(player.Transform.Position, fox.Transform.Position), Is.GreaterThan(2));
                        Assert.That(Field(fox, "_deferredEncounterPlayer"), Is.Null);
                    }
                }

                body.Sleep();
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                yield return new WaitForFixedUpdate();
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(((BattleContext)Field(coordinator, "_activeBattle")).MazeActorId, Is.EqualTo(25));
                Assert.That(Field(fox, "_deferredEncounterPlayer"), Is.Null);
                AssertQaAudioMuted();
            }
            finally
            {
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                // Manual cancellation leaves the encounter alive. Move out of the
                // capsule before restoring physics, or teardown itself starts a new fight.
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(playerId, 49, 129));
                Physics.SyncTransforms();
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                settings.IsTurnBasedCombatEnabled = previousCombat;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FaultedContactEncounterDoesNotRestartBeforePlayerSeparates()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m10", "5");
            var settings = Get<GameSettings>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            var states = Get<GameStateManager>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, 1));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(playerId, 49, 129));
                Physics.SyncTransforms();
                yield return Wait(() => coordinator.HasActiveBattle, "real fox contact");
                Assert.That(((BattleContext)Field(coordinator, "_activeBattle")).MazeActorId, Is.EqualTo(25));
                manager.Session.Fault("repeated encounter recovery regression");
                manager.Update(0f);
                string expectedFault = _menuExceptions.Single(message => message.StartsWith("[BattleManager] Battle fault at tick ") &&
                    message.Contains(": repeated encounter recovery regression\n"));
                _menuExceptions.Remove(expectedFault);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(scene.GetActor(25).IsActive, Is.True);
                Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True);
                for (int frame = 0; frame < 20; frame++)
                {
                    yield return new WaitForFixedUpdate();
                    yield return null;
                    Assert.That(coordinator.HasActiveBattle, Is.False,
                        "The same overlapping monster must not immediately restart a faulted encounter.");
                }

                var player = scene.GetActorGameEntity(playerId);
                var map = scene.GetTilemap();
                var layer = map.GetLayer(1);
                Vector3 contactPosition = player.Transform.Position;
                var awayTile = Enumerable.Range(0, layer.Tiles.Length)
                    .Where(index => layer.Tiles[index].IsWalkable())
                    .Select(index => new Vector2Int(index % layer.Width, index / layer.Width))
                    .First(tile => Vector3.Distance(map.GetWorldPosition(tile, 1), contactPosition) > 12f &&
                        !scene.GetAllSceneObjects().Values.Any(item => item.IsActivated && item.ObjectInfo.LayerIndex == 1 &&
                            !item.ObjectInfo.TileMapTriggerRect.IsEmpty && item.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(tile.x, tile.y)));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(playerId, awayTile.x, awayTile.y));
                Vector3 awayPosition = player.Transform.Position;
                Physics.SyncTransforms();
                yield return Wait(() => Get<PlayerActorManager>().LastKnownPosition is { } observed &&
                    Vector3.Distance(observed, awayPosition) < 0.01f, "main game loop observes player separation");
                yield return new WaitForFixedUpdate();
                player.Transform.Position = scene.GetActorGameEntity(25).Transform.Position + new Vector3(0.1f, 0f, 0f);
                Physics.SyncTransforms();
                yield return Wait(() => coordinator.HasActiveBattle, "retry after physical separation");
                Assert.That(((BattleContext)Field(coordinator, "_activeBattle")).MazeActorId, Is.EqualTo(25));
            }
            finally
            {
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                states.TryGoToState(GameState.Gameplay);
                settings.IsTurnBasedCombatEnabled = previousCombat;
            }
        }
    }
}

#endif
