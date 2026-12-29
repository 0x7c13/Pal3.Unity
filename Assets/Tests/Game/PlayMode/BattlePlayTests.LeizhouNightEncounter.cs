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
    using System.Linq;
    using Actor.Controllers;
    using Camera;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Team;
    using Core.Primitives;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class BattlePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator LeizhouNightCityMonsterPursuesAndStartsRealCombat()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var coordinator = Get<BattleCoordinator>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            float previousCapture = Time.captureDeltaTime;
            Action restoreView = null;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                Time.captureDeltaTime = 1f / 30f;
                GameScene scene = PrepareLeizhouNightEncounter(out restoreView);
                var enemy = scene.GetActorGameEntity(17);
                Vector3 initial = enemy.Transform.Position;
                var pursuits = (IDictionary)Field(Get<PlayerGamePlayManager>(), "_pursuingMonsters");
                for (int frame = 0; frame < 120 && !coordinator.HasActiveBattle; frame++)
                    yield return null;
                Assert.That(coordinator.HasActiveBattle || Vector3.Distance(initial, enemy.Transform.Position) > .1f, Is.True,
                    "The real night-city combat NPC must detect and pursue the nearby player. " +
                    (coordinator.HasActiveBattle ? "Battle already active." : DescribeLeizhouNightGate(scene)));
                yield return Wait(() => coordinator.HasActiveBattle, "night-city pursuit must make real physics contact and enter battle");
                Assert.That(((BattleContext)Field(coordinator, "_activeBattle")).MazeActorId, Is.EqualTo(17));
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Combat));
                Assert.That(Get<BattleManager>().Session, Is.Not.Null);
                Assert.That(pursuits.Contains(11), Is.False);
            }
            finally
            {
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                restoreView?.Invoke();
                settings.IsTurnBasedCombatEnabled = previousCombat;
                Time.captureDeltaTime = previousCapture;
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator LeizhouNightPursuitPreservesOrdinaryNpcCutsceneAndPauseGates()
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var gameplay = Get<PlayerGamePlayManager>();
            Func<bool> previousPause = GameTimeProvider.Instance.PauseRequested;
            Action restoreView = null;
            try
            {
                GameTimeProvider.Instance.PauseRequested = () => true;
                GameScene scene = PrepareLeizhouNightEncounter(out restoreView);
                var enemy = scene.GetActorGameEntity(17);
                Vector3 initial = enemy.Transform.Position;
                var pursuits = (IDictionary)Field(gameplay, "_pursuingMonsters");
                for (int frame = 0; frame < 4; frame++)
                    yield return null;
                Assert.That(enemy.Transform.Position, Is.EqualTo(initial));
                Assert.That(pursuits.Contains(17), Is.False, "Paused field time must not start detection.");
                Assert.That(Get<BattleCoordinator>().HasActiveBattle, Is.False);
                GameTimeProvider.Instance.PauseRequested = previousPause;
                Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
                for (int frame = 0; frame < 4; frame++)
                    yield return null;
                Assert.That(enemy.Transform.Position, Is.EqualTo(initial));
                Assert.That(pursuits.Contains(17), Is.False, "Story control must not start field pursuit.");
                Assert.That(Get<BattleCoordinator>().HasActiveBattle, Is.False);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Pal3.Instance.Execute(new ActorActivateCommand(11, 1));
                var ordinary = scene.GetActorGameEntity(11);
                Assert.That(scene.GetActor(11).Info.Type, Is.EqualTo(ActorType.StoryNpc));
                ordinary.Transform.Position = initial + Vector3.right * 2f;
                Vector3 ordinaryPosition = ordinary.Transform.Position;
                gameplay.Update(1f / 30f);
                Assert.That(pursuits.Contains(17), Is.True, "The same city enemy must detect once ordinary control resumes. " + DescribeLeizhouNightGate(scene));
                Assert.That(pursuits.Contains(11), Is.False, "A nearby ordinary city NPC must not become a chasing monster.");
                Assert.That(ordinary.Transform.Position, Is.EqualTo(ordinaryPosition));
            }
            finally
            {
                GameTimeProvider.Instance.PauseRequested = previousPause;
                states.TryGoToState(GameState.Gameplay);
                restoreView?.Invoke();
            }
        }

        private static string DescribeLeizhouNightGate(GameScene scene)
        {
            var enemy = scene.GetActorGameEntity(17);
            var movement = enemy.GetComponent<ActorMovementController>();
            var player = scene.GetActorGameEntity(0);
            var actor = scene.GetActor(17);
            Vector3 home = new GameBoxVector3(actor.Info.GameBoxXPosition, actor.Info.GameBoxYPosition, actor.Info.GameBoxZPosition).ToUnityPosition();
            home.y = enemy.Transform.Position.y;
            var progress = Get<PlayerProgressManager>();
            object repel = Enum.ToObject(typeof(PlayerProgressManager).GetNestedType("FieldEffects", System.Reflection.BindingFlags.NonPublic), 1);
            return $"state={Get<GameStateManager>().GetCurrentState()} input={Get<PlayerActorManager>().IsPlayerInputEnabled()} control={Get<PlayerActorManager>().IsPlayerActorControlEnabled()} " +
                $"pause={GameTimeProvider.Instance.IsPaused} active={actor.IsActive} " +
                $"layer={movement.GetCurrentLayerIndex()}/{player.GetComponent<ActorMovementController>().GetCurrentLayerIndex()} moving={movement.IsMovementInProgress()} " +
                $"behaviour={enemy.GetComponent<ActorController>().GetCurrentBehaviour()} viewport={Camera.main.WorldToViewportPoint(enemy.Transform.Position)} " +
                $"position={enemy.Transform.Position} player={player.Transform.Position} home={home} homeDistance={Vector3.Distance(home, player.Transform.Position)} repel={Call(progress, "HasFieldEffect", repel)}";
        }

        private static GameScene PrepareLeizhouNightEncounter(out Action restoreView)
        {
            restoreView = null;
            GameScene scene = SceneStorageLoad("q09", "ca");
            Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.OutDoor));
            Assert.That(scene.GetSceneInfo().LightMap, Is.EqualTo(1));
            Assert.That(scene.GetActor(17).Info.Type, Is.EqualTo(ActorType.CombatNpc));
            Assert.That(scene.GetActor(17).Info.InitBehaviour, Is.EqualTo(ActorBehaviourType.None));
            Assert.That(scene.GetActor(17).Info.MonsterIds[0], Is.EqualTo(7346u));
            Assert.That(scene.GetActor(17).IsActive, Is.True);
            var enemy = scene.GetActorGameEntity(17);
            Vector3 home = enemy.Transform.Position;
            var map = scene.GetTilemap();
            var nav = map.GetLayer(0);
            Vector2Int from = map.GetTilePosition(home, 0);
            Vector2Int destination = Enumerable.Range(0, nav.Tiles.Length).Where(index => nav.Tiles[index].IsWalkable())
                .Select(index => new Vector2Int(index % nav.Width, index / nav.Width))
                .Where(tile => Vector3.Distance(map.GetWorldPosition(tile, 0), home) is > 3f and < 4.5f)
                .OrderBy(tile => Mathf.Abs(Vector3.Distance(map.GetWorldPosition(tile, 0), home) - 3.6f))
                .First(tile => map.FindPathToTilePositionThreadSafe(from, tile, 0, new HashSet<Vector2Int>(), requireReachable: true).Length > 0);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, destination.x, destination.y));
            Physics.SyncTransforms();
            var cameraManager = Get<CameraManager>();
            restoreView = cameraManager.BeginManualView(45f);
            Vector3 cameraPosition = home + new Vector3(0f, 15f, 15f);
            cameraManager.SetManualView(cameraPosition, Quaternion.LookRotation(home - cameraPosition), 45f);
            Vector3 viewport = Camera.main.WorldToViewportPoint(home);
            Assert.That(viewport.z, Is.GreaterThan(0f));
            Assert.That(viewport.x, Is.InRange(0f, 1f));
            Assert.That(viewport.y, Is.InRange(0f, 1f));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Get<BattleCoordinator>().HasActiveBattle, Is.False);
            Assert.That(scene.GetActorGameEntity(0).GetComponent<ActorActionController>().GetCollider().bounds
                .Intersects(enemy.GetComponent<ActorActionController>().GetCollider().bounds), Is.False);
            return scene;
        }
    }
}
#endif
