// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using Input;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;

    // Semantic input can come from devices, an editor window, or a deterministic test.
    internal struct MiniGameInput
    {
        internal Vector2 Direction, Aim;
        internal float Zoom;
        internal Vector2? PointerPosition;
        internal bool DeviceSample, PointerFromTouch;
        internal bool Primary, Cancel, Alternate, Previous, Next, Buy, Rotate, Delete, Toggle;
        internal bool LeftHeld, RightHeld, Secondary, SecondaryHeld, AnyPressed, PointerPressed;

        internal static Joystick PhysicalStick => Joystick.current is { enabled: true } stick &&
            !InputManager.IsTouchDevice(stick) ? stick : null;

        private static bool AnyButtonPressed(InputDevice device)
        {
            if (device != null && device.wasUpdatedThisFrame)
            {
                foreach (var control in device.allControls)
                {
                    if (control is ButtonControl button && button.wasPressedThisFrame)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        internal void SampleAnyPress()
        {
            if (!DeviceSample)
                return;
            AnyPressed = Keyboard.current?.anyKey.wasPressedThisFrame == true || AnyButtonPressed(Gamepad.current) || AnyButtonPressed(PhysicalStick);
            PointerPressed = AnyButtonPressed(Mouse.current);
            // Touchscreen also sends a synthetic tap button on release.
            if (!PointerPressed && Touchscreen.current is { wasUpdatedThisFrame: true } screen)
            {
                foreach (var touch in screen.touches)
                {
                    if (touch.press.wasPressedThisFrame)
                    {
                        PointerPressed = true;
                        break;
                    }
                }
            }
        }

        internal static bool StickUpCancel => PhysicalStick is { } stick && stick.stick.ReadValue().y > .65f &&
            InputManager.JoystickPressed(stick, CommonUsages.Cancel);

        internal static MiniGameInput Devices()
        {
            Keyboard keyboard = Keyboard.current;
            Gamepad pad = Gamepad.current;
            var joystick = PhysicalStick;
            bool secondary = Mouse.current?.rightButton.wasPressedThisFrame == true;
            return new MiniGameInput
            {
                Direction = Vector2.ClampMagnitude((pad?.leftStick.ReadValue() ?? Vector2.zero) + (pad?.dpad.ReadValue() ?? Vector2.zero) +
                    (joystick?.stick.ReadValue() ?? Vector2.zero) +
                    new Vector2((keyboard?.dKey.isPressed == true || keyboard?.rightArrowKey.isPressed == true ? 1 : 0) -
                        (keyboard?.aKey.isPressed == true || keyboard?.leftArrowKey.isPressed == true ? 1 : 0),
                        (keyboard?.wKey.isPressed == true || keyboard?.upArrowKey.isPressed == true ? 1 : 0) -
                        (keyboard?.sKey.isPressed == true || keyboard?.downArrowKey.isPressed == true ? 1 : 0)), 1),
                Aim = pad?.rightStick.ReadValue() ?? Vector2.zero,
                Zoom = (pad?.rightTrigger.ReadValue() ?? 0) - (pad?.leftTrigger.ReadValue() ?? 0),
                DeviceSample = true,
                PointerPosition = secondary ? Mouse.current?.position.ReadValue() : Pointer.current?.position.ReadValue(),
                PointerFromTouch = !secondary && Pointer.current is Touchscreen,
                Primary = keyboard?.spaceKey.wasPressedThisFrame == true || keyboard?.enterKey.wasPressedThisFrame == true ||
                    pad?.buttonSouth.wasPressedThisFrame == true || joystick?.trigger.wasPressedThisFrame == true,
                Cancel = keyboard?.escapeKey.wasPressedThisFrame == true || pad?.buttonEast.wasPressedThisFrame == true ||
                    InputManager.JoystickPressed(joystick, CommonUsages.Cancel),
                Alternate = keyboard?.tabKey.wasPressedThisFrame == true || pad?.buttonWest.wasPressedThisFrame == true,
                Previous = keyboard?.qKey.wasPressedThisFrame == true || keyboard?.digit1Key.wasPressedThisFrame == true || pad?.leftShoulder.wasPressedThisFrame == true,
                Next = keyboard?.eKey.wasPressedThisFrame == true || keyboard?.digit2Key.wasPressedThisFrame == true || pad?.rightShoulder.wasPressedThisFrame == true,
                LeftHeld = keyboard?.digit1Key.isPressed == true || pad?.leftShoulder.isPressed == true,
                RightHeld = keyboard?.digit2Key.isPressed == true || pad?.rightShoulder.isPressed == true,
                Buy = keyboard?.fKey.wasPressedThisFrame == true || pad?.buttonNorth.wasPressedThisFrame == true,
                Rotate = keyboard?.rKey.wasPressedThisFrame == true,
                Delete = keyboard?.deleteKey.wasPressedThisFrame == true || pad?.selectButton.wasPressedThisFrame == true,
                Toggle = keyboard?.iKey.wasPressedThisFrame == true || pad?.startButton.wasPressedThisFrame == true,
                Secondary = secondary,
                SecondaryHeld = Mouse.current?.rightButton.isPressed == true,
            };
        }
    }
}
