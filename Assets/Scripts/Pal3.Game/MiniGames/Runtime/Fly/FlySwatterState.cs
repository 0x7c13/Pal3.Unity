// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using UnityEngine;

    // Input/feedback state only. Fly movement, rewards and health remain in
    // FlySession. Coordinates are the screen Board's logical up-Y units.
    internal sealed class FlySwatterState
    {
        private float _feedbackRemaining;

        internal Vector2 Aim
        {
            get; private set;
        }

        internal bool IsVisible { get; private set; } = true;

        internal bool IsFinished
        {
            get; private set;
        }

        internal bool IsPressed => _feedbackRemaining > 0;

        internal float FeedbackRemaining => _feedbackRemaining;

        internal void MoveTo(Vector2 point)
        {
            if (IsFinished)
                return;
            Aim = point;
            IsVisible = true;
        }

        internal void Hide()
        {
            if (!IsFinished)
                IsVisible = false;
        }

        internal bool Press(Vector2 point)
        {
            if (IsFinished)
                return false;
            MoveTo(point);
            // Modern visual adapter: a new accepted press gets a stable100ms
            // response. Native TimeCtl was periodic, never an input cooldown.
            _feedbackRemaining = .1f;
            return true;
        }

        internal void Advance(float deltaTime)
        {
            if (IsFinished)
                return;
            if (!float.IsFinite(deltaTime) || deltaTime < 0)
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            _feedbackRemaining = Mathf.Max(0, _feedbackRemaining - deltaTime);
        }

        internal void Finish()
        {
            IsFinished = true;
            IsVisible = false;
            _feedbackRemaining = 0;
        }

        internal static bool Hits(Vector2 aim, Vector2 flyCenter)
        {
            // Native45x45 face, independent of the visible64x58 hotspot
            // window and64.5x57.5 emitted art. The original down-Y top-left
            // offset becomes this up-Y rectangle, independent of the fly size.
            float left = aim.x - 32;
            float right = aim.x + 13;
            float bottom = aim.y - 16;
            float top = aim.y + 29;
            // Explicit modern correction: full containment hits. The native
            // strict edge predicate missed it; pure boundary contact still misses.
            const float halfSize = FlyPresentationState.FlySize / 2;
            return left < flyCenter.x + halfSize && right > flyCenter.x - halfSize &&
                bottom < flyCenter.y + halfSize && top > flyCenter.y - halfSize;
        }
    }
}
#endif
