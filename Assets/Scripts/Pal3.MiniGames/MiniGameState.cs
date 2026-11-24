// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public interface IMiniGameEconomy
    {
        int GetTotalMoney();

        int GetQuantity(int item);

        bool TryApplyInventoryChanges(IReadOnlyDictionary<int, long> changes, long moneyDelta = 0);

        void NotifyItemGranted(int item, int count);
    }

    public interface IMiniGameParty
    {
        int[] Members
        {
            get;
        }

        string GetName(int actor);

        int[] GetCurrentAttributes(int actor);

        int[] GetMaximumAttributes(int actor);

        void SetAttribute(int actor, int attribute, int value);

        void AddFavor(int actor, int amount);
    }

    // A session owns these values. No game services, commands, preferences or save slots.
    public sealed class MiniGameSandboxState : IMiniGameEconomy, IMiniGameParty
    {
        private readonly HashSet<int> _validItems;
        private readonly string[] _names;
        private readonly Dictionary<int, int> _items = new();
        private readonly Dictionary<int, int[]> _vitals = new();
        private readonly Dictionary<int, int> _favor = new();
        public readonly List<string> Journal = new();
        private int _money;

        public MiniGameSandboxState(IEnumerable<int> validItems, string[] names, int money = 500000, int health = 50)
        {
            if (money < 0 || health is < 0 or > 100 || names == null || names.Length == 0)
                throw new ArgumentOutOfRangeException(nameof(money));
            _validItems = new HashSet<int>(validItems);
            _names = (string[])names.Clone();
            _money = money;
            for (int actor = 0; actor < names.Length; actor++)
                _vitals[actor] = new[] { health, 50, 50 };
        }

        public int[] Members => Enumerable.Range(0, _names.Length).ToArray();

        public int GetTotalMoney() => _money;

        public int GetQuantity(int item) => _items.TryGetValue(item, out int quantity) ? quantity : 0;

        public IReadOnlyDictionary<int, int> Items => _items;

        public IReadOnlyDictionary<int, int> Favor => _favor;

        public bool TryApplyInventoryChanges(IReadOnlyDictionary<int, long> changes, long moneyDelta = 0)
        {
            if (changes == null || moneyDelta < -_money || moneyDelta > int.MaxValue - _money)
                return false;
            foreach (var change in changes)
                if (!_validItems.Contains(change.Key) || change.Value < -GetQuantity(change.Key) ||
                    change.Value > int.MaxValue - GetQuantity(change.Key))
                    return false;
            foreach (var change in changes)
            {
                int quantity = GetQuantity(change.Key) + (int)change.Value;
                if (quantity == 0)
                    _items.Remove(change.Key);
                else
                    _items[change.Key] = quantity;
            }
            _money += (int)moneyDelta;
            return true;
        }

        public void NotifyItemGranted(int item, int count) => Journal.Add($"Item {item} +{count}");

        public string GetName(int actor) => _names[actor];

        public int[] GetCurrentAttributes(int actor) => (int[])_vitals[actor].Clone();

        public int[] GetMaximumAttributes(int actor) => new[] { 100, 100, 100 };

        public void SetAttribute(int actor, int attribute, int value) => _vitals[actor][attribute] = Math.Clamp(value, 0, 100);

        public void AddFavor(int actor, int amount) => _favor[actor] = (_favor.TryGetValue(actor, out int value) ? value : 0) + amount;
    }
}
