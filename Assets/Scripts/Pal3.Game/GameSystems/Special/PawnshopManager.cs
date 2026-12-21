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
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Data;
    using Dev;
    using Inventory;
    using Script;
    using Trading;
    using UI.NativeMenus;

    internal sealed class PawnshopManager : IDisposable,
        ICommandExecutor<MiniGameStartPawnshopCommand>,
        ICommandExecutor<ScriptVarSetPawnshopLevelCommand>,
        ICommandExecutor<ScriptVarSetPawnshopManageTypeCommand>,
        ICommandExecutor<ScriptVarSetPawnshopPeriodTypeCommand>,
        ICommandExecutor<ScriptVarSetPawnshopAccrualTypeCommand>,
        ICommandExecutor<ScriptVarSetPawnshopUnHockTypeCommand>,
        ICommandExecutor<MiniGamePawnshopShowNoteCommand>,
        ICommandExecutor<ResetGameStateCommand>,
        ICommandExecutor<ScenePostLoadingNotification>
    {
        private const ushort DividendVariable = 0x8031;
        private static readonly string[] Modes = { "来者不拒", "灵丹妙药", "南北杂货", "奇珍异宝" };
        private readonly PawnshopRules _rules;
        private readonly InventoryManager _inventory;
        private readonly IUserVariableStore<ushort, int> _variables;
        private readonly IDictionary<int, GameItemInfo> _items;
        private readonly Func<MainMenu> _menu;
        private PawnshopState _state = new();

        internal PawnshopManager(GameResourceProvider resources, InventoryManager inventory,
            IUserVariableStore<ushort, int> variables, Func<MainMenu> menu)
        {
            _rules = new PawnshopRules(resources.ReadBaseDataText(@"SubGame\HockShop\Data\HockShopLevel.hsl"));
            _items = resources.GetGameItemInfos();
            _inventory = inventory;
            _variables = variables;
            _menu = menu;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);

        internal PawnshopState Capture() => _state.Copy();

        internal void Restore(PawnshopState state)
        {
            _state = state?.Copy() ?? new PawnshopState();
            foreach ((int mode, List<int> stock) in _state.Stock)
            {
                stock.RemoveAll(id => !IsAllowedStock(id));
                if (!_state.Purchased.TryGetValue(mode, out var purchased))
                    _state.Purchased[mode] = purchased = new HashSet<int>();
                purchased.UnionWith(stock.Where(_state.Bought.Contains));
                purchased.IntersectWith(stock);
                if (_state.Visible.TryGetValue(mode, out var visible))
                    visible.RemoveAll(id => !stock.Contains(id));
            }
            _state.Bought.Clear();
        }

        public void Execute(ScenePostLoadingNotification command)
        {
            if (!command.NewSceneInfo.Is("q01", "1n07a"))
                return;
            var scene = Engine.Services.ServiceLocator.Instance.Get<Scene.SceneManager>().GetCurrentScene();
            scene.Execute(new SceneRefreshAntiqueDisplayCommand());
        }

        public void Execute(ResetGameStateCommand command)
        {
            _state = new PawnshopState();
            _lastEntryScript = 0;
        }

        public void Execute(ScriptVarSetPawnshopLevelCommand command) => _variables.Set(command.Variable, _state.Level);

        public void Execute(ScriptVarSetPawnshopManageTypeCommand command) => _variables.Set(command.Variable, _state.Manage);

        public void Execute(ScriptVarSetPawnshopPeriodTypeCommand command) => _variables.Set(command.Variable, _state.Period);

        public void Execute(ScriptVarSetPawnshopAccrualTypeCommand command) => _variables.Set(command.Variable, _state.Accrual);

        public void Execute(ScriptVarSetPawnshopUnHockTypeCommand command) => _variables.Set(command.Variable, _state.Unhock);

        public void Execute(MiniGamePawnshopShowNoteCommand command) => Pal3.Instance.Execute(new UIDisplayNoteCommand(command.Note));

        private int _lastEntryScript;

        public void Execute(MiniGameStartPawnshopCommand command)
        {
            _lastEntryScript = command.ScriptId;
            Open(command, waitForScript: true);
        }

        internal void OpenCurrentView() => Open(new MiniGameStartPawnshopCommand(_lastEntryScript), waitForScript: false);

        private string NewlyAvailableServices(int fromLevel, int toLevel)
        {
            var services = new List<string>();
            void Add(string key, string label)
            {
                if (_rules.Get(fromLevel, key) == 0 && _rules.Get(toLevel, key) != 0)
                    services.Add(label);
            }

            Add("Exhibit", "古董陈列");
            Add("Buy", "收购死当物");
            Add("Sale", "出售物品");
            Add("DealIn", "经营方针");
            Add("Rest", "休息");
            return string.Join("、", services);
        }

        private void Open(MiniGameStartPawnshopCommand command, bool waitForScript)
        {
            MainMenu menu = _menu();

            void Home() => RenderHome(rested: false);

            void RenderHome(bool rested)
            {
                menu.NativeRenderPawnshopHome(new MainMenu.NativePawnshopHomeModel
                {
                    Level = _state.Level,
                    NextServices = _state.Level < 4 ? NewlyAvailableServices(_state.Level, _state.Level + 1) : null,
                    Rested = rested,
                    Investment = _state.Investment,
                    ModeName = Modes[_state.Manage],
                    Money = _inventory.GetTotalMoney(),
                    PeriodLabel = MainMenu.PawnshopPeriods[_state.Period],
                    AccrualLabel = Adjustment(_state.Accrual),
                    UnhockLabel = Adjustment(_state.Unhock),
                    Invest = _rules.Get(_state.Level, "Invest") != 0 ? () => Invest(1) : null,
                    Exhibit = _rules.Get(_state.Level, "Exhibit") != 0 ? () => ShowAntiques(null) : null,
                    BuyStock = _rules.Get(_state.Level, "Buy") != 0
                        ? () =>
                        {
                            _state.Visible.Remove(_state.Manage);
                            Stock(selectedId: 0);
                        }
                    : null,
                    SellItems = _rules.Get(_state.Level, "Sale") != 0 ? () => Sell(category: 0, selectedId: 0, quantity: 1) : null,
                    Settings = _rules.Get(_state.Level, "DealIn") != 0 ? Settings : null,
                    Talk = command.ScriptId > 0 ? () => menu.TalkToServiceNpc((uint)command.ScriptId) : null,
                    Rest = _rules.Get(_state.Level, "Rest") != 0
                        ? () =>
                        {
                            Pal3.Instance.Execute(new TeamSetAttributeToFullCommand());
                            RenderHome(rested: true);
                        }
                    : null,
                    Leave = () => menu.CloseServiceMenu(),
                });
            }

            void ShowAntiques(int? selectedId)
            {
                int[] antiques = _inventory.GetAllItems()
                    .Where(pair => _items.TryGetValue(pair.Key, out var info) && info.Type == ItemType.Antique)
                    .Select(pair => pair.Key)
                    .ToArray();
                menu.NativeRenderPawnshopAntiques(antiques, selectedId, id => ShowAntiques(id), Home);
            }

            void Invest(int amount)
            {
                int money = _inventory.GetTotalMoney();
                int maximum = Math.Min(500000 - _state.Investment, money);
                amount = Math.Clamp(amount, 1, Math.Max(1, maximum));
                menu.NativeRenderPawnshopInvest(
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
                                menu.NativeRenderPawnshopUpgrade(_state.Level, _state.Investment,
                                    NewlyAvailableServices(before, _state.Level), Home);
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
                menu.NativeRenderPawnshopSettings(
                    Modes,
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
                // Old saves can omit policies that the player never opened.
                EnsureStock(_state.Manage);
                EnsureVisible();
                HashSet<int> purchased = _state.Purchased[_state.Manage];
                int[] stock = _state.Visible[_state.Manage].Where(id => !purchased.Contains(id)).ToArray();
                int money = _inventory.GetTotalMoney();
                double discount = _rules.Get(_state.Level, "BuyDiscount");

                var offers = new List<MainMenu.NativeTradeOffer>();
                foreach (int id in stock)
                {
                    GameItemInfo info = _items[id];
                    int price = Math.Max(0, (int)(info.Price * discount));
                    bool canBuy = (price == 0 || money >= price) && _inventory.GetShopPurchaseCapacity(id) > 0;
                    offers.Add(new MainMenu.NativeTradeOffer
                    {
                        ItemId = id,
                        Name = info.Name,
                        Type = info.Type,
                        UnitPrice = price,
                        Owned = _inventory.GetQuantity(id),
                        MaxQuantity = canBuy ? 1 : 0,
                        UsesCart = false,
                    });
                }

                int activeIndex = TradingManager.ResolveActiveOfferIndex(offers, selectedId, fallbackIndex);
                MainMenu.NativeTradeOffer active = activeIndex >= 0 ? offers[activeIndex] : null;
                int activeId = active?.ItemId ?? 0;

                menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                {
                    Page = NativeMenuPage.Pawnshop,
                    ShopId = $"pawnshop:stock:{_state.Manage}",
                    ShopName = $"新安当 · 死当物（{Modes[_state.Manage]}）",
                    Purchase = true,
                    Money = money,
                    Offers = offers,
                    SelectedItemId = activeId,
                    Quantity = 1,
                    AllowsBargaining = false,
                    SelectItem = id => Stock(id, TradingManager.ResolveOfferIndex(offers, id, activeIndex)),
                    CommitSingle = (id, _) =>
                    {
                        int previousIndex = TradingManager.ResolveOfferIndex(offers, id, activeIndex);
                        int price = Math.Max(0, (int)(_items[id].Price * _rules.Get(_state.Level, "BuyDiscount")));
                        if (IsAllowedStock(id) && !purchased.Contains(id) && _inventory.TryTrade(id, 1, price, purchase: true))
                        {
                            purchased.Add(id);
                            TradingManager.DispatchTradeSuccessSfx();
                        }

                        Stock(id, previousIndex);
                    },
                    Back = Home,
                });
            }

            void Sell(int category, int selectedId, int quantity, int fallbackIndex = 0)
            {
                string[] categories = { "全部", "恢复", "仙宝", "投掷", "装备", "古董", "材料" };
                int money = _inventory.GetTotalMoney();
                var offers = new List<MainMenu.NativeTradeOffer>();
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
                    int maxQty = owned;
                    if (price > 0)
                        maxQty = Math.Min(maxQty, (int.MaxValue - money) / price);

                    offers.Add(new MainMenu.NativeTradeOffer
                    {
                        ItemId = id,
                        Name = info.Name,
                        Type = info.Type,
                        UnitPrice = price,
                        Owned = owned,
                        MaxQuantity = Math.Max(0, maxQty),
                        LimitedByMoney = maxQty < owned,
                        UsesCart = false,
                    });
                }

                int activeIndex = TradingManager.ResolveActiveOfferIndex(offers, selectedId, fallbackIndex);
                MainMenu.NativeTradeOffer active = activeIndex >= 0 ? offers[activeIndex] : null;
                int activeId = active?.ItemId ?? 0;
                int activeQty = active != null ? Math.Clamp(quantity, 1, Math.Max(1, active.MaxQuantity)) : 1;

                menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                {
                    Page = NativeMenuPage.Pawnshop,
                    ShopId = "pawnshop:sell",
                    ShopName = "新安当 · 出售物品",
                    Purchase = false,
                    Money = money,
                    CategoryIndex = category,
                    Categories = categories,
                    Offers = offers,
                    SelectedItemId = activeId,
                    Quantity = activeQty,
                    AllowsBargaining = false,
                    SelectCategory = nextCat => Sell(nextCat, selectedId: 0, quantity: 1),
                    SelectItem = id => Sell(category, id, quantity: 1, fallbackIndex: TradingManager.ResolveOfferIndex(offers, id, activeIndex)),
                    SetQuantity = qty => Sell(category, activeId, qty, fallbackIndex: activeIndex),
                    CommitSingle = (id, qty) =>
                    {
                        int previousIndex = TradingManager.ResolveOfferIndex(offers, id, activeIndex);
                        if (_items.TryGetValue(id, out GameItemInfo info) && CanSellItem(id, info))
                        {
                            int price = info.Price / 2;
                            int currentMoney = _inventory.GetTotalMoney();
                            int maxQty = _inventory.GetQuantity(id);
                            if (price > 0)
                                maxQty = Math.Min(maxQty, (int.MaxValue - currentMoney) / price);
                            int clamped = Math.Clamp(qty, 1, Math.Max(1, maxQty));
                            if (maxQty > 0 && _inventory.TryTrade(id, clamped, price, purchase: false))
                            {
                                TradingManager.DispatchTradeSuccessSfx();
                            }
                        }

                        Sell(category, id, quantity: 1, fallbackIndex: previousIndex);
                    },
                    Back = Home,
                });
            }

            menu.TryOpenServiceMenu(() =>
            {
                _state.Visible.Clear();
                if (_variables.Get(DividendVariable) > 0)
                {
                    int dividend = _rules.Dividend(_state);
                    if (_inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), dividend))
                    {
                        _state.LastDividend = dividend;
                        _variables.Set(DividendVariable, 0);

                        if (dividend > 0)
                            Pal3.Instance.Execute(new UIDisplayNoteCommand($"当铺分红 {dividend} 文"));
                    }
                }

                Home();
            }, waitForScript, page: NativeMenuPage.Pawnshop);
        }

        internal bool TryInvest(int amount)
        {
            if (amount <= 0 || amount > 500000 - _state.Investment || !_inventory.TrySpendMoney(amount))
                return false;
            int level = _state.Level;
            _state.Investment += amount;
            if (level != _state.Level)
            {
                _state.Stock.Clear();
                _state.Purchased.Clear();
                _state.Visible.Clear();
                // HS_Control::MakeData excludes antiques owned at upgrade time,
                // before any policy is selected or the player leaves the shop.
                for (int mode = 0; mode < Modes.Length; mode++)
                    EnsureStock(mode);
            }
            return true;
        }

        internal static bool CanSellItem(int id, GameItemInfo item) =>
            item.Price > 0 && item.Type is not (ItemType.None or ItemType.Plot) &&
            id is not (6603 or 6427 or (>= 6408 and <= 6413) or (>= 6119 and <= 6125));

        internal static bool IsAllowedStock(int id) => id is not (>= 6119 and <= 6125) &&
            id is not (>= 6408 and <= 6413) && id is not (6427 or 6001 or 6010 or 6021 or 6023 or 6025 or 6026);

        private void EnsureStock(int mode)
        {
            if (_state.Stock.ContainsKey(mode))
                return;
            var pools = new[]
            {
                _items.Where(pair => pair.Value.Type == ItemType.Healing && pair.Value.Price > 0).Select(pair => pair.Key).ToList(),
                _items.Where(pair => IsAllowedStock(pair.Key) && pair.Value.Price > 0 && pair.Value.Type is ItemType.Throwable or ItemType.Treasure).Select(pair => pair.Key).ToList(),
                _items.Where(pair => IsAllowedStock(pair.Key) && pair.Value.Type == ItemType.Antique && !_inventory.HaveItem(pair.Key)).Select(pair => pair.Key).ToList(),
            };
            int count = Math.Clamp((int)_rules.Get(_state.Level, "PropNum"), 0, 50);
            double resume = _rules.Proportion(_state.Level, mode, 0);
            double attack = (1 - resume) * _rules.Proportion(_state.Level, mode, 1);
            double antique = (1 - resume) * (1 - _rules.Proportion(_state.Level, mode, 1)) *
                _rules.Proportion(_state.Level, mode, 2);
            double total = resume + attack + antique;
            int[] quotas = new int[3];
            if (total > 0)
                for (int item = 0; item < count; item++)
                {
                    double value = UnityEngine.Random.value * total;
                    quotas[value < resume ? 0 : value < resume + attack ? 1 : 2]++;
                }
            var stock = new List<int>();
            for (int kind = 0; kind < 3; kind++)
            {
                int quota = Math.Min(quotas[kind], pools[kind].Count);
                for (int item = 0; item < quota; item++)
                {
                    int index = UnityEngine.Random.Range(0, pools[kind].Count);
                    stock.Add(pools[kind][index]);
                    pools[kind].RemoveAt(index);
                }
            }
            _state.Stock[mode] = stock;
            _state.Purchased[mode] = new HashSet<int>();
        }

        private void EnsureVisible()
        {
            if (_state.Visible.ContainsKey(_state.Manage))
                return;
            List<int> remaining = _state.Stock[_state.Manage].Where(id => !_state.Purchased[_state.Manage].Contains(id)).ToList();
            int minimum = (int)_rules.Get(_state.Level, "DisMinNum"), maximum = (int)_rules.Get(_state.Level, "DisMaxNum");
            int count = Math.Min(remaining.Count, maximum > minimum ? UnityEngine.Random.Range(minimum, maximum) : minimum);
            var visible = new List<int>();
            while (visible.Count < count)
            {
                int index = UnityEngine.Random.Range(0, remaining.Count);
                visible.Add(remaining[index]);
                remaining.RemoveAt(index);
            }
            _state.Visible[_state.Manage] = visible;
        }

        private static string Adjustment(int value) => new[] { "高", "中", "低" }[value];
    }
}
#endif
