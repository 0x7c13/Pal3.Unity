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
        private bool _suppressDefaultSound;
        private int _direction;
        private (int Step, Device Source) _pendingMove;
        private bool _waitForNeutral;
        private float _repeat;
        private int _pointer = -1;
        private (int Device, int Touch) _touch;
        private int _touchSerial;
        private bool _touchMoved;
        private int _pinchSlot = -1;
        private float _wheelAt;
        private bool _rightClickPending;
        private Vector2 _origin;
        private VisualElement _pressed;
        private (VisualElement Owner, int Pointer) _sliderCapture;

        protected Vector2 PreviousDragPosition
        {
            get; private set;
        }

        internal (Mouse Device, Vector2 Position, double Time)? CurrentMouseClick
        {
            get; private set;
        }

        protected bool DoubleClick
        {
            get; private set;
        }

        protected float DragThreshold { get; set; } = 10f;

        protected virtual bool HasShortcut => false;

        protected virtual bool AcceptsNavigation => true;

        protected virtual bool UsesRightStick => false;

        protected virtual bool HorizontalNavigation => false;

        protected virtual float HorizontalRepeatInterval => .13f;

        protected virtual bool ShoulderNavigation => false;

        protected virtual bool TabNavigation => false;

        protected enum ShortcutBinding
        {
            F2North, SpaceWest, TabNorth
        }

        protected virtual ShortcutBinding Shortcut => ShortcutBinding.F2North;

        private bool BackPressed => _actions.Cancel.WasPressedThisFrame() || _actions.RightClick.WasPressedThisFrame();

        internal void UpdatePreference(InputPromptStyle preference)
        {
            if (_preference == preference)
                return;
            _preference = preference;
            OnPrompts(new MenuPrompts(_device, preference));
        }

        protected bool PointerPressed => _pressed != null || _sliderCapture.Owner != null;

        protected bool Pressed(VisualElement target) => target != null && _pressed == target;

        protected virtual void OnPress(VisualElement target)
        {
        }

        protected Device ActiveDevice => _device;

        protected bool UsingPointer => MenuPrompts.ResolveMode(_device, InputPromptStyle.Automatic) is MenuDevice.Pointer or MenuDevice.Touch;

        protected Vector2 JoystickAxis => UsingJoystick ? ((Joystick)_device).stick.ReadValue() : Vector2.zero;

        protected bool UsingMouse => _device is Mouse;

        protected bool UsingJoystick => _device is Joystick && !InputManager.IsTouchDevice(_device);

        protected bool JoystickHasBack => UsingJoystick && InputManager.JoystickBackButton((Joystick)_device) != null;

        protected bool Ready => Interactive && _inputFrame != Time.frameCount;

        protected bool PointerReady => Ready && !BackPressed && !_rightClickPending;

        protected bool TakeWheelStep(WheelEvent e, float interval)
        {
            if (!PointerReady || PointerPressed || e.delta.y == 0 || Time.unscaledTime < _wheelAt)
                return false;
            _wheelAt = Time.unscaledTime + interval;
            ResetInput();
            ChangeDevice(Mouse.current);
            return true;
        }

        // ScrollView owns native clicks. Keep the same cancellation priority as captured presses.
        protected bool TryAcceptClick(ClickEvent e)
        {
            if (e.button != 0 || !PointerReady)
                return false;
            if (e.pointerType == PointerType.touch)
            {
                if (!e.isPrimary)
                    return false;
                var contact = FieldTouchInteractionArea.Contact(e.pointerId);
                if (contact.Canceled || contact.MaxDistanceSquared > DragThreshold * DragThreshold)
                    return false;
            }
            _inputFrame = Time.frameCount;
            ResetNavigation();
            return true;
        }

        private void BindInput()
        {
            _inputFrame = Time.frameCount;
            // Native sliders handle the press before it bubbles. Pinch gestures read both contacts directly.
            Root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == PointerType.touch && !e.isPrimary)
                    e.StopPropagation();
                else if (Ready && e.button == 0 && e.isPrimary && _pressed == null)
                    ChangeDevice(e.pointerType == PointerType.touch ? Touchscreen.current :
                        e.pointerType == PointerType.pen ? Pen.current : Mouse.current);
            }, TrickleDown.TrickleDown);
            Root.RegisterCallback<PointerDownEvent>(PointerDown);
            Root.RegisterCallback<PointerMoveEvent>(PointerMove);
            Root.RegisterCallback<PointerUpEvent>(PointerUp);
            Root.RegisterCallback<PointerLeaveEvent>(e => CancelPointer(e.pointerId));
            Root.RegisterCallback<PointerCancelEvent>(e => CancelPointer(e.pointerId));
            // Native sliders capture on a child. Leave ScrollView scrollbars to the list.
            Root.RegisterCallback<PointerCaptureEvent>(e =>
            {
                if (e.target is VisualElement owner && (owner.GetFirstOfType<SliderInt>() != null ||
                    owner.GetFirstOfType<Slider>()?.ClassListContains("slider") == true))
                    _sliderCapture = (owner, e.pointerId);
            }, TrickleDown.TrickleDown);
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

        // Navigate combines both sticks. Preview rotation must not change the list axis.
        private Vector2 NavigationAxis(InputControl control, Vector2 value)
        {
            if (UsesRightStick && control?.device is Gamepad pad &&
                (control.parent == pad.leftStick || control.parent == pad.rightStick))
                return pad.leftStick.ReadValue();
            return value;
        }

        private int NavigationStep(Vector2 axis)
        {
            bool horizontal = HorizontalNavigation && Mathf.Abs(axis.x) > Mathf.Abs(axis.y);
            if (Mathf.Abs(horizontal ? axis.x : axis.y) < .55f)
                return 0;
            return horizontal ? (axis.x > 0 ? 2 : -2) : (axis.y > 0 ? -1 : 1);
        }

        // Keep a tap even when both edges arrive before LateUpdate. The held direction
        // controls repeats independently, so releasing and pressing again starts a new step.
        private void Navigate(InputAction.CallbackContext context)
        {
            var axis = NavigationAxis(context.control, context.ReadValue<Vector2>());
            int step = NavigationStep(axis);
            if (step == 0)
            {
                _direction = 0;
                _waitForNeutral = false;
                return;
            }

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
            if (change is InputDeviceChange.Disconnected or InputDeviceChange.Removed)
                ChangeDevice(null);
        }

        protected void ChangeDevice(Device device)
        {
            // A held key must not start changing the row under a newly moved pointer.
            if (_direction != 0 && _pendingMove.Step == 0 && device is Mouse or Touchscreen or Pen)
                ResetNavigation();
            // Polling a tab or page shortcut bypasses the UI action map. Carry its device to the next page.
            if (InputManager.IsNavigationDevice(device))
                _input.RecordActiveDevice(device);
            if (_device == device && device != null)
                return;
            _device = device;
            OnPrompts(new MenuPrompts(device, _preference));
        }

        private bool _dragging;

        protected virtual bool InterruptsTouch(VisualElement target, Vector2 position) => false;

        protected virtual bool CanDrag(VisualElement target) => false;

        protected static Vector2 PanelPoint(Vector2 point) => new(point.x, Screen.height - point.y);

        protected bool TryPinch(Rect area, out Vector2 first, out Vector2 second)
        {
            first = second = default;
            if (_touch == default || _device is not Touchscreen screen)
                return false;

            int slot = _pointer - PointerId.touchPointerIdBase;
            var touches = screen.touches;
            // Leave the second contact available to PointerUp until the panel processes the release.
            if (!touches[slot].press.isPressed)
                return false;
            first = PanelPoint(touches[slot].position.ReadValue());
            for (int i = 0; i < touches.Count; i++)
            {
                if (i == slot || !touches[i].press.isPressed)
                    continue;
                second = PanelPoint(touches[i].position.ReadValue());
                if (_pinchSlot < 0 && (!area.Contains(first) || !area.Contains(second)))
                    continue;
                _pinchSlot = i;
                _dragging = true;
                return true;
            }
            _pinchSlot = -1;
            return false;
        }

        protected virtual void OnDrag(VisualElement target, Vector2 origin, Vector2 position)
        {
        }

        protected virtual void EndDrag(Vector2? drop)
        {
        }

        private void CancelPointer(int id, Vector2? drop = null)
        {
            if (id < 0 || id != _pointer)
                return;
            _pointer = -1;
            _touch = default;
            _pinchSlot = -1;
            _touchSerial = 0;
            _touchMoved = false;
            _pressed?.RemoveFromClassList("pressed");
            _pressed = null;
            if (Root.HasPointerCapture(id))
                Root.ReleasePointer(id);
            if (_dragging)
            {
                _dragging = false;
                EndDrag(drop);
            }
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
            var changes = frame.Changes;
            for (int i = frame.Down + 1; i < (frame.Up >= 0 ? frame.Up : changes.Count); i++)
            {
                var change = changes[i];
                if (change.Key != _touch && change.Key.Touch > 0 && change.Phase == PointerPhase.Began &&
                    InterruptsTouch(_pressed, PanelPoint(change.Position)))
                    return true;
            }
            // Coalesced moves can leave a draggable row and return before the panel sees a drag.
            _touchMoved |= frame.MaxDistanceSquared > DragThreshold * DragThreshold;
            return frame.Canceled || frame.Serial != _touchSerial ||
                _touchMoved && !_dragging && (releasing || !CanDrag(_pressed)) ||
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
            if (!AcceptsPointer(element))
                return;
            _pointer = e.pointerId;
            _pressed = element;
            if (e.pointerType == PointerType.touch && Touchscreen.current is { } screen)
            {
                TrackTouch(screen, _pointer);
                if (TouchInterrupted())
                {
                    CancelPointer(_pointer);
                    return;
                }
            }
            PreviousDragPosition = _origin = e.position;
            Root.CapturePointer(_pointer);
            element.AddToClassList("pressed");
            OnCommand(MenuCommand.Point, element);
            if (element.panel != null && (element.ClassListContains("action") || element.ClassListContains("row") ||
                element.ClassListContains("value-target") || element.ClassListContains("card")))
                Feedback.Play(element, element.WorldToLocal(e.position));
            OnPress(element);
        }

        private bool Dragged(Vector2 position) => (_origin - position).sqrMagnitude > DragThreshold * DragThreshold;

        // UI Toolkit can report zero delta on the first move into a panel. Check this
        // frame's mouse input too, so a stationary pointer never takes over from a pad.
        internal static bool MouseMoved(PointerMoveEvent e) =>
            e.pointerType == PointerType.mouse && e.pressedButtons == 0 &&
            (e.deltaPosition.sqrMagnitude > 0 || Mouse.current?.delta.ReadValue().sqrMagnitude > 0);

        private void PointerMove(PointerMoveEvent e)
        {
            if (TouchInterrupted())
                CancelPointer(_pointer);
            if (_pressed != null)
            {
                if (_pointer != e.pointerId)
                    return;
                if (_dragging || CanDrag(_pressed))
                {
                    // A press near the rim can leave the slot before it travels far enough to drag.
                    if (!_dragging && !Dragged(e.position))
                        return;
                    _dragging = true;
                    OnDrag(_pressed, _origin, e.position);
                    PreviousDragPosition = e.position;
                }
                else if (Dragged(e.position) || !_pressed.worldBound.Contains(e.position))
                    CancelPointer(e.pointerId);
                return;
            }
            if (!Ready || !MouseMoved(e))
                return;
            ChangeDevice(Mouse.current);
            if (e.target is VisualElement target && AcceptsPointer(target))
            {
                if (target.ClassListContains("action"))
                    Feedback.Hover(target);
                OnCommand(MenuCommand.Point, target);
            }
        }

        private void PointerUp(PointerUpEvent e)
        {
            if (e.pointerId != _pointer || e.button != 0 || _pressed == null)
                return;
            var target = _pressed;
            bool interrupted = TouchInterrupted(releasing: true);
            if (_dragging)
            {
                // After a pinch either finger can continue the drag, without committing a click.
                if (!interrupted && PointerReady && _pinchSlot >= 0 && _device is Touchscreen screen &&
                    screen.touches[_pinchSlot].press.isPressed)
                {
                    EndDrag(null);
                    PreviousDragPosition = _origin = PanelPoint(screen.touches[_pinchSlot].position.ReadValue());
                    _pointer = PointerId.touchPointerIdBase + _pinchSlot;
                    _pinchSlot = -1;
                    _touchMoved = false;
                    TrackTouch(screen, _pointer);
                    Root.ReleasePointer(e.pointerId);
                    Root.CapturePointer(_pointer);
                    return;
                }
                CancelPointer(e.pointerId, !interrupted && PointerReady ? (Vector2)e.position : null);
                _inputFrame = Time.frameCount;
                return;
            }
            CancelPointer(e.pointerId);
            if (interrupted || !PointerReady || Dragged(e.position) ||
                target.panel != Root.panel || !target.enabledInHierarchy || !target.worldBound.Contains(e.position))
                return;

            // Carry the originating click across synchronous page teardown for gameplay's click guard.
            if (e.pointerType == PointerType.mouse && _device is Mouse mouse)
                CurrentMouseClick = (mouse, mouse.position.ReadValue(), mouse.lastUpdateTime);
            try
            {
                DoubleClick = e.clickCount == 2;
                Dispatch(MenuCommand.Confirm, target);
            }
            finally
            {
                DoubleClick = false;
                CurrentMouseClick = null;
            }
        }

        protected void SuppressDefaultSound() => _suppressDefaultSound = true;

        private void Dispatch(MenuCommand command, VisualElement target = null)
        {
            _inputFrame = Time.frameCount;
            CancelPointer(_pointer);
            _suppressDefaultSound = false;
            OnCommand(command, target);
            if (_suppressDefaultSound)
                return;

            switch (command)
            {
                case MenuCommand.Back:
                    UiSound.Play(UiCue.Back);
                    break;
                case MenuCommand.PreviousTab:
                case MenuCommand.NextTab:
                    UiSound.Play(UiCue.Tab);
                    break;
                case MenuCommand.Confirm:
                case MenuCommand.Shortcut:
                    UiSound.Play(target?.userData is MenuCommand.Back || target?.ClassListContains("menu-back") == true ? UiCue.Back :
                        target?.ClassListContains("menu-tab") == true ? UiCue.Tab : UiCue.Tap);
                    break;
            }
        }

        protected virtual bool ReadPageShortcut() => false;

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

            // Focus loss can temporarily disable a device until the player returns.
            if (_device is { enabled: false })
                ChangeDevice(null);

            if (TouchInterrupted() || _pressed != null && _pressed.panel != Root.panel)
                CancelPointer(_pointer);

            // Back cancels the captured drag. It must not also leave the page.
            if (_dragging || _sliderCapture.Owner != null)
            {
                if (BackPressed ||
                    _sliderCapture.Owner is { } slider && !slider.HasPointerCapture(_sliderCapture.Pointer))
                    ResetInput();
                return;
            }
            // Closing the panel on right-down can leave the next panel without mouse events.
            // Only finish a click started on this page and not consumed by drag cancellation.
            if (_actions.RightClick.WasPressedThisFrame())
                _rightClickPending = true;
            bool cancel = _actions.Cancel.WasPressedThisFrame();
            if (cancel || _rightClickPending && _actions.RightClick.WasReleasedThisFrame())
            {
                _rightClickPending = false;
                ChangeDevice(cancel ? _actions.Cancel.activeControl?.device ?? _input.GetLastActiveInputDevice() : Mouse.current);
                Dispatch(MenuCommand.Back);
                return;
            }
            if (ReadPageShortcut())
                return;
            if (HasShortcut && ShortcutDevice() is { } source)
            {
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
                // Moving onto a scrollable description can give the held stick a new role.
                var control = _actions.Navigate.activeControl;
                // The composite's last active control can change while the left stick remains held.
                if (UsesRightStick && control?.device is Gamepad gamepad && control.parent == gamepad.rightStick &&
                    NavigationStep(gamepad.leftStick.ReadValue()) != _direction)
                {
                    _direction = 0;
                    return;
                }
                move = (_direction, control?.device);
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
            if (Keyboard.current is { enabled: true } keyboard)
            {
                var key = Shortcut switch
                {
                    ShortcutBinding.TabNorth => keyboard.tabKey,
                    ShortcutBinding.SpaceWest => keyboard.spaceKey,
                    _ => keyboard.f2Key
                };
                if (key.wasPressedThisFrame)
                    return keyboard;
            }
            foreach (var pad in Gamepad.all)
            {
                if (pad.enabled && (Shortcut == ShortcutBinding.SpaceWest ? pad.buttonWest : pad.buttonNorth).wasPressedThisFrame)
                    return pad;
            }
            return null;
        }

        protected void ResetInput()
        {
            _rightClickPending = false;
            _inputFrame = Time.frameCount;
            CancelPointer(_pointer);
            _sliderCapture.Owner?.ReleasePointer(_sliderCapture.Pointer);
            _sliderCapture = default;
            ResetNavigation();
            OnInputReset();
        }

        // A newly enabled action map reports held controls on its next
        // input update. Sample the bindings before that first Navigate event.
        protected void IgnoreHeldNavigation()
        {
            foreach (var control in _actions.Navigate.controls)
            {
                // The Navigate composite reads its stick directions as buttons.
                if (control.device.enabled && control.IsPressed())
                {
                    _waitForNeutral = true;
                    return;
                }
            }
        }

        // A held direction belongs to the list that received the initial press.
        protected void ResetNavigation()
        {
            _direction = 0;
            _pendingMove = default;
            var action = _actions.Navigate;
            var axis = _actions.enabled ? NavigationAxis(action.activeControl, action.ReadValue<Vector2>()) : Vector2.zero;
            _waitForNeutral = Mathf.Abs(axis.y) >= .55f || HorizontalNavigation && Mathf.Abs(axis.x) >= .55f;
        }
    }
}
