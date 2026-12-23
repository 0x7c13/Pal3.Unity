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
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Inventory;
#if PAL3
    using GameSystems.Special;
#endif
    using GameSystems.Trading;
    using global::Pal3.ResourceBrowser;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
#if PAL3
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
#endif
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator TradeLongSaleListCanBeReviewedWithGamepadAndShowsReceiptAfterSellout()
        {
            yield return BootAndEnter();
            var pad = CreateTestDevice<Gamepad>();
            var inventory = Get<InventoryManager>();
            var saved = inventory.GetItemsInBagOrder().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            var goods = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Healing && item.Price > 0)
                .OrderBy(item => item.Id).Take(9).ToArray();
            var bag = goods.ToDictionary(item => (int)item.Id, _ => 1);
            int total = goods.Sum(item => item.Price / 2);
            try
            {
                inventory.RestoreInventory(0, bag);
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(@"DealScript\dragShop\q01drag.txt"));
                yield return null;
                yield return null;
                yield return Activate(ButtonFor("出售"), "mouse");
                yield return Activate(ButtonFor("恢复"), "mouse");
                Assert.That(TradeScrollRows(), Has.Length.EqualTo(9));
                for (int i = 0; i < goods.Length; i++)
                {
                    TradeScrollRows()[i].onClick.Invoke();
                    yield return null;
                    yield return Activate(ButtonFor("加入清单"), "mouse");
                }
                yield return Activate(ButtonFor("核对清单（9件）"), "mouse");
                var list = View().Content.GetComponentsInChildren<ScrollRect>().Single(s => s.name == "Cart lines");
                Assert.That(View().Selectables, Does.Contain(list.verticalScrollbar));
                yield return NavigateTo(list.verticalScrollbar, pad);
                InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.down });
                yield return Wait(() => list.verticalNormalizedPosition < 0.01f, "scroll to last sale line");
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                yield return Activate(ButtonFor("确认整单"), "mouse");
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(total));
                Assert.That(TradeScrollRows(), Is.Empty);
                Assert.That(View().Content.GetComponentsInChildren<TextMeshProUGUI>().Select(text => text.text),
                    Does.Contain($"已收入 {total} 文"));
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
                Get<MainMenu>().CloseServiceMenu();
                inventory.RestoreInventory(money, saved);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator TradeFixedPriceBasketLongNoticeCanScrollWithoutEnablingCheckout()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            try
            {
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(@"DealScript\dragShop\q01drag.txt"));
                yield return null;
                yield return null;
                menu.NativeRenderTradeBargain(new MainMenu.NativeTradeBargainModel
                {
                    ShopName = "药铺",
                    FixedPrice = true,
                    Lines = Array.Empty<MainMenu.NativeTradeCartLine>(),
                    Feedback = string.Concat(Enumerable.Repeat("钱款不足，请重新核对清单。", 20)),
                    Back = () => menu.CloseServiceMenu(),
                });
                yield return null;
                var scroll = View().Content.GetComponentsInChildren<ScrollRect>().Single(s => s.name == "Basket notice scroll");
                Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));
                Assert.That(View().Selectables, Does.Contain(scroll.verticalScrollbar));
                Assert.That(View().Content.GetComponentsInChildren<Button>().Single(b => b.name == "确认整单").interactable, Is.False);
            }
            finally
            {
                menu.CloseServiceMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator TradeDrugStoreAndCrossCategorySaleCommitWholeBasketOrNothing()
        {
            yield return BootAndEnter();
            const string path = @"DealScript\dragShop\q01drag.txt";
            const int herb = 6201;
            const int medicine = 6205;
            const int dart = 6104;
            var inventory = Get<InventoryManager>();
            var saved = inventory.GetItemsInBagOrder().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            int Price(int id) => inventory.TryGetItemInfo(id, out var item) ? item.Price : throw new InvalidOperationException();

            try
            {
                int bill = Price(herb) * 2 + Price(medicine);
                var stock = new Dictionary<int, int> { [dart] = 1 };
                inventory.RestoreInventory(bill - 1, stock);
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(path));
                yield return null;
                yield return null;
                yield return Activate(ButtonFor("购买"), "mouse");
                yield return Activate(ButtonFor("增加 1"), "touch");
                yield return Activate(ButtonFor("加入清单"), "mouse");
                yield return Activate(TradeScrollRows()[1], "mouse");
                yield return Activate(ButtonFor("加入清单"), "touch");
                yield return Activate(ButtonFor("核对清单（3件）"), "mouse");
                var confirm = View().Content.GetComponentsInChildren<Button>().Single(b => b.name == "确认整单");
                Assert.That(confirm.interactable, Is.False);
                using (var sounds = new OperationFeedbackSoundProbe())
                {
                    yield return ActivatePointer((RectTransform)confirm.transform, "touch");
                    sounds.ExpectOnce("wa004");
                }
                Assert.That(inventory.GetQuantity(herb), Is.Zero);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(bill - 1));
                yield return Activate(ButtonFor("返回修改"), "mouse");
                yield return Activate(ButtonFor("移出清单"), "mouse");
                inventory.RestoreInventory(bill, stock);
                yield return Activate(ButtonFor("加入清单"), "mouse");
                yield return Activate(ButtonFor("核对清单（3件）"), "mouse");
                yield return Activate(ButtonFor("确认整单"), "mouse");
                Assert.That(inventory.GetQuantity(herb), Is.EqualTo(2));
                Assert.That(inventory.GetQuantity(medicine), Is.EqualTo(1));
                Assert.That(inventory.GetTotalMoney(), Is.Zero);

                yield return Activate(ButtonFor("返回"), "mouse");
                yield return Activate(ButtonFor("出售"), "mouse");
                yield return Activate(ButtonFor("排序：背包"), "mouse");
                yield return Activate(ButtonFor("排序：价格"), "mouse");
                yield return Activate(ButtonFor("恢复"), "mouse");
                yield return Activate(ButtonFor("加入清单"), "mouse");
                yield return Activate(ButtonFor("投掷"), "mouse");
                yield return Activate(ButtonFor("加入清单"), "mouse");
                yield return Activate(ButtonFor("核对清单（2件）"), "mouse");
                yield return Activate(ButtonFor("清空清单"), "mouse");
                Assert.That(inventory.GetQuantity(dart), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(herb), Is.EqualTo(2));
                Assert.That(inventory.GetTotalMoney(), Is.Zero);
                yield return Activate(ButtonFor("加入清单"), "mouse");
                yield return Activate(ButtonFor("恢复"), "mouse");
                yield return Activate(ButtonFor("加入清单"), "mouse");
                yield return Activate(ButtonFor("核对清单（2件）"), "mouse");
                yield return Activate(ButtonFor("确认整单"), "mouse");
                Assert.That(inventory.GetQuantity(dart), Is.Zero);
                Assert.That(inventory.GetQuantity(herb), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(medicine), Is.EqualTo(1));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(Price(herb) / 2 + Price(dart) / 2));
            }
            finally
            {
                Get<MainMenu>().CloseServiceMenu();
                inventory.RestoreInventory(money, saved);
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator TradeWeaponShopTabsKeepStockOrderAndSeparatePurchases()
        {
            yield return BootAndEnter();
#if PAL3
            const string path = @"DealScript\WeaponShop\q11weapon.txt";
            const int equipmentCount = 10;
            const int firstProp = 6104;
#elif PAL3A
            const string path = @"DealScript\WeaponShop\q02weapon.txt";
            const int equipmentCount = 8;
            const int firstProp = 6102;
#endif
            var shop = ServiceScript.Read(Get<GameResourceProvider>(), path);
            var inventory = Get<InventoryManager>();
            var saved = inventory.GetItemsInBagOrder().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            string Name(int id) => inventory.TryGetItemInfo(id, out var item) ? item.Name : throw new InvalidOperationException();

            try
            {
                inventory.RestoreInventory(1000000, new Dictionary<int, int>());
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(path));
                yield return null;
                yield return null;
                yield return Activate(ButtonFor("购买"), "mouse");
                Assert.That(TradeScrollRows().Select(row => row.name), Is.EqualTo(shop.Stock.Take(equipmentCount).Select(Name)));
#if PAL3
                yield return Activate(ButtonFor("增加 1"), "touch");
                yield return Activate(ButtonFor("加入待购"), "touch");
#endif
                yield return Activate(ButtonFor("暗器"), "touch");
                Assert.That(TradeScrollRows().Select(row => row.name), Is.EqualTo(shop.Stock.Skip(equipmentCount).Select(Name)));
                yield return Activate(ButtonFor("确认购买"), "touch");
                Assert.That(inventory.GetQuantity(firstProp), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(shop.Stock[0]), Is.Zero);
                yield return Activate(ButtonFor("装备"), "mouse");
                Assert.That(TradeScrollRows().First().name, Is.EqualTo(Name(shop.Stock[0])));
#if PAL3
                Assert.That(View().Selectables.OfType<Button>().Any(b => b.name.StartsWith("数量 2/", StringComparison.Ordinal)), Is.True);
                Assert.That(View().Selectables.OfType<Button>().Any(b => b.name.StartsWith("结算待购（2件", StringComparison.Ordinal)), Is.True);

                // Both orders may be open at once. Settling either one must leave the other unpaid and editable.
                yield return Activate(ButtonFor("暗器"), "mouse");
                yield return Activate(ButtonFor("加入清单"), "touch");
                yield return Activate(ButtonFor("核对清单（1件）"), "mouse");
                yield return Activate(ButtonFor("确认整单"), "touch");
                Assert.That(inventory.GetQuantity(firstProp), Is.EqualTo(2));
                Assert.That(inventory.GetQuantity(shop.Stock[0]), Is.Zero);
                yield return Activate(ButtonFor("加入清单"), "mouse");
                yield return Activate(ButtonFor("结算待购（2件）"), "mouse");
                int before = inventory.GetTotalMoney();
                Assert.That(inventory.TryGetItemInfo(shop.Stock[0], out var equipment), Is.True);
                Assert.That(inventory.TryGetItemInfo(firstProp, out var prop), Is.True);
                yield return Activate(View().Selectables.OfType<Button>().Single(button =>
                    button.name.StartsWith("按原价购买", StringComparison.Ordinal)), "mouse");
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before - 2 * equipment.Price));
                Assert.That(inventory.GetQuantity(shop.Stock[0]), Is.EqualTo(2));
                Assert.That(inventory.GetQuantity(firstProp), Is.EqualTo(2));
                yield return Activate(ButtonFor("核对剩余清单"), "touch");
                yield return Activate(ButtonFor("返回修改"), "mouse");
                Assert.That(TradeScrollRows()[0].name, Is.EqualTo(Name(firstProp)));
                yield return Activate(ButtonFor("核对清单（1件）"), "mouse");
                yield return Activate(ButtonFor("确认整单"), "mouse");
                Assert.That(inventory.GetQuantity(firstProp), Is.EqualTo(3));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before - 2 * equipment.Price - prop.Price));
#endif
            }
            finally
            {
                Get<MainMenu>().CloseServiceMenu();
                inventory.RestoreInventory(money, saved);
            }
        }

        private static ScrollRect TradeScrollList() => View().Scrolls.Single(scroll => scroll.name == "Trade offers");

        private static Button[] TradeScrollRows() => TradeScrollList().content.GetComponentsInChildren<Button>();

        private static void SetTradeScrollOffset(float value)
        {
            Canvas.ForceUpdateCanvases();
            ScrollRect scroll = TradeScrollList();
            scroll.StopMovement();
            scroll.content.anchoredPosition = new Vector2(0, Mathf.Clamp(value, 0, scroll.content.rect.height - scroll.viewport.rect.height));
        }

        private static void AssertVisibleTradeSelection(string expectedName, bool controllerFocus)
        {
            Canvas.ForceUpdateCanvases();
            Button row = TradeScrollRows().Single(button => button.name == expectedName);
            var rect = (RectTransform)row.transform;
            Vector2 center = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            Assert.That(RectTransformUtility.RectangleContainsScreenPoint(TradeScrollList().viewport, center), Is.True,
                "The newly selected neighbor must remain inside the restored viewport.");
            TextMeshProUGUI summary = View().Content.GetComponentsInChildren<TextMeshProUGUI>().Single(text => text.name == "Selected summary");
            Assert.That(summary.text, Does.StartWith(expectedName + "  单价 "), "The actual transaction model must select the visible neighbor.");
            if (controllerFocus)
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(row.gameObject));
        }

        private static void AssertTradeGridColumns(Button row)
        {
            Canvas.ForceUpdateCanvases();
            float width = ((RectTransform)row.transform).rect.width;
#if PAL3
            float priceStart = width * 168f / 256f;
            float countStart = width * 219f / 256f;
            float priceCellLeft = width * 169f / 256f;
            float countCellLeft = width * 220f / 256f;
#elif PAL3A
            float priceStart = width * 169f / 289f;
            float countStart = width * 220f / 289f;
            float priceCellLeft = width * 170f / 289f;
            float countCellLeft = width * 221f / 289f;
#endif
            void InsideCell(Transform origin, TextMeshProUGUI text, float left, float right)
            {
                text.ForceMeshUpdate();
                Assert.That(text.textInfo.characterInfo.Take(text.textInfo.characterCount).Any(character => character.isVisible), Is.True);
                if (text.name is "Price" or "Count" || text.name.StartsWith("Col ", StringComparison.Ordinal))
                    Assert.That(text.textInfo.characterInfo.Take(text.textInfo.characterCount).Count(character => character.isVisible),
                        Is.EqualTo(text.text.Count(character => !char.IsWhiteSpace(character))), "Numeric values must remain complete within their cells.");
                foreach (TMP_CharacterInfo character in text.textInfo.characterInfo.Take(text.textInfo.characterCount).Where(character => character.isVisible))
                {
                    float glyphLeft = origin.InverseTransformPoint(text.transform.TransformPoint(character.bottomLeft)).x;
                    float glyphRight = origin.InverseTransformPoint(text.transform.TransformPoint(character.topRight)).x;
                    Assert.That(glyphLeft, Is.GreaterThan(left + .5f), text.name + " glyph must remain inside its table cell.");
                    Assert.That(glyphRight, Is.LessThan(right - .5f), text.name + " glyph must not cross a vertical grid rule.");
                }
            }

            TextMeshProUGUI[] labels = row.GetComponentsInChildren<TextMeshProUGUI>();
            InsideCell(row.transform, labels.Single(text => text.name == "Name"), 0, priceStart);
            InsideCell(row.transform, labels.Single(text => text.name == "Price"), priceCellLeft, countStart);
            InsideCell(row.transform, labels.Single(text => text.name == "Count"), countCellLeft, width);
            TextMeshProUGUI[] pageLabels = View().Content.GetComponentsInChildren<TextMeshProUGUI>();
            InsideCell(TradeScrollList().content, pageLabels.Single(text => text.name == "Col name"), 0, priceStart);
            InsideCell(TradeScrollList().content, pageLabels.Single(text => text.name == "Col price"), priceCellLeft, countStart);
            InsideCell(TradeScrollList().content, pageLabels.Single(text => text.name == "Col owned"), countCellLeft, width);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TradeMusicFollowsTheDealerSessionAndRespectsLaterCommands()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var audio = Get<Audio.AudioManager>();
            var resources = Get<GameResourceProvider>();
            using var catalog = ResourceCatalog.OpenBattleRuntimeData(resources.DataRoot, resources.Codepage);
            string shop = catalog.Entries.Where(entry => entry.Path.Contains("\\DealScript\\", StringComparison.OrdinalIgnoreCase) && entry.Extension == ".txt")
                .Select(entry => entry.Path[(entry.Path.IndexOf('\\') + 1)..])
                .First(path => ServiceScript.Read(resources, path)?.Stock.Count > 0);
#if PAL3
            const string cue = "PI23";
#elif PAL3A
            const string cue = "P52";
#endif
            string scene = VideoMusicSceneCue();
            string script = VideoMusicDifferentCue(cue);
            var output = (AudioSource)Field(audio, "_musicPlayer");
            try
            {
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(shop));
                yield return null;
                yield return null;
                Assert.That(menu.IsServiceMenuOpen, Is.True);
                var owner = VideoMusicOwner(audio);
                Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo(cue));
                Assert.That(Field(audio, "_currentMusicLoopCount"), Is.EqualTo(-1));
                Assert.That(audio.GetCurrentScriptMusic(), Is.Empty);
                if (UsesMutedMusicBindingProfile())
                    yield return VideoMusicWaitForBinding(audio, output, cue);
                yield return Activate(ButtonFor("购买"), "touch");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("出售"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
                Assert.That(VideoMusicOwner(audio), Is.SameAs(owner));
                yield return Activate(ButtonFor("离开"), "pad");
                Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo(scene));
                if (UsesMutedMusicBindingProfile())
                    yield return VideoMusicWaitForBinding(audio, output, scene);

                Pal3.Instance.Execute(new PlayScriptMusicCommand(script, 2));
                Get<TradingManager>().OpenCurrentDealer();
                Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo(cue));
                Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo(script));
                menu.CloseServiceMenu();
                Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo(script));
                Assert.That(Field(audio, "_currentMusicLoopCount"), Is.EqualTo(2));

                Get<TradingManager>().OpenCurrentDealer();
                Pal3.Instance.Execute(new PlayScriptMusicCommand("NONE", -1));
                menu.CloseServiceMenu();
                Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo(string.Empty));
                Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo("NONE"));

#if PAL3
                Pal3.Instance.Execute(new MiniGameStartPawnshopCommand(0));
                Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo(cue));
                menu.CloseServiceMenu();
                Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo(string.Empty));
#endif
                AssertQaAudioMuted();
            }
            finally
            {
                menu.CloseServiceMenu();
                Pal3.Instance.Execute(new StopScriptMusicCommand());
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator TradeActualDealerSellingOutMiddleAndLastRowsRetainsVisibleNeighbor()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var menu = Get<MainMenu>();
            Dictionary<int, int> savedItems = inventory.GetItemsInBagOrder().ToDictionary(pair => pair.Key, pair => pair.Value);
            int savedMoney = inventory.GetTotalMoney();
            Action restoreSize = SetRenderSize(new Vector2Int(800, 600));
            using var catalog = ResourceCatalog.OpenBattleRuntimeData(resources.DataRoot, resources.Codepage);
            var shops = catalog.Entries.Where(entry => entry.Path.Contains("\\DealScript\\", StringComparison.OrdinalIgnoreCase) && entry.Extension == ".txt")
                .Select(entry => (Path: entry.Path[(entry.Path.IndexOf('\\') + 1)..], Script: ServiceScript.Read(resources, entry.Path[(entry.Path.IndexOf('\\') + 1)..])))
                .Where(entry => entry.Script != null && entry.Script.Stock.Count > 0).ToArray();
            var goods = resources.GetGameItemInfos().Values.Where(item => item.Type == ItemType.Healing && item.Price > 0)
                .GroupBy(item => item.Name).Select(group => group.OrderBy(item => item.Id).First()).OrderBy(item => item.Id).Take(32).ToArray();
            Assert.That(goods.Length, Is.GreaterThanOrEqualTo(24));
            try
            {
                yield return WaitForRenderSize(new Vector2Int(800, 600));
                // Make the restored bag order different from the numeric item order.
                Array.Reverse(goods);
#if PAL3
                int[] protectedIds = { 6408 };
                const int sellableId = 82116;
#elif PAL3A
                int[] protectedIds = { 8146, 8147, 8149, 8150, 8151, 8152, 8159, 82116 };
                const int sellableId = 8148;
#endif
                goods = goods.Prepend(resources.GetGameItemInfos()[sellableId]).ToArray();
                var bag = protectedIds.Concat(goods.Select(item => (int)item.Id)).ToDictionary(id => id, _ => 1);
#if PAL3A
                goods = goods.OrderBy(item => item.Id).ToArray();
#endif
                inventory.RestoreInventory(1000000, bag);
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(shops[0].Path));
                yield return null;
                yield return null;
                yield return Activate(ButtonFor("出售"), "touch");
                Assert.That(TradeScrollRows().Select(row => row.name), Is.EqualTo(goods.Select(item => item.Name)));
                SetTradeScrollOffset(420);
                yield return null;
                const int removed = 18;
                yield return Activate(TradeScrollRows()[removed], "mouse");

                // A touch cancel keeps the offset. A gamepad cancel restores a readable focus row.
                float top = -((RectTransform)TradeScrollRows()[removed].transform).anchoredPosition.y;
                float edge = top - TradeScrollList().viewport.rect.height + 4f;
                SetTradeScrollOffset(edge);
                yield return null;
                yield return Activate(ButtonFor("数量 1/1"), "touch");
                yield return Activate(ButtonFor("取消"), "touch");
                Assert.That(TradeScrollList().content.anchoredPosition.y, Is.EqualTo(edge).Within(.5f));
                yield return Activate(ButtonFor("数量 1/1"), "touch");
                yield return Activate(ButtonFor("取消"), "pad");
                AssertVisibleTradeSelection(goods[removed].Name, controllerFocus: true);

                SetTradeScrollOffset(420);
                yield return null;
                float before = TradeScrollList().content.anchoredPosition.y;
                yield return Activate(ButtonFor("确认出售"), "mouse");
                Assert.That(inventory.GetQuantity((int)goods[removed].Id), Is.Zero);
                Assert.That(TradeScrollRows().Select(row => row.name),
                    Is.EqualTo(goods.Where((_, index) => index != removed).Select(item => item.Name)));
                Assert.That(TradeScrollList().content.anchoredPosition.y, Is.EqualTo(before).Within(1));
                AssertVisibleTradeSelection(goods[removed + 1].Name, controllerFocus: false);
                Capture(View(), "F04-actual-dealer-sold-middle");

                SetTradeScrollOffset(float.MaxValue);
                yield return null;
                yield return Activate(TradeScrollRows().Last(), "touch");
                yield return Activate(ButtonFor("确认出售"), "pad");
                Assert.That(inventory.GetQuantity((int)goods.Last().Id), Is.Zero);
                AssertVisibleTradeSelection(goods[^2].Name, controllerFocus: true);

                // Scroll away using the list viewport, then operate the action panel with a controller.
                // Returning focus to the now-offscreen selected row must reveal that row.
                SetTradeScrollOffset(0);
                yield return null;
                EventSystem.current.SetSelectedGameObject(ButtonFor("确认出售").gameObject);
                ExecuteEvents.Execute<ISubmitHandler>(ButtonFor("确认出售").gameObject,
                    new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                yield return null;
                yield return null;
                Assert.That(inventory.GetQuantity((int)goods[^2].Id), Is.Zero);
                AssertVisibleTradeSelection(goods[^3].Name, controllerFocus: true);
                Capture(View(), "F04-actual-dealer-controller-neighbor");

                yield return Activate(ButtonFor("返回"), "mouse");
                yield return Activate(ButtonFor("出售"), "mouse");
                Assert.That(TradeScrollList().content.anchoredPosition.y, Is.EqualTo(0).Within(1));
#if PAL3
                // The first bag entry is the highest ID, so sorting moves it to the end.
                yield return Activate(ButtonFor("排序：背包"), "mouse");
                yield return Activate(ButtonFor("排序：价格"), "touch");
                Assert.That(TradeScrollRows().Last().name, Is.EqualTo(goods[0].Name));
                AssertVisibleTradeSelection(goods[0].Name, controllerFocus: false);

                // Sorting reveals the moved item only once, even if the dialog reuses the same offers.
                SetTradeScrollOffset(0);
                yield return null;
                yield return Activate(ButtonFor("数量 1/1"), "touch");
                yield return Activate(ButtonFor("取消"), "touch");
                Assert.That(TradeScrollList().content.anchoredPosition.y, Is.EqualTo(0f).Within(.5f));

                yield return Activate(ButtonFor("排序：功能"), "mouse");
                AssertVisibleTradeSelection(goods[0].Name, controllerFocus: false);

                menu.CloseServiceMenu();
                var equipShop = shops.Where(shop => shop.Script.AllowsBargaining && shop.Script.Stock.Any(shop.Script.SellsEquipment))
                    .OrderByDescending(shop => shop.Script.Stock.Count).First();
                inventory.RestoreInventory(1000000, new Dictionary<int, int>());
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(equipShop.Path));
                yield return null;
                yield return null;
                yield return Activate(ButtonFor("购买"), "mouse");
                int equipId = equipShop.Script.Stock.Last(id => equipShop.Script.SellsEquipment(id) &&
                    inventory.TryGetItemInfo(id, out var info) && info.Price > 0);
                inventory.TryGetItemInfo(equipId, out var equipInfo);
                int equipIndex = Array.FindIndex(TradeScrollRows(), row => row.name == equipInfo.Name);
                Assert.That(equipIndex, Is.GreaterThanOrEqualTo(0));
                SetTradeScrollOffset(Math.Max(0, equipIndex * 30 - 70));
                yield return null;
                yield return Activate(TradeScrollRows()[equipIndex], "mouse");
                float beforeCheckout = TradeScrollList().content.anchoredPosition.y;
                yield return Activate(ButtonFor("加入待购"), "touch");
                Assert.That(TradeScrollList().content.anchoredPosition.y, Is.EqualTo(beforeCheckout).Within(1));
                Button checkout = View().Selectables.OfType<Button>().Single(button => button.name.StartsWith("结算待购", StringComparison.Ordinal));
                yield return Activate(checkout, "touch");
                yield return Activate(ButtonFor("返回选购"), "mouse");
                Assert.That(TradeScrollList().content.anchoredPosition.y, Is.EqualTo(beforeCheckout).Within(1));
                AssertVisibleTradeSelection(equipInfo.Name, controllerFocus: false);
#endif
                menu.CloseServiceMenu();
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(shops.Last().Path));
                yield return null;
                yield return null;
                yield return Activate(ButtonFor("出售"), "mouse");
                Assert.That(TradeScrollList().content.anchoredPosition.y, Is.EqualTo(0).Within(1));
            }
            finally
            {
                menu.CloseServiceMenu();
                inventory.RestoreInventory(savedMoney, savedItems);
                restoreSize();
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator TradeActualPawnshopPurchaseAndSaleRemoveRowsWithoutSelectingHiddenFirstItem()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var pawnshop = Get<PawnshopManager>();
            var menu = Get<MainMenu>();
            PawnshopState savedPawnshop = pawnshop.Capture();
            Dictionary<int, int> savedItems = inventory.GetItemsInBagOrder().ToDictionary(pair => pair.Key, pair => pair.Value);
            int savedMoney = inventory.GetTotalMoney();
            Action restoreSize = SetRenderSize(new Vector2Int(800, 600));
            var goods = resources.GetGameItemInfos().Values.Where(item => item.Type == ItemType.Healing && item.Price > 0 &&
                    PawnshopManager.IsAllowedStock((int)item.Id) && PawnshopManager.CanSellItem((int)item.Id, item))
                .GroupBy(item => item.Name).Select(group => group.OrderBy(item => item.Id).First()).OrderBy(item => item.Id).Take(32).ToArray();
            Assert.That(goods.Length, Is.GreaterThanOrEqualTo(24));
            int[] ids = goods.Select(item => (int)item.Id).ToArray();
            try
            {
                yield return WaitForRenderSize(new Vector2Int(800, 600));
                pawnshop.Restore(new PawnshopState
                {
                    Investment = 500000,
                    Manage = 0,
                    Stock = new Dictionary<int, List<int>> { [0] = ids.ToList() },
                    Purchased = new Dictionary<int, HashSet<int>> { [0] = new() }
                });
                inventory.RestoreInventory(1000000, new Dictionary<int, int>());
                Pal3.Instance.Execute(new MiniGameStartPawnshopCommand(0));
                yield return null;
                yield return null;
                yield return Activate(ButtonFor("收购死当物"), "mouse");
                // Entry rerolls Visible. Supply a valid controlled long set afterwards, then refresh
                // through the real SelectItem -> Stock callback. Default stock need not be this long.
                var activeState = (PawnshopState)Field(pawnshop, "_state");
                activeState.Visible[0] = ids.ToList();
                Assert.That(activeState.IsValid(), Is.True);
                yield return Activate(TradeScrollRows()[0], "mouse");
                Assert.That(TradeScrollRows().Length, Is.EqualTo(ids.Length));
                SetTradeScrollOffset(420);
                yield return null;
                const int removed = 18;
                yield return Activate(TradeScrollRows()[removed], "touch");
                float before = TradeScrollList().content.anchoredPosition.y;
                yield return Activate(ButtonFor("确认购买"), "mouse");
                Assert.That(inventory.GetQuantity(ids[removed]), Is.EqualTo(1));
                Assert.That(TradeScrollList().content.anchoredPosition.y, Is.EqualTo(before).Within(1));
                AssertVisibleTradeSelection(goods[removed + 1].Name, controllerFocus: false);
                Capture(View(), "F04-actual-pawnshop-bought-middle");
                SetTradeScrollOffset(float.MaxValue);
                yield return null;
                yield return Activate(TradeScrollRows().Last(), "touch");
                yield return Activate(ButtonFor("确认购买"), "pad");
                Assert.That(inventory.GetQuantity(ids.Last()), Is.EqualTo(1));
                AssertVisibleTradeSelection(goods[^2].Name, controllerFocus: true);

                yield return Activate(ButtonFor("返回"), "mouse");
                // Sale rows follow the restored bag, independently of the pawnshop's stock.
                Array.Reverse(goods);
                inventory.RestoreInventory(1000000, goods.ToDictionary(item => (int)item.Id, _ => 1));
                yield return Activate(ButtonFor("出售物品"), "mouse");
                Assert.That(TradeScrollRows().Select(row => row.name), Is.EqualTo(goods.Select(item => item.Name)));
                SetTradeScrollOffset(420);
                yield return null;
                yield return Activate(TradeScrollRows()[removed], "mouse");
                yield return Activate(ButtonFor("确认出售"), "touch");
                Assert.That(inventory.GetQuantity((int)goods[removed].Id), Is.Zero);
                AssertVisibleTradeSelection(goods[removed + 1].Name, controllerFocus: false);
            }
            finally
            {
                menu.CloseServiceMenu();
                pawnshop.Restore(savedPawnshop);
                inventory.RestoreInventory(savedMoney, savedItems);
                restoreSize();
            }
        }
#endif
    }
}
