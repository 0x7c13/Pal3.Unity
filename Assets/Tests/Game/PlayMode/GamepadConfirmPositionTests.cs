// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Game.Input;
    using NUnit.Framework;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.InputSystem.LowLevel;

    public sealed class GamepadConfirmPositionTests
    {
        [TestCase("Keyboard", "enter", true)]
        [TestCase("Keyboard", "escape", false)]
        [TestCase("Joystick", "trigger", true)]
        public void NonGamepadSubmitAndCancelRetainTheirUsageBindings(string layout, string control, bool confirm)
        {
            var background = InputSystem.settings.backgroundBehavior;
            var editor = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputDevice device = null;
            using var actions = new PlayerInputActions();
            int submit = 0;
            int cancel = 0;
            actions.UI.Submit.performed += _ => submit++;
            actions.UI.Cancel.performed += _ => cancel++;
            try
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                device = InputSystem.AddDevice(layout);
                actions.UI.Enable();
                InputSystem.Update();
                using (StateEvent.From(device, out InputEventPtr state))
                {
                    ((ButtonControl)device[control]).WriteValueIntoEvent(1f, state);
                    InputSystem.QueueEvent(state);
                }
                InputSystem.Update();
                Assert.That(submit, Is.EqualTo(confirm ? 1 : 0));
                Assert.That(cancel, Is.EqualTo(confirm ? 0 : 1));
            }
            finally
            {
                actions.Disable();
                if (device != null)
                    InputSystem.RemoveDevice(device);
                InputSystem.settings.backgroundBehavior = background;
                InputSystem.settings.editorInputBehaviorInPlayMode = editor;
            }
        }

        [TestCase("Gamepad", true)]
        [TestCase("Gamepad", false)]
        [TestCase("SwitchProControllerHID", true)]
        [TestCase("SwitchProControllerHID", false)]
        [TestCase("SwitchProGamepadiOS", true)]
        [TestCase("SwitchProGamepadiOS", false)]
        public void MenuConfirmAndBackKeepTheSamePhysicalButtonsAsBattle(string layout, bool south)
        {
            var background = InputSystem.settings.backgroundBehavior;
            var editor = InputSystem.settings.editorInputBehaviorInPlayMode;
            Gamepad device = null;
            using var actions = new PlayerInputActions();
            int submit = 0;
            int cancel = 0;
            int exit = 0;
            actions.UI.Submit.performed += _ => submit++;
            actions.UI.Cancel.performed += _ => cancel++;
            actions.UI.ExitCurrentShowingMenu.performed += _ => exit++;
            try
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                device = (Gamepad)InputSystem.AddDevice(layout);
                actions.UI.Enable();
                InputSystem.Update();
                ButtonControl button = south ? device.buttonSouth : device.buttonEast;
                using (StateEvent.From(device, out InputEventPtr state))
                {
                    button.WriteValueIntoEvent(1f, state);
                    InputSystem.QueueEvent(state);
                }
                InputSystem.Update();
                Assert.That(submit, Is.EqualTo(south ? 1 : 0));
                Assert.That(cancel, Is.EqualTo(south ? 0 : 1));
                Assert.That(exit, Is.EqualTo(south ? 0 : 1));
                Assert.That(submit > 0 && exit > 0, Is.False,
                    "One button must not confirm an item and exit its page in the same input event.");
            }
            finally
            {
                actions.Disable();
                if (device != null)
                    InputSystem.RemoveDevice(device);
                InputSystem.settings.backgroundBehavior = background;
                InputSystem.settings.editorInputBehaviorInPlayMode = editor;
            }
        }
    }
}
