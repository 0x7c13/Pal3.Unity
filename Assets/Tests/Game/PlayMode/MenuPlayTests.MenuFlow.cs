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
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using UI;
    using UI.Party;
    using UI.Saves;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        private static readonly string[] MenuInputs = { "mouse", "touch", "keyboard", "gamepad" };

        private static IEnumerator MenuPress(object screen, string input, object action,
            Key key = Key.Enter, GamepadButton button = GamepadButton.South)
        {
            yield return null;
            yield return null;
            if (input == "keyboard")
                yield return NaturalOpeningKey(key);
            else if (input == "gamepad")
            {
                var pad = Gamepad.current;
                if (pad == null || pad.native)
                    pad = CreateTestDevice<Gamepad>();
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
            }
            else
            {
                var root = ((MonoBehaviour)screen).GetComponent<UIDocument>().rootVisualElement;
                var target = root.Query<VisualElement>().ToList().FirstOrDefault(e => e.enabledInHierarchy &&
                    (action is string id ? e.userData?.ToString() == id : Equals(e.userData, action)));
                Assert.That(target, Is.Not.Null, $"{input}: {action}");
                var center = target.worldBound.center;
                yield return ActivatePoint(new Vector2(center.x, Screen.height - center.y), input);
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SpellListShowsNumericRanksAndCoversEachPortraitMask()
        {
            yield return BootAndEnter();
            for (int i = 0; i < 5; i++)
                Get<TeamManager>().AddActor((PlayerActorId)i);
            var progress = Get<PlayerProgressManager>();
            progress.Execute(new ActorAddSkillCommand(0, 302));
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            foreach (var size in new[] { new Vector2Int(1440, 1080), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                var restore = SetRenderSize(size);
                try
                {
                    yield return null;
                    menu.ShowSpells(0, selected: 302);
                    yield return null;
                    yield return null;
                    var screen = Field(menu, "_party");
                    var profile = (VisualElement)Field(screen, "_profile");
                    var circles = profile.Query<VisualElement>(className: "member").ToList();
                    Assert.That(circles.Count, Is.EqualTo(5));
                    foreach (var circle in circles)
                    {
                        var portrait = circle.Q<Image>();
                        var bounds = portrait.parent.worldBound;
                        Assert.That(bounds.height, Is.Positive);
                        Assert.That(portrait.worldBound.yMax, Is.AtLeast(bounds.yMax - 1f), size.ToString());
                        Assert.That(portrait.worldBound.yMin, Is.LessThan(bounds.yMin));
                    }
                    var list = (VisualElement)Field(screen, "_list");
                    var row = list.Children().Single(element => element.userData is Spell { Id: 302 });
                    string rank = $"Lv. {((Spell)row.userData).Rank}";
                    var label = row.Query<Label>().ToList().Single(element => element.text == rank);
                    Assert.That(label.worldBound.width, Is.Positive);
                    Assert.That(label.worldBound.xMax, Is.LessThanOrEqualTo(row.worldBound.xMax));
                }
                finally
                {
                    restore();
                }
                yield return null;
                yield return null;
            }
            menu.HideMenu();
        }

        [Test]
        public void SaveOrderPreservesSelectionAndExcludesAutomaticAndProtectedSlotsFromOverwrites()
        {
            var browser = new SaveBrowser(SavePage.Load, true, true, false, false, new SaveEntry(), false);
            var manual = new SaveEntry { Slot = 99, Date = DateTime.Today, Writable = true };
            var first = new SaveEntry { Slot = 1, Writable = true };
            var locked = new SaveEntry { Slot = 3, Date = DateTime.Today.AddHours(1) };
            var auto = new SaveEntry { Automatic = 1, Slot = 0, Date = DateTime.Today.AddHours(2), Writable = true };
            browser.Populate(new[] { auto, manual, locked, first }, 2);
            Assert.That(browser.Rows, Is.EqualTo(new[] { first, locked, manual, auto }));
            Assert.That(browser.Recent, Is.EqualTo(new[] { manual, first }));
            browser.ToggleSort();
            Assert.That(browser.Rows, Is.EqualTo(new[] { auto, locked, manual, first }));
            Assert.That(browser.Selected, Is.SameAs(first));
            browser.SelectFilter(SaveBrowser.AutomaticFilter);
            Assert.That(browser.Rows, Is.EqualTo(new[] { auto }));
            browser.Show(SavePage.Pick);
            Assert.That(browser.Rows, Is.EqualTo(new[] { manual, first }));
            browser.ToggleSort();
            Assert.That(browser.Rows, Is.EqualTo(new[] { first, manual }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RecoveryKeepsTheChosenRecipientAcrossConfirmations()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(1, 1));
            progress.Execute(new PlayerSetProgressCommand(0, 42, progress.GetEquipment(0, EquipmentSlot.Weapon)));
            progress.Execute(new ActorAddSkillCommand(0, 302));
            inventory.TryAdd(6201, 16);
            menu.ShowMenu();
            foreach (string input in MenuInputs)
            {
                progress.Execute(new TeamSetAttributeToFullCommand());
                progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 1));
                progress.TrySetSkillUses(0, 302, 0);
                menu.ShowSpells(0, selected: 302);
                var screen = Field(menu, "_party");
                if (input is "mouse" or "touch")
                {
                    var spell = ((List<Spell>)Field(screen, "_rows")).Single(s => s.Id == 302);
                    yield return MenuPress(screen, input, spell);
                    Assert.That(Field(screen, "_target"), Is.EqualTo(-1), input);
                }
                yield return MenuPress(screen, input, "Cast");
                Assert.That(Field(screen, "_target"), Is.EqualTo(0), input);
                yield return MenuPress(screen, input, "Cast");
                Assert.That(Field(screen, "_target"), Is.EqualTo(0), input);
                yield return MenuPress(screen, input, "Cast");
                Assert.That(progress.GetSkills(0).Single(s => s.Id == 302).Uses, Is.EqualTo(2), input);

                progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 1));
                int before = inventory.GetQuantity(6201);
                menu.ShowInventory(selected: 6201);
                screen = Field(menu, "_party");
                yield return MenuPress(screen, input, "Use");
                yield return MenuPress(screen, input, "Use");
                yield return MenuPress(screen, input, "Use");
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(before - 2), input);

                progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, progress.GetMaximumAttributes(0)[0] - 1));
                progress.Execute(new ActorSetAttributeValueCommand(1, (int)ActorAttributeType.Hp, 1));
                menu.ShowInventory(selected: 6201);
                screen = Field(menu, "_party");
                yield return MenuPress(screen, input, "Use");
                yield return MenuPress(screen, input, "Use");
                Assert.That(Field(screen, "_target"), Is.EqualTo(0), input);
                if (input is "keyboard" or "gamepad")
                    yield return MenuPress(screen, input, "Use");
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(before - 3), input);
                Assert.That(progress.GetCurrentAttributes(1)[0], Is.EqualTo(1), input);
            }
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RecentManualSaveRequiresExplicitReplacement()
        {
            yield return BootAndEnter();
            using var files = new OriginalDocumentsFixture();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Call(menu, "ShowSystem");
            object ScreenPage() => Field(menu, "_saves");
            SaveBrowser Model() => (SaveBrowser)Field(ScreenPage(), "_model");
            yield return Wait(() => Model().Ready, "save slots");
            Assert.That(Model().CanSave, Is.True);
            foreach (string input in MenuInputs)
            {
                object page = ScreenPage();
                int slot = Model().Empty;
                var inventory = Get<InventoryManager>();
                inventory.Execute(new InventoryAddMoneyCommand(1));
                Assert.That(slot, Is.Positive);
                yield return MenuPress(page, input, "Create");
                yield return Wait(() => page != ScreenPage() && Model().Ready, "new save");
                Assert.That(Model().Recent.First().Slot, Is.EqualTo(slot), input);
                Assert.That(Model().Recent.First().Money, Is.EqualTo(inventory.GetTotalMoney()));
                inventory.Execute(new InventoryAddMoneyCommand(1));
                page = ScreenPage();
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (input is "keyboard" or "gamepad")
                    {
                        yield return MenuPress(page, input, null, Key.RightArrow, GamepadButton.DpadRight);
                    }
                    yield return MenuPress(page, input, Model().Recent.First());
                    Assert.That(Model().Page, Is.EqualTo(SavePage.Compare), input);
                    Assert.That(Model().Selected.Slot, Is.EqualTo(slot), input);
                    if (attempt == 0)
                    {
                        yield return MenuPress(page, input, "Back");
                        Assert.That(Model().Page, Is.EqualTo(SavePage.System), input);
                        Assert.That(ScreenPage(), Is.SameAs(page));
                    }
                }
                if (input is "keyboard" or "gamepad")
                    yield return MenuPress(page, input, null, Key.RightArrow, GamepadButton.DpadRight);
                yield return MenuPress(page, input, "Replace");
                yield return Wait(() => page != ScreenPage() && Model().Ready, "overwrite");
                Assert.That(Model().Recent.First().Slot, Is.EqualTo(slot), input);
                Assert.That(Model().Recent.First().Money, Is.EqualTo(inventory.GetTotalMoney()));
                Assert.That(Model().Recent.Count, Is.EqualTo(Math.Min(slot, 3)));
            }
            foreach (string input in MenuInputs)
            {
                var page = ScreenPage();
                if (input is "keyboard" or "gamepad")
                {
                    yield return MenuPress(page, input, null, Key.LeftArrow, GamepadButton.DpadLeft);
                    yield return MenuPress(page, input, null, Key.DownArrow, GamepadButton.DpadDown);
                }
                yield return MenuPress(page, input, "Pick");
                Assert.That(Model().Page, Is.EqualTo(SavePage.Pick), input);
                foreach (var list in new[] { SavePage.Pick, SavePage.Load })
                {
                    if (list == SavePage.Load)
                    {
                        if (input is "keyboard" or "gamepad")
                            yield return MenuPress(page, input, null, Key.DownArrow, GamepadButton.DpadDown);
                        yield return MenuPress(page, input, "Load");
                    }
                    Assert.That(Model().Page, Is.EqualTo(list), input);
                    Assert.That(Model().Rows.Select(row => row.Slot), Is.Ordered, input);
                    var selected = Model().Selected;
                    yield return MenuPress(page, input, "Sort", Key.Space, GamepadButton.West);
                    Assert.That(Model().NewestFirst, Is.True, input);
                    Assert.That(Model().Rows.Select(row => row.Date), Is.Ordered.Descending, input);
                    Assert.That(Model().Selected, Is.SameAs(selected), input);
                    yield return MenuPress(page, input, "Sort", Key.Space, GamepadButton.West);
                    Assert.That(Model().NewestFirst, Is.False, input);
                    Assert.That(Model().Selected, Is.SameAs(selected), input);
                    yield return MenuPress(page, input, "Back", Key.Escape, GamepadButton.East);
                    Assert.That(Model().Page, Is.EqualTo(SavePage.System), input);
                }
            }
            menu.HideMenu();
        }
    }
}
