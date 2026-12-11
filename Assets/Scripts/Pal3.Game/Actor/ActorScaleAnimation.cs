// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor
{
    using System;

    internal sealed class ActorScaleAnimation
    {
        private const float Duration = 2f;
        private float _start;
        private float _elapsed = Duration;

        internal ActorScaleAnimation(float scale)
        {
            Current = Target = scale;
        }

        internal float Current
        {
            get; private set;
        }

        internal float Target
        {
            get; private set;
        }

        internal bool IsRunning => _elapsed < Duration;

        internal void ChangeTo(float scale)
        {
            _start = Current;
            Target = scale;
            _elapsed = 0f;
        }

        internal void Advance(float deltaTime)
        {
            _elapsed = Math.Min(_elapsed + deltaTime, Duration);
            float progress = (1f - MathF.Cos(MathF.PI * (_elapsed / Duration))) * 0.5f;
            Current = IsRunning ? _start * (1f - progress) + Target * progress : Target;
        }
    }
}
