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
    using GameSystems.Inventory;
    using GameSystems.Special;
    using NUnit.Framework;
    using UI;
    using UnityEngine.TestTools;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MedicineCommitsOnceThenLocksUntilPresentationReveals()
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
                Call(menu, "ShowSpecialPage", MenuSection.Crafting);
                yield return null;
                var recipe = crafting.GetRecipesForEntry(false).First(r => r.Actor == 0);
                int attempts = 0;
                for (int i = 0; i < 2; i++)
                {
                    menu.PresentMedicine(() =>
                    {
                        attempts++;
                        bool committed = crafting.TryCraftForEntry(recipe, false, () => 0, out bool success, out string feedback);
                        return (committed, success, feedback);
                    }, () => { });
                }
                Assert.That(attempts, Is.EqualTo(1));
                Assert.That(menu.IsMedicinePresenting, Is.True);
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(4));
                Assert.That(inventory.GetQuantity(6202), Is.EqualTo(1));
                yield return Wait(() => !menu.IsMedicinePresenting, "medicine reveal");
                Assert.That(attempts, Is.EqualTo(1));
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
                    Call(menu, "ShowSpecialPage", MenuSection.Crafting);
                    yield return null;
                    var recipe = crafting.GetRecipesForEntry(false).Single();
                    int rolls = 0, returns = 0;
                    menu.PresentMedicine(() =>
                    {
                        bool committed = crafting.TryCraftForEntry(recipe, false, () =>
                        {
                            rolls++;
                            return 99;
                        }, out bool success, out string feedback);
                        return (committed, success, feedback);
                    }, () => returns++);
                    Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
                    Assert.That(inventory.GetQuantity(6202), Is.Zero);
                    Assert.That(crafting.Capture().Compose[0][6202], Is.EqualTo(1));
                    Assert.That(rolls, Is.EqualTo(1));
                    if (cleanup == 0)
                    {
                        yield return Wait(() => !menu.IsMedicinePresenting, "failed medicine reveal");
                    }
                    else if (cleanup == 1)
                        menu.HideMenu();
                    else
                        menu.Execute(new ResetGameStateCommand());
                    Assert.That(menu.IsMedicinePresenting, Is.False);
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
