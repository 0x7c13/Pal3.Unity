// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;

    internal sealed class InventoryMenu
    {
        internal string[] Categories;
        internal string Sort;
        internal Func<int, List<BagItem>> List;
        internal Func<string> SortNext;
        internal Func<int, ItemDetail> Describe;
        internal Action<int, int> Special;
        internal Action<int, int> Craft;
    }

    internal sealed class BagItem
    {
        internal int Id;
        internal int Quantity;
        internal string Name;
    }

    internal enum ItemAction
    {
        Inspect, Single, Party, Special
    }

    internal sealed class ItemDetail
    {
        internal int Price;
        internal string Description;
        internal string Effect;
        internal int VitalTextLength;
        internal string Scope;
        internal string ActionLabel;
        internal ItemAction Action;
        internal bool Permanent;
        internal bool Usable;
        internal int[] Vitals;
        internal (bool Enabled, int[] After)[] Targets;
    }
}
