// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Trading
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using UI;
    using UI.Trade;

    public sealed partial class TradingManager
    {
        // Both games use SND_BUTTON_OK for a successful trade.
        internal const string TradeSuccessSfxName = "wa001";

        private void ShowShop(ServiceScript shop, string dealerScriptName, bool waitForScript)
        {
            bool splitStock = shop.HasWeaponShopTabs;
            MainMenu menu = _menu();
            string[] weaponShopCategories = { menu.T("装备", "裝備"), "暗器" };
            string[] sellCategories =
            {
                "全部", menu.T("恢复", "恢復"), menu.T("仙宝", "仙寶"), menu.T("投掷", "投擲"), menu.T("装备", "裝備"), "其他"
            };
            // Equipment bargaining has its own order. Fixed-price sales span categories.
            var basket = new Dictionary<int, int>();
#if PAL3
            const bool allowPurchaseBasket = true;
            var order = new Dictionary<int, int>();
            var fitting = new ShopEquipmentFitting();
            int saleSort = 0;
            int refusals = 0;
            int minimumFold = ServiceScript.FirstDiscount;
#elif PAL3A
            const bool allowPurchaseBasket = false;
#endif

            void Leave() => menu.CloseServiceMenu();

            void Home()
            {
                basket.Clear();
#if PAL3
                ClearOrder();
                saleSort = 0;
                bool refused = _refusingDealer != null;
#elif PAL3A
                bool refused = false;
#endif
                Action talk = shop.TalkScript != 0 ? () => menu.TalkToServiceNpc(shop.TalkScript) : null;
                menu.ShowTradeHome(
                    shop.Name,
                    shop.Get("BeginTalk"),
                    _inventory.GetTotalMoney(),
                    refused,
                    Buy,
                    () => Browse(purchase: false, category: 0, selectedId: 0, quantity: 1),
                    talk,
                    Leave);
            }

            void Buy()
            {
#if PAL3
                if (_refusingDealer != null)
                {
                    ShowResult(menu.T("店家拒绝出售", "店家拒絕出售"), shop.Get("HarshTalkbuy"));
                    return;
                }
#endif
                Browse(purchase: true, category: 0, selectedId: 0, quantity: 1);
            }

            void Browse(bool purchase, int category, int selectedId, int quantity, string feedback = null,
                int fallbackIndex = 0)
            {
                int money = _inventory.GetTotalMoney();
                IEnumerable<int> sourceIds = purchase
                    ? shop.Stock
#if PAL3
                    : _inventory.GetItemsInBagOrder().Select(item => item.Key);
#elif PAL3A
                    : _inventory.GetAllItems().Select(item => item.Key); // Same item-ID order as SortFunc.
#endif

                var offers = new List<TradeOffer>();
                foreach (int id in sourceIds)
                {
                    if (purchase && splitStock && shop.SellsEquipment(id) != (category == 0))
                        continue;
                    int? price = GetUnitPrice(id, purchase);
                    if (!price.HasValue || !_inventory.TryGetItemInfo(id, out var item))
                        continue;
                    if (!purchase && !MatchesSellCategory(item.Type, category))
                        continue;

                    int unitPrice = price.Value;
                    int owned = _inventory.GetQuantity(id);
#if PAL3
                    bool usesCart = purchase && shop.AllowsBargaining && shop.SellsEquipment(id);
                    int cartQty = (usesCart ? order : basket).GetValueOrDefault(id);
#elif PAL3A
                    bool usesCart = false;
                    int cartQty = basket.GetValueOrDefault(id);
#endif
                    int capacity = purchase ? _inventory.GetShopPurchaseCapacity(id) : owned;
                    int maximum = usesCart ? capacity : ComputeSingleMax(purchase, unitPrice, money, capacity);
                    offers.Add(new TradeOffer
                    {
                        ItemId = id,
                        Name = item.Name,
                        Type = item.Type,
                        UnitPrice = unitPrice,
                        Owned = owned,
                        MaxQuantity = maximum,
                        LimitedByMoney = maximum < capacity,
                        CartQuantity = cartQty,
                        UsesCart = usesCart,
                    });
                }

#if PAL3
                if (!purchase && saleSort != 0)
                {
                    offers = saleSort == 1
                        ? offers.OrderBy(offer => _inventory.TryGetItemInfo(offer.ItemId, out var item) ? item.Price : 0).ToList()
                        : offers.OrderBy(offer => offer.ItemId).ToList();
                }
#endif

                ShowOffers(offers, money, purchase, category, selectedId, quantity, feedback, fallbackIndex);
            }

            // Selection changes do not change prices, quantities or ordering. Transactions still rebuild the list.
            void ShowOffers(IReadOnlyList<TradeOffer> offers, int money, bool purchase, int category, int selectedId,
                int quantity, string feedback, int fallbackIndex)
            {
                int activeIndex = ResolveActiveOfferIndex(offers, selectedId, fallbackIndex);
                TradeOffer active = activeIndex >= 0 ? offers[activeIndex] : null;
                int activeId = active?.ItemId ?? 0;
                if (selectedId == 0 && active is { CartQuantity: > 0 })
                    quantity = active.CartQuantity;
                int activeQty = active != null
                    ? Math.Clamp(quantity, 1, Math.Max(1, active.MaxQuantity))
                    : 1;

                menu.ShowTradeBrowser(new TradeBrowseModel
                {
                    Page = MenuSection.Trade,
                    ShopId = dealerScriptName,
                    ShopName = shop.Name,
                    Purchase = purchase,
                    Money = money,
                    CategoryIndex = category,
                    Categories = !purchase ? sellCategories : splitStock ? weaponShopCategories : null,
                    Offers = offers,
                    SelectedItemId = activeId,
                    Quantity = activeQty,
#if PAL3
                    Fitting = purchase && shop.SellsEquipment(activeId) ? fitting : null,
                    SaleSortLabel = saleSort switch { 1 => menu.T("价格", "價格"), 2 => "功能", _ => "背包" },
                    CycleSaleSort = purchase ? null : () =>
                    {
                        saleSort = (saleSort + 1) % 3;
                        Browse(false, category, activeId, activeQty, fallbackIndex: activeIndex);
                    },
#endif
                    BasketCount = basket.Values.Sum(count => (long)count),
                    SaleTotal = purchase ? 0 : basket.Sum(line => (long)line.Value * (GetUnitPrice(line.Key, false) ?? 0)),
                    ReviewBasket = () => ReviewBasket(purchase, category, activeId, activeQty, activeIndex),
                    UpdateBasket = purchase && !allowPurchaseBasket ? null : (id, qty) =>
                    {
                        if (qty == 0)
                            basket.Remove(id);
                        else if (qty > 0 && qty <= (purchase ? _inventory.GetShopPurchaseCapacity(id) : _inventory.GetQuantity(id)))
                            basket[id] = qty;

#if PAL3
                        if (purchase && shop.SellsEquipment(id))
                            fitting.SetQuantity(id, basket.GetValueOrDefault(id));
#endif
                        Browse(purchase, category, id, Math.Max(1, qty), fallbackIndex: activeIndex);
                    },
#if PAL3
                    AllowsBargaining = shop.AllowsBargaining && (!splitStock || category == 0),
                    CartItemCount = order.Values.Sum(),
                    UpdateCart = (id, qty) =>
                    {
                        int previousIndex = ResolveOfferIndex(offers, id, activeIndex);
                        int cap = _inventory.GetShopPurchaseCapacity(id);
                        if (qty > 0 && qty <= cap)
                        {
                            order[id] = qty;
                            fitting.SetQuantity(id, qty);
                        }

                        Browse(purchase: true, category, id, qty, fallbackIndex: previousIndex);
                    },
                    RemoveFromCart = id =>
                    {
                        int previousIndex = ResolveOfferIndex(offers, id, activeIndex);
                        order.Remove(id);
                        fitting.SetQuantity(id, 0);
                        if (order.Count == 0)
                        {
                            ClearOrder();
                        }

                        Browse(purchase: true, category, id, 1, fallbackIndex: previousIndex);
                    },
                    QuantityStepped = value => activeQty = value,
                    OpenCheckout = () => Checkout(category, activeId, activeQty, fallbackIndex: activeIndex),
#elif PAL3A
                    AllowsBargaining = false,
                    CartItemCount = 0,
#endif
                    Feedback = feedback,
                    SelectCategory = nextCat => Browse(purchase, nextCat, selectedId: 0, quantity: 1),
                    SelectItem = nextId =>
                    {
                        int nextIndex = ResolveOfferIndex(offers, nextId, activeIndex);
                        int initialQty = 1;
                        if (basket.TryGetValue(nextId, out int existing))
                            initialQty = existing;
#if PAL3
                        if (order.TryGetValue(nextId, out int offered))
                            initialQty = offered;
#endif
                        ShowOffers(offers, money, purchase, category, nextId, initialQty, null, nextIndex);
                    },
                    CommitSingle = (id, qty) =>
                    {
                        int previousIndex = ResolveOfferIndex(offers, id, activeIndex);
                        int? unitPrice = GetUnitPrice(id, purchase);
                        if (!unitPrice.HasValue)
                        {
                            Browse(purchase, category, id, 1, fallbackIndex: previousIndex);
                            return;
                        }

                        string result = null;
                        if (!TryTradeSingle(id, qty, unitPrice.Value, purchase, out long total))
                        {
                            UiSound.Play(UiCue.Deny);
                            Pal3.Instance.Execute(new UIDisplayNoteCommand(menu.T("交易未完成，请核对钱款和数量", "交易未完成，請核對錢款和數量")));
                        }
                        else
                        {
                            result = (purchase ? "已支付 " : "已收入 ") + $"{total:N0} 文";
                            DispatchTradeSuccessSfx();
#if PAL3
                            if (!purchase)
                                _refusingDealer = null;
#endif
                        }

                        Browse(purchase, category, id, 1, result, fallbackIndex: previousIndex);
                    },
                    ConfirmSale = !purchase ? () =>
                    {
#if PAL3
                        _refusingDealer = null;
#endif
                        Home();
                    }
                    : null,
                    Back = Home,
                });
            }

            void ReviewBasket(bool purchase, int category, int selectedId, int quantity, int fallbackIndex,
                string error = null, int lineIndex = 0)
            {
                void Back() => Browse(purchase, category, selectedId,
                    purchase ? quantity : basket.GetValueOrDefault(selectedId, 1), fallbackIndex: fallbackIndex);
                if (basket.Count == 0)
                {
                    Back();
                    return;
                }

                var lines = new List<TradeCartLine>();
                foreach ((int id, int count) in basket)
                {
                    int? price = GetUnitPrice(id, purchase);
                    if (!price.HasValue || !_inventory.TryGetItemInfo(id, out var item))
                    {
                        Back();
                        return;
                    }

                    lines.Add(new TradeCartLine
                    {
                        ItemId = id,
                        Name = item.Name,
                        UnitPrice = price.Value,
                        Quantity = count,
                        Capacity = purchase ? _inventory.GetShopPurchaseCapacity(id) : _inventory.GetQuantity(id),
#if PAL3
                        Fitted = fitting.AssignedCount(id),
#endif
                    });
                }

                long total = lines.Sum(line => (long)line.UnitPrice * line.Quantity);
                int money = _inventory.GetTotalMoney();
                bool enough = purchase ? total <= money : total <= int.MaxValue - money;
                bool available = lines.All(line => line.Quantity <= line.Capacity);
                bool canReturn = true;
#if PAL3
                canReturn = !purchase || shop.AllowsBargaining || fitting.CanReturnEquipment(_inventory);
#endif
                void ClearBasket()
                {
                    basket.Clear();
#if PAL3
                    if (purchase && !shop.AllowsBargaining)
                        fitting.Clear();
#endif
                }

                menu.ShowTradeOrder(new TradeOrderModel
                {
                    ShopName = shop.Name,
                    FixedPrice = true,
                    Sale = !purchase,
                    SelectedLine = Math.Min(lineIndex, lines.Count - 1),
                    AdjustSale = purchase ? null : (index, delta) =>
                    {
                        var line = lines[index];
                        int next = line.Quantity + delta;
                        if (next < 0 || next > line.Capacity)
                            return;
                        if (next == 0)
                            basket.Remove(line.ItemId);
                        else
                            basket[line.ItemId] = next;
                        ReviewBasket(false, category, selectedId, quantity, fallbackIndex, lineIndex: index);
                    },
                    Lines = lines,
                    Money = money,
                    Subtotal = total,
                    CanSettle = enough && available && canReturn,
                    Feedback = !canReturn ? menu.T("旧装备无法放回背包，请返回调整试穿", "舊裝備無法放回背包，請返回調整試穿") :
                        !available ? menu.T("请核对背包数量和持有上限", "請核對背包數量和持有上限") :
                        !enough ? (purchase ? ShopTalk(shop.Get("NoEnoughMoney"), menu.T("钱款不足", "錢款不足")) :
                            menu.T("持有金钱将超出上限", "持有金錢將超出上限")) : error,
                    Back = Back,
                    ClearCart = () =>
                    {
                        ClearBasket();
                        Browse(purchase, category, selectedId, 1, fallbackIndex: fallbackIndex);
                    },
                    Settle = () =>
                    {
                        // Revalidate the displayed lines before committing any inventory changes.
                        if (lines.Count != basket.Count || lines.Any(line => basket.GetValueOrDefault(line.ItemId) != line.Quantity ||
                            GetUnitPrice(line.ItemId, purchase) != line.UnitPrice))
                        {
                            ReviewBasket(purchase, category, selectedId, quantity, fallbackIndex,
                                menu.T("清单已变化，请重新核对", "清單已變更，請重新核對"));
                            return;
                        }

#if PAL3
                        bool completed = purchase
                            ? TryBuyOrder(basket, total, shop.AllowsBargaining ? null : fitting)
                            : _inventory.TrySellOrder(basket, total);
#elif PAL3A
                        bool completed = !purchase && _inventory.TrySellOrder(basket, total);
#endif
                        if (!completed)
                        {
                            ReviewBasket(purchase, category, selectedId, quantity, fallbackIndex, menu.T("交易未完成，请核对钱款和数量", "交易未完成，請核對錢款和數量"));
                            return;
                        }

#if PAL3
                        if (!purchase)
                            _refusingDealer = null;
#endif
                        ClearBasket();
                        DispatchTradeSuccessSfx();
                        Browse(purchase, category, selectedId, 1, purchase ? $"已支付 {total} 文" : $"已收入 {total} 文",
                            fallbackIndex);
                    },
                });
            }

#if PAL3
            void ClearOrder()
            {
                fitting.Clear();
                order.Clear();
                refusals = 0;
                minimumFold = ServiceScript.FirstDiscount;
            }

            void Checkout(int category, int selectedId, int quantity, string feedback = null, int fallbackIndex = 0)
            {
                if (order.Count == 0)
                {
                    Browse(purchase: true, category, selectedId, quantity, fallbackIndex: fallbackIndex);
                    return;
                }

                long subtotal = OrderSubtotal(order);
                bool canSettle = CanSettleOrder(order, fitting);
                int money = _inventory.GetTotalMoney();
                bool canPayFullPrice = canSettle && subtotal <= money;

                var lines = new List<TradeCartLine>();
                foreach ((int id, int qty) in order)
                {
                    _inventory.TryGetItemInfo(id, out var item);
                    int unitPrice = GetUnitPrice(id, purchase: true) ?? item.Price;
                    lines.Add(new TradeCartLine
                    {
                        ItemId = id,
                        Name = item.Name,
                        UnitPrice = unitPrice,
                        Quantity = qty,
                        Capacity = _inventory.GetShopPurchaseCapacity(id),
                        Fitted = fitting.AssignedCount(id),
                    });
                }

                if (!canSettle)
                    feedback ??= fitting.CanReturnEquipment(_inventory)
                        ? menu.T("待购数量超出持有上限，请调整数量", "待購數量超出持有上限，請調整數量")
                        : menu.T("旧装备无法放回背包，请返回调整试穿", "舊裝備無法放回背包，請返回調整試穿");

                menu.ShowTradeOrder(new TradeOrderModel
                {
                    ShopName = shop.Name,
                    Lines = lines,
                    Subtotal = subtotal,
                    Money = money,
                    CanSettle = canSettle,
                    CanPayFullPrice = canPayFullPrice,
                    FirstDiscount = ServiceScript.FirstDiscount,
                    LastDiscount = ServiceScript.LastDiscount,
                    MinimumFold = minimumFold,
                    Refusals = refusals,
                    Patience = shop.Patience,
                    Feedback = feedback,
                    Settle = () =>
                    {
                        if (!CanSettleOrder(order, fitting))
                        {
                            Checkout(category, selectedId, quantity, menu.T("待购数量超出持有上限，请调整数量", "待購數量超出持有上限，請調整數量"), fallbackIndex);
                            return;
                        }

                        // Discount buttons already play their own click, even when the offer is refused.
                        if (BuyOrder(OrderSubtotal(order), shop.Get("NormalAcptTalk"), category, selectedId, quantity, fallbackIndex))
                        {
                            DispatchTradeSuccessSfx();
                        }
                    },
                    MakeOffer = fold => MakeOffer(category, selectedId, quantity, fold, fallbackIndex),
                    ClearCart = () =>
                    {
                        ClearOrder();
                        Browse(purchase: true, category, selectedId, 1, fallbackIndex: fallbackIndex);
                    },
                    Back = () => Browse(purchase: true, category, selectedId, quantity, fallbackIndex: fallbackIndex),
                });
            }

            void MakeOffer(int category, int selectedId, int quantity, int fold, int fallbackIndex = 0)
            {
                if (fold < minimumFold || !CanSettleOrder(order, fitting))
                {
                    Checkout(category, selectedId, quantity, fallbackIndex: fallbackIndex);
                    return;
                }

                long subtotal = OrderSubtotal(order);
                long amount = subtotal * fold / 10;
                if (amount > _inventory.GetTotalMoney())
                {
                    minimumFold = ServiceScript.FirstDiscount;
                    Checkout(category, selectedId, quantity, ShopTalk(shop.Get("NoEnoughMoney"), menu.T("钱款不足", "錢款不足")), fallbackIndex);
                    return;
                }

                OfferResult result = EvaluateOffer(shop, fold, ref refusals);
                if (result == OfferResult.Accepted)
                {
                    BuyOrder(amount, Response(fold, "AcptTalk"), category, selectedId, quantity, fallbackIndex);
                }
                else if (result == OfferResult.Refused)
                {
                    _refusingDealer = dealerScriptName;
                    ClearOrder();
                    ShowResult(menu.T("店家拒绝出售", "店家拒絕出售"), Response(fold, "HarshTalk"));
                }
                else if (result == OfferResult.FullPrice)
                {
                    if (subtotal <= _inventory.GetTotalMoney())
                    {
                        string response = Response(fold, "ForceAcptTalkto");
                        string reply = shop.GetDiscountField(fold, "ForceAcptTalkback");
                        BuyOrder(subtotal, string.Join("\n", new[] { response, reply }.Where(text => text.Length != 0)),
                            category, selectedId, quantity, fallbackIndex, forced: true);
                    }
                    else
                    {
                        Checkout(category, selectedId, quantity,
                            ShopTalk(shop.Get("NoEnoughMoney"), menu.T("钱款不足，无法按原价成交", "錢款不足，無法按原價成交")), fallbackIndex);
                    }
                }
                else
                {
                    minimumFold = fold;
                    Checkout(category, selectedId, quantity,
                        ShopTalk(Response(fold, "RfusTalk"), menu.T("店家拒绝了这个报价", "店家拒絕了這個報價")), fallbackIndex);
                }
            }

            string Response(int fold, string key) => shop.GetDiscountField(fold, key + UnityEngine.Random.Range(1, 3));

            bool BuyOrder(long amount, string response, int category, int selectedId, int quantity, int fallbackIndex = 0, bool forced = false)
            {
                bool bought = TryBuyOrder(order, amount, forced ? null : fitting);
                if (!bought)
                {
                    Checkout(category, selectedId, quantity, menu.T("交易未完成，请核对钱款和数量", "交易未完成，請核對錢款和數量"), fallbackIndex);
                    return false;
                }

                if (forced && order.Keys.Any(id => fitting.AssignedCount(id) > 0))
                    response += menu.T("\n本次按原价强制成交，试穿的装备已放入背包。", "\n本次按原價強制成交，試穿的裝備已放入背包。");
                ClearOrder();
                // A mixed shop can still have a separate, unpaid order of throwing items.
                void ReviewRemainingBasket()
                {
                    var first = basket.First();
                    ReviewBasket(true, splitStock ? 1 : 0, first.Key, first.Value, fallbackIndex: 0);
                }

                menu.ShowTradeResult(shop.Name, $"已支付 {amount} 文", response, Leave,
                    basket.Count > 0 ? ReviewRemainingBasket : null);
                return true;
            }

            void ShowResult(string result, string response) =>
                menu.ShowTradeResult(shop.Name, result, response, Leave);
#endif

            menu.TryOpenServiceMenu(() =>
            {
#if PAL3
                if (!string.Equals(_refusingDealer, dealerScriptName, StringComparison.OrdinalIgnoreCase))
                    _refusingDealer = null;
#endif
                Home();
            }, waitForScript, page: MenuSection.Trade);
        }

        private static bool MatchesSellCategory(ItemType type, int category) => category switch
        {
            0 => true,
            1 => type == ItemType.Healing,
            2 => type == ItemType.Treasure,
            3 => type == ItemType.Throwable,
            4 => type is ItemType.Weapon or ItemType.Hat or ItemType.Cloth or ItemType.Shoes or ItemType.Wearable,
            _ => type is not (ItemType.Healing or ItemType.Treasure or ItemType.Throwable or
                ItemType.Weapon or ItemType.Hat or ItemType.Cloth or ItemType.Shoes or ItemType.Wearable),
        };

        private static string ShopTalk(string dialogue, string fallback) =>
            string.IsNullOrWhiteSpace(dialogue) ? fallback : dialogue;

        internal static int ResolveOfferIndex(
            IReadOnlyList<TradeOffer> offers,
            int itemId,
            int fallbackIndex)
        {
            if (offers != null)
            {
                for (int i = 0; i < offers.Count; i++)
                {
                    if (offers[i].ItemId == itemId)
                    {
                        return i;
                    }
                }
            }

            return fallbackIndex >= 0 ? fallbackIndex : 0;
        }

        internal static int ResolveActiveOfferIndex(
            IReadOnlyList<TradeOffer> offers,
            int selectedId,
            int fallbackIndex)
        {
            if (offers == null || offers.Count == 0)
            {
                return -1;
            }

            for (int i = 0; i < offers.Count; i++)
            {
                if (offers[i].ItemId == selectedId)
                {
                    return i;
                }
            }

            return Math.Clamp(fallbackIndex, 0, offers.Count - 1);
        }

        internal static void DispatchTradeSuccessSfx() => MainMenu.PlayUiFeedbackSfx(TradeSuccessSfxName);
    }
}
