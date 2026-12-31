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
    using Inventory;
    using Script;
    using Trading;
    using UI;

    internal sealed partial class PawnshopManager : IDisposable,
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
            if (!Scene.ScenePatch.For(command.NewSceneInfo).RefreshAntiques)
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
            ShowPawnshop(command.ScriptId, waitForScript: true);
        }

        internal void OpenCurrentView() => ShowPawnshop(_lastEntryScript, waitForScript: false);

        private int BeginVisit()
        {
            _state.Visible.Clear();
            if (_variables.Get(DividendVariable) <= 0)
                return 0;

            int dividend = _rules.Dividend(_state);
            if (!_inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), dividend))
                return 0;

            _state.LastDividend = dividend;
            _variables.Set(DividendVariable, 0);
            return dividend;
        }

        private int[] AvailableStock()
        {
            // Old saves can omit policies that the player never opened.
            EnsureStock(_state.Manage);
            EnsureVisible();
            HashSet<int> purchased = _state.Purchased[_state.Manage];
            return _state.Visible[_state.Manage].Where(id => !purchased.Contains(id)).ToArray();
        }

        private int StockPrice(int id) =>
            Math.Max(0, (int)(_items[id].Price * _rules.Get(_state.Level, "BuyDiscount")));

        private bool TryBuyStock(int id)
        {
            HashSet<int> purchased = _state.Purchased[_state.Manage];
            if (!IsAllowedStock(id) || purchased.Contains(id) || !_inventory.TryTrade(id, 1, StockPrice(id), purchase: true))
                return false;

            purchased.Add(id);
            return true;
        }

        private bool TrySell(int id, int quantity)
        {
            if (!_items.TryGetValue(id, out GameItemInfo info) || !CanSellItem(id, info))
                return false;

            int price = info.Price / 2;
            int maximum = TradingManager.ComputeSingleMax(false, price, _inventory.GetTotalMoney(), _inventory.GetQuantity(id));
            return maximum > 0 && _inventory.TryTrade(id, Math.Clamp(quantity, 1, maximum), price, purchase: false);
        }

        internal bool TryInvest(int amount)
        {
            if (amount <= 0 || amount > PawnshopState.MaximumInvestment - _state.Investment || !_inventory.TrySpendMoney(amount))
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
                for (int mode = 0; mode < PawnshopRules.ModeCount; mode++)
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
    }
}
#endif
