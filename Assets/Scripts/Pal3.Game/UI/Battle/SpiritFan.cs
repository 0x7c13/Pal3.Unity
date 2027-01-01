// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System.Collections.Generic;
    using Battle;
    using Game.UI.Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    // Artwork coordinates are in 1080p pixels. The HUD and hit tests use a 600-unit canvas.
    internal sealed class SpiritFan : VisualElement
    {
        private const float Unit = 600f / 1080;
        internal const float Inset = 278 * Unit;
        internal const float RightInset = 254 * Unit;
        internal const float Reach = 256 * Unit;
        internal const float Compact = .735f;
        internal const float Expanded = .9f;
        internal const float SealRadius = 20;
        internal const float FirstAngle = -82;
        internal const float Step = 20;
        internal static readonly Vector2 Origin = new(122 * Unit, Inset);
        internal static readonly Vector2 Size = new(400 * Unit, 420 * Unit);

        private static readonly Color[] Lights =
        {
            new Color32(139, 222, 255, 255), new Color32(255, 146, 115, 255), new Color32(202, 162, 255, 255),
            new Color32(136, 236, 197, 255), new Color32(248, 199, 114, 255)
        };

        private static readonly Color Gold = new Color32(255, 196, 81, 255);
        private static readonly Color Pearl = new Color32(255, 242, 202, 255);

        private struct Blade
        {
            public Vector2 Direction;
            public Vector2 Center;
            public float Focus;
            public float Value;
            public float From;
            public int Charge;
            public float Changed;
        }

        private readonly Blade[] _blades = new Blade[5];
        private readonly List<(Vector2 Origin, Vector2 Across, Vector2 Down, Rect Uv, Color32 Tint)> _quads = new(128);
        private float _time;
        private float _open;
        private float _start;
        private float _unfoldAt;
        private float _captureUntil;
        private float _readyAt = float.NegativeInfinity;
        private float _selectedAt = float.NegativeInfinity;
        private int _selected = -1;
        private int _previous = -1;
        private bool _expanded;
        private bool _ready;
        private bool _initialized;

        internal Texture2D Atlas { get; } = MenuScreen.Load<Texture2D>("UI/SpiritFan");

        internal Color HintColor => _selected is >= 0 and < 5 ? Lights[_selected] : new Color32(255, 181, 129, 255);

        internal float HintProgress => _selected < 0 ? 1 : MenuMotion.EaseOut((_time - _selectedAt) / .117f);

        private float Scale => Mathf.LerpUnclamped(Compact, Expanded, _open);

        public SpiritFan()
        {
            generateVisualContent += Paint;
        }

        internal Vector2 GemOffset(int index) => _blades[index].Center * Unit;

        internal void Advance(BattleSession battle, int selected, bool canTransform)
        {
            _time = Time.unscaledTime;
            if (battle.SpiritOrbCount > 0)
                _captureUntil = _time + .6f;
            bool capture = _time < _captureUntil;
            bool expanded = selected >= 0 || capture;
            bool repaint = !_initialized || _expanded != expanded || _selected != selected;
            if (_expanded != expanded)
            {
                _expanded = expanded;
                _unfoldAt = _time;
                _start = _open;
            }
            if (_selected != selected)
            {
                _previous = _selected;
                _selected = selected;
                _selectedAt = _time;
            }

            float elapsed = _time - _unfoldAt;
            _open = expanded ? Mathf.LerpUnclamped(_start, 1, capture
                ? MenuMotion.EaseOut(elapsed / .28f) : MenuMotion.Settle(elapsed / .3f))
                : Mathf.SmoothStep(_start, 0, elapsed / .25f);
            float fold = .57f * (1 - Mathf.Clamp01(_open)) * Mathf.Sin(Mathf.Clamp01(_open) * Mathf.PI);
            float focusAge = _time - _selectedAt;
            bool charged = true;
            for (int i = 0; i < _blades.Length; i++)
            {
                ref Blade blade = ref _blades[i];
                int charge = battle.SpiritCharge(BattleHudView.SpiritIndex(i));
                if (!_initialized || charge != blade.Charge)
                {
                    blade.Changed = _initialized ? _time : float.NegativeInfinity;
                    blade.From = _initialized ? blade.Value : charge;
                    blade.Charge = charge;
                    repaint = true;
                }
                float age = _time - blade.Changed;
                blade.Value = Mathf.Lerp(blade.From, charge, MenuMotion.EaseOut(age / .233f));
                charged &= charge >= 3 && blade.Value >= 2.98f;
                repaint |= age < .5f || charge == 9;

                blade.Focus = i == selected ? MenuMotion.Settle(focusAge / .183f)
                    : i == _previous ? Mathf.SmoothStep(1, 0, focusAge / .133f) : 0;
                float angle = Mathf.Lerp(FirstAngle + Step * i, -40, fold);
                blade.Direction = Direction(angle * Mathf.Deg2Rad);
                float delay = (capture ? Mathf.Abs(i - 2) : i) * .0275f;
                float wave = Mathf.Clamp01((elapsed - delay) / .3f) * Mathf.PI;
                float lift = expanded ? 16 * Mathf.Sin(2 * wave) * Mathf.Sin(wave) : 0;
                blade.Center = blade.Direction * ((185 + 13 * blade.Focus + lift + (capture ? 5 : 0)) * Scale);
            }

            bool ready = charged && canTransform;
            if (ready != _ready)
            {
                _ready = ready;
                _readyAt = ready && _initialized ? _time : float.NegativeInfinity;
                repaint = true;
            }
            _initialized = true;
            if (repaint || ready || selected >= 0 || elapsed < .45f || focusAge < .2f)
                MarkDirtyRepaint();
        }

        private static Vector2 Direction(float radians) => new(Mathf.Cos(radians), Mathf.Sin(radians));

        internal static Rect Region(float x, float y, float width, float height) =>
            new(x / 1024, 1 - (y + height) / 1024, width / 1024, height / 1024);

        // Queue tightly cropped, rotated atlas regions, then submit one mesh for the entire fan.
        private void Stamp(Rect uv, Vector2 center, Vector2 size, Color tint, Vector2 up)
        {
            Vector2 across = new Vector2(-up.y, up.x) * (size.x * Unit);
            Vector2 down = -up * (size.y * Unit);
            _quads.Add((Origin + center * Unit - (across + down) * .5f, across, down, uv, tint));
        }

        private void Icon(Rect uv, Vector2 center, float radius, Color color) =>
            Stamp(uv, center, Vector2.one * (radius * 2), color, Vector2.down);

        private void Glow(Vector2 center, float radius, Color color, float alpha)
        {
            color.a = alpha;
            Icon(Region(4, 388, 120, 120), center, radius, color);
        }

        private void Star(Vector2 center, float radius, Color color) =>
            Icon(Region(256, 416, 64, 64), center, radius * (32f / 21), color);

        private void Paint(MeshGenerationContext context)
        {
            _quads.Clear();
            float scale = Scale;
            Glow(new Vector2(91, -94) * scale, 187 * scale, new Color32(30, 11, 37, 255), .62f);
            Stamp(Region(0, 512, 512, 512), new Vector2(144, -122) * (scale / 1.5f),
                Vector2.one * (512 * scale / 1.5f), Color.white, Vector2.down);

            // The incoming highlight covers the outgoing edge while the two leaves settle.
            for (int i = 0; i < _blades.Length; i++)
                if (i != _selected && (i != _previous || _blades[i].Focus == 0))
                    DrawBlade(i);
            if (_previous is >= 0 and < 5 && _blades[_previous].Focus > 0)
                DrawBlade(_previous);
            if (_selected is >= 0 and < 5)
                DrawBlade(_selected);

            bool focus = _selected == 5;
            float seal = (33 + 2 * _open) / 38 * (focus ? 1.08f : 1);
            if (_ready || focus)
                Glow(Vector2.zero, 72 * seal, Gold, .64f + .17f * Mathf.Cos(_time * 5));
            Icon(Region(_ready ? 832 : 640, 640, 192, 192), Vector2.zero, 96 * seal / 1.75f, Color.white);
            if (focus)
                Icon(Region(320, 384, 128, 128), Vector2.zero, 64 * seal / 1.25f, Color.white);
            if (_ready)
                Burst(Vector2.zero, Gold, _time - _readyAt, 1.45f, .67f);

            var mesh = context.Allocate(_quads.Count * 4, _quads.Count * 6, Atlas);
            ushort vertex = 0;
            foreach (var quad in _quads)
            {
                BattleSheet.AddQuad(mesh, vertex, quad.Origin, quad.Across, quad.Down, quad.Uv, quad.Tint);
                vertex += 4;
            }
        }

        private void DrawBlade(int index)
        {
            ref Blade blade = ref _blades[index];
            Vector2 center = blade.Center;
            Vector2 up = blade.Direction;
            float scale = Scale;
            bool focus = blade.Focus > .15f;
            bool full = blade.Value >= 8.98f;
            Color light = Lights[index];
            if (focus || full)
                Glow(center, 85 * scale, focus ? Gold : light, focus ? .9f : .42f + .24f * Mathf.Sin(_time * 4));

            // The stem starts at y=378 in each 128 x 384 tile. Crop the charged layer
            // along its local axis, keeping the ribs aligned through rotation and zoom.
            Vector2 root = center - up * (185 * scale);
            void Layer(int column, float top)
            {
                float height = 384 - top;
                Stamp(Region(128 * column, top, 128, height), root + up * ((height * .5f - 6) * scale / 1.5f),
                    new Vector2(128, height) * (scale / 1.5f), Color.white, up);
            }

            float edge = 39 + 203 * blade.Value / 9;
            if (!full)
                Layer(0, 0);
            Layer(index + 1, full ? 0 : 378 - edge * 1.5f);
            if (blade.Value > 0 && !full)
            {
                Vector2 front = root + up * (edge * scale);
                // Follow the taper at both the root and the pointed end of the leaf.
                float tip = Mathf.Clamp01((edge - 188) / 54);
                float width = Mathf.Min(edge * .4f, 70) * Mathf.Sqrt(1 - tip * tip);
                Glow(front, Mathf.Min(width * .65f, 36) * scale, light, .53f);
                Stamp(Region(844, 955, 144, 32), front, new Vector2(width, 20) * scale, Pearl, up);
            }
            if (focus || full)
                Layer(focus ? 6 : 7, 0);

            // Keep the element symbols legible as the blades unfold.
            float zoom = Mathf.LerpUnclamped(Compact, 1, _open) * (1 + blade.Focus * .115f);
            if (focus || full)
                Glow(center, 45 * zoom, focus ? Gold : light, .55f + .45f * blade.Focus);
            float row = 384 + (index == 4 ? 256 : 0) + (focus || full ? 128 : 0);
            Icon(Region(512 + index % 4 * 128, row, 128, 128), center, 32 * zoom, Color.white);
            if (focus || full)
                Star(center + Direction(_time * 1.8f + index) * (26 * zoom), (4 + blade.Focus * 2) * zoom, Pearl);
            if (blade.Charge > blade.From)
                Burst(center, light, _time - blade.Changed, zoom, .467f);

            float t = (_time - _selectedAt) / .467f;
            if (index == _selected && t < 1)
            {
                for (int j = 0; j < 5; j++)
                {
                    Vector2 offset = Direction(1.32f * j + t * 1.5f) * (25 + 31 * MenuMotion.EaseOut(t) * (j % 2 == 1 ? .8f : 1));
                    Star(center + offset + Vector2.down * (16 * t), Mathf.Sin(t * Mathf.PI) * (j % 2 == 1 ? 3 : 4.5f), Pearl);
                }
            }
        }

        private void Burst(Vector2 center, Color light, float age, float size, float duration)
        {
            float t = age / duration;
            if (t >= 1)
                return;

            float spread = MenuMotion.EaseOut(t);
            Glow(center, (48 + 16 * t) * size, light, .84f * (1 - t));
            Color pearl = Pearl;
            pearl.a = light.a = 1 - t;
            Icon(Region(128, 384, 128, 128), center, (13 + 40 * spread) * size * (64f / 59), pearl);
            for (int i = 0; i < 9; i++)
            {
                Vector2 offset = Direction(i * 2.399f) * ((41 + 14 * Mathf.Sin(i * 31)) * spread);
                Star(center + (offset + Vector2.down * (19 * t)) * size, (i % 3 + 2) * (1 - t * .5f) * size, i % 2 == 0 ? pearl : light);
            }
            Star(center, 21 * (1 - t) * size, pearl);
        }
    }
}
