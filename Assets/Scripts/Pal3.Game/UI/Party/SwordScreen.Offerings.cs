// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SwordScreen
    {
        private void DrawOfferings(bool animate = true)
        {
            DrawFilters();
            DrawList(animate);
            DrawPreview();
            BeginFooter();
        }

        private void DrawFilters()
        {
            _filters.Clear();
            float w = _filters.style.width.value.value;
            float u = _u;
            float margin = SectionKeys(_filters, w, 33 * u, u);
            float width = (w - 2 * margin) / 7;
            string[] names = { "全部", "武器", "衣服", "帽子", "鞋子", T("饰品", "飾品"), T("已选", "已選") };
            for (int i = 0; i < names.Length; i++)
            {
                var tab = TabButton(_filters, new Rect(margin + i * width, 0, width, 67 * u), i, _group == i);
                Text(tab, names[i], new Rect(0, 0, width, 67 * u), 1.12f * u / U, i == _group ? "gold" : null, TextAnchor.MiddleCenter);
                if (i == _group)
                {
                    Box(tab, new Rect(.1f * width, 64 * u, .8f * width, 3 * u), "underline");
                    Diamond(tab, width / 2, 65 * u, 11 * u, Gold);
                }
            }
        }

        private readonly List<Label> _offeringNames = new(PageSize);

        private void HighlightOffering(int index, bool active, bool animate = true)
        {
            var name = _offeringNames[index % PageSize];
            name.EnableInClassList("gold", active);
            var row = name.parent;
            Feedback.Select(row, active, "active", animate);
            if (active)
                row.generateVisualContent += MenuArt.DrawFocus;
            else
                row.generateVisualContent -= MenuArt.DrawFocus;
            row.MarkDirtyRepaint();
        }

        private void DrawList(bool animate = true)
        {
            _offeringNames.Clear();
            _list.Clear();
            float w = _list.style.width.value.value;
            float u = _u;
            Cell(_list, T("装备", "裝備"), 0, .325f);
            Cell(_list, "古值", .325f, .15f);
            Cell(_list, T("售价", "售價"), .475f, .18f);
            Cell(_list, T("选入 / 持有", "選入 / 持有"), .655f, .345f);
            if (_rows.Length == 0)
                Text(_list, Chosen ? T("尚未选择祭品", "尚未選擇祭品") : T("暂无可用祭品", "暫無可用祭品"),
                    new Rect(0, 166 * u, w, 150 * u), 1.35f * u / U, "muted", TextAnchor.MiddleCenter);
            int total = Total;
            for (int i = Start; i < Math.Min(_rows.Length, Start + PageSize); i++)
            {
                var item = _rows[i];
                int count = _selected.GetValueOrDefault(item.ItemId);
                bool active = i == _index;
                var row = Box(_list, new Rect(0, (72 + (i - Start) * 72) * u, w, 72 * u));
                Box(row, new Rect(0, 0, w, 1), "line");
                bool add = count < item.Owned && total + item.AncientValue <= 300;
                HitBox(row, new Rect(0, 0, w * .655f, 72 * u), (i, 1));
                _offeringNames.Add(Cell(row, item.Name, 0, .325f, null));
                if (active)
                    HighlightOffering(i, true, animate);
                Cell(row, item.AncientValue.ToString(), .325f, .15f);
                Cell(row, (item.Price / 2).ToString(), .475f, .18f);
                Cell(row, $"{count} / {item.Owned}", .74f, .175f, count > 0 ? "gold" : "muted");
                Step(i, row, .655f, -1, count > 0);
                Step(i, row, .915f, 1, add);
            }

            int pages = (_rows.Length + PageSize - 1) / PageSize;
            if (pages < 2)
                return;
            float mid = w / 2;
            Text(_list, $"{Start / PageSize + 1} / {pages}", new Rect(mid - 84 * u, 510 * u, 168 * u, 62 * u),
                1.07f * u / U, "muted", TextAnchor.MiddleCenter);
            for (int i = 0; i < 2; i++)
            {
                var hit = HitBox(_list, new Rect(mid + (i == 0 ? -176 : 80) * u, 510 * u, 96 * u, 62 * u),
                    i == 0 ? ActionId.Earlier : ActionId.Later);
                hit.SetEnabled(i == 0 ? Start > 0 : Start + PageSize < _rows.Length);
                Text(hit, i == 0 ? "〈" : "〉", new Rect(0, 0, 96 * u, 62 * u), 1.38f * u / U, "gold", TextAnchor.MiddleCenter);
            }

            Label Cell(VisualElement parent, string text, float x, float width, string style = "muted")
            {
                var rect = new Rect(x * w + 6 * u, 0, width * w - 12 * u, 72 * u);
                float size = Mathf.Min((parent == _list ? 1 : 1.17f) * u, rect.width / (20 * Math.Max(1, text.Length)));
                return Text(parent, text, rect, size / U, style, x == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter);
            }

            void Step(int index, VisualElement parent, float x, int delta, bool enabled)
            {
                float width = w * .085f;
                var button = HitBox(parent, new Rect(w * x, 0, width, 72 * u), (index, delta));
                Text(button, delta > 0 ? "＋" : "－", new Rect(0, 0, width, 72 * u), 1.46f * u / U, "gold", TextAnchor.MiddleCenter);
                button.SetEnabled(enabled);
                if (!enabled)
                    button.style.opacity = .38f;
            }
        }

        private void DrawPreview()
        {
            _rightPanel.Clear();
            float w = _rightPanel.style.width.value.value;
            float u = _u;
            Text(_rightPanel, FaceName, new Rect(0, 0, w, 68 * u), 1.66f * u / U, "gold");
            int cost = Total;
            Stat(_rightPanel, 80, "祭品古值", $"{cost} / 300");
            Box(_rightPanel, new Rect(0, 150 * u, w, 4 * u), "track");
            Box(_rightPanel, new Rect(0, 150 * u, w * cost / 300, 4 * u), "underline");
            var current = (_sword.AttackBonus, _sword.ChargeCoefficient, _sword.SkillName);
            var (attack, charge, skill) = cost == 0 ? current : _sword.Preview(_face, _selected);
            Compare(162, "武力加成", "+" + current.AttackBonus, "+" + attack, attack.CompareTo(current.AttackBonus));
            Compare(234, "同步率", current.ChargeCoefficient.ToString(), charge.ToString(), charge.CompareTo(current.ChargeCoefficient));
            Compare(306, T("魔剑技", "魔劍技"), current.SkillName, skill, 0);
            Stat(_rightPanel, 378, T("消耗龙精石", "消耗龍精石"), "1 / " + _sword.LongjingshiCount);
            string hint = cost == 0 ? T("左右增减祭品，预览净化效果", "左右增減祭品，預覽淨化效果") :
                _sword.LongjingshiCount == 0 ? T("缺少龙精石", "缺少龍精石") :
                T("确认消耗", "確認消耗") + $"  ·  {_selected.Values.Sum()} 件";
            var next = HitBox(_rightPanel, new Rect(0, 482 * u, w, 68 * u), ActionId.Review);
            next.AddToClassList("decision");
            next.EnableInClassList("chosen", cost > 0 && _sword.LongjingshiCount > 0);
            Text(next, hint, new Rect(0, 0, w, 68 * u), 1.19f * u / U, null, TextAnchor.MiddleCenter);

            void Compare(int y, string name, string before, string after, int delta)
            {
                if (cost == 0)
                {
                    Stat(_rightPanel, y, name, before);
                    return;
                }
                var label = Stat(_rightPanel, y, name, after);
                label.style.color = delta < 0 ? Vitals[0] : delta > 0 ? Mint : before == after ? Accent : Gold;
                float size = Mathf.Min(1.25f * u, .27f * w / (20 * Math.Max(before.Length, after.Length))) / U;
                label.style.fontSize = Mathf.Round(size * _unit);
                Text(_rightPanel, before, new Rect(.29f * w, y * u, .28f * w, 72 * u), size, "muted", TextAnchor.MiddleRight);
                Text(_rightPanel, "→", new Rect(.58f * w, y * u, .13f * w, 72 * u), 1.1f * u / U, "gold", TextAnchor.MiddleCenter);
            }
        }

        private void DrawConfirmation()
        {
            bool entering = _modal == null || _modal.parent == null;
            _modal?.RemoveFromHierarchy();
            _modal = Box(_body, new Rect(-_bounds.x, -_bounds.y, Screen.width, Screen.height));
            _modal.style.backgroundColor = new Color(0, 0, 0, .74f);
            float u = U;
            float w = 640 * u, h = 366 * u;
            var panel = Box(_modal, new Rect(_safe.center.x - w / 2, _safe.center.y - h / 2, w, h), "popup");
            Corners(panel, w, h, 74 * u);
            Text(panel, T("净化", "淨化") + "  " + FaceName, new Rect(0, 31 * u, w, 66 * u), 1.7f, "gold", TextAnchor.MiddleCenter);
            string items = string.Join("、", _items.Where(item => _selected.ContainsKey(item.ItemId))
                .Take(2).Select(item => item.Name + " × " + _selected[item.ItemId]));
            if (_selected.Count > 2)
                items += " 等" + _selected.Count + T("种", "種");
            Text(panel, items, new Rect(24 * u, 98 * u, w - 48 * u, 82 * u), 1.14f, null, TextAnchor.MiddleCenter)
                .style.whiteSpace = WhiteSpace.Normal;
            string warning = T("永久消耗龙精石 × 1 和祭品", "永久消耗龍精石 × 1 和祭品") + $" × {_selected.Values.Sum()}";
            Text(panel, warning, new Rect(0, 180 * u, w, 60 * u), 1.12f, "muted", TextAnchor.MiddleCenter);
            DialogPair(panel, w, h, T("确认净化", "確認淨化"), ActionId.Accept, _accept, ActionId.Cancel);
            if (entering)
                Enter(panel, 0);
        }
    }
}
#endif
