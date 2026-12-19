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

        private const float CounterTileSize = 12f / 20f;
        private const float CounterReach = 2f * CounterTileSize;

        // Role::TalkTo handles kind 1 (both inns and shops) by walking out
        // along the keeper's facing, starting two tiles away, then stepping
        // one tile past the counter edge. A tiny island behind the counter
        // is not a customer aisle. Require room for a step on either side.
        private static bool TryGetCounterApproach(GameScene scene, int layer, IGameEntity keeper, out Vector3 approach, Vector3? customer = null)
        {
            approach = default;
            if (keeper.GetComponent<ActorController>().GetActor().Info.Type != ActorType.HotelManager)
                return false;

            var map = scene.GetTilemap();
            Vector3 start = keeper.Transform.Position;
            Vector3 forward = keeper.Transform.Forward;
            // A keeper can stand at an angle to a wide counter. When
            // investigating on foot, sample the lane facing this customer.
            if (customer is { } position)
            {
                Vector3 toward = position - start;
                toward.y = 0f;
                if (Vector3.Dot(toward.normalized, forward) < .87f)
                    return false;
                forward = toward.normalized;
            }
            Vector3 step = forward * CounterTileSize;
            int open = 0;
            bool crossedCounter = false;
            Vector2Int? previous = null;
            for (int i = 2; i <= 13; i++)
            {
                var tile = map.GetTilePosition(start + step * i, layer);
                // An oblique ray can sample the same cell twice.
                if (tile == previous)
                    continue;
                previous = tile;
                if (!map.TryGetTile(tile, layer, out var floor) || !floor.IsWalkable())
                {
                    crossedCounter = true;
                    open = 0;
                    continue;
                }

                if (++open == 2)
                    approach = map.GetWorldPosition(tile, layer);
                if (open == 3)
                    return crossedCounter && Mathf.Abs(approach.y - start.y) <= scene.MaxWalkingStep;
            }
            return false;
        }

        internal static bool CanTalkAcrossCounter(GameScene scene, int layer, IGameEntity keeper, Vector3 customer) =>
            TryGetCounterApproach(scene, layer, keeper, out var approach, customer) &&
            AtCounter(scene, layer, customer, approach);

        private static bool AtCounter(GameScene scene, int layer, Vector3 player, Vector3 approach) =>
            (player - approach).sqrMagnitude <= CounterReach * CounterReach &&
            scene.GetTilemap().HasDirectWalkingRoute(layer, player, approach);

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

            try
            {
                if (!IsCurrent())
                    yield break;
                var controller = selected.Entity.GetComponent<ActorController>();
                Vector3 origin = selected.Entity.Transform.Position;
                bool counter = TryGetCounterApproach(scene, layer, selected.Entity, out var approach);
                bool CanTalk() => IsCurrent() && (controller.IsDirectlyInteractable(
                    Vector3.Distance(_playerActorActionController.GetRendererBounds().center, controller.GetInteractionCenter())) ||
                    counter && selected.Entity.Transform.Position == origin &&
                    AtCounter(scene, layer, player.Transform.Position, approach));

                if (!CanTalk())
                {
                    var patrol = selected.Entity.GetComponent<ActorMovementController>();
                    if (patrol.WaitForPointerTalk(player.Transform.Position))
                        _waitingPatrol = patrol;
                    bool reached = false;
                    Vector3 target = counter ? approach : controller.GetInteractionCenter();
                    float reach = counter ? CounterReach : controller.GetActor().GetInteractionMaxDistance();
                    yield return movement.ApproachFromPointerAsync(target, selected.Id, reach, owner,
                        IsCurrent, CanTalk, value => reached = value, groundTarget: counter);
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
