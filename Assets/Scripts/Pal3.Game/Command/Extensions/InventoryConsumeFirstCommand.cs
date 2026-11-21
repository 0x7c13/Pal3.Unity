// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Command.Extensions
{
    using System;
    using Core.Command;

    [AvailableInConsole]
    public sealed class InventoryConsumeFirstCommand : ICommand
    {
        public InventoryConsumeFirstCommand(ushort variable, int[] itemIds)
        {
            Variable = variable;
            ItemIds = itemIds == null ? Array.Empty<int>() : (int[])itemIds.Clone();
        }

        public ushort Variable
        {
            get;
        }

        public int[] ItemIds
        {
            get;
        }
    }
}
