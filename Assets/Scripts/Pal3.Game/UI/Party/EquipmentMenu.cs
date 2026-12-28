// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;
    using GameSystems.Team;

    internal sealed class EquipmentMenu
    {
        internal Func<EquipmentSlot, EquipmentOptions> Read;
        internal Func<EquipmentSlot, int, bool> Equip;
        internal Func<int> Fill;
    }

    internal sealed class EquipmentOptions
    {
        internal Action SortNext;
        internal string Sort;
        internal bool ShowPrice;
        internal int[] Baseline;
        internal int[] RemoveDelta;
        internal readonly GearItem[] Worn = new GearItem[6];
        internal readonly List<GearItem> Candidates = new();
    }

    internal sealed class GearItem
    {
        internal int Id;
        internal string Name;
        internal string Description;
        internal string Summary;
        internal string Special;
        internal int Price;
        internal int Quantity;
        internal bool Unavailable;
        internal int[] Delta;
        internal float Tilt;
    }
}
