// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Team;

    public sealed partial class MainMenu
    {
        private InventorySortMode _equipSort = InventorySortMode.Default;

        private List<KeyValuePair<int, int>> CollectEquipmentCandidates(EquipmentSlot slot)
        {
            // Original PAL3 MainEquipUI::FillEquipList (mainequipui.cpp:1716-1959) builds the full
            // TypeArrayBuild list for the active slot category and greys out items where user[Role] is false.
            return _inventory.GetItemsInBagOrder()
                .Where(pair => pair.Value > 0 &&
                    _inventory.TryGetItemInfo(pair.Key, out GameItemInfo item) &&
                    ItemDetails.MatchesEquipmentSlot(slot, item))
                .ToList();
        }

        private static int EquipmentAttributeScore(int[] stats) =>
            stats[3] * 3 + stats[4] * 3 + stats[5] * 2 + stats[6] * 2 +
            stats[7] + stats[8] + stats[9] + stats[10] + stats[11];

        private int UnavailableEquipmentScore(int itemId)
        {
            if (!_inventory.TryGetItemInfo(itemId, out GameItemInfo item) || item.AttributeImpacts == null)
            {
                return 0;
            }

            int GetImpact(ActorAttributeType type) =>
                item.AttributeImpacts.TryGetValue(type, out AttributeImpact impact) ? impact.Value : 0;

            return GetImpact(ActorAttributeType.Attack) * 3 + GetImpact(ActorAttributeType.Defense) * 3 +
                GetImpact(ActorAttributeType.Speed) * 2 + GetImpact(ActorAttributeType.Luck) * 2 +
                GetImpact(ActorAttributeType.Water) + GetImpact(ActorAttributeType.Fire) +
                GetImpact(ActorAttributeType.Wind) + GetImpact(ActorAttributeType.Thunder) +
                GetImpact(ActorAttributeType.Earth);
        }

        private int[] GetEquipmentComparisonBaseline(int actorId)
        {
            // Compare vital caps and the currently displayed non-vital attributes.
            int[] current = _progress.GetCurrentAttributes(actorId);
            Array.Copy(_progress.GetMaximumAttributes(actorId), current, 3);
            return current;
        }

        private int[] ComputeEquipmentDeltas(int actorId, EquipmentSlot slot, int candidateItemId, int[] baseline = null)
        {
            if (_progress.GetEquipment(actorId, slot) == candidateItemId)
            {
                return new int[12];
            }

            return EquipmentDelta(_progress.PreviewEquipmentMaximumAttributes(actorId, slot, candidateItemId),
                baseline ?? GetEquipmentComparisonBaseline(actorId));
        }

        private static int[] EquipmentDelta(int[] deltas, int[] baseline)
        {
            for (int i = 0; i < deltas.Length; i++)
            {
                deltas[i] -= baseline[i];
            }

            return deltas;
        }

        // A few original GDB stat lines disagree with their equipment effects.
        // Limit corrections to the affected variant and the original text.
        private string FormatEquipmentAttributes(int[] values, int[] baseline = null, int count = 12)
        {
            string names = T("精气神武防速运水火风雷土", "精氣神武防速運水火風雷土");
            var sb = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                int delta = values[i] - (baseline?[i] ?? 0);
                if (delta != 0)
                {
                    sb.Append($"{names[i]}{delta:+0;-0} ");
                }
            }

            return sb.ToString().TrimEnd();
        }
    }
}
