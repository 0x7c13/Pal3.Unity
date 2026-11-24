// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Inventory;

    internal sealed class CraftingRecipe
    {
        internal int Id;
        internal int Product;
        internal int Actor = -1;
        internal int Favor;
        internal int Blueprint;
        internal Dictionary<int, int> Materials = new();
    }

    internal static class CraftingRules
    {
        internal static readonly int[] MedicineIds = { 6202, 6204, 6210, 6206, 6223, 6230, 6224, 6208 };
        private static readonly int[][] MedicineMaterials =
        {
            new[] { 6201, 6201 }, new[] { 6203, 6203 }, new[] { 6204, 6208 }, new[] { 6205, 6205 },
            new[] { 6214, 6215 }, new[] { 6216, 6219, 6224 }, new[] { 6217, 6218 }, new[] { 6206, 6206, 6206 },
        };

        private static readonly int[,] InitialChance =
        {
            { 60, 80, 40, 40, 40 }, { 40, 20, 20, 40, 40 }, { 5, 20, 5, 10, 5 }, { 40, 40, 80, 60, 40 },
            { 20, 10, 10, 40, 20 }, { 90, 100, 90, 90, 90 }, { 20, 10, 10, 20, 40 }, { 5, 5, 20, 10, 5 },
        };

        internal static int SuccessChance(int actor, int product, int practice)
        {
            int index = Array.IndexOf(MedicineIds, product);
            return actor is >= 0 and < 5 && index >= 0 ? Math.Min(100, InitialChance[index, actor] + practice) : 0;
        }

        internal static CraftingRecipe Medicine(int product)
        {
            int index = Array.IndexOf(MedicineIds, product);
            return index < 0 ? null : new CraftingRecipe
            {
                Id = product,
                Product = product,
                Materials = MedicineMaterials[index].GroupBy(id => id).ToDictionary(group => group.Key, group => group.Count()),
            };
        }

        internal static IEnumerable<CraftingRecipe> ReadRecipes(IDictionary<int, GameItemInfo> items)
        {
            foreach ((int id, GameItemInfo item) in items)
            {
#if PAL3
                if (item.Type != ItemType.Corpse || item.OreId == 0 || item.ProductId == 0)
                    continue;
                var recipe = new CraftingRecipe
                {
                    Id = id,
                    Product = checked((int)item.ProductId),
                    Materials = new Dictionary<int, int> { [id] = 1, [checked((int)item.OreId)] = 1 },
                };
#elif PAL3A
                if (item.Type != ItemType.Blueprint || item.MaterialId == 0 || item.ProductId == 0 ||
                    (int)item.CreatorActorId is < 0 or >= 5)
                    continue;
                var recipe = new CraftingRecipe
                {
                    Id = id,
                    Product = checked((int)item.ProductId),
                    Blueprint = id,
                    Actor = (int)item.CreatorActorId,
                    Favor = checked((int)item.RequiredFavorValue),
                    Materials = new Dictionary<int, int> { [checked((int)item.MaterialId)] = 1 },
                };
#endif
                if (items.ContainsKey(recipe.Product) && recipe.Materials.Keys.All(items.ContainsKey))
                    yield return recipe;
            }
        }

        internal static bool HasMaterials(InventoryManager inventory, CraftingRecipe recipe) =>
            recipe != null && recipe.Materials.All(item => inventory.GetQuantity(item.Key) >= item.Value);

        internal static bool TryCraft(InventoryManager inventory, CraftingRecipe recipe, bool success)
        {
            if (!HasMaterials(inventory, recipe))
                return false;
            var changes = recipe.Materials.ToDictionary(item => item.Key, item => -(long)item.Value);
            if (success)
                changes[recipe.Product] = changes.GetValueOrDefault(recipe.Product) + 1;
            return inventory.TryApplyInventoryChanges(changes);
        }
    }
}
