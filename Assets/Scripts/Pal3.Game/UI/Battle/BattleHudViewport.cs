// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using UnityEngine;
    using Battle;

    public readonly struct BattleHudViewport
    {
        public Rect Viewport
        {
            get;
        }

        public Rect SafeRect
        {
            get;
        }

        public float Scale
        {
            get;
        }

        public Vector2 CanvasSize => SafeRect.size / Scale;

        internal Rect BottomControls
        {
            get
            {
                Vector2 canvas = CanvasSize;
                float width = Math.Min(canvas.x, canvas.y * (16f / 9f));
                return new Rect((canvas.x - width) / 2, 0, width, canvas.y);
            }
        }

        public Rect ReferenceRect => BattleHudLayout.ContentRect(SafeRect);

        // Insets are outer-layer GUI points: left, top, right, bottom.
        public BattleHudViewport(Rect viewport, Vector4 insets)
        {
            Viewport = viewport;
            float left = Mathf.Clamp(insets.x, 0, Math.Max(0, viewport.width - 1));
            float top = Mathf.Clamp(insets.y, 0, Math.Max(0, viewport.height - 1));
            float right = Mathf.Clamp(insets.z, 0, Math.Max(0, viewport.width - left - 1));
            float bottom = Mathf.Clamp(insets.w, 0, Math.Max(0, viewport.height - top - 1));
            SafeRect = new Rect(viewport.x + left, viewport.y + top, Math.Max(1, viewport.width - left - right), Math.Max(1, viewport.height - top - bottom));
            Scale = Math.Max(.001f, Math.Min(SafeRect.width / 800, SafeRect.height / 600));
        }

        public Vector2 ToCanvas(Vector2 point) => (point - SafeRect.position) / Scale;

        public Vector2 ToViewport(Vector2 point) => SafeRect.position + point * Scale;

        public Vector2 NativeToViewport(Vector2 point) => new Vector2(SafeRect.xMax, SafeRect.y) + (point - new Vector2(800, 0)) * Scale;

        public Vector2 ProjectionReferencePoint(Vector2 native, bool expandReference) =>
            ProjectionReferencePoint(native, expandReference ? Math.Min(Viewport.width / 800, Viewport.height / 600) : Viewport.width / 800);

        public Vector2 ProjectionReferencePoint(Vector2 native, float projectionScale) =>
            Viewport.center + (native - new Vector2(400, 300)) * projectionScale;

        public Vector2 SpiritOrbPoint(BattleSpiritOrbSnapshot orb, bool expandReference) =>
            SpiritOrbPoint(orb, expandReference ? Math.Min(Viewport.width / 800, Viewport.height / 600) : Viewport.width / 800);

        public Vector2 SpiritOrbPoint(BattleSpiritOrbSnapshot orb, float projectionScale, Vector2? landing = null) =>
            SpiritOrbPoint(new Vector2(orb.Position.X, orb.Position.Y), new Vector2(orb.Origin.X, orb.Origin.Y),
                new Vector2(orb.Destination.Center.X, orb.Destination.Center.Y), projectionScale, landing);

        public Vector2 SpiritOrbPoint(Vector2 point, Vector2 origin, Vector2 destination, bool expandReference) =>
            SpiritOrbPoint(point, origin, destination, expandReference ? Math.Min(Viewport.width / 800, Viewport.height / 600) : Viewport.width / 800);

        public Vector2 SpiritOrbPoint(Vector2 point, Vector2 origin, Vector2 destination, float projectionScale, Vector2? landing = null)
        {
            Vector2 travel = destination - origin;
            float progress = travel.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(point - origin, travel) / travel.sqrMagnitude) : 1;
            Vector2 offset = ProjectionReferencePoint(origin, projectionScale) - NativeToViewport(origin);
            Vector2 endOffset = landing.HasValue ? landing.Value - NativeToViewport(destination) : Vector2.zero;
            return NativeToViewport(point) + Vector2.Lerp(offset, endOffset, progress);
        }

        public Rect StateCard(int localIndex, int partyCount = 4)
        {
            Rect layout = BottomControls;
            if (partyCount > 4)
            {
                // Include the first card's wider magic sword gauges in the fit.
                const float contentWidth = BattleHudLayout.StateCardContentWidth;
                float slotWidth = layout.width / partyCount;
                float scale = Mathf.Min(1f, slotWidth / contentWidth);
                return new Rect(layout.x + localIndex * slotWidth, layout.yMax - 109 * scale,
                    contentWidth * scale, BattleHudLayout.StateCardHeight * scale);
            }

            float x = BattleHudLayout.StateCard(localIndex).x + localIndex * (layout.width - 800) / 3;
            return new Rect(layout.x + x, layout.yMax - 109, 200, BattleHudLayout.StateCardHeight);
        }
    }
}
