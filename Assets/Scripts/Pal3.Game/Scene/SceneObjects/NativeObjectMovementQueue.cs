// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    // Opcode90's bounded Common FIFO, with the delay/callback required by
    // lifting-platform endpoints. Other Common actions remain separate.
    internal sealed class NativeObjectMovementQueue
    {
        private enum Kind
        {
            Clear,
            Position,
            Fill,
            Delay,
            Callback,
            Animation,
        }

        private sealed class State
        {
            internal Kind Kind;
            internal Vector3 Start;
            internal Vector3 Target;
            internal float Duration;
            internal float Elapsed;
            internal Action Callback;
            internal bool HoldLast;
        }

        private readonly Queue<State> _states = new();
        private readonly Func<Vector3> _position;
        private readonly Action<Vector3> _setPosition;
        private readonly Action<bool> _fill;
        private readonly Action _animationEnter;
        private readonly Func<bool> _animationIsOver;
        private readonly Action _animationHold;

        internal NativeObjectMovementQueue(Func<Vector3> position, Action<Vector3> setPosition, Action<bool> fill,
            Action animationEnter = null, Func<bool> animationIsOver = null, Action animationHold = null)
        {
            _position = position;
            _setPosition = setPosition;
            _fill = fill;
            _animationEnter = animationEnter;
            _animationIsOver = animationIsOver;
            _animationHold = animationHold;
        }

        internal bool HasPendingMovement => _states.Count != 0;

        internal void Enqueue(Vector3 offset, float duration)
        {
            Vector3 start = _position();
            if (!Finite(start) || !Finite(offset) || !Finite(start + offset) || !float.IsFinite(duration))
                throw new ArgumentException("Object movement requires finite positions and duration.");
            _states.Enqueue(new State { Kind = Kind.Clear });
            _states.Enqueue(new State
            {
                Kind = Kind.Position,
                Start = start,
                Target = start + offset,
                Duration = Math.Max(0f, duration),
            });
            _states.Enqueue(new State { Kind = Kind.Fill });
            EnterHead();
        }

        internal void EnqueueDelay(float duration, Action callback)
        {
            if (!float.IsFinite(duration))
                throw new ArgumentException("Object delay requires a finite duration.");
            _states.Enqueue(new State { Kind = Kind.Delay, Duration = Math.Max(0f, duration) });
            _states.Enqueue(new State { Kind = Kind.Callback, Callback = callback });
            EnterHead();
        }

        // Native Common_ShowAnimation only appends. Its caller explicitly
        // switches the current head after setting the object's Sub.state.
        internal void EnqueueAnimation(bool holdLast) =>
            _states.Enqueue(new State { Kind = Kind.Animation, HoldLast = holdLast });

        internal void OnSwitchCurrentHead() => EnterHead();

        internal void Tick(float deltaTime)
        {
            if (!float.IsFinite(deltaTime) || deltaTime < 0f)
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            if (_states.Count == 0)
                return;
            State state = _states.Peek();
            if (state.Kind == Kind.Animation)
            {
                if (_animationIsOver?.Invoke() != true)
                    return;
                if (state.HoldLast)
                    _animationHold?.Invoke();
                _states.Dequeue();
                EnterHead();
                return;
            }
            state.Elapsed = Math.Min(state.Duration, state.Elapsed + deltaTime);
            // Native duration zero reaches 0/0. The remake deliberately makes
            // nonpositive API durations safe at the first permitted world tick.
            if (state.Kind == Kind.Position)
            {
                float t = state.Duration > 0f ? state.Elapsed / state.Duration : 1f;
                float ratio = (1f - Mathf.Cos(t * 3.1415927f)) * .5f;
                _setPosition(state.Start * (1f - ratio) + state.Target * ratio);
            }
            if (state.Elapsed >= state.Duration)
            {
                _states.Dequeue();
                EnterHead();
            }
        }

        internal void Clear() => _states.Clear();

        private void EnterHead()
        {
            while (_states.Count != 0 && _states.Peek().Kind is not (Kind.Position or Kind.Delay))
            {
                if (_states.Peek().Kind == Kind.Animation)
                {
                    // An explicit OnSwitch can re-enter an already active7.
                    _animationEnter?.Invoke();
                    return;
                }
                State state = _states.Dequeue();
                if (state.Kind == Kind.Callback)
                    state.Callback?.Invoke();
                else
                    _fill(state.Kind == Kind.Clear);
            }
        }

        private static bool Finite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
