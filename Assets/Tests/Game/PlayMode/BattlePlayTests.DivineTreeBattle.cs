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
    using GamePlay;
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

    public sealed partial class BattlePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreePortalSameLeaderCanStandToAscendOrJumpToDescend()
        {
            yield return BootAndEnter();
            var gameplay = Get<PlayerGamePlayManager>();
            var scenes = Get<SceneManager>();
            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 30f;
                foreach (var (floor, jump, destination) in new[] { ("3", true, "1"), ("3", false, "5"), ("5", true, "3") })
                {
                    var scene = SceneStorageLoad("m16", floor);
                    var lotus = scene.GetAllSceneObjects().Values.OfType<DivineTreePortalObject>().Single(obj => obj.IsActivated);
                    var platform = lotus.GetGameEntity().GetComponent<StandingPlatformController>();
                    var player = scene.GetActorGameEntity(0);
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, platform.LayerIndex));
                    Vector3 center = lotus.GetGameEntity().Transform.Position;
                    player.Transform.Position = new Vector3(center.x, platform.GetPlatformHeight(), center.z);
                    Physics.SyncTransforms();
                    yield return Wait(() => (bool)Call(gameplay, "IsPlayerActorInsideJumpableArea"), "real lotus jump admission");

                    Assert.That((bool)Field(lotus, "_isCountdownPending"), Is.EqualTo(floor == "3"));
                    for (int i = 0; i < (floor == "3" ? 100 : 155); i++)
                        yield return null;
                    Assert.That(scenes.GetCurrentScene(), Is.SameAs(scene));
                    Assert.That((bool)Field(lotus, "_isInteractionInProgress"), Is.False,
                        "Standing for less than four seconds or on a down-only platform cannot trigger travel.");
                    if (jump)
                    {
                        Pal3.Instance.Execute(new PlayerInteractionRequest());
                        Assert.That((bool)Field(lotus, "_isCountdownPending"), Is.False);
                        yield return Wait(() => player.Transform.Position.y > center.y + .2f, "takeoff before descent");
                    }
                    yield return Wait(() => scenes.GetCurrentScene().GetSceneInfo().Is("m16", destination),
                        "destination of the original script on floor " + floor);
                    yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "floor arrival");
                }
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreePortalTapOnTheDeckStartsAJumpAndDescends()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "3");
            var lotus = scene.GetAllSceneObjects().Values.OfType<DivineTreePortalObject>().Single(obj => obj.IsActivated);
            var platform = lotus.GetGameEntity().GetComponent<StandingPlatformController>();
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, platform.LayerIndex));
            Vector3 center = lotus.GetGameEntity().Transform.Position;
            player.Transform.Position = new Vector3(center.x, platform.GetPlatformHeight(), center.z);
            Physics.SyncTransforms();
            yield return Wait(() => (bool)Field(lotus, "_isCountdownPending"), "initial lotus countdown");

            var gameplay = Get<PlayerGamePlayManager>();
            var camera = Camera.main;
            camera.transform.GetPositionAndRotation(out var position, out var rotation);
            var tap = typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members);
            object previousTap = tap.GetValue(gameplay);
            try
            {
                // Aim beside the player's capsule at the platform's trigger.
                Vector3 target = center + Vector3.right * 1.5f;
                camera.transform.SetPositionAndRotation(target + Vector3.up * 5f, Quaternion.Euler(90, 0, 0));
                Physics.SyncTransforms();
                Vector2 screen = camera.WorldToScreenPoint(target);
                Assert.That(Get<Engine.Services.IPhysicsManager>().TryCameraRaycastFromScreenPoint(screen, out var hit), Is.True);
                Assert.That(hit.colliderGameEntity.NativeObject, Is.SameAs(lotus.GetGameEntity().NativeObject));
                tap.SetValue(gameplay, (Vector2?)screen);
                Call(gameplay, "JumpToTapPosition");
                Assert.That((bool)Field(lotus, "_isCountdownPending"), Is.False);
            }
            finally
            {
                tap.SetValue(gameplay, previousTap);
                camera.transform.SetPositionAndRotation(position, rotation);
            }
            yield return Wait(() => player.Transform.Position.y > center.y + .2f, "jump from the tapped deck");
            yield return Wait(() => Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m16", "1"), "lotus descent");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "floor arrival");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DivineTreePortalReactivatedUnderPlayerRestartsCountdownOnce()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "3");
            var lotus = scene.GetAllSceneObjects().Values.OfType<DivineTreePortalObject>().Single(obj => obj.IsActivated);
            var platform = lotus.GetGameEntity().GetComponent<StandingPlatformController>();
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, platform.LayerIndex));
            Vector3 center = lotus.GetGameEntity().Transform.Position;
            player.Transform.Position = new Vector3(center.x, platform.GetPlatformHeight(), center.z);
            Physics.SyncTransforms();
            yield return Wait(() => (float)Field(lotus, "_elapsed") > 0f, "initial lotus countdown");
            var gameplay = Get<PlayerGamePlayManager>();
            int areas = (int)Field(gameplay, "_jumpableAreaEnterCount");
            int id = lotus.ObjectInfo.Id;
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
            Assert.That((bool)Field(lotus, "_isCountdownPending"), Is.False);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            yield return Wait(() => (bool)Field(lotus, "_isCountdownPending"), "new lotus countdown");
            Assert.That((int)Field(gameplay, "_jumpableAreaEnterCount"), Is.EqualTo(areas));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreePortalCountdownDoesNotCommitAnInteractionDuringBattle()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m16", "3");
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
                Assert.That(entered, Is.GreaterThan(0));
                Assert.That((bool)Field(portal, "_isCountdownPending"), Is.True, "The real lotus must have started its countdown.");
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                Assert.That((bool)Field(portal, "_isInteractionInProgress"), Is.False);
                for (int frame = 0; frame < 15; frame++)
                    yield return null;
                float elapsed = (float)Field(portal, "_elapsed");
                Assert.That(elapsed, Is.GreaterThan(0));
                var enemy = scene.GetAllActors().Values.First(actor => actor.Info.Type == ActorType.CombatNpc && actor.IsActive);
                coordinator.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, 0));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));
                manager.Session.SetAutomatic(Model.BattleSide.Ally, false);
                manager.Session.SetAutomatic(Model.BattleSide.Enemy, false);
                for (int frame = 0; frame < 150; frame++)
                    yield return null;
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));
                Assert.That((bool)Field(portal, "_isInteractionInProgress"), Is.False,
                    "The field lotus must not commit a deferred transport while its scene is suspended for combat.");
                Assert.That((float)Field(portal, "_elapsed"), Is.EqualTo(elapsed), "Battle pauses the remaining wait.");
                Call(coordinator, "CancelActiveBattle", true, false);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(Get<SceneManager>().IsOverworldSuspendedForBattle, Is.False);
                for (int frame = 0; frame < 30; frame++)
                    yield return null;
                Assert.That((bool)Field(portal, "_isInteractionInProgress"), Is.False);
                Assert.That((float)Field(portal, "_elapsed"), Is.GreaterThan(elapsed));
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
                for (int frame = 0; frame < 150; frame++)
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
