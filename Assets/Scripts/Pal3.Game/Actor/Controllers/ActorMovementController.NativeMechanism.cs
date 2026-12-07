// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Actor.Controllers
{
    using System;
    using Core.Contract.Enums;
    using UnityEngine;

    public sealed partial class ActorMovementController
    {
        internal enum NativeMechanismMoveResult
        {
            Moving, Canceled, Reached, Blocked
        }

        internal void BeginNativeMechanismApproach(object owner)
        {
            CancelMovement();
            _savingPointMovementOwner = owner;
            _actionController.PerformAction(_actor.GetMovementAction(MovementMode.Walk));
        }

        // Driven by the object's native action callback, including zero-delta
        // polls. Reuses only the ordinary tile/height movement primitive, never
        // the save point's destination/radius or hidden-object cancellation.
        internal NativeMechanismMoveResult TickNativeMechanismApproach(object owner, Vector3 target,
            float delta, Func<Vector3, bool> canStep, Func<Vector3, float> height)
        {
            if (!ReferenceEquals(owner, _savingPointMovementOwner))
                return NativeMechanismMoveResult.Canceled;
            Vector3 previous = Transform.Position;
            MovementResult result = MoveTowardsInternal(target, MovementMode.Walk, false,
                _actor.GetMovementSpeed(MovementMode.Walk) * delta, _actor.GetRotationSpeed() * delta,
                false, canStep, height);
            if (result == MovementResult.Completed)
                return NativeMechanismMoveResult.Reached;
            if (result == MovementResult.Blocked || delta > 0f && previous == Transform.Position)
                return NativeMechanismMoveResult.Blocked;
            return NativeMechanismMoveResult.Moving;
        }

        internal void EndNativeMechanismApproach(object owner)
        {
            if (!ReferenceEquals(owner, _savingPointMovementOwner))
                return;
            CancelMovement();
            _actionController.PerformAction(_actor.GetIdleAction());
        }
    }
}
#endif
