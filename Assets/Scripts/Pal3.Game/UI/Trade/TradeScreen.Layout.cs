// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Trade
{
    using System;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class TradeScreen
    {
        private VisualElement _body;
        private VisualElement _choicesPanel;
        private VisualElement _stock;
        private VisualElement _details;
        private VisualElement _team;
        private VisualElement _price;
        private float _u;
        private float _leftWidth;
        private float _rightWidth;

        protected override void Navigation()
        {
            string title = _browse?.Page == MenuSection.Pawnshop ? _shop : _shop + "   ·   " + _heading;
            if (_browse is { Purchase: false, BasketCount: > 0 })
                title += T("   ·   预计收入 ", "   ·   預計收入 ") + $"{_browse.SaleTotal:N0} 文";
            ShopHeading(title, true);
        }

        protected override void DrawActions()
        {
            if (BlockTabs)
                return;
            BackHint(false);
            if (_mode is Mode.Welcome or Mode.Receipt)
            {
                if (!Direct)
                    Hint(_prompts.Confirm, T("选择", "選擇"), null);
                return;
            }
            if (!UsingJoystick)
                FocusAlternate(null);
            if (_order != null)
            {
                if (_prompts.JoystickHints && !_order.FixedPrice && _order.CanPayFullPrice)
                {
                    Hint("←", T("最低折扣时选原价", "最低折扣時選原價"), Act.Settle);
                    return;
                }
                if (_order.Sale && !Direct)
                    Hint("← →", T("调整数量", "調整數量"), null);
                Hint(_prompts.Shortcut, T("清空清单", "清空清單"), Act.Clear);
                if (!_order.FixedPrice && !Direct)
                    Hint(_prompts.Compare, T("原价", "原價"), Act.Settle);
                return;
            }
            if (_browse.CycleSaleSort != null)
                Hint(Pad ? _prompts.LeftStickButton : "Tab", "排序 · " + _browse.SaleSortLabel, Act.Sort);
            if (_browse.UpdateBasket != null)
            {
                long count = ReviewEquipment ? _browse.CartItemCount : _browse.BasketCount;
                string label = FinishSale ? "完成出售" : (ReviewEquipment ? T("待议价", "待議價") : T("清单", "清單")) + $"  {count}";
                if (!Buying && count > 0)
                    label += " 件";
                string key = _prompts.JoystickHints && FinishSale ? HasAlternateEdit ? "← ←" : "←" : _prompts.Shortcut;
                Hint(key, _alternate == Act.Checkout ? "◆ " + label : label, Act.Checkout, count > 0 || _alternate == Act.Checkout);
                if (_prompts.JoystickHints && HasAlternateEdit)
                    Hint("←", InList ? T("数量为一时选移出", "數量為一時選移出") : T("数量为一时选加入", "數量為一時選加入"), EditLine);
                else if (!Direct && !_prompts.JoystickHints && CanEditLine)
                    Hint(_prompts.Compare, InList ? "移出" : "加入", EditLine);
            }
            if (!Direct && Current != null)
            {
                Hint(Pad ? _prompts.RightStickButton : "I", T("鉴赏", "鑑賞"), Act.Inspect);
                if (_detail.Equipment)
                    Hint(Pad ? _prompts.View : "F", CanFit ? T("试穿", "試穿") : T("对比", "對比"), Act.Fit);
            }
            if (_browse.Categories is { Length: > 1 } && !Direct)
                Hint(_prompts.JoystickHints ? "↑ ↓" : Pad ? _prompts.Triggers : "A D",
                    _prompts.JoystickHints && Current != null ? T("首尾换类", "首尾換類") : T("分类", "分類"), null);
        }

        protected override void BuildContent(bool entering)
        {
            _alternate = null;
            Array.Clear(_stockRows, 0, _stockRows.Length);
            _halo = null;
            _stock = _details = _team = _price = _choicesPanel = null;
            _amount = null;
            _refreshAmount = null;
            _body?.RemoveFromHierarchy();
            _body = Box(_page, _bounds);
            ClearThumbnails();
            float w = _bounds.width;
            _u = Mathf.Min(U, w / (_portrait ? 668 : 1280), (_bounds.height - 184 * U) / (_portrait ? 1260 : 646));
            float u = _u;
            if (_mode is Mode.Welcome or Mode.Receipt)
            {
                float x = w / 2;
                float y = _bounds.height / 2;
                StageArt(_body, "Glow", x, y - 120 * u, 620 * u, Accent).style.opacity = .46f;
                _halo = StageArt(_body, "Halo", x, y - 120 * u, 530 * u, Gold);
                _halo.style.opacity = .22f;
                float h = (256 + 83 * _choices.Count) * u;
                var card = Box(_body, new Rect(x - 330 * u, y - h / 2, 660 * u, h), "stats");
                Corners(card, 660 * u, h, 30 * u);
                Text(card, _shop, new Rect(0, 30 * u, 660 * u, 60 * u), 1.8f, "gold", TextAnchor.MiddleCenter);
                Paragraph(card, _message, new Rect(40 * u, 90 * u, 580 * u, 120 * u), 1.12f, TextAnchor.MiddleCenter);
                _choicesPanel = Box(card, new Rect(78 * u, 220 * u, 504 * u, h - 220 * u));
                DrawChoices();
            }
            else
            {
                _leftWidth = _portrait ? w : w * .455f;
                _rightWidth = _portrait ? w : w * .504f;
                float top = _bounds.height / 2 - (_portrait ? 630 : 323) * u;
                _stock = Box(_body, new Rect(0, top, _leftWidth, (_portrait ? 590 : 646) * u), "stats");
                var frame = Box(_body, new Rect(w - _rightWidth, _portrait ? top + 614 * u : top, _rightWidth, 646 * u), "stats");
                Corners(frame, _rightWidth, 646 * u, 30 * u);
                _details = Box(frame, new Rect(0, 0, _rightWidth, 646 * u));
                if (_order != null)
                {
                    DrawOrderList();
                    DrawOrder();
                }
                else
                    DrawStock();
            }
            if (entering)
                Enter(_body, 0);
            if (_commit != null)
                DrawQuestion();
            else if (_fitting)
                DrawFitting();
        }

        private void DrawChoices()
        {
            _choicesPanel.Clear();
            for (int i = 0; i < _choices.Count; i++)
                Button(_choicesPanel, new Rect(0, i * 83 * _u, 504 * _u, 68 * _u), _choices[i].Label, i, i == _index);
        }

        private void Pager(int count) =>
            ShopPager(_stock, new Vector2(_leftWidth / 2, (_portrait ? 554 : 610) * _u), _u, Start, count, PageSize, Act.Previous, Act.Next);

        private void DrawQuestion()
        {
            float w = 646 * U;
            float h = 332 * U;
            var panel = OpenPopup(w, h, _question);
            Paragraph(panel, _summary, new Rect(22 * U, 90 * U, w - 44 * U, 124 * U), 1.2f, TextAnchor.MiddleCenter);
            DialogPair(panel, w, h, T("确认", "確認"), Act.Yes, _yes, Act.No);
        }
    }
}
