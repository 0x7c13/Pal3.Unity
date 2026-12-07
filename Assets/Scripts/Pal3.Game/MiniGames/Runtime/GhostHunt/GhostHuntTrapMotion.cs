// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using UnityEngine;

    // Native callbacks 434E13/435243/435659/43598E. This state only owns
    // motion; the caller owns collision, the unique triggering actor and life.
    internal sealed class GhostHuntTrapMotion
    {
        private const float GameBoxScale = 20f;
        private readonly int _type;
        private readonly float _initialSpeed;
        private readonly float _acceleration;
        private readonly float _speedThreshold;
        private readonly float _woodDistance;
        private float _angularSpeed = 280f;
        private bool _awaitingCompletion;

        internal GhostHuntTrapMotion(int type, Vector3 origin, Vector3 direction)
        {
            if (type is not (0 or 1 or 2 or 3 or 7 or 8))
                throw new ArgumentOutOfRangeException(nameof(type));
            if (!Finite(origin) || !Finite(direction))
                throw new ArgumentException("Trap motion requires finite positions and direction.");
            _type = type;
            Origin = origin;
            Position = origin;
            XRotation = type <= 3 ? 90f : 0f;
            switch (type)
            {
                case 0:
                case 2:
                    _initialSpeed = 18f / GameBoxScale;
                    _acceleration = .5f;
                    _speedThreshold = 260f / GameBoxScale;
                    _woodDistance = (type == 0 ? 180f : 200f) / GameBoxScale;
                    break;
                case 1:
                    _initialSpeed = 12f / GameBoxScale;
                    _acceleration = .4f;
                    _speedThreshold = 1000f / GameBoxScale;
                    break;
                case 3:
                    _initialSpeed = 10f / GameBoxScale;
                    _acceleration = .28f;
                    _speedThreshold = 160f / GameBoxScale;
                    break;
                case 7:
                case 8:
                    // 516DAC raises Info.Y before this action is enqueued.
                    // 4359F1 normalizes (0,param0,0), leaving1GB per second.
                    _initialSpeed = 1f / GameBoxScale;
                    _acceleration = .5f;
                    break;
            }
            // Native falling callbacks store a positive Y velocity and subtract
            // it from position. It is not a negative world-derivative vector.
            Velocity = (type is 7 or 8 ? Vector3.up : direction.normalized) * _initialSpeed;
        }

        internal Vector3 Position
        {
            get; private set;
        }

        // Immutable issue pose, not the complete native mutable +140 slot.
        // Native rewrites that slot at the wood endpoint; its action then ends.
        internal Vector3 Origin
        {
            get;
        }

        internal Vector3 Velocity
        {
            get; private set;
        }

        // Raw GameBox Info.XRotation degrees; coordinate conversion is external.
        internal float XRotation
        {
            get; private set;
        }

        internal bool WoodAtEndpoint
        {
            get; private set;
        }

        internal bool Grounded
        {
            get; private set;
        }

        internal void Advance(float delta, float groundHeight)
        {
            BeginAdvance(delta, groundHeight);
            CompleteAdvance();
        }

        // Begin leaves a wood's overshot pose available to the original OBB and
        // next-step obstruction checks. The caller must not clamp before those.
        internal void BeginAdvance(float delta, float groundHeight)
        {
            if (!float.IsFinite(delta) || delta < 0f)
                throw new ArgumentOutOfRangeException(nameof(delta));
            if (_awaitingCompletion)
                throw new InvalidOperationException("Complete the current trap motion phase before advancing again.");
            _awaitingCompletion = true;
            bool falling = _type is 7 or 8;
            Position += Velocity * (falling ? -delta : delta);
            // 434F9C/4353C1/43579B still pass native +130 in ECX to Length;
            // the receiver is velocity, not the stack temporary acceleration.
            // This guards the increment; a result may exceed the threshold.
            if (falling || Velocity.magnitude < _speedThreshold)
                Velocity += Velocity * _acceleration;
            if (_type == 3)
            {
                XRotation += _angularSpeed * delta;
                _angularSpeed += .28f;
            }
            // Falling has no intervening external actor-collision phase. Its
            // native callback tests strict ground > Y after velocity growth.
            if (falling && groundHeight > Position.y)
            {
                Position = new Vector3(Position.x, groundHeight, Position.z);
                Grounded = true;
            }
        }

        internal void CompleteAdvance()
        {
            if (!_awaitingCompletion)
                throw new InvalidOperationException("Begin the trap motion phase before completing it.");
            _awaitingCompletion = false;
            if (_type is not (0 or 2) || Vector3.Distance(Position, Origin) < _woodDistance)
                return;
            Vector3 direction = Velocity.normalized;
            Position = Origin + direction * _woodDistance;
            Velocity = direction * _initialSpeed;
            WoodAtEndpoint = true;
        }

        private static bool Finite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
#endif
