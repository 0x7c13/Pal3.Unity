// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using UI;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using UnityEngine.TestTools;

    public sealed partial class FieldPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldItemsConsumeOneUnitForTheSelectedRecipient()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(1, 1));
            menu.ShowMenu();
#if PAL3
            const int treasure = 1;
#elif PAL3A
            const int treasure = 2;
#endif
            foreach (int id in new[] { 6201, 6205, 6416, 6417 })
            {
                progress.Execute(new ActorSetAttributeValueCommand(1, (int)ActorAttributeType.Hp, 1));
                progress.Execute(new ActorSetAttributeValueCommand(1, (int)ActorAttributeType.Mp, 1));
                inventory.TryAdd(id, 1);
                int before = inventory.GetQuantity(id);
                menu.ShowInventory(id < 6400 ? 0 : treasure, selected: id);
                yield return null;
                var party = (UI.Party.PartyMenu)Field(Field(menu, "_party"), "_menu");
                Assert.That(party.Use(id, 1), Is.True);
                Assert.That(inventory.GetQuantity(id), Is.EqualTo(before - 1));
            }
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldSpellTargetsReportGrowthAtTheCorrectThreshold()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            progress.Execute(new PlayerSetProgressCommand(0, 32, progress.GetEquipment(0, EquipmentSlot.Weapon)));
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(1, 1));
            // Leave enough missing HP for a second cast after the first group heal.
            progress.Execute(new PlayerSetProgressCommand(1, 60, progress.GetEquipment(1, EquipmentSlot.Weapon)));
            menu.ShowMenu();
            foreach (var (spell, rank) in new[] { (302, 2), (302, 3), (302, 4), (324, 4) })
            {
                progress.Execute(new ActorAddSkillCommand(0, spell));
                Assert.That(progress.TryGetSkillInfo(spell, out var info), Is.True);
                int threshold = info.CumulativeUseThresholds[rank - 1];
                Assert.That(progress.TrySetSkillUses(0, spell, threshold - 2), Is.True);
                progress.Execute(new TeamSetAttributeToFullCommand());
                int wounded = spell == 324 ? 1 : 0;
                progress.Execute(new ActorSetAttributeValueCommand(wounded, (int)ActorAttributeType.Hp, 1));
                menu.ShowSpells(0, selected: spell);
                var book = (UI.Party.SpellMenu)Field(Field(menu, "_party"), "_spells");
                var selected = book.Read().Single(s => s.Id == spell);
                int? target = spell == 324 ? null : 0;
                Assert.That(book.Cast(selected, target).Success, Is.True);
                var result = book.Cast(selected, target);
                Assert.That(result.Success && result.Growth, Is.True);
                Assert.That(result.Notice, Does.Contain(info.Name).And.Contain($"Lv. {rank}"));
                Assert.That(progress.TryGetSkillInfo(spell + 1, out var next), Is.True);
                Assert.That(result.Notice.Contains(next.Name), Is.EqualTo(spell == 302 && rank == 4));
                Assert.That(progress.GetSkills(0).Single(skill => skill.Id == spell).Uses, Is.EqualTo(threshold));
            }
            menu.HideMenu();
        }
    }
}
