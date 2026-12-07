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
    using System.Threading;
    using Actor;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Dev;
    using Engine.Core.Abstraction;
    using Engine.Navigation;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private static bool PatrolOwnershipOwnsWalk(ActorActionController animation) =>
            (bool)typeof(ActorActionController).GetField("_fieldMonsterOwnsWalk", Members).GetValue(animation);

        private static CancellationTokenSource PatrolOwnershipAnimationToken(ActorActionController animation)
        {
            object renderer = animation is VertexAnimationActorActionController
                ? Field(animation, "_mv3ModelRenderer")
                : Field(animation, "_skeletalModelRenderer");
            return (CancellationTokenSource)Field(renderer, "_animationCts");
        }

        private static GameScene PatrolOwnershipLoadMazeScene()
        {
#if PAL3
            return SceneStorageLoad("m02", "1");
#elif PAL3A
            return SceneStorageLoad("m12", "1");
#endif
        }

        private static (GameActor Enemy, Vector3 ChaseTarget) PatrolOwnershipFindPatrolMonster(GameScene scene)
        {
            Tilemap tilemap = scene.GetTilemap();
            foreach (GameActor actor in scene.GetAllActors().Values)
            {
                if (!actor.IsActive ||
                    actor.Info.Type != ActorType.CombatNpc ||
                    actor.Info.InitBehaviour != ActorBehaviourType.PathFollow ||
                    actor.Info.Path.NumberOfWaypoints <= 0 ||
                    Array.Find(actor.Info.MonsterIds, value => value != 0) == 0)
                {
                    continue;
                }

                IGameEntity entity = scene.GetActorGameEntity(actor.Id);
                var movement = entity?.GetComponent<ActorMovementController>();
                if (movement == null || !movement.IsMovementInProgress())
                    continue;

                int layer = movement.GetCurrentLayerIndex();
                if (PatrolOwnershipTryFindChaseTarget(tilemap, layer, entity.Transform.Position, out Vector3 chaseTarget))
                    return (actor, chaseTarget);
            }

            Assert.Fail("Expected an active PathFollow CombatNpc with a walkable nearby chase target.");
            return default;
        }

        private static bool PatrolOwnershipTryFindChaseTarget(Tilemap tilemap, int layer, Vector3 origin, out Vector3 target)
        {
            Vector2Int startTile = tilemap.GetTilePosition(origin, layer);
            if (!tilemap.TryGetTile(startTile, layer, out NavTile startNavTile) || !startNavTile.IsWalkable())
            {
                target = default;
                return false;
            }

            Vector2Int[] directions =
            {
                new Vector2Int(1, 0),
                new Vector2Int(-1, 0),
                new Vector2Int(0, 1),
                new Vector2Int(0, -1),
            };

            foreach (Vector2Int direction in directions)
            {
                Vector2Int candidate = startTile;
                int steps = 0;
                for (int step = 1; step <= 4; step++)
                {
                    Vector2Int next = startTile + direction * step;
                    if (!tilemap.TryGetTile(next, layer, out NavTile tile) || !tile.IsWalkable())
                        break;

                    candidate = next;
                    steps = step;
                }

                if (steps >= 2)
                {
                    target = tilemap.GetWorldPosition(candidate, layer);
                    return true;
                }
            }

            target = default;
            return false;
        }

        private static string PatrolOwnershipFindNonWalkAction(GameActor enemy, string walking, string idle)
        {
            var actions = (IDictionary<string, string>)typeof(ActorBase)
                .GetField("_actionNameToFileNameMap", Members)
                .GetValue(enemy);

            return actions.Keys.FirstOrDefault(action =>
                !string.Equals(action, walking, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(action, idle, StringComparison.OrdinalIgnoreCase));
        }

        private static void PatrolOwnershipResetToAuthoredPatrol(IDictionary pursuits,
            IDictionary returns,
            GameActor enemy,
            IGameEntity entity,
            ActorController controller,
            ActorMovementController movement,
            ActorActionController animation,
            Vector3 home)
        {
            pursuits.Clear();
            returns.Clear();
            movement.CancelMovement();
            entity.Transform.Position = home;
            animation.PerformAction(enemy.GetIdleAction());
            controller.ResumeAuthoredPatrol();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PatrolWalkingTakeoverTransfersOwnershipWithoutRestartAndStopsOnOutOfViewBlockedAndMenu()
        {
            yield return BootAndEnter();
            GameScene scene = PatrolOwnershipLoadMazeScene();
            var gameplay = Get<PlayerGamePlayManager>();
            var menu = Get<MainMenu>();
            var states = Get<GameStateManager>();
            (GameActor enemy, Vector3 chaseTarget) = PatrolOwnershipFindPatrolMonster(scene);
            IGameEntity entity = scene.GetActorGameEntity(enemy.Id);
            var controller = entity.GetComponent<ActorController>();
            var movement = entity.GetComponent<ActorMovementController>();
            var animation = entity.GetComponent<ActorActionController>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            IGameEntity player = scene.GetActorGameEntity(playerId);
            Vector3 oldPlayer = player.Transform.Position;
            int oldLayer = player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            Camera camera = Camera.main;
            Vector3 oldCamera = camera.transform.position;
            Quaternion oldRotation = camera.transform.rotation;
            Vector3 home = entity.Transform.Position;
            var pursuits = (IDictionary)Field(gameplay, "_pursuingMonsters");
            var returns = (IDictionary)Field(gameplay, "_returningMonsters");
            string walking = enemy.GetMovementAction(MovementMode.Walk);
            try
            {
                // Authored patrol starts in walking animation without field-monster walk ownership.
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
                CancellationTokenSource patrolToken = PatrolOwnershipAnimationToken(animation);
                Assert.That(patrolToken, Is.Not.Null);
                Assert.That(patrolToken.IsCancellationRequested, Is.False);

                // The very first chase tick can already reach the player and stop,
                // without ever calling StartFieldMonsterWalk.
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, movement.GetCurrentLayerIndex()));
                player.Transform.Position = home;
                camera.transform.position = home + new Vector3(0f, 15f, 15f);
                camera.transform.LookAt(home);
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);
                Assert.That(pursuits.Contains(enemy.Id), Is.True);
                Assert.That(animation.IsCurrentActionIdleAction(), Is.True,
                    "A patrol that stops on its first chase tick must relinquish walking immediately.");
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
                PatrolOwnershipResetToAuthoredPatrol(pursuits, returns, enemy, entity, controller, movement, animation, home);
                patrolToken = PatrolOwnershipAnimationToken(animation);

                // Detecting the player while actively patrolling transfers walk ownership without restarting animation.
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, movement.GetCurrentLayerIndex()));
                player.Transform.Position = chaseTarget;
                camera.transform.position = home + new Vector3(0f, 15f, 15f);
                camera.transform.LookAt(home);
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);

                Assert.That(pursuits.Contains(enemy.Id), Is.True, "Walking patrol monster must enter chase.");
                Assert.That(movement.IsMovementInProgress(), Is.False);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.True,
                    "Takeover from authored patrol walk must claim field-monster walk ownership.");
                Assert.That(PatrolOwnershipAnimationToken(animation), Is.SameAs(patrolToken),
                    "Claiming ownership must not restart the already-playing walk animation.");
                Assert.That(patrolToken.IsCancellationRequested, Is.False);

                // Moving the chasing monster out of camera view must stop walking and switch to idle.
                camera.transform.Rotate(0f, 180f, 0f);
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);
                Assert.That(animation.IsCurrentActionIdleAction(), Is.True,
                    "Chasing monster moved out of view must switch from walking to idle.");
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);

                // Returning to view resumes chase walking; an unreachable/blocked chase target stops to idle.
                camera.transform.Rotate(0f, 180f, 0f);
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.True);

                player.Transform.Position = home + Vector3.right * 500f;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);
                Assert.That(animation.IsCurrentActionIdleAction(), Is.True,
                    "Chasing monster with no reachable route must stop walking to idle.");
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);

                // Fresh patrol walking -> chase takeover -> opening menu must stand down to idle, then resume patrol.
                PatrolOwnershipResetToAuthoredPatrol(pursuits, returns, enemy, entity, controller, movement, animation, home);
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
                CancellationTokenSource menuPatrolToken = PatrolOwnershipAnimationToken(animation);
                Assert.That(menuPatrolToken, Is.Not.Null);
                Assert.That(menuPatrolToken.IsCancellationRequested, Is.False);

                player.Transform.Position = chaseTarget;
                camera.transform.LookAt(entity.Transform.Position);
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);
                Assert.That(pursuits.Contains(enemy.Id), Is.True);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.True);
                Assert.That(PatrolOwnershipAnimationToken(animation), Is.SameAs(menuPatrolToken));

                menu.ShowMenu();
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(animation.IsCurrentActionIdleAction(), Is.True,
                    "Opening the menu must stand down a patrol-turned-chasing monster to idle.");
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
                Assert.That(pursuits.Contains(enemy.Id), Is.False);
                Assert.That(returns.Contains(enemy.Id), Is.True);

                Pal3.Instance.Execute(new ToggleMainMenuRequest());
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                player.Transform.Position = home + Vector3.right * 200f;
                camera.transform.LookAt(entity.Transform.Position);
                for (int step = 0; step < 120 && !movement.IsMovementInProgress(); step++)
                {
                    Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                }

                Assert.That(movement.IsMovementInProgress(), Is.True,
                    "After closing the menu and returning home, authored patrol must resume.");
                Assert.That(returns.Contains(enemy.Id), Is.False);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
            }
            finally
            {
                if (states.GetCurrentState() == GameState.UI)
                    menu.HideMenu();

                PatrolOwnershipResetToAuthoredPatrol(pursuits, returns, enemy, entity, controller, movement, animation, home);
                player.Transform.Position = oldPlayer;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, oldLayer));
                camera.transform.position = oldCamera;
                camera.transform.rotation = oldRotation;
            }

            yield return null;
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PatrolWalkingTakeoverBattlePauseRestoresIdleOrScriptedWalkAndPreservesScriptFiniteAction()
        {
            yield return BootAndEnter();
            GameScene scene = PatrolOwnershipLoadMazeScene();
            var gameplay = Get<PlayerGamePlayManager>();
            var scenes = Get<SceneManager>();
            var states = Get<GameStateManager>();
            (GameActor enemy, Vector3 chaseTarget) = PatrolOwnershipFindPatrolMonster(scene);
            IGameEntity entity = scene.GetActorGameEntity(enemy.Id);
            var controller = entity.GetComponent<ActorController>();
            var movement = entity.GetComponent<ActorMovementController>();
            var animation = entity.GetComponent<ActorActionController>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            IGameEntity player = scene.GetActorGameEntity(playerId);
            Vector3 oldPlayer = player.Transform.Position;
            int oldLayer = player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            Camera camera = Camera.main;
            Vector3 oldCamera = camera.transform.position;
            Quaternion oldRotation = camera.transform.rotation;
            Vector3 home = entity.Transform.Position;
            Func<bool> previousHold = states.HoldsCombatState;
            var pursuits = (IDictionary)Field(gameplay, "_pursuingMonsters");
            var returns = (IDictionary)Field(gameplay, "_returningMonsters");
            string walking = enemy.GetMovementAction(MovementMode.Walk);
            string idle = enemy.GetIdleAction();
            bool suspended = false;
            try
            {
                // Patrol walking -> chase takeover -> battle pause -> post-battle cutscene restores idle.
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
                CancellationTokenSource patrolToken = PatrolOwnershipAnimationToken(animation);

                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, movement.GetCurrentLayerIndex()));
                player.Transform.Position = chaseTarget;
                camera.transform.position = home + new Vector3(0f, 15f, 15f);
                camera.transform.LookAt(home);
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);

                Assert.That(pursuits.Contains(enemy.Id), Is.True);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.True);
                Assert.That(PatrolOwnershipAnimationToken(animation), Is.SameAs(patrolToken));

                states.HoldsCombatState = () => true;
                Assert.That(states.TryGoToState(GameState.Combat), Is.True);
                scenes.SuspendOverworldForBattle(scene);
                suspended = true;

                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.True,
                    "Battle stand-down pauses owned walk without dropping ownership until overworld restore.");
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(patrolToken.IsCancellationRequested, Is.True,
                    "Battle pause must cancel the walk animation playback token.");

                scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                suspended = false;
                states.HoldsCombatState = () => false;
                Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);

                Assert.That(animation.IsCurrentActionIdleAction(), Is.True,
                    "Post-battle restore without a scripted path must switch the paused chase walk to idle.");
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
                Assert.That(PatrolOwnershipAnimationToken(animation).IsCancellationRequested, Is.False);

                // Returning to gameplay lets the monster return home and resume authored patrol.
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                player.Transform.Position = home + Vector3.right * 200f;
                camera.transform.LookAt(entity.Transform.Position);
                for (int step = 0; step < 120 && !movement.IsMovementInProgress(); step++)
                {
                    Call(gameplay, "UpdateFieldMonsters", 1f / 30f);
                }

                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);

                // Battle pause with a pending scripted walk restores live walk playback and releases ownership.
                CancellationTokenSource secondPatrolToken = PatrolOwnershipAnimationToken(animation);
                player.Transform.Position = chaseTarget;
                camera.transform.LookAt(entity.Transform.Position);
                Call(gameplay, "UpdateFieldMonsters", 1f / 60f);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.True);
                Assert.That(PatrolOwnershipAnimationToken(animation), Is.SameAs(secondPatrolToken));

                states.HoldsCombatState = () => true;
                Assert.That(states.TryGoToState(GameState.Combat), Is.True);
                scenes.SuspendOverworldForBattle(scene);
                suspended = true;
                Assert.That(secondPatrolToken.IsCancellationRequested, Is.True);

                movement.SetupPath(new[] { chaseTarget }, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: true);
                scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                suspended = false;
                states.HoldsCombatState = () => false;
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False,
                    "Post-battle restore with a scripted path must release field-monster ownership.");
                Assert.That(PatrolOwnershipAnimationToken(animation).IsCancellationRequested, Is.False,
                    "Post-battle restore with a scripted path must restart paused walk playback.");
                movement.CancelMovement();

                // Script-commanded finite walk action must never be stolen or stopped by field-monster walk helpers.
                pursuits.Clear();
                returns.Clear();
                Pal3.Instance.Execute(new ActorPerformActionCommand(enemy.Id, walking, 1));
                CancellationTokenSource finiteWalkToken = PatrolOwnershipAnimationToken(animation);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(animation.CurrentActionLoopCount, Is.EqualTo(1));
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
                Assert.That(finiteWalkToken.IsCancellationRequested, Is.False);

                animation.StartFieldMonsterWalk();
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False,
                    "StartFieldMonsterWalk must not steal ownership of a finite script walk action.");
                Assert.That(animation.CurrentActionLoopCount, Is.EqualTo(1));
                Assert.That(PatrolOwnershipAnimationToken(animation), Is.SameAs(finiteWalkToken));
                Assert.That(finiteWalkToken.IsCancellationRequested, Is.False);

                animation.PauseFieldMonsterWalk();
                animation.StopFieldMonsterWalk();
                animation.RestoreFieldMonsterWalkAfterBattle(hasScriptedPath: false);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(animation.CurrentActionLoopCount, Is.EqualTo(1));
                Assert.That(PatrolOwnershipAnimationToken(animation), Is.SameAs(finiteWalkToken));
                Assert.That(finiteWalkToken.IsCancellationRequested, Is.False);
                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(enemy.Id));

                // Script-commanded finite non-walk action must not be overwritten during chase updates.
                string finiteAction = PatrolOwnershipFindNonWalkAction(enemy, walking, idle);
                if (!string.IsNullOrEmpty(finiteAction))
                {
                    Pal3.Instance.Execute(new ActorPerformActionCommand(enemy.Id, finiteAction, 1));
                    CancellationTokenSource finiteActionToken = PatrolOwnershipAnimationToken(animation);
                    Assert.That(animation.GetCurrentAction(), Is.EqualTo(finiteAction).IgnoreCase);
                    Assert.That(animation.CurrentActionLoopCount, Is.EqualTo(1));
                    Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);

                    player.Transform.Position = chaseTarget;
                    camera.transform.LookAt(entity.Transform.Position);
                    Call(gameplay, "UpdateFieldMonsters", 1f / 60f);

                    Assert.That(animation.GetCurrentAction(), Is.EqualTo(finiteAction).IgnoreCase,
                        "Field monster walk must not overwrite an active finite script action.");
                    Assert.That(animation.CurrentActionLoopCount, Is.EqualTo(1));
                    Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
                    Assert.That(PatrolOwnershipAnimationToken(animation), Is.SameAs(finiteActionToken));
                    Assert.That(finiteActionToken.IsCancellationRequested, Is.False);

                    pursuits.Clear();
                    returns.Clear();
                    Pal3.Instance.Execute(new ActorStopActionAndStandCommand(enemy.Id));
                }

                // Script-commanded infinite walking action stays script-owned; script-commanded idle still yields.
                Pal3.Instance.Execute(new ActorPerformActionCommand(enemy.Id, walking, -1));
                CancellationTokenSource scriptLoopToken = PatrolOwnershipAnimationToken(animation);
                animation.StartFieldMonsterWalk();
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False,
                    "StartFieldMonsterWalk must not steal a script-commanded infinite walking action.");
                Assert.That(PatrolOwnershipAnimationToken(animation), Is.SameAs(scriptLoopToken));
                animation.StopFieldMonsterWalk();
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);

                Pal3.Instance.Execute(new ActorPerformActionCommand(enemy.Id, idle, -1));
                animation.StartFieldMonsterWalk();
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking).IgnoreCase);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.True,
                    "A monster reset to idle by script must still allow field-monster chase walking.");
                animation.StopFieldMonsterWalk();
                Assert.That(animation.IsCurrentActionIdleAction(), Is.True);
                Assert.That(PatrolOwnershipOwnsWalk(animation), Is.False);
            }
            finally
            {
                if (suspended)
                    scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);

                states.HoldsCombatState = () => false;
                states.TryGoToState(GameState.Gameplay);
                states.HoldsCombatState = previousHold;
                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(enemy.Id));
                PatrolOwnershipResetToAuthoredPatrol(pursuits, returns, enemy, entity, controller, movement, animation, home);
                player.Transform.Position = oldPlayer;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, oldLayer));
                camera.transform.position = oldCamera;
                camera.transform.rotation = oldRotation;
            }

            yield return null;
        }
    }
}
