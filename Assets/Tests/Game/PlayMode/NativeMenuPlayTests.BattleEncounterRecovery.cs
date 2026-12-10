// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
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

    public sealed partial class NativeMenuPlayTests
    {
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
                manager.Session.Fault("encounter recovery progress regression");
                manager.Update(0f);
                string expectedFault = _menuExceptions.Single(message => message.StartsWith("[BattleManager] Battle fault at tick ") &&
                    message.Contains(": encounter recovery progress regression\n"));
                _menuExceptions.Remove(expectedFault);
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
