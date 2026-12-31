// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Trade
{
    using System;
    using System.Linq;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class TradeScreen
    {
        private long Quote => _order.Subtotal * _fold / 10;
        private int Patience => Math.Max(0, _order.Patience - _order.Refusals);
        private bool MayChargeFullPrice => Patience <= 1 && _order.CanPayFullPrice;
        private string Settlement => _order.Sale ? T("确认出售", "確認出售") : T("确认购买", "確認購買");

        private void DrawOrderList()
        {
            _stock.Clear();
            ClearThumbnails();
            float u = _u;
            float w = _leftWidth;
            float stride = (_portrait ? 74 : 83) * u;
            Text(_stock, "商品" + "  ·  " + _order.Lines.Count, new Rect(28 * u, 0, w * .5f, 72 * u), 1.16f, "gold");
            Text(_stock, _order.Sale ? T("数量", "數量") : T("小计", "小計"), new Rect(w * .6f, 0, w * .35f, 72 * u), 1, "muted", TextAnchor.MiddleRight);
            for (int i = Start; i < Math.Min(Start + PageSize, _order.Lines.Count); i++)
            {
                var item = _order.Lines[i];
                float y = 72 * u + (i - Start) * stride;
                Box(_stock, new Rect(0, y, w, 1), "line");
                ItemIcon(_stock, item.ItemId, new Rect(19 * u, y + stride * .1f, stride * .8f, stride * .8f));
                float x = 102 * u;
                if (_order.Sale)
                {
                    float size = stride * .82f;
                    float right = w - 14 * u;
                    float top = y + (stride - size) / 2;
                    Button(_stock, new Rect(right - 2 * size, top, size, size), "−", (i, -1));
                    Button(_stock, new Rect(right - size, top, size, size), "+", (i, 1), false, item.Quantity < item.Capacity);
                    float width = right - 2 * size - x - 10 * u;
                    Text(_stock, item.Name, new Rect(x, y, width, stride * .55f),
                        Mathf.Min(1.1f, width / ((item.Name.Length + 1) * _unit)), i == _index ? "gold" : null);
                    string line = $"{item.UnitPrice:N0} × {item.Quantity} = {(long)item.UnitPrice * item.Quantity:N0}";
                    Text(_stock, line, new Rect(x, y + stride * .5f, width, stride * .45f),
                        Mathf.Min(.9f, width / (line.Length * .62f * _unit)), "muted");
                    if (i == _index)
                        Diamond(_stock, 10 * u, y + stride / 2, 9 * u, Gold);
                    continue;
                }
                Text(_stock, item.Name, new Rect(x, y, w * .48f, stride * .56f), 1.1f);
                string note = item.Fitted > 0 ? T("  ·  试穿 ", "  ·  試穿 ") + item.Fitted : "";
                Text(_stock, $"{item.UnitPrice:N0} × {item.Quantity}" + note, new Rect(x, y + stride * .53f, w * .54f, stride * .42f), .88f, "muted");
                Text(_stock, $"{(long)item.UnitPrice * item.Quantity:N0}", new Rect(w * .65f, y, w * .3f, stride), 1.1f, "gold", TextAnchor.MiddleRight);
            }
            Pager(_order.Lines.Count);
        }

        private void DrawOrder()
        {
            _details.Clear();
            float w = _rightWidth;
            float u = _u;
            float x = 34 * u;
            float inner = w - 2 * x;
            StageArt(_details, "Glow", w / 2, 176 * u, 410 * u, Accent).style.opacity = .26f;
            string title = _order.FixedPrice ? _order.Sale ? T("预计收入", "預計收入") : T("应付", "應付") : T("原价", "原價");
            Text(_details, title, new Rect(x, 36 * u, inner, 62 * u), 1.2f, "muted", TextAnchor.MiddleCenter);
            Text(_details, $"{_order.Subtotal:N0} 文", new Rect(x, 94 * u, inner, 86 * u), 2.11f, "gold", TextAnchor.MiddleCenter);
            Box(_details, new Rect(x, 193 * u, inner, 1), "line");
            if (!_order.FixedPrice)
            {
                Button(_details, new Rect(x, 226 * u, 83 * u, 65 * u), "‹", Act.Less, false, _fold > Math.Max(_order.MinimumFold, _order.FirstDiscount));
                Button(_details, new Rect(w - x - 83 * u, 226 * u, 83 * u, 65 * u), "›", Act.More, false, _fold < _order.LastDiscount);
                Text(_details, $"{_fold} 折   ·   {Quote:N0} 文", new Rect(x + 85 * u, 222 * u, inner - 170 * u, 72 * u), 1.43f, "gold", TextAnchor.MiddleCenter);
                string warning = MayChargeFullPrice ? T("若报价被拒，可能按原价成交", "若報價被拒，可能按原價成交") :
                    $"店家耐心  {Patience}" + T("  ·  议价可能导致拒售", "  ·  議價可能導致拒售");
                Text(_details, warning, new Rect(x, 317 * u, inner, 56 * u), 1.07f, "gold", TextAnchor.MiddleCenter);
                Button(_details, new Rect(x, 530 * u, inner * .46f, 74 * u), T("原价购买", "原價購買"), Act.Settle, false, _order.CanPayFullPrice);
                Button(_details, new Rect(x + inner * .5f, 530 * u, inner * .5f, 74 * u), T("向店家报价", "向店家報價"), Act.Quote, true,
                    _order.CanSettle && Quote <= _order.Money);
            }
            else
            {
                long amount = _order.Money + (_order.Sale ? _order.Subtotal : -_order.Subtotal);
                Text(_details, T("交易后持有  ", "交易後持有  ") + $"{amount:N0} 文",
                    new Rect(x, 244 * u, inner, 80 * u), 1.25f, "muted", TextAnchor.MiddleCenter);
                // Keep sale confirmation clear of the button that opens the order.
                float settleY = _order.Sale ? 377 : 530;
                Button(_details, new Rect(x, settleY * u, inner, 74 * u), Settlement, Act.Settle, true, _order.CanSettle);
            }
            string feedback = !_order.FixedPrice && Quote > _order.Money ? T("当前报价超出余额", "當前報價超出餘額") : _order.Feedback;
            float feedbackY = _order.Sale ? 475 : 377;
            Paragraph(_details, feedback, new Rect(x, feedbackY * u, inner, 130 * u), 1.13f, TextAnchor.MiddleCenter);
        }

        private void ChangeFold(int step)
        {
            if (_order.FixedPrice)
                return;
            int next = Math.Clamp(_fold + step, Math.Max(_order.MinimumFold, _order.FirstDiscount), _order.LastDiscount);
            if (next == _fold)
                return;
            _fold = next;
            DrawOrder();
        }

        private void OrderAction(Act action)
        {
            switch (action)
            {
                case Act.Less:
                case Act.More:
                    ChangeFold(action == Act.More ? 1 : -1);
                    break;
                case Act.Clear:
                    Ask(T("清空清单？", "清空清單？"), T("将移除当前清单的所有商品。", "將移除當前清單的所有商品。"), _order.ClearCart);
                    break;
                case Act.Settle:
                    if (_order.FixedPrice ? _order.CanSettle : _order.CanPayFullPrice)
                    {
                        if (_order.Sale)
                            _order.Settle();
                        else
                            Ask(Settlement, $"支付 {_order.Subtotal:N0} 文", _order.Settle);
                    }
                    break;
                case Act.Quote:
                    if (!_order.CanSettle || Quote > _order.Money)
                        return;
                    string note = MayChargeFullPrice ? T("店家可能拒售，也可能按原价成交。最高支付 ", "店家可能拒售，也可能按原價成交。最高支付 ") + $"{_order.Subtotal:N0} 文" :
                        T("接受报价将立即成交，也可能遭到拒售。", "接受報價將立即成交，也可能遭到拒售。");
                    if (MayChargeFullPrice && _order.Lines.Any(item => item.Fitted > 0))
                        note += T("。若被强制按原价成交，试穿装备仅放入背包。", "。若被強制按原價成交，試穿裝備僅放入背包。");
                    Ask(T("报价 ", "報價 ") + $"{_fold} 折  ·  {Quote:N0} 文", note, () => _order.MakeOffer(_fold));
                    break;
            }
        }
    }
}
