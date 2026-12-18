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
    using Core.DataReader.Ini;
    using Core.FileSystem;
    using Data;
    using Dev;
    using Engine.Core.Implementation;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using ResourceBrowser;

    public sealed class NativeEquipmentVisibilityTests
    {
        [Test]
        public void EquipmentSlotMatchingCoversAllEquipmentTypesAndExcludesRegularInventory()
        {
#if PAL3
            const int inventoryCategoryCount = 6;
#elif PAL3A
            const int inventoryCategoryCount = 5;
#endif
            EquipmentSlot[] allSlots = (EquipmentSlot[])Enum.GetValues(typeof(EquipmentSlot));

            foreach (ItemType itemType in Enum.GetValues(typeof(ItemType)))
            {
                var item = new GameItemInfo { Type = itemType };
                EquipmentSlot[] matchingSlots = allSlots
                    .Where(slot => MainMenu.MatchesNativeEquipmentSlot(slot, item))
                    .ToArray();
                int[] matchingInventoryCategories = Enumerable.Range(0, inventoryCategoryCount)
                    .Where(category => MainMenu.MatchesNativeInventoryCategory(item, category))
                    .ToArray();

                switch (itemType)
                {
                    case ItemType.Weapon:
                        Assert.That(matchingSlots, Is.EqualTo(new[] { EquipmentSlot.Weapon }));
                        Assert.That(matchingInventoryCategories, Is.Empty);
                        break;
                    case ItemType.Hat:
                        Assert.That(matchingSlots, Is.EqualTo(new[] { EquipmentSlot.Hat }));
                        Assert.That(matchingInventoryCategories, Is.Empty);
                        break;
                    case ItemType.Cloth:
                        Assert.That(matchingSlots, Is.EqualTo(new[] { EquipmentSlot.Clothing }));
                        Assert.That(matchingInventoryCategories, Is.Empty);
                        break;
                    case ItemType.Shoes:
                        Assert.That(matchingSlots, Is.EqualTo(new[] { EquipmentSlot.Shoes }));
                        Assert.That(matchingInventoryCategories, Is.Empty);
                        break;
                    case ItemType.Wearable:
                        Assert.That(matchingSlots, Is.EqualTo(new[] { EquipmentSlot.Accessory1, EquipmentSlot.Accessory2 }));
                        Assert.That(matchingInventoryCategories, Is.Empty);
                        break;
                    default:
                        Assert.That(matchingSlots, Is.Empty, $"Non-equipment ItemType.{itemType} must not match any equipment slot.");
                        Assert.That(matchingInventoryCategories, Has.Length.EqualTo(1),
                            $"Regular ItemType.{itemType} must match exactly one regular inventory category.");
                        break;
                }
            }
        }

        [Test, Category("LocalGameData")]
        public void SceneWeaponTexturesMatchBattlePixels()
        {
            string root = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            if (!Directory.Exists(root))
                Assert.Ignore("Set the variant test data root to validate weapon textures.");

            using var catalog = ResourceCatalog.OpenBattleRuntimeData(root, 936);
            using var battle = new ResourceModelPreview(catalog, true);
            var loaders = new TextureLoaderFactory();
            var factory = new UnityTextureFactory();
            string[] paths = catalog.FileSystem.Search("weapon")
                .Where(path => path.StartsWith(FileConstants.WeaponFolderVirtualPath, StringComparison.OrdinalIgnoreCase) &&
                    Path.GetExtension(path).ToLowerInvariant() is ".tga" or ".dds")
                .ToArray();
            Assert.That(paths, Is.Not.Empty);
            foreach (string path in paths)
            {
                // Request the original TGA name even on PAL3, where the archive supplies DDS instead.
                string name = Path.ChangeExtension(ResourceModelPreview.FileName(path), ".tga");
                // Keep DDS readable for the pixel comparison. World TGA uploads already are.
                var usage = path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? TextureUsage.Sprite : TextureUsage.World;
                var provider = new TextureProvider(catalog.FileSystem, loaders, factory,
                    ResourceModelPreview.DirectoryOf(path), usage: usage, textureOverride: name);
                var scene = provider.GetTexture(name);
                Assert.That(scene, Is.Not.Null, path);
                try
                {
                    var actual = (UnityEngine.Texture2D)scene.NativeObject;
                    var expected = battle.GetTexture(path);
                    Assert.That((actual.width, actual.height), Is.EqualTo((expected.width, expected.height)), path);
                    Assert.That(actual.GetRawTextureData().AsSpan().SequenceEqual(expected.GetRawTextureData()), Is.True, path);
                }
                finally
                {
                    scene.Destroy();
                }
            }
        }

        [Test, Category("LocalGameData")]
        public void RealDatabaseEquipmentCategoriesAndSamplesPreserveEligibilityRules()
        {
            string root = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                Assert.Ignore("Set the variant test data root to validate the local game database.");
            }

            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(root, crc, 936);
            fs.Mount(FileConstants.BaseDataCpkFileRelativePath, 936);
            using var gdbData = new SafeBinaryReader(fs.ReadAllBytes(
                FileConstants.CombatDataFolderVirtualPath + $"{GameConstants.AppName}_Softstar.gdb"));
            GdbFile gdb = new GdbFileReader().Read(gdbData, 936);
            byte[] layout = fs.ReadAllBytes(FileConstants.DataScriptFolderVirtualPath + "combat.ini");
            int[] thresholds = new CombatConfigFileReader().Read(layout, 936).LevelExperienceTable;

            using var inventory = new InventoryManager(gdb.GameItemInfos);
            using var progress = new PlayerProgressManager(gdb.CombatActorInfos, gdb.GameItemInfos, null,
                inventory, gdb.SkillInfos, thresholds);

#if PAL3
            const int inventoryCategoryCount = 6;
#elif PAL3A
            const int inventoryCategoryCount = 5;
#endif
            EquipmentSlot[] allSlots = (EquipmentSlot[])Enum.GetValues(typeof(EquipmentSlot));

            // Every item in the real database must map exclusively to either equipment slots or regular inventory.
            foreach (GameItemInfo item in gdb.GameItemInfos.Values)
            {
                bool inEquipment = allSlots.Any(slot => MainMenu.MatchesNativeEquipmentSlot(slot, item));
                bool inInventory = Enumerable.Range(0, inventoryCategoryCount)
                    .Any(category => MainMenu.MatchesNativeInventoryCategory(item, category));
                Assert.That(inEquipment ^ inInventory, Is.True,
                    $"Item {item.Id} ({item.Name}, Type={item.Type}) must belong exclusively to equipment or regular inventory.");
            }

#if PAL3
            // Key PAL3 samples: 香袋 (8102, Wearable) and 鹿皮短靴 (83102, Shoes) for JingTian vs XueJian.
            Assert.That(gdb.GameItemInfos.TryGetValue(8102, out GameItemInfo sachet), Is.True);
            Assert.That(sachet.Name, Is.EqualTo("香袋"));
            Assert.That(MainMenu.MatchesNativeEquipmentSlot(EquipmentSlot.Accessory1, sachet), Is.True);
            Assert.That(MainMenu.MatchesNativeEquipmentSlot(EquipmentSlot.Accessory2, sachet), Is.True);
            Assert.That(progress.CanEquip((int)PlayerActorId.JingTian, EquipmentSlot.Accessory1, 8102), Is.False);
            Assert.That(progress.CanEquip((int)PlayerActorId.JingTian, EquipmentSlot.Accessory2, 8102), Is.False);
            Assert.That(progress.CanEquip((int)PlayerActorId.XueJian, EquipmentSlot.Accessory1, 8102), Is.True);

            Assert.That(gdb.GameItemInfos.TryGetValue(83102, out GameItemInfo boots), Is.True);
            Assert.That(boots.Name, Is.EqualTo("鹿皮短靴"));
            Assert.That(MainMenu.MatchesNativeEquipmentSlot(EquipmentSlot.Shoes, boots), Is.True);
            Assert.That(progress.CanEquip((int)PlayerActorId.JingTian, EquipmentSlot.Shoes, 83102), Is.False);
            Assert.That(progress.CanEquip((int)PlayerActorId.XueJian, EquipmentSlot.Shoes, 83102), Is.True);

            Assert.That(inventory.TryAdd(8102, 1), Is.True);
            Assert.That(inventory.TryAdd(83102, 1), Is.True);
            Assert.That(progress.TryEquip((int)PlayerActorId.JingTian, EquipmentSlot.Accessory1, 8102), Is.False);
            Assert.That(progress.TryEquip((int)PlayerActorId.JingTian, EquipmentSlot.Shoes, 83102), Is.False);
            Assert.That(inventory.GetQuantity(8102), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(83102), Is.EqualTo(1));
#elif PAL3A
            // Key PAL3A samples: 香袋 (8102, Wearable) and an unwearable Shoes item for NanGongHuang.
            Assert.That(gdb.GameItemInfos.TryGetValue(8102, out GameItemInfo sachet), Is.True);
            Assert.That(sachet.Name, Is.EqualTo("香袋"));
            Assert.That(MainMenu.MatchesNativeEquipmentSlot(EquipmentSlot.Accessory1, sachet), Is.True);
            Assert.That(MainMenu.MatchesNativeEquipmentSlot(EquipmentSlot.Accessory2, sachet), Is.True);
            Assert.That(progress.CanEquip((int)PlayerActorId.NanGongHuang, EquipmentSlot.Accessory1, 8102), Is.False);
            Assert.That(progress.CanEquip((int)PlayerActorId.WenHui, EquipmentSlot.Accessory1, 8102), Is.True);

            GameItemInfo unwearableBoots = gdb.GameItemInfos.Values.First(item =>
                item.Type == ItemType.Shoes &&
                !progress.CanEquip((int)PlayerActorId.NanGongHuang, EquipmentSlot.Shoes, (int)item.Id));
            Assert.That(MainMenu.MatchesNativeEquipmentSlot(EquipmentSlot.Shoes, unwearableBoots), Is.True);
            Assert.That(inventory.TryAdd(8102, 1), Is.True);
            Assert.That(inventory.TryAdd((int)unwearableBoots.Id, 1), Is.True);
            Assert.That(progress.TryEquip((int)PlayerActorId.NanGongHuang, EquipmentSlot.Accessory1, 8102), Is.False);
            Assert.That(progress.TryEquip((int)PlayerActorId.NanGongHuang, EquipmentSlot.Shoes, (int)unwearableBoots.Id), Is.False);
            Assert.That(inventory.GetQuantity(8102), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity((int)unwearableBoots.Id), Is.EqualTo(1));
#endif
        }
    }
}
