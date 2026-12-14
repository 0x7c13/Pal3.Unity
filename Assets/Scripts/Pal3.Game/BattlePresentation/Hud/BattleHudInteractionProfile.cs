// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using UnityEngine;

    public readonly struct BattleHudInteractionProfile
    {
        public bool Touch
        {
            get;
        }

        public float MenuScale
        {
            get;
        }

        public float HitPadding
        {
            get;
        }

        private readonly float _wheelScale;

        public BattleHudInteractionProfile(bool touch) : this(touch, 1.2f)
        {
            _wheelScale = 1.4f;
        }

        // Explicit menu sizing applies to the wheel as well as configuration pages.
        public BattleHudInteractionProfile(bool touch, float menuScale = 1.2f, float hitPadding = 6)
        {
            if (!float.IsFinite(menuScale) || menuScale < 1 || menuScale > 2 || !float.IsFinite(hitPadding) || hitPadding < 0 || hitPadding > 32)
                throw new ArgumentException("Interaction dimensions must be finite and bounded.");
            Touch = touch;
            MenuScale = menuScale;
            _wheelScale = menuScale;
            HitPadding = hitPadding;
        }

        public float ScaleFor(BattleHudViewport viewport) => ScaleFor(viewport, MenuScale);

        internal float WheelScaleFor(BattleHudViewport viewport) => ScaleFor(viewport, _wheelScale);

        private float ScaleFor(BattleHudViewport viewport, float requestedScale) => !Touch ? 1 : Math.Max(1,
            Math.Min(requestedScale, (viewport.SafeRect.height - 109 * viewport.Scale - 16) / (322 * viewport.Scale)));
    }
}
