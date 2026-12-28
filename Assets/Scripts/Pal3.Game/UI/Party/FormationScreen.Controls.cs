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
        private void DrawControls(bool animate = true)
        {
            _controls.Clear();
            if (Strategy)
            {
                DrawStrategy(animate);
                return;
            }
            float top = _height * .575f;
            if (Moving)
            {
                DrawMove(top);
                return;
            }

            bool leader = _lineup.Leader == Selected;
            bool support = _lineup.Candidates.Length > 0;
            float row = support ? (_height - top - 36 * _u) / 3 : (_height - top) / 2.35f;
            string reason = _lineup.Sailing ? T("航行中无法更换", "航行中無法更換") : T("仅迷宫内可更换", "僅迷宮內可更換");
            ActionRow(top, row, ActionId.Lead, 6, leader ? T("当前带队", "當前帶隊") : T("设为带队", "設為帶隊"),
                leader || _lineup.CanLead ? "" : reason, Pad ? _prompts.Shortcut : "F", !leader && _lineup.CanLead);
            ActionRow(top + row, row, ActionId.Strategy, 7, T("战斗策略", "戰鬥策略"),
                (Flags & 32) != 0 ? T("自动", "自動") : T("手动", "手動"), Pad ? _prompts.Compare : "R", true);
            top += 2 * row;
            Box(_controls, new Rect(0, top, _width, 1), "line");
            if (support)
                DrawProtection(top, row);
        }

        private void ActionRow(float y, float h, ActionId action, int tile, string label, string value, string key, bool enabled)
        {
            float u = _u;
            float w = _width;
            var rect = new Rect(0, y, w, h);
            var row = enabled ? HitBox(_controls, rect, action) : Box(_controls, rect);
            Box(row, new Rect(0, 0, w, 1), "line");
            Feedback.Select(row, enabled && _control == (action == ActionId.Lead ? 0 : 1), "active");
            Symbol(row, tile, new Rect(12 * u, h / 2 - 16 * u, 32 * u, 32 * u), enabled ? Accent : Gold);
            Text(row, label, new Rect(62 * u, 0, 210 * u, h), 1.35f * u / U);
            float margin = enabled ? 75 * u : 14 * u;
            Text(row, value, new Rect(w / 2, 0, w / 2 - margin, h), 1.12f * u / U, "muted", TextAnchor.MiddleRight);
            if (enabled && !Direct && key.Length > 0)
                Key(row, key, w - 37 * u, h / 2, u);
            else if (enabled && Direct)
                Text(row, "〉", new Rect(w - 40 * u, 0, 40 * u, h), 1.2f * u / U, "gold");
        }

        private void DrawProtection(float top, float h)
        {
            float u = _u;
            float label = 67 * u;
            Text(_controls, T("援护", "援護"), new Rect(0, top, label, h), 1.21f * u / U);
            float w = _width - label;
            var group = Box(_controls, new Rect(label, top, w, h));
            float margin = SectionKeys(group, w, h / 2, .88f * u);
            float step = (w - 2 * margin) / _lineup.Candidates.Length;
            for (int i = 0; i < _lineup.Candidates.Length; i++)
            {
                int index = _lineup.Candidates[i];
                var member = _menu.Members[index];
                bool chosen = index == _lineup.Protected;
                var hit = HitBox(group, new Rect(margin + i * step, 0, step, h), member);
                Feedback.Select(hit, _control == i + 2, "active");
                var circle = Box(hit, new Rect(5 * u, h / 2 - 24 * u, 48 * u, 48 * u), "member");
                circle.EnableInClassList("current", chosen);
                Face(circle, member, new Rect(0, 0, 48 * u, 48 * u));
                Text(hit, member.Name, new Rect(64 * u, h / 2 - 27 * u, step - 73 * u, 34 * u),
                    1.05f * u / U, chosen ? "gold" : "muted");
                Track(hit, new Rect(64 * u, h / 2 + 13 * u, step - 105 * u, 4 * u), Accent, _lineup.Favor[index]);
                if (chosen)
                {
                    var shield = Symbol(hit, 8, new Rect(step - 36 * u, h / 2 - 14 * u, 28 * u, 28 * u), Gold);
                    Enter(shield, 0);
                }
            }

            string target = _lineup.Protected < 0 ? T("未选择援护对象", "未選擇援護對象") :
                T("援护对象  ·  ", "援護對象  ·  ") + _menu.Members[_lineup.Protected].Name;
            string position = _lineup.Guardian < 0 ? T("南宫煌未在队", "南宮煌未在隊") :
                _lineup.Positions[_lineup.Guardian] == CenterSlot ? T("南宫煌已在中位", "南宮煌已在中位") :
                T("南宫煌需移至中位", "南宮煌需移至中位");
            var bounds = new Rect(0, top + h, _width, _height - top - h);
            Text(_controls, target, bounds, u / U, _lineup.Protected < 0 ? "muted" : "gold");
            Text(_controls, position, bounds, u / U, "muted", TextAnchor.MiddleRight);
        }

        private void DrawMove(float top)
        {
            int other = _lineup.At(_target);
            string title = _target == Slot ? T("选择目标阵位", "選擇目標陣位") :
                other < 0 ? T("移动阵位", "移動陣位") : T("互换阵位", "互換陣位");
            float h = (_height - top) / 3.2f;
            Text(_controls, title, new Rect(0, top, _width, h), 1.35f * _u / U, "gold");
            Box(_controls, new Rect(197 * _u, top + h / 2, _width - 197 * _u, 1), "line");
            if (_target == Slot)
            {
                Text(_controls, T("选择空位移入，或选择队友互换位置。", "選擇空位移入，或選擇隊友互換位置。"),
                    new Rect(0, top + h, _width, h), 1.12f * _u / U, "muted");
                return;
            }
            for (int i = 0; i < (other < 0 ? 1 : 2); i++)
            {
                float cy = top + (i + 1.5f) * h;
                Text(_controls, _menu.Members[i == 0 ? Selected : other].Name,
                    new Rect(0, cy - h / 2, _width * .28f, h), 1.25f * _u / U);
                Badge(_controls, i == 0 ? Slot : _target, .29f * _width, cy);
                Text(_controls, "→", new Rect(.48f * _width, cy - h / 2, .1f * _width, h),
                    1.4f * _u / U, "gold", TextAnchor.MiddleCenter);
                Badge(_controls, i == 0 ? _target : Slot, .6f * _width, cy);
            }
        }

        private void DrawStrategy(bool animate)
        {
            float u = _u;
            float w = _width;
            float h = _height / 8.4f;
            int flags = Flags;
            bool auto = (flags & 32) != 0;
            Text(_controls, T("战斗策略", "戰鬥策略"), new Rect(0, 0, w, h), 1.4f * u / U, "gold");
            Box(_controls, new Rect(152 * u, h / 2, w - 276 * u, 1), "line");
            Text(_controls, _menu.Members[Selected].Name, new Rect(w - 122 * u, 0, 122 * u, h),
                1.23f * u / U, "muted", TextAnchor.MiddleRight);
            string[] labels = { T("个人自动", "個人自動"), T("优先救援", "優先救援"), T("普通攻击", "普通攻擊"),
                T("使用仙术", "使用仙術"), "使用特技", "使用物品" };
            for (int i = 0; i < labels.Length; i++)
            {
                bool active = (flags & (1 << StrategyBits[i])) != 0;
                var row = HitBox(_controls, new Rect(0, h * (i + 1), w, h), i);
                row.SetEnabled(i == 0 || auto);
                bool focus = i == _option;
                row.EnableInClassList("on", active);
                Feedback.Select(row, focus, "selected", animate);
                if (focus)
                    row.generateVisualContent += MenuArt.DrawFocus;
                Box(row, new Rect(0, 0, w, 1), "line");
                Text(row, labels[i], new Rect(12 * u, 0, w / 2, h), 1.29f * u / U, focus ? "gold" : null);
                Text(row, active ? T("开启", "開啟") : T("关闭", "關閉"),
                    new Rect(w - 179 * u, 0, 92 * u, h), 1.1f * u / U, "toggle-value", TextAnchor.MiddleRight);
                AddToggleTrack(row, w - 16 * u, h / 2, 54 * u);
                ValueTarget(row, new Rect(w - 150 * u, 0, 146 * u, h));
            }
            Box(_controls, new Rect(0, 7 * h, w, 1), "line");
            string hint = auto ? T("关闭普通攻击或个人自动时，仅保留优先救援设置。", "關閉普通攻擊或個人自動時，僅保留優先救援設定。") :
                T("开启个人自动后，可调整战斗策略。", "開啟個人自動後，可調整戰鬥策略。");
            Text(_controls, hint, new Rect(0, 7.2f * h, w, h), 1.05f * u / U, "muted");
        }
    }
}
