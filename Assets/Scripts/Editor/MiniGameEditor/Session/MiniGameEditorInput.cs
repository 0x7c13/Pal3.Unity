// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGameEditor
{
    using System.Collections.Generic;
    using Game.MiniGames;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;

    internal sealed class MiniGameEditorInput
    {
        private readonly HashSet<KeyCode> _held = new();
        private readonly HashSet<KeyCode> _pressed = new();
        private MiniGameInput _pad;
        private Vector2? _pointerPosition;
        private readonly Dictionary<int, PadState> _pads = new();
        private int _device;
        private bool _needsRelease;

        private sealed class PadState
        {
            internal uint Buttons, Suppressed;
            internal Vector2 Stick, Arrows, Aim;
            internal float LeftTrigger, RightTrigger;
        }

        internal void Key(KeyCode key, bool down)
        {
            if (key == KeyCode.None)
                return;
            if (down)
            {
                if (_held.Add(key))
                    _pressed.Add(key);
            }
            else
                _held.Remove(key);
        }

        internal void Pad(InputEventPtr evt, InputDevice device)
        {
            if (device is not Gamepad pad || (!evt.IsA<StateEvent>() && !evt.IsA<DeltaStateEvent>()))
                return;
            // Ownership and release baselines belong to a device. An idle second
            // controller must neither erase pending input nor release another's keys.
            if (_device != 0 && _device != pad.deviceId)
                return;
            if (!_pads.TryGetValue(pad.deviceId, out PadState state))
                _pads.Add(pad.deviceId, state = new PadState { Suppressed = _needsRelease ? uint.MaxValue : 0 });
            bool Button(GamepadButton button, UnityEngine.InputSystem.Controls.ButtonControl control)
            {
                uint mask = 1u << (int)button;
                bool before = (state.Buttons & mask) != 0;
                if (!control.ReadValueFromEvent(evt, out float value))
                    return false;
                bool current = value > .5f;
                bool suppressed = (state.Suppressed & mask) != 0;
                if (current)
                    state.Buttons |= mask;
                else
                {
                    state.Buttons &= ~mask;
                    state.Suppressed &= ~mask;
                }
                return current && !before && !suppressed;
            }
            float Axis(UnityEngine.InputSystem.Controls.AxisControl control, float previous) =>
                control.ReadUnprocessedValueFromEvent(evt, out float value) ? value : previous;
            state.Stick = new Vector2(Axis(pad.leftStick.x, state.Stick.x), Axis(pad.leftStick.y, state.Stick.y));
            state.Arrows = new Vector2(Axis(pad.dpad.x, state.Arrows.x), Axis(pad.dpad.y, state.Arrows.y));
            state.Aim = new Vector2(Axis(pad.rightStick.x, state.Aim.x), Axis(pad.rightStick.y, state.Aim.y));
            state.LeftTrigger = Axis(pad.leftTrigger, state.LeftTrigger);
            state.RightTrigger = Axis(pad.rightTrigger, state.RightTrigger);
            var next = new MiniGameInput
            {
                Direction = Vector2.ClampMagnitude(pad.leftStick.ProcessValue(state.Stick) + state.Arrows, 1),
                Aim = pad.rightStick.ProcessValue(state.Aim),
                Zoom = state.RightTrigger - state.LeftTrigger,
                Primary = Button(GamepadButton.South, pad.buttonSouth),
                Cancel = Button(GamepadButton.East, pad.buttonEast),
                Alternate = Button(GamepadButton.West, pad.buttonWest),
                Buy = Button(GamepadButton.North, pad.buttonNorth),
                Previous = Button(GamepadButton.LeftShoulder, pad.leftShoulder),
                Next = Button(GamepadButton.RightShoulder, pad.rightShoulder),
                Delete = Button(GamepadButton.Select, pad.selectButton),
                Toggle = Button(GamepadButton.Start, pad.startButton),
            };
            if (_device == 0)
            {
                if (next.Direction.sqrMagnitude <= .01f && next.Aim.sqrMagnitude <= .01f && Mathf.Abs(next.Zoom) <= .05f && state.Buttons == 0)
                    return;
                _device = pad.deviceId;
            }
            _pad.Direction = next.Direction;
            _pad.Aim = next.Aim;
            _pad.Zoom = next.Zoom;
            _pad.Primary |= next.Primary;
            _pad.Cancel |= next.Cancel;
            _pad.Alternate |= next.Alternate;
            _pad.Buy |= next.Buy;
            _pad.Previous |= next.Previous;
            _pad.Next |= next.Next;
            _pad.Delete |= next.Delete;
            _pad.Toggle |= next.Toggle;
            uint held = state.Buttons & ~state.Suppressed;
            _pad.LeftHeld = (held & (1u << (int)GamepadButton.LeftShoulder)) != 0;
            _pad.RightHeld = (held & (1u << (int)GamepadButton.RightShoulder)) != 0;
        }

        internal void Pointer(Vector2? position, int pressedButton = -1)
        {
            _pointerPosition = position;
            if (pressedButton == 0)
                _pressed.Add(KeyCode.Mouse0);
            else if (pressedButton == 1)
                _pressed.Add(KeyCode.Mouse1);
        }

        internal MiniGameInput Consume()
        {
            MiniGameInput result = _pad;
            result.PointerPosition = _pointerPosition;
            bool Held(KeyCode a, KeyCode b) => _held.Contains(a) || _held.Contains(b);
            bool Pressed(KeyCode a, KeyCode b = KeyCode.None) => _pressed.Contains(a) || b != KeyCode.None && _pressed.Contains(b);
            result.Direction = Vector2.ClampMagnitude(result.Direction + new Vector2(
                (Held(KeyCode.D, KeyCode.RightArrow) ? 1 : 0) - (Held(KeyCode.A, KeyCode.LeftArrow) ? 1 : 0),
                (Held(KeyCode.W, KeyCode.UpArrow) ? 1 : 0) - (Held(KeyCode.S, KeyCode.DownArrow) ? 1 : 0)), 1);
            result.Primary |= Pressed(KeyCode.Space, KeyCode.Return);
            result.Cancel |= Pressed(KeyCode.Escape);
            result.Alternate |= Pressed(KeyCode.Tab);
            result.Previous |= Pressed(KeyCode.Q, KeyCode.Alpha1);
            result.Next |= Pressed(KeyCode.E, KeyCode.Alpha2);
            result.LeftHeld |= _held.Contains(KeyCode.Alpha1);
            result.RightHeld |= _held.Contains(KeyCode.Alpha2);
            result.Buy |= Pressed(KeyCode.F);
            result.Rotate |= Pressed(KeyCode.R);
            result.Toggle |= Pressed(KeyCode.I);
            result.Delete |= Pressed(KeyCode.Delete, KeyCode.Backspace);
            result.PointerPressed = Pressed(KeyCode.Mouse0);
            result.Secondary |= Pressed(KeyCode.Mouse1);
            _pressed.Clear();
            _pad.Primary = _pad.Cancel = _pad.Alternate = _pad.Previous = _pad.Next = _pad.Buy = _pad.Delete = _pad.Toggle = false;
            return result;
        }

        internal void DeviceChanged(InputDevice device, InputDeviceChange change)
        {
            if (change is not (InputDeviceChange.Removed or InputDeviceChange.Disconnected or
                InputDeviceChange.Disabled or InputDeviceChange.SoftReset or InputDeviceChange.HardReset))
                return;
            if (device.deviceId == _device)
                Reset();
            else
            {
                _pads.Remove(device.deviceId);
                _needsRelease = true;
            }
        }

        internal void Reset()
        {
            _held.Clear();
            _pressed.Clear();
            _pad = default;
            _pointerPosition = null;
            _pads.Clear();
            _device = 0;
            _needsRelease = true;
        }
    }
}
