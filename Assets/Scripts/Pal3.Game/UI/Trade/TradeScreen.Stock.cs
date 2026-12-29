// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Trade
{
    using System;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class TradeScreen
    {
        private int? _highlightedItem;
        private Image _halo;
        private SliderInt _amount;
        private Action _refreshAmount;

        protected override void OnFrame()
        {
            base.OnFrame();
            if (Interactive && _halo != null && !BlockTabs)
                _halo.style.rotate = new Rotate(new Angle(Time.unscaledTime * 4f % 360));
        }

        private readonly (VisualElement Row, Image Icon)[] _stockRows = new (VisualElement, Image)[PageSize];

        private void HighlightStock(int index, bool selected) => Feedback.Select(_stockRows[index - Start].Row, selected);

        private void DrawStock()
        {
            float u = _u;
            float w = _leftWidth;
            float r = _rightWidth;
            float top = 15 * u;
            if (_browse.Categories is { Length: > 1 } categories)
            {
                float stride = w / categories.Length;
                for (int i = 0; i < categories.Length; i++)
                {
                    bool active = i == _browse.CategoryIndex;
                    var tab = TabButton(_stock, new Rect(i * stride, 0, stride, 61 * u), ~i, active);
                    Text(tab, categories[i], new Rect(0, 0, stride, 60 * u), 1.09f, active ? "gold" : "muted", TextAnchor.MiddleCenter);
                    if (active)
                    {
                        Box(tab, new Rect(8 * u, 59 * u, stride - 16 * u, 2 * u), "underline");
                        Diamond(tab, stride / 2, 60 * u, 9 * u, Gold);
                    }
                }
                top = 63 * u;
            }
            Text(_stock, T("货品", "貨品"), new Rect(32 * u, top, w * .5f, 44 * u), .95f, "muted");
            Text(_stock, T("单价", "單價"), new Rect(w * .6f, top, w * .19f, 44 * u), .95f, "muted", TextAnchor.MiddleRight);
            Text(_stock, "持有", new Rect(w * .8f, top, w * .16f, 44 * u), .95f, "muted", TextAnchor.MiddleRight);
            top += 44 * u;
            float height = ((_portrait ? 517 : 573) * u - top) / PageSize;
            if (Current == null)
            {
                _highlightedItem = null;
                ClearExhibit();
                Text(_stock, Buying ? T("暂无商品", "暫無商品") : T("此类暂无可售物品", "此類暫無可售物品"),
                    new Rect(0, top, w, height * PageSize), 1.25f, "muted", TextAnchor.MiddleCenter);
                Emblem(_details, new Rect(0, 71 * u, r, 474 * u), Load<Texture2D>("UI/Party/Inventory"));
                return;
            }
            for (int i = Start; i < Math.Min(_browse.Offers.Count, Start + PageSize); i++)
            {
                var item = _browse.Offers[i];
                var row = HitBox(_stock, new Rect(0, top + (i - Start) * height, w, height), i);
                Box(row, new Rect(0, 0, w, 1), "line");
                StockHighlight(row, w, height, u, i == _index, animate: _highlightedItem != item.ItemId);
                var image = ItemIcon(row, item.ItemId, new Rect(19 * u, height * .1f, height * .8f, height * .8f), "item-icon");
                _stockRows[i - Start] = (row, image);
                float x = 102 * u;
                float nameWidth = w * .57f - x - 12 * u;
                Text(row, item.Name, new Rect(x, 0, nameWidth, height), Mathf.Min(1.2f, nameWidth / ((item.Name.Length + 1) * _unit)));
                Text(row, $"{item.UnitPrice:N0}", new Rect(w * .57f, 0, w * .22f, height), 1.03f, null, TextAnchor.MiddleRight);
                Text(row, item.Owned.ToString(), new Rect(w * .8f, 0, w * .16f, height), 1, "muted", TextAnchor.MiddleRight);
                if (item.CartQuantity > 0)
                {
                    var count = Box(row, new Rect(44 * u, height - 27 * u, 46 * u, 25 * u));
                    count.style.backgroundColor = (Color)new Color32(24, 27, 39, 231);
                    Text(count, "×" + item.CartQuantity, new Rect(0, 0, 46 * u, 25 * u), .8f, "gold", TextAnchor.MiddleCenter);
                }
            }
            Pager(_browse.Offers.Count);
            DrawStockDetail();
        }

        private void DrawStockDetail()
        {
            var icon = _stockRows[_index - Start].Icon;
            float u = _u;
            float r = _rightWidth;
            float size = 252 * u;
            var stage = HitBox(_details, new Rect(10 * u, 15 * u, size, size), Act.Inspect);
            stage.AddToClassList("exhibit");
            StageArt(stage, "Glow", size / 2, size / 2, size * 1.12f, Accent);
            _halo = StageArt(stage, "Halo", size / 2, size / 2, size * .99f, Gold);
            ShowItem(stage, new Rect(size * .13f, size * .13f, size * .74f, size * .74f), Current.ItemId,
                Current.Name, icon, true, _detail.Effect);
            if (_highlightedItem != Current.ItemId)
            {
                _highlightedItem = Current.ItemId;
                Enter(stage, 0);
            }
            float textX = 279 * u;
            float space = r - textX - 24 * u;
            Text(_details, "持有  " + Current.Owned + "   ·   " + T("单价 ", "單價 ") + $"{Current.UnitPrice:N0} 文",
                new Rect(textX, 14 * u, space, 37 * u), .94f, "muted");
            Text(_details, Current.Name, new Rect(textX, 47 * u, space, 56 * u), 1.56f, "gold");
            bool effect = !string.IsNullOrWhiteSpace(_detail.Effect);
            if (effect)
                Paragraph(_details, _detail.Effect, new Rect(textX, 101 * u, space, 53 * u), 1.12f);
            Paragraph(_details, _detail.Description, new Rect(textX, (effect ? 155 : 105) * u, space, (effect ? 116 : 166) * u), 1.04f);
            _team = Box(_details, new Rect(23 * u, 279 * u, r - 46 * u, 160 * u));
            DrawTeam();
            _price = Box(_details, new Rect(23 * u, 447 * u, r - 46 * u, 189 * u));
            if (Current.MaxQuantity > 1)
            {
                _amount = Add(_details, new SliderInt(1, Current.MaxQuantity) { focusable = false },
                    new Rect(86 * u, 455 * u, 154 * u, 74 * u));
                _amount.pickingMode = PickingMode.Position;
                _amount.style.opacity = 0;
                _amount.RegisterValueChangedCallback(e =>
                {
                    if (Ready && !BlockTabs)
                        SetQuantity(e.newValue);
                    else
                        _amount.SetValueWithoutNotify(_quantity);
                });
            }
            DrawPrice();
        }

        private void DrawPrice()
        {
            float u = _u;
            float w = _rightWidth - 46 * u;
            int max = Current.MaxQuantity;
            Box(_price, new Rect(0, 0, w, 1), "line");
            var less = Button(_price, new Rect(0, 16 * u, 62 * u, 58 * u), "−", Act.Less);
            var count = Text(_price, "", new Rect(62 * u, (_amount == null ? 16 : 4) * u, 156 * u, 54 * u), 1.3f, "gold", TextAnchor.MiddleCenter);
            var fill = _amount == null ? null : SliderFill(_price, new Rect(78 * u, 62 * u, 124 * u, 6 * u), 7.2f * u);
            var more = Button(_price, new Rect(218 * u, 16 * u, 62 * u, 58 * u), "+", Act.More);
            var maximum = Button(_price, new Rect(293 * u, 16 * u, 86 * u, 58 * u), "最大", Act.Maximum);
            var price = Text(_price, "", new Rect(384 * u, 7 * u, w - 384 * u, 44 * u), 1.14f, "gold", TextAnchor.MiddleRight);
            var note = Text(_price, "", new Rect(384 * u, 51 * u, w - 384 * u, 39 * u), .9f, "muted", TextAnchor.MiddleRight);
            float x = 0;
#if PAL3
            if (_browse.UpdateBasket != null && (InList || Primary == Act.Single))
            {
                Button(_price, new Rect(0, 103 * u, w * .43f, 68 * u), InList ? T("移出清单", "移出清單") : T("加入清单", "加入清單"),
                    EditLine, false, InList || max > 0);
                x = w * .46f;
            }
#endif
            var submit = Button(_price, new Rect(x, 103 * u, w - x, 68 * u), "", Primary, true, max > 0);
            _refreshAmount = () =>
            {
                long total = (long)Current.UnitPrice * _quantity;
                long balance = _browse.Money + (Buying ? -total : total);
                count.text = _quantity.ToString();
                price.text = $"{total:N0} 文";
                note.text = max <= 0 ? Current.LimitedByMoney ? Buying ? T("钱款不足", "錢款不足") : T("钱款已满", "錢款已滿")
                    : T("持有已满", "持有已滿") : Bargain ? T("可议价", "可議價") : T("余款 ", "餘款 ") + $"{balance:N0}";
#if PAL3
                if (max > 0 && !Bargain && _browse.BasketCount > Current.CartQuantity)
                    note.text = T("单项小计", "單項小計");
#endif
                SetButtonEnabled(less.parent, _quantity > 1);
                SetButtonEnabled(more.parent, _quantity < max);
                SetButtonEnabled(maximum.parent, _quantity < max);
                if (fill != null)
                {
                    _amount.SetValueWithoutNotify(_quantity);
                    fill.style.width = Length.Percent(100 * Mathf.InverseLerp(1, max, _quantity));
                }
                var action = Primary;
                submit.parent.userData = action;
                submit.text = action switch
                {
                    Act.Add => InList ? T("更新数量", "更新數量") : T("加入清单", "加入清單"),
                    Act.Checkout => Bargain ? T("结算与议价", "結算與議價") : T("结算清单", "結算清單"),
                    _ => Verb + "  × " + _quantity
                };
            };
            _refreshAmount();
        }

        private bool CanFit
        {
            get
            {
#if PAL3
                return _browse.Fitting != null;
#elif PAL3A
                return false;
#endif
            }
        }

        private void DrawTeam()
        {
            _team.Clear();
            float u = _u;
            float w = _rightWidth - 46 * u;
            if (_menu.Members.Length == 0)
                return;
            Box(_team, new Rect(0, 0, w, 1), "line");
            float stride = w / _menu.Members.Length;
            bool equip = _detail.Equipment;
            var strip = equip ? HitBox(_team, new Rect(0, 0, w, 160 * u), Act.Fit) : _team;
            for (int i = 0; i < _menu.Members.Length; i++)
            {
                var actor = _menu.Members[i];
                float x = (i + .5f) * stride;
                Face(strip, actor, new Rect(x - 32 * u, 14 * u, 64 * u, 64 * u), cropTop: false);
                if (equip)
                {
                    var row = _detail.Comparisons[PreferredSlot(i)];
                    string delta = row.Changes == null ? T("不可装备", "不可裝備") : row.Fitted ? T("已试穿", "已試穿") : Delta(row, true);
                    Text(strip, delta, new Rect(x - stride / 2, 79 * u, stride, 38 * u), .92f, row.Changes == null ? "muted" : "gold", TextAnchor.MiddleCenter);
                }
                else
                {
                    for (int v = 0; v <= 2; v += 2)
                    {
                        float y = (80 + 21 * v) * u;
                        Text(strip, $"{VitalNames[v]} {actor.Current[v]}", new Rect(x - stride / 2, y, stride, 29 * u),
                            .87f, null, TextAnchor.MiddleCenter);
                        Track(strip, new Rect(x - 43 * u, y + 31 * u, 86 * u, 4 * u), Vitals[v],
                            actor.Current[v] / (float)Math.Max(1, actor.Maximum[v]));
                    }
                }
            }
            if (equip)
                Text(strip, CanFit ? T("对比与试穿  ›", "對比與試穿  ›") : T("查看属性对比  ›", "查看屬性對比  ›"),
                    new Rect(0, 115 * u, w, 44 * u), 1.02f, "gold", TextAnchor.MiddleCenter);
        }

        // Prefer the current trial for undo, then a free slot before offering to replace a different item.
        private int PreferredSlot(int member = -1)
        {
            int best = -1;
            var rows = _detail.Comparisons;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (member >= 0 ? row.Member != member : row.Changes == null)
                    continue;
                if (row.Fitted)
                    return i;
                if (best < 0 || rows[best].Replacing && !row.Replacing)
                    best = i;
            }
            return Math.Max(0, best);
        }

        private string Delta(TradeComparison row, bool brief)
        {
            string names = VitalNames + T("武防速运水火风雷土", "武防速運水火風雷土");
            string value = "";
            for (int i = 0; i < names.Length; i++)
            {
                int j = (i + 3) % names.Length;
                if (row.Changes[j] == 0)
                    continue;
                value += $"{names[j]}{row.Changes[j]:+0;-0}  ";
                if (brief)
                    break;
            }
            return value.Length == 0 ? T("无变化", "無變化") : value;
        }

        private void DrawFitting(string feedback = null)
        {
            var rows = _detail.Comparisons;
            float u = U;
            float w = 678 * u;
            float h = (239 + rows.Length * 53) * u;
            var panel = OpenPopup(w, h, Current.Name);
            string hint = CanFit ? InList ? T("选择队员试穿或取下", "選擇隊員試穿或取下") :
                T("加入清单后可以试穿", "加入清單後可以試穿") : T("装备属性变化", "裝備屬性變化");
            Text(panel, feedback ?? hint, new Rect(0, 80 * u, w, 44 * u), 1, feedback == null ? "muted" : "gold", TextAnchor.MiddleCenter);
            for (int i = 0; i < rows.Length; i++)
            {
                var line = rows[i];
                var bounds = new Rect(18 * u, (126 + i * 53) * u, w - 36 * u, 51 * u);
                var row = line.Toggle == null ? Box(panel, bounds) : HitBox(panel, bounds, i);
                if (i == _compare)
                    row.style.backgroundColor = (Color)new Color32(255, 225, 162, 41);
                Text(row, line.Label, new Rect(12 * u, 0, 162 * u, 51 * u), 1, line.Fitted ? "gold" : null);
                string delta = line.Changes == null ? T("不可装备", "不可裝備") : Delta(line, false);
                Text(row, delta, new Rect(176 * u, 0, 375 * u, 51 * u), Mathf.Min(1, 32f / delta.Length), "muted");
                if (line.Toggle != null)
                    Text(row, line.Fitted ? "取下" : line.Replacing ? T("换穿", "換穿") : T("试穿", "試穿"), new Rect(551 * u, 0, 80 * u, 51 * u), 1, "gold");
            }
            DialogButton(panel, w / 2, h, "返回", MenuCommand.Back, !CanFit);
        }
    }
}
