// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private static string OfferingText(string name) =>
            View().Content.GetComponentsInChildren<TextMeshProUGUI>().Single(label => label.name == name).text;

        private static void EnableSwordOfferings()
        {
            var crafting = Get<CraftingManager>();
            var state = crafting.Capture();
            state.SwordPurifyingEnabled = true;
            state.SwordFacesKnown = true;
            state.PurifiedFaces = 0;
            crafting.Restore(state);
            Get<PlayerProgressManager>().Execute(new PlayerSetProgressCommand(0, 60, 6603));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SwordOfferingsKeepTheTouchedRowInPlaceWhileChangingQuantity()
        {
            yield return BootAndEnter();
            EnableSwordOfferings();
            var bag = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => CraftingManager.IsSwordOffering(item) && item.Price > 0 && item.AncientValue <= 100)
                .GroupBy(item => item.Name).Take(16).ToDictionary(group => (int)group.First().Id, _ => 2);
            bag.Add(6408, 1);
            Get<InventoryManager>().RestoreInventory(100, bag);
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            yield return null;
            yield return Activate(ButtonFor("魔剑"), "touch");
            yield return Activate(ButtonFor("水 · 阴面"), "touch");

            var list = View().Scrolls.Single(scroll => scroll.name == "Sword offerings");
            list.verticalNormalizedPosition = 0f;
            yield return null;
            string name = OfferingText("Offer name 11");
            float RowY() => ButtonFor("增加 " + name).transform.position.y;
            float y = RowY();
            yield return Activate(ButtonFor("增加 " + name), "touch");
            Assert.That(OfferingText("Offer count 11"), Is.EqualTo("1/2"));
            Assert.That(RowY(), Is.EqualTo(y).Within(1f), "A second tap must hit the same item.");
            yield return Activate(ButtonFor("增加 " + name), "touch");
            Assert.That(OfferingText("Offer count 11"), Is.EqualTo("2/2"));
            yield return Activate(ButtonFor("减少 " + name), "mouse");
            Assert.That(RowY(), Is.EqualTo(y).Within(1f));
            yield return Activate(ButtonFor("减少 " + name), "mouse");
            Assert.That(OfferingText("Offer count 11"), Is.EqualTo("0/2"));
            Assert.That(RowY(), Is.EqualTo(y).Within(1f));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SwordOfferingsKeepSelectionsAndPreviewAcrossIndependentSorts()
        {
            yield return BootAndEnter();
            EnableSwordOfferings();
            var inventory = Get<InventoryManager>();
            var items = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => CraftingManager.IsSwordOffering(item) && item.Price > 0 && item.AncientValue <= 100)
                .GroupBy(item => item.Type).Select(group => group.OrderBy(item => item.Price).First())
                .OrderByDescending(item => item.Price).ToArray();
            Assert.That(items.Length, Is.EqualTo(5));
            var bag = items.ToDictionary(item => (int)item.Id, _ => 2);
            bag.Add(6408, 1);
            inventory.RestoreInventory(100, bag);

            var menu = Get<MainMenu>();
            menu.ShowMenu();
            yield return null;
            yield return Activate(ButtonFor("魔剑"), "touch");
            yield return Activate(ButtonFor("水 · 阴面"), "touch");
            yield return Activate(ButtonFor("按价格"), "mouse");
            Assert.That(OfferingText("Offer price 0"), Is.EqualTo((items.Last().Price / 2).ToString()));
            yield return Activate(ButtonFor("已选"), "touch");
            yield return Activate(ButtonFor("按古值"), "touch");
            yield return Activate(ButtonFor("返回魔剑"), "mouse");
            yield return Activate(ButtonFor("水 · 阴面"), "mouse");
            Assert.That(OfferingText("Offer name 0"), Is.EqualTo(items.First().Name),
                "Reopening the same face starts with all equipment in bag order.");
            var staleSort = ButtonFor("按价格");
            ButtonFor("增加 " + items.First().Name).onClick.Invoke();
            staleSort.onClick.Invoke();
            Assert.That(OfferingText("Offer count 0"), Is.EqualTo("1/2"),
                "Controls from the previous page must not rewind a new selection in the same frame.");
            yield return null;
            string name = items.First().Name;
            yield return Activate(ButtonFor("增加 " + name), "pad");
            yield return Activate(ButtonFor("已选"), "pad");
            Assert.That(OfferingText("Offer count 0"), Is.EqualTo("2/2"));
            yield return Activate(ButtonFor("减少 " + name), "pad");
            Assert.That(OfferingText("Offer count 0"), Is.EqualTo("1/2"));
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("减少 " + name).gameObject));
            yield return Activate(ButtonFor("减少 " + name), "pad");
            Assert.That(OfferingText("No offerings"), Does.Contain("尚未选择"));
            yield return Activate(ButtonFor("全部"), "mouse");
            yield return Activate(ButtonFor("增加 " + name), "mouse");
            yield return Activate(ButtonFor("清空祭品"), "mouse");
            yield return Activate(ButtonFor("按价格"), "mouse");
            foreach (var item in items.Take(2))
                yield return Activate(ButtonFor("增加 " + item.Name), "touch");
            string preview = OfferingText("Sword preview");
            string total = OfferingText("Ancient meter");
            yield return Activate(ButtonFor("已选"), "mouse");
            yield return Activate(ButtonFor("按古值"), "mouse");
            Assert.That(OfferingText("Offer gu 0"), Is.EqualTo(items.Take(2).Min(item => item.AncientValue).ToString()));
            Assert.That(OfferingText("Offer count 1"), Is.EqualTo("1/2"));
            yield return Activate(ButtonFor("武器"), "mouse");
            Assert.That(OfferingText("Offer name 0"), Is.EqualTo(items.Single(item => item.Type == ItemType.Weapon).Name));
            yield return Activate(ButtonFor("全部"), "mouse");
            Assert.That(OfferingText("Offer price 0"), Is.EqualTo((items.Last().Price / 2).ToString()));
            Assert.That(OfferingText("Ancient meter"), Is.EqualTo(total));
            Assert.That(OfferingText("Sword preview"), Is.EqualTo(preview));
            Assert.That(inventory.GetAllItems(), Is.EquivalentTo(bag));
            yield return Activate(ButtonFor("确认净化"), "mouse");
            Assert.That(inventory.GetQuantity(6408), Is.Zero);
            foreach (var item in items)
                Assert.That(inventory.GetQuantity((int)item.Id), Is.EqualTo(items.Take(2).Any(x => x.Id == item.Id) ? 1 : 2));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SwordOfferingsKeepTwoDigitCountsAndThreeDigitAncientValuesVisible()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            yield return null;
            try
            {
                menu.NativeRenderSwordPurify(new MainMenu.NativeSwordPurifyModel
                {
                    Face = 0,
                    ElementName = "水",
                    SideName = "阴面",
                    AncientTotal = 297,
                    Candidates = new[]
                    {
                        new MainMenu.NativeSwordOfferingItem
                        {
                            ItemId = 82101, Type = ItemType.Weapon, Name = "长弓",
                            AncientValue = 3, Owned = 99, Selected = 99, Price = 100,
                        },
                        new MainMenu.NativeSwordOfferingItem
                        {
                            ItemId = 82102, Type = ItemType.Weapon, Name = "铁胎弓",
                            AncientValue = 300, Owned = 10, Selected = 0, Price = 58000,
                        },
                    },
                    Back = menu.HideMenu,
                });
                yield return null;
                foreach (var (name, expected) in new[]
                    { ("Offer count 0", "99/99"), ("Offer gu 1", "300"), ("Offer price 1", "29000") })
                {
                    var label = View().Content.GetComponentsInChildren<TextMeshProUGUI>().Single(text => text.name == name);
                    label.ForceMeshUpdate();
                    Assert.That(label.text, Is.EqualTo(expected));
                    Assert.That(label.isTextOverflowing, Is.False, name);
                    Assert.That(label.textInfo.characterCount, Is.EqualTo(expected.Length), name);
                }
                Capture(View(), "Sword-offerings-columns");
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PawnshopPeriodLengthsUseExistingDividendIndices()
        {
            yield return BootAndEnter();
            var pawnshop = Get<PawnshopManager>();
            pawnshop.Restore(new PawnshopState { Investment = 250000 });
            pawnshop.OpenCurrentView();
            yield return null;
            Assert.That(OfferingText("Pawnshop stats"), Does.Contain("当期：普通"));
            yield return Activate(ButtonFor("经营方针"), "mouse");
            yield return Activate(ButtonFor("短"), "mouse");
            Assert.That(pawnshop.Capture().Period, Is.EqualTo(2));
            yield return Activate(ButtonFor("长"), "mouse");
            Assert.That(pawnshop.Capture().Period, Is.Zero);
            yield return Activate(ButtonFor("返回当铺"), "mouse");
            Assert.That(OfferingText("Pawnshop stats"), Does.Contain("当期：长"));
            Assert.That(pawnshop.Capture().Accrual, Is.EqualTo(1));
            Assert.That(pawnshop.Capture().Unhock, Is.EqualTo(1));
            Get<MainMenu>().CloseServiceMenu();
            AssertQaAudioMuted();
        }
    }
}
#endif
