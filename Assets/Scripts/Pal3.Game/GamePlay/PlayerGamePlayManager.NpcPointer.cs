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
        private object _npcPointerOwner;
        private ActorMovementController _npcPointerMovement;

        internal bool IsApproachingNpcByPointer => _npcPointerOwner != null;

        private void CancelNpcPointerApproach()
        {
            object owner = _npcPointerOwner;
            _npcPointerOwner = null;
            if (owner != null)
                _npcPointerMovement?.CancelNpcPointerMovement(owner);
            _npcPointerMovement = null;
        }

        // Only the mouse world-point selector enters this path. Facing input
        // (keyboard, gamepad and touch) retains its existing immediate interaction.
        private void StartActorInteractionFromPointer((int Id, IGameEntity Entity) selected)
        {
            var actor = selected.Entity.GetComponent<ActorController>().GetActor();
            if (actor.Info.Type == ActorType.CombatNpc || actor.GetScriptId() == ScriptConstants.InvalidScriptId)
                return;
            StartInteraction(ApproachActorFromPointerAsync(selected));
        }

        private IEnumerator ApproachActorFromPointerAsync((int Id, IGameEntity Entity) selected)
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            IGameEntity player = _playerActorGameEntity;
            var movement = _playerActorMovementController;
            int layer = movement.GetCurrentLayerIndex();
            int generation = _interactionGeneration;
            object owner = new();
            _npcPointerOwner = owner;
            _npcPointerMovement = movement;
            bool IsCurrent() => ReferenceEquals(owner, _npcPointerOwner) && generation == _interactionGeneration &&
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
                    bool reached = false;
                    yield return movement.ApproachNpcFromPointerAsync(selected.Entity.GetComponent<ActorActionController>().GetRendererBounds().center, selected.Id,
                        selected.Entity.GetComponent<ActorController>().GetActor().GetInteractionMaxDistance(), owner,
                        IsCurrent, CanTalk, value => reached = value);
                    if (!reached || !CanTalk())
                        yield break;
                }
                // Release the pending intent before the common talk routine
                // changes game state and cancels other world input.
                _npcPointerOwner = null;
                _npcPointerMovement = null;
                yield return InteractWithActorAsync(selected.Id, selected.Entity);
            }
            finally
            {
                if (ReferenceEquals(owner, _npcPointerOwner))
                    CancelNpcPointerApproach();
            }
        }
    }
}
