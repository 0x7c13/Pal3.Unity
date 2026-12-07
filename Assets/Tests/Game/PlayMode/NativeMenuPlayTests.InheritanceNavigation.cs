// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Dev;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using NUnit.Framework;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class TempSaveSlotsScope : IDisposable
        {
            private readonly string _directory = Path.Combine(Application.persistentDataPath, "Saves", "PAL3A");
            private readonly int[] _slots;
            private readonly Dictionary<string, byte[]> _backups = new();

            internal TempSaveSlotsScope(params int[] slots)
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                _slots = slots;
                Directory.CreateDirectory(_directory);
                foreach (int slot in _slots)
                {
                    foreach (string path in Directory.GetFiles(_directory, $"slot_{slot:00}.save*"))
                    {
                        _backups[path] = File.ReadAllBytes(path);
                        File.Delete(path);
                    }
                }
            }

            public void Dispose()
            {
                foreach (int slot in _slots)
                {
                    foreach (string path in Directory.GetFiles(_directory, $"slot_{slot:00}.save*"))
                    {
                        File.Delete(path);
                    }
                }

                foreach (KeyValuePair<string, byte[]> entry in _backups)
                {
                    File.WriteAllBytes(entry.Key, entry.Value);
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritancePromptEnterHonorsFocusedCancelWithoutDoubleSubmission()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            SeedRemakeInheritance();
            var menu = Get<MainMenu>();
            var states = Get<GameStateManager>();

            menu.ShowInitView();
            yield return null;
            yield return Activate(ButtonFor("新的故事"), "mouse");
            yield return ReadyInheritanceChoice();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("继承通关进度").gameObject));

            Transform firstPrompt = View().Content;
            try
            {
                states.EnterDebugState();
                yield return InheritanceKey(Key.Enter);
                Assert.That(ReferenceEquals(View().Content, firstPrompt), Is.True, "Debug input ownership must suppress prompt Enter.");
            }
            finally
            {
                states.LeaveDebugState();
            }

            yield return InheritanceKey(Key.RightArrow);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("不继承").gameObject));
            yield return InheritanceKey(Key.Enter);
            Assert.That(menu.IsOpen, Is.False, "Enter on focused No must start a normal new game.");
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(200));
            Assert.That(Get<InventoryManager>().GetQuantity(6201), Is.EqualTo(3));
            Assert.That(Get<InventoryManager>().GetQuantity(6205), Is.EqualTo(3));
            Assert.That(Get<BattleManager>().Progress.IsMonsterRecorded(7412), Is.False);

            menu.ShowInitView();
            yield return null;
            yield return Activate(ButtonFor("新的故事"), "mouse");
            yield return ReadyInheritanceChoice();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("继承通关进度").gameObject));
            yield return InheritanceKey(Key.Enter);
            yield return ReadyInheritanceChoice();
            Assert.That(menu.IsOpen, Is.True);
            Assert.That(View().Title, Is.EqualTo("继承通关进度"), "Prompt Enter must not double-submit the next page.");

            yield return Activate(ButtonFor("读取进度"), "pad");
            yield return ReadyInheritanceChoice();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("继承并开始").gameObject));
            yield return InheritanceKey(Key.RightArrow);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("取消").gameObject));
            yield return InheritanceKey(Key.Enter);
            yield return ReadyInheritanceChoice();
            Assert.That(menu.IsOpen, Is.True, "Enter on focused Cancel must return to the file page.");
            Assert.That(View().Title, Is.EqualTo("继承通关进度"), "Cancel Enter must not double-submit on the file page.");
            Button slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(slot98.gameObject));

            yield return Activate(ButtonFor("读取进度"), "pad");
            yield return ReadyInheritanceChoice();
            yield return InheritanceKey(Key.RightArrow);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("取消").gameObject));
            yield return InheritanceKey(Key.Space);
            Assert.That(menu.IsOpen, Is.False, "Space must keep selecting Yes even when Cancel has focus.");
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(61234));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceFilePageHeldArrowRepeatUpdatesSlotSelectionAndFirstEnter()
        {
            yield return BootAndEnter();
            using var tempSlots = new TempSaveSlotsScope(96, 97, 99);
            using var scope = new InheritanceMenuScope(this);
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(96), Is.True);
            Assert.That(saves.SaveGameStateToSlot(97), Is.True);
            SeedRemakeInheritance();

            yield return OpenInheritanceFilePage();
            yield return ReadyInheritanceChoice();
            var menu = Get<MainMenu>();
            Button slot96 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_96");
            Button slot97 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_97");
            Button slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
            Button loadButton = ButtonFor("读取进度");

            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(slot98.gameObject));
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(98));
            Assert.That(loadButton.interactable, Is.True);

            yield return InheritanceKey(Key.UpArrow);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(slot97.gameObject));
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(97));
            Assert.That(loadButton.interactable, Is.False);

            yield return InheritanceKey(Key.UpArrow);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(slot96.gameObject));
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(96));
            Assert.That(loadButton.interactable, Is.False);

            Keyboard keyboard = Keyboard.current;
            Assert.That(keyboard, Is.Not.Null);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.DownArrow));
            try
            {
                yield return Wait(
                    () => EventSystem.current.currentSelectedGameObject == slot97.gameObject,
                    "initial DownArrow move to SaveSlot_97");
                yield return Wait(
                    () => EventSystem.current.currentSelectedGameObject == slot98.gameObject,
                    "held DownArrow repeat move to SaveSlot_98");
            }
            finally
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            }

            yield return null;
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(slot98.gameObject));
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(98),
                "Held keyboard repeat onto SaveSlot_98 must update the selected slot.");
            Assert.That(loadButton.interactable, Is.True,
                "Held keyboard repeat onto SaveSlot_98 must re-enable Load.");

            yield return InheritanceKey(Key.Enter);
            Assert.That(View().Title, Is.EqualTo("继承并开始"),
                "First Enter after held repeat onto SaveSlot_98 must open confirmation.");
            yield return ReadyInheritanceChoice();
            yield return InheritanceKey(Key.Escape);
            yield return ReadyInheritanceChoice();

            slot97 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_97");
            slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
            loadButton = ButtonFor("读取进度");
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(slot98.gameObject));

            Gamepad pad = Gamepad.current;
            if (pad == null || pad.native)
            {
                pad = InputSystem.AddDevice<Gamepad>();
                yield return null;
            }

            try
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadUp));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }

            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(slot97.gameObject));
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(98),
                "Gamepad focus traversal must keep the previously selected archive.");
            Assert.That(loadButton.interactable, Is.True);

            yield return Activate(slot97, "mouse");
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(97));
            Assert.That(loadButton.interactable, Is.False);

            yield return Activate(slot98, "mouse");
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(98));
            Assert.That(loadButton.interactable, Is.True);
        }
    }
}
#endif
