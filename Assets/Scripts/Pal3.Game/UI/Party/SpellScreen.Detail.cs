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

    internal sealed partial class SpellScreen
    {
        private Image _glyph;
        private Image _orbit;
        private Image _light;
        private float _revealAt;
        private VisualElement _effects;
        private float _pulseAt = -1;

        private void DrawDetails()
        {
            DismissNotice();
            _details.Clear();
            _glyph = null;
            _pulseAt = -1;
            float w = _rightPane.width;
            float h = _rightPane.height;
            float u = Mathf.Min(U, w / 625);
            var spell = Selected;
            if (spell == null)
            {
                Emblem(_details, new Rect(0, .17f * h, w, .45f * h), Load<Texture2D>("UI/Party/Skills"));
                Text(_details, T("尚未习得仙术或特技", "尚未習得仙術或特技"),
                    new Rect(0, .64f * h, w, .14f * h), 1.36f, "gold", TextAnchor.MiddleCenter);
                return;
            }

            float cx = w * (_portrait ? .20f : .5f);
            float cy = h * (.19f - (_portrait ? 0 : .01f));
            float size = Mathf.Min(.405f * h, (_portrait ? .39f : .45f) * w);
            var color = Tint(spell.Group);
            if (spell.Id == 329)
                color = Elements[0];
            else if (spell.Id == 326)
                color = Mint;
            var stage = Box(_details, new Rect(0, 0, _portrait ? .44f * w : w, h * .40f), "bag-info");
            stage.style.overflow = Overflow.Hidden;
            Add(stage, new Image
            {
                image = Load<Texture2D>("UI/Party/SpellBackdrop"),
                tintColor = color,
                scaleMode = ScaleMode.StretchToFill
            }, new Rect(0, cy - size * .55f, _portrait ? w * .43f : w, 1.2f * size));
            _light = StageArt(stage, "Glow", cx, cy, size * .96f, color);
            _orbit = Art(stage, SpellArt.Orbit, cx, cy, size * .96f, Color.white);
            _glyph = Art(stage, SpellArt.Glyph(spell.Id), cx, cy, size * .84f, Color.white);
            AnimateGlyph(Time.unscaledTime);

            float x = _portrait ? .41f * w : 0;
            float width = w - x;
            float y = (_portrait ? .025f : .398f) * h;
            float line = _portrait ? .112f * h : .066f * h;
            float font = Mathf.Min(39 * u, width * .76f / spell.Name.Length);
            Text(_details, spell.Name, new Rect(x, y, width, line), font / _unit, "gold", TextAnchor.MiddleCenter);
            for (int side = -1; side <= 1; side += 2)
            {
                float dx = x + width / 2 + side * (font * spell.Name.Length * .55f + 22 * u);
                float length = Mathf.Min(94 * u, width / 2 - Mathf.Abs(dx - x - width / 2));
                Diamond(_details, dx, y + line / 2, 7 * u, Gold);
                Box(_details, new Rect(side < 0 ? dx - length : dx, y + line / 2, length, 1)).generateVisualContent +=
                    side < 0 ? DrawLeft : MenuArt.DrawAccent;
            }

            string kind = spell.Group == SpellGroup.Dual ? spell.Elements : spell.Group == SpellGroup.Technique ?
                "特技" : GroupName(spell.Group) + T("系仙术", "系仙術");
            string summary = $"{kind}    ·    {spell.Range}    ·    {spell.Cost}";
            if (spell.ExtraCost != null)
                summary += " ＋ " + spell.ExtraCost;
            Text(_details, summary, new Rect(x, y + line, width, line), Mathf.Min(1.04f * u / U, width / (_unit * summary.Length * .84f)),
                "muted", TextAnchor.MiddleCenter).style.color = color;
            float height = (_portrait ? .41f : .615f) * h - y - 2 * line;
            var description = new Rect(x, y + 2 * line, width, height);
            if (spell.Training != null)
            {
                description.height = height * .54f;
                Text(_details, spell.Training, new Rect(x, description.yMax, width, height - description.height),
                    Mathf.Min(.88f * u / U, width / (_unit * spell.Training.Length * .8f)), "muted", TextAnchor.MiddleCenter);
            }
            Wrapped(_details, spell.Description, description, u);
            _effects = Box(_details, new Rect(w * .025f, .615f * h, w * .95f, .385f * h), "bag-info");
            if (_portrait)
                Place(_effects, w * .025f, .41f * h, w * .95f, .59f * h);
            DrawEffects(false);
        }

        private static void DrawLeft(MeshGenerationContext context) =>
            MenuArt.Gradient(context, context.visualElement.contentRect, Color.clear, new Color32(252, 228, 175, 192));

        private void Wrapped(VisualElement parent, string copy, Rect rect, float u)
        {
            if (string.IsNullOrEmpty(copy))
                return;
            float font = Mathf.Min(21 * u, rect.width * 1.88f / copy.Length);
            if (copy.Length * font > rect.width * .95f)
                font = Mathf.Min(font, rect.height * .38f);
            var label = Text(parent, copy, rect, font / _unit, null, TextAnchor.MiddleCenter);
            label.style.whiteSpace = WhiteSpace.Normal;
        }

        private void DrawEffects(bool expand)
        {
            _effects.Clear();
            var spell = Selected;
            float w = _rightPane.width * .95f;
            float h = _rightPane.height * (_portrait ? .59f : .385f);
            float u = Mathf.Min(U, w / 600);
            if (expand)
                Enter(_effects, 0);
            if (_target < 0)
                DrawMastery(spell, w, h, u);

            float y = _target >= 0 ? 0 : h * .325f;
            float bar = h * .20f;
            string title = _target >= 0 ? T("选择施术对象", "選擇施術對象") :
                spell.Field ? spell.Single ? T("可选目标", "可選目標") : T("施术预览", "施術預覽") :
                T("战斗效果", "戰鬥效果");
            Text(_effects, title, new Rect(0, y, .44f * w, bar), 1.16f * u / U, _target >= 0 ? "gold" : null);
            float left = (26 * title.Length + 10) * u;
            float right = w - Mathf.Max(150, spell.Status.Length * 16 + 30) * u;
            Box(_effects, new Rect(left, y + bar / 2, right - left, 1), "line");
            if (!spell.Field)
                Art(_effects, 56, w - 106 * u, y + bar / 2, 18 * u, Accent);
            Text(_effects, spell.Status, new Rect(.49f * w, y, .51f * w, bar), u / U, "muted", TextAnchor.MiddleRight)
                .style.color = spell.Field && !spell.Usable ? Vitals[0] : Accent;

            y += bar;
            if (!spell.Field)
            {
                Wrapped(_effects, spell.Effect, new Rect(0, y, w, h - y), u);
                return;
            }
            float step = w / _menu.Members.Length;
            float width = Mathf.Min(step - 8 * u, 164 * u);
            for (int n = 0; n < _menu.Members.Length; n++)
                Recipient(n, new Rect(step * (n + .5f) - width / 2, y, width, h - y), Mathf.Min(u, width / 138));
        }

        private void DrawMastery(Spell spell, float w, float h, float u)
        {
            var row = new Rect(0, .026f * h, w, .185f * h);
            if (spell.Rank == 0)
            {
                Text(_effects, "角色特技", row, 1.12f);
                string owner = _menu.Members[_menu.Selected].Name + T("专属", "專屬");
                if (spell.Uses >= 0)
                    owner += $"   ·   {spell.Uses} 次";
                Text(_effects, owner, row, 1, "muted", TextAnchor.MiddleRight);
                return;
            }
            Text(_effects, T("熟练度", "熟練度") + $"  Lv. {spell.Rank}", row, 1.1f * u / U, "gold");
            Text(_effects, $"已用 {spell.Uses} 次", new Rect(w * .285f, row.y, w * .32f, row.height), .98f * u / U, "muted");
            string next = spell.Remaining == 0 ? T("已达最高等级", "已達最高等級") :
                $"再用 {spell.Remaining} 次升至 Lv. {spell.Rank + 1}";
            Text(_effects, next, row, .98f * u / U, "muted", TextAnchor.MiddleRight);
            Track(_effects, new Rect(0, .241f * h, w, 5 * u), Gold, spell.Progress);
            Diamond(_effects, 0, .241f * h + 2.5f * u, 9 * u, Gold);
            Diamond(_effects, w, .241f * h + 2.5f * u, 9 * u, spell.Remaining == 0 ? Gold : Accent);
        }

        private void Recipient(int index, Rect rect, float u)
        {
            var member = _menu.Members[index];
            var (gain, hp, mp, eligible) = Selected.Targets[index];
            bool aimed = index == _target;
            var panel = Selected.Single && Selected.Usable && eligible ? HitBox(_effects, rect, index) : Box(_effects, rect);
            float w = rect.width;
            float h = rect.height;
            bool tall = _target >= 0;
            if (aimed)
            {
                panel.AddToClassList("spell-target");
                Diamond(panel, w / 2, 0, 9 * u, Gold);
                Diamond(panel, w / 2, h, 9 * u, Gold);
            }
            else if (!eligible)
                panel.style.opacity = .62f;

            float size = (tall ? 70 : 50) * u;
            var circle = Box(panel, new Rect(tall ? (w - size) / 2 : 3 * u, h * (tall ? .23f : .30f) - size / 2,
                size, size), "member");
            circle.EnableInClassList("current", aimed);
            Face(circle, member, new Rect(0, 0, size, size));
            float x = tall ? 0 : size + 4 * u;
            Text(panel, member.Name, new Rect(x, h * (tall ? .41f : .025f), w - x, h * (tall ? .15f : .24f)),
                u / U, aimed ? "gold" : null, TextAnchor.MiddleCenter);
            var amount = Text(panel, gain, new Rect(x, h * (tall ? .56f : .26f), w - x, h * (tall ? .21f : .37f)),
                (gain.Contains('\n') ? .72f : tall ? 1.05f : .86f) * u / U, "muted", TextAnchor.MiddleCenter);
            if (eligible)
                amount.style.color = Mint;

            int vital = hp == 0 && mp > 0 ? 2 : 0;
            int current = member.Current[vital];
            int max = Math.Max(1, member.Maximum[vital]);
            float y = h * (tall ? .78f : .65f);
            var track = Box(panel, new Rect(.06f * w, y, .88f * w, 5 * u), "track");
            Box(track, new Rect(0, 0, .88f * w * (current + (vital == 0 ? hp : mp)) / max, 5 * u), "gain");
            Box(track, new Rect(0, 0, .88f * w * current / max, 5 * u)).style.backgroundColor = Vitals[vital];
            Text(panel, $"{VitalNames[vital]} {current} / {max}", new Rect(0, y + 5 * u, w, h - y - 5 * u), .85f * u / U,
                aimed ? "gold" : "muted", TextAnchor.MiddleCenter);
        }

        protected override void OnFrame()
        {
            base.OnFrame();
            if (!Interactive || _glyph == null)
                return;
            AnimateGlyph(Time.unscaledTime);
        }

        private void AnimateGlyph(float time)
        {
            // Leave the landscape still while the seal opens, then let the two glints drift.
            float age = time - _revealAt;
            float settle = 1 - Mathf.Clamp01(age / .52f);
            float turn = settle * settle * settle;
            float pulse = _pulseAt < 0 ? 0 : Mathf.Sin(Mathf.Clamp01((time - _pulseAt) * 2) * Mathf.PI);
            _orbit.style.rotate = new Rotate(new Angle(time * 7 % 360 - 65 * turn));
            _orbit.style.scale = new Scale(Vector2.one * (1 - .26f * turn + .06f * pulse));
            _light.style.opacity = .34f + .46f * Mathf.Sin(settle * Mathf.PI) + .16f * pulse;
            _glyph.style.scale = new Scale(Vector2.one * (SpellArt.RevealScale(age / .34f) + .11f * pulse));
        }
    }
}
