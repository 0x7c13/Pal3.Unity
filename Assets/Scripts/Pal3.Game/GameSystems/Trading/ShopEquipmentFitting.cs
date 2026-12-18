// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Trading
{
    using System.Collections.Generic;
    using System.Linq;
    using Inventory;
    using Team;

    // Trial items belong to a single shopping basket. Nothing in a preview enters the save.
    internal sealed class ShopEquipmentFitting
    {
        private readonly Dictionary<int, int> _quantities = new();
        private readonly List<(int ActorId, EquipmentSlot Slot, int ItemId)> _assignments = new();
        private PlayerProgressManager _progress;

        internal int AssignedCount(int itemId) => _assignments.Count(entry => entry.ItemId == itemId);

        internal int FittedItem(int actorId, EquipmentSlot slot) =>
            _assignments.FirstOrDefault(entry => entry.ActorId == actorId && entry.Slot == slot).ItemId;

        internal int[] PreviewDeltas(int actorId, EquipmentSlot slot, int itemId) =>
            _assignments.Any(entry => entry.ActorId == actorId)
                ? _progress.PreviewFittedEquipmentDeltas(actorId, slot, itemId, _assignments)
                : null;

        internal bool Contains(int itemId) => _quantities.ContainsKey(itemId);

        internal bool HasSpare(int itemId) => AssignedCount(itemId) < _quantities.GetValueOrDefault(itemId);

        internal void SetQuantity(int itemId, int quantity)
        {
            if (quantity <= 0)
                _quantities.Remove(itemId);
            else
                _quantities[itemId] = quantity;

            // Retain the earliest fittings when the buyer reduces a line.
            int kept = 0;
            _assignments.RemoveAll(entry => entry.ItemId == itemId && ++kept > quantity);
        }

        internal bool TryToggle(PlayerProgressManager progress, int actorId, EquipmentSlot slot, int itemId)
        {
            if (_assignments.Count > 0 && _progress != progress || !progress.CanTryOn(actorId, slot, itemId))
                return false;

            int index = _assignments.FindIndex(entry => entry.ActorId == actorId && entry.Slot == slot);
            if (index >= 0 && _assignments[index].ItemId == itemId)
            {
                _assignments.RemoveAt(index);
                return true;
            }

            if (!HasSpare(itemId))
                return false;

            if (index >= 0)
                _assignments.RemoveAt(index);
            _progress = progress;
            _assignments.Add((actorId, slot, itemId));
            return true;
        }

        // Check returned gear before a negotiation can consume a roll or patience.
        internal bool CanReturnEquipment(InventoryManager inventory)
        {
            if (_assignments.Count == 0)
                return true;

            var returns = new Dictionary<int, int>();
            foreach (var (actor, slot, item) in _assignments)
            {
                if (!_progress.CanTryOn(actor, slot, item))
                    return false;
                int previous = _progress.GetEquipment(actor, slot);
                if (previous > 0)
                    returns[previous] = returns.GetValueOrDefault(previous) + 1;
            }

            return returns.All(pair => pair.Value + _quantities.GetValueOrDefault(pair.Key)
                - AssignedCount(pair.Key) <= inventory.GetShopPurchaseCapacity(pair.Key));
        }

        internal bool TryBuy(InventoryManager inventory, IReadOnlyDictionary<int, int> order, long amount)
        {
            bool purchased = _assignments.Count == 0
                ? inventory.TryBuyShopOrder(order, amount)
                : _progress.TryBuyFittedShopOrder(inventory, order, amount, _assignments);
            if (purchased)
                Clear();
            return purchased;
        }

        internal void Clear()
        {
            _assignments.Clear();
            _quantities.Clear();
            _progress = null;
        }
    }
}
#endif
