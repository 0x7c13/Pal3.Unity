// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Command.Extensions
{
    using System;
    using Core.Command;

    [AvailableInConsole]
    public sealed class InventoryGrantRewardCommand : ICommand
    {
        public InventoryGrantRewardCommand(int itemId, int count, int actorId, int slot, int[] linkedChanges)
        {
            ItemId = itemId;
            Count = count;
            ActorId = actorId;
            Slot = slot;
            LinkedChanges = linkedChanges == null ? Array.Empty<int>() : (int[])linkedChanges.Clone();
        }

        public int ItemId
        {
            get;
        }

        public int Count
        {
            get;
        }

        public int ActorId
        {
            get;
        }

        public int Slot
        {
            get;
        }

        internal bool SuppressPrimaryNotification
        {
            get; set;
        }

        // Alternating item IDs and signed changes to the number of copies in the bag.
        public int[] LinkedChanges
        {
            get;
        }
    }
}
