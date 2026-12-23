// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Trading
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using Inventory;
    using UI.NativeMenus;

    public sealed class TradingManager : IDisposable, ICommandExecutor<UIShowDealerMenuCommand>
        , ICommandExecutor<ResetGameStateCommand>
    {
#if PAL3
        // Original PAL3 UISoundDefine.h:6 & assistant system/deal (propui.cpp:957, equipui.cpp:5308, saleui.cpp:2580, SND_BUTTON_OK).
        internal const string NativeTradeSuccessSfxName = "wa001";
#elif PAL3A
        // Original PAL3A Deal UI (pal3a-virtual-image.bin 0x174fe8 -> 0x46e3ca, 0x4721dd, 0x47a3e8, SND_BUTTON_OK).
        internal const string NativeTradeSuccessSfxName = "wa001";
#endif

        private static readonly string[] WeaponShopCategories = { "装备", "暗器" };

        private static readonly string[] SellCategories =
        {
            "全部", "恢复", "仙宝", "投掷", "装备", "其他",
        };

        private string _lastDealerScript;

        internal bool HasCurrentDealer => _lastDealerScript != null;

        internal void OpenCurrentDealer() => OpenShop(new UIShowDealerMenuCommand(_lastDealerScript), waitForScript: false);

        private readonly GameResourceProvider _resources;
        private readonly InventoryManager _inventory;
        private readonly Func<MainMenu> _menu;

#if PAL3
        private string _refusingDealer;
#endif

        public TradingManager(GameResourceProvider resources, InventoryManager inventory, Func<MainMenu> menu)
        {
            _resources = resources;
            _inventory = inventory;
            _menu = menu;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);

        public void Execute(ResetGameStateCommand command)
        {
            _lastDealerScript = null;
#if PAL3
            _refusingDealer = null;
#endif
        }

        public void Execute(UIShowDealerMenuCommand command) => OpenShop(command, waitForScript: true);

        private void OpenShop(UIShowDealerMenuCommand command, bool waitForScript)
        {
            ServiceScript shop = ServiceScript.Read(_resources, command.DealerScriptName);
            if (shop == null || shop.Stock.Count == 0)
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("未能读取店铺货单"));
                return;
            }

            _lastDealerScript = command.DealerScriptName;
            bool splitStock = shop.HasWeaponShopTabs;
            MainMenu menu = _menu();
#if PAL3
            var order = new Dictionary<int, int>();
            // Non-negotiable purchases and sales never participate in an equipment bargain.
            var basket = new Dictionary<int, int>();
            var fitting = new ShopEquipmentFitting();
            int saleSort = 0;
            int refusals = 0;
            int minimumFold = ServiceScript.FirstDiscount;
#endif

            void Leave() => menu.CloseServiceMenu();

            void Home()
            {
#if PAL3
                ClearOrder();
                basket.Clear();
                saleSort = 0;
                bool refused = _refusingDealer != null;
#elif PAL3A
                bool refused = false;
#endif
                Action talk = shop.TalkScript != 0 ? () => menu.TalkToServiceNpc(shop.TalkScript) : null;
                menu.NativeRenderTradeHome(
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
                    ShowResult("店家拒绝出售", shop.Get("HarshTalkbuy"));
                    return;
                }
#endif
                Browse(purchase: true, category: 0, selectedId: 0, quantity: 1);
            }

            void Browse(bool purchase, int category, int selectedId, int quantity, string feedback = null,
                int fallbackIndex = 0, bool revealSelection = false)
            {
                int money = _inventory.GetTotalMoney();
                IEnumerable<int> sourceIds = purchase
                    ? shop.Stock
#if PAL3
                    : _inventory.GetItemsInBagOrder().Select(item => item.Key);
#elif PAL3A
                    : _inventory.GetAllItems().Select(item => item.Key); // Same item-ID order as SortFunc.
#endif

                var offers = new List<MainMenu.NativeTradeOffer>();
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
                    int cartQty = 0;
#endif
                    int capacity = purchase ? _inventory.GetShopPurchaseCapacity(id) : owned;
                    int maximum = usesCart ? capacity : ComputeSingleMax(purchase, unitPrice, money, capacity);
                    offers.Add(new MainMenu.NativeTradeOffer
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

                int activeIndex = ResolveActiveOfferIndex(offers, selectedId, fallbackIndex);
                MainMenu.NativeTradeOffer active = activeIndex >= 0 ? offers[activeIndex] : null;
                int activeId = active?.ItemId ?? 0;
                if (selectedId == 0 && active is { CartQuantity: > 0 })
                    quantity = active.CartQuantity;
                int activeQty = active != null
                    ? Math.Clamp(quantity, 1, Math.Max(1, active.MaxQuantity))
                    : 1;

                menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                {
                    Page = NativeMenuPage.Trade,
                    ShopId = command.DealerScriptName,
                    ShopName = shop.Name,
                    Purchase = purchase,
                    Money = money,
                    CategoryIndex = category,
                    Categories = !purchase ? SellCategories : splitStock ? WeaponShopCategories : null,
                    Offers = offers,
                    SelectedItemId = activeId,
                    Quantity = activeQty,
#if PAL3
                    Fitting = purchase && shop.SellsEquipment(activeId) ? fitting : null,
                    SaleSortLabel = saleSort switch { 1 => "价格", 2 => "功能", _ => "背包" },
                    CycleSaleSort = purchase ? null : () =>
                    {
                        saleSort = (saleSort + 1) % 3;
                        Browse(false, category, activeId, activeQty, fallbackIndex: activeIndex, revealSelection: true);
                    },
                    BasketCount = basket.Values.Sum(count => (long)count),
                    ReviewBasket = () => ReviewBasket(purchase, category, activeId, activeQty, activeIndex),
                    UpdateBasket = (id, qty) =>
                    {
                        if (qty == 0)
                            basket.Remove(id);
                        else if (qty > 0 && qty <= (purchase ? _inventory.GetShopPurchaseCapacity(id) : _inventory.GetQuantity(id)))
                            basket[id] = qty;

                        if (purchase && shop.SellsEquipment(id))
                            fitting.SetQuantity(id, basket.GetValueOrDefault(id));
                        Browse(purchase, category, id, Math.Max(1, qty), fallbackIndex: activeIndex);
                    },
                    AllowsBargaining = shop.AllowsBargaining && (!splitStock || category == 0),
                    CartItemCount = order.Values.Sum(),
                    CartSubtotal = order.Count != 0 ? Subtotal() : 0,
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
                    CartSubtotal = 0,
#endif
                    Feedback = feedback,
                    SelectCategory = nextCat => Browse(purchase, nextCat, selectedId: 0, quantity: 1),
                    SelectItem = nextId =>
                    {
                        int nextIndex = ResolveOfferIndex(offers, nextId, activeIndex);
                        int initialQty = 1;
#if PAL3
                        if (order.TryGetValue(nextId, out int existing) || basket.TryGetValue(nextId, out existing))
                        {
                            initialQty = existing;
                        }
#endif
                        Browse(purchase, category, nextId, initialQty, fallbackIndex: nextIndex);
                    },
                    SetQuantity = nextQty => Browse(purchase, category, activeId, nextQty, fallbackIndex: activeIndex),
                    CommitSingle = (id, qty) =>
                    {
                        int previousIndex = ResolveOfferIndex(offers, id, activeIndex);
                        int? unitPrice = GetUnitPrice(id, purchase);
                        if (!unitPrice.HasValue)
                        {
                            Browse(purchase, category, id, 1, fallbackIndex: previousIndex);
                            return;
                        }

                        int currentMoney = _inventory.GetTotalMoney();
                        int capacity = purchase ? _inventory.GetShopPurchaseCapacity(id) : _inventory.GetQuantity(id);
                        int maxAllowed = ComputeSingleMax(purchase, unitPrice.Value, currentMoney, capacity);
                        int clampedQty = Math.Clamp(qty, 1, Math.Max(1, maxAllowed));
                        if (maxAllowed <= 0 || !_inventory.TryTrade(id, clampedQty, unitPrice.Value, purchase))
                        {
                            Pal3.Instance.Execute(new UIDisplayNoteCommand("交易未完成，请核对钱款和数量"));
                        }
                        else
                        {
                            DispatchTradeSuccessSfx();
#if PAL3
                            if (!purchase)
                            {
                                _refusingDealer = null;
                            }
#endif
                        }

                        Browse(purchase, category, id, 1, fallbackIndex: previousIndex);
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
                }, revealSelection: revealSelection);
            }

            int ComputeSingleMax(bool purchase, int price, int money, int capacity)
            {
                int maximum = purchase ? Math.Min(money / price, capacity) : capacity;
                if (!purchase && price > 0)
                    maximum = Math.Min(maximum, (int.MaxValue - money) / price);
                return Math.Max(0, maximum);
            }

#if PAL3
            void ReviewBasket(bool purchase, int category, int selectedId, int quantity, int fallbackIndex, string error = null)
            {
                void Back() => Browse(purchase, category, selectedId, quantity, fallbackIndex: fallbackIndex);
                if (basket.Count == 0)
                {
                    Back();
                    return;
                }

                var lines = new List<MainMenu.NativeTradeCartLine>();
                foreach ((int id, int count) in basket)
                {
                    int? price = GetUnitPrice(id, purchase);
                    if (!price.HasValue || !_inventory.TryGetItemInfo(id, out var item))
                    {
                        Back();
                        return;
                    }

                    lines.Add(new MainMenu.NativeTradeCartLine
                    {
                        ItemId = id,
                        Name = item.Name,
                        UnitPrice = price.Value,
                        Quantity = count,
                        Capacity = purchase ? _inventory.GetShopPurchaseCapacity(id) : _inventory.GetQuantity(id),
                        Fitted = fitting.AssignedCount(id),
                    });
                }

                long total = lines.Sum(line => (long)line.UnitPrice * line.Quantity);
                int money = _inventory.GetTotalMoney();
                bool enough = purchase ? total <= money : total <= int.MaxValue - money;
                bool available = lines.All(line => line.Quantity <= line.Capacity);
                bool canReturn = !purchase || shop.AllowsBargaining || fitting.CanReturnEquipment(_inventory);
                void ClearBasket()
                {
                    basket.Clear();
                    if (purchase && !shop.AllowsBargaining)
                        fitting.Clear();
                }

                menu.NativeRenderTradeBargain(new MainMenu.NativeTradeBargainModel
                {
                    ShopName = shop.Name,
                    FixedPrice = true,
                    Sale = !purchase,
                    Lines = lines,
                    Money = money,
                    Subtotal = total,
                    CanSettle = enough && available && canReturn,
                    Feedback = !canReturn ? "旧装备无法放回背包，请返回调整试穿" : !available ? "请核对背包数量和持有上限" :
                        !enough ? (purchase ? ShopTalk(shop.Get("NoEnoughMoney"), "钱款不足") : "持有金钱将超出上限") : error,
                    Back = Back,
                    ClearCart = () =>
                    {
                        ClearBasket();
                        Browse(purchase, category, selectedId, 1, fallbackIndex: fallbackIndex);
                    },
                    BuyFullPrice = () =>
                    {
                        // Revalidate the displayed lines before committing any inventory changes.
                        if (lines.Count != basket.Count || lines.Any(line => basket.GetValueOrDefault(line.ItemId) != line.Quantity))
                            return;

                        bool completed = purchase
                            ? shop.AllowsBargaining
                                ? _inventory.TryBuyShopOrder(basket, total)
                                : fitting.TryBuy(_inventory, basket, total)
                            : _inventory.TryApplyInventoryChanges(basket.ToDictionary(line => line.Key, line => -(long)line.Value), total);
                        if (!completed)
                        {
                            ReviewBasket(purchase, category, selectedId, quantity, fallbackIndex, "交易未完成，请核对钱款和数量");
                            return;
                        }

                        ClearBasket();
                        if (!purchase)
                            _refusingDealer = null;
                        DispatchTradeSuccessSfx();
                        Browse(purchase, category, selectedId, 1, purchase ? $"已支付 {total} 文" : $"已收入 {total} 文",
                            fallbackIndex, revealSelection: !purchase);
                    },
                });
            }

            void ClearOrder()
            {
                fitting.Clear();
                order.Clear();
                refusals = 0;
                minimumFold = ServiceScript.FirstDiscount;
            }

            long Subtotal() => order.Sum(line => (long)line.Value * GetUnitPrice(line.Key, purchase: true).Value);

            bool CanSettleOrder() => order.Count != 0 &&
                order.All(line => line.Value <= _inventory.GetShopPurchaseCapacity(line.Key)) && fitting.CanReturnEquipment(_inventory);

            void Checkout(int category, int selectedId, int quantity, string feedback = null, int fallbackIndex = 0)
            {
                if (order.Count == 0)
                {
                    Browse(purchase: true, category, selectedId, quantity, fallbackIndex: fallbackIndex);
                    return;
                }

                long subtotal = Subtotal();
                bool canSettle = CanSettleOrder();
                int money = _inventory.GetTotalMoney();
                bool canPayFullPrice = canSettle && subtotal <= money;

                var lines = new List<MainMenu.NativeTradeCartLine>();
                foreach ((int id, int qty) in order)
                {
                    _inventory.TryGetItemInfo(id, out var item);
                    int unitPrice = GetUnitPrice(id, purchase: true) ?? item.Price;
                    lines.Add(new MainMenu.NativeTradeCartLine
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
                        ? "待购数量超出持有上限，请调整数量"
                        : "旧装备无法放回背包，请返回调整试穿";

                menu.NativeRenderTradeBargain(new MainMenu.NativeTradeBargainModel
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
                    BuyFullPrice = () =>
                    {
                        if (!CanSettleOrder())
                        {
                            Checkout(category, selectedId, quantity, "待购数量超出持有上限，请调整数量", fallbackIndex);
                            return;
                        }

                        // Discount buttons already play their own click, even when the offer is refused.
                        if (BuyOrder(Subtotal(), shop.Get("NormalAcptTalk"), category, selectedId, quantity, fallbackIndex))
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
                if (fold < minimumFold || !CanSettleOrder())
                {
                    Checkout(category, selectedId, quantity, fallbackIndex: fallbackIndex);
                    return;
                }

                long subtotal = Subtotal();
                long amount = subtotal * fold / 10;
                if (amount > _inventory.GetTotalMoney())
                {
                    minimumFold = ServiceScript.FirstDiscount;
                    Checkout(category, selectedId, quantity, ShopTalk(shop.Get("NoEnoughMoney"), "钱款不足"), fallbackIndex);
                    return;
                }

                float acceptance = ResolveProbability(shop.GetDiscountProbability(fold, "AcptQuantum"));
                float refusal = ResolveProbability(shop.GetDiscountProbability(fold, "RfusQuantum"));
                // The second roll runs only after failed acceptance. A failed refusal roll ends the sale.
                if (RollProbability(acceptance))
                {
                    BuyOrder(amount, Response(fold, "AcptTalk"), category, selectedId, quantity, fallbackIndex);
                }
                else if (!RollProbability(refusal))
                {
                    _refusingDealer = command.DealerScriptName;
                    ClearOrder();
                    ShowResult("店家拒绝出售", Response(fold, "HarshTalk"));
                }
                else if (++refusals >= shop.Patience)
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
                        Checkout(category, selectedId, quantity, ShopTalk(shop.Get("NoEnoughMoney"), "钱款不足，无法按原价成交"), fallbackIndex);
                    }
                }
                else
                {
                    minimumFold = fold;
                    Checkout(category, selectedId, quantity, ShopTalk(Response(fold, "RfusTalk"), "店家拒绝了这个报价"), fallbackIndex);
                }
            }

            string Response(int fold, string key) => shop.GetDiscountField(fold, key + UnityEngine.Random.Range(1, 3));

            bool BuyOrder(long amount, string response, int category, int selectedId, int quantity, int fallbackIndex = 0, bool forced = false)
            {
                // PAL3 equipui: forced full-price purchases go to the bag without applying previews.
                bool bought = forced ? _inventory.TryBuyShopOrder(order, amount) : fitting.TryBuy(_inventory, order, amount);
                if (!bought)
                {
                    Checkout(category, selectedId, quantity, "交易未完成，请核对钱款和数量", fallbackIndex);
                    return false;
                }

                if (forced && order.Keys.Any(id => fitting.AssignedCount(id) > 0))
                    response += "\n本次按原价强制成交，试穿的装备已放入背包。";
                ClearOrder();
                // A mixed shop can still have a separate, unpaid order of throwing items.
                void ReviewRemainingBasket()
                {
                    var first = basket.First();
                    ReviewBasket(true, splitStock ? 1 : 0, first.Key, first.Value, fallbackIndex: 0);
                }

                menu.NativeRenderTradeResult(shop.Name, $"已支付 {amount} 文", response, Leave,
                    basket.Count > 0 ? ReviewRemainingBasket : null);
                return true;
            }

            void ShowResult(string result, string response) =>
                menu.NativeRenderTradeResult(shop.Name, result, response, Leave);
#endif

            menu.TryOpenServiceMenu(() =>
            {
#if PAL3
                if (!string.Equals(_refusingDealer, command.DealerScriptName, StringComparison.OrdinalIgnoreCase))
                    _refusingDealer = null;
#endif
                Home();
            }, waitForScript, page: NativeMenuPage.Trade);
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

#if PAL3
        private static string ShopTalk(string dialogue, string fallback) =>
            string.IsNullOrWhiteSpace(dialogue) ? fallback : dialogue;

        private static float ResolveProbability(float probability) =>
            probability < 0f ? UnityEngine.Random.Range(0, 100) * 0.01f : probability;

        private static bool RollProbability(float probability)
        {
            const int sampleCount = 1024;
            int percent = (int)(probability * 100f);
            return percent > 0 && UnityEngine.Random.Range(0, sampleCount) < UnityEngine.Mathf.RoundToInt(sampleCount / 100f * percent);
        }
#endif

        private int? GetUnitPrice(int id, bool purchase)
        {
            if (!_inventory.TryGetItemInfo(id, out var item) || item.Type is ItemType.Plot or ItemType.None || item.Price <= 0)
                return null;

#if PAL3
            // The original sale list protects unique cultivation supplies, treasures and throwing items.
            if (!purchase && id is >= 6408 and <= 6413 or 6427 or >= 6119 and <= 6125)
                return null;
#elif PAL3A
            // PAL3A filters these equipment IDs even when priced, both on opening and refreshing the sale list.
            // Original SaleUI at 0x474e33 and 0x475525 leaves 8148 available.
            if (!purchase && id is 8146 or 8147 or (>= 8149 and <= 8152) or 8159 or 82116)
                return null;
#endif

            return purchase ? item.Price : item.Price / 2;
        }

        internal static int ResolveOfferIndex(
            IReadOnlyList<MainMenu.NativeTradeOffer> offers,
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
            IReadOnlyList<MainMenu.NativeTradeOffer> offers,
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

        internal static void DispatchTradeSuccessSfx()
        {
            var command = new PlaySfxCommand(NativeTradeSuccessSfxName, 1);
            foreach (ICommandExecutor<PlaySfxCommand> executor in
                CommandExecutorRegistry<ICommand>.Instance.GetRegisteredExecutors<PlaySfxCommand>().ToArray())
            {
                executor.Execute(command);
            }
        }
    }
}
