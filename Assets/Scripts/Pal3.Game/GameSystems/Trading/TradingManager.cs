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
#if PAL3
    using Command.Extensions;
#endif
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using Inventory;

    public sealed class TradingManager : IDisposable, ICommandExecutor<UIShowDealerMenuCommand>
#if PAL3
        , ICommandExecutor<ResetGameStateCommand>
#endif
    {
        private const int PageSize = 5;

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

#if PAL3
        public void Execute(ResetGameStateCommand command) => _refusingDealer = null;
#endif

        public void Execute(UIShowDealerMenuCommand command)
        {
            ServiceScript shop = ServiceScript.Read(_resources, command.DealerScriptName);
            if (shop == null || shop.Stock.Count == 0)
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("未能读取店铺货单"));
                return;
            }

            MainMenu menu = _menu();
#if PAL3
            var order = new Dictionary<int, int>();
            int refusals = 0;
            int minimumFold = ServiceScript.FirstDiscount;
#endif

            void Leave() => menu.CloseServiceMenu();

            void Home()
            {
#if PAL3
                ClearOrder();
#endif
                var rows = new List<(string, Action)>
                {
                    ("购买", Buy),
                    ("出售", () => Browse(purchase: false, 0)),
                };
                if (shop.TalkScript != 0)
                    rows.Add(("交谈", () => menu.TalkToServiceNpc(shop.TalkScript)));
                menu.RenderServicePage(Heading("交易"), shop.Get("BeginTalk"), Leave, rows);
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
                Browse(purchase: true, 0);
            }

            string Heading(string action) => $"{shop.Name}  ·  {action}  ·  {_inventory.GetTotalMoney()} 文";

            void Browse(bool purchase, int page)
            {
                var items = (purchase ? shop.Stock : _inventory.GetAllItems().Select(item => item.Key))
                    .Select(id => (Id: id, Price: GetUnitPrice(id, purchase)))
                    .Where(offer => offer.Price.HasValue)
                    .ToArray();
                page = Math.Clamp(page, 0, Math.Max(0, (items.Length - 1) / PageSize));
                var rows = new List<(string, Action)>();
                foreach ((int id, int? price) in items.Skip(page * PageSize).Take(PageSize))
                {
                    _inventory.TryGetItemInfo(id, out var item);
                    int unitPrice = price.Value;
                    string label = $"{item.Name}  ·  {unitPrice} 文  ·  持有 {_inventory.GetQuantity(id)}";
#if PAL3
                    if (purchase && shop.AllowsBargaining && shop.SellsEquipment(id))
                    {
                        int selected = order.GetValueOrDefault(id);
                        rows.Add(($"{label}  ·  待购 {selected}", () => SelectEquipment(id, page, Math.Max(1, selected))));
                        continue;
                    }
#endif
                    rows.Add((label, () => Quote(id, purchase, page, unitPrice, 1)));
                }

#if PAL3
                if (purchase && order.Count != 0)
                    rows.Add(($"结算装备  ·  {order.Values.Sum()} 件  ·  {Subtotal()} 文", () => Checkout(page)));
#endif
                if (items.Length == 0)
                    rows.Add((purchase ? "暂无商品" : "没有可出售的物品", null));
                if (page > 0)
                    rows.Add(("上一页", () => Browse(purchase, page - 1)));
                if ((page + 1) * PageSize < items.Length)
                    rows.Add(("下一页", () => Browse(purchase, page + 1)));
                menu.RenderServicePage(Heading(purchase ? "购买" : "出售"), null, Home, rows);
            }

            void Quote(int id, bool purchase, int page, int price, int quantity)
            {
                _inventory.TryGetItemInfo(id, out var item);
                int money = _inventory.GetTotalMoney();
                int maximum = purchase
                    ? Math.Min(money / price, _inventory.GetShopPurchaseCapacity(id))
                    : _inventory.GetQuantity(id);
                if (!purchase && price > 0)
                    maximum = Math.Min(maximum, (int.MaxValue - money) / price);

                quantity = Math.Clamp(quantity, 1, Math.Max(1, maximum));
                var rows = new List<(string, Action)>();
                if (maximum > 0)
                {
                    rows.Add(($"确认{(purchase ? "购买" : "出售")} {quantity} 件  ·  {(long)quantity * price} 文", () =>
                    {
                        if (!_inventory.TryTrade(id, quantity, price, purchase))
                            Pal3.Instance.Execute(new UIDisplayNoteCommand("交易未完成，请核对钱款和数量"));
#if PAL3
                        else if (!purchase)
                            _refusingDealer = null;
#endif
                        Browse(purchase, page);
                    }
                    ));
                    if (quantity > 1)
                        rows.Add(("减少 1", () => Quote(id, purchase, page, price, quantity - 1)));
                    if (quantity < maximum)
                        rows.Add(("增加 1", () => Quote(id, purchase, page, price, quantity + 1)));
                    if (maximum > 1 && quantity != maximum)
                        rows.Add(($"最大数量 {maximum}", () => Quote(id, purchase, page, price, maximum)));
                }
                else
                {
                    rows.Add((purchase ? "钱款不足或背包已满" : "无法出售", null));
                }

                menu.RenderServicePage(Heading(item.Name), item.Description?.Trim().Replace('$', '\n'), () => Browse(purchase, page), rows);
            }

#if PAL3
            void SelectEquipment(int id, int page, int quantity)
            {
                _inventory.TryGetItemInfo(id, out var item);
                int capacity = _inventory.GetShopPurchaseCapacity(id);
                quantity = Math.Clamp(quantity, 1, Math.Max(1, capacity));
                var rows = new List<(string, Action)>();
                bool alreadySelected = order.ContainsKey(id);
                if (capacity > 0)
                {
                    string action = alreadySelected ? "更新待购数量" : "加入待购";
                    rows.Add(($"{action} {quantity} 件  ·  {(long)quantity * item.Price} 文", () =>
                    {
                        if (quantity <= _inventory.GetShopPurchaseCapacity(id))
                            order[id] = quantity;
                        Browse(purchase: true, page);
                    }
                    ));
                    if (quantity > 1)
                        rows.Add(("减少 1", () => SelectEquipment(id, page, quantity - 1)));
                    if (quantity < capacity)
                        rows.Add(("增加 1", () => SelectEquipment(id, page, quantity + 1)));
                    if (quantity != capacity)
                        rows.Add(($"最大数量 {capacity}", () => SelectEquipment(id, page, capacity)));
                }
                else
                {
                    rows.Add(("已达到持有上限", null));
                }

                if (alreadySelected)
                {
                    rows.Add(("移除待购商品", () =>
                    {
                        order.Remove(id);
                        if (order.Count == 0)
                            ClearOrder();
                        Browse(purchase: true, page);
                    }
                    ));
                }

                menu.RenderServicePage(Heading(item.Name), item.Description?.Trim().Replace('$', '\n'),
                    () => Browse(purchase: true, page), rows);
            }

            void ClearOrder()
            {
                order.Clear();
                refusals = 0;
                minimumFold = ServiceScript.FirstDiscount;
            }

            long Subtotal() => order.Sum(line => (long)line.Value * GetUnitPrice(line.Key, purchase: true).Value);

            bool CanSettleOrder() => order.Count != 0 &&
                order.All(line => line.Value <= _inventory.GetShopPurchaseCapacity(line.Key));

            void Checkout(int page, string feedback = null)
            {
                long subtotal = Subtotal();
                bool canSettle = CanSettleOrder();
                bool canPayFullPrice = canSettle && subtotal <= _inventory.GetTotalMoney();
                var rows = new List<(string, Action)>
                {
                    ($"按原价购买  ·  {subtotal} 文", canPayFullPrice ? () => BuyOrder(subtotal, shop.Get("NormalAcptTalk"), page) : null),
                    ("议价", canSettle ? () => Bargain(page) : null),
                    ("清空待购", () =>
                    {
                        ClearOrder();
                        Browse(purchase: true, page);
                    }),
                };
                if (!canSettle)
                    feedback ??= "待购数量超出持有上限，请调整数量";
                menu.RenderServicePage(Heading($"待购装备 {order.Values.Sum()} 件"), feedback,
                    () => Browse(purchase: true, page), rows);
            }

            void Bargain(int page, string feedback = null)
            {
                long subtotal = Subtotal();
                var rows = new List<(string, Action)>();
                for (int fold = ServiceScript.FirstDiscount; fold <= ServiceScript.LastDiscount; fold++)
                {
                    int offer = fold;
                    long amount = subtotal * offer / 10;
                    rows.Add(($"{offer} 折  ·  {amount} 文", fold >= minimumFold ? () => MakeOffer(page, offer) : null));
                }

                menu.RenderServicePage(Heading($"议价  ·  原价 {subtotal} 文"), feedback, () => Checkout(page), rows);
            }

            void MakeOffer(int page, int fold)
            {
                if (fold < minimumFold || !CanSettleOrder())
                {
                    Checkout(page);
                    return;
                }

                long subtotal = Subtotal();
                long amount = subtotal * fold / 10;
                if (amount > _inventory.GetTotalMoney())
                {
                    minimumFold = ServiceScript.FirstDiscount;
                    Checkout(page, ShopTalk(shop.Get("NoEnoughMoney"), "钱款不足"));
                    return;
                }

                float acceptance = ResolveProbability(shop.GetDiscountProbability(fold, "AcptQuantum"));
                float refusal = ResolveProbability(shop.GetDiscountProbability(fold, "RfusQuantum"));
                // The second roll runs only after failed acceptance. A failed refusal roll ends the sale.
                if (RollProbability(acceptance))
                {
                    BuyOrder(amount, Response(fold, "AcptTalk"), page);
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
                        BuyOrder(subtotal, string.Join("\n", new[] { response, reply }.Where(text => text.Length != 0)), page);
                    }
                    else
                    {
                        Bargain(page, ShopTalk(shop.Get("NoEnoughMoney"), "钱款不足，无法按原价成交"));
                    }
                }
                else
                {
                    minimumFold = fold;
                    Bargain(page, ShopTalk(Response(fold, "RfusTalk"), "店家拒绝了这个报价"));
                }
            }

            string Response(int fold, string key) => shop.GetDiscountField(fold, key + UnityEngine.Random.Range(1, 3));

            void BuyOrder(long amount, string response, int page)
            {
                if (!_inventory.TryBuyShopOrder(order, amount))
                {
                    Checkout(page, "交易未完成，请核对钱款和数量");
                    return;
                }

                ClearOrder();
                ShowResult($"已支付 {amount} 文", response);
            }

            void ShowResult(string result, string response) =>
                menu.RenderServicePage(Heading(result), response, Leave, Array.Empty<(string, Action)>());
#endif

            menu.TryOpenServiceMenu(() =>
            {
#if PAL3
                if (!string.Equals(_refusingDealer, command.DealerScriptName, StringComparison.OrdinalIgnoreCase))
                    _refusingDealer = null;
#endif
                Home();
            });
        }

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
#endif

            return purchase ? item.Price : item.Price / 2;
        }
    }
}
