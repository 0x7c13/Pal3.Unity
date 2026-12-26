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
    using PointerType = UnityEngine.UIElements.PointerType;

    internal enum MenuCommand
    {
        Point, Previous, Next, Confirm, Back, Shortcut, Left, Right, PreviousTab, NextTab
    }

    internal abstract partial class MenuScreen
    {
        private InputManager _input;
        private PlayerInputActions.UIActions _actions;
        private InputPromptStyle _preference;
        private Device _device;
        private int _inputFrame;
        private int _direction;
        private (int Step, Device Source) _pendingMove;
        private bool _waitForNeutral;
        private float _repeat;
        private int _pointer = -1;
        private (int Device, int Touch) _touch;
        private int _touchSerial;
        private Vector2 _origin;
        private VisualElement _pressed;

        internal (Mouse Device, Vector2 Position, double Time)? CurrentMouseClick
        {
            get; private set;
        }

        protected float DragThreshold { get; set; } = 10f;

        protected virtual bool HasShortcut => false;

        protected virtual bool AcceptsNavigation => true;

        protected virtual bool HorizontalNavigation => false;

        protected virtual float HorizontalRepeatInterval => .13f;

        protected virtual bool ShoulderNavigation => false;

        protected virtual bool TabNavigation => false;

        protected virtual bool UseWestShortcut => false;

        internal void UpdatePreference(InputPromptStyle preference)
        {
            if (_preference == preference)
                return;
            _preference = preference;
            OnPrompts(new MenuPrompts(_device, preference));
        }

        protected bool SubmitHeld => _actions.Submit.IsPressed() && !_actions.Submit.WasReleasedThisFrame();

        protected bool Pressed(VisualElement target) => target != null && _pressed == target;

        protected virtual void OnPress(VisualElement target)
        {
        }

        protected bool Ready => Interactive && _inputFrame != Time.frameCount;

        private void BindInput()
        {
            _inputFrame = Time.frameCount;
            Root.RegisterCallback<PointerDownEvent>(PointerDown);
            Root.RegisterCallback<PointerMoveEvent>(PointerMove);
            Root.RegisterCallback<PointerUpEvent>(PointerUp);
            Root.RegisterCallback<PointerLeaveEvent>(e => CancelPointer(e.pointerId));
            Root.RegisterCallback<PointerCancelEvent>(e => CancelPointer(e.pointerId));
            Root.RegisterCallback<PointerCaptureOutEvent>(e => CancelPointer(e.pointerId));
        }

        protected void OnEnable()
        {
            InputSystem.onDeviceChange += DeviceChanged;
            _actions.Navigate.performed += Navigate;
            _actions.Navigate.canceled += Navigate;
        }

        protected void OnDisable()
        {
            InputSystem.onDeviceChange -= DeviceChanged;
            _actions.Navigate.performed -= Navigate;
            _actions.Navigate.canceled -= Navigate;
            ResetInput();
        }

        // Keep a tap even when both edges arrive before LateUpdate. The held direction
        // controls repeats independently, so releasing and pressing again starts a new step.
        private void Navigate(InputAction.CallbackContext context)
        {
            var axis = context.ReadValue<Vector2>();
            bool horizontal = HorizontalNavigation && Mathf.Abs(axis.x) > Mathf.Abs(axis.y);
            if (Mathf.Abs(horizontal ? axis.x : axis.y) < .55f)
            {
                _direction = 0;
                _waitForNeutral = false;
                return;
            }

            int step = horizontal ? (axis.x > 0 ? 2 : -2) : (axis.y > 0 ? -1 : 1);
            if (_waitForNeutral || _direction == step)
                return;
            _direction = step;
            _pendingMove = (step, context.control.device);
            _repeat = Time.unscaledTime + .4f;
        }

        private void DeviceChanged(Device device, InputDeviceChange change)
        {
            if (device != _device || !InputManager.InterruptsPress(change))
                return;
            ResetInput();
            ChangeDevice(null);
        }

        protected void ChangeDevice(Device device)
        {
            if (_device == device && device != null)
                return;
            _device = device;
            OnPrompts(new MenuPrompts(device, _preference));
        }

        private void CancelPointer(int id)
        {
            if (id < 0 || id != _pointer)
                return;
            _pointer = -1;
            _touch = default;
            _touchSerial = 0;
            _pressed?.RemoveFromClassList("pressed");
            _pressed = null;
            if (Root.HasPointerCapture(id))
                Root.ReleasePointer(id);
        }

        // UI Toolkit identifies a touch slot, while the input timeline identifies each physical contact.
        private void TrackTouch(Touchscreen screen, int pointer)
        {
            int slot = pointer - PointerId.touchPointerIdBase;
            if ((uint)slot >= (uint)screen.touches.Count)
                return;
            _touch = (screen.deviceId, screen.touches[slot].touchId.ReadValue());
            _touchSerial = _input.Pointers.Read(Time.frameCount, _touch).Serial;
        }

        // A captured UI Toolkit control can receive PointerUp even for a canceled touch.
        protected static bool IsPointerRelease(PointerCaptureOutEvent e)
        {
            if (e.relatedTarget != null)
                return false;
            int slot = e.pointerId - PointerId.touchPointerIdBase;
            var screen = Touchscreen.current;
            return screen == null || (uint)slot >= screen.touches.Count ||
                screen.touches[slot].phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Ended;
        }

        // A whole drag can reach the panel as a single release.
        private bool TouchInterrupted(bool releasing = false)
        {
            if (_touch == default)
                return false;
            var frame = _input.Pointers.Read(Time.frameCount, _touch);
            return frame.Canceled || frame.Serial != _touchSerial ||
                frame.MaxDistanceSquared > DragThreshold * DragThreshold ||
                releasing && _touchSerial != 0 && !frame.Released;
        }

        private void PointerDown(PointerDownEvent e)
        {
            if (!Ready || e.button != 0 || !e.isPrimary || e.target is not VisualElement element)
                return;
            if (TouchInterrupted())
                CancelPointer(_pointer);
            if (_pressed != null)
                return;
            Device source = e.pointerType == PointerType.touch ? Touchscreen.current :
                e.pointerType == PointerType.pen ? Pen.current : Mouse.current;
            // Native controls such as ListView own the gesture but still change the prompts.
            ChangeDevice(source);
            if (!AcceptsPointer(element))
                return;
            _pointer = e.pointerId;
            if (source is Touchscreen screen)
            {
                TrackTouch(screen, _pointer);
                if (TouchInterrupted())
                {
                    CancelPointer(_pointer);
                    return;
                }
            }
            _pressed = element;
            _origin = e.position;
            Root.CapturePointer(_pointer);
            element.AddToClassList("pressed");
            OnCommand(MenuCommand.Point, element);
            OnPress(element);
        }

        private bool Dragged(Vector2 position) => (_origin - position).sqrMagnitude > DragThreshold * DragThreshold;

        private void PointerMove(PointerMoveEvent e)
        {
            if (TouchInterrupted())
                CancelPointer(_pointer);
            if (_pressed != null)
            {
                if (_pointer == e.pointerId && (Dragged(e.position) || !_pressed.worldBound.Contains(e.position)))
                    CancelPointer(e.pointerId);
                return;
            }
            if (!Ready || e.pointerType != PointerType.mouse || e.deltaPosition.sqrMagnitude == 0)
                return;
            ChangeDevice(Mouse.current);
            if (e.target is VisualElement target && AcceptsPointer(target))
                OnCommand(MenuCommand.Point, target);
        }

        private void PointerUp(PointerUpEvent e)
        {
            if (e.pointerId != _pointer || e.button != 0 || _pressed == null)
                return;
            var target = _pressed;
            bool interrupted = TouchInterrupted(releasing: true);
            CancelPointer(e.pointerId);
            if (interrupted || !Ready || _actions.Cancel.WasPressedThisFrame() || Dragged(e.position) ||
                target.panel != Root.panel || !target.enabledInHierarchy || !target.worldBound.Contains(e.position))
                return;

            // Carry the originating click across synchronous page teardown for gameplay's click guard.
            if (e.pointerType == PointerType.mouse && _device is Mouse mouse)
                CurrentMouseClick = (mouse, mouse.position.ReadValue(), mouse.lastUpdateTime);
            try
            {
                Dispatch(MenuCommand.Confirm, target);
            }
            finally
            {
                CurrentMouseClick = null;
            }
        }

        private void Dispatch(MenuCommand command, VisualElement target = null)
        {
            _inputFrame = Time.frameCount;
            CancelPointer(_pointer);
            OnCommand(command, target);
        }

        private void ReadInput()
        {
            var move = _pendingMove;
            _pendingMove = default;
            if (!Interactive)
            {
                ResetInput();
                return;
            }
            if (!Ready)
                return;

            if (TouchInterrupted() || _pressed != null && _pressed.panel != Root.panel)
                CancelPointer(_pointer);

            if (_actions.Cancel.WasPressedThisFrame())
            {
                ChangeDevice(_actions.Cancel.activeControl?.device ?? _input.GetLastActiveInputDevice());
                Dispatch(MenuCommand.Back);
                return;
            }
            if (HasShortcut && ShortcutDevice() is { } source)
            {
                _input.RecordActiveDevice(source);
                ChangeDevice(source);
                Dispatch(MenuCommand.Shortcut);
                return;
            }
            if (TabNavigation && Keyboard.current is { } keys && (keys.qKey.wasPressedThisFrame || keys.eKey.wasPressedThisFrame))
            {
                ChangeDevice(keys);
                Dispatch(keys.qKey.wasPressedThisFrame ? MenuCommand.PreviousTab : MenuCommand.NextTab);
                return;
            }
            if ((ShoulderNavigation || TabNavigation) && Gamepad.current is { } pad &&
                (pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame))
            {
                ChangeDevice(pad);
                bool previous = pad.leftShoulder.wasPressedThisFrame;
                if (TabNavigation)
                    Dispatch(previous ? MenuCommand.PreviousTab : MenuCommand.NextTab);
                else
                    Dispatch(previous ? MenuCommand.Left : MenuCommand.Right);
                return;
            }
            // A fresh direction and submit can arrive together. Show the new focus first.
            if (_actions.Submit.WasPressedThisFrame() && (move.Step == 0 || !AcceptsNavigation))
            {
                ChangeDevice(_actions.Submit.activeControl?.device ?? _input.GetLastActiveInputDevice());
                Dispatch(MenuCommand.Confirm);
                return;
            }

            if (!AcceptsNavigation)
            {
                if (move.Step != 0 && _pressed == null)
                    ChangeDevice(move.Source);
                return;
            }
            if (move.Step == 0)
            {
                if (_direction == 0 || Time.unscaledTime < _repeat)
                    return;
                move = (_direction, _actions.Navigate.activeControl?.device);
                _repeat = Time.unscaledTime + (_direction is 2 or -2 ? HorizontalRepeatInterval : .13f);
            }
            ChangeDevice(move.Source ?? _input.GetLastActiveInputDevice());
            Dispatch(move.Step switch
            {
                -2 => MenuCommand.Left,
                2 => MenuCommand.Right,
                -1 => MenuCommand.Previous,
                _ => MenuCommand.Next
            });
        }

        private Device ShortcutDevice()
        {
            if (Keyboard.current is { enabled: true } keyboard && (UseWestShortcut ? keyboard.spaceKey : keyboard.f2Key).wasPressedThisFrame)
                return keyboard;
            foreach (var pad in Gamepad.all)
            {
                if (pad.enabled && (UseWestShortcut ? pad.buttonWest : pad.buttonNorth).wasPressedThisFrame)
                    return pad;
            }
            return null;
        }

        protected void ResetInput()
        {
            _inputFrame = Time.frameCount;
            CancelPointer(_pointer);
            _direction = 0;
            _pendingMove = default;
            var axis = _actions.enabled ? _actions.Navigate.ReadValue<Vector2>() : Vector2.zero;
            _waitForNeutral = Mathf.Abs(axis.y) >= .55f || HorizontalNavigation && Mathf.Abs(axis.x) >= .55f;
            OnInputReset();
        }
    }
}
