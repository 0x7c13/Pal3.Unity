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
    using Inventory;
    using UI;

    public sealed partial class TradingManager : IDisposable,
        ICommandExecutor<UIShowDealerMenuCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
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
            ShowShop(shop, command.DealerScriptName, waitForScript);
        }

        internal static int ComputeSingleMax(bool purchase, int price, int money, int capacity)
        {
            int maximum = purchase ? Math.Min(money / price, capacity) : capacity;
            if (!purchase && price > 0)
                maximum = Math.Min(maximum, (int.MaxValue - money) / price);
            return Math.Max(0, maximum);
        }

        private bool TryTradeSingle(int id, int quantity, int unitPrice, bool purchase, out long total)
        {
            int capacity = purchase ? _inventory.GetShopPurchaseCapacity(id) : _inventory.GetQuantity(id);
            int maximum = ComputeSingleMax(purchase, unitPrice, _inventory.GetTotalMoney(), capacity);
            int count = Math.Clamp(quantity, 1, Math.Max(1, maximum));
            total = (long)count * unitPrice;
            return maximum > 0 && _inventory.TryTrade(id, count, unitPrice, purchase);
        }

#if PAL3
        private bool TrySettleBasket(IReadOnlyDictionary<int, int> basket, long total, bool purchase,
            ShopEquipmentFitting fitting)
        {
            if (purchase)
                return TryBuyOrder(basket, total, fitting);

            var changes = basket.ToDictionary(line => line.Key, line => -(long)line.Value);
            if (!_inventory.TryApplyInventoryChanges(changes, total))
                return false;

            _refusingDealer = null;
            return true;
        }

        // Forced full-price purchases and separate non-negotiable items go straight to the bag.
        private bool TryBuyOrder(IReadOnlyDictionary<int, int> order, long amount, ShopEquipmentFitting fitting) =>
            fitting == null ? _inventory.TryBuyShopOrder(order, amount) : fitting.TryBuy(_inventory, order, amount);

        private long OrderSubtotal(IReadOnlyDictionary<int, int> order) =>
            order.Sum(line => (long)line.Value * GetUnitPrice(line.Key, purchase: true).Value);

        private bool CanSettleOrder(IReadOnlyDictionary<int, int> order, ShopEquipmentFitting fitting) =>
            order.Count != 0 && order.All(line => line.Value <= _inventory.GetShopPurchaseCapacity(line.Key)) &&
            fitting.CanReturnEquipment(_inventory);

        private enum OfferResult
        {
            Accepted, Refused, FullPrice, Retry
        }

        private static OfferResult EvaluateOffer(ServiceScript shop, int fold, ref int refusals)
        {
            float acceptance = ResolveProbability(shop.GetDiscountProbability(fold, "AcptQuantum"));
            float refusal = ResolveProbability(shop.GetDiscountProbability(fold, "RfusQuantum"));
            // The second roll runs only after failed acceptance. A failed refusal roll ends the sale.
            if (RollProbability(acceptance))
                return OfferResult.Accepted;
            if (!RollProbability(refusal))
                return OfferResult.Refused;
            return ++refusals >= shop.Patience ? OfferResult.FullPrice : OfferResult.Retry;
        }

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
    }
}
