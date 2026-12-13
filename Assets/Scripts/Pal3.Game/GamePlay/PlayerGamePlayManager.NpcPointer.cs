// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System.Collections;
    using Actor.Controllers;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Scene;
    using State;
    using UnityEngine;

    public partial class PlayerGamePlayManager
    {
        private object _pointerOwner;
        private ActorMovementController _pointerMovement;
        private ActorMovementController _waitingPatrol;

        internal bool IsApproachingNpcByPointer => _pointerOwner != null;

        private void CancelPointerApproach()
        {
            _validTapPoints.Clear();
            object owner = _pointerOwner;
            _pointerOwner = null;
            if (owner != null)
                _pointerMovement?.CancelPointerMovement(owner);
            _pointerMovement = null;
            ReleaseWaitingPatrol();
        }

        private void ReleaseWaitingPatrol()
        {
            if (_waitingPatrol != null)
                _waitingPatrol.ResumeAfterPointerTalk();
            _waitingPatrol = null;
        }

        private IEnumerator ApproachActorFromPointerAsync((int Id, IGameEntity Entity) selected)
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            IGameEntity player = _playerActorGameEntity;
            var movement = _playerActorMovementController;
            int layer = movement.GetCurrentLayerIndex();
            int generation = _interactionGeneration;
            object owner = new();
            _pointerOwner = owner;
            _pointerMovement = movement;
            bool IsCurrent() => ReferenceEquals(owner, _pointerOwner) && generation == _interactionGeneration &&
                ReferenceEquals(scene, _sceneManager.GetCurrentScene()) && ReferenceEquals(player, _playerActorGameEntity) &&
                !player.IsNullOrDisposed() && !selected.Entity.IsNullOrDisposed() &&
                ReferenceEquals(selected.Entity, scene.GetActorGameEntity(selected.Id)) &&
                selected.Entity.GetComponent<ActorController>() is { IsActive: true } controller &&
                controller.GetActor().Info.Type != ActorType.CombatNpc &&
                controller.GetActor().GetScriptId() != ScriptConstants.InvalidScriptId &&
                selected.Entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex() == layer &&
                movement.GetCurrentLayerIndex() == layer && _playerActorManager.IsPlayerInputEnabled() &&
                _playerActorManager.IsPlayerActorControlEnabled() && _gameStateManager.GetCurrentState() == GameState.Gameplay;
            bool CanTalk() => IsCurrent() && selected.Entity.GetComponent<ActorController>().IsDirectlyInteractable(
                Vector3.Distance(_playerActorActionController.GetRendererBounds().center,
                    selected.Entity.GetComponent<ActorActionController>().GetRendererBounds().center));
            try
            {
                if (!IsCurrent())
                    yield break;
                if (!CanTalk())
                {
                    var patrol = selected.Entity.GetComponent<ActorMovementController>();
                    if (patrol.WaitForPointerTalk(player.Transform.Position))
                        _waitingPatrol = patrol;
                    bool reached = false;
                    yield return movement.ApproachFromPointerAsync(selected.Entity.GetComponent<ActorActionController>().GetRendererBounds().center, selected.Id,
                        selected.Entity.GetComponent<ActorController>().GetActor().GetInteractionMaxDistance(), owner,
                        IsCurrent, CanTalk, value => reached = value);
                    if (!reached || !CanTalk())
                        yield break;
                }
                // Release the pending intent before the common talk routine
                // changes game state and cancels other world input.
                _pointerOwner = null;
                _pointerMovement = null;
                ReleaseWaitingPatrol();
                yield return InteractWithActorAsync(selected.Id, selected.Entity);
            }
            finally
            {
                if (ReferenceEquals(owner, _pointerOwner))
                    CancelPointerApproach();
            }
        }
    }
}
