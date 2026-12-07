// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Command.Extensions
{
    using Core.Command;

    [AvailableInConsole]
    public sealed class InventoryGrantEquipmentCommand : ICommand
    {
        public InventoryGrantEquipmentCommand(int itemId, int count, int actorId, int slot)
        {
            ItemId = itemId;
            Count = count;
            ActorId = actorId;
            Slot = slot;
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
    }
}
