// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SwappingWeaponsKeepsTheCurrentPartOfTheEquipmentList()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            int worn = progress.GetEquipment(0, EquipmentSlot.Weapon);
            int[] weapons = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Weapon && item.Id != worn)
                .Select(item => (int)item.Id).ToArray();
            int weapon = weapons.First(id => progress.CanEquip(0, EquipmentSlot.Weapon, id));
            var bag = weapons.Where(id => id != weapon).Take(15).ToDictionary(id => id, _ => 1);
            bag.Add(weapon, 1);
            inventory.RestoreInventory(0, bag);
            menu.ShowMenu();
            menu.ShowNativeEquipment((PlayerActorId)0, EquipmentSlot.Weapon, selected: weapon);
            yield return null;
            yield return Activate(NamedRow("EquipSort 默认排序"), "mouse");
            ScrollRect List() => View().Scrolls.Single(s => s.name == "EquipScroll");
            Assert.That(List().verticalNormalizedPosition, Is.LessThan(.01f));
            yield return Activate(NamedRow("EquipRow " + weapon), "pad");
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(weapon));
            Assert.That(List().verticalNormalizedPosition, Is.LessThan(.01f));
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject,
                Is.EqualTo(NamedRow("EquipRow " + inventory.GetItemsInBagOrder().Last().Key).gameObject));

            // The player can scroll away from the selected candidate before tapping the action.
            List().verticalNormalizedPosition = 1f;
            yield return null;
            yield return Activate(ButtonFor("填补空装备栏"), "touch");
            Assert.That(List().content.anchoredPosition.y, Is.EqualTo(0f).Within(.5f));

            var selected = (RectTransform)NamedRow("EquipRow " + inventory.GetItemsInBagOrder().Last().Key).transform;
            float top = -selected.anchoredPosition.y;
            var fill = ButtonFor("填补空装备栏");
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(fill.gameObject);
            List().content.anchoredPosition = Vector2.up * (top - List().viewport.rect.height + 4f);
            yield return null;
            yield return Activate(fill, "pad");
            selected = (RectTransform)NamedRow("EquipRow " + inventory.GetItemsInBagOrder().Last().Key).transform;
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.EqualTo(selected.gameObject));
            Assert.That(List().content.anchoredPosition.y + List().viewport.rect.height,
                Is.GreaterThanOrEqualTo(top + selected.rect.height - .5f));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InspectingAnotherPartyMemberKeepsTheSelectedMedicineInPlace()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            Get<TeamManager>().AddActor((PlayerActorId)1);
            var bag = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Healing)
                .Take(20).ToDictionary(item => (int)item.Id, _ => 1);
            Get<InventoryManager>().RestoreInventory(0, bag);
            menu.ShowMenu();
            menu.ShowNativeInventory();
            yield return null;
            ScrollRect list = View().Scrolls.Single(s => s.name == "ItemScroll");
            list.verticalNormalizedPosition = 0f;
            yield return null;
            Button medicine = list.content.GetComponentsInChildren<Button>()[^5];
            string rowName = medicine.name;
            yield return Activate(medicine, "touch");
            float y = medicine.transform.position.y;
            yield return Activate(NamedRow("SidebarRole 1"), "touch");
            Assert.That(NamedRow(rowName).transform.position.y, Is.EqualTo(y).Within(1f));
            Assert.That(NamedRow(rowName).transform.Find("SelectHighlight").GetComponent<Image>().enabled, Is.True);
            View().ActorRequested(-1);
            yield return null;
            Assert.That(NamedRow(rowName).transform.position.y, Is.EqualTo(y).Within(1f));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ReturningFromSpellTargetsKeepsTheSelectedSpellInPlace()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            foreach (int id in new[] { 301, 302, 303, 304, 305, 321, 322, 323, 324, 325, 4101, 4102, 4103, 4104 })
                progress.Execute(new ActorAddSkillCommand(0, id));
            progress.Execute(new TeamSetAttributeToFullCommand());
            progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 1));
            menu.ShowMenu();
            menu.ShowNativeSkills(0, selected: 324);
            yield return null;
            yield return Activate(ButtonFor("全部"), "mouse");
            View().Scrolls.Single(s => s.name == "SkillScroll").verticalNormalizedPosition = 0f;
            yield return null;
            yield return Activate(NamedRow("SkillRow 324"), "touch");
            float y = NamedRow("SkillRow 324").transform.position.y;
            yield return Activate(ButtonFor("施放"), "touch");
            yield return Activate(ButtonFor("返回"), "touch");
            Assert.That(NamedRow("SkillRow 324").transform.position.y, Is.EqualTo(y).Within(1f));

            View().Scrolls.Single(s => s.name == "SkillScroll").verticalNormalizedPosition = 1f;
            yield return null;
            yield return Activate(ButtonFor("施放"), "touch");
            yield return Activate(ButtonFor("返回"), "touch");
            Assert.That(View().Scrolls.Single(s => s.name == "SkillScroll").content.anchoredPosition.y, Is.EqualTo(0f).Within(.5f));

            // Leave just the top of the spell visible and use a gamepad to return.
            var skills = View().Scrolls.Single(s => s.name == "SkillScroll");
            var spell = (RectTransform)NamedRow("SkillRow 324").transform;
            float top = -spell.anchoredPosition.y;
            skills.content.anchoredPosition = Vector2.up * (top - skills.viewport.rect.height + 4f);
            yield return null;
            yield return Activate(ButtonFor("施放"), "touch");
            yield return Activate(ButtonFor("返回"), "pad");
            skills = View().Scrolls.Single(s => s.name == "SkillScroll");
            spell = (RectTransform)NamedRow("SkillRow 324").transform;
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.EqualTo(spell.gameObject));
            Assert.That(skills.content.anchoredPosition.y + skills.viewport.rect.height,
                Is.GreaterThanOrEqualTo(top + spell.rect.height - .5f));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LastMedicineReturnsToTheSamePartOfTheBag()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            int medicine = SingleTargetHealingMedicine(progress);
            var bag = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Healing && item.Id != medicine)
                .Take(15).ToDictionary(item => (int)item.Id, _ => 1);
            int neighbour = bag.Keys.Last();
            bag.Add(medicine, 1);
            inventory.RestoreInventory(0, bag);
            progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 1));
            menu.ShowMenu();
            menu.ShowNativeInventory(selected: medicine);
            yield return null;
#if PAL3
            yield return Activate(NamedRow("Sort 默认排序"), "mouse");
#elif PAL3A
            yield return Activate(NamedRow("Sort 使用序"), "mouse");
#endif
            ScrollRect Bag() => View().Scrolls.Single(s => s.name == "ItemScroll");
            Assert.That(Bag().verticalNormalizedPosition, Is.LessThan(.01f));

            // Only the top edge of the medicine is visible when the gamepad takes over.
            var row = (RectTransform)NamedRow("ItemRow " + medicine).transform;
            float top = -row.anchoredPosition.y;
            Bag().content.anchoredPosition = Vector2.up * (top - Bag().viewport.rect.height + 4f);
            yield return null;
            yield return Activate(ButtonFor("使用"), "touch");
            yield return Activate(ButtonFor("返回"), "pad");
            row = (RectTransform)NamedRow("ItemRow " + medicine).transform;
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.EqualTo(row.gameObject));
            Assert.That(Bag().content.anchoredPosition.y + Bag().viewport.rect.height,
                Is.GreaterThanOrEqualTo(top + row.rect.height - .5f));

            yield return Activate(ButtonFor("使用"), "touch");
            yield return Activate(ButtonFor(progress.GetName(0)), "touch");
            Assert.That(inventory.GetQuantity(medicine), Is.Zero);
            yield return Activate(ButtonFor("返回"), "pad");
            Assert.That(Bag().verticalNormalizedPosition, Is.LessThan(.01f));
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject,
                Is.EqualTo(NamedRow("ItemRow " + neighbour).gameObject));
            menu.HideMenu();
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MedicineOrderSurvivesDepletionAndMatchesShopSales()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            int[] ids = { 6201, 6202, 6203, 6205, 6206, 6207 };
            inventory.RestoreInventory(0, ids.Reverse().ToDictionary(id => id, _ => 1));
            menu.ShowMenu();
            menu.ShowNativeInventory();
            yield return null;

            void CheckRows(IEnumerable<int> expected)
            {
                var rows = View().Content.GetComponentsInChildren<Button>()
                    .Where(b => b.name.StartsWith("ItemRow ", StringComparison.Ordinal));
                Assert.That(rows.Select(b => b.name), Is.EqualTo(expected.Select(id => "ItemRow " + id)));
            }

            CheckRows(ids);
            Assert.That(inventory.TryTake(6203, 1), Is.True);
            Assert.That(inventory.TryAdd(6203, 1), Is.True);
            menu.ShowNativeInventory();
            yield return null;
            CheckRows(ids);
            yield return Activate(NamedRow("Sort 使用序"), "mouse");
            var bagOrder = inventory.GetItemsInBagOrder().Select(pair => pair.Key).ToArray();
            CheckRows(bagOrder);
            menu.HideMenu();
            menu.ShowMenu();
            menu.ShowNativeInventory();
            yield return null;
            CheckRows(bagOrder);
            menu.Execute(new ResetGameStateCommand());
            menu.ShowMenu();
            menu.ShowNativeInventory();
            yield return null;
            CheckRows(ids);
            yield return Activate(NamedRow("Sort 使用序"), "mouse");
            CheckRows(bagOrder);
            yield return Activate(NamedRow("Sort 功能排序"), "mouse");
            CheckRows(ids);
            menu.HideMenu();
            Get<State.GameStateManager>().TryGoToState(State.GameState.Gameplay);
            Pal3.Instance.Execute(new UIShowDealerMenuCommand(@"DealScript\WeaponShop\q02weapon.txt"));
            yield return null;
            yield return null;
            yield return Activate(ButtonFor("出售"), "mouse");
            yield return Activate(ButtonFor("恢复"), "mouse");
            var items = Get<GameResourceProvider>().GetGameItemInfos();
            Assert.That(TradeScrollRows().Select(row => row.name), Is.EqualTo(ids.Select(id => items[id].Name)));
            Assert.That(inventory.GetItemsInBagOrder().Last().Key, Is.EqualTo(6203));
            menu.CloseServiceMenu();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InventoryAndEquipmentRespectVariantSortingAndMedicineAvailability()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            inventory.RestoreInventory(0, new Dictionary<int, int>
            {
                [6205] = 3,
                [6201] = 1,
                [6202] = 2,
                [82112] = 1,
                [82102] = 1,
                [82111] = 1,
            });
            progress.Execute(new TeamSetAttributeToFullCommand());
            menu.ShowMenu();
            menu.ShowNativeInventory(selected: 6201);
            yield return null;

            void CheckSortStrip(string prefix)
            {
                RectTransform[] buttons = View().Content.GetComponentsInChildren<Button>()
                    .Where(b => b.name.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(b => (RectTransform)b.transform).OrderBy(b => b.anchoredPosition.x).ToArray();
#if PAL3
                Assert.That(buttons.Length, Is.EqualTo(4));
#elif PAL3A
                Assert.That(buttons.Length, Is.EqualTo(3));
#endif
                for (int i = 1; i < buttons.Length; i++)
                {
                    RectTransform previous = buttons[i - 1];
                    Assert.That(buttons[i].anchoredPosition.x + buttons[i].rect.xMin,
                        Is.GreaterThan(previous.anchoredPosition.x + previous.rect.xMax));
                }
            }

            void CheckOrder(string prefix, params int[] ids)
            {
                string[] rows = View().Content.GetComponentsInChildren<Button>()
                    .Where(b => b.name.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(b => b.name).ToArray();
                Assert.That(rows, Is.EqualTo(ids.Select(id => prefix + id).ToArray()));
            }

            Color NameColor() => NamedRow("ItemRow 6201").transform.Find("Name").GetComponent<TextMeshProUGUI>().color;
            CheckSortStrip("Sort ");
#if PAL3
            Assert.That(NamedRow("使用").interactable, Is.False);
            Assert.That(NameColor(), Is.EqualTo(MainMenu.NativeDisabledRowInk));
            using (var sounds = new OperationFeedbackSoundProbe())
            {
                yield return ActivatePointer((RectTransform)NamedRow("ItemRow 6201").transform, "touch");
                sounds.ExpectOnce("wa002");
                yield return ActivatePointer((RectTransform)NamedRow("ItemRow 6201").transform, "mouse");
                sounds.ExpectOnce("wa002");
                yield return ActivatePointer((RectTransform)NamedRow("使用").transform, "touch");
                sounds.ExpectOnce("wa004");
                yield return Activate(NamedRow("ItemRow 6201"), "pad");
                sounds.ExpectOnce("wa004");
            }
            Assert.That(View().Title, Is.EqualTo("物品"));
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(1));
#elif PAL3A
            Assert.That(NamedRow("使用").interactable, Is.True);
            Assert.That(NameColor(), Is.EqualTo(MainMenu.NativeInk));
#endif
            int wounded = (int)Get<TeamManager>().GetActorsInMenuOrder().Last();
            progress.Execute(new ActorSetAttributeValueCommand(wounded, (int)ActorAttributeType.Hp, 1));
            menu.ShowNativeInventory(selected: 6201);
            yield return null;
            Assert.That(NamedRow("使用").interactable, Is.True);
            Assert.That(NameColor(), Is.EqualTo(MainMenu.NativeInk));
            yield return Activate(NamedRow("Sort 价格排序"), "mouse");
#if PAL3
            CheckOrder("ItemRow ", 6201, 6205, 6202);
            yield return Activate(NamedRow("Sort 功能排序"), "mouse");
            CheckOrder("ItemRow ", 6201, 6202, 6205);
            yield return Activate(NamedRow("Sort 可用优先"), "mouse");
            CheckOrder("ItemRow ", 6202, 6201, 6205);
#elif PAL3A
            CheckOrder("ItemRow ", 6202, 6205, 6201);
            yield return Activate(NamedRow("Sort 功能排序"), "mouse");
            CheckOrder("ItemRow ", 6201, 6202, 6205);
#endif
            menu.ShowNativeEquipment(0, EquipmentSlot.Weapon);
            yield return null;
            CheckSortStrip("EquipSort ");
            yield return Activate(NamedRow("EquipSort 价格排序"), "mouse");
#if PAL3
            CheckOrder("EquipRow ", 82111, 82102, 82112);
            yield return Activate(NamedRow("EquipSort 功能排序"), "mouse");
            CheckOrder("EquipRow ", 82102, 82111, 82112);
#elif PAL3A
            CheckOrder("EquipRow ", 82112, 82111, 82102);
#endif
            yield return Activate(NamedRow("EquipSort 属性排序"), "mouse");
#if PAL3
            // Long Kui's two 20-attack weapons tie ahead of the 10-attack blade.
            CheckOrder("EquipRow ", 82102, 82112, 82111);
#elif PAL3A
            CheckOrder("EquipRow ", 82112, 82111, 82102);
#endif
            menu.HideMenu();
            AssertQaAudioMuted();
        }
    }
}
