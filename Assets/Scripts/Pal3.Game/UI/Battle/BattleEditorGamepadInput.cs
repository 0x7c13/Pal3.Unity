// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle.Presentation;
    using Game.Input;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.InputSystem.LowLevel;

    // Input actions intentionally ignore Editor updates. Use the editor's
    // existing event stream and flush once after its native input update.
    public sealed class BattleEditorGamepadInput : IDisposable
    {
        private readonly Func<bool> _canReceive;
        private readonly Func<bool> _canUseLeftTrigger;
        private readonly Action<BattleEditorGamepadIntent> _dispatch;
        private readonly Func<double> _clock;
        private readonly Action<BattleEditorGamepadIntent> _collect;
        private readonly Dictionary<int, DeviceState> _devices = new();
        private readonly List<DeviceState> _iteration = new();
        private readonly List<PendingIntent> _ready = new();
        private readonly List<PendingIntent> _deviceChangePoints = new();
        private InputDevice _pointingDevice;

        private int _suspensionVersion;
        private DeviceState _collectingState;
        private long _eventSequence;
        private bool _disposed;

        internal InputDevice PointingDevice => _pointingDevice;

        internal InputDevice DispatchingDevice
        {
            get; private set;
        }

        private readonly struct PendingIntent
        {
            public readonly DeviceState State;
            public readonly BattleEditorGamepadState Policy;
            public readonly BattleEditorGamepadIntent Intent;
            public readonly InputDevice PointingDevice;
            public readonly int NavigationVersion, SuspensionVersion;

            public PendingIntent(DeviceState state, BattleEditorGamepadIntent intent)
            {
                State = state;
                Policy = state.Policy;
                PointingDevice = null;
                Intent = intent;
                NavigationVersion = Policy.NavigationVersion;
                SuspensionVersion = Policy.SuspensionVersion;
            }

            public PendingIntent(InputDevice device, BattleEditorGamepadIntent intent, int suspensionVersion)
            {
                State = null;
                Policy = null;
                PointingDevice = device;
                Intent = intent;
                NavigationVersion = 0;
                SuspensionVersion = suspensionVersion;
            }
        }

        private PendingIntent PointingReset(InputDevice device)
        {
            return new PendingIntent(device, new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.ResetPointing,
                BattleHudDirection.Neutral, false, ++_eventSequence * 2,
                BattleHudDirection.Neutral), _suspensionVersion);
        }

        private sealed class DeviceState
        {
            public readonly InputDevice Device;

            public BattleEditorGamepadState Policy
            {
                get; private set;
            }

            private readonly Vector2Control _stick;
            private bool _baselineDirty;
            private const float TriggerPress = .55f;
            private const float TriggerRelease = .30f;
            private float _stickX, _stickY;
            private bool _up, _down, _left, _right;
            private BattleEditorGamepadButtons _buttons;
            private readonly (ButtonControl Control, BattleEditorGamepadButtons Button)[] _controls;

            public BattleEditorGamepadSnapshot Snapshot => new(_stickX, _stickY, (_right ? 1 : 0) - (_left ? 1 : 0), (_up ? 1 : 0) - (_down ? 1 : 0), _buttons);

            public DeviceState(InputDevice device)
            {
                Device = device;
                if (device is Joystick joystick)
                {
                    _stick = joystick.stick;
                    var confirm = (joystick.trigger, BattleEditorGamepadButtons.Confirm);
                    _controls = InputManager.JoystickBackButton(joystick) is { } cancel
                        ? new[] { confirm, (cancel, BattleEditorGamepadButtons.Cancel) }
                        : new[] { confirm };
                }
                else
                {
                    var pad = (Gamepad)device;
                    _stick = pad.leftStick;
                    _controls = new[]
                    {
                        (pad.buttonSouth, BattleEditorGamepadButtons.Confirm),
                        (pad.buttonEast, BattleEditorGamepadButtons.Cancel),
                        (pad.buttonWest, BattleEditorGamepadButtons.Primary),
                        (pad.buttonNorth, BattleEditorGamepadButtons.Repeat),
                        (pad.leftShoulder, BattleEditorGamepadButtons.PreviousSection),
                        (pad.rightShoulder, BattleEditorGamepadButtons.NextSection),
                        (pad.startButton, BattleEditorGamepadButtons.Transport)
                    };
                }
                RebuildBaseline();
            }

            public void MarkReset()
            {
                // ResetDevice notifies listeners before replacing its state,
                // so reading controls from that callback would cache old data.
                _baselineDirty = true;
                Policy.Suspend();
            }

            public void EnsureBaseline()
            {
                if (_baselineDirty)
                    RebuildBaseline();
            }

            private void RebuildBaseline()
            {
                _stickX = _stick.x.ReadValue();
                _stickY = _stick.y.ReadValue();
                _buttons = BattleEditorGamepadButtons.None;
                if (Device is Gamepad pad)
                {
                    _up = pad.dpad.up.isPressed;
                    _down = pad.dpad.down.isPressed;
                    _left = pad.dpad.left.isPressed;
                    _right = pad.dpad.right.isPressed;
                    if (pad.leftTrigger.ReadValue() >= TriggerPress)
                        _buttons = BattleEditorGamepadButtons.LeftTrigger;
                }
                foreach ((ButtonControl control, BattleEditorGamepadButtons button) in _controls)
                    if (control.isPressed)
                        _buttons |= button;
                Policy = new BattleEditorGamepadState(Snapshot);
                _baselineDirty = false;
            }

            public void Read(InputEventPtr input)
            {
                // Read actual layout controls rather than assuming GPAD state
                // memory. Partial delta events retain every absent control.
                if (_stick.x.ReadValueFromEvent(input, out float x))
                    _stickX = x;
                if (_stick.y.ReadValueFromEvent(input, out float y))
                    _stickY = y;
                if (Device is Gamepad pad)
                {
                    // Separate thresholds keep trigger noise from producing extra presses.
                    if (pad.leftTrigger.ReadValueFromEvent(input, out float trigger))
                    {
                        if (trigger >= TriggerPress)
                            _buttons |= BattleEditorGamepadButtons.LeftTrigger;
                        else if (trigger <= TriggerRelease)
                            _buttons &= ~BattleEditorGamepadButtons.LeftTrigger;
                    }
                    ReadButton(pad.dpad.up, input, ref _up);
                    ReadButton(pad.dpad.down, input, ref _down);
                    ReadButton(pad.dpad.left, input, ref _left);
                    ReadButton(pad.dpad.right, input, ref _right);
                }
                foreach ((ButtonControl control, BattleEditorGamepadButtons button) in _controls)
                    if (control.ReadValueFromEvent(input, out float value))
                        _buttons = control.IsValueConsideredPressed(value) ? _buttons | button : _buttons & ~button;
            }

            private static void ReadButton(ButtonControl control, InputEventPtr input, ref bool pressed)
            {
                if (control.ReadValueFromEvent(input, out float value))
                    pressed = control.IsValueConsideredPressed(value);
            }
        }

        public BattleEditorGamepadInput(Func<bool> canReceive, Action<BattleEditorGamepadIntent> dispatch, Func<double> clock = null, Func<bool> canUseLeftTrigger = null)
        {
            _canReceive = canReceive ?? throw new ArgumentNullException(nameof(canReceive));
            _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
            _canUseLeftTrigger = canUseLeftTrigger;
            _clock = clock ?? (() => BattleGui.TimeSeconds);
            _collect = Collect;
            foreach (Gamepad gamepad in Gamepad.all)
                _devices[gamepad.deviceId] = new DeviceState(gamepad);
            InputSystem.onEvent += OnEvent;
            InputSystem.onAfterUpdate += OnAfterUpdate;
            InputSystem.onDeviceChange += OnDeviceChange;
        }

        private void OnEvent(InputEventPtr input, InputDevice device)
        {
            if (_disposed || device is not (Gamepad or Joystick) || InputManager.IsTouchDevice(device) ||
                !device.enabled || !(input.IsA<StateEvent>() || input.IsA<DeltaStateEvent>()))
                return;
            if (!_devices.TryGetValue(device.deviceId, out DeviceState state))
                _devices.Add(device.deviceId, state = new DeviceState(device));
            state.EnsureBaseline();
            BattleEditorGamepadSnapshot before = state.Snapshot;
            state.Read(input);
            BattleEditorGamepadSnapshot snapshot = state.Snapshot;
            bool canReceive = IsBattleInputUpdate && !input.handled && _canReceive();
            if (canReceive && (snapshot.Buttons & ~before.Buttons) != BattleEditorGamepadButtons.None)
                foreach (DeviceState other in _devices.Values)
                    if (!ReferenceEquals(other, state))
                        other.Policy.SealNavigation();
            state.Policy.Sample(snapshot, canReceive, ++_eventSequence);
            // Keep the full state event available to Unity and other tools.
        }

        private static bool IsBattleInputUpdate => UnityEngine.Application.isPlaying
            ? InputState.currentUpdateType is InputUpdateType.Dynamic or InputUpdateType.Fixed
            : InputState.currentUpdateType == InputUpdateType.Editor;

        private void OnAfterUpdate()
        {
            if (_disposed || !IsBattleInputUpdate)
                return;
            _iteration.Clear();
            _ready.Clear();
            foreach (DeviceState state in _devices.Values)
                _iteration.Add(state);
            double now = _clock();
            foreach (DeviceState state in _iteration)
            {
                if (_disposed)
                    break;
                if (!state.Device.added || !state.Device.enabled)
                {
                    state.Policy.Suspend();
                    continue;
                }
                state.EnsureBaseline();
                _collectingState = state;
                state.Policy.Advance(now, _canReceive(), _collect);
            }
            _collectingState = null;
            _ready.AddRange(_deviceChangePoints);
            _deviceChangePoints.Clear();
            // Native arrival order also applies across controllers. Device
            // dictionary order must never decide which menu a Confirm sees.
            _ready.Sort((left, right) => left.Intent.Sequence.CompareTo(right.Intent.Sequence));
            foreach (PendingIntent pending in _ready)
            {
                if (_disposed)
                    break;
                DeviceState state = pending.State;
                if (state == null)
                {
                    if (pending.SuspensionVersion != _suspensionVersion || !_canReceive())
                        continue;
                    if (UpdatePointingOwner(pending.PointingDevice, pending.Intent))
                        _dispatch(pending.Intent);
                    continue;
                }
                if (!state.Device.added || !state.Device.enabled || !ReferenceEquals(state.Policy, pending.Policy) ||
                    state.Policy.SuspensionVersion != pending.SuspensionVersion ||
                    pending.Intent.IsRepeat && state.Policy.NavigationVersion != pending.NavigationVersion)
                    continue;
                if (!_canReceive())
                {
                    state.Policy.Suspend();
                    continue;
                }
                // A preceding Confirm may have opened another page and reset
                // navigation. This later fresh gesture is still a new gesture.
                BattleEditorGamepadIntent intent = pending.Intent;
                if (intent.Kind is BattleEditorGamepadIntentKind.LeftTrigger or BattleEditorGamepadIntentKind.LeftTriggerOrConfirm)
                {
                    // Resolve after earlier events (including Back) in this update.
                    // An unavailable trigger must leave a simultaneous Confirm intact.
                    bool available = _canUseLeftTrigger == null || _canUseLeftTrigger();
                    if (!available && intent.Kind == BattleEditorGamepadIntentKind.LeftTrigger)
                        continue;
                    if (available)
                        state.Policy.ResetNavigation();
                    intent = new BattleEditorGamepadIntent(available ? BattleEditorGamepadIntentKind.LeftTrigger : BattleEditorGamepadIntentKind.Confirm,
                        intent.Direction, false, intent.Sequence, intent.PointingDirection);
                }
                state.Policy.NotifyDispatched(intent, now);
                if (UpdatePointingOwner(state.Device, intent))
                {
                    DispatchingDevice = state.Device;
                    try
                    {
                        _dispatch(intent);
                    }
                    finally
                    {
                        DispatchingDevice = null;
                    }
                }
            }
        }

        private bool UpdatePointingOwner(InputDevice device, BattleEditorGamepadIntent intent)
        {
            if (intent.PointingDirection is not { } direction)
                return true;
            if (intent.IsRepeat && _pointingDevice != device)
                return false;
            // A release ends held input but leaves the selection with its owner.
            // Only a reset of that device should move the wheel back to Attack.
            if (intent.Kind == BattleEditorGamepadIntentKind.ResetPointing)
            {
                if (_pointingDevice != device)
                    return false;
                _pointingDevice = null;
                return true;
            }
            if (intent.Kind == BattleEditorGamepadIntentKind.Point && direction == BattleHudDirection.Neutral)
                return _pointingDevice == device;
            _pointingDevice = device;
            return true;
        }

        private void Collect(BattleEditorGamepadIntent intent)
        {
            if (_collectingState != null)
                _ready.Add(new PendingIntent(_collectingState, intent));
        }

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (!InputManager.InterruptsPress(change) || !_devices.TryGetValue(device.deviceId, out DeviceState state))
                return;
            if (_canReceive())
                state.Policy.CapturePendingPointing(intent =>
                {
                    // Preserve the accepted position and its original order,
                    // but never revive a command or a list step after reset.
                    var point = new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Point, intent.Direction,
                        false, intent.Sequence, intent.PointingDirection);
                    _deviceChangePoints.Add(new PendingIntent(device, point, _suspensionVersion));
                });
            _deviceChangePoints.Add(PointingReset(device));
            if (change is InputDeviceChange.Removed or InputDeviceChange.Disconnected)
                _devices.Remove(device.deviceId);
            else
                state.MarkReset();
        }

        public void Suspend()
        {
            _suspensionVersion++;
            _pointingDevice = null;
            _deviceChangePoints.Clear();
            foreach (DeviceState state in _devices.Values)
                state.Policy.Suspend();
        }

        public void ResetNavigation()
        {
            foreach (DeviceState state in _devices.Values)
                state.Policy.ResetNavigation();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            InputSystem.onEvent -= OnEvent;
            InputSystem.onAfterUpdate -= OnAfterUpdate;
            InputSystem.onDeviceChange -= OnDeviceChange;
            _devices.Clear();
            _pointingDevice = null;
            _deviceChangePoints.Clear();
        }
    }
}
