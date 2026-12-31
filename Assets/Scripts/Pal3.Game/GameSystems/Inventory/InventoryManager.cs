// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Inventory
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Gdb;
    using Data;
    using Engine.Logging;
    using Engine.Services;

    public sealed class InventoryManager : IDisposable,
        ICommandExecutor<InventoryAddItemCommand>,
        ICommandExecutor<InventoryRemoveItemCommand>,
        ICommandExecutor<InventoryAddMoneyCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
#if PAL3
        // Original PAL3 UISoundDefine.h:11, scriptcmd.cpp:898 (cmd_AddItem), playermgr.cpp:2579 (AddMoney > 0),
        // and sceneobj.cpp:4288 (SceneObj::AddInventory).
        internal const string NativeItemObtainSfxName = "wa006";
#elif PAL3A
        // Original PAL3A (pal3a-virtual-image.bin 0x174fc0 -> 0x43e8b1 cmd_AddItem, 0x40e48c AddMoney > 0,
        // and 0x42c457/0x4332f8/0x4342fe SceneObj).
        internal const string NativeItemObtainSfxName = "wa006";
#endif

        private const int NativeStackLimit = 99;

        private readonly IDictionary<int, GameItemInfo> _gameItemInfos;
        private readonly IDictionary<int, int> _items = new Dictionary<int, int>();
        private readonly List<int> _itemOrder = new();

        private readonly Action<string> _notify;
        private readonly Func<int> _getFrameCount;
        private readonly Func<bool> _isScreenFadedOut;
        private int _money;
        private int _lastGainSfxFrame = int.MinValue;
        private bool _lastGainSfxOwnedByInventory;

        internal event Func<int, bool, bool> RemoveEquippedItems;

#if PAL3A
        internal event Action TradeCompleted;
#endif

        public InventoryManager(GameResourceProvider resourceProvider)
            : this(resourceProvider.GetGameItemInfos(),
                message => Pal3.Instance.Execute(new UIDisplayHeadMessageCommand(message)),
                null,
                null)
        {
        }

        internal InventoryManager(IDictionary<int, GameItemInfo> itemInfos, Action<string> notify = null)
            : this(itemInfos, notify, null, null)
        {
        }

        internal InventoryManager(
            IDictionary<int, GameItemInfo> itemInfos,
            Action<string> notify,
            Func<int> getFrameCount,
            Func<bool> isScreenFadedOut)
        {
            _gameItemInfos = itemInfos;
            _notify = notify;
            _getFrameCount = getFrameCount ?? (() => UnityEngine.Time.frameCount);
            _isScreenFadedOut = isScreenFadedOut ?? IsCurrentScreenFadedOut;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public override string ToString()
        {
            StringBuilder sb = new();

            sb.Append("----- Inventory info -----\n");
            sb.Append($"Total money: {_money}\n");

            foreach ((int id, int count) in _items.OrderBy(item => item.Key))
            {
                sb.Append($"{_gameItemInfos[id].Name}({id}) x {count} [{_gameItemInfos[id].Type}]\n");
            }

            return sb.ToString();
        }

        public bool HaveItem(int itemId) => GetQuantity(itemId) > 0;

        public int GetQuantity(int itemId) => _items.TryGetValue(itemId, out int count) ? count : 0;

        public int GetTotalMoney() => _money;

        public IEnumerable<KeyValuePair<int, int>> GetAllItems() => _items.OrderBy(item => item.Key);

        // Native bags append newly acquired stacks. Removing a stack must not leave a reusable slot.
        internal IEnumerable<KeyValuePair<int, int>> GetItemsInBagOrder() =>
            _itemOrder.Select(id => new KeyValuePair<int, int>(id, _items[id]));

        private void SetQuantity(int id, int quantity)
        {
            if (quantity == 0)
            {
                _items.Remove(id);
                _itemOrder.Remove(id);
                return;
            }

            if (!_items.ContainsKey(id))
                _itemOrder.Add(id);
            _items[id] = quantity;
        }

        public bool TryGetItemInfo(int itemId, out GameItemInfo item) => _gameItemInfos.TryGetValue(itemId, out item);

        internal void RestoreInventory(int money, Dictionary<int, int> items)
        {
            _money = money;
            _items.Clear();
            _itemOrder.Clear();
            foreach ((int id, int quantity) in items)
                SetQuantity(id, quantity);
        }

#if PAL3A
        // ReadFinish inserts a new row verbatim and caps only additions to an existing row.
        internal static int MergeInheritedQuantity(int current, int incoming) =>
            current == 0 ? incoming : (int)Math.Min(NativeStackLimit, (long)current + incoming);

        // ReadFinish adds to the starter bag without triggering pickup effects.
        internal void ApplyInheritance(int money, IReadOnlyDictionary<int, int> items)
        {
            _money = money;
            foreach ((int id, int count) in items)
                SetQuantity(id, MergeInheritedQuantity(GetQuantity(id), count));
        }
#endif

        // Apply PAL3's stack limit to medicine grants, including a bulk first
        // pickup. RestoreInventory preserves existing saves above the limit.
        internal int GetGrantCapacity(int itemId)
        {
#if PAL3
            if (_gameItemInfos.TryGetValue(itemId, out var item) && item.Type == Core.Contract.Enums.ItemType.Healing)
                return GetShopPurchaseCapacity(itemId);
#endif
            return int.MaxValue - GetQuantity(itemId);
        }

        internal bool TryAdd(int itemId, int count) => TryAdd(itemId, count, out _);

        private bool TryAdd(int itemId, int count, out int added)
        {
            added = 0;
            int current = GetQuantity(itemId);
            if (itemId <= 0 || count <= 0 || !_gameItemInfos.ContainsKey(itemId) ||
                count > int.MaxValue - current)
                return false;

            added = Math.Min(count, GetGrantCapacity(itemId));
            if (added == 0)
                return false;

            SetQuantity(itemId, current + added);
            return true;
        }

        internal bool TryTake(int itemId, int count)
        {
            int previous = GetQuantity(itemId);
            if (count <= 0 || count > previous)
                return false;

            SetQuantity(itemId, previous - count);
            return true;
        }

        internal bool TrySpendMoney(int amount)
        {
            if (amount < 0 || amount > _money)
                return false;

            _money -= amount;
            return true;
        }

        internal int GetShopPurchaseCapacity(int itemId)
        {
            return Math.Max(0, NativeStackLimit - GetQuantity(itemId));
        }

        internal bool TryTrade(int itemId, int quantity, int unitPrice, bool purchase)
        {
            if (quantity <= 0 || unitPrice < 0)
                return false;

            if (purchase && (unitPrice == 0 || quantity > GetShopPurchaseCapacity(itemId)))
                return false;

            long value = (long)quantity * unitPrice;
            var changes = new Dictionary<int, long> { [itemId] = purchase ? quantity : -quantity };
            return CommitTrade(changes, purchase ? -value : value);
        }

        internal bool TrySellOrder(IReadOnlyDictionary<int, int> order, long income)
        {
            if (order.Count == 0 || income < 0 || order.Values.Any(count => count <= 0))
                return false;
            return CommitTrade(order.ToDictionary(line => line.Key, line => -(long)line.Value), income);
        }

        private bool CommitTrade(IReadOnlyDictionary<int, long> changes, long value)
        {
            bool committed = TryApplyInventoryChanges(changes, value);
#if PAL3A
            if (committed)
                TradeCompleted?.Invoke();
#endif
            return committed;
        }

#if PAL3
        internal bool TryBuyShopOrder(IReadOnlyDictionary<int, int> items, long totalPrice) =>
            TryPrepareShopOrder(items, totalPrice, out var changes) && TryApplyInventoryChanges(changes, -totalPrice);

        internal bool TryPrepareShopOrder(IReadOnlyDictionary<int, int> items, long totalPrice, out Dictionary<int, long> changes)
        {
            changes = null;
            if (items.Count == 0 || totalPrice <= 0 || totalPrice > _money)
                return false;

            changes = new Dictionary<int, long>(items.Count);
            foreach ((int itemId, int quantity) in items)
            {
                if (quantity <= 0 || quantity > GetShopPurchaseCapacity(itemId))
                    return false;

                changes.Add(itemId, quantity);
            }

            return true;
        }
#endif

        // Each entry is the net change for one item. Validate the whole exchange before committing it.
        internal bool TryApplyInventoryChanges(IReadOnlyDictionary<int, long> changes, long moneyDelta = 0)
        {
            if (changes == null || moneyDelta < -_money || moneyDelta > int.MaxValue - _money)
                return false;

            foreach ((int itemId, long delta) in changes)
            {
                int current = GetQuantity(itemId);
                if (itemId <= 0 || !_gameItemInfos.ContainsKey(itemId) ||
                    delta < -current || delta > GetGrantCapacity(itemId))
                {
                    return false;
                }
            }

            foreach ((int itemId, long delta) in changes)
            {
                if (delta == 0)
                    continue;

                SetQuantity(itemId, GetQuantity(itemId) + (int)delta);
            }

            _money += (int)moneyDelta;
            return true;
        }

        internal static int[] GetScriptRewardCompanions(int itemId)
        {
            // Each award grants one companion item regardless of the primary stack size.
            return itemId switch
            {
#if PAL3
                6119 => new[] { 8146 },
                6120 => new[] { 8147 },
                6122 => new[] { 8149 },
                6123 => new[] { 8150, 6427 },
                6124 => new[] { 8151 },
                6125 => new[] { 8152 },
#elif PAL3A
                6119 => new[] { 8152 },
                6120 => new[] { 8153 },
                6121 => new[] { 8154 },
                6122 => new[] { 8155 },
                6123 => new[] { 8156, 6427 },
                6124 => new[] { 8157 },
                6646 => new[] { 8158 },
#endif
                _ => Array.Empty<int>()
            };
        }

        public void Execute(InventoryAddItemCommand command)
        {
            if (TryAdd(command.ItemId, command.Count, out int added))
                NotifyItemGranted(command.ItemId, added);
        }

        internal void NotifyItemGranted(int itemId, int count) =>
            NotifyItemGrantedCore(itemId, count, playSfx: true);

        internal void NotifyItemGrantedSilent(int itemId, int count) =>
            NotifyItemGrantedCore(itemId, count, playSfx: false);

        internal void RecordExternalGainSfxPlayed()
        {
            _lastGainSfxFrame = _getFrameCount();
            _lastGainSfxOwnedByInventory = false;
        }

        internal bool WasGainSfxDispatchedByInventoryThisFrame() =>
            _lastGainSfxOwnedByInventory && _lastGainSfxFrame == _getFrameCount();

        private void NotifyItemGrantedCore(int itemId, int count, bool playSfx)
        {
            string itemName = _gameItemInfos[itemId].Name;
            _notify?.Invoke($"得到{itemName}");
            if (playSfx)
            {
                TryDispatchGainSfx();
            }

            EngineLogger.LogWarning($"Add item: {itemName}({itemId}) count: {count}");
        }

        private void TryDispatchGainSfx()
        {
            if (_isScreenFadedOut())
            {
                return;
            }

            int frame = _getFrameCount();
            if (_lastGainSfxFrame == frame)
            {
                return;
            }

            _lastGainSfxFrame = frame;
            _lastGainSfxOwnedByInventory = true;
            var command = new PlaySfxCommand(NativeItemObtainSfxName, 1);
            foreach (ICommandExecutor<PlaySfxCommand> executor in
                CommandExecutorRegistry<ICommand>.Instance.GetRegisteredExecutors<PlaySfxCommand>().ToArray())
            {
                executor.Execute(command);
            }
        }

        private static bool IsCurrentScreenFadedOut() =>
            ServiceLocator.GetExisting<Camera.CameraManager>()?.IsScreenFadedOut == true;

        public void Execute(InventoryRemoveItemCommand command)
        {
            if (RemoveItem(command.ItemId))
                NotifyItemRemoved(command.ItemId);
        }

#if PAL3
        internal bool TryHandleScriptRemoval(int itemId)
        {
            int[] companions = GetScriptRewardCompanions(itemId);
            if (companions.Length == 0 || !_gameItemInfos.ContainsKey(itemId))
                return false;

            bool removed = RemoveItem(itemId);
            foreach (int companion in companions)
                removed |= TryTake(companion, 1) || RemoveEquippedItems?.Invoke(companion, false) == true;

            if (removed)
                NotifyItemRemoved(itemId);
            return true;
        }
#endif

        private bool RemoveItem(int itemId)
        {
            bool removedFromBag = TryTake(itemId, 1);
            bool removedEquipment = RemoveEquippedItems?.Invoke(itemId, true) == true;
            return removedFromBag || removedEquipment;
        }

        internal void NotifyItemRemoved(int itemId, int count = 1)
        {
            string itemName = _gameItemInfos[itemId].Name;
            _notify?.Invoke(count == 1 ? $"失去{itemName}" : $"失去{itemName} × {count}");
            EngineLogger.LogWarning($"Remove item: {itemName}({itemId}) count: {count}");
        }

        public void Execute(InventoryAddMoneyCommand command)
        {
            int previous = _money;
            _money = (int)Math.Clamp((long)_money + command.ChangeAmount, 0, int.MaxValue);
            int delta = _money - previous;
            if (delta != 0)
            {
                string message = delta > 0 ? $"得到{delta}文钱" :
                    _money == 0 ? "失去全部文钱" : $"失去{-delta}文钱";
                _notify?.Invoke(message);
                if (delta > 0)
                {
                    TryDispatchGainSfx();
                }
            }

            EngineLogger.LogWarning($"Add money: {command.ChangeAmount} current total: {_money}");
        }

        public void Execute(ResetGameStateCommand command)
        {
            _items.Clear();
            _itemOrder.Clear();
            _money = 0;
            _lastGainSfxFrame = int.MinValue;
            _lastGainSfxOwnedByInventory = false;
        }
    }
}
