// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using UI;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using UnityEngine.TestTools;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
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
            menu.ShowInventory(selected: 6201);
            yield return null;

            var bag = (UI.Party.InventoryMenu)Field(Field(menu, "_party"), "_bag");
            var target = Get<TeamManager>().GetActorsInMenuOrder().Last();
            Assert.That(bag.Describe(6201).Usable, Is.False);
            Assert.That(progress.TryUseFieldItem(6201, target), Is.False);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(1));
            int wounded = (int)target;
            progress.Execute(new ActorSetAttributeValueCommand(wounded, (int)ActorAttributeType.Hp, 1));
            Assert.That(bag.Describe(6201).Usable, Is.True);

            void CheckBag(string sort, params int[] ids)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (bag.SortNext() != sort)
                        continue;
                    Assert.That(bag.List(0).Select(item => item.Id), Is.EqualTo(ids));
                    return;
                }
                Assert.Fail(sort);
            }

#if PAL3
            CheckBag("价格排序", 6201, 6205, 6202);
            CheckBag("功能排序", 6201, 6202, 6205);
            CheckBag("可用优先", 6202, 6201, 6205);
#elif PAL3A
            CheckBag("价格排序", 6202, 6205, 6201);
            CheckBag("功能排序", 6201, 6202, 6205);
#endif
            menu.ShowEquipment(0, EquipmentSlot.Weapon);
            var options = (UI.Party.EquipmentOptions)Field(Field(menu, "_party"), "_options");
            var original = options.Candidates.ToArray();
            void CheckGear(string sort, params int[] ids)
            {
                for (int i = 0; i < 4; i++)
                {
                    options.SortNext();
                    Assert.That(options.Candidates, Is.EquivalentTo(original), "Sorting reuses the existing gear previews.");
                    if (options.Sort != sort)
                        continue;
                    Assert.That(options.Candidates.Select(item => item.Id), Is.EqualTo(ids));
                    return;
                }
                Assert.Fail(sort);
            }

#if PAL3
            CheckGear("价格排序", 82111, 82102, 82112);
            CheckGear("功能排序", 82102, 82111, 82112);
            CheckGear("属性排序", 82102, 82112, 82111);
#elif PAL3A
            CheckGear("价格排序", 82112, 82111, 82102);
            CheckGear("属性排序", 82112, 82111, 82102);
#endif
            menu.HideMenu();
            AssertQaAudioMuted();
        }
    }
}
