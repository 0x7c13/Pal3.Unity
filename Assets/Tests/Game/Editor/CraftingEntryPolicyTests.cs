// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Constants;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Gdb;
    using Core.FileSystem;
    using GameSystems.Battle;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;

    public sealed class CraftingEntryPolicyTests
    {
#if PAL3
        [Test]
        public void MedicineUsesNativeFloatStepsAndOnlyUpdatesOnCommittedAttempts()
        {
            var items = new Dictionary<int, GameItemInfo>
            {
                [6201] = new() { Id = 6201, Type = ItemType.Healing },
                [6202] = new() { Id = 6202, Type = ItemType.Healing },
            };
            TeamManager team = TestTeam.Create(0);
            using var inventory = new InventoryManager(items);
            using var favor = new FavorManager();
            using var actors = CreateProgress(items, team, inventory);
            using var crafting = new CraftingManager(items, inventory, actors, team, favor);
            var state = new SpecialGameplayState { Compose = new() { [0] = new() { [6202] = 30 } } };
            var medicine = CraftingRules.Medicine(6202);
            medicine.Actor = 0;
            crafting.Restore(state);
            Assert.That((int)(state.MedicineRate(0, 6202) * 100f), Is.EqualTo(89));
            Assert.That(crafting.TryCraftForEntry(medicine, false, () => 0, out _, out _), Is.False);
            Assert.That(crafting.Capture().Compose[0][6202], Is.EqualTo(30));

            Assert.That(inventory.TryAdd(6201, 22), Is.True);
            Assert.That(inventory.TryAdd(6202, 99), Is.True);
            Assert.That(crafting.CanCraft(medicine, false), Is.False);
            Assert.That(crafting.TryCraftForEntry(medicine, false, () => throw new System.InvalidOperationException("Unexpected roll"),
                out _, out string reason), Is.False);
            Assert.That(reason, Does.Contain("上限"));
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(22));
            Assert.That(crafting.Capture().Compose[0][6202], Is.EqualTo(30));
            Assert.That(inventory.TryTake(6202, 1), Is.True);
            Assert.That(crafting.CanCraft(medicine, false), Is.True);
            Assert.That(inventory.TryTake(6202, 98), Is.True);

            for (int attempt = 1; attempt <= 11; attempt++)
            {
                int roll = attempt == 1 ? 90 : 99;
                Assert.That(crafting.TryCraftForEntry(medicine, false, () => roll, out bool success, out _), Is.True);
                Assert.That(success, Is.EqualTo(attempt == 11));
                var snapshot = crafting.Capture();
                if (attempt == 10)
                {
                    Assert.That(snapshot.MedicineRate(0, 6202), Is.LessThan(1f));
                    Assert.That(snapshot.MedicineRateOverrides, Is.Not.Null);
                }
                crafting.Restore(Newtonsoft.Json.JsonConvert.DeserializeObject<SpecialGameplayState>(
                    Newtonsoft.Json.JsonConvert.SerializeObject(snapshot)));
            }
            Assert.That(inventory.GetQuantity(6202), Is.EqualTo(1));
            Assert.That(crafting.Capture().MedicineRate(0, 6202), Is.EqualTo(1f));
            Assert.That(crafting.Capture().MedicineRateOverrides, Is.Null);
        }

        [Test]
        public void MedicineOverridesAreValidatedCopiedAndClearedIndependently()
        {
            var state = new SpecialGameplayState();
            state.SetMedicineRate(0, 6202, 0.735f);
            Assert.That(state.IsValid(), Is.True);
            var copy = state.Copy();
            copy.ClearMedicineRate(0, 6202);
            Assert.That(copy.MedicineRate(0, 6202), Is.EqualTo(0.6f));
            Assert.That(state.MedicineRate(0, 6202), Is.EqualTo(0.735f));
            state.SetMedicineRate(0, 6202, float.NaN);
            Assert.That(state.IsValid(), Is.False);
            state.SetMedicineRate(0, 6202, 1.1f);
            Assert.That(state.IsValid(), Is.False);
        }

        [Test]
        public void PortableCraftingAndNpcSmeltingEnforceSeparateRecipePoolsAndConserveInventory()
        {
            var items = new Dictionary<int, GameItemInfo>
            {
                [6201] = new() { Id = 6201, Name = "止血草", Type = ItemType.Healing },
                [6202] = new() { Id = 6202, Name = "金创药", Type = ItemType.Healing },
                [6203] = new() { Id = 6203, Name = "鼠儿果", Type = ItemType.Healing },
                [6204] = new() { Id = 6204, Name = "还神丹", Type = ItemType.Healing },
                [6501] = new()
                {
                    Id = 6501,
                    Name = "魔鸟翼",
                    Type = ItemType.Corpse,
                    OreId = 6551,
                    ProductId = 82101,
                },
                [6551] = new() { Id = 6551, Name = "火烷", Type = ItemType.Ore },
                [82101] = new() { Id = 82101, Name = "测试神兵", Type = ItemType.Weapon },
            };

            TeamManager team = TestTeam.Create(0);
            using var inventory = new InventoryManager(items);
            using var favor = new FavorManager();
            using var actors = CreateProgress(items, team, inventory);
            using var crafting = new CraftingManager(items, inventory, actors, team, favor);

            crafting.Restore(new SpecialGameplayState
            {
                Compose = new Dictionary<int, Dictionary<int, int>>
                {
                    [0] = new Dictionary<int, int> { [6202] = 3 },
                },
            });

            inventory.TryAdd(6201, 4);
            inventory.TryAdd(6203, 2);
            inventory.TryAdd(6501, 2);
            inventory.TryAdd(6551, 2);

            CraftingRecipe[] portableRecipes = crafting.GetRecipesForEntry(isSmeltingEntry: false);
            CraftingRecipe[] smeltingRecipes = crafting.GetRecipesForEntry(isSmeltingEntry: true);

            Assert.That(portableRecipes.Select(recipe => recipe.Product), Is.EqualTo(new[] { 6202 }));
            Assert.That(portableRecipes.All(recipe => recipe.Actor == 0), Is.True);
            Assert.That(smeltingRecipes.Select(recipe => recipe.Product), Is.EqualTo(new[] { 82101 }));
            Assert.That(smeltingRecipes.All(recipe => recipe.Actor < 0), Is.True);

            CraftingRecipe medicine = portableRecipes[0];
            CraftingRecipe smelting = smeltingRecipes[0];
            CraftingRecipe unlearned = CraftingRules.Medicine(6204);
            unlearned.Actor = 0;

            // Portable entry must reject smelting recipes and unlearned medicine without touching inventory.
            Assert.That(crafting.IsRecipeAllowedForEntry(smelting, isSmeltingEntry: false), Is.False);
            Assert.That(crafting.TryCraftForEntry(smelting, isSmeltingEntry: false, () => 0, out bool smeltPortableOk, out _), Is.False);
            Assert.That(smeltPortableOk, Is.False);
            Assert.That(inventory.GetQuantity(6501), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(6551), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(82101), Is.Zero);

            Assert.That(crafting.TryCraftForEntry(unlearned, isSmeltingEntry: false, () => 0, out _, out _), Is.False);
            Assert.That(inventory.GetQuantity(6203), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(6204), Is.Zero);

            // NPC smelting entry must reject medicine recipes without consuming herbs or changing practice.
            Assert.That(crafting.IsRecipeAllowedForEntry(medicine, isSmeltingEntry: true), Is.False);
            Assert.That(crafting.TryCraftForEntry(medicine, isSmeltingEntry: true, () => 0, out bool medSmeltOk, out _), Is.False);
            Assert.That(medSmeltOk, Is.False);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(4));
            Assert.That(inventory.GetQuantity(6202), Is.Zero);
            Assert.That(crafting.Capture().Compose[0][6202], Is.EqualTo(3));

            // Legitimate NPC smelting commits atomically.
            Assert.That(crafting.TryCraftForEntry(smelting, isSmeltingEntry: true, () => 0, out bool smeltOk, out string smeltFeedback), Is.True);
            Assert.That(smeltOk, Is.True);
            Assert.That(smeltFeedback, Does.Contain("冶炼成功"));
            Assert.That(inventory.GetQuantity(6501), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(6551), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(82101), Is.EqualTo(1));

            // Legitimate portable medicine: failed roll consumes materials and raises practice; successful roll grants product.
            Assert.That(crafting.TryCraftForEntry(medicine, isSmeltingEntry: false, () => 99, out bool medFailOk, out _), Is.True);
            Assert.That(medFailOk, Is.False);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(6202), Is.Zero);
            Assert.That(crafting.Capture().Compose[0][6202], Is.EqualTo(4));

            Assert.That(crafting.TryCraftForEntry(medicine, isSmeltingEntry: false, () => 0, out bool medPassOk, out _), Is.True);
            Assert.That(medPassOk, Is.True);
            Assert.That(inventory.GetQuantity(6201), Is.Zero);
            Assert.That(inventory.GetQuantity(6202), Is.EqualTo(1));
            Assert.That(crafting.Capture().Compose[0][6202], Is.EqualTo(5));
        }

        [Test, Category("LocalGameData")]
        public void RealPal3DatabaseSeparatesAllTwentySevenSmeltingRecipesFromPortableMedicine()
        {
            CpkFileSystem files = OpenData();
            using var input = new SafeBinaryReader(files.ReadAllBytes(
                FileConstants.CombatDataFolderVirtualPath + GameConstants.AppName + "_Softstar.gdb"));
            GdbFile database = new GdbFileReader().Read(input, 936);

            TeamManager team = TestTeam.Create(0);
            using var inventory = new InventoryManager(database.GameItemInfos);
            using var favor = new FavorManager();
            using var actors = new PlayerProgressManager(database.CombatActorInfos, database.GameItemInfos, team, inventory, database.SkillInfos);
            using var crafting = new CraftingManager(database.GameItemInfos, inventory, actors, team, favor);

            crafting.Restore(new SpecialGameplayState
            {
                Compose = new Dictionary<int, Dictionary<int, int>>
                {
                    [0] = new Dictionary<int, int> { [6202] = 0 },
                },
            });

            CraftingRecipe[] smelting = crafting.GetRecipesForEntry(isSmeltingEntry: true);
            CraftingRecipe[] portable = crafting.GetRecipesForEntry(isSmeltingEntry: false);

            Assert.That(smelting.Length, Is.EqualTo(27));
            Assert.That(smelting.All(recipe => recipe.Actor < 0 && recipe.Blueprint == 0), Is.True);
            Assert.That(portable.Select(recipe => recipe.Product), Is.EqualTo(new[] { 6202 }));
            Assert.That(smelting.All(recipe => !crafting.IsRecipeAllowedForEntry(recipe, isSmeltingEntry: false)), Is.True);
            Assert.That(crafting.IsRecipeAllowedForEntry(portable[0], isSmeltingEntry: true), Is.False);
        }
#elif PAL3A
        [Test]
        public void Pal3ACraftingRejectsSmeltingEntryAndAllowsKnownBlueprintsInPortableEntry()
        {
            var items = new Dictionary<int, GameItemInfo>
            {
                [6301] = new()
                {
                    Id = 6301,
                    Name = "测试图谱",
                    Type = ItemType.Blueprint,
                    CreatorActorId = PlayerActorId.WenHui,
                    MaterialId = 6201,
                    ProductId = 82101,
                    RequiredFavorValue = 0,
                },
                [6201] = new() { Id = 6201, Name = "测试材料", Type = ItemType.Healing },
                [82101] = new() { Id = 82101, Name = "测试成品", Type = ItemType.Weapon },
            };

            TeamManager team = TestTeam.Create(0);
            using var inventory = new InventoryManager(items);
            using var favor = new FavorManager();
            using var actors = CreateProgress(items, team, inventory);
            using var variables = new Script.UserVariableManager();
            variables.Set(ScriptConstants.MainStoryVariableId, CraftingManager.CraftingUnlockStage);
            using var crafting = new CraftingManager(items, inventory, actors, team, favor, variables);

            inventory.TryAdd(6201, 2);
            Assert.That(crafting.GetRecipesForEntry(isSmeltingEntry: true), Is.Empty);
            CraftingRecipe[] portable = crafting.GetRecipesForEntry(isSmeltingEntry: false);
            Assert.That(portable.Select(recipe => recipe.Blueprint), Is.EqualTo(new[] { 6301 }),
                "The missing blueprint must appear in the catalogue.");
            team.AddActor(PlayerActorId.WenHui);
            Assert.That(crafting.CanCraft(portable[0], false), Is.False, "The maker has not learned the recipe.");
            team.RemoveActor(PlayerActorId.WenHui);

            crafting.Restore(new SpecialGameplayState
            {
                KnownBlueprints = new HashSet<int> { 6301 },
            });
            Assert.That(crafting.CanCraft(portable[0], false), Is.False, "The maker is away.");
            team.AddActor(PlayerActorId.WenHui);
            Assert.That(crafting.CanCraft(portable[0], false), Is.True);

            Assert.That(crafting.TryCraftForEntry(portable[0], isSmeltingEntry: true, () => 0, out _, out _), Is.False);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(82101), Is.Zero);

            Assert.That(crafting.TryCraftForEntry(portable[0], isSmeltingEntry: false, () => 0, out bool ok, out _), Is.True);
            Assert.That(ok, Is.True);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(82101), Is.EqualTo(1));
        }
#endif

        private static PlayerProgressManager CreateProgress(IDictionary<int, GameItemInfo> items,
            TeamManager team, InventoryManager inventory) => new(
            new Dictionary<int, CombatActorInfo>
            {
                [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]] = new()
                {
                    Name = "主角",
                    Level = 1,
                },
            },
            items,
            team,
            inventory);

#if PAL3
        private static CpkFileSystem OpenData()
        {
            string root = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                Assert.Ignore("Set the variant test data root to validate authored recipes.");
            var crc = new Crc32Hash();
            crc.Init();
            var files = new CpkFileSystem(root, crc, 936);
            files.Mount(FileConstants.BaseDataCpkFileRelativePath, 936);
            return files;
        }
#endif
    }
}
