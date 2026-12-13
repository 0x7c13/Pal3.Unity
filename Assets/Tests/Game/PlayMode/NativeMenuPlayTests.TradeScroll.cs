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
    using UnityEngine.InputSystem.LowLevel;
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
                        Owned = 0,
                        MaxQuantity = 99
                    }).ToArray();
                Assert.That(allOffers.Length, Is.EqualTo(40));
                MainMenu.NativeTradeOffer[] offers = allOffers;
                int selected = offers[0].ItemId, quantity = 1, category = 0, commits = 0;
                int committedQuantity = 0;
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
                        QuantityStepped = value => quantity = value,
                        SetQuantity = value =>
                        {
                            quantity = value;
                            Render();
                        },
                        CommitSingle = (_, amount) =>
                        {
                            committedQuantity = amount;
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

                void AssertQuantityArrows(bool canDecrease, bool canIncrease)
                {
                    Button decrease = View().Content.GetComponentsInChildren<Button>().Single(button => button.name == "减少 1");
                    Button increase = View().Content.GetComponentsInChildren<Button>().Single(button => button.name == "增加 1");
                    Assert.That(decrease.transform.position.x, Is.LessThan(increase.transform.position.x));
                    // These directions were verified against the original atlas pixels for both games.
                    Assert.That(decrease.interactable, Is.EqualTo(canDecrease));
                    Assert.That(increase.interactable, Is.EqualTo(canIncrease));
                    Assert.That(decrease.GetComponent<Image>().sprite,
                        Is.SameAs(View().Art.Get(@"ui\assistant\Communal\" + (canDecrease ? "Add0.tga" : "UnAdd.tga"))));
                    Assert.That(increase.GetComponent<Image>().sprite,
                        Is.SameAs(View().Art.Get(@"ui\assistant\Communal\" + (canIncrease ? "Sub0.tga" : "UnSub.tga"))));
                    if (canDecrease)
                    {
                        Assert.That(decrease.spriteState.highlightedSprite, Is.SameAs(View().Art.Get(@"ui\assistant\Communal\Add1.tga")));
                        Assert.That(decrease.spriteState.pressedSprite, Is.SameAs(View().Art.Get(@"ui\assistant\Communal\Add2.tga")));
                    }
                    if (canIncrease)
                    {
                        Assert.That(increase.spriteState.highlightedSprite, Is.SameAs(View().Art.Get(@"ui\assistant\Communal\Sub1.tga")));
                        Assert.That(increase.spriteState.pressedSprite, Is.SameAs(View().Art.Get(@"ui\assistant\Communal\Sub2.tga")));
                    }
                }

                Render();
                yield return null;
                AssertOffset(0);
                AssertQuantityArrows(false, true);
                Capture(View(), "feedback099-quantity-minimum");
                const float middle = 600f;
                ScrollTo(middle);
                yield return null;
                yield return Activate(Rows()[23], "mouse");
                Assert.That(selected, Is.EqualTo(allOffers[23].ItemId));
                AssertOffset(middle);
                yield return Activate(Rows()[24], "touch");
                Assert.That(selected, Is.EqualTo(allOffers[24].ItemId));
                AssertOffset(middle);

                var originalList = List();
                yield return Activate(ButtonFor("增加 1"), "mouse");
                Assert.That(List(), Is.SameAs(originalList));
                Assert.That(QuantityButton().name, Is.EqualTo("数量 2/99"));
                Assert.That(quantity, Is.EqualTo(2));
                AssertQuantityArrows(true, true);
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
                yield return Activate(ButtonFor("最大 99"), "mouse");
                Assert.That(quantity, Is.EqualTo(99));
                AssertQuantityArrows(true, false);
                Capture(View(), "feedback099-quantity-maximum");
                yield return Activate(ButtonFor("减少 1"), "touch");
                Assert.That(quantity, Is.EqualTo(98));
                using (var sounds = new OperationFeedbackSoundProbe())
                {
                    Button arrow = ButtonFor("增加 1");
                    yield return Activate(arrow, "mouse");
                    sounds.ExpectOnce("wa004");
                    Assert.That(arrow.interactable, Is.False);
                    yield return ActivatePointer((RectTransform)arrow.transform, "touch");
                    sounds.ExpectOnce("wa004");
                    Assert.That(quantity, Is.EqualTo(99));
                    yield return Activate(ButtonFor("减少 1"), "touch");
                    sounds.ExpectOnce("wa005");
                    Assert.That(quantity, Is.EqualTo(98));
                }
                AssertQuantityArrows(true, true);
                AssertOffset(middle);
                Assert.That(View().Content.Find("Line total").GetComponent<TMPro.TextMeshProUGUI>().text,
                    Is.EqualTo($"{98L * allOffers[24].UnitPrice:N0} 文"));
                yield return Activate(ButtonFor("确认购买"), "mouse");
                Assert.That(commits, Is.EqualTo(1));
                Assert.That(committedQuantity, Is.EqualTo(98));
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
                AssertQuantityArrows(false, true);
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

                // Exercise a fresh controlled pad in both variants. The UI module must bind a newly
                // added device before its first navigation edge, just as Activate("pad") requires.
                Gamepad pad = InputSystem.AddDevice<Gamepad>();
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                var uiInput = (UnityEngine.InputSystem.UI.InputSystemUIInputModule)EventSystem.current.currentInputModule;
                Assert.That(uiInput.move.action.enabled, Is.True);
                Assert.That(uiInput.move.action.controls.Any(control => control.device == pad), Is.True,
                    "The UI navigation action must bind the fresh pad before the first D-pad edge.");
                Assert.That(pad.dpad.ReadValue(), Is.EqualTo(Vector2.zero));
                Debug.Log($"Trade controller probe: freshPad={pad.deviceId}, move={uiInput.move.action.ReadValue<Vector2>()}, " +
                    $"selected={EventSystem.current.currentSelectedGameObject?.name}, target={Rows().Last().name}");
                yield return NavigateTo(Rows().Last(), pad);
                Assert.That(List().content.anchoredPosition.y, Is.GreaterThan(middle));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(Rows().Last().gameObject));
                Capture(View(), "F04-trade-controller-scroll");

                purchase = true;
                selected = offers.Last().ItemId;
                quantity = 97;
                Render();
                yield return null;
                float savedOffset = List().content.anchoredPosition.y;
                yield return Activate(ButtonFor("增加 1"), "pad");
                Assert.That(quantity, Is.EqualTo(98));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("增加 1").gameObject));
                yield return Activate(ButtonFor("增加 1"), "pad");
                Assert.That(quantity, Is.EqualTo(99));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(QuantityButton().gameObject));
                yield return Activate(ButtonFor("减少 1"), "pad");
                Assert.That(quantity, Is.EqualTo(98));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("减少 1").gameObject));
                AssertOffset(savedOffset);
                quantity = 2;
                Render();
                yield return null;
                using (var sounds = new OperationFeedbackSoundProbe())
                {
                    Button arrow = ButtonFor("减少 1");
                    yield return Activate(arrow, "pad");
                    sounds.ExpectOnce("wa005");
                    Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(QuantityButton().gameObject));
                    yield return ActivatePointer((RectTransform)arrow.transform, "mouse");
                    sounds.ExpectOnce("wa004");
                }
                Assert.That(quantity, Is.EqualTo(1));
                Assert.That(commits, Is.EqualTo(2));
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
