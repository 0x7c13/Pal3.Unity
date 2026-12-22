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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using NUnit.Framework;
    using UI.NativeMenus;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MedicineActualButtonCommitsOnceThenLocksUntilOriginalPresentationReveals()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            var original = crafting.Capture();
            int money = inventory.GetTotalMoney();
            var items = inventory.GetAllItems().ToDictionary(x => x.Key, x => x.Value);
            try
            {
                crafting.Restore(new SpecialGameplayState
                {
                    Compose = Enumerable.Range(0, 3).ToDictionary(actor => actor,
                        _ => CraftingRules.MedicineIds.Take(6).ToDictionary(id => id, _ => 100))
                });
                inventory.RestoreInventory(money, new Dictionary<int, int> { [6201] = 6 });
                menu.ShowMenu();
                Call(menu, "ShowNativeSpecial", NativeMenuPage.Crafting);
                yield return null;
                ScrollRect Recipes() => View().Scrolls.Single(scroll => scroll.name == "Craft list");
                Recipes().verticalNormalizedPosition = 0f;
                yield return null;
                float offset = Recipes().content.anchoredPosition.y;
                Assert.That(offset, Is.GreaterThan(36f));
                Button craft = ButtonFor("开始制药");
                yield return Activate(craft, "mouse");
                Assert.That(menu.IsNativeMedicinePresenting, Is.True);
                var presentation = View().Content.GetComponent<NativeMedicineCraftingView>();
                Assert.That(presentation, Is.Not.Null);
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(4));
                Assert.That(inventory.GetQuantity(6202), Is.EqualTo(1), "Native success is committed before the five-second reveal.");
                Assert.That(crafting.Capture().Compose[0][6202], Is.EqualTo(100));
                Assert.That(craft.IsInteractable(), Is.False);
                craft.onClick.Invoke();
                Call(menu, "ToggleMainMenu");
                Assert.That(menu.IsNativeMedicinePresenting, Is.True);
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(4));
                Image[] sparks = View().Content.GetComponentsInChildren<Image>(true)
                    .Where(x => x.gameObject.name.StartsWith("Medicine spark ")).ToArray();
                Assert.That(sparks.Length, Is.EqualTo(98));
                var additive = UnityEngine.Resources.Load<UnityEngine.Material>(MainMenu.NativeUiAdditiveMaterialResourcePath);
                Assert.That(additive, Is.Not.Null);
                Assert.That(additive.shader.name, Is.EqualTo("Pal3/UIAdditive"));
                Assert.That(sparks.All(x => x.material == additive), Is.True,
                    "Original ui_par_tex_color.gbf uses SRCALPHA/ONE; all real spark images must share its additive material, not default UI alpha blending.");
                Assert.That(sparks.All(x => x.sprite != null && x.sprite.texture != null), Is.True,
                    "The real original spark texture must be resolved, not a substitute rectangle.");
                presentation.Advance(4.5 - presentation.Elapsed);
                Assert.That(View().Title, Is.EqualTo("药品合成"));
                Assert.That(sparks.Any(x => x.enabled), Is.True);
                CaptureLayoutScreenshot(View(), "Medicine-animation");
                presentation.Advance(1);
                Assert.That(menu.IsNativeMedicinePresenting, Is.False);
                Assert.That(View().Title, Is.EqualTo("合成成功"));
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(4));
                Assert.That(craft.gameObject.activeInHierarchy, Is.True);
                Assert.That(craft.IsInteractable(), Is.False);
                Assert.That(View().Selectables.Contains(craft), Is.False);
                // Allow the dialog one frame to register before testing a real pointer hit.
                yield return null;
                CaptureLayoutScreenshot(View(), "Medicine-success");
                Button confirm = ButtonFor("确定");
                Assert.That(confirm.IsInteractable(), Is.True, "The inherited CanvasGroup must be restored before result confirmation.");
                yield return Activate(confirm, "mouse");
                Assert.That(View().Title, Is.EqualTo("药品合成"));
                Assert.That(ButtonFor("开始制药").IsInteractable(), Is.True);
                Assert.That(additive, Is.SameAs(UnityEngine.Resources.Load<UnityEngine.Material>(MainMenu.NativeUiAdditiveMaterialResourcePath)),
                    "Page cleanup must preserve the shared additive asset.");

                Assert.That(Recipes().content.anchoredPosition.y, Is.EqualTo(offset).Within(.5f));

                // A fresh visit after dismissing the entire menu must start at the first recipe.
                yield return Activate(ButtonFor("开始制药"), "touch");
                View().Content.GetComponent<NativeMedicineCraftingView>().Advance(5.01);
                Assert.That(View().Title, Is.EqualTo("合成成功"));
                Call(menu, "ToggleMainMenu");
                Assert.That(menu.IsOpen, Is.False);
                menu.ShowMenu();
                Call(menu, "ShowNativeSpecial", NativeMenuPage.Crafting);
                yield return null;
                Assert.That(Recipes().content.anchoredPosition.y, Is.EqualTo(0f).Within(.5f));
            }
            finally
            {
                menu.HideMenu();
                crafting.Restore(original);
                inventory.RestoreInventory(money, items);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MedicineRetainedContentRestoreDisposesOwnedSparksAndAllowsAnotherCraft() =>
            MedicineRetainedContentCleanup(false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MedicineRetainedContentServiceCancelDisposesOwnedSparksAndAllowsAnotherCraft() =>
            MedicineRetainedContentCleanup(true);

        private IEnumerator MedicineRetainedContentCleanup(bool closeService)
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            var original = crafting.Capture();
            int money = inventory.GetTotalMoney();
            var items = inventory.GetAllItems().ToDictionary(x => x.Key, x => x.Value);
            try
            {
                crafting.Restore(new SpecialGameplayState
                {
                    Compose = new Dictionary<int, Dictionary<int, int>>
                    {
                        [0] = new() { [6202] = 100 },
                    }
                });
                inventory.RestoreInventory(money, new Dictionary<int, int> { [6201] = 8 });
                menu.ShowMenu();
                Call(menu, "ShowNativeSpecial", NativeMenuPage.Crafting);
                yield return null;
                var content = View().Content;
                var recipe = crafting.GetRecipesForEntry(false).Single();
                Assert.That(Field(menu, "_serviceWaiter"), Is.Null, "This is an ordinary retained menu, not a service page teardown.");
                int rolls = 0, reveals = 0;
                for (int cycle = 0; cycle < 2; cycle++)
                {
                    menu.PresentNativeMedicine(() =>
                    {
                        bool committed = crafting.TryCraftForEntry(recipe, false, () =>
                        {
                            rolls++;
                            return 0;
                        }, out bool success, out string feedback);
                        return (committed, success, feedback);
                    }, () => reveals++);
                    var presentation = content.GetComponent<NativeMedicineCraftingView>();
                    Assert.That(presentation, Is.Not.Null);
                    Image[] sparks = content.GetComponentsInChildren<Image>(true)
                        .Where(image => image.gameObject.name.StartsWith("Medicine spark ")).ToArray();
                    Assert.That(sparks.Length, Is.EqualTo(98), "Each craft must own only its own original 98 spark objects.");
                    var sharedMaterial = sparks[0].material;
                    var sharedSprite = sparks[0].sprite;
                    presentation.Advance(.1);
                    if (closeService)
                        Assert.That(menu.CloseServiceMenu(), Is.Null);
                    else
                        crafting.Restore(crafting.Capture());
                    Assert.That(View().Content, Is.SameAs(content));
                    Assert.That(content.gameObject.activeInHierarchy, Is.True);
                    Assert.That(menu.IsOpen, Is.True);
                    Assert.That(menu.IsNativeMedicinePresenting, Is.False);
                    Assert.That(presentation.IsRunning, Is.False);
                    Assert.That(sparks.All(image => !image.enabled), Is.True, "Cancellation must hide owned particles immediately, before deferred destruction.");
                    presentation.Advance(10);
                    Assert.That(View().Title, Is.EqualTo("药品合成"));
                    Assert.That(inventory.GetQuantity(6201), Is.EqualTo(8 - 2 * (cycle + 1)));
                    Assert.That(inventory.GetQuantity(6202), Is.EqualTo(cycle + 1));
                    Assert.That(rolls, Is.EqualTo(cycle + 1));
                    Assert.That(reveals, Is.Zero);
                    yield return null;
                    Assert.That(content.GetComponentsInChildren<Image>(true).Count(image => image.gameObject.name.StartsWith("Medicine spark ")), Is.Zero,
                        "Retaining Content after cancellation must not leave 98 disabled orphan spark GameObjects.");
                    Assert.That(sharedMaterial, Is.SameAs(UnityEngine.Resources.Load<UnityEngine.Material>(MainMenu.NativeUiAdditiveMaterialResourcePath)));
                    Assert.That(sharedSprite != null, Is.True, "Cleanup owns images, not their shared original sprite or material.");
                }
            }
            finally
            {
                menu.HideMenu();
                crafting.Restore(original);
                inventory.RestoreInventory(money, items);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MedicineFailureAndForcedPageCleanupNeverReplayItsTransactionOrRevealCallback()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            var original = crafting.Capture();
            int money = inventory.GetTotalMoney();
            var items = inventory.GetAllItems().ToDictionary(x => x.Key, x => x.Value);
            try
            {
                for (int cleanup = 0; cleanup < 3; cleanup++)
                {
                    crafting.Restore(new SpecialGameplayState
                    {
                        Compose = new Dictionary<int, Dictionary<int, int>>
                        {
                            [0] = new() { [6202] = 0 },
                        }
                    });
                    inventory.RestoreInventory(money, new Dictionary<int, int> { [6201] = 4 });
                    menu.ShowMenu();
                    Call(menu, "ShowNativeSpecial", NativeMenuPage.Crafting);
                    yield return null;
                    var recipe = crafting.GetRecipesForEntry(false).Single();
                    int rolls = 0, returns = 0;
                    menu.PresentNativeMedicine(() =>
                    {
                        bool committed = crafting.TryCraftForEntry(recipe, false, () =>
                        {
                            rolls++;
                            return 99;
                        }, out bool success, out string feedback);
                        return (committed, success, feedback);
                    }, () => returns++);
                    var presentation = View().Content.GetComponent<NativeMedicineCraftingView>();
                    Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
                    Assert.That(inventory.GetQuantity(6202), Is.Zero);
                    Assert.That(crafting.Capture().Compose[0][6202], Is.EqualTo(1));
                    Assert.That(rolls, Is.EqualTo(1));
                    if (cleanup == 0)
                    {
                        var craft = ButtonFor("开始制药");
                        presentation.Advance(5.01);
                        Assert.That(craft.gameObject.activeInHierarchy, Is.True);
                        Assert.That(craft.IsInteractable(), Is.False);
                        Assert.That(ButtonFor("确定").IsInteractable(), Is.True);
                        Assert.That(View().Title, Is.EqualTo("合成失败"));
                    }
                    else if (cleanup == 1)
                        menu.HideMenu();
                    else
                        menu.Execute(new ResetGameStateCommand());
                    Assert.That(presentation.IsRunning, Is.False);
                    presentation.Advance(10);
                    Assert.That(menu.IsNativeMedicinePresenting, Is.False);
                    Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
                    Assert.That(crafting.Capture().Compose[0][6202], Is.EqualTo(1));
                    Assert.That(rolls, Is.EqualTo(1));
                    Assert.That(returns, Is.Zero);
                    if (cleanup != 0)
                        Assert.That(menu.IsOpen, Is.False);
                    menu.HideMenu();
                }
            }
            finally
            {
                menu.HideMenu();
                crafting.Restore(original);
                inventory.RestoreInventory(money, items);
            }
        }
    }
}
#endif
