// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Input
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Utilities;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.UI;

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

            _isDisposed = true;
            _climbCameraOrbitRequested = false;
            _isPlayerInputDisabled = true;
            InputSystem.onActionChange -= OnInputActionChange;
            InputSystem.onDeviceChange -= OnDeviceChange;
            RestoreUiRightStick();
            if (_climbCameraActionMap.enabled)
                _climbCameraActionMap.Disable();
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

        public InputDevice GetLastActiveInputDevice()
        {
            return _lastActiveInputDevice;
        }

        private void OnInputActionChange(object action, InputActionChange change)
        {
            if (_isDisposed || change != InputActionChange.ActionPerformed || action is not InputAction { activeControl: { } control })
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

            if (_lastActiveInputDevice == device)
            {
                // After battle hover the same controller can resume without a device change.
                if (device is Gamepad or Joystick or Touchscreen && Cursor.visible)
                {
                    Cursor.visible = false;
                }
                return;
            }

            _lastActiveInputDevice = device;
            Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(device));
        }

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device is Gamepad && device == _lastActiveInputDevice &&
                change is InputDeviceChange.Disconnected or InputDeviceChange.Removed or
                    InputDeviceChange.Disabled or InputDeviceChange.SoftReset or InputDeviceChange.HardReset)
            {
                RecordActiveDevice(null);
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
            _isPlayerInputDisabled = false;

            InputActionMap inputActionMap = state switch
            {
                GameState.UI           => _playerInputActions.UI.Get(),
                GameState.Gameplay     => _playerInputActions.Gameplay.Get(),
                GameState.Cutscene     => _playerInputActions.Cutscene.Get(),
                GameState.VideoPlaying => _playerInputActions.VideoPlaying.Get(),
                GameState.Combat       => _playerInputActions.Combat.Get(),
                GameState.Debug        => _playerInputActions.Debug.Get(),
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