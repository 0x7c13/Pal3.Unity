// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using GameSystems.Inventory;

    internal static partial class OriginalSaveImporter
    {
        internal static NewGameInheritance ReadCompletionInheritance(byte[] bytes)
        {
            try
            {
                return ReadCompletionInheritanceCore(bytes);
            }
            catch (Exception exception) when (exception is ArgumentException or OverflowException)
            {
                throw new InvalidDataException("Truncated or overflowing original completion data.", exception);
            }
        }

        private static NewGameInheritance ReadCompletionInheritanceCore(byte[] bytes)
        {
            if (bytes == null || bytes.Length > SaveSlotStore.MaximumFileBytes)
                throw new InvalidDataException("Invalid original completion archive size.");
            ReadOnlySpan<byte> file = bytes;
            if (file.Length < HeaderSize || !HasArchiveSignature(file) || file[4] != 1 ||
                Int32(file, HeaderOffsets) != HeaderSize || Int32(file, HeaderOffsets + 4) != HeaderSize + LocaleSize)
                throw new InvalidDataException("Not a supported PAL3A completion archive.");

            int players = Int32(file, HeaderOffsets + 4);
            int misc = Int32(file, HeaderOffsets + 20);
            if (misc < players + InventoryOffset + 4 || misc > file.Length - (TitleExtraOffset + 0x80))
                throw new InvalidDataException("Invalid original completion section offsets.");

            // Native partial loading discards old player/equipment/team/recipe
            // records and reads the bag/catalogue, not the old scene or NPCs.
            ReadOnlySpan<byte> inventory = file.Slice(players + InventoryOffset, misc - players - InventoryOffset);
            int count = ReadCount(ref inventory, 12);
            var items = new Dictionary<int, int>();
            for (int i = 0; i < count; i++, inventory = inventory[12..])
            {
                int id = Int32(inventory, 0);
                int quantity = Int32(inventory, 4);
                if (id <= 0 || quantity <= 0)
                    throw new InvalidDataException("Invalid original completion inventory.");
                items[id] = InventoryManager.MergeInheritedQuantity(items.GetValueOrDefault(id), quantity);
            }
            // The bag's own money is consumed, then native partial loading
            // explicitly replaces it using the completion header's +98 value.
            Int32(inventory, 0);
            inventory = inventory[4..];
            var result = new NewGameInheritance
            {
                Items = items,
                Money = Int32(file, 0x98),
                PlayTimeSeconds = Float64(file, HeaderPlayTimeOffset),
                DefeatedMonsters = ReadOriginalMonsterCatalogue(ref inventory),
                // Partial loading stops after extra80; the following fixed96,
                // minimap and scene data are deliberately not required or used.
                Titles = ReadOriginalTitleProgress(file[misc..], TitleExtraOffset + 0x80),
            };
            if (!result.IsValid())
                throw new InvalidDataException("Invalid original completion inheritance fields.");
            return result;
        }
    }
}
#endif
