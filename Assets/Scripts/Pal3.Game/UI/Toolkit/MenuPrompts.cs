// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using Input;
    using Settings;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;
    using Device = UnityEngine.InputSystem.InputDevice;

    internal enum MenuDevice
    {
        Pointer, Keyboard, Gamepad, Touch
    }

    // The preference affects hints only. It never filters accepted input.
    internal readonly struct MenuPrompts
    {
        internal readonly MenuDevice Mode;
        internal readonly string Confirm;
        internal readonly string Back;
        internal readonly string Shortcut;
        internal readonly string Compare;
        internal readonly string LeftShoulder;
        internal readonly string RightShoulder;

        internal MenuPrompts(Device device, InputPromptStyle preference)
        {
            Mode = ResolveMode(device, preference);
            var pad = device as Gamepad ?? Gamepad.current;
            bool controller = Mode == MenuDevice.Gamepad;
            Confirm = controller ? Button(pad?.buttonSouth.shortDisplayName, "A") : "Enter";
            Back = controller ? Button(pad?.buttonEast.shortDisplayName, "B") : "Esc";
            bool joystick = controller && device is Joystick;
            LeftShoulder = joystick ? "" : Button(pad?.leftShoulder.shortDisplayName, "LB");
            RightShoulder = joystick ? "" : Button(pad?.rightShoulder.shortDisplayName, "RB");
            Compare = !controller ? "空格" : joystick ? "" : Button(pad?.buttonWest.shortDisplayName, "X");
            Shortcut = Mode switch
            {
                MenuDevice.Keyboard => "F2",
                MenuDevice.Gamepad when device is not Joystick => Button(pad?.buttonNorth.shortDisplayName, "Y"),
                _ => ""
            };
        }

        internal static MenuDevice ResolveMode(Device device, InputPromptStyle preference) =>
            preference switch
            {
                InputPromptStyle.Keyboard => MenuDevice.Keyboard,
                InputPromptStyle.Gamepad => MenuDevice.Gamepad,
                InputPromptStyle.Touch => MenuDevice.Touch,
                _ when InputManager.IsTouchDevice(device) || device == null && Application.isMobilePlatform => MenuDevice.Touch,
                _ when device is Gamepad or Joystick => MenuDevice.Gamepad,
                _ when device is Keyboard => MenuDevice.Keyboard,
                _ => MenuDevice.Pointer
            };

        internal void Apply(VisualElement hints, string dpad)
        {
            hints.style.visibility = Mode is MenuDevice.Gamepad or MenuDevice.Keyboard ? Visibility.Visible : Visibility.Hidden;
            hints.Q<Label>("move-key").text = Mode == MenuDevice.Gamepad ? dpad : "↑ ↓";
            hints.Q<Label>("confirm-key").text = Confirm;
            hints.Q<Label>("back-key").text = Back;
        }

        internal static void Layout(VisualElement hints, float font)
        {
            hints.style.fontSize = font;
            foreach (var label in hints.Children())
            {
                if (label.ClassListContains("key"))
                {
                    label.style.fontSize = font * .94f;
                    label.style.height = Mathf.Round(1.55f * font);
                    label.style.minWidth = label.style.height;
                    label.style.paddingLeft = label.style.paddingRight = .46f * font;
                    label.style.marginRight = .48f * font;
                    label.style.borderTopLeftRadius = label.style.borderTopRightRadius =
                        label.style.borderBottomLeftRadius = label.style.borderBottomRightRadius = .32f * font;
                    float stroke = Mathf.Max(1, Mathf.Round(font / 16));
                    label.style.borderTopWidth = label.style.borderBottomWidth =
                        label.style.borderLeftWidth = label.style.borderRightWidth = stroke;
                }
                else if (label.ClassListContains("hint"))
                    label.style.marginRight = font * 1.5f;
            }
        }

        private static string Button(string label, string fallback) => label switch
        {
            "Cross" => "×",
            "Circle" => "○",
            "Triangle" => "△",
            "Square" => "□",
            "A" or "B" or "X" or "Y" or "L1" or "R1" or "L" or "R" => label,
            _ => fallback
        };
    }
}
