// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using UI;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using NUnit.Framework;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleRulesInstalledResourceGrantsOneActualItemAndPersistsTheEventState()
        {
            yield return BootAndEnter();
            using var scope = new TitleSaveSlotScope();
            var titles = Get<TitleAchievementManager>();
            var inventory = Get<InventoryManager>();
            var saves = Get<SaveManager>();
            var state = new TitleAchievementProgress();
            state.Counters[2] = 298;
            state.Counters[11] = 2999;
            titles.Restore(state);
            int medicineTitle = inventory.GetQuantity(6604);
            int physicalTitle = inventory.GetQuantity(6610);
            titles.RecordEvent(2);
            Assert.That(inventory.GetQuantity(6604), Is.EqualTo(medicineTitle));
            titles.RecordEvent(2);
            titles.RecordEvent(2);
            titles.RecordEvent(11);
            titles.RecordEvent(8);
            Assert.That(inventory.GetQuantity(6604), Is.EqualTo(medicineTitle + 1));
            Assert.That(inventory.GetQuantity(6610), Is.EqualTo(physicalTitle + 1));
            Assert.That(titles.Capture().LatestTitleIndex, Is.EqualTo(11));
            TitleAchievementProgress expected = titles.Capture();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            titles.Restore(null);
            var card = saves.GetSlotCardData(99);
            Assert.That(saves.TryLoadSlot(99, card.Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "earned title state restore");
            AssertTitleState(titles.Capture(), expected);
            Assert.That(inventory.GetQuantity(6604), Is.EqualTo(medicineTitle + 1));
            Assert.That(inventory.GetQuantity(6610), Is.EqualTo(physicalTitle + 1));
            titles.RecordEvent(2);
            titles.RecordEvent(12);
            Assert.That(inventory.GetQuantity(6604), Is.EqualTo(medicineTitle + 1));
            Assert.That(inventory.GetQuantity(6610), Is.EqualTo(physicalTitle + 1));
            Get<MainMenu>().HideMenu();
        }
    }
}
#endif
