// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator WeaponManualUnequipButtonAndPreviewAreBlockedButReplacementStaysAtomic() =>
            WeaponManualUnequipMenu(false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WeaponManualUnequipKeyboardAndGamepadShortcutsAreBlockedWithNonWeaponControls() =>
            WeaponManualUnequipMenu(true);

        private IEnumerator WeaponManualUnequipMenu(bool shortcuts)
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            var team = Get<TeamManager>();
            var infos = Get<GameResourceProvider>().GetGameItemInfos();
            var savedProgress = progress.CaptureProgress();
            var savedItems = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            int savedMoney = inventory.GetTotalMoney();
#if PAL3
            const PlayerActorId actor = PlayerActorId.XueJian;
#elif PAL3A
            const PlayerActorId actor = PlayerActorId.WenHui;
#endif
            const int actorId = (int)actor;
            bool addedActor = !team.IsActorInTeam(actor);
            Keyboard keyboard = null;
            Gamepad pad = null;
            try
            {
                if (addedActor)
                    team.AddActor(actor);
                Assert.That(team.IsActorInTeam(actor), Is.True);
                int[] weapons = infos.Keys.Where(id => progress.CanEquip(actorId, EquipmentSlot.Weapon, id)).OrderBy(id => id).Take(2).ToArray();
                Assert.That(weapons.Length, Is.EqualTo(2), "The fixture needs two compatible weapons from the current game.");
                foreach (int id in weapons)
                    Assert.That(inventory.TryAdd(id, 2), Is.True);
                Assert.That(progress.TryEquip(actorId, EquipmentSlot.Weapon, weapons[0]), Is.True);
                int oldQuantity = inventory.GetQuantity(weapons[0]);
                int newQuantity = inventory.GetQuantity(weapons[1]);
                menu.ShowMenu();
                menu.ShowNativeEquipment(actor, EquipmentSlot.Weapon, selected: weapons[1]);
                yield return null;
                Assert.That(progress.GetEquipment(actorId, EquipmentSlot.Weapon), Is.EqualTo(weapons[0]));
                if (shortcuts)
                {
                    // Return from a removable slot via the real tab before using the shortcuts.
                    menu.ShowNativeEquipment(actor, EquipmentSlot.Clothing);
                    yield return null;
                    yield return Activate(View().Selectables.OfType<UnityEngine.UI.Button>().Single(b => b.name == "EquipTab 武器"), "mouse");
                    Assert.That(EquipmentActionButton("卸下").interactable, Is.False);
                    keyboard = CreateTestDevice<Keyboard>();
                    pad = CreateTestDevice<Gamepad>();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                    // Cross the key listener's creation frame and use real device state.
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.X));
                    yield return null;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return null;
                    Assert.That(progress.GetEquipment(actorId, EquipmentSlot.Weapon), Is.EqualTo(weapons[0]), "X must not clear the weapon slot.");
                    InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.West));
                    yield return null;
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                    Assert.That(progress.GetEquipment(actorId, EquipmentSlot.Weapon), Is.EqualTo(weapons[0]), "Gamepad West must not bypass the weapon restriction.");
                }
                else
                {
                    var unequip = EquipmentActionButton("卸下");
                    Assert.That(unequip.interactable, Is.False, "The weapon menu must disable manual removal.");
                    string badge = NativeLabel("EquipDetailBadge");
                    foreach (bool pointer in new[] { true, false })
                    {
                        PreviewEntry(unequip, pointer);
                        Assert.That(NativeLabel("EquipDetailBadge"), Is.EqualTo(badge), "Disabled weapon removal must not advertise an empty-loadout preview.");
                        Assert.That(NativeLabel("EquipDetailBadge"), Does.Not.Contain("卸下预览"));
                    }
                    ExecuteEvents.Execute(unequip.gameObject, new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }, ExecuteEvents.pointerClickHandler);
                    ExecuteEvents.Execute(unequip.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                    unequip.onClick.Invoke();
                    Assert.That(progress.GetEquipment(actorId, EquipmentSlot.Weapon), Is.EqualTo(weapons[0]), "A raw saved callback must obey the same manual policy as the disabled button.");
                }
                Assert.That(inventory.GetQuantity(weapons[0]), Is.EqualTo(oldQuantity));
                Assert.That(inventory.GetQuantity(weapons[1]), Is.EqualTo(newQuantity));
                Assert.That(progress.GetEquipment(actorId, EquipmentSlot.Weapon), Is.EqualTo(weapons[0]));
                if (!shortcuts)
                {
                    // Existing nonzero replacement must still be one inventory transaction.
                    yield return Activate(EquipmentActionButton("装备"), "mouse");
                    Assert.That(progress.GetEquipment(actorId, EquipmentSlot.Weapon), Is.EqualTo(weapons[1]));
                    Assert.That(inventory.GetQuantity(weapons[0]), Is.EqualTo(oldQuantity + 1));
                    Assert.That(inventory.GetQuantity(weapons[1]), Is.EqualTo(newQuantity - 1));
                }
                foreach (EquipmentSlot slot in new[] { EquipmentSlot.Clothing, EquipmentSlot.Accessory1, EquipmentSlot.Accessory2 })
                {
                    int item = infos.Keys.OrderBy(id => id).First(id => progress.CanEquip(actorId, slot, id));
                    Assert.That(inventory.TryAdd(item, 1), Is.True);
                    Assert.That(progress.TryEquip(actorId, slot, item), Is.True);
                    int quantity = inventory.GetQuantity(item);
                    menu.ShowNativeEquipment(actor, slot, inspectEquipped: true);
                    yield return null;
                    Assert.That(EquipmentActionButton("卸下").interactable, Is.True, "This fix retains the current non-weapon menu behavior.");
                    if (shortcuts)
                    {
                        if (slot == EquipmentSlot.Clothing)
                        {
                            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.X));
                            yield return null;
                            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                        }
                        else
                        {
                            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.West));
                            yield return null;
                            InputSystem.QueueStateEvent(pad, new GamepadState());
                        }
                        yield return null;
                    }
                    else
                        yield return Activate(EquipmentActionButton("卸下"), "mouse");
                    Assert.That(progress.GetEquipment(actorId, slot), Is.Zero);
                    Assert.That(inventory.GetQuantity(item), Is.EqualTo(quantity + 1));
                }
            }
            finally
            {
                menu.HideMenu();
                if (keyboard != null)
                    InputSystem.RemoveDevice(keyboard);
                if (pad != null)
                    InputSystem.RemoveDevice(pad);
                if (addedActor)
                    team.RemoveActor(actor);
                progress.RestoreProgress(savedProgress);
                inventory.RestoreInventory(savedMoney, savedItems);
            }
        }
    }
}
