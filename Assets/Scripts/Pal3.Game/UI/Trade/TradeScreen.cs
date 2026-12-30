// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Trade
{
    using System;
    using System.Collections.Generic;
    using Input;
    using Party;
    using Settings;
    using UnityEngine;

    internal sealed partial class TradeScreen : ItemPage
    {
        private enum Mode
        {
            Welcome, Stock, Checkout, Receipt
        }

        private enum Act
        {
            Less, More, Maximum, Inspect, Single, Add, Remove, Checkout, Sort, Fit,
            Previous, Next, Clear, Quote, Settle, Yes, No
        }

        private const int PageSize = 6;
        private Mode _mode;
        private string _shop;
        private string _heading;
        private string _message;
        private Action _back;
        private readonly List<(string Label, Action Invoke)> _choices = new();
        private TradeBrowseModel _browse;
        private Func<TradeBrowseModel, TradeOffer, TradeDetail> _describe;
        private TradeDetail _detail;
        private int _index;
        private int _quantity;
        private int _compare;
        private bool _fitting;
        private Action _commit;
        private string _question;
        private string _summary;
        private bool _yes;
        private TradeOrderModel _order;
        private int _fold;

        private TradeOffer Current => _browse != null && _index >= 0 ? _browse.Offers[_index] : null;
        private int Start => Math.Max(0, _index / PageSize * PageSize);
        private bool Buying => _browse.Purchase;
        private bool Bargain => Current?.UsesCart ?? (Buying && _browse.AllowsBargaining);
        private bool ReviewEquipment => _browse.CartItemCount > 0 && (Bargain || _browse.BasketCount == 0);
        private bool FinishSale => _browse.ConfirmSale != null && _browse.BasketCount == 0;
        private bool InList => Current?.CartQuantity > 0;
        private string Verb => Buying ? T("购买", "購買") : "出售";

        protected override MenuSection Page => _browse?.Page ?? MenuSection.Trade;
        protected override bool TabNavigation => false;
        protected override bool CanBrowseList => !BlockTabs && _mode is Mode.Stock or Mode.Checkout;

        internal static TradeScreen Create(Transform owner, InputManager input, InputPromptStyle prompts, Func<bool> canUse,
            PartyMenu menu, Func<TradeBrowseModel, TradeOffer, TradeDetail> describe, Action<TradeScreen> show) =>
            Open<TradeScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen._describe = describe;
                screen.EnableListInput(screen.OnWheel);
                show(screen);
            });

        internal void Home(string shop, string greeting, int money, bool refused, Action buy, Action sell, Action talk, Action leave)
        {
            _choices.Clear();
            _choices.Add((T("购买", "購買"), buy));
            _choices.Add(("出售", sell));
            if (talk != null)
                _choices.Add((T("交谈", "交談"), talk));
            _choices.Add((T("离开", "離開"), leave));
            _message = string.IsNullOrWhiteSpace(greeting) ? T("客官，请随便看看！", "客官，請隨便看看！") : greeting;
            if (!string.IsNullOrEmpty(shop) && _message.StartsWith(shop, StringComparison.Ordinal))
                _message = _message[shop.Length..].TrimStart('：', ':', ' ', '\n', '\r');
            if (refused)
                _message += T("\n店家暂时不愿出售。", "\n店家暫時不願出售。");
            _index = refused ? 1 : 0;
            Present(Mode.Welcome, shop, "店家", money, leave);
        }

        internal void Browse(TradeBrowseModel model)
        {
            bool same = _browse != null && _browse.CategoryIndex == model.CategoryIndex && Buying == model.Purchase;
            int previous = _index;
            int previousStart = Start;
            bool reuse = same && _stock != null && _browse.Offers == model.Offers;
            _browse = model;
            _index = -1;
            for (int i = 0; i < model.Offers.Count; i++)
            {
                if (model.Offers[i].ItemId == model.SelectedItemId)
                {
                    _index = i;
                    break;
                }
            }
            _quantity = model.Quantity;
            _detail = Current == null ? null : _describe(model, Current);
            if (reuse && previous >= 0 && _index >= 0 && Start == previousStart)
            {
                DismissNotice();
                _alternate = null;
                if (previous != _index)
                {
                    HighlightStock(previous, false);
                    HighlightStock(_index, true);
                }
                _details.Clear();
                _amount = null;
                DrawStockDetail();
                Navigation();
                return;
            }
            Present(Mode.Stock, model.ShopName, Verb, model.Money, model.Back, same);
            if (!string.IsNullOrEmpty(model.Feedback))
                Notify(model.Feedback);
        }

        internal void Checkout(TradeOrderModel order)
        {
            // Keep the row controls stationary for successive quantity edits.
            bool editing = _order is { Sale: true } && order.Sale;
            _order = order;
            _fold = Math.Max(order.MinimumFold, order.FirstDiscount);
            _index = order.SelectedLine;
            Present(Mode.Checkout, order.ShopName, order.Sale ? T("出售清单", "出售清單") : T("待购清单", "待購清單"),
                order.Money, order.Back, same: editing);
        }

        internal void Result(string shop, string heading, string response, int money, Action leave, Action remaining)
        {
            _choices.Clear();
            if (remaining != null)
                _choices.Add((T("结算其余商品", "結算其餘商品"), remaining));
            _choices.Add((T("离开", "離開"), leave));
            _message = response;
            _index = 0;
            Present(Mode.Receipt, shop, heading, money, leave);
        }

        private void Present(Mode mode, string shop, string heading, int money, Action back, bool same = false)
        {
            if (!same)
            {
                ResetNavigation();
                ClearExhibit();
                _highlightedItem = null;
            }
            if (mode != Mode.Stock)
            {
                _browse = null;
                _detail = null;
            }
            if (mode != Mode.Checkout)
                _order = null;
            _mode = mode;
            _shop = string.IsNullOrWhiteSpace(shop) ? T("商铺", "商鋪") : shop;
            _menu.Money = money;
            _heading = heading;
            _back = back;
            if (_header == null)
                return;
            DismissNotice();
            BuildContent(!same);
            Navigation();
        }

        protected override void Back()
        {
            if (BlockTabs)
            {
                _commit = null;
                _fitting = false;
                CloseOverlay();
                return;
            }
            if (_mode == Mode.Stock && (_browse.CartItemCount > 0 || _browse.BasketCount > 0))
            {
                Ask("返回店家？", Buying ? T("未结算的清单和试穿将被清空。", "未結算的清單和試穿將被清空。") :
                    T("未结算的出售清单将被清空。", "未結算的出售清單將被清空。"), _back);
                return;
            }
            _back();
        }

        protected override void StepSection(int step)
        {
            if (_browse?.Categories is { Length: > 1 } tabs)
                _browse.SelectCategory((_browse.CategoryIndex + step + tabs.Length) % tabs.Length);
        }

        private void Select(int index)
        {
            if (_browse == null || (uint)index >= _browse.Offers.Count || index == _index)
                return;
            _browse.SelectItem(_browse.Offers[index].ItemId);
        }

        private void PageBy(int step)
        {
            int start = Start + step * PageSize;
            if (start < 0)
                return;
            if (_browse != null && start < _browse.Offers.Count)
                Select(Math.Min(_browse.Offers.Count - 1, start + _index % PageSize));
            else if (_order != null && start < _order.Lines.Count)
            {
                _index = start;
                DrawOrderList();
            }
        }

        private void SetQuantity(int count)
        {
            if (Current == null || Current.MaxQuantity <= 0)
                return;
            count = Math.Clamp(count, 1, Current.MaxQuantity);
            if (count == _quantity)
                return;
            _quantity = count;
            _browse.QuantityStepped?.Invoke(_quantity);
            _refreshAmount?.Invoke();
        }

        private void Perform(Act action)
        {
            if (action is Act.Previous or Act.Next)
            {
                PageBy(action == Act.Next ? 1 : -1);
                return;
            }
            if (_order != null)
            {
                OrderAction(action);
                return;
            }
            if (action == Act.Sort)
            {
                _browse.CycleSaleSort?.Invoke();
                return;
            }
            if (action == Act.Checkout)
            {
                if (ReviewEquipment)
                    _browse.OpenCheckout();
                else if (_browse.BasketCount > 0)
                    _browse.ReviewBasket();
                else if (FinishSale)
                    _browse.ConfirmSale();
                else
                    Notify(T("清单尚无商品", "清單尚無商品"));
                return;
            }
            var offer = Current;
            if (offer == null)
                return;
            switch (action)
            {
                case Act.Inspect:
                    Inspect();
                    break;
                case Act.Less:
                case Act.More:
                    SetQuantity(_quantity + (action == Act.More ? 1 : -1));
                    break;
                case Act.Maximum:
                    SetQuantity(offer.MaxQuantity);
                    break;
                case Act.Fit:
                    if (_detail.Equipment && _detail.Comparisons.Length > 0)
                    {
                        _compare = PreferredSlot();
                        _fitting = true;
                        DrawFitting();
                    }
                    break;
                case Act.Add:
                case Act.Remove:
                    int count = action == Act.Add ? _quantity : 0;
                    if (count > offer.MaxQuantity)
                        return;
                    if (offer.UsesCart)
                    {
                        if (count > 0)
                            _browse.UpdateCart(offer.ItemId, count);
                        else
                            _browse.RemoveFromCart(offer.ItemId);
                    }
                    else
                        _browse.UpdateBasket?.Invoke(offer.ItemId, count);
                    Notify(count == 0 ? T("已移出清单", "已移出清單") : T("清单已更新", "清單已更新"));
                    break;
                case Act.Single:
                    if (offer.MaxQuantity <= 0)
                        return;
                    long total = (long)_quantity * offer.UnitPrice;
                    Ask(Verb + "  " + offer.Name + " × " + _quantity,
                        (Buying ? "支付 " : "收入 ") + $"{total:N0} 文",
                        () => _browse.CommitSingle(offer.ItemId, _quantity));
                    break;
            }
        }

        private void Ask(string question, string summary, Action commit)
        {
            _commit = commit;
            UiSound.Play(UiCue.Open);
            _question = question;
            _summary = summary;
            _yes = false;
            DrawQuestion();
        }

        private void Resolve(bool accept)
        {
            var commit = _commit;
            Back();
            if (accept)
                commit();
            UiSound.Play(accept ? UiCue.Confirm : UiCue.Back);
        }
    }
}
