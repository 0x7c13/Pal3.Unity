// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Trading;
    using UI;
    using UI.Services;
    using UI.Trade;

    internal sealed partial class PawnshopManager
    {
        private string NewlyAvailableServices(MainMenu menu, int fromLevel, int toLevel)
        {
            var services = new List<string>();
            void Add(string key, string label)
            {
                if (_rules.Get(fromLevel, key) == 0 && _rules.Get(toLevel, key) != 0)
                    services.Add(label);
            }

            Add("Exhibit", menu.T("古董陈列", "古董陳列"));
            Add("Buy", menu.T("收购死当物", "收購死當物"));
            Add("Sale", "出售物品");
            Add("DealIn", menu.T("经营方针", "經營方針"));
            Add("Rest", "休息");
            return string.Join("、", services);
        }

        private void ShowPawnshop(int scriptId, bool waitForScript)
        {
            MainMenu menu = _menu();
            string[] modeNames =
            {
                menu.T("来者不拒", "來者不拒"), menu.T("灵丹妙药", "靈丹妙藥"),
                menu.T("南北杂货", "南北雜貨"), menu.T("奇珍异宝", "奇珍異寶")
            };

            PawnshopHomeModel home = null;

            void Home() => RenderHome(rested: false);

            void RenderHome(bool rested)
            {
                home = new PawnshopHomeModel
                {
                    Selection = home?.Selection ?? 0,
                    Level = _state.Level,
                    NextServices = _state.Level < 4 ? NewlyAvailableServices(menu, _state.Level, _state.Level + 1) : null,
                    Rested = rested,
                    Investment = _state.Investment,
                    ModeName = modeNames[_state.Manage],
                    Money = _inventory.GetTotalMoney(),
                    PeriodLabel = menu.PawnshopPeriods[_state.Period],
                    AccrualLabel = Adjustment(_state.Accrual),
                    UnhockLabel = Adjustment(_state.Unhock),
                    Invest = _rules.Get(_state.Level, "Invest") != 0 ? () => Invest(1) : null,
                    Exhibit = _rules.Get(_state.Level, "Exhibit") != 0 ? ShowAntiques : null,
                    BuyStock = _rules.Get(_state.Level, "Buy") != 0
                        ? () =>
                        {
                            _state.Visible.Remove(_state.Manage);
                            Stock(selectedId: 0);
                        }
                    : null,
                    SellItems = _rules.Get(_state.Level, "Sale") != 0 ? () => Sell(category: 0, selectedId: 0) : null,
                    Settings = _rules.Get(_state.Level, "DealIn") != 0 ? Settings : null,
                    Talk = scriptId > 0 ? () => menu.TalkToServiceNpc((uint)scriptId) : null,
                    Rest = _rules.Get(_state.Level, "Rest") != 0
                        ? () =>
                        {
                            Pal3.Instance.Execute(new TeamSetAttributeToFullCommand());
                            RenderHome(rested: true);
                        }
                    : null,
                    Leave = () => menu.CloseServiceMenu(),
                };
                menu.ShowPawnshopHome(home);
            }

            void ShowAntiques()
            {
                int[] antiques = _inventory.GetAllItems()
                    .Where(pair => _items.TryGetValue(pair.Key, out var info) && info.Type == ItemType.Antique)
                    .Select(pair => pair.Key)
                    .ToArray();
                menu.ShowPawnshopAntiques(antiques, Home);
            }

            void Invest(int amount)
            {
                int money = _inventory.GetTotalMoney();
                int maximum = Math.Min(PawnshopState.MaximumInvestment - _state.Investment, money);
                amount = Math.Clamp(amount, 1, Math.Max(1, maximum));
                menu.ShowPawnshopInvest(
                    _state.Level,
                    _state.Investment,
                    money,
                    amount,
                    maximum,
                    selectedAmount =>
                    {
                        int before = _state.Level;
                        if (TryInvest(selectedAmount))
                        {
                            if (before == _state.Level)
                            {
                                Home();
                            }
                            else
                            {
                                menu.ShowPawnshopUpgrade(_state.Level, _state.Investment,
                                    NewlyAvailableServices(menu, before, _state.Level), Home);
                            }
                        }
                        else
                        {
                            Invest(selectedAmount);
                        }
                    },
                    Home);
            }

            void Settings()
            {
                menu.ShowPawnshopSettings(
                    modeNames,
                    _state.Manage,
                    _state.Period,
                    _state.Accrual,
                    _state.Unhock,
                    selected =>
                    {
                        _state.Manage = selected;
                        _state.Visible.Remove(selected);
                        Settings();
                    },
                    period =>
                    {
                        _state.Period = Math.Clamp(period, 0, 2);
                        Settings();
                    },
                    accrual =>
                    {
                        _state.Accrual = Math.Clamp(accrual, 0, 2);
                        Settings();
                    },
                    unhock =>
                    {
                        _state.Unhock = Math.Clamp(unhock, 0, 2);
                        Settings();
                    },
                    Home);
            }

            void Stock(int selectedId, int fallbackIndex = 0)
            {
                int[] stock = AvailableStock();
                int money = _inventory.GetTotalMoney();
                var offers = new List<TradeOffer>();
                foreach (int id in stock)
                {
                    GameItemInfo info = _items[id];
                    int price = StockPrice(id);
                    bool canBuy = (price == 0 || money >= price) && _inventory.GetShopPurchaseCapacity(id) > 0;
                    offers.Add(new TradeOffer
                    {
                        ItemId = id,
                        Name = info.Name,
                        Type = info.Type,
                        UnitPrice = price,
                        Owned = _inventory.GetQuantity(id),
                        MaxQuantity = canBuy ? 1 : 0,
                        LimitedByMoney = price > money,
                        UsesCart = false,
                    });
                }

                Browse(selectedId);

                void Browse(int idToSelect)
                {
                    int activeIndex = TradingManager.ResolveActiveOfferIndex(offers, idToSelect, fallbackIndex);
                    TradeOffer active = activeIndex >= 0 ? offers[activeIndex] : null;
                    int activeId = active?.ItemId ?? 0;

                    menu.ShowTradeBrowser(new TradeBrowseModel
                    {
                        Page = MenuSection.Pawnshop,
                        ShopId = $"pawnshop:stock:{_state.Manage}",
                        ShopName = menu.T("新安当 · 死当物", "新安當 · 死當物") + $"（{modeNames[_state.Manage]}）",
                        Purchase = true,
                        Money = money,
                        Offers = offers,
                        SelectedItemId = activeId,
                        Quantity = 1,
                        AllowsBargaining = false,
                        SelectItem = Browse,
                        CommitSingle = (id, _) =>
                        {
                            int previousIndex = TradingManager.ResolveOfferIndex(offers, id, activeIndex);
                            if (TryBuyStock(id))
                                TradingManager.DispatchTradeSuccessSfx();

                            Stock(id, previousIndex);
                        },
                        Back = Home,
                    });
                }
            }

            void Sell(int category, int selectedId, int fallbackIndex = 0)
            {
                string[] categories = { "全部", menu.T("恢复", "恢復"), menu.T("仙宝", "仙寶"), menu.T("投掷", "投擲"), menu.T("装备", "裝備"), "古董", "材料" };
                int money = _inventory.GetTotalMoney();
                var offers = new List<TradeOffer>();
                foreach ((int id, int owned) in _inventory.GetItemsInBagOrder())
                {
                    if (!_items.TryGetValue(id, out GameItemInfo info) || !CanSellItem(id, info))
                    {
                        continue;
                    }

                    bool match = category switch
                    {
                        0 => true,
                        1 => info.Type == ItemType.Healing,
                        2 => info.Type == ItemType.Treasure,
                        3 => info.Type == ItemType.Throwable,
                        4 => info.Type is ItemType.Weapon or ItemType.Hat or ItemType.Cloth or ItemType.Shoes or ItemType.Wearable,
                        5 => info.Type == ItemType.Antique,
                        _ => info.Type is ItemType.Corpse or ItemType.Ore,
                    };
                    if (!match)
                        continue;

                    int price = info.Price / 2;
                    int maxQty = TradingManager.ComputeSingleMax(false, price, money, owned);
                    offers.Add(new TradeOffer
                    {
                        ItemId = id,
                        Name = info.Name,
                        Type = info.Type,
                        UnitPrice = price,
                        Owned = owned,
                        MaxQuantity = maxQty,
                        LimitedByMoney = maxQty < owned,
                        UsesCart = false,
                    });
                }

                Browse(selectedId);

                void Browse(int idToSelect)
                {
                    int activeIndex = TradingManager.ResolveActiveOfferIndex(offers, idToSelect, fallbackIndex);
                    TradeOffer active = activeIndex >= 0 ? offers[activeIndex] : null;
                    int activeId = active?.ItemId ?? 0;

                    menu.ShowTradeBrowser(new TradeBrowseModel
                    {
                        Page = MenuSection.Pawnshop,
                        ShopId = "pawnshop:sell",
                        ShopName = menu.T("新安当 · 出售物品", "新安當 · 出售物品"),
                        Purchase = false,
                        Money = money,
                        CategoryIndex = category,
                        Categories = categories,
                        Offers = offers,
                        SelectedItemId = activeId,
                        Quantity = 1,
                        AllowsBargaining = false,
                        SelectCategory = nextCat => Sell(nextCat, selectedId: 0),
                        SelectItem = Browse,
                        CommitSingle = (id, qty) =>
                        {
                            int previousIndex = TradingManager.ResolveOfferIndex(offers, id, activeIndex);
                            if (TrySell(id, qty))
                                TradingManager.DispatchTradeSuccessSfx();

                            Sell(category, id, fallbackIndex: previousIndex);
                        },
                        Back = Home,
                    });
                }
            }

            menu.TryOpenServiceMenu(() =>
            {
                int dividend = BeginVisit();
                if (dividend > 0)
                    Pal3.Instance.Execute(new UIDisplayNoteCommand(menu.T("当铺分红", "當鋪分紅") + $" {dividend} 文"));

                Home();
            }, waitForScript, page: MenuSection.Pawnshop);
        }

        private static string Adjustment(int value) => new[] { "高", "中", "低" }[value];
    }
}
#endif
