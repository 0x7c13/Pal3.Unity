// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class FormationScreen
    {
        private const int CenterSlot = 5;

        // Clockwise from water. The battle data stores wind before thunder.
        private static readonly int[] Clockwise = { 0, 1, 3, 2, 4 };
        private static readonly int[] Glyphs = { 0, 1, 3, 2, 4, 5 };
        private FormationWheel _formation;

        private Vector2[] _points => _formation.Points;
        private VisualElement _wheel => _formation.Root;

        private readonly VisualElement[] _hits = new VisualElement[6];
        private readonly VisualElement[] _markers = new VisualElement[6];
        private VisualElement[] _tokens;
        private VisualElement[] _flags;
        private Vector2[] _from;
        private float _flight = -1;
        private VisualElement _route;
        private VisualElement _plates;

        internal static Color ColorOf(int slot) => slot == CenterSlot ? Gold : Elements[Glyphs[slot]];

        internal static int Glyph(int slot) => Glyphs[slot];

        internal static Rect Tile(int tile) => new(tile % 4 * .25f, (3 - tile / 4) * .25f, .25f, .25f);

        internal static Vector2 SlotOffset(int slot, float radius)
        {
            if (slot == CenterSlot)
                return Vector2.zero;
            float angle = Array.IndexOf(Clockwise, slot) * 2 * Mathf.PI / Clockwise.Length;
            return new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle)) * radius;
        }

        internal static Vector2 Travel(Vector2 start, Vector2 delta, float t)
        {
            float progress = MenuMotion.Sweep(t);
            return start + delta * progress + Vector2.Perpendicular(delta) * (.3f * Mathf.Sin(progress * Mathf.PI));
        }

        private Image Symbol(VisualElement parent, int tile, Rect rect, Color color) =>
            _formation.Symbol(parent, tile, rect, color);

        private void DrawWheel(Rect area, bool entering)
        {
            float u = Mathf.Min(area.width / 740, area.height / 660);
            _formation = new FormationWheel(this, _page, area.center, u);
            _route = Box(_wheel, new Rect(0, 0, 780 * u, 688 * u));
            _route.generateVisualContent += DrawRoute;
            for (int i = 0; i < _points.Length; i++)
            {
                var p = _points[i];
                _hits[i] = HitBox(_wheel, Centered(p, 184 * u), i, style: "formation-slot");
                _formation.DrawSlot(i);
                _markers[i] = Symbol(_wheel, 11, Centered(p, 186 * u), Gold);
                _markers[i].AddToClassList("formation-ring");
                Symbol(_markers[i], 9, new Rect(-44 * u, -44 * u, 274 * u, 274 * u), Gold).style.opacity = .58f;
            }

            int count = _menu.Members.Length;
            _tokens = new VisualElement[count];
            _flags = new VisualElement[count];
            _from = new Vector2[count];
            _flight = -1;
            for (int i = 0; i < count; i++)
            {
                int slot = _lineup.Positions[i];
                var token = _tokens[i] = _formation.DrawMember(slot, _menu.Members[i]);
                var flag = _flags[i] = Symbol(token, 12, new Rect(-17 * u, -9 * u, 45 * u, 53 * u), Color.white);
                Symbol(flag, 6, new Rect(8 * u, 8 * u, 29 * u, 29 * u), Gold);
                if (entering)
                    Enter(token[0], 35 + 45 * i);
            }
            _plates = _formation.DrawPlates();
            UpdateFlags();
            FocusSlot();
            if (entering)
                Enter(_wheel, 0);
        }

        private void UpdateFlags()
        {
            for (int i = 0; i < _flags.Length; i++)
                _flags[i].style.display = i == _lineup.Leader ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void FocusSlot()
        {
            int focus = Moving ? _target : Slot;
            for (int i = 0; i < _points.Length; i++)
            {
                int member = _lineup.At(i);
                _formation.SetSlot(i, member < 0 ? null : _menu.Members[member].Name, i == focus, i == Slot);
                _markers[i].EnableInClassList("lit", i == focus);
                _markers[i].EnableInClassList("source", Moving && i == Slot && i != focus);
            }
            for (int i = 0; i < _tokens.Length; i++)
                Feedback.Select(_tokens[i], i == Selected, "selected");
            _route.MarkDirtyRepaint();
        }

        private void DrawRoute(MeshGenerationContext context)
        {
            if (!Moving || _target == Slot)
                return;
            PaintRoute(context.painter2D, _points[Slot], _points[_target], _points[CenterSlot], _formation.Scale, _lineup.At(_target) >= 0);
        }

        internal static void PaintRoute(Painter2D painter, Vector2 start, Vector2 end, Vector2 center, float scale, bool swap)
        {
            Vector2 axis = (end - start).normalized;
            Vector2 side = Vector2.Perpendicular(axis);
            float bend = start == center || end == center ? 0 : Vector2.Dot((start + end) / 2 - center, side) > 0 ? 1 : -1;
            Vector2 mid = (start + end) / 2 + side * (bend * 44 * scale);
            // Leave room below each orb for its nameplate.
            start += axis * ((axis.y > .6f ? 108 : 85) * scale);
            end -= axis * ((axis.y < -.6f ? 108 : 85) * scale);
            painter.strokeColor = Gold;
            painter.lineWidth = 2.6f * scale;
            painter.BeginPath();
            painter.MoveTo(start);
            painter.QuadraticCurveTo(mid, end);
            painter.Stroke();
            Arrow(end, (end - mid).normalized);
            if (swap)
                Arrow(start, (start - mid).normalized);

            void Arrow(Vector2 tip, Vector2 forward)
            {
                var tail = tip - forward * (14 * scale);
                var wing = Vector2.Perpendicular(forward) * (7 * scale);
                painter.BeginPath();
                painter.MoveTo(tail + wing);
                painter.LineTo(tip);
                painter.LineTo(tail - wing);
                painter.Stroke();
            }
        }

        private static Translate Offset(Vector2 point) => new(point.x, point.y);

        private void Arrange()
        {
            // Restart from each visible position so rapid swaps stay continuous.
            _flight = -1;
            for (int i = 0; i < _tokens.Length; i++)
            {
                var offset = _tokens[i].style.translate.value;
                _from[i] = new Vector2(offset.x.value, offset.y.value);
                _tokens[i].style.scale = StyleKeyword.Null;
                if ((_points[_lineup.Positions[i]] - _from[i]).sqrMagnitude > .01f)
                {
                    _flight = Time.unscaledTime;
                    _tokens[i].BringToFront();
                }
                _tokens[i][0].style.backgroundColor = Color.Lerp(new Color(.045f, .095f, .16f), ColorOf(_lineup.Positions[i]), .32f);
            }
            if (_flight < 0)
                _plates.BringToFront();
        }

        protected override void OnFrame()
        {
            base.OnFrame();
            if (!Interactive)
                return;
            _formation.Ticks.style.rotate = new Rotate(new Angle(Time.unscaledTime * 2.8f));
            if (_flight < 0)
                return;
            float t = Mathf.Clamp01((Time.unscaledTime - _flight) / .32f);
            for (int i = 0; i < _tokens.Length; i++)
            {
                Vector2 delta = _points[_lineup.Positions[i]] - _from[i];
                if (i == _drag || delta.sqrMagnitude < .01f)
                    continue;
                float lift = Mathf.Sin(t * Mathf.PI);
                _tokens[i].style.translate = Offset(Travel(_from[i], delta, t));
                _tokens[i].style.scale = new Scale(Vector2.one * (1 + .06f * lift));
            }
            if (t >= 1)
            {
                _flight = -1;
                _plates.BringToFront();
                if (_drag >= 0)
                    _tokens[_drag].BringToFront();
            }
        }
    }
}
