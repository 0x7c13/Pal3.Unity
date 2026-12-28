// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GameSystems.Team;
    using UI.Trade;

    public sealed partial class MainMenu
    {
        private void Trade(MenuSection page, Action<TradeScreen> show)
        {
            _serviceSection = page;
            if (_party is TradeScreen current)
            {
                show(current);
                return;
            }

            var backdrop = _party?.TakeBackdrop();
            BeginPage();
            var menu = ItemMenu();
            menu.Backdrop = backdrop;
            var team = _teamManager.GetActorsInMenuOrder();
            menu.Members = team.Select(PartyCard).ToArray();
            _party = TradeScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu, (browser, item) => DescribeOffer(browser, item, team), show);
        }

        internal void ShowTradeHome(string shopName, string greeting, int money, bool refused,
            Action buy, Action sell, Action talk, Action leave)
        {
            Trade(MenuSection.Trade, screen => screen.Home(shopName, ItemDetails.CleanServiceText(greeting), money, refused, buy, sell, talk, leave));
        }

        internal void ShowTradeBrowser(TradeBrowseModel model)
        {
            Trade(model.Page, screen => screen.Browse(model));
        }

#if PAL3
        internal void ShowTradeBargain(TradeBargainModel model)
        {
            Trade(MenuSection.Trade, screen => screen.Checkout(model));
        }

        internal void ShowTradeResult(string shopName, string heading, string response, Action leave, Action reviewRemaining = null)
        {
            Trade(MenuSection.Trade, screen => screen.Result(shopName, heading, ItemDetails.CleanServiceText(response),
                    _inventory.GetTotalMoney(), leave, reviewRemaining));
        }
#endif

        private TradeDetail DescribeOffer(TradeBrowseModel browser, TradeOffer offer, IReadOnlyList<Core.Contract.Enums.PlayerActorId> team)
        {
            _inventory.TryGetItemInfo(offer.ItemId, out var item);
            var slot = ItemDetails.ResolveEquipmentSlot(item.Type);
            if (!slot.HasValue)
            {
                var (text, effect) = DescribeItem(offer.ItemId, item);
                return new TradeDetail
                {
                    Description = ItemDetails.CleanServiceText(text),
                    Effect = string.IsNullOrEmpty(effect) ? ItemDetails.ForService(item, UseTraditionalChinese).Stats : effect,
                };
            }

            var (stats, description) = ItemDetails.ForService(item, UseTraditionalChinese);
            var detail = new TradeDetail { Effect = stats, Description = description, Equipment = true };
            var comparisons = new List<TradeComparison>();
            for (int i = 0; i < team.Count; i++)
            {
                AddSlot(i, slot.Value);
                if (slot == EquipmentSlot.Accessory1)
                    AddSlot(i, EquipmentSlot.Accessory2);
            }
            detail.Comparisons = comparisons.ToArray();
            return detail;

            void AddSlot(int index, EquipmentSlot target)
            {
                int actor = (int)team[index];
                var comparison = new TradeComparison { Member = index, Label = _progress.GetName(actor) };
                comparisons.Add(comparison);
                if (slot == EquipmentSlot.Accessory1)
                    comparison.Label += target == EquipmentSlot.Accessory1 ? " · 一" : " · 二";
                if (!_progress.CanEquip(actor, target, offer.ItemId))
                    return;
#if PAL3
                var fitting = browser.Fitting;
                if (fitting != null)
                {
                    comparison.Changes = fitting.PreviewDeltas(actor, target, offer.ItemId);
                    int trial = fitting.FittedItem(actor, target);
                    comparison.Fitted = trial == offer.ItemId;
                    comparison.Replacing = trial != 0 && !comparison.Fitted;
                    if (fitting.Contains(offer.ItemId) && _progress.CanTryOn(actor, target, offer.ItemId))
                        comparison.Toggle = () => fitting.TryToggle(_progress, actor, target, offer.ItemId);
                }
#endif
                comparison.Changes ??= ComputeEquipmentDeltas(actor, target, offer.ItemId);
            }
        }
    }
}
