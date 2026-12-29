// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class InventoryScreen
    {
        private void DrawDetail()
        {
            DismissNotice();
            _rightPane.Clear();
            _leftPane.EnableInClassList("dim", Targeting);

            if (Item == null)
            {
                ClearExhibit();
                return;
            }

            float w = _infoBounds.width;
            float h = _infoBounds.height;
            float u = Mathf.Min(U, w / 496);
            bool large = _detail.Action == ItemAction.Inspect;
            float top = Mathf.Min(h * .4f, 242 * U);
            float aw = large ? w : w * .4f;
            float ah = large ? h - 212 * u : top;
            var inspect = HitBox(_rightPane, new Rect(0, 0, aw, ah), ActionId.Inspect);
            inspect.AddToClassList("exhibit");
            Seal(inspect, aw, ah);
            float size = Mathf.Min(aw, ah) * .92f;
            ShowItem(inspect, new Rect((aw - size) / 2, (ah - size) / 2, size, size),
                Item.Id, Item.Name, _icons[_index - Start], large);
            Icon(inspect, "Inspect", aw - 27 * u, ah - 33 * u, 22 * u, Accent);

            float x = large ? 12 * u : aw + 16 * u;
            float y = large ? ah + 12 * u : 4 * u;
            float width = w - x;
            if (large)
                Box(_rightPane, new Rect(0, ah, w, 1), "line");
            Text(_rightPane, _bag.Categories[_category] + "  ·  持有 " + Item.Quantity,
                new Rect(x, y, width * .56f, 30 * u), .94f * u / U, "muted");
            if (_detail.Price > 0)
            {
                string price = _detail.Price.ToString("N0") + " 文";
                Icon(_rightPane, "Coins", w - (price.Length * 11 + 32) * u, y + 15 * u, 18 * u, Accent);
                Text(_rightPane, price, new Rect(x + width * .52f, y, width * .48f, 30 * u), .93f * u / U, "muted", TextAnchor.MiddleRight);
            }
            Text(_rightPane, Item.Name, new Rect(x, y + 34 * u, width, 58 * u),
                Mathf.Min(1.88f * u / U, width / (20 * U * Item.Name.Length)), "gold");
            string effect = _detail.Effect;
            float offset = 98 * u;
            if (!string.IsNullOrEmpty(effect))
            {
                float effectSize = Mathf.Clamp(width / effect.Length, 17 * u, 23.2f * u);
                float divider = effect.Length * effectSize + 12 * u;
                var text = Text(_rightPane, effect, new Rect(x, y + offset, width, 35 * u), effectSize / _unit);
                int vital = VitalNames.IndexOf(effect[0]);
                text.style.color = vital >= 0 ? Vitals[vital] : Accent;
                if (_detail.Action == ItemAction.Single && divider + 109 * u <= width)
                {
                    Box(_rightPane, new Rect(x + divider, y + offset + 9 * u, 1, 17 * u), "line");
                    Text(_rightPane, T("我方单人", "我方單人"), new Rect(x + divider + 14 * u, y + offset, 95 * u, 35 * u),
                        .93f * u / U, "muted");
                }
                offset += 42 * u;
            }
            float space = (large ? h : top) - y - offset;
            float font = Mathf.Min(19.2f * u, Mathf.Sqrt(width * space / (1.55f * Mathf.Max(1, _detail.Description.Length))));
            var description = Text(_rightPane, _detail.Description, new Rect(x, y + offset, width,
                space), Mathf.Max(15 * u, font) / _unit, "muted", TextAnchor.UpperLeft);
            description.style.whiteSpace = WhiteSpace.Normal;
            _targets = Box(_rightPane, new Rect(0, top, w, h - top));
            if (!large)
                DrawTargets();
        }

        private void DrawTargets()
        {
            _targets.Clear();
            _leftPane.EnableInClassList("dim", Targeting);
            float w = _infoBounds.width;
            float h = _targets.style.height.value.value;
            float u = Mathf.Min(U, w / 496);
            bool single = _detail.Action == ItemAction.Single;
            bool healing = single && _detail.Vitals.Length > 0;
            string title = !single ? "物品用途" : Targeting ? T("选择对象", "選擇對象") :
                healing ? T("恢复预览", "恢復預覽") : T("适用角色", "適用角色");
            float header = 54 * u;
            Text(_targets, title, new Rect(0, 0, 108 * u, header), 1.1f * u / U, Targeting ? "gold" : "muted");
            Box(_targets, new Rect(112 * u, header / 2, w - 212 * u, 1), "line");
            string caption = healing ? Targeting ? T("使用后", "使用後") : T("实际增量", "實際增量") :
                _detail.Scope ?? _bag.Categories[_category];
            Text(_targets, caption, new Rect(w - 100 * u, 0, 100 * u, header), .93f * u / U, "muted", TextAnchor.MiddleRight);
            if (!single)
            {
                if (_detail.Action == ItemAction.Party)
                {
                    float step = w / _menu.Members.Length;
                    for (int i = 0; i < _menu.Members.Length; i++)
                        Face(_targets, _menu.Members[i], new Rect(i * step, h * .25f, step, h * .35f), cropTop: false);
                }
                else
                    Landscape(_targets, new Rect(0, h * .17f, w, h * .52f));
                string state = _detail.Action == ItemAction.Party ? T("全队生效", "全隊生效") : _detail.ActionLabel;
                Text(_targets, state, new Rect(0, h * .67f, w, 55 * u), 1.34f * u / U, "gold", TextAnchor.MiddleCenter);
                return;
            }

            float rowHeight = Mathf.Min(96 * U, (h - header) / _menu.Members.Length);
            for (int i = 0; i < _menu.Members.Length; i++)
            {
                var member = _menu.Members[i];
                var target = _detail.Targets[i];
                bool active = _target == i;
                var row = HitBox(_targets, new Rect(0, header + rowHeight * i, w, rowHeight), member);
                row.AddToClassList("recipient");
                if (!target.Enabled)
                    row.SetEnabled(false);
                if (active)
                {
                    row.generateVisualContent += MenuArt.DrawFocus;
                    Box(row, new Rect(0, 0, w, 1)).style.backgroundColor = Gold;
                    Diamond(row, 6 * u, rowHeight / 2, 10 * u, Gold);
                }
                Face(row, member, new Rect(0, rowHeight * .1f, w * .2f, rowHeight * .8f), cropTop: false);
                Text(row, member.Name, new Rect(w * .22f, rowHeight * .12f, w * .19f, rowHeight * .42f),
                    1.17f * u / U, active ? "gold" : null);
                Text(row, member.Condition.Length > 0 ? member.Condition : $"Lv. {member.Level}",
                    new Rect(w * .22f, rowHeight * .54f, w * .18f, rowHeight * .34f), .9f * u / U, "muted");
                Box(row, new Rect(0, rowHeight - 1, w, 1), "line").style.backgroundColor =
                    active ? Gold : new Color(1, 1, 1, .24f);
                var bounds = new Rect(.42f * w, 0, .555f * w, rowHeight);
                if (_detail.Vitals.Length == 0)
                {
                    string state = target.Enabled ? _detail.Effect : "不可使用";
                    Text(row, state, bounds, u / U, "muted", TextAnchor.MiddleRight).style.color = target.Enabled ? Mint : Accent;
                    continue;
                }
                float line = rowHeight / _detail.Vitals.Length;
                for (int j = 0; j < _detail.Vitals.Length; j++)
                {
                    int v = _detail.Vitals[j];
                    DrawVital(row, new Rect(bounds.x, j * line, bounds.width, line), v, member.Current[v],
                        member.Maximum[v], target.After?[v] ?? member.Current[v], active);
                }
            }
        }

        private void DrawVital(VisualElement row, Rect r, int index, int current, int max, int after, bool active)
        {
            float u = Mathf.Min(U, r.width / 290, r.height / 41);
            float s = u / U;
            float y = r.center.y - 18 * u;
            float w = r.width;
            var color = Vitals[index];
            Text(row, VitalNames[index].ToString(), new Rect(r.x, y, 26 * u, 27 * u), s).style.color = color;
            Text(row, $"{current} / {max}", new Rect(r.x + 28 * u, y, w * .44f, 27 * u), s, "number");
            int gain = after - current;
            string label = gain > 0 ? (active ? $"→ {after}  " : "") + $"+{gain}" :
                current >= max ? T("已满", "已滿") : "—";
            Text(row, label, new Rect(r.center.x, y, w / 2, 27 * u), s, "number", TextAnchor.MiddleRight)
                .style.color = gain > 0 ? Mint : Accent;
            float unit = w / Mathf.Max(1, max);
            float end = Mathf.Clamp(current * unit, 0, w);
            var track = Box(row, new Rect(r.x, y + 30 * u, w, Mathf.Max(2, 4 * u)), "track");
            Box(track, new Rect(0, 0, end, 4 * u)).style.backgroundColor = color;
            if (gain > 0)
                Box(track, new Rect(end, 0, unit * gain, 4 * u), "gain");
            if (end > 0)
                Diamond(track, end, 2 * u, 5 * u, color);
        }
    }
}
