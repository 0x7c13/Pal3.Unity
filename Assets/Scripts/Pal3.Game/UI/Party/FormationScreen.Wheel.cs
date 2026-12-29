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
        private readonly Vector2[] _points = new Vector2[6];
        private readonly VisualElement[] _hits = new VisualElement[6];
        private readonly VisualElement[] _empty = new VisualElement[6];
        private readonly Label[] _names = new Label[6];
        private readonly VisualElement[] _markers = new VisualElement[6];
        private VisualElement[] _tokens;
        private VisualElement[] _flags;
        private Vector2[] _from;
        private float _flight = -1;
        private VisualElement _wheel;
        private VisualElement _route;
        private VisualElement _plates;
        private Image _ticks;
        private Texture2D _art;
        private float _scale;

        private string PositionName(int slot) => T("水火风雷土中", "水火風雷土中")[slot].ToString();

        internal static Color ColorOf(int slot) => slot == CenterSlot ? Gold : Elements[Glyphs[slot]];

        private static Rect Centered(Vector2 center, float size) =>
            new(center.x - size / 2, center.y - size / 2, size, size);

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

        private Image Symbol(VisualElement parent, int tile, Rect rect, Color color)
        {
            var uv = Tile(tile);
            return Add(parent, new Image { image = _art, uv = uv, tintColor = color, scaleMode = ScaleMode.StretchToFill }, rect);
        }

        private void DrawWheel(Rect area, bool entering)
        {
            _art = Load<Texture2D>("UI/Party/FormationArt");
            _scale = Mathf.Min(area.width / 740, area.height / 660);
            float u = _scale;
            var size = new Vector2(780, 688) * u;
            _wheel = Box(_page, new Rect(area.center - size / 2, size), "formation-wheel");
            Add(_wheel, new Image { image = Load<Texture2D>("UI/Party/FormationWheel") }, new Rect(Vector2.zero, size));
            var center = size / 2;
            _ticks = Symbol(_wheel, 15, Centered(center, 666 * u), new Color(1, .9f, .63f, .56f));
            for (int i = 0; i < _points.Length; i++)
                _points[i] = center + SlotOffset(i, 244 * u);
            _route = Box(_wheel, new Rect(Vector2.zero, size));
            _route.generateVisualContent += DrawRoute;
            for (int i = 0; i < _points.Length; i++)
            {
                var p = _points[i];
                Color tint = ColorOf(i);
                _hits[i] = HitBox(_wheel, Centered(p, 184 * u), i, style: "formation-slot");
                Symbol(_wheel, 9, Centered(p, 254 * u), tint).style.opacity = .74f;
                var orb = Box(_wheel, Centered(p, 134 * u), "formation-disc");
                orb.style.backgroundColor = Color.Lerp(new Color(.03f, .06f, .12f), tint, .14f);
                _empty[i] = Symbol(_wheel, Glyphs[i], Centered(p, 64 * u), tint);
                Symbol(_wheel, 10, Centered(p, 183 * u), tint);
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
                var token = _tokens[i] = Box(_wheel, Centered(Vector2.zero, 128 * u), "formation-member");
                token.style.translate = Offset(_points[slot]);
                var face = Box(token, new Rect(0, 0, 128 * u, 128 * u), "formation-disc");
                face.style.backgroundColor = Color.Lerp(new Color(.045f, .095f, .16f), ColorOf(slot), .32f);
                Face(face, _menu.Members[i], new Rect(0, 0, 128 * u, 128 * u));
                var flag = _flags[i] = Symbol(token, 12, new Rect(-17 * u, -9 * u, 45 * u, 53 * u), Color.white);
                Symbol(flag, 6, new Rect(8 * u, 8 * u, 29 * u, 29 * u), Gold);
                if (entering)
                    Enter(face, 35 + 45 * i);
            }
            _plates = Box(_wheel, new Rect(Vector2.zero, size));
            for (int i = 0; i < _points.Length; i++)
            {
                Vector2 p = _points[i] + new Vector2(-94, 53) * u;
                var plate = Symbol(_plates, 14, new Rect(p, new Vector2(188, 41) * u), Color.white);
                for (int edge = 0; edge <= 1; edge++)
                    Symbol(plate, 14, new Rect(0, edge * 40 * u, 188 * u, Mathf.Max(1, 1.25f * u)), ColorOf(i));
                Text(plate, PositionName(i), new Rect(22 * u, 0, 38 * u, 41 * u), 1.15f * u / U,
                    null, TextAnchor.MiddleCenter).style.color = ColorOf(i);
                Box(plate, new Rect(65 * u, 10 * u, 1, 21 * u), "line");
                _names[i] = Text(plate, "", new Rect(71 * u, 0, 93 * u, 41 * u), 1.21f * u / U, null, TextAnchor.MiddleCenter);
            }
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
                _empty[i].style.display = member < 0 ? DisplayStyle.Flex : DisplayStyle.None;
                _markers[i].EnableInClassList("lit", i == focus);
                _markers[i].EnableInClassList("source", Moving && i == Slot && i != focus);
                ((Image)_names[i].parent).tintColor = i == focus ? new Color32(96, 54, 25, 245) : new Color32(6, 18, 33, 245);
                _names[i].text = member < 0 ? "空位" : _menu.Members[member].Name;
                _names[i].style.color = i == focus || i == Slot ? Gold : member < 0 ? Accent : new Color32(255, 247, 230, 255);
            }
            for (int i = 0; i < _tokens.Length; i++)
                Feedback.Select(_tokens[i], i == Selected, "selected");
            _route.MarkDirtyRepaint();
        }

        private void DrawRoute(MeshGenerationContext context)
        {
            if (!Moving || _target == Slot)
                return;
            PaintRoute(context.painter2D, _points[Slot], _points[_target], _points[CenterSlot], _scale, _lineup.At(_target) >= 0);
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
            _ticks.style.rotate = new Rotate(new Angle(Time.unscaledTime * 2.8f));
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
