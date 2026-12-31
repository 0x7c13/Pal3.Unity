// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Input;
    using UnityEngine;
    using UnityEngine.UIElements;

    // Hit testing and visual feedback share the bounds of the actual HUD artwork.
    internal sealed class FieldHudButton
    {
        private readonly VisualElement _element;
        private readonly VisualElement _pressVisual;
        private readonly Field.FieldHud _hud;
        private readonly IVisualElementScheduledItem _hold;
        private int _pointer = -1;
        private Vector2 _origin;
        private (int Device, int Touch) _pressKey;
        private int _pressSerial;
        private int _settledSerial;

        internal Action Clicked;
        internal Action<PointerFrame> Held;

        internal bool Enabled
        {
            get; private set;
        }

        internal bool Pressed => _pointer >= 0;

        internal bool Hovered
        {
            get; private set;
        }

        internal Rect Bounds
        {
            get
            {
                var r = _element.worldBound;
                float unit = _hud.Unit;
                return new Rect(r.x * unit, Screen.height - r.yMax * unit, r.width * unit, r.height * unit);
            }
        }

        internal bool Contains(Vector2 point) => Enabled && Bounds.Contains(point);

        internal FieldHudButton(Field.FieldHud hud, VisualElement element, VisualElement pressVisual = null)
        {
            _hud = hud;
            _element = element;
            _pressVisual = pressVisual ?? element;
            _element.pickingMode = PickingMode.Ignore;
            _hold = element.schedule.Execute(Hold);
            _hold.Pause();
            element.RegisterCallback<PointerEnterEvent>(e => Hovered = e.pointerType == UnityEngine.UIElements.PointerType.mouse);
            element.RegisterCallback<PointerLeaveEvent>(e => Hovered = false);
            element.RegisterCallback<PointerDownEvent>(Down);
            element.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (_pointer == e.pointerId && !Inside(_hud.ScreenPoint(e.position)))
                    CancelHold();
            });
            element.RegisterCallback<PointerUpEvent>(Up);
            element.RegisterCallback<PointerCancelEvent>(e => Cancel(e.pointerId));
            element.RegisterCallback<PointerCaptureOutEvent>(CaptureOut);
            element.RegisterCallback<DetachFromPanelEvent>(_ => CancelHold());
        }

        internal void Enable(bool enabled)
        {
            if (Enabled == enabled)
                return;
            Enabled = enabled;
            _element.pickingMode = enabled ? PickingMode.Position : PickingMode.Ignore;
            if (!enabled)
            {
                Hovered = false;
                CancelHold();
            }
        }

        private void Down(PointerDownEvent e)
        {
            if (!Enabled || e.button != 0)
                return;
            var frame = FieldTouchInteractionArea.Contact(e.pointerId);
            if (!FieldTouchInteractionArea.IsTap(frame) ||
                frame.Down >= 0 && !Contains(frame.Changes[frame.Down].Position))
                return;
            int settledSerial = 0;
            if (Pressed && TryReadPress(out var previous))
            {
                // Toolkit dispatches by pointer slot. A later finger can arrive before the old Up.
                if (previous.Up < 0 || previous.Up >= frame.Down)
                {
                    if (frame.Released && frame.Up < previous.Down)
                        CompleteTap(frame);
                    return;
                }
                if (_pointer == e.pointerId)
                    settledSerial = previous.Serial;
                Finish(previous, previous.Changes[previous.Up].Position);
                if (!Enabled)
                    return;
            }
            else if (Pressed)
                CancelHold();
            _pointer = e.pointerId;
            _pressKey = frame.Key;
            _pressSerial = frame.Serial;
            _settledSerial = settledSerial;
            _origin = frame.Down >= 0 ? frame.Changes[frame.Down].Position : _hud.ScreenPoint(e.position);
            _element.CapturePointer(_pointer);
            _pressVisual.style.opacity = .78f;
            if (Held != null)
                _hold.ExecuteLater(500);
        }

        private bool Inside(Vector2 point) => Contains(point) && (point - _origin).sqrMagnitude <= 100;

        // The current device or the occupant of a touch slot may have
        // changed since Down. Only hand off the original contact.
        private bool TryReadPress(out PointerFrame frame)
        {
            frame = FieldTouchInteractionArea.Gesture(_pressKey);
            return frame.Serial == _pressSerial;
        }

        private void Hold()
        {
            if (!Pressed)
                return;
            bool sameContact = TryReadPress(out var frame);
            CancelHold();
            if (sameContact && FieldTouchInteractionArea.IsTap(frame))
                Held?.Invoke(frame);
        }

        private void Up(PointerUpEvent e)
        {
            if (_pointer != e.pointerId || e.button != 0)
                return;
            var frame = _hud.ReleaseContact(_pointer, out bool keepPress);
            // The replacement Down already finished this release. Still let
            // ReleaseContact advance its cursor and restore capture for the new press.
            if (_settledSerial != 0 && frame.Serial == _settledSerial)
                return;
            if (keepPress)
            {
                CompleteTap(frame);
                return;
            }
            Finish(frame, frame.Released ? frame.Changes[frame.Up].Position : _hud.ScreenPoint(e.position));
        }

        private void CaptureOut(PointerCaptureOutEvent e)
        {
            if (_pointer != e.pointerId)
                return;
            // Toolkit releases capture automatically after the earlier Up.
            if (e.relatedTarget == null && _hud.HasHandoff(_pointer))
                _element.CapturePointer(_pointer);
            else
                CancelHold();
        }

        private void Click()
        {
            Clicked?.Invoke();
            UiSound.Play();
        }

        private void CompleteTap(PointerFrame frame)
        {
            if (frame.Down >= 0 && frame.Released && FieldTouchInteractionArea.IsTap(frame) &&
                Contains(frame.Changes[frame.Down].Position) && Contains(frame.Changes[frame.Up].Position))
                Click();
        }

        private void Finish(PointerFrame frame, Vector2 point)
        {
            bool tap = Inside(point) && (frame.Serial == 0 || frame.Released) && FieldTouchInteractionArea.IsTap(frame);
            CancelHold();
            if (tap)
                Click();
        }

        private void Cancel(int id)
        {
            if (_pointer == id)
                CancelHold();
        }

        internal void CancelHold()
        {
            if (!Pressed)
                return;
            int id = _pointer;
            _pointer = -1;
            _pressKey = default;
            _pressSerial = 0;
            _settledSerial = 0;
            _hold.Pause();
            _pressVisual.style.opacity = 1;
            if (_element.HasPointerCapture(id))
                _element.ReleasePointer(id);
        }
    }
}
