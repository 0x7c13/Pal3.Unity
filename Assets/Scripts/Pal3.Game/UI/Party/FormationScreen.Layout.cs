// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class FormationScreen
    {
        private VisualElement _details;
        private VisualElement _profile;
        private VisualElement _stats;
        private VisualElement _controls;
        private float _width;
        private float _height;
        private float _u;

        protected override void BuildContent(bool entering)
        {
            float h = _bounds.height - 206 * U;
            float top = _bounds.y + 98 * U;
            float left = _portrait ? _bounds.width : _bounds.width * .55f;
            float wheelHeight = _portrait ? Mathf.Min(h * .55f, left * .9f) : h;
            DrawWheel(new Rect(_bounds.x, top, left, wheelHeight), entering);

            _width = _portrait ? Mathf.Min(_bounds.width, 630 * U) : _bounds.width * .415f;
            _height = Mathf.Min(598 * U, _portrait ? h - wheelHeight - 14 * U : h);
            _u = Mathf.Min(U, _width / 560, _height / 540);
            float x = _portrait ? _bounds.center.x - _width / 2 : _bounds.xMax - _width;
            float y = top + (_portrait ? h - _height : (h - _height) / 2);
            if (!_portrait)
                Box(_page, new Rect(x - _bounds.width * .035f, y + .05f * _height, 1, _height * .9f), "line");
            var panel = new Rect(x, y, _width, _height);
            _controls = Box(_page, panel, "bar");
            _details = Box(_page, panel);
            _profile = null;
            ShowProfile(entering);
            if (entering)
                Enter(_controls, 110);
        }

        protected override void Navigation()
        {
            base.Navigation();
            // Switching input devices only changes the footer while the strategy list is open.
            if (Strategy && _details.style.display.value == DisplayStyle.None)
                return;
            foreach (var hit in _hits)
                hit.SetEnabled(!Strategy);
            _details.style.display = Strategy ? DisplayStyle.None : DisplayStyle.Flex;
            DrawControls();
        }

        protected override void DrawActions()
        {
            if (_control >= 0)
            {
                Hint(_prompts.Back, "返回", MenuCommand.Back);
                Hint(_prompts.Confirm, T("确认", "確認"), ActionId.Confirm, true);
                return;
            }
            if (_prompts.JoystickHints && !Moving && !Strategy)
                Hint("→", "操作", null);
            if (Strategy)
            {
                Hint(_prompts.Back, "返回", MenuCommand.Back);
                if (!Direct)
                    Hint(_prompts.Confirm, T("切换", "切換"), ActionId.Confirm, true);
                return;
            }
            BackHint(Moving);
            if (!Moving || _target != Slot)
            {
                string label = !Moving ? T("调整阵位", "調整陣位") :
                    _lineup.At(_target) < 0 ? T("确认移入", "確認移入") : T("确认互换", "確認互換");
                Hint(_prompts.Confirm, label, ActionId.Confirm, true);
            }
            if (!Direct)
                Hint(_prompts.JoystickHints && !Moving ? "↕" : Pad ? "＋" : "↔↕", Moving ? T("选择阵位", "選擇陣位") : T("选择角色", "選擇角色"), null);
        }

        private void ShowProfile(bool animate = true)
        {
            if (_profile != null && !animate)
                _profile.RemoveFromHierarchy();
            else if (_profile != null)
            {
                // Only the portraits cross-fade. Two sets of overlapping numbers are hard to read.
                _stats.RemoveFromHierarchy();
                var previous = _profile;
                previous.AddToClassList("departing");
                previous.schedule.Execute(previous.RemoveFromHierarchy).StartingIn(180);
            }
            float w = _width;
            float h = _height * .54f;
            float u = _u;
            float s = u / U;
            var member = _menu.Members[Selected];
            _profile = Box(_details, new Rect(0, 0, w, h), "formation-profile");
            float hair = MenuArt.Hairline(_menu.Rose, member.Artwork) / 256f;
            float size = Mathf.Min(w * .42f, h * .94f / (2 - hair));
            Symbol(_profile, 13, Centered(new Vector2(w * .795f, h * .44f), w * .49f),
                new Color(1, .83f, .55f, .27f));
            var portrait = Box(_profile, new Rect(w * .795f - size / 2, h - 2 * size, size, 2 * size));
            if (member.Portrait != null)
                portrait.generateVisualContent += c => MenuArt.DrawPortrait(c, member.Portrait);
            _stats = Box(_profile, new Rect(0, 0, w, h));
            Text(_stats, member.Name, new Rect(0, .07f * h, w * .54f, h * .26f), 2.27f * s, "gold");
            Text(_stats, "Lv. " + member.Level, new Rect((member.Name.Length * 48 + 18) * u,
                .1f * h, 128 * u, h * .25f), 1.12f * s, "muted");
            Badge(_stats, Slot, 0, .39f * h);
            if (_lineup.Leader == Selected)
            {
                Symbol(_stats, 6, new Rect(135 * u, .39f * h - 14 * u, 28 * u, 28 * u), Gold);
                Text(_stats, T("带队", "帶隊"), new Rect(171 * u, .39f * h - 20 * u, 100 * u, 40 * u), 1.12f * s, "gold");
            }
            for (int i = 0; i < 3; i++)
            {
                float cy = (.56f + i * .135f) * h;
                Text(_stats, VitalNames[i].ToString(), new Rect(0, cy - 20 * u, 32 * u, 40 * u), 1.12f * s).style.color = Vitals[i];
                Track(_stats, new Rect(37 * u, cy - 2 * u, w * .32f - 37 * u, 5 * u), Vitals[i],
                    (float)member.Current[i] / Mathf.Max(1, member.Maximum[i]));
                Text(_stats, member.Current[i] + " / " + member.Maximum[i], new Rect(w * .33f, cy - 20 * u,
                    w * .235f, 40 * u), 1.02f * s, null, TextAnchor.MiddleRight);
            }
            if (animate)
                Enter(_profile, 0);
        }

        private void Badge(VisualElement parent, int slot, float x, float cy)
        {
            Color color = ColorOf(slot);
            Symbol(parent, Glyphs[slot], new Rect(x, cy - 14 * _u, 28 * _u, 28 * _u), color);
            Text(parent, PositionName(slot) + "位", new Rect(x + 36 * _u, cy - 20 * _u, 80 * _u, 40 * _u),
                1.18f * _u / U).style.color = color;
        }
    }
}
