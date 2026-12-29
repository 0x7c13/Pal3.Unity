// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Input
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using Core.Utilities;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.InputSystem.Utilities;
    using InputState = UnityEngine.InputSystem.LowLevel.InputState;
    using TouchPhase = UnityEngine.InputSystem.TouchPhase;

    public sealed class InputManager : IDisposable
    {
        internal readonly struct CameraOrbitInputActions
        {
            internal readonly InputAction RotateClockwise;
            internal readonly InputAction RotateCounterClockwise;
            internal readonly InputAction Scroll;
            internal readonly InputAction Touch0Start;
            internal readonly InputAction Touch0Delta;
            internal readonly InputAction Touch1Start;
            internal readonly InputAction Touch1Delta;

            internal CameraOrbitInputActions(
                InputAction rotateClockwise,
                InputAction rotateCounterClockwise,
                InputAction scroll,
                InputAction touch0Start,
                InputAction touch0Delta,
                InputAction touch1Start,
                InputAction touch1Delta)
            {
                RotateClockwise = rotateClockwise;
                RotateCounterClockwise = rotateCounterClockwise;
                Scroll = scroll;
                Touch0Start = touch0Start;
                Touch0Delta = touch0Delta;
                Touch1Start = touch1Start;
                Touch1Delta = touch1Delta;
            }
        }

        private readonly PlayerInputActions _playerInputActions;
        private readonly InputActionMap _climbCameraActionMap;
        private readonly CameraOrbitInputActions _climbCameraOrbitActions;
        internal readonly PointerTimeline Pointers = new();
        private readonly Dictionary<(int Device, int Touch), float> _draggedTouches = new();
        private readonly Dictionary<int, (uint Update, Vector2 Position)> _mousePositions = new();
        private InputSettings _unmergedSettings;
        private InputDevice _lastActiveInputDevice;
        private GameState _activeActionMapState = GameState.UI;
        private bool _isPlayerInputDisabled;
        private bool _climbCameraOrbitRequested;
        private bool _isDisposed;
        private int _uiRightStickReservations;
        private Action _restoreUiRightStick;

        public InputManager(PlayerInputActions playerInputActions)
        {
            _playerInputActions = Requires.IsNotNull(playerInputActions, nameof(playerInputActions));
            _climbCameraActionMap = new InputActionMap("ClimbCameraOrbit");
            PlayerInputActions.GameplayActions gameplay = _playerInputActions.Gameplay;
            _climbCameraOrbitActions = new CameraOrbitInputActions(
                CloneCameraAction(_climbCameraActionMap, gameplay.RotateCameraClockwise),
                CloneCameraAction(_climbCameraActionMap, gameplay.RotateCameraCounterClockwise),
                CloneCameraAction(_climbCameraActionMap, gameplay.OnScroll),
                CloneCameraAction(_climbCameraActionMap, gameplay.Touch0Start),
                CloneCameraAction(_climbCameraActionMap, gameplay.Touch0Delta),
                CloneCameraAction(_climbCameraActionMap, gameplay.Touch1Start),
                CloneCameraAction(_climbCameraActionMap, gameplay.Touch1Delta));

            // Goto initial state
            SwitchCurrentActionMap(GameState.UI);

            // Disable unsupported devices
            DisableUnsupportedDevices();

            InputSystem.onActionChange += OnInputActionChange;
            InputSystem.onDeviceChange += OnDeviceChange;
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            InputSystem.onActionChange -= OnInputActionChange;
            InputSystem.onDeviceChange -= OnDeviceChange;
            _climbCameraOrbitRequested = false;
            DisablePlayerInput();
            _isDisposed = true;
            RefreshPointerSampling();
            RestoreUiRightStick();
            _climbCameraActionMap.Dispose();
        }

        internal CameraOrbitInputActions ClimbCameraOrbitActions => _climbCameraOrbitActions;

        internal bool IsClimbCameraOrbitMapEnabled => !_isDisposed && _climbCameraActionMap.enabled;

        internal void SetClimbCameraOrbitRequested(bool requested)
        {
            if (_isDisposed)
                return;

            _climbCameraOrbitRequested = requested;
            SyncClimbCameraActionMap();
        }

        private static InputAction CloneCameraAction(InputActionMap targetMap, InputAction source)
        {
            InputAction clone = targetMap.AddAction(
                name: source.name,
                type: source.type,
                interactions: source.interactions,
                processors: source.processors,
                expectedControlLayout: source.expectedControlType);
            clone.wantsInitialStateCheck = source.wantsInitialStateCheck;

            foreach (InputBinding binding in source.bindings)
            {
                clone.AddBinding(
                    path: binding.effectivePath,
                    interactions: binding.effectiveInteractions,
                    processors: binding.effectiveProcessors,
                    groups: binding.groups);
            }

            return clone;
        }

        private void SyncClimbCameraActionMap()
        {
            if (_isDisposed)
                return;

            bool shouldEnable = !_isPlayerInputDisabled &&
                _activeActionMapState == GameState.Cutscene &&
                _climbCameraOrbitRequested;
            if (shouldEnable)
            {
                if (!_climbCameraActionMap.enabled)
                    _climbCameraActionMap.Enable();
            }
            else if (_climbCameraActionMap.enabled)
            {
                _climbCameraActionMap.Disable();
            }
        }

        internal Action ReserveUiRightStick(EventSystem events)
        {
            if (_isDisposed)
                return null;

            if (_uiRightStickReservations == 0)
            {
                InputAction move = events?.GetComponent<InputSystemUIInputModule>()?.move?.action;
                if (move == null)
                    return null;

                var bindings = new List<(int Index, InputBinding Binding)>();
                _restoreUiRightStick = () =>
                {
                    foreach ((int index, InputBinding binding) in bindings)
                        move.ApplyBindingOverride(index, binding);
                };

                for (int index = 0; index < move.bindings.Count; index++)
                {
                    InputBinding binding = move.bindings[index];
                    if (binding.effectivePath?.StartsWith("<Gamepad>/rightStick/", StringComparison.OrdinalIgnoreCase) != true)
                        continue;
                    bindings.Add((index, binding));
                    binding.overridePath = string.Empty;
                    move.ApplyBindingOverride(index, binding);
                }
            }

            _uiRightStickReservations++;
            return ReleaseUiRightStick;
        }

        private void ReleaseUiRightStick()
        {
            if (_uiRightStickReservations > 0 && --_uiRightStickReservations == 0)
                RestoreUiRightStick();
        }

        private void RestoreUiRightStick()
        {
            _restoreUiRightStick?.Invoke();
            _restoreUiRightStick = null;
            _uiRightStickReservations = 0;
        }

        public PlayerInputActions GetPlayerInputActions()
        {
            return _playerInputActions;
        }

        // Unity tags the joystick synthesized by the on-screen controls.
        private static readonly InternedString OnScreenUsage = new("OnScreen");

        internal static ButtonControl JoystickBackButton(Joystick stick)
        {
            var back = stick.TryGetChildControl("{Cancel}") ?? stick.TryGetChildControl("{SecondaryAction}");
            return back is ButtonControl button && button != stick.trigger ? button : null;
        }

        internal static bool JoystickPressed(Joystick stick, InternedString usage)
        {
            if (stick is not { enabled: true, wasUpdatedThisFrame: true } || IsTouchDevice(stick))
                return false;
            // Generic HID sticks report the first two buttons as actions, without Submit/Cancel.
            var alternate = usage == CommonUsages.Submit ? CommonUsages.PrimaryAction : CommonUsages.SecondaryAction;
            foreach (var control in stick.allControls)
            {
                if (control is ButtonControl button && (button.usages.Contains(usage) || button.usages.Contains(alternate)) &&
                    button.wasPressedThisFrame)
                    return true;
            }
            return false;
        }

        internal static bool HasEnabledTouchscreen => InputSystem.devices.Any(device => device is Touchscreen && device.enabled);

        internal static bool IsTouchDevice(InputDevice device) =>
            device is Touchscreen || device is Joystick && device.usages.Contains(OnScreenUsage);

        internal static bool IsNavigationDevice(InputDevice device) =>
            device is Keyboard or Gamepad || device is Joystick && !IsTouchDevice(device);

        public InputDevice GetLastActiveInputDevice()
        {
            return _lastActiveInputDevice;
        }

        internal bool HasDraggedTouch((int Device, int Touch) contact) => _draggedTouches.ContainsKey(contact);

        private void RecordTouch(TouchControl touch, TouchPhase phase)
        {
            var key = (touch.device.deviceId, touch.touchId.ReadValue());
            Vector2 start = touch.startPosition.ReadValue();
            Vector2 position = touch.position.ReadValue();
            if (phase == TouchPhase.Began)
                _draggedTouches.Remove(key);

            // Keep the furthest drag across frames, even if the finger returns before release.
            // Menu rows use a larger, resolution-dependent tap tolerance than field controls.
            float threshold = EventSystem.current != null ? EventSystem.current.pixelDragThreshold : 10;
            bool dragged = _draggedTouches.TryGetValue(key, out float previous);
            float distanceSquared = Mathf.Max(previous, (position - start).sqrMagnitude);
            dragged |= distanceSquared > 0f && distanceSquared >= threshold * threshold;
            if (dragged && distanceSquared > previous)
                _draggedTouches[key] = distanceSquared;

            var edge = phase switch
            {
                TouchPhase.Began => PointerPhase.Began,
                TouchPhase.Moved => PointerPhase.Moved,
                TouchPhase.Ended => PointerPhase.Ended,
                _ => PointerPhase.Canceled
            };
            int slot = phase is TouchPhase.Ended or TouchPhase.Canceled
                ? ((Touchscreen)touch.device).touches.IndexOfReference(touch) : -1;
            Pointers.Record(Time.frameCount, key, edge, position, dragged, distanceSquared, slot);
            if (phase is TouchPhase.Ended or TouchPhase.Canceled)
                _draggedTouches.Remove(key);
        }

        // A binding replay reports the same position. A real excursion can
        // return to the previous frame's position within one input update.
        private bool MouseMoved(Mouse mouse)
        {
            if (!mouse.wasUpdatedThisFrame)
                return false;
            var position = mouse.position.ReadValue();
            uint update = InputState.updateCount;
            var previous = _mousePositions.TryGetValue(mouse.deviceId, out var last) && last.Update == update
                ? last.Position : mouse.position.ReadValueFromPreviousFrame();
            _mousePositions[mouse.deviceId] = (update, position);
            return position != previous;
        }

        private void OnInputActionChange(object action, InputActionChange change)
        {
            if (_isDisposed || change != InputActionChange.ActionPerformed || action is not InputAction { activeControl: { } control })
                return;

            // Record edges before uGUI groups them by pointer. A retired finger
            // releasing after a mouse move must not switch the input device back.
            if (control.parent is TouchControl touch && touch.device is Touchscreen screen)
            {
                TouchPhase phase = touch.phase.ReadValue();
                if (touch != screen.primaryTouch &&
                    (control == touch.press && phase is TouchPhase.Began or TouchPhase.Ended or TouchPhase.Canceled ||
                        control == touch.position && phase == TouchPhase.Moved))
                    RecordTouch(touch, phase);

                if (phase is TouchPhase.Ended or TouchPhase.Canceled or TouchPhase.None)
                    return;
            }
            else if (control.device is Pointer penOrMouse && penOrMouse is not Touchscreen)
            {
                bool primary = control == penOrMouse.press || penOrMouse is Mouse m && control == m.leftButton ||
                    penOrMouse is Pen pen && control == pen.tip;
                if (primary || control == penOrMouse.position && penOrMouse.press.isPressed)
                {
                    PointerPhase phase = !primary ? PointerPhase.Moved :
                        penOrMouse.press.isPressed ? PointerPhase.Began : PointerPhase.Ended;
                    // A newly enabled action can report a button held since
                    // an earlier frame. Only a real edge starts a new contact.
                    if (phase != PointerPhase.Began || control is ButtonControl { wasPressedThisFrame: true })
                        Pointers.Record(Time.frameCount, (penOrMouse.deviceId, 0), phase, penOrMouse.position.ReadValue());
                    if (phase == PointerPhase.Ended)
                        return;
                }
            }

            if (control.device is Mouse pointer && control == pointer.position && !MouseMoved(pointer))
                return;

            // The battle HUD records accepted inputs itself. Hover reveals the pointer without taking rumble away.
            if (_activeActionMapState == GameState.Combat)
            {
                // A device change can replay UI/Point with the stationary mouse's previous position.
                if (control.device is Mouse mouse && control == mouse.position && !Application.isMobilePlatform && !Cursor.visible &&
                    mouse.position.ReadValue() != mouse.position.ReadValueFromPreviousFrame())
                {
                    Cursor.visible = true;
                }
                return;
            }

            RecordActiveDevice(control.device);
        }

        internal void RecordActiveDevice(InputDevice device)
        {
            if (_isDisposed)
                return;

            // Dragging the on-screen stick alternates between two devices with the same touch prompts.
            var previous = _lastActiveInputDevice;
            _lastActiveInputDevice = device;
            if (previous == device || IsTouchDevice(previous) && IsTouchDevice(device))
            {
                // After battle hover the same controller can resume without a device change.
                if (_activeActionMapState == GameState.Combat && device is Gamepad or Joystick or Touchscreen && Cursor.visible)
                {
                    Cursor.visible = false;
                }
                return;
            }

            // The startup folder picker runs before game services are registered.
            var game = Pal3.Current;
            if (game != null)
                game.Execute(new ActiveInputDeviceChangedNotification(device));
        }

        internal static bool InterruptsPress(InputDeviceChange change) =>
            change is InputDeviceChange.Disconnected or InputDeviceChange.Removed or
                InputDeviceChange.Disabled or InputDeviceChange.SoftReset or InputDeviceChange.HardReset;

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            // The timeline covers resets before uGUI dispatch. An existing
            // capture is also released immediately by its device listener.
            if (device is Pointer pointer && InterruptsPress(change))
            {
                bool reset = change is InputDeviceChange.SoftReset or InputDeviceChange.HardReset;
                Pointers.Interrupt(Time.frameCount, device.deviceId,
                    resetWhilePressed: reset && device is not Touchscreen && pointer.press.isPressed);
                if (device is Mouse)
                    _mousePositions.Remove(device.deviceId);
                if (device is Touchscreen)
                {
                    foreach (var key in _draggedTouches.Keys.Where(key => key.Device == device.deviceId).ToArray())
                        _draggedTouches.Remove(key);
                }
            }
            if (device is Touchscreen && change is InputDeviceChange.Added or InputDeviceChange.Removed or
                InputDeviceChange.Enabled or InputDeviceChange.Disabled)
                RefreshPointerSampling();

            if (device == _lastActiveInputDevice &&
                (device is Gamepad or Joystick && InterruptsPress(change) ||
                    device is Pointer && change is InputDeviceChange.Removed or InputDeviceChange.Disconnected or InputDeviceChange.Disabled))
            {
                RecordActiveDevice(null);
            }
        }

        // FastMouse can merge Down with movement. Touchscreen can merge
        // a swipe out and back into a stationary touch before either uGUI or
        // EnhancedTouch observes it. Restore the original setting when idle.
        private void RefreshPointerSampling()
        {
            bool needsPath = _activeActionMapState is GameState.Gameplay or GameState.Combat or GameState.Cutscene;
            if (!_isDisposed && (_activeActionMapState == GameState.UI ||
                needsPath && HasEnabledTouchscreen))
            {
                if (!InputSystem.settings.disableRedundantEventsMerging)
                {
                    _unmergedSettings = InputSystem.settings;
                    _unmergedSettings.disableRedundantEventsMerging = true;
                }
            }
            else if (_unmergedSettings != null)
            {
                _unmergedSettings.disableRedundantEventsMerging = false;
                _unmergedSettings = null;
            }
        }

        public void SwitchCurrentActionMap(GameState state)
        {
            if (_isDisposed)
                return;

            if (_climbCameraActionMap.enabled)
                _climbCameraActionMap.Disable();
            _playerInputActions.Disable();

            _activeActionMapState = state;
            RefreshPointerSampling();
            _isPlayerInputDisabled = false;

            InputActionMap inputActionMap = state switch
            {
                GameState.UI => _playerInputActions.UI.Get(),
                GameState.Gameplay => _playerInputActions.Gameplay.Get(),
                GameState.Cutscene => _playerInputActions.Cutscene.Get(),
                GameState.VideoPlaying => _playerInputActions.VideoPlaying.Get(),
                GameState.Combat => _playerInputActions.Combat.Get(),
                GameState.Debug => _playerInputActions.Debug.Get(),
                _ => null
            };

            inputActionMap?.Enable();
            SyncClimbCameraActionMap();
        }

        private void DisableUnsupportedDevices()
        {
            // Disable all devices that are not supported
            // Especially for controllers that are used for flight simulation and racing games
            foreach (InputDevice device in
                     InputSystem.devices.Where(device => device.name.StartsWith("Thrustmaster") ||
                                                         device.name.StartsWith("Thustmaster") ||
                                                         device.name.StartsWith("Winwing")))
            {
                // Disable the device
                InputSystem.DisableDevice(device);
            }
        }

        public void DisablePlayerInput()
        {
            if (_isDisposed)
                return;

            _isPlayerInputDisabled = true;
            if (_climbCameraActionMap.enabled)
                _climbCameraActionMap.Disable();
            _playerInputActions.Disable();
        }
    }
}
