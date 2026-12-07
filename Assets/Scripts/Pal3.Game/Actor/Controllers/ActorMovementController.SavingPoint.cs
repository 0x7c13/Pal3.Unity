// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.Collections;
    using Core.Contract.Enums;
    using Engine.Services;
    using UnityEngine;

    public sealed partial class ActorMovementController
    {
        internal enum SavingPointMoveResult
        {
            Canceled,
            Reached,
            Blocked,
        }

        private object _savingPointMovementOwner;

        internal void CancelSavingPointMovement(object owner)
        {
            if (!ReferenceEquals(owner, _savingPointMovementOwner))
                return;
            CancelMovement();
            if (_actor.IsActive)
                _actionController.PerformAction(_actor.GetIdleAction());
        }

        internal IEnumerator ApproachSavingPointAsync(Vector3 target, object owner, Func<bool> isCurrent,
            Func<Vector3, bool> canStep, Func<Vector3, float> groundHeight, Action<SavingPointMoveResult> finished)
        {
            CancelMovement();
            _savingPointMovementOwner = owner;
            int generation = _movementGeneration;
            SavingPointMoveResult outcome = SavingPointMoveResult.Canceled;
            try
            {
                _actionController.PerformAction(_actor.GetMovementAction(MovementMode.Walk));
                while (isCurrent() && generation == _movementGeneration)
                {
                    float delta = GameTimeProvider.Instance.DeltaTime;
                    if (delta <= 0)
                    {
                        yield return null;
                        continue;
                    }
                    Vector3 previous = Transform.Position;
                    MovementResult result = MoveTowardsInternal(target, MovementMode.Walk, ignoreObstacle: false,
                        _actor.GetMovementSpeed(MovementMode.Walk) * delta, _actor.GetRotationSpeed() * delta,
                        allowLayerChange: false, navigationCheck: canStep, navigationHeight: groundHeight);
                    if (result == MovementResult.Completed)
                    {
                        outcome = SavingPointMoveResult.Reached;
                        break;
                    }
                    if (result == MovementResult.Blocked || Transform.Position == previous)
                    {
                        outcome = SavingPointMoveResult.Blocked;
                        break;
                    }
                    yield return null;
                }
            }
            finally
            {
                if (ReferenceEquals(owner, _savingPointMovementOwner) && generation == _movementGeneration)
                {
                    CancelMovement();
                    if (_actor.IsActive)
                        _actionController.PerformAction(_actor.GetIdleAction());
                }
                finished(outcome);
            }
        }
    }
}
