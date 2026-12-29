// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using UI;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator PawnshopUpgradeFreezesAllPoliciesBeforeBrowsingAndRoundTripsStock()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var pawnshop = Get<PawnshopManager>();
            var inventory = Get<InventoryManager>();
            var items = inventory.GetItemsInBagOrder().ToDictionary(item => item.Key, item => item.Value);
            items[6002] = 1;
            inventory.RestoreInventory(250001, items);
            pawnshop.Restore(new PawnshopState { Manage = 3 });
            Assert.That(pawnshop.TryInvest(250000), Is.True);
            PawnshopState upgraded = pawnshop.Capture();
            Assert.That(upgraded.Level, Is.EqualTo(2));
            Assert.That(upgraded.Manage, Is.EqualTo(3));
            Assert.That(upgraded.Visible, Is.Empty);
            Assert.That(upgraded.Stock.Keys, Is.EquivalentTo(new[] { 0, 1, 2, 3 }));
            Assert.That(upgraded.Purchased.Keys, Is.EquivalentTo(upgraded.Stock.Keys));
            foreach ((int mode, List<int> stock) in upgraded.Stock)
            {
                Assert.That(stock, Is.Not.Empty);
                Assert.That(stock, Has.No.Member(6002));
                Assert.That(upgraded.Purchased[mode], Is.Empty);
            }
            Assert.That(upgraded.IsValid(), Is.True);
            Assert.That(inventory.TryTake(6002, 1), Is.True);
            Assert.That(inventory.TryAdd(6008, 1), Is.True);
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(slots.Write(99, snapshot, save => (bool)Call(saves, "ValidateSnapshot", save)), Is.True);
            pawnshop.Restore(null);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                Get<MainMenu>().HideMenu, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "unopened pawnshop stock");
            Assert.That(JsonConvert.SerializeObject(pawnshop.Capture()), Is.EqualTo(JsonConvert.SerializeObject(upgraded)));
            Assert.That(pawnshop.TryInvest(1), Is.True);
            Assert.That(pawnshop.TryInvest(124999), Is.False);
            Assert.That(JsonConvert.SerializeObject(pawnshop.Capture().Stock), Is.EqualTo(JsonConvert.SerializeObject(upgraded.Stock)));
            AssertQaAudioMuted();
        }
    }
}
#endif
