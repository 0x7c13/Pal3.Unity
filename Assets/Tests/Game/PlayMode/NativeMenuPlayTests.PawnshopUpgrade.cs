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
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator PawnshopPreviewsNewServicesAndShowsRestFeedbackOnlyAfterResting()
        {
            yield return BootAndEnter();
            var pawnshop = Get<PawnshopManager>();
            var menu = Get<MainMenu>();
            PawnshopState saved = pawnshop.Capture();
            try
            {
                pawnshop.Restore(new PawnshopState { Investment = 45000 });
                pawnshop.OpenCurrentView();
                yield return null;
                Assert.That(OfferingText("Pawnshop grade hint"), Does.Contain($"{80000:N0}"));
                Assert.That(OfferingText("Pawnshop unlocks"), Does.Contain("收购死当物").And.Contain("古董陈列"));
                menu.CloseServiceMenu();
                yield return null;
                pawnshop.Restore(new PawnshopState { Investment = 500000 });
                pawnshop.OpenCurrentView();
                yield return null;
                Assert.That(OfferingText("Pawnshop grade hint"), Does.Contain("最高等级"));
                yield return Activate(ButtonFor("休息"), "touch");
                Assert.That(OfferingText("Pawnshop rested"), Does.Contain("已恢复"));
                yield return Activate(ButtonFor("经营方针"), "touch");
                yield return Activate(ButtonFor("短"), "touch");
                Assert.That(ButtonFor("★ 短").image.color, Is.Not.EqualTo(ButtonFor("长").image.color));
                yield return Activate(ButtonFor("返回当铺"), "pad");
                Assert.That(View().Content.GetComponentsInChildren<TMPro.TextMeshProUGUI>()
                    .Any(text => text.name == "Pawnshop rested"), Is.False);
            }
            finally
            {
                menu.CloseServiceMenu();
                pawnshop.Restore(saved);
            }
        }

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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PawnshopUpgradePreservesLegacyStockAndPurchasesUntilLevelChanges()
        {
            yield return BootAndEnter();
            var pawnshop = Get<PawnshopManager>();
            var inventory = Get<InventoryManager>();
            inventory.RestoreInventory(3, new Dictionary<int, int>());
            pawnshop.Restore(null);
            Assert.That(pawnshop.TryInvest(1), Is.True);
            Assert.That(pawnshop.Capture().Stock, Is.Empty, "Initial E rank has no stock until the first upgrade.");
            var legacy = new PawnshopState
            {
                Investment = 249998,
                Manage = 3,
                Stock = { [0] = new List<int> { 6201, 6202 }, [1] = new List<int>() },
                Purchased = { [0] = new HashSet<int> { 6201 } },
                Bought = { 6202 },
            };
            pawnshop.Restore(legacy);
            Assert.That(pawnshop.TryInvest(1), Is.True);
            pawnshop.OpenCurrentView();
            yield return null;
            yield return Activate(ButtonFor("收购死当物"), "mouse");
            PawnshopState current = pawnshop.Capture();
            Assert.That(current.Stock[3], Is.Not.Empty);
            Assert.That(current.Stock[0], Is.EqualTo(legacy.Stock[0]));
            Assert.That(current.Stock[1], Is.Empty);
            Assert.That(current.Purchased[0], Is.EquivalentTo(new[] { 6201, 6202 }));
            Assert.That(current.Bought, Is.Empty);
            Assert.That(current.IsValid(), Is.True);
            Get<MainMenu>().CloseServiceMenu();

            Assert.That(pawnshop.TryInvest(1), Is.True);
            PawnshopState upgraded = pawnshop.Capture();
            pawnshop.Restore(JsonConvert.DeserializeObject<PawnshopState>(JsonConvert.SerializeObject(upgraded)));
            upgraded = pawnshop.Capture();
            Assert.That(upgraded.Bought, Is.Empty);
            Assert.That(upgraded.Stock.Count, Is.EqualTo(4));
            Assert.That(upgraded.Stock[1], Is.Not.Empty);
            Assert.That(upgraded.Purchased.Values.SelectMany(ids => ids), Is.Empty);
            Assert.That(upgraded.Visible, Is.Empty);
            Assert.That(upgraded.IsValid(), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PawnshopUpgradeAntiquesAlreadyDrawnAreLimitedOncePerPolicy()
        {
            yield return BootAndEnter();
            var pawnshop = Get<PawnshopManager>();
            var inventory = Get<InventoryManager>();
            inventory.RestoreInventory(1000000, new Dictionary<int, int>());
            var state = new PawnshopState
            {
                Investment = 500000,
                Stock = { [0] = new List<int> { 6002 }, [1] = new List<int> { 6002 } },
            };
            // SetBuyData checks purchases in this policy only. It does not re-check
            // the player's antiques after MakeData has already drawn all four pools.
            for (int mode = 0; mode < 2; mode++)
            {
                state.Manage = mode;
                pawnshop.Restore(state);
                pawnshop.OpenCurrentView();
                yield return null;
                yield return Activate(ButtonFor("收购死当物"), "mouse");
                yield return Activate(ButtonFor("确认购买"), "mouse");
                Assert.That(inventory.GetQuantity(6002), Is.EqualTo(mode + 1));
                state = pawnshop.Capture();
                Assert.That(state.Purchased[mode], Is.EquivalentTo(new[] { 6002 }));
                Assert.That(state.IsValid(), Is.True);
                Get<MainMenu>().CloseServiceMenu();
                yield return null;
            }
            AssertQaAudioMuted();
        }
    }
}
#endif
