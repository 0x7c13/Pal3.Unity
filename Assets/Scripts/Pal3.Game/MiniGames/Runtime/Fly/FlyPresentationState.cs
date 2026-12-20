// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using UnityEngine;

    // Owner-local presentation time. No movement, input sampling, RNG or economy.
    internal sealed class FlyPresentationState
    {
        internal const float FlySize = 48;
        internal const float HalfWidth = 400;
        internal const float HalfHeight = 300;
        internal const float EdgeX = 372;
        internal const float EdgeY = 272;
        internal const float DeadY = -244;
        private readonly int _healthCost;
        private int _resultStartFrame;
        private int _readyFrame = int.MaxValue;

        internal float Elapsed
        {
            get; private set;
        }

        internal float ResultElapsed
        {
            get; private set;
        }

        internal bool ResultVisible
        {
            get; private set;
        }

        internal bool CostVisible => _healthCost > 0 && !ResultVisible && Elapsed < 2.2f;

        // Stable UI-time adapter, not the original per-call integer alpha and wall timer.
        internal float CostAlpha => (6 + 249 * (.5f + .5f * Mathf.Cos(Elapsed * (2 * Mathf.PI / 1.2f)))) / 255;

        internal Rect NoteRect
        {
            get
            {
                float x = Mathf.Clamp01(ResultElapsed / .5f);
                float eased = (1 - Mathf.Cos(x * 3.1415927f)) * .5f;
                int left = (int)Mathf.Lerp(350, 300, eased);
                int top = (int)Mathf.Lerp(208, 158, eased);
                int right = (int)Mathf.Lerp(382, 432, eased);
                int bottom = (int)Mathf.Lerp(240, 290, eased);
                return Rect.MinMaxRect(left, top, right, bottom);
            }
        }

        internal FlyPresentationState(int healthCost)
        {
            if (healthCost < 0)
                throw new ArgumentOutOfRangeException(nameof(healthCost));
            _healthCost = healthCost;
        }

        internal void BeginResult(int inputFrame)
        {
            if (ResultVisible)
                return;
            ResultVisible = true;
            _resultStartFrame = inputFrame;
        }

        internal void Advance(float deltaTime, int inputFrame)
        {
            if (!float.IsFinite(deltaTime) || deltaTime < 0)
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            Elapsed += deltaTime;
            // A newly opened result cannot consume the interval preceding its trigger.
            if (!ResultVisible || inputFrame == _resultStartFrame)
                return;
            ResultElapsed = Mathf.Min(.5f, ResultElapsed + deltaTime);
            if (ResultElapsed >= .5f && _readyFrame == int.MaxValue)
                _readyFrame = inputFrame;
        }

        internal bool CanConfirm(int inputFrame) => ResultVisible && ResultElapsed >= .5f && inputFrame > _readyFrame;

        internal static Vector2 ToBoard(Vector2 native) => new(native.x - HalfWidth, HalfHeight - native.y);

        internal static Rect ToBoardRect(Rect native) => new(ToBoard(native.center) - native.size * .5f, native.size);

        // The actual atlas artwork points up at zero angle. This is an explicit modern
        // directional adapter, not the original nonstandard acos denominator.
        internal static float Heading(Vector2 upYMotion)
        {
            float angle = Mathf.Atan2(-upYMotion.x, upYMotion.y) * Mathf.Rad2Deg;
            // Canonicalize the signed-zero down-axis boundary for callers.
            return angle <= -180 ? 180 : angle;
        }
    }
}
#endif
