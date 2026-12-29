// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Engine.Services;
    using Input;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    // A single capture surface keeps a drag on its original side of the field.
    internal sealed class FieldTouchInteractionArea : MonoBehaviour
    {
        private VisualElement _surface;
        private FloatingJoystick _stick;
        private Field.FieldHud _hud;
        private int _pointer = -1;
        private Vector2 _origin;
        private bool _dragged;
        private (int Frame, int Down, int Up) _lastInteraction;

        internal event Action Clicked;

        internal bool HasCapture => _pointer >= 0;

        internal void Initialize(Field.FieldHud hud, FloatingJoystick stick)
        {
            _hud = hud;
            _stick = stick;
            _surface = new VisualElement { name = "field-gestures" };
            _surface.style.position = Position.Absolute;
            _surface.style.left = _surface.style.right = _surface.style.top = _surface.style.bottom = 0;
            hud.Root.Insert(0, _surface);
            // UI Toolkit can merge a press and its first move. Route by the physical
            // start position, even when the final position hits a HUD button.
            hud.Root.RegisterCallback<PointerDownEvent>(Down);
            _surface.RegisterCallback<PointerMoveEvent>(Move);
            _surface.RegisterCallback<PointerUpEvent>(Up);
            _surface.RegisterCallback<PointerCancelEvent>(e => Release(e.pointerId, false));
            _surface.RegisterCallback<PointerCaptureOutEvent>(CaptureOut);
        }

        internal static PointerFrame Gesture((int Device, int Touch) key)
        {
            var input = key == default ? null : ServiceLocator.GetExisting<InputManager>();
            return input?.Pointers.Read(Time.frameCount, key) ?? new PointerFrame(null, Time.frameCount, key, 0);
        }

        internal static PointerFrame Contact(int id)
        {
            if (id == PointerId.mousePointerId && Mouse.current is { } mouse)
                return Gesture((mouse.deviceId, 0));
            int slot = id - PointerId.touchPointerIdBase;
            var screen = Touchscreen.current;
            if (screen == null || (uint)slot >= screen.touches.Count)
                return Gesture((0, 0));
            return Gesture((screen.deviceId, screen.touches[slot].touchId.ReadValue()));
        }

        internal static bool IsTap(PointerFrame frame)
        {
            if (frame.Canceled || frame.MaxDistanceSquared > 100)
                return false;
            return frame.Released ? !frame.Changes[frame.Up].Dragged :
                ServiceLocator.GetExisting<InputManager>()?.HasDraggedTouch(frame.Key) != true;
        }

        private void Down(PointerDownEvent e)
        {
            if (!isActiveAndEnabled || e.button != 0)
                return;
            Vector2 point = _hud.ScreenPoint(e.position);
            var frame = Contact(e.pointerId);
            Vector2 origin = frame.Serial != 0 && frame.Down >= 0 ? frame.Changes[frame.Down].Position : point;
            if (frame.Canceled || _hud.ContainsControl(origin))
                return;
            bool left = origin.x < Screen.width * .5f;
            // A second finger that started before the previous one lifted is not a new tap.
            if (!left && _lastInteraction.Frame == frame.Frame &&
                _lastInteraction.Down < frame.Down && frame.Down < _lastInteraction.Up)
                return;
            int owner = left ? _stick.Pointer : _pointer;
            if (owner >= 0)
            {
                // Toolkit can dispatch a reused lower slot before the old finger's release.
                // Only hand over when the physical contacts did not overlap.
                var prior = Contact(owner);
                if (prior.Up < 0 || prior.Up >= frame.Down)
                    return;
                Finish(owner, prior, prior.Changes[prior.Up].Position);
                if (!isActiveAndEnabled)
                    return;
            }
            if (left)
            {
                _stick.Begin(e.pointerId, origin, e.pointerType == UnityEngine.UIElements.PointerType.touch);
                _stick.Move(point);
            }
            else
            {
                _pointer = e.pointerId;
                _origin = origin;
                _dragged = false;
            }
            _surface.CapturePointer(e.pointerId);
        }

        private void Move(PointerMoveEvent e)
        {
            Vector2 point = _hud.ScreenPoint(e.position);
            if (_stick.Pointer == e.pointerId)
                _stick.Move(point);
            else if (_pointer == e.pointerId && (point - _origin).sqrMagnitude > 100)
                _dragged = true;
        }

        private void Up(PointerUpEvent e)
        {
            if (e.button != 0)
                return;
            var frame = _hud.ReleaseContact(e.pointerId, out bool keepPress);
            if (keepPress)
            {
                if (_pointer != e.pointerId)
                    return;
                // A coalesced Move can still belong to the old swipe. The new contact
                // retains its own physical drag history in the input timeline.
                _dragged = false;
                if (frame.Released && IsTap(frame))
                {
                    Vector2 start = frame.Changes[frame.Down].Position;
                    if (start.x >= Screen.width * .5f && !_hud.ContainsControl(start) &&
                        frame.Changes[frame.Up].Position.x >= Screen.width * .5f)
                        Clicked?.Invoke();
                }
                return;
            }

            Vector2 point = frame.Released ? frame.Changes[frame.Up].Position : _hud.ScreenPoint(e.position);
            Finish(e.pointerId, frame, point);
        }

        private void CaptureOut(PointerCaptureOutEvent e)
        {
            // The old release must not cancel the new finger's capture.
            if ((_pointer == e.pointerId || _stick.Pointer == e.pointerId) &&
                e.relatedTarget == null && _hud.HasHandoff(e.pointerId))
                _surface.CapturePointer(e.pointerId);
            else
                Release(e.pointerId, false);
        }

        private void Finish(int id, PointerFrame frame, Vector2 point)
        {
            bool tap = (frame.Serial == 0 || frame.Released) && IsTap(frame);
            if (_pointer == id)
            {
                _lastInteraction = (frame.Frame, frame.Down, frame.Up);
                tap &= !_dragged && point.x >= Screen.width * .5f && (point - _origin).sqrMagnitude <= 100;
            }
            if (_stick.Pointer == id)
                _stick.Move(point);
            Release(id, tap);
        }

        private void Release(int id, bool tap)
        {
            if (id < 0)
                return;
            if (_surface.HasPointerCapture(id))
                _surface.ReleasePointer(id);
            if (_stick.Pointer == id)
                _stick.End(tap);
            if (_pointer == id)
            {
                _pointer = -1;
                if (tap)
                    Clicked?.Invoke();
            }
        }

        internal void Cancel()
        {
            _hud.Portrait.CancelHold();
            _hud.Compass.CancelHold();
            _hud.MapButton.CancelHold();
            _hud.DirectionButton.CancelHold();
            Release(_pointer, false);
            Release(_stick.Pointer, false);
        }

        private void OnEnable()
        {
            if (_surface != null)
                _surface.pickingMode = PickingMode.Position;
        }

        private void OnDisable()
        {
            if (_surface == null)
                return;
            _surface.pickingMode = PickingMode.Ignore;
            Cancel();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused && _surface != null)
                Cancel();
        }
    }
}
