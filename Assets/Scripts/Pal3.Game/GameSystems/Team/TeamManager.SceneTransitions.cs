// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Team
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Core.Command.SceCommands;
    using Engine.Extensions;
    using Engine.Services;
    using Scene;
    using Script;
    using Script.Waiter;
    using UnityEngine;

    public sealed partial class TeamManager
    {
        private sealed class SceneTransition
        {
            internal GameScene Scene;
            internal PalScriptRunner Owner;
            internal Action RestoreDistance;
            internal readonly WaitUntilCanceled Waiter = new();
            internal readonly List<(ActorMovementController Controller, int Generation)> Movements = new();

            internal bool IsMoving()
            {
                foreach (var (controller, generation) in Movements)
                {
                    if (controller != null && !controller.GameEntity.IsNullOrDisposed() && controller.IsSpaceMovement(generation))
                        return true;
                }
                return false;
            }
        }

        private SceneTransition _sceneTransition;

        private static readonly Vector3[] TransitionOffsets =
        {
#if PAL3
            new(21.59f, 0, -37.31f), new(-42.37f, 0, -32.08f), new(-25.69f, 0, -73.67f),
            new(28.96f, 0, -82.99f), new(28.96f, 0, -122.99f),
#elif PAL3A
            new(45.59f, 0, -67.31f), new(-18.37f, 0, -62.080017f), new(-1.690002f, 0, -103.670014f),
            new(52.959995f, 0, -112.990021f), new(52.959995f, 0, -152.990021f),
#endif
        };

        internal static Vector3 SceneTransitionOffset(Quaternion rotation, int index, float scale) =>
            rotation * (TransitionOffsets[index] * (scale / 20f));

        private void StartSceneTransition(bool open)
        {
            EndSceneTransition(cancel: true);
            GameScene scene = _sceneManager.GetCurrentScene();
            int leaderId = _playerActorManager.GetPlayerActorId();
            var leader = scene?.GetActorGameEntity(leaderId);
            if (leader.IsNullOrDisposed())
                return;
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(leaderId));
            var transition = new SceneTransition
            {
                Scene = scene,
                Owner = ServiceLocator.Instance.Get<ScriptManager>().ExecutingScript,
            };
            _sceneTransition = transition;
            Vector3 origin = leader.Transform.Position;
            Quaternion rotation = leader.Transform.Rotation;
            int layer = leader.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            int index = 0;
            foreach (PlayerActorId id in GetActorsInTeam().Where(id => (int)id != leaderId).OrderBy(id => (int)id))
            {
#if PAL3
                // The arrival animation runs after the destination entry script.
                // Preserve companions already placed for a scene event.
                if (open && (scene.IsLongKuiAtDeyangWell((int)id) || scene.IsGuchengAltarCompanion((int)id) ||
                    scene.IsAnxiEventCompanion((int)id)))
                    continue;
#endif
                var entity = scene.GetActorGameEntity((int)id);
                if (entity.IsNullOrDisposed())
                    continue;
                var movement = entity.GetComponent<ActorMovementController>();
                movement.CancelMovement();
                movement.SetNavLayer(layer);
                entity.Transform.Position = open ? origin - leader.Transform.Forward * .6f :
                    origin + SceneTransitionOffset(rotation, index, 2);
                entity.Transform.Position = ActorMovementController.ProjectSpaceMovementToGround(scene.GetTilemap(), layer, entity.Transform.Position);
                Vector3 target = open ? origin + SceneTransitionOffset(rotation, index, -3) : origin;
                if (open)
                    target = ActorMovementController.ProjectSpaceMovementToGround(scene.GetTilemap(), layer, target, addRoleOffset: false);
                index++;
                entity.GetComponent<ActorController>().IsActive = true;
                int generation = movement.MoveInSpace(target, MovementMode.Run, teamTransition: true);
                transition.Movements.Add((movement, generation));
            }
            if (transition.Movements.Count == 0)
            {
                _sceneTransition = null;
                return;
            }
            transition.RestoreDistance = ServiceLocator.Instance.Get<CameraManager>().SetTeamTransitionDistance(30);
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(transition.Waiter, interruptsGroup: true));
            Pal3.Instance.StartCoroutine(WaitForSceneTransition(transition));
        }

        private IEnumerator WaitForSceneTransition(SceneTransition transition)
        {
            while (ReferenceEquals(_sceneTransition, transition) && transition.IsMoving())
                yield return null;
            if (ReferenceEquals(_sceneTransition, transition))
                EndSceneTransition(cancel: false);
        }

        private void EndSceneTransition(bool cancel)
        {
            SceneTransition transition = _sceneTransition;
            _sceneTransition = null;
            if (transition == null)
                return;
            try
            {
                if (cancel)
                {
                    foreach (var movement in transition.Movements)
                    {
                        if (movement.Controller != null && !movement.Controller.GameEntity.IsNullOrDisposed())
                            movement.Controller.CancelSpaceMovement(movement.Generation);
                    }
                }

                if (ReferenceEquals(transition.Scene, _sceneManager.GetCurrentScene()))
                    transition.RestoreDistance?.Invoke();
            }
            finally
            {
                transition.Waiter.CancelWait();
            }
        }

        public void Execute(SceneLeavingCurrentSceneNotification command) => EndSceneTransition(cancel: true);

        public void Execute(ScriptFinishedRunningNotification command)
        {
            if (command.IsCanceled && command.Matches(_sceneTransition?.Owner))
                EndSceneTransition(cancel: true);
        }
    }
}
