// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Data;
    using Dev;
    using NUnit.Framework;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator TradeBrowserRefreshPreservesViewportAndNavigationStillRevealsOffscreenRows()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            int[] devices = InputSystem.devices.Select(device => device.deviceId).ToArray();
            Action restoreSize = SetRenderSize(new Vector2Int(800, 600));
            try
            {
                yield return WaitForRenderSize(new Vector2Int(800, 600));
                menu.ShowMenu();
                MainMenu.NativeTradeOffer[] allOffers = Get<GameResourceProvider>().GetGameItemInfos().Values
                    .Where(item => item.Id > 0).OrderBy(item => item.Id).Take(40)
                    .Select(item => new MainMenu.NativeTradeOffer
                    {
                        ItemId = checked((int)item.Id),
                        Name = item.Name,
                        Type = item.Type,
                        UnitPrice = Math.Max(1, (int)item.Price),
                        Owned = 5,
                        MaxQuantity = 99
                    }).ToArray();
                Assert.That(allOffers.Length, Is.EqualTo(40));
                MainMenu.NativeTradeOffer[] offers = allOffers;
                int selected = offers[0].ItemId, quantity = 1, category = 0, commits = 0;
                string shopId = "scroll-probe:dealer-one";
                bool purchase = true;
                bool bargaining = false;
                void Render()
                {
                    menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                    {
                        ShopId = shopId,
                        ShopName = "商铺",
                        Purchase = purchase,
                        Money = 100000,
                        AllowsBargaining = bargaining,
                        CategoryIndex = category,
                        Categories = new[] { "全部", "其他" },
                        Offers = offers,
                        SelectedItemId = selected,
                        Quantity = quantity,
                        SelectCategory = value =>
                        {
                            category = value;
                            selected = offers[0].ItemId;
                            Render();
                        },
                        SelectItem = id =>
                        {
                            selected = id;
                            quantity = 1;
                            Render();
                        },
                        SetQuantity = value =>
                        {
                            quantity = value;
                            Render();
                        },
                        CommitSingle = (_, _) =>
                        {
                            commits++;
                            quantity = 1;
                            Render();
                        },
                        Back = menu.HideMenu
                    });
                }

                ScrollRect List() => View().Scrolls.Single(scroll => scroll.name == "Trade offers");
                Button[] Rows() => List().content.GetComponentsInChildren<Button>();
                void ScrollTo(float offset)
                {
                    Canvas.ForceUpdateCanvases();
                    ScrollRect scroll = List();
                    scroll.StopMovement();
                    scroll.content.anchoredPosition = new Vector2(0, offset);
                }

                void AssertOffset(float expected)
                {
                    Canvas.ForceUpdateCanvases();
                    Assert.That(List().content.anchoredPosition.y, Is.EqualTo(expected).Within(1f));
                }

                Button QuantityButton() => View().Selectables.OfType<Button>()
                    .Single(button => button.name.StartsWith("数量 ", StringComparison.Ordinal));

                Render();
                yield return null;
                AssertOffset(0);
                const float middle = 600f;
                ScrollTo(middle);
                yield return null;
                yield return Activate(Rows()[23], "mouse");
                Assert.That(selected, Is.EqualTo(allOffers[23].ItemId));
                AssertOffset(middle);
                yield return Activate(Rows()[24], "touch");
                Assert.That(selected, Is.EqualTo(allOffers[24].ItemId));
                AssertOffset(middle);

                yield return Activate(ButtonFor("增加 1"), "mouse");
                Assert.That(quantity, Is.EqualTo(2));
                AssertOffset(middle);
                yield return Activate(QuantityButton(), "mouse");
                yield return Activate(ButtonFor("+1"), "mouse");
                yield return Activate(ButtonFor("取消"), "touch");
                Assert.That(quantity, Is.EqualTo(2));
                AssertOffset(middle);
                yield return Activate(QuantityButton(), "touch");
                yield return Activate(ButtonFor("+1"), "mouse");
                yield return Activate(ButtonFor("确定"), "touch");
                Assert.That(quantity, Is.EqualTo(3));
                AssertOffset(middle);
                yield return Activate(ButtonFor("确认购买"), "mouse");
                Assert.That(commits, Is.EqualTo(1));
                AssertOffset(middle);
                AssertTradeGridColumns(Rows()[24]);
                AssertTradeGridColumns(Rows()[25]);
                Assert.That(Rows()[25].GetComponent<Image>().sprite, Is.SameAs(View().Art.Get(@"ui\assistant\Communal\Buy_Grid.tga")));
                Capture(View(), "F04-trade-middle-after-refresh");

                int originalPrice = allOffers[24].UnitPrice;
                allOffers[24].UnitPrice = int.MaxValue;
                allOffers[24].Owned = 99;
                allOffers[24].CartQuantity = 99;
                allOffers[24].UsesCart = true;
                bargaining = true;
                Render();
                yield return null;
                AssertTradeGridColumns(Rows()[24]);
                Capture(View(), "F04-trade-large-price-and-cart-count");
                allOffers[24].UnitPrice = originalPrice;
                allOffers[24].Owned = 5;
                allOffers[24].CartQuantity = 0;
                allOffers[24].UsesCart = false;
                bargaining = false;
                Render();
                yield return null;

                offers = allOffers.Take(12).ToArray();
                selected = offers.Last().ItemId;
                Render();
                yield return null;
                float maximum = Mathf.Max(0, List().content.rect.height - List().viewport.rect.height);
                AssertOffset(maximum);
                offers = allOffers;
                Render();
                yield return null;
                ScrollTo(middle);
                yield return Activate(ButtonFor("其他"), "mouse");
                AssertOffset(0);
                ScrollTo(middle);
                purchase = false;
                Render();
                yield return null;
                AssertOffset(0);
                ScrollTo(middle);
                yield return Activate(Rows()[23], "touch");
                yield return Activate(ButtonFor("确认出售"), "mouse");
                Assert.That(commits, Is.EqualTo(2));
                AssertOffset(middle);
                AssertTradeGridColumns(Rows()[23]);
                AssertTradeGridColumns(Rows()[24]);
                Assert.That(Rows()[24].GetComponent<Image>().sprite, Is.SameAs(View().Art.Get(@"ui\assistant\Communal\Buy_Grid.tga")));
                Capture(View(), "F04-trade-sale-middle-after-refresh");
                shopId = "scroll-probe:dealer-two";
                selected = offers[0].ItemId;
                Render();
                yield return null;
                AssertOffset(0);
                ScrollTo(middle);
                menu.HideMenu();
                menu.ShowMenu();
                Render();
                yield return null;
                AssertOffset(0);

                Gamepad pad = Gamepad.current;
                if (pad == null || pad.native)
                    pad = InputSystem.AddDevice<Gamepad>();
                yield return NavigateTo(Rows().Last(), pad);
                Assert.That(List().content.anchoredPosition.y, Is.GreaterThan(middle));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(Rows().Last().gameObject));
                Capture(View(), "F04-trade-controller-scroll");
            }
            finally
            {
                menu.HideMenu();
                restoreSize();
                foreach (InputDevice device in InputSystem.devices.ToArray())
                    if (!device.native && !devices.Contains(device.deviceId))
                        InputSystem.RemoveDevice(device);
            }
        }
    }
}
