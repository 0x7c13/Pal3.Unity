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
    using Command.Extensions;
    using Constants;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Gdb;
    using Core.DataReader.Ini;
    using Core.FileSystem;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;

    public sealed class PlayerProgressTests
    {
#if PAL3
        [TestCase(6225)]
        [TestCase(6226)]
        [TestCase(6227)]
        [TestCase(6228)]
        [TestCase(6229)]
        [TestCase(6230)]
        public void Pal3MedicineGrantsRespectExistingStackAndLegacyExcess(int id)
        {
            var notifications = new List<string>();
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>
            {
                [id] = new() { Type = ItemType.Healing, Name = "药" },
            }, notifications.Add, () => 1, () => true);
            Assert.That(inventory.TryAdd(id, 101), Is.True);
            Assert.That(inventory.GetQuantity(id), Is.EqualTo(99));
            inventory.RestoreInventory(0, new Dictionary<int, int> { [id] = 98 });
            inventory.Execute(new InventoryAddItemCommand(id, 2));
            Assert.That(inventory.GetQuantity(id), Is.EqualTo(99));
            inventory.Execute(new InventoryAddItemCommand(id, 1));
            Assert.That(inventory.GetQuantity(id), Is.EqualTo(99));
            Assert.That(notifications, Has.Count.EqualTo(1));

            inventory.RestoreInventory(0, new Dictionary<int, int> { [id] = 102 });
            Assert.That(inventory.TryAdd(id, 1), Is.False);
            Assert.That(inventory.GetQuantity(id), Is.EqualTo(102));
            Assert.That(inventory.TryTake(id, 4), Is.True);
            Assert.That(inventory.TryAdd(id, 1), Is.True);
            Assert.That(inventory.GetQuantity(id), Is.EqualTo(99));
        }

        [Test]
        public void FullMedicineStackRejectsExchangeBeforeTakingMaterialsOrMoney()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>
            {
                [6201] = new() { Type = ItemType.Healing },
                [6202] = new() { Type = ItemType.Healing },
            });
            inventory.RestoreInventory(20, new Dictionary<int, int> { [6201] = 2, [6202] = 99 });
            Assert.That(inventory.TryApplyInventoryChanges(new Dictionary<int, long> { [6201] = -2, [6202] = 1 }, -10), Is.False);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(6202), Is.EqualTo(99));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(20));
        }

#endif
        [Test]
        public void NewGameUsesItsAuthoredWeaponAndRestoresExplicitLoadout()
        {
            var actor = (PlayerActorId)0;
            var items = new Dictionary<int, GameItemInfo>
            {
                [1] = Weapon((PlayerActorId)1, (WeaponType)1),
                [5] = Weapon(actor, (WeaponType)2),
                [82101] = Weapon(actor, (WeaponType)3)
            };
            using var progress = Create(items);
#if PAL3
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.Zero);
#elif PAL3A
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(82101));
#endif
            Assert.DoesNotThrow(() => progress.Execute(new PlayerSetProgressCommand(0, 10, 5)));
            var saved = progress.CaptureProgress();
            progress.Execute(new ResetGameStateCommand());
            progress.RestoreProgress(saved);
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(5));
            Assert.That(progress.GetLevel(0), Is.EqualTo(10));
        }

        [Test]
        public void MissingUsableDefaultWeaponFallsBackToUnarmed()
        {
            using var progress = Create(new Dictionary<int, GameItemInfo>
            {
                [1] = Weapon((PlayerActorId)1, (WeaponType)1)
            });
            Assert.That(progress.GetWeaponType(0), Is.Zero);
            Assert.DoesNotThrow(() => progress.Execute(new PlayerSetProgressCommand(0, 10, 0)));
        }

        [Test]
        public void InvalidExplicitWeaponDoesNotOverwriteValidProgress()
        {
            using var progress = Create(new Dictionary<int, GameItemInfo>
            {
                [1] = Weapon((PlayerActorId)1, (WeaponType)1),
                [5] = Weapon((PlayerActorId)0, (WeaponType)2)
            });
            progress.Execute(new PlayerSetProgressCommand(0, 10, 5));
            Assert.Throws<ArgumentException>(() => progress.Execute(new PlayerSetProgressCommand(0, 99, 1)));
            Assert.That(progress.GetLevel(0), Is.EqualTo(10));
            Assert.That(progress.GetWeaponType(0), Is.EqualTo(2));
        }

        [Test]
        public void EquipmentMovesOneCopyAndScriptRemovalClearsTheSlot()
        {
            var items = new Dictionary<int, GameItemInfo>
            {
                [7] = new()
                {
                    Name = "Test armor",
                    Type = ItemType.Cloth,
                    ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
                    AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
                    {
                        [ActorAttributeType.Hp] = new() { Type = AttributeImpactType.Absolute, Value = 10 }
                    }
                },
                [8] = new() { Type = ItemType.Plot }
            };
            using var inventory = new InventoryManager(items);
            using var progress = Create(items, inventory);
            int maxHp = progress.GetMaximumAttributes(0)[0];

            inventory.Execute(new InventoryAddItemCommand(7, 2));
            Assert.That(progress.TryEquip(0, EquipmentSlot.Hat, 7), Is.False);
            Assert.That(progress.TryEquip(0, EquipmentSlot.Clothing, 7), Is.True);
            Assert.That(inventory.GetQuantity(7), Is.EqualTo(1));
            Assert.That(progress.GetMaximumAttributes(0)[0], Is.EqualTo(maxHp + 10));
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(maxHp));
            progress.Execute(new ActorSetAttributeToFullCommand(0, 0));
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(maxHp + 10));

            inventory.Execute(new InventoryRemoveItemCommand(7));
            Assert.That(inventory.GetQuantity(7), Is.Zero);
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Clothing), Is.Zero);
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(maxHp));

            inventory.Execute(new InventoryAddItemCommand(8, 0));
            Assert.That(inventory.HaveItem(8), Is.False);
            inventory.Execute(new InventoryAddItemCommand(8, 1));
            Assert.That(inventory.HaveItem(8), Is.True);
            inventory.Execute(new InventoryRemoveItemCommand(8));
            Assert.That(inventory.HaveItem(8), Is.False);
        }

        [Test]
        public void EquipmentPreviewMatchesTheRealSwapWithoutConsumingOrChangingProgress()
        {
            var items = new Dictionary<int, GameItemInfo>
            {
                [7] = new()
                {
                    Name = "Preview armor",
                    Type = ItemType.Cloth,
                    ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
                    AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
                    {
                        [ActorAttributeType.Hp] = new() { Type = AttributeImpactType.Absolute, Value = 10 },
                        [ActorAttributeType.Defense] = new() { Type = AttributeImpactType.Absolute, Value = 25 },
                    },
                    ElementAttributes = new HashSet<ObjectElementType> { ObjectElementType.Water },
                },
            };
            using var inventory = new InventoryManager(items);
            using var progress = Create(items, inventory);
            inventory.TryAdd(7, 2);
            int[] before = progress.GetCurrentAttributes(0);
            int[] preview = progress.PreviewEquipmentAttributes(0, EquipmentSlot.Clothing, 7);
            int[] maximumPreview = progress.PreviewEquipmentMaximumAttributes(0, EquipmentSlot.Clothing, 7);
            Assert.That(maximumPreview[0] - progress.GetMaximumAttributes(0)[0], Is.EqualTo(10));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Clothing), Is.Zero);
            Assert.That(progress.GetCurrentAttributes(0), Is.EqualTo(before));
            Assert.That(inventory.GetQuantity(7), Is.EqualTo(2));
            Assert.That(progress.TryEquip(0, EquipmentSlot.Clothing, 7), Is.True);
            Assert.That(progress.GetCurrentAttributes(0), Is.EqualTo(preview));
            Assert.That(progress.GetMaximumAttributes(0), Is.EqualTo(maximumPreview));
            Assert.That(progress.PreviewEquipmentAttributes(0, EquipmentSlot.Clothing, 7), Is.EqualTo(progress.GetCurrentAttributes(0)));
            Assert.That(progress.PreviewEquipmentMaximumAttributes(0, EquipmentSlot.Clothing, 7), Is.EqualTo(maximumPreview));
        }

        [Test]
        public void BagOrderKeepsPartialStacksAndAppendsReacquiredItems()
        {
            using var bag = new InventoryManager(new Dictionary<int, GameItemInfo>
            {
                [1] = new(),
                [2] = new(),
                [3] = new(),
            });
            bag.RestoreInventory(20, new Dictionary<int, int> { [3] = 2, [1] = 1, [2] = 1 });
            Assert.That(bag.TryTake(3, 1), Is.True);
            Assert.That(bag.TryApplyInventoryChanges(new Dictionary<int, long> { [3] = -1, [2] = -2 }), Is.False);
            Assert.That(bag.GetItemsInBagOrder().Select(item => item.Key), Is.EqualTo(new[] { 3, 1, 2 }));
            Assert.That(bag.TryTake(1, 1), Is.True);
            Assert.That(bag.TryAdd(1, 2), Is.True);
            Assert.That(bag.GetItemsInBagOrder().Select(item => item.Key), Is.EqualTo(new[] { 3, 2, 1 }));
            Assert.That(bag.TryApplyInventoryChanges(new Dictionary<int, long> { [3] = -1 }), Is.True);
            Assert.That(bag.TryApplyInventoryChanges(new Dictionary<int, long> { [3] = 1 }), Is.True);
            Assert.That(bag.GetItemsInBagOrder().Select(item => item.Key), Is.EqualTo(new[] { 2, 1, 3 }));
            Assert.That(bag.GetAllItems().Select(item => item.Key), Is.EqualTo(new[] { 1, 2, 3 }));
        }

        [Test]
        public void InventoryExchangeCommitsItemsAndMoneyTogetherAtExactBounds()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>
            {
                [1] = new(),
                [2] = new(),
                [3] = new(),
            });
            inventory.RestoreInventory(20, new Dictionary<int, int> { [1] = 2, [2] = int.MaxValue - 1 });

            var exchange = new Dictionary<int, long> { [1] = -2, [2] = 1, [3] = 0 };
            Assert.That(inventory.TryApplyInventoryChanges(exchange, -20), Is.True);
            Assert.That(inventory.GetTotalMoney(), Is.Zero);
            Assert.That(inventory.GetAllItems(), Is.EqualTo(new Dictionary<int, int> { [2] = int.MaxValue }));

            Assert.That(inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), long.MaxValue), Is.False);
            Assert.That(inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), int.MaxValue), Is.True);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(int.MaxValue));
        }

        [TestCase(2, 1L, -21L)]
        [TestCase(2, 1L, long.MinValue)]
        [TestCase(2, 1L, long.MaxValue)]
        [TestCase(2, 2L, -20L)]
        [TestCase(3, -1L, -20L)]
        [TestCase(999, 1L, -20L)]
        public void InventoryExchangeFailureLeavesTheEntireInventoryUnchanged(int itemId, long delta, long moneyDelta)
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>
            {
                [1] = new(),
                [2] = new(),
                [3] = new(),
            });
            var startingItems = new Dictionary<int, int> { [1] = 2, [2] = int.MaxValue - 1 };
            inventory.RestoreInventory(20, startingItems);

            var exchange = new Dictionary<int, long> { [1] = -2, [itemId] = delta };
            Assert.That(inventory.TryApplyInventoryChanges(exchange, moneyDelta), Is.False);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(20));
            Assert.That(inventory.GetAllItems(), Is.EqualTo(startingItems));
        }

        [Test]
        public void TradeKeepsTheBuyLimitAndSettlesPaidAndFreeSales()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [1] = new(), [2] = new() });
            inventory.RestoreInventory(10, new Dictionary<int, int> { [1] = 98, [2] = 120 });

            Assert.That(inventory.TryTrade(1, 2, 1, purchase: true), Is.False);
            Assert.That(inventory.TryTrade(1, 1, 0, purchase: true), Is.False);
            Assert.That(inventory.TryTrade(2, 2, int.MaxValue, purchase: false), Is.False);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(10));
            Assert.That(inventory.GetQuantity(1), Is.EqualTo(98));
            Assert.That(inventory.GetQuantity(2), Is.EqualTo(120));

            Assert.That(inventory.TryTrade(1, 1, 10, purchase: true), Is.True);
            Assert.That(inventory.TryTrade(2, 5, 0, purchase: false), Is.True);
            Assert.That(inventory.GetTotalMoney(), Is.Zero);
            Assert.That(inventory.GetQuantity(1), Is.EqualTo(99));
            Assert.That(inventory.GetQuantity(2), Is.EqualTo(115));

            Assert.That(inventory.TryTrade(2, 2, 7, purchase: false), Is.True);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(14));
            Assert.That(inventory.GetQuantity(2), Is.EqualTo(113));
        }

#if PAL3
        [Test]
        public void ShopOrderCommitsOnlyWhenTheWholeCartCanBeBought()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [1] = new(), [2] = new() });
            inventory.RestoreInventory(10, new Dictionary<int, int> { [2] = 98 });

            var order = new Dictionary<int, int> { [1] = 2, [2] = 2 };
            Assert.That(inventory.TryBuyShopOrder(order, 10), Is.False);
            Assert.That(inventory.GetQuantity(1), Is.Zero);
            Assert.That(inventory.GetQuantity(2), Is.EqualTo(98));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(10));

            order[2] = 1;
            Assert.That(inventory.TryBuyShopOrder(order, 11), Is.False);
            Assert.That(inventory.TryBuyShopOrder(order, 10), Is.True);
            Assert.That(inventory.GetQuantity(1), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(2), Is.EqualTo(99));
            Assert.That(inventory.GetTotalMoney(), Is.Zero);
        }
#endif

        [Test]
        public void EquipmentRewardSwapsOneItemAndKeepsTheRestInTheBag()
        {
            var actor = (PlayerActorId)0;
            var items = new Dictionary<int, GameItemInfo>
            {
                [5] = Weapon(actor, (WeaponType)1),
                [6] = Weapon(actor, (WeaponType)2),
                [7] = Weapon((PlayerActorId)1, (WeaponType)1)
            };
            var notifications = new List<string>();
            using var inventory = new InventoryManager(items, notifications.Add);
            using var progress = Create(items, inventory);
            progress.Execute(new PlayerSetProgressCommand(0, 10, 5));
            const int slot = (int)EquipmentSlot.Weapon;

            progress.Execute(new InventoryGrantEquipmentCommand(6, 2, 0, slot));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(6));
            Assert.That(inventory.GetQuantity(5), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(6), Is.EqualTo(1));

            progress.Execute(new InventoryGrantEquipmentCommand(6, 1, 0, slot));
            Assert.That(inventory.GetQuantity(6), Is.EqualTo(2));

            progress.Execute(new InventoryGrantEquipmentCommand(7, 1, 0, slot));
            progress.Execute(new InventoryGrantEquipmentCommand(999, 1, 0, slot));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(6));
            Assert.That(inventory.GetQuantity(7), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(999), Is.Zero);
            Assert.That(notifications, Has.Count.EqualTo(3));

            Assert.That(inventory.TryAdd(6, int.MaxValue - 2), Is.True);
            progress.Execute(new InventoryGrantEquipmentCommand(5, 1, 0, slot));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(6));
            Assert.That(inventory.GetQuantity(5), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(6), Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void RewardAppliesLinkedChangesAndEquipsOneCopyAsOneGrant()
        {
            const int original = 10, reward = 12, linked = 14, payment = 15;
            var actor = (PlayerActorId)0;
            var items = new Dictionary<int, GameItemInfo>
            {
                [original] = Weapon(actor, (WeaponType)1),
                [reward] = Weapon(actor, (WeaponType)2),
                [linked] = new() { Type = ItemType.Plot },
                [payment] = new() { Type = ItemType.Plot }
            };
            var notifications = new List<string>();
            using var inventory = new InventoryManager(items, notifications.Add);
            using var progress = Create(items, inventory);
            progress.Execute(new PlayerSetProgressCommand(0, 10, original));
            Assert.That(inventory.TryAdd(payment, 1), Is.True);
            const int slot = (int)EquipmentSlot.Weapon;

            progress.Execute(new InventoryGrantRewardCommand(reward, 2, 0, slot, new[] { linked, 3, payment, -2 }));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(original));
            Assert.That(inventory.GetQuantity(reward), Is.Zero);
            Assert.That(inventory.GetQuantity(linked), Is.Zero);
            Assert.That(inventory.GetQuantity(payment), Is.EqualTo(1));
            Assert.That(notifications, Is.Empty);

            progress.Execute(new InventoryGrantRewardCommand(reward, 2, 0, slot,
                new[] { linked, 2, payment, -1, linked, 1 }));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(reward));
            Assert.That(inventory.GetQuantity(reward), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(original), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(linked), Is.EqualTo(3));
            Assert.That(inventory.GetQuantity(payment), Is.Zero);
            Assert.That(notifications, Has.Count.EqualTo(3));

            Assert.That(inventory.TryAdd(linked, int.MaxValue - 3), Is.True);
            progress.Execute(new InventoryGrantRewardCommand(reward, 2, 0, slot, new[] { linked, 1 }));
            progress.Execute(new InventoryGrantRewardCommand(reward, 2, 0, slot, new[] { linked }));
            progress.Execute(new InventoryGrantRewardCommand(reward, 2, 0, slot, new[] { 99, 1 }));
            Assert.That(inventory.GetQuantity(reward), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(linked), Is.EqualTo(int.MaxValue));
            Assert.That(notifications, Has.Count.EqualTo(3));
        }

        [Test]
        public void FillEmptyEquipmentSlotsRespectsRestrictionsAndAvailableCopies()
        {
            var actor = (PlayerActorId)0;
            var items = new Dictionary<int, GameItemInfo>
            {
                [5] = Weapon(actor, (WeaponType)1),
                [6] = Weapon(actor, (WeaponType)2),
                [7] = new() { Type = ItemType.Shoes, ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)1 } },
                [8] = new() { Type = ItemType.Shoes, ApplicableActors = new HashSet<PlayerActorId> { actor } },
                [9] = new() { Type = ItemType.Wearable, ApplicableActors = new HashSet<PlayerActorId> { actor } }
            };
            using var inventory = new InventoryManager(items);
            using var progress = Create(items, inventory);
            progress.Execute(new PlayerSetProgressCommand(0, 1, 5));
            foreach (int item in new[] { 6, 7, 8, 9 })
                inventory.Execute(new InventoryAddItemCommand(item, 1));

            Assert.That(progress.FillEmptyEquipmentSlots(0), Is.EqualTo(2));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(5));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Shoes), Is.EqualTo(8));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Accessory1), Is.EqualTo(9));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Accessory2), Is.Zero);
            Assert.That(inventory.GetQuantity(6), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(7), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(8), Is.Zero);
            Assert.That(inventory.GetQuantity(9), Is.Zero);

            inventory.Execute(new InventoryAddItemCommand(9, 1));
            Assert.That(progress.FillEmptyEquipmentSlots(0), Is.EqualTo(1));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Accessory2), Is.EqualTo(9));
            Assert.That(progress.FillEmptyEquipmentSlots(0), Is.Zero);
        }

        [TestCase(2, 0)]
        [TestCase(3, 11)]
        [TestCase(4, 5)]
        public void RestoredMagicKeepsItsSavedRankAndUseCount(int rank, int uses)
        {
            var skills = new Dictionary<int, SkillInfo>
            {
                [301] = new()
                {
                    Id = 301,
                    Type = SkillType.RecoverMagic,
                    ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
                    CumulativeUseThresholds = new byte[] { 0, 10, 20, 30 }
                }
            };
            using var progress = Create(new Dictionary<int, GameItemInfo>(), skills: skills);
            var restored = progress.CreateInitialProgress(0);
            restored.SkillUses[301] = uses;
            restored.BattleSkills[301] = new()
            {
                Id = 301,
                Mastered = true,
                Level = rank,
                Uses = uses
            };
            Assert.That(progress.IsValidProgress(0, restored), Is.True);
            progress.RestoreProgress(new Dictionary<int, PlayerProgressManager.ActorProgress> { [0] = restored });
            var learned = progress.GetSkills(0).Single(skill => skill.Id == 301);
            Assert.That(learned.Proficiency, Is.EqualTo(rank));
            Assert.That(learned.Uses, Is.EqualTo(uses));
        }

        [Test]
        public void RestoredTechniquesFollowDatabaseSlotsWithoutReorderingSpellsOrBattleSkills()
        {
            var skills = new Dictionary<int, SkillInfo>
            {
                [4301] = new() { Type = SkillType.Technique },
                [4307] = new() { Type = SkillType.Technique },
                [4302] = new() { Type = SkillType.Technique },
                [3102] = new() { Type = SkillType.DamageMagic },
                [3101] = new() { Type = SkillType.DamageMagic },
            };
            using var progress = Create(new Dictionary<int, GameItemInfo>(), skills: skills,
                skillOrder: new[] { 3102, 4307, 4301, 3101, 4302 });
            foreach (int id in new[] { 4301, 3102, 4307, 3101 })
                progress.Execute(new ActorAddSkillCommand(0, id));

            var saved = progress.CaptureProgress();
            progress.Execute(new ResetGameStateCommand());
            progress.RestoreProgress(saved);
            Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Is.EqualTo(new[] { 3101, 3102, 4307, 4301 }));
            progress.Execute(new ActorAddSkillCommand(0, 4302));
            Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Is.EqualTo(new[] { 3101, 3102, 4307, 4301, 4302 }));
            Assert.That(progress.CaptureBattleSkills(0).Select(skill => skill.Id), Is.EqualTo(new[] { 3101, 3102, 4301, 4302, 4307 }));
        }

        [Test]
        public void SkillUseAndCurrentAttributeSurviveResetAndRestore()
        {
            var skills = new Dictionary<int, SkillInfo>
            {
                [9] = new() { Type = SkillType.DamageMagic, CumulativeUseThresholds = new byte[] { 0, 2, 5, 10 } }
            };
            using var progress = Create(new Dictionary<int, GameItemInfo>(), skills: skills);
            Assert.That(progress.TrySetSkillUses(0, 9, 2), Is.False);
            progress.Execute(new ActorAddSkillCommand(0, 9));
            progress.Execute(new ActorSetAttributeValueCommand(0, 0, 1));
            Assert.That(progress.TrySetSkillUses(0, 9, 4), Is.True);
            progress.Execute(new ActorAddSkillCommand(0, 9));

            var saved = progress.CaptureProgress();
            progress.Execute(new ResetGameStateCommand());
            Assert.That(progress.GetSkills(0), Is.Empty);
            progress.RestoreProgress(saved);
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(1));
            var skill = progress.GetSkills(0).Single();
            Assert.That(skill.Id, Is.EqualTo(9));
            Assert.That(skill.Uses, Is.EqualTo(4));
            Assert.That(skill.Proficiency, Is.EqualTo(2));
        }

        [Test]
        public void LegacyProgressInitializesVitalsFromTheRestoredWeapon()
        {
            const int weaponId = 51;
            var weapon = Weapon((PlayerActorId)0, (WeaponType)1);
            weapon.ModelName = "Alternate weapon";
            weapon.AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
            {
                [ActorAttributeType.Hp] = new() { Type = AttributeImpactType.Absolute, Value = 20 }
            };
            using var progress = Create(new Dictionary<int, GameItemInfo> { [weaponId] = weapon });
            int originalHp = progress.GetMaximumAttributes(0)[0];

            progress.Execute(new PlayerSetProgressCommand(0, 1, weaponId));

            Assert.That(progress.GetMaximumAttributes(0)[0], Is.EqualTo(originalHp + 20));
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(originalHp + 20));
        }

        [Test]
        public void LegacyProgressRestoresMinimumExperienceForTheSavedLevel()
        {
            int[] thresholds = Enumerable.Range(0, 100).Select(level => level * level * 100).ToArray();
            using var progress = Create(new Dictionary<int, GameItemInfo>(), experienceThresholds: thresholds);
            progress.Execute(new PlayerSetProgressCommand(0, 25, 0));
            Assert.That(progress.GetLevel(0), Is.EqualTo(25));
            Assert.That(progress.GetExperience(0), Is.EqualTo(thresholds[25]));

            progress.Execute(new PlayerSetProgressCommand(0, 100, 0));
            Assert.That(progress.GetLevel(0), Is.EqualTo(100));
            Assert.That(progress.GetExperience(0), Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void FieldPoisonAndItsProgressSurviveSnapshotRestore()
        {
            using var progress = Create(new Dictionary<int, GameItemInfo>());
            var state = progress.CreateInitialProgress(0);
            state.SetFieldPoison(ActorCombatStateType.PoisonWater);
            state.FieldPoisonTime = 3.5f;
            state.FieldPoisonDistance = 1199f;
            progress.RestoreProgress(new Dictionary<int, PlayerProgressManager.ActorProgress> { [0] = state });

            var saved = progress.CaptureProgress();
            progress.Execute(new ResetGameStateCommand());
            progress.RestoreProgress(saved);
            var restored = progress.CaptureProgress()[0];

            Assert.That(restored.FieldPoison, Is.EqualTo(ActorCombatStateType.PoisonWater));
            Assert.That(restored.FieldPoisonTime, Is.EqualTo(3.5f));
            Assert.That(restored.FieldPoisonDistance, Is.EqualTo(1199f));
        }

        private static CpkFileSystem OpenBaseData()
        {
            string root = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                Assert.Ignore("Set the variant test data root to validate the local game database.");

            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(root, crc, 936);
            fs.Mount(FileConstants.BaseDataCpkFileRelativePath, 936);
            return fs;
        }

        private static GdbFile ReadDatabase(CpkFileSystem fs)
        {
            using var gdbData = new SafeBinaryReader(fs.ReadAllBytes(
                FileConstants.CombatDataFolderVirtualPath + $"{GameConstants.AppName}_Softstar.gdb"));
            return new GdbFileReader().Read(gdbData, 936);
        }

        [Test, Category("LocalGameData")]
        public void FieldMoneyRecoveryChecksSparkEligibilityAfterHealing()
        {
#if PAL3
            const int spell = 4102;
#elif PAL3A
            const int spell = 4106;
#endif
            GdbFile gdb = ReadDatabase(OpenBaseData());
            using var inventory = new InventoryManager(gdb.GameItemInfos);
            inventory.RestoreInventory(5000, new Dictionary<int, int>());
            using var progress = new PlayerProgressManager(gdb.CombatActorInfos, gdb.GameItemInfos, TestTeam.Create(0, 1),
                inventory, gdb.SkillInfos);
            progress.Execute(new PlayerSetProgressCommand(0, 32, 0));
            progress.Execute(new PlayerSetProgressCommand(1, 32, 0));
            progress.Execute(new TeamSetAttributeToFullCommand());
            progress.Execute(new ActorAddSkillCommand(0, spell));
            int hp = (int)ActorAttributeType.Hp;
            int maximum = progress.GetMaximumAttributes(0)[hp];
            progress.Execute(new ActorSetAttributeValueCommand(0, hp, maximum - 1));
            progress.Execute(new ActorSetAttributeValueCommand(1, hp, 1));
            Assert.That(progress.TryUseFieldSkill(0, spell, null, out _, out _, out var effectTargets), Is.True);
            Assert.That(progress.GetCurrentAttributes(0)[hp], Is.EqualTo(maximum));
            Assert.That(progress.GetCurrentAttributes(1)[hp], Is.EqualTo(105));
            Assert.That(effectTargets, Is.EqualTo(new[] { (PlayerActorId)1 }));
        }

        [TestCase(324, 31, false, false)]
        [TestCase(324, 32, false, false)]
        [TestCase(324, 32, true, true)]
        [TestCase(302, 32, false, true)]
        [Category("LocalGameData")]
        public void FieldSpellUsesNativeTierAndPreservesKnownSkillsIntoBattle(int spell, int level, bool alreadyKnown, bool expectedKnown)
        {
            GdbFile gdb = ReadDatabase(OpenBaseData());
            using var inventory = new InventoryManager(gdb.GameItemInfos);
            using var progress = new PlayerProgressManager(gdb.CombatActorInfos, gdb.GameItemInfos, TestTeam.Create(0),
                inventory, gdb.SkillInfos);
            SkillInfo info = gdb.SkillInfos[spell];
            int nextId = (int)info.NextSkillId;
            int threshold = info.CumulativeUseThresholds[3];
            Assert.That(nextId, Is.EqualTo(spell + 1));
            Assert.That(info.NextSkillRequiredProficiency, Is.EqualTo(spell == 324 ? 4 : 2));
            Assert.That(gdb.SkillInfos[nextId].ApplicableActors, Does.Contain((PlayerActorId)0));
            progress.Execute(new PlayerSetProgressCommand(0, level, 0));
            progress.Execute(new ActorAddSkillCommand(0, spell));
            Assert.That(progress.TrySetSkillUses(0, spell, threshold - 1), Is.True);
            if (alreadyKnown)
            {
                progress.Execute(new ActorAddSkillCommand(0, nextId));
                Assert.That(progress.TrySetSkillUses(0, nextId, 7), Is.True);
            }
            progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 1));
            PlayerActorId? target = info.TargetRangeType == TargetRangeType.FirstPartySingle ? (PlayerActorId)0 : null;
            Assert.That(progress.TryUseFieldSkill(0, spell, target, out int rank, out string learnedSkill,
                out var effectTargets), Is.True);
            Assert.That(effectTargets, Is.EqualTo(new[] { (PlayerActorId)0 }));
            Assert.That(rank, Is.EqualTo(4));
            Assert.That(learnedSkill, Is.EqualTo(expectedKnown && !alreadyKnown ? gdb.SkillInfos[nextId].Name : null));
            var saved = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<int, PlayerProgressManager.ActorProgress>>(
                Newtonsoft.Json.JsonConvert.SerializeObject(progress.CaptureProgress()));
            progress.Execute(new ResetGameStateCommand());
            progress.RestoreProgress(saved);
            var skills = progress.CaptureBattleSkills(0);
            var current = skills.Single(skill => skill.Id == spell);
            Assert.That(current.Uses, Is.EqualTo(threshold));
            Assert.That(current.Level, Is.EqualTo(4));
            Assert.That(skills.Any(skill => skill.Id == nextId && skill.Mastered), Is.EqualTo(expectedKnown));
            if (expectedKnown)
                Assert.That(skills.Single(skill => skill.Id == nextId).Uses, Is.EqualTo(alreadyKnown ? 7 : 0));
        }

        [Test, Category("LocalGameData")]
        public void RealDatabaseSupportsAllPlayerDefaultsAndEquipmentTransactions()
        {
            CpkFileSystem fs = OpenBaseData();
            GdbFile gdb = ReadDatabase(fs);
            byte[] layout = fs.ReadAllBytes(FileConstants.DataScriptFolderVirtualPath + "combat.ini");
            var thresholds = new CombatConfigFileReader().Read(layout, 936).LevelExperienceTable;

            using var inventory = new InventoryManager(gdb.GameItemInfos);
            using var progress = new PlayerProgressManager(gdb.CombatActorInfos, gdb.GameItemInfos, null,
                inventory, gdb.SkillInfos, thresholds);

            foreach (PlayerActorId actor in ActorConstants.MainActorCombatActorIdMap.Keys)
            {
                int actorId = (int)actor;
                int defaultWeapon = progress.GetEquipment(actorId, EquipmentSlot.Weapon);
                Assert.That(progress.GetMaximumAttributes(actorId)[0], Is.Positive, actor.ToString());
                int replacement = gdb.GameItemInfos.Keys.OrderBy(id => id).First(id => id != defaultWeapon &&
                    progress.CanEquip(actorId, EquipmentSlot.Weapon, id));
                inventory.Execute(new InventoryAddItemCommand(replacement, 1));
                Assert.That(progress.TryEquipFromMenu(actorId, EquipmentSlot.Weapon, replacement), Is.True, actor.ToString());
                int notifications = 0;
                progress.WeaponChanged += CountChange;
                void CountChange(int id) => notifications++;

                Assert.That(progress.TryEquipFromMenu(actorId, EquipmentSlot.Weapon, 0), Is.False, actor.ToString());
                Assert.That(progress.GetEquipment(actorId, EquipmentSlot.Weapon), Is.EqualTo(replacement));
                Assert.That(inventory.GetQuantity(replacement), Is.Zero);
                Assert.That(notifications, Is.Zero);
                progress.WeaponChanged -= CountChange;
                Assert.That(progress.GetCurrentAttributes(actorId)[0], Is.Positive);
                Assert.That(progress.GetWeaponType(actorId), Is.EqualTo((int)gdb.GameItemInfos[replacement].WeaponType));
                Assert.That(progress.TryEquip(actorId, EquipmentSlot.Weapon, 0), Is.True);
                Assert.That(inventory.GetQuantity(replacement), Is.EqualTo(1));
                var emptySlot = progress.CaptureProgress();
                progress.RestoreProgress(emptySlot);
                Assert.That(progress.GetEquipment(actorId, EquipmentSlot.Weapon), Is.Zero);
                Assert.That(progress.TryEquipFromMenu(actorId, EquipmentSlot.Weapon, replacement), Is.True);
                Assert.That(progress.GetEquipment(actorId, EquipmentSlot.Weapon), Is.EqualTo(replacement));
                Assert.That(inventory.GetQuantity(replacement), Is.Zero);
            }
        }

        private static GameItemInfo Weapon(PlayerActorId actor, WeaponType type) => new()
        {
            Type = ItemType.Weapon,
            WeaponType = type,
            ModelName = ActorConstants.MainActorWeaponMap[ActorConstants.MainActorNameMap[(PlayerActorId)0]],
            ApplicableActors = new HashSet<PlayerActorId> { actor }
        };

        [Test]
        public void PermanentSceneRewardSurvivesLevelChangesAndSaveRestore()
        {
            using var progress = Create(new Dictionary<int, GameItemInfo>());
            int before = progress.GetMaximumAttributes(0)[(int)ActorAttributeType.Speed];
            progress.AddPermanentAttribute(0, (int)ActorAttributeType.Speed, 2);
            Assert.That(progress.GetCurrentAttributes(0)[(int)ActorAttributeType.Speed], Is.EqualTo(before + 2));
            var snapshot = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<int, PlayerProgressManager.ActorProgress>>(
                Newtonsoft.Json.JsonConvert.SerializeObject(progress.CaptureProgress()));
            progress.Execute(new ResetGameStateCommand());
            progress.RestoreProgress(snapshot);
            progress.Execute(new PlayerSetProgressCommand(0, 25, 0));
            Assert.That(progress.CaptureProgress()[0].BaseAttributeAdjustments[(int)ActorAttributeType.Speed], Is.EqualTo(2));
            Assert.That(progress.GetMaximumAttributes(0)[(int)ActorAttributeType.Speed], Is.EqualTo(
                progress.GetBaseAttributes(0, 25)[(int)ActorAttributeType.Speed] + 2));
        }

        private static PlayerProgressManager Create(IDictionary<int, GameItemInfo> items,
            InventoryManager inventory = null, IDictionary<int, SkillInfo> skills = null, int[] experienceThresholds = null,
            IReadOnlyList<int> skillOrder = null) => new(
            new Dictionary<int, CombatActorInfo>
            {
                [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]] = new() { Level = 1 }
            }, items, null, inventory, skills, experienceThresholds, skillOrder);
    }
}
