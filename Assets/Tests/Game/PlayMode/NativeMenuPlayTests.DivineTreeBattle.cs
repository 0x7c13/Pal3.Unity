// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using GameSystems.Battle;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Model = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreePortalCountdownDoesNotCommitAnInteractionDuringBattle()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m16", "5");
            var portal = scene.GetAllSceneObjects().Values.OfType<DivineTreePortalObject>().First(obj => obj.IsActivated);
            var platform = portal.GetGameEntity().GetComponent<StandingPlatformController>();
            var exceptions = new System.Collections.Generic.List<string>();
            void Record(string message, string stack, LogType type)
            {
                if (type == LogType.Exception)
                    exceptions.Add(message + "\n" + stack);
            }
            Application.logMessageReceived += Record;
            int entered = 0;
            int exited = 0;
            void Entered(object sender, Engine.Core.Abstraction.IGameEntity actor) => entered++;
            void Exited(object sender, Engine.Core.Abstraction.IGameEntity actor) => exited++;
            platform.OnPlayerActorEntered += Entered;
            platform.OnPlayerActorExited += Exited;
            var player = scene.GetActorGameEntity(0);
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            var states = Get<GameStateManager>();
            var settings = Get<GameSettings>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            float previousCapture = Time.captureDeltaTime;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                Time.captureDeltaTime = 1f / 30f;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, platform.LayerIndex));
                player.Transform.Position = new Vector3(portal.GetGameEntity().Transform.Position.x,
                    platform.GetPlatformHeight(), portal.GetGameEntity().Transform.Position.z);
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return null;
                Assert.That(entered, Is.GreaterThan(0), "The real lotus trigger must have started its countdown.");
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                Assert.That((bool)Field(portal, "_isInteractionInProgress"), Is.False);
                var enemy = scene.GetAllActors().Values.First(actor => actor.Info.Type == ActorType.CombatNpc && actor.IsActive);
                coordinator.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, 0));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));
                manager.Session.SetAutomatic(Model.BattleSide.Ally, false);
                manager.Session.SetAutomatic(Model.BattleSide.Enemy, false);
                for (int frame = 0; frame < 120; frame++)
                    yield return null;
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));
                Assert.That((bool)Field(portal, "_isInteractionInProgress"), Is.False,
                    "The field lotus must not commit a deferred transport while its scene is suspended for combat.");
                Call(coordinator, "CancelActiveBattle", true, false);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(Get<SceneManager>().IsOverworldSuspendedForBattle, Is.False);
                for (int frame = 0; frame < 30; frame++)
                    yield return null;
                Assert.That((bool)Field(portal, "_isInteractionInProgress"), Is.False);
                var map = scene.GetTilemap();
                var nav = map.GetLayer(platform.LayerIndex);
                Vector3 origin = player.Transform.Position;
                var away = Enumerable.Range(0, nav.Tiles.Length).Where(index => nav.Tiles[index].IsWalkable())
                    .Select(index => new Vector2Int(index % nav.Width, index / nav.Width))
                    .First(tile => Vector3.Distance(map.GetWorldPosition(tile, platform.LayerIndex), origin) > 15f);
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, away.x, away.y));
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return null;
                Assert.That(exited, Is.GreaterThan(0));
                Assert.That(((System.Threading.CancellationTokenSource)Field(portal, "_cancellationTokenSource")).IsCancellationRequested, Is.True);
                for (int frame = 0; frame < 120; frame++)
                    yield return null;
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                Assert.That((bool)Field(portal, "_isInteractionInProgress"), Is.False,
                    "Leaving the lotus after battle must cancel its remaining countdown.");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                player.Transform.Position = origin;
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return Wait(() => (bool)Field(portal, "_isInteractionInProgress"), "normal lotus countdown still completes after reentry");
                Assert.That(entered, Is.GreaterThan(1));
                SceneStorageLoad("q01", "b");
                for (int frame = 0; frame < 10; frame++)
                    yield return null;
                Assert.That(exceptions, Is.Empty, "Leaving during a lotus interaction must not resume disposed transforms or callbacks.");
            }
            finally
            {
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                Application.logMessageReceived -= Record;
                platform.OnPlayerActorEntered -= Entered;
                platform.OnPlayerActorExited -= Exited;
                if (portal.IsActivated)
                    Pal3.Instance.Execute(new SceneActivateObjectCommand(portal.ObjectInfo.Id, 0));
                states.TryGoToState(GameState.Gameplay);
                Time.captureDeltaTime = previousCapture;
                settings.IsTurnBasedCombatEnabled = previousCombat;
            }
        }
    }
}
#endif
