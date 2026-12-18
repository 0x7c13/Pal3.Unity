// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using BattleEditor;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using GameSystems.Trading;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine.EventSystems;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Model = global::Pal3.Battle;
    using Random = UnityEngine.Random;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator ShopEquipmentTrialFixedPriceAccessoriesClearOnBackAndSwapIndependently()
        {
            yield return BootAndEnter();
            const string path = @"DealScript\AnyShop\q01any1.txt";
            const int wrist = 8101;
            const int ring = 8103;
            var inventory = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            var actors = progress.CaptureProgress();
            var items = inventory.GetItemsInBagOrder().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            Button Trial(int slot) => View().Selectables.OfType<Button>().Single(button =>
                button.name == $"Trial 0 Accessory{slot}" && button.interactable);

            try
            {
                Assert.That(inventory.TryGetItemInfo(wrist, out var first), Is.True);
                Assert.That(inventory.TryGetItemInfo(ring, out var second), Is.True);
                Assert.That(progress.TryEquip(0, EquipmentSlot.Accessory1, 0), Is.True);
                Assert.That(progress.TryEquip(0, EquipmentSlot.Accessory2, 0), Is.True);
                inventory.RestoreInventory(10000, new Dictionary<int, int>());
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(path));
                yield return null;
                yield return null;
                yield return Activate(ButtonFor("购买"), "mouse");
                yield return Activate(ButtonFor(first.Name), "mouse");
                yield return Activate(ButtonFor("加入清单"), "touch");
                yield return Activate(Trial(1), "touch");
                yield return Activate(ButtonFor("返回"), "mouse");
                yield return Activate(ButtonFor("购买"), "mouse");
                yield return Activate(ButtonFor(first.Name), "mouse");
                Assert.That(View().Selectables.OfType<Button>().Any(button =>
                    button.name.StartsWith("Trial ", StringComparison.Ordinal)), Is.False);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(10000));
                yield return Activate(ButtonFor("增加 1"), "mouse");
                yield return Activate(ButtonFor("加入清单"), "touch");
                yield return Activate(Trial(1), "pad");
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(Trial(1).gameObject),
                    "The first slot should remain focused for undo or a move to the second slot.");
                yield return Activate(Trial(1), "pad");
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(Trial(1).gameObject));
                yield return Activate(Trial(1), "pad");
                yield return Activate(Trial(2), "mouse");
                yield return Activate(ButtonFor(second.Name), "mouse");
                yield return Activate(ButtonFor("加入清单"), "touch");
                yield return Activate(Trial(1), "mouse");
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Accessory1), Is.Zero);
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Accessory2), Is.Zero);
                yield return Activate(ButtonFor("核对清单（3件）"), "mouse");
                yield return Activate(ButtonFor("确认整单"), "touch");
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Accessory1), Is.EqualTo(ring));
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Accessory2), Is.EqualTo(wrist));
                Assert.That(inventory.GetQuantity(wrist), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(ring), Is.Zero);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(10000 - first.Price * 2 - second.Price));
            }
            finally
            {
                Get<MainMenu>().CloseServiceMenu();
                inventory.RestoreInventory(money, items);
                progress.RestoreProgress(actors);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ShopEquipmentTrialInQ01CommitsOnlyOnNormalAndAcceptedOrders()
        {
            yield return BootAndEnter();
            const string path = @"DealScript\WeaponShop\q01weapon.txt";
            const int actor = (int)PlayerActorId.LongKui;
            const int original = 82101;
            const int candidate = 82102;
            var resources = Get<GameResourceProvider>();
            using var battle = new BattleData(resources.DataRoot, resources.Codepage);
            var shop = ServiceScript.Read(resources, path);
            var inventory = Get<InventoryManager>();
            var menu = Get<MainMenu>();
            var team = Get<TeamManager>();
            var progress = Get<PlayerProgressManager>();
            var formation = team.GetActorsInTeam().ToDictionary(id => (int)id, id => (int)team.GetFormationPosition(id));
            var actors = progress.CaptureProgress();
            var items = inventory.GetItemsInBagOrder().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            var random = Random.state;

            Button FindButton(string prefix) => View().Selectables.OfType<Button>().Single(button =>
                button.name.StartsWith(prefix, StringComparison.Ordinal) && button.interactable);

            try
            {
                Assert.That(shop.AllowsBargaining, Is.True);
                Assert.That(inventory.TryGetItemInfo(candidate, out var item), Is.True);
                team.RestoreFormation(new Dictionary<int, int> { [0] = 0, [actor] = 1 });
                foreach (int fold in new[] { 10, 9, 5 })
                {
                    progress.RestoreProgress(actors);
                    Assert.That(progress.GetEquipment(actor, EquipmentSlot.Weapon), Is.EqualTo(original));
                    inventory.RestoreInventory(100000, new Dictionary<int, int>());
                    Pal3.Instance.Execute(new UIShowDealerMenuCommand(path));
                    yield return null;
                    yield return null;
                    yield return Activate(ButtonFor("购买"), "mouse");
                    yield return Activate(ButtonFor(item.Name), "mouse");
                    yield return Activate(ButtonFor("加入待购"), "touch");
                    yield return Activate(FindButton($"Trial {actor} Weapon"), "touch");
                    Assert.That(ButtonFor("撤回"), Is.Not.Null);
                    Assert.That(View().Content.GetComponentsInChildren<TextMeshProUGUI>().Any(label =>
                        label.name == $"Equip unchanged {actor}"), Is.True);
                    yield return Activate(ButtonFor("撤回"), "mouse");
                    Assert.That(View().Content.GetComponentsInChildren<TextMeshProUGUI>().Single(label =>
                        label.name == $"Equip delta {actor} W").text, Is.EqualTo("+18"));
                    yield return Activate(FindButton($"Trial {actor} Weapon"), "mouse");
                    Assert.That(progress.GetEquipment(actor, EquipmentSlot.Weapon), Is.EqualTo(original));
                    Assert.That(inventory.GetQuantity(candidate), Is.Zero);
                    yield return Activate(FindButton("结算待购"), "touch");
                    yield return Activate(ButtonFor("返回选购"), "mouse");
                    Assert.That(ButtonFor("撤回"), Is.Not.Null);
                    yield return Activate(FindButton("结算待购"), "touch");
                    if (fold == 10)
                        yield return Activate(FindButton("按原价购买"), "mouse");
                    else
                    {
                        // Q01 accepts a low roll at 9/10. At 5/10 it never accepts
                        // and a low refusal roll consumes patience until a forced sale.
                        int attempts = fold == 5 ? shop.Patience : 1;
                        for (int i = 0; i < attempts; i++)
                        {
                            Button offer = FindButton($"{fold} 折 ·");
                            int seed = 0;
                            do
                            {
                                Random.InitState(++seed);
                            } while (Random.Range(0, 1024) >= 256);
                            Random.InitState(seed);
                            offer.onClick.Invoke();
                            yield return null;
                        }
                    }

                    bool forced = fold == 5;
                    int paid = fold == 9 ? item.Price * 9 / 10 : item.Price;
                    Assert.That(inventory.GetTotalMoney(), Is.EqualTo(100000 - paid));
                    Assert.That(inventory.GetQuantity(candidate), Is.EqualTo(forced ? 1 : 0));
                    Assert.That(inventory.GetQuantity(original), Is.EqualTo(forced ? 0 : 1));
                    int equipped = forced ? original : candidate;
                    Assert.That(progress.GetEquipment(actor, EquipmentSlot.Weapon), Is.EqualTo(equipped));
                    var ally = (Model.BattleParticipant)Call(Get<BattleManager>().Progress, "CreateAlly",
                        battle, PlayerActorId.LongKui, Model.BattleSlot.Water);
                    Assert.That(ally.Equipment[(int)EquipmentSlot.Weapon], Is.EqualTo(equipped));
                    yield return Activate(ButtonFor("离开"), "mouse");
                }
            }
            finally
            {
                menu.CloseServiceMenu();
                inventory.RestoreInventory(money, items);
                progress.RestoreProgress(actors);
                team.RestoreFormation(formation);
                Random.state = random;
            }
            AssertQaAudioMuted();
        }
    }
}
#endif
