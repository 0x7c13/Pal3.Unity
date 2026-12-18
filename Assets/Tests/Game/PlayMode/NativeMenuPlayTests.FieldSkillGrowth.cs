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
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldItemsLightOnlyTheRecipientWithTheOriginalItemColors()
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
            foreach (var (id, r, g, b) in new[] { (6201, 168, 168, 28), (6205, 28, 88, 168), (6416, 88, 168, 28), (6417, 138, 84, 224) })
            {
                progress.Execute(new ActorSetAttributeValueCommand(1, (int)ActorAttributeType.Hp, 1));
                progress.Execute(new ActorSetAttributeValueCommand(1, (int)ActorAttributeType.Mp, 1));
                inventory.TryAdd(id, 1);
                int before = inventory.GetQuantity(id);
                menu.ShowNativeInventory(id < 6400 ? 0 : treasure, selected: id);
                yield return null;
                ButtonFor("使用").onClick.Invoke();
                yield return null;
                Assert.That(View().Content.GetComponentsInChildren<NativeRecoverySparks>(), Is.Empty);
                ButtonFor(progress.GetName(1)).onClick.Invoke();
                Assert.That(inventory.GetQuantity(id), Is.EqualTo(before - 1));
                var effects = View().Content.GetComponentsInChildren<NativeRecoverySparks>();
                Assert.That(effects.Select(effect => effect.name), Is.EqualTo(new[] { "Recovery sparks 1" }));
                var effect = effects.Single();
                Assert.That(effect.raycastTarget, Is.False);
                yield return Wait(() => (int)Field(effect, "_frame") > 0, "item sparks");
                using var mesh = new VertexHelper();
                typeof(NativeRecoverySparks).GetMethod("OnPopulateMesh", Members,
                    binder: null, types: new[] { typeof(VertexHelper) }, modifiers: null).Invoke(effect, new object[] { mesh });
                Assert.That(mesh.currentVertCount, Is.EqualTo(12 * 2 * 4));
                var vertex = new UIVertex();
                mesh.PopulateUIVertex(ref vertex, 0);
                Assert.That((int)vertex.color.r, Is.InRange(r, r + 9));
                Assert.That((int)vertex.color.g, Is.InRange(g, g + 9));
                Assert.That((int)vertex.color.b, Is.InRange(b, b + 9));
                ButtonFor("返回").onClick.Invoke();
            }
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldSpellTargetsShowGrowthAndReturnToListWithoutExtraCast()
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
                menu.ShowNativeSkills(0, selected: spell);
                yield return null;
                ButtonFor("施放").onClick.Invoke();
                yield return null;
                string target = spell == 324 ? "全队" : progress.GetName(0);
                ButtonFor(target).onClick.Invoke();
                Assert.That(View().Title, Is.EqualTo(info.Name));
                var sparks = View().Content.GetComponentsInChildren<NativeRecoverySparks>();
                Assert.That(sparks.Select(effect => effect.name), Is.EqualTo(new[] { "Recovery sparks " + wounded }),
                    "A healthy caster paying MP must not light up as a recovery target.");
                if (rank == 2)
                {
                    var effect = sparks.Single();
                    using var mesh = new VertexHelper();
                    var populate = typeof(NativeRecoverySparks).GetMethod("OnPopulateMesh", Members,
                        binder: null, types: new[] { typeof(VertexHelper) }, modifiers: null);
                    populate.Invoke(effect, new object[] { mesh });
                    Assert.That(mesh.currentVertCount, Is.Zero, "Do not stack the unplaced particles at the top edge.");
                    yield return Wait(() => (int)Field(effect, "_frame") > 0, "first recovery spark step");
                    populate.Invoke(effect, new object[] { mesh });
                    Assert.That(mesh.currentVertCount, Is.Positive);
                    yield return Wait(() => !effect.enabled, "recovery sparks to finish");
                }
                else
                    yield return null;
                Assert.That(progress.CanUseFieldSkill(0, spell, spell == 324 ? null : (PlayerActorId?)0), Is.True);
                ButtonFor(target).onClick.Invoke();
                yield return null;
                string message = NativeLabel("Skill upgrade");
                Assert.That(message, Does.Contain(progress.GetName(0)).And.Contain(info.Name).And.Contain($"{rank} 级"));
                Assert.That(progress.TryGetSkillInfo(spell + 1, out var next), Is.True);
                Assert.That(message.Contains(next.Name), Is.EqualTo(spell == 302 && rank == 4));
                Assert.That(View().Content.GetComponentsInChildren<Button>().Count(button => button.interactable), Is.EqualTo(1));
                int mp = progress.GetCurrentAttributes(0)[(int)ActorAttributeType.Mp];
                ButtonFor("确定").onClick.Invoke();
                yield return null;
                Assert.That(View().Title, Is.EqualTo("仙术"));
                Assert.That(progress.GetCurrentAttributes(0)[(int)ActorAttributeType.Mp], Is.EqualTo(mp));
                Assert.That(progress.GetSkills(0).Single(skill => skill.Id == spell).Uses, Is.EqualTo(threshold));
                Assert.That(View().Content.GetComponentsInChildren<NativeRecoverySparks>(), Is.Empty);
            }
            menu.HideMenu();
        }
    }
}
