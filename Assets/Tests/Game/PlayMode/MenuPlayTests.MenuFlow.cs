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
    using System.Reflection;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using GameSystems.Trading;
    using NUnit.Framework;
    using Settings;
    using UI;
    using UI.Party;
    using UI.Saves;
    using UI.Toolkit;
    using UI.Trade;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;
    using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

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
                // Take coordinates after the shop panel has finished its entrance.
                if (screen is TradeScreen)
                    yield return new WaitForSecondsRealtime(.35f);
                yield return ActivatePoint(MenuPoint(screen, action), input);
            }
            yield return null;
        }

        private static IEnumerator RepeatRecovery(object screen, string input, string action)
        {
            yield return null;
            yield return null;
            // Keep tapping the original position as the primary action changes from targeting to use.
            if (input is "mouse" or "touch")
            {
                var point = MenuPoint(screen, action);
                for (int i = 0; i < 3; i++)
                    yield return ActivatePoint(point, input);
            }
            else
            {
                for (int i = 0; i < 3; i++)
                    yield return MenuPress(screen, input, action);
            }
        }

        private static Vector2 MenuPoint(object screen, object action)
        {
            var root = ((MonoBehaviour)screen).GetComponent<UIDocument>().rootVisualElement;
            var target = root.Query<VisualElement>().ToList().FirstOrDefault(e => e.enabledInHierarchy &&
                (action is string id ? e.userData?.ToString() == id : Equals(e.userData, action)));
            Assert.That(target, Is.Not.Null, action.ToString());
            var center = target.worldBound.center;
            return new Vector2(center.x, Screen.height - center.y);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ReturningToTheEntranceWhileTheTitleOpensKeepsTheLandscape()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            Pal3.Instance.ReturnToTitle();
            var title = menu.ActiveTitle;
            Call(title, "OnCommand", MenuCommand.Back, null);

            yield return Wait(() => menu.ActiveTitle != title || Field(menu, "_titleBackdrop") != null,
                "title landscape behind the entrance prompt");
            Assert.That(title != null && menu.ActiveTitle == title && title.ReturnViewReady, Is.True);
            Assert.That(title.ChoicesReady, Is.False);
            yield return NaturalOpeningKey(Key.Enter);
            yield return Wait(() => title.ChoicesReady, "title choices after re-entering");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ReturnToTitleOpensChoicesBeforeCreatingTheLandscape()
        {
            foreach (bool savingPoint in new[] { false, true })
            {
                yield return BootAndEnter();
                var menu = Get<MainMenu>();
                if (savingPoint)
                    Assert.That(menu.TryOpenSavingPointMenu(), Is.True);
                else
                {
                    menu.ShowMenu();
                    Call(menu, "Navigate", MenuSection.System);
                }

                var saves = Field(menu, "_saves");
                yield return MenuPress(saves, "touch", SaveAction.ReturnTitle);
                Call(saves, "Activate", SaveAction.ConfirmLeave);

                var title = menu.ActiveTitle;
                Assert.That(title != null && menu.IsInInitView && !menu.IsServiceMenuOpen, Is.True);
                Assert.That(Field(menu, "_titleBackdrop"), Is.Null);
                yield return Wait(() => Field(menu, "_titleBackdrop") != null, "title landscape");
                Assert.That(title.ChoicesReady, Is.True);
                Assert.That(Get<Scene.SceneManager>().CollectionPending, Is.False);
                var root = title.GetComponent<UIDocument>().rootVisualElement;
                var point = root.Q(nameof(UI.Title.TitleAction.Load)).worldBound.center;
                yield return ActivatePoint(new Vector2(point.x, Screen.height - point.y), "touch");
                Assert.That(menu.ActiveTitle == null && Field(menu, "_saves") != null, Is.True);
                Assert.That(Field(menu, "_titleBackdrop"), Is.Null);
            }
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
            inventory.TryAdd(6201, 24);
            menu.ShowMenu();
            var cases = MenuInputs.Select(input => (input, InputPromptStyle.Automatic))
                .Append(("mouse", InputPromptStyle.Keyboard))
                .Append(("mouse", InputPromptStyle.Gamepad));
            foreach (var (input, prompts) in cases)
            {
                progress.Execute(new TeamSetAttributeToFullCommand());
                progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 1));
                progress.TrySetSkillUses(0, 302, 0);
                menu.ShowSpells(0, selected: 302);
                MenuScreen CurrentPage()
                {
                    var page = (MenuScreen)Field(menu, "_party");
                    page.UpdatePreference(prompts);
                    return page;
                }

                var screen = CurrentPage();
                if (input is "mouse" or "touch")
                {
                    var spell = ((List<Spell>)Field(screen, "_rows")).Single(s => s.Id == 302);
                    yield return MenuPress(screen, input, spell);
                    Assert.That(Field(screen, "_target"), Is.EqualTo(-1), input);
                }
                yield return RepeatRecovery(screen, input, "Cast");
                Assert.That(Field(screen, "_target"), Is.EqualTo(0), input);
                Assert.That(progress.GetSkills(0).Single(s => s.Id == 302).Uses, Is.EqualTo(2), input);

                progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 1));
                int before = inventory.GetQuantity(6201);
                menu.ShowInventory(selected: 6201);
                screen = CurrentPage();
                yield return RepeatRecovery(screen, input, "Use");
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(before - 2), input);

                int almostFull = progress.GetMaximumAttributes(0)[0] - 1;
                if (input is "mouse" or "touch")
                {
                    progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, almostFull));
                    menu.ShowInventory(selected: 6201);
                    screen = CurrentPage();
                    yield return MenuPress(screen, input, "Use");
                    var point = MenuPoint(screen, "Use");
                    yield return ActivatePoint(point, input);
                    yield return ActivatePoint(point, input);
                    Assert.That(Field(screen, "_overlay"), Is.Null, input);
                    before--;
                }
                progress.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, almostFull));
                progress.Execute(new ActorSetAttributeValueCommand(1, (int)ActorAttributeType.Hp, 1));
                menu.ShowInventory(selected: 6201);
                screen = CurrentPage();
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
        public IEnumerator SaleReviewEditsTwoLinesBeforeCommittingOnce()
        {
            yield return BootAndEnter();
            var inventory = Get<InventoryManager>();
            inventory.TryAdd(6201, 12);
            inventory.TryAdd(6205, 12);
            var menu = Get<MainMenu>();
            int original = inventory.GetQuantity(6201);
            int balance = inventory.GetTotalMoney();
            var invalid = new Dictionary<int, int> { [6201] = 1, [6205] = inventory.GetQuantity(6205) + 1 };
            Assert.That(inventory.TrySellOrder(invalid, 10), Is.False);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(original));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(balance));
            var shop = Activator.CreateInstance(typeof(ServiceScript), BindingFlags.NonPublic | BindingFlags.Instance,
                null, new object[] { "M_Name $Test&\nProp\nItem_ID $6201&" }, null);
            Call(Get<TradingManager>(), "ShowShop", shop, "test", false);
            yield return Wait(() => Field(menu, "_party") is TradeScreen, "shop");
            var screen = Field(menu, "_party");
            TradeBrowseModel Browse() => (TradeBrowseModel)Field(screen, "_browse");
            TradeOrderModel Order() => (TradeOrderModel)Field(screen, "_order");
            yield return MenuPress(screen, "mouse", 1);
            Assert.That(Browse(), Is.Not.Null, "sell");
            Assert.That(Browse().Purchase, Is.False);
            foreach (string input in MenuInputs)
            {
                int first = inventory.GetQuantity(6201);
                int second = inventory.GetQuantity(6205);
                int money = inventory.GetTotalMoney();
                Browse().SelectCategory(1);
                Browse().SelectItem(6201);
                Assert.That(Browse().SelectedItemId, Is.EqualTo(6201));
                yield return MenuPress(screen, input, "More", Key.RightArrow, GamepadButton.DpadRight);
                Assert.That(Field(screen, "_quantity"), Is.EqualTo(2), input + " increase");
                yield return MenuPress(screen, input, "Add", Key.Space, GamepadButton.West);
                Assert.That(Browse().BasketCount, Is.EqualTo(2), input);
                Browse().SelectCategory(0);
                Browse().SelectItem(6205);
                yield return MenuPress(screen, input, "Add", Key.Space, GamepadButton.West);
                Assert.That(Browse().BasketCount, Is.EqualTo(3), input);
                if (input is "mouse" or "touch")
                {
                    // A second tap on the review button must not confirm the sale.
                    var price = (VisualElement)Field(screen, "_price");
                    var center = price.Children().Single(button => button.userData?.ToString() == "Checkout").worldBound.center;
                    var point = new Vector2(center.x, Screen.height - center.y);
                    yield return ActivatePoint(point, input);
                    Assert.That(Order(), Is.Not.Null, input);
                    yield return ActivatePoint(point, input);
                    Assert.That(Order(), Is.Not.Null, input);
                }
                else
                    yield return MenuPress(screen, input, "Checkout", Key.F2, GamepadButton.North);
                Assert.That(Order().Lines.Count, Is.EqualTo(2), input);
                yield return MenuPress(screen, input, (0, -1), Key.LeftArrow, GamepadButton.DpadLeft);
                Assert.That(Order().Lines.Sum(line => line.Quantity), Is.EqualTo(2), input);
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(first), input);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money), input);
                long income = Order().Subtotal;
                if (input == "touch")
                {
                    yield return MenuPress(screen, input, (0, 1));
                    yield return MenuPress(screen, input, (0, -1));
                    Assert.That(Order().Subtotal, Is.EqualTo(income));
                }
                if (input == "keyboard")
                {
                    yield return MenuPress(screen, input, null, Key.Escape);
                    Assert.That(Browse().BasketCount, Is.EqualTo(2));
                    Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money));
                    yield return MenuPress(screen, input, "Checkout", Key.F2);
                }
                yield return MenuPress(screen, input, "Settle");
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(first - 1), input);
                Assert.That(inventory.GetQuantity(6205), Is.EqualTo(second - 1), input);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money + income), input);
                Assert.That(Browse().BasketCount, Is.Zero);
            }
            // Holding minus through the last unit must not continue into the next line.
            Browse().SelectItem(6201);
            yield return MenuPress(screen, "gamepad", "Add", Key.Space, GamepadButton.West);
            Browse().SelectItem(6205);
            yield return MenuPress(screen, "gamepad", "Add");
            yield return MenuPress(screen, "gamepad", "Checkout", Key.F2, GamepadButton.North);
            var pad = Gamepad.current;
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadLeft));
            yield return new WaitForSecondsRealtime(.8f);
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
            Assert.That(Order().Lines.Single().ItemId, Is.EqualTo(6205));
            yield return MenuPress(screen, "gamepad", null, Key.LeftArrow, GamepadButton.DpadLeft);
            Assert.That(Browse().BasketCount, Is.Zero);

            // Cancel a single sale, then verify the game's own purchase flow remains available.
            Browse().SelectItem(6201);
            int remaining = inventory.GetQuantity(6201);
            yield return MenuPress(screen, "keyboard", "Single");
            Assert.That(Field(screen, "_commit"), Is.Not.Null);
            yield return MenuPress(screen, "keyboard", "No");
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(remaining));
            yield return MenuPress(screen, "keyboard", null, Key.Escape);
            yield return MenuPress(screen, "keyboard", 0);
            Assert.That(Browse().Purchase, Is.True);
#if PAL3
            Assert.That(Browse().UpdateBasket, Is.Not.Null);
#elif PAL3A
            Assert.That(Browse().UpdateBasket, Is.Null);
#endif
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ReopeningFromPortraitAfterRightClickAcceptsLeftClicks()
        {
            yield return EnterLeaderPickerMaze();
            var mouse = CreateTestDevice<Mouse>();
            var menu = Get<MainMenu>();
            var portrait = ((FieldControlView)Field(Get<TouchControlUIManager>(), "_view")).MenuButton;
            yield return null;
            for (int i = 0; i < 2; i++)
            {
                yield return ActivatePoint(portrait.Bounds.center, "mouse");
                yield return new WaitForSecondsRealtime(.28f);
                var page = Field(menu, "_party");
                yield return MenuPress(page, "mouse", "Spirits");
                Assert.That(Field(page, "_spirits"), Is.True, $"Opening {i + 1}");
                var state = new MouseState { position = mouse.position.ReadValue() };
                InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Right));
                yield return null;
                InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Right, false));
                yield return null;
                yield return null;
                Assert.That(menu.IsOpen, Is.False);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScrollingToLastSaveRetainsReboundThumbnails()
        {
            yield return BootAndEnter();
            using var files = new OriginalDocumentsFixture();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Call(menu, "ShowSystem");
            var page = (SaveScreen)Field(menu, "_saves");
            var model = (SaveBrowser)Field(page, "_model");
            yield return Wait(() => model.Ready, "save slots");
            var image = new Texture2D(64, 48, TextureFormat.RGB24, false);
            byte[] picture = image.EncodeToJPG();
            UnityEngine.Object.Destroy(image);
            page.Populate(Enumerable.Range(1, 26).Select(i => new SaveEntry
            {
                Slot = i,
                Picture = picture,
                Location = "蜀山",
                Leader = "队员",
                Writable = true
            }), 27);
            Call(page, "Go", SavePage.Load, 0);
            yield return null;
            yield return null;
            var list = (ListView)Field(page, "_list");
            var scroll = (ScrollView)Field(page, "_scroll");
            for (int i = 0; i <= 21; i++)
            {
                scroll.scrollOffset = new Vector2(0, i * list.fixedItemHeight);
                yield return null;
                yield return null;
            }
            for (int i = 21; i < 26; i++)
            {
                var row = list.GetRootElementForIndex(i);
                Assert.That(row.Q<Image>("thumb").image != null, Is.True, row.name);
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
                if (input is "mouse" or "touch")
                {
                    var check = MenuPoint(page, "Check");
                    yield return ActivatePoint(check, input);
                    Assert.That(Model().Page, Is.EqualTo(SavePage.Compare), input);
                    yield return ActivatePoint(check, input);
                    Assert.That(Model().Page, Is.EqualTo(SavePage.Pick), input + " repeated tap on Check");
                }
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
