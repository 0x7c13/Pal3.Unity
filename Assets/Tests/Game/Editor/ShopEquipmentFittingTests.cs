// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using GameSystems.Trading;
    using NUnit.Framework;

    public sealed class ShopEquipmentFittingTests
    {
        private InventoryManager _inventory;
        private PlayerProgressManager _progress;
        private TeamManager _team;
        private ShopEquipmentFitting _fitting;

        [SetUp]
        public void SetUp()
        {
            var items = new Dictionary<int, GameItemInfo>
            {
                [11] = Equipment(ItemType.Weapon, 20),
                [12] = Equipment(ItemType.Weapon),
                [13] = Equipment(ItemType.Wearable),
                [14] = Equipment(ItemType.Wearable, 20),
                [15] = new() { Type = ItemType.Healing },
            };
            _team = TestTeam.Create(0, 1);
            _inventory = new InventoryManager(items);
            _inventory.RestoreInventory(1000, new Dictionary<int, int> { [11] = 1, [13] = 2 });
            _progress = new PlayerProgressManager(new Dictionary<int, CombatActorInfo>
            {
                [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]] = new() { Level = 1 },
                [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)1]] = new() { Level = 1 }
            }, items, _team, _inventory);
            _fitting = new ShopEquipmentFitting();
            Assert.That(_progress.TryEquip(0, EquipmentSlot.Weapon, 11), Is.True);
            Assert.That(_progress.TryEquip(0, EquipmentSlot.Accessory1, 13), Is.True);
            _progress.Execute(new ActorSetAttributeToFullCommand(0, 0));
        }

        [TearDown]
        public void TearDown()
        {
            _progress.Dispose();
            _inventory.Dispose();
        }

        private static GameItemInfo Equipment(ItemType type, short hp = 0) => new()
        {
            Type = type,
            ApplicableActors = type == ItemType.Weapon
                ? new HashSet<PlayerActorId> { (PlayerActorId)0 }
                : new HashSet<PlayerActorId> { (PlayerActorId)0, (PlayerActorId)1 },
            AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
            {
                [ActorAttributeType.Hp] = new() { Type = AttributeImpactType.Absolute, Value = hp }
            }
        };

        [Test]
        public void TrialSupportsBothAccessorySlotsReplacementUndoAndSmallerOrders()
        {
            _fitting.SetQuantity(14, 2);
            _fitting.SetQuantity(13, 1);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory1, 14), Is.True);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory2, 14), Is.True);
            Assert.That(_fitting.TryToggle(_progress, 1, EquipmentSlot.Accessory1, 14), Is.False);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory2, 13), Is.True);
            Assert.That(_fitting.AssignedCount(14), Is.EqualTo(1));
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory2, 13), Is.True);
            Assert.That(_fitting.AssignedCount(13), Is.Zero);
            Assert.That(_fitting.TryToggle(_progress, 1, EquipmentSlot.Accessory2, 14), Is.True);
            _fitting.SetQuantity(14, 1);
            Assert.That(_fitting.FittedItem(1, EquipmentSlot.Accessory2), Is.Zero);
            Assert.That(_fitting.FittedItem(0, EquipmentSlot.Accessory1), Is.EqualTo(14));
            _fitting.SetQuantity(14, 0);
            Assert.That(_fitting.AssignedCount(14), Is.Zero);
            _fitting.Clear();
            Assert.That(_fitting.TryToggle(_progress, 1, EquipmentSlot.Accessory2, 13), Is.False);
            Assert.That(_progress.GetEquipment(0, EquipmentSlot.Accessory1), Is.EqualTo(13));
            Assert.That(_inventory.GetTotalMoney(), Is.EqualTo(1000));
            Assert.That(_inventory.GetQuantity(13), Is.EqualTo(1));
        }

        [Test]
        public void MixedOrderCommitsOnlyReservedCopiesAndReturnsOldGearBeforeNotifying()
        {
            _fitting.SetQuantity(12, 1);
            _fitting.SetQuantity(14, 3);
            Assert.That(_fitting.TryToggle(_progress, 1, EquipmentSlot.Weapon, 12), Is.False);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Hat, 12), Is.False);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Weapon, 12), Is.True);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory1, 14), Is.True);
            Assert.That(_fitting.TryToggle(_progress, 1, EquipmentSlot.Accessory2, 14), Is.True);
            int hp = _progress.GetCurrentAttributes(0)[0];
            int changes = 0;
            _progress.WeaponChanged += actor =>
            {
                changes++;
                Assert.That(actor, Is.Zero);
                Assert.That(_inventory.GetQuantity(11), Is.EqualTo(1));
                Assert.That(_progress.GetEquipment(1, EquipmentSlot.Accessory2), Is.EqualTo(14));
            };
            var order = new Dictionary<int, int> { [12] = 1, [14] = 3, [15] = 2 };
            Assert.That(_fitting.CanReturnEquipment(_inventory), Is.True);
            Assert.That(_fitting.TryBuy(_inventory, order, 321), Is.True);
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(_progress.GetCurrentAttributes(0)[0], Is.EqualTo(hp));
            Assert.That(_progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(12));
            Assert.That(_progress.GetEquipment(0, EquipmentSlot.Accessory1), Is.EqualTo(14));
            Assert.That(_inventory.GetQuantity(12), Is.Zero);
            Assert.That(_inventory.GetQuantity(13), Is.EqualTo(2));
            Assert.That(_inventory.GetQuantity(14), Is.EqualTo(1));
            Assert.That(_inventory.GetQuantity(15), Is.EqualTo(2));
            Assert.That(_inventory.GetTotalMoney(), Is.EqualTo(679));
            Assert.That(_fitting.AssignedCount(14), Is.Zero);
        }

        [Test]
        public void InvalidOrStaleOrdersKeepEquipmentCartAndBagUntouched()
        {
            _fitting.SetQuantity(13, 2);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory1, 13), Is.True);
            Assert.That(_fitting.TryToggle(_progress, 1, EquipmentSlot.Accessory2, 13), Is.True);
            var order = new Dictionary<int, int> { [13] = 2 };
            Assert.That(_fitting.TryBuy(_inventory, order, 1001), Is.False);
            Assert.That(_fitting.TryBuy(_inventory, new Dictionary<int, int> { [13] = 1 }, 50), Is.False);
            _team.RestoreFormation(new Dictionary<int, int> { [0] = 0 });
            Assert.That(_fitting.TryBuy(_inventory, order, 50), Is.False);
            Assert.That(_fitting.AssignedCount(13), Is.EqualTo(2));
            Assert.That(_inventory.GetQuantity(13), Is.EqualTo(1));
            Assert.That(_inventory.GetTotalMoney(), Is.EqualTo(1000));
            Assert.That(_progress.GetEquipment(1, EquipmentSlot.Accessory2), Is.Zero);
            _fitting.Clear();
            Assert.That(_fitting.TryBuy(_inventory, order, 50), Is.True);
            Assert.That(_inventory.GetQuantity(13), Is.EqualTo(3));
        }

        [Test]
        public void PreviewComparesTheCandidateAgainstTheCurrentTrialSlotWithoutChangingTheActor()
        {
            int[] before = _progress.GetMaximumAttributes(0);
            _fitting.SetQuantity(14, 2);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory1, 14), Is.True);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory2, 14), Is.True);
            Assert.That(_fitting.PreviewDeltas(0, EquipmentSlot.Accessory1, 14), Is.All.EqualTo(0));
            Assert.That(_fitting.PreviewDeltas(0, EquipmentSlot.Accessory2, 13)[0], Is.EqualTo(-20));
            Assert.That(_fitting.PreviewDeltas(1, EquipmentSlot.Accessory2, 13), Is.Null);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory2, 14), Is.True);
            Assert.That(_fitting.PreviewDeltas(0, EquipmentSlot.Accessory2, 14)[0], Is.EqualTo(20));
            Assert.That(_progress.GetMaximumAttributes(0), Is.EqualTo(before));
            Assert.That(_progress.GetEquipment(0, EquipmentSlot.Accessory1), Is.EqualTo(13));
            Assert.That(_progress.GetEquipment(0, EquipmentSlot.Accessory2), Is.Zero);
        }

        [Test]
        public void ReturningAndFittingTheSameItemUsesOnlyOneRemainingBagSpace()
        {
            _inventory.RestoreInventory(500, new Dictionary<int, int> { [13] = 98 });
            var order = new Dictionary<int, int> { [13] = 1, [14] = 1 };
            _fitting.SetQuantity(13, 1);
            _fitting.SetQuantity(14, 1);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Accessory1, 14), Is.True);
            Assert.That(_fitting.CanReturnEquipment(_inventory), Is.False);
            Assert.That(_fitting.TryBuy(_inventory, order, 50), Is.False);
            Assert.That(_inventory.GetQuantity(13), Is.EqualTo(98));
            Assert.That(_fitting.TryToggle(_progress, 1, EquipmentSlot.Accessory2, 13), Is.True);
            Assert.That(_fitting.CanReturnEquipment(_inventory), Is.True);
            Assert.That(_fitting.TryBuy(_inventory, order, 50), Is.True);
            Assert.That(_inventory.GetQuantity(13), Is.EqualTo(99));
            Assert.That(_inventory.GetQuantity(14), Is.Zero);
            Assert.That(_inventory.GetTotalMoney(), Is.EqualTo(450));
            Assert.That(_progress.GetEquipment(0, EquipmentSlot.Accessory1), Is.EqualTo(14));
            Assert.That(_progress.GetEquipment(1, EquipmentSlot.Accessory2), Is.EqualTo(13));
        }

        [TestCase(99)]
        [TestCase(100)]
        [TestCase(int.MaxValue)]
        public void ReturningAnOverflowingStackCannotTakePaymentOrChangeWeapon(int owned)
        {
            _inventory.RestoreInventory(500, new Dictionary<int, int> { [11] = owned });
            _fitting.SetQuantity(12, 1);
            Assert.That(_fitting.TryToggle(_progress, 0, EquipmentSlot.Weapon, 12), Is.True);
            Assert.That(_fitting.CanReturnEquipment(_inventory), Is.False);
            Assert.That(_fitting.TryBuy(_inventory, new Dictionary<int, int> { [12] = 1 }, 20), Is.False);
            Assert.That(_inventory.GetQuantity(11), Is.EqualTo(owned));
            Assert.That(_inventory.GetQuantity(12), Is.Zero);
            Assert.That(_inventory.GetTotalMoney(), Is.EqualTo(500));
            Assert.That(_progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(11));
        }
    }
}
#endif
