// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Engine.Services;
    using Input;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.UI;
    using TouchPhase = UnityEngine.InputSystem.TouchPhase;

    // Controls that deliberately act on Down keep their original timing.
    internal class MenuTapButton : Button, IPointerMoveHandler
    {
        internal MenuHighlightGroup Highlights;
        private GameStateManager _state;

        protected override void OnEnable()
        {
            base.OnEnable();
            _state = ServiceLocator.GetExisting<GameStateManager>();
            if (_state != null)
                _state.DebugStateLeft += RetirePendingPresses;
        }

        // The first Down may still be waiting for uGUI when debug closes.
        internal void RetirePendingPresses() =>
            (Highlights ??= new MenuHighlightGroup()).Presses.RetirePendingPresses();

        public override void OnPointerDown(PointerEventData eventData) => TryPointerDown(eventData);

        protected bool TryPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                // The parent scroll rect handles its own drag candidate.
                // An inactive arrow must not cancel pending row clicks.
                if (!IsActive() || !IsInteractable())
                    return false;
                // Arrows share the page's group. Standalone buttons own their press.
                Highlights ??= new MenuHighlightGroup();
                if (!eventData.StartedOn(gameObject) || !Highlights.Presses.BeginPress(this, eventData, CancelPress))
                    return false;
            }
            base.OnPointerDown(eventData);
            return true;
        }

        public override void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && Highlights?.Presses.EndPress(this, eventData) != true)
            {
                eventData.pointerClick = null;
                return;
            }
            base.OnPointerUp(eventData);
        }

        protected override void OnCanvasGroupChanged()
        {
            base.OnCanvasGroupChanged();
            if (!IsInteractable())
                Highlights?.Presses.CancelPress(this);
        }

        protected override void OnDisable()
        {
            if (_state != null)
                _state.DebugStateLeft -= RetirePendingPresses;
            _state = null;
            Highlights?.Presses.CancelPress(this);
            base.OnDisable();
        }

        private void CancelPress() => base.OnPointerUp(new PointerEventData(EventSystem.current));

        public void OnPointerMove(PointerEventData eventData) => eventData.CancelDraggedTap(gameObject);

        public override void OnPointerClick(PointerEventData eventData)
        {
            if (!eventData.IsCanceledPress(Highlights) && Highlights?.Presses.DeferClick(this, eventData) != true)
                base.OnPointerClick(eventData);
        }
    }

    // Removing a pointer device can discard its UI state without sending Up.
    // Watch only the device that owns the current gesture.
    internal sealed class PointerCapture
    {
        private InputDevice _device;
        private Action _cancel;

        internal (int Id, int Serial)? Owner
        {
            get; private set;
        }

        internal (int Device, int Touch) Contact
        {
            get; private set;
        }

        internal bool IsTouch
        {
            get; private set;
        }

        internal bool Owns(PointerEventData data) => Owner.HasValue && Owner.Value == data.PressId();

        internal void Begin(PointerEventData data, PointerFrame frame, Action cancel)
        {
            End();
            Owner = (data.pointerId, frame.Serial);
            Contact = frame.Key;
            IsTouch = data.IsTouch();
            if (data is not ExtendedPointerEventData { device: { } device })
                return;
            WatchDevice(device, cancel);
        }

        // A press missed by uGUI has no matching pointer ID. Only the
        // physical timeline may release this capture.
        internal void BeginTimelinePress(PointerFrame frame, Pointer device, Action cancel)
        {
            End();
            Contact = frame.Key;
            IsTouch = device is Touchscreen;
            WatchDevice(device, cancel);
        }

        private void WatchDevice(InputDevice device, Action cancel)
        {
            _device = device;
            _cancel = cancel;
            InputSystem.onDeviceChange += OnDeviceChange;
        }

        internal void End()
        {
            Owner = null;
            Contact = default;
            IsTouch = false;
            if (_device != null)
                InputSystem.onDeviceChange -= OnDeviceChange;
            _device = null;
            _cancel = null;
        }

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (_device != device || !InputManager.InterruptsPress(change))
                return;
            // The owner releases the capture as part of its normal cancellation.
            _cancel();
        }
    }

    internal readonly struct PointerTarget : IPointerTarget
    {
        private readonly GameObject _owner;
        private readonly MenuPressArbiter _menu;

        internal PointerTarget(GameObject owner, MenuPressArbiter menu = null)
        {
            _owner = owner;
            _menu = menu;
        }

        public bool StartsHere(Vector2 position)
        {
            var hit = PointerEventExtensions.HitAt(position);
            return hit != null && ExecuteEvents.GetEventHandler<IPointerDownHandler>(hit) == _owner;
        }

        public bool TakesOver(Vector2 position, bool hover) => _menu != null &&
            (hover ? _menu.WouldTakeHover(position, _owner) : _menu.WouldTakePress(position, _owner));
    }

    internal static class PointerEventExtensions
    {
        // The input module sends Move to the previously hovered objects
        // before sending Exit. Only the new raycast target may claim a hover.
        internal static bool MovedOver(this PointerEventData data, Transform target)
        {
            if (data.delta.sqrMagnitude <= 0f)
                return false;
            GameObject hit = data.pointerCurrentRaycast.gameObject;
            return hit != null ? hit.transform.IsChildOf(target) : data.pointerEnter == null;
        }

        // Buttons without a drag parent stay eligible for clicks even after a
        // swipe. Observe movement without taking over the parent's drag events.
        internal static bool CancelDraggedTap(this PointerEventData data, GameObject button)
        {
            if (data.pointerClick != button || !data.eligibleForClick || !data.IsTouch())
                return false;
            float threshold = EventSystem.current.pixelDragThreshold;
            if (data.MovedOver(button.transform) && (data.position - data.pressPosition).sqrMagnitude < threshold * threshold)
                return false;
            data.eligibleForClick = false;
            return true;
        }

        internal static (int Device, int Touch) Contact(this PointerEventData data) =>
            data is ExtendedPointerEventData { device: { } device } p ? (device.deviceId, p.touchId) : default;

        internal static PointerFrame Gesture(this PointerEventData data, InputManager input = null) =>
            Gesture(data.Contact(), input);

        internal static PointerFrame Gesture((int Device, int Touch) key, InputManager input = null)
        {
            if (key != default)
                input ??= ServiceLocator.GetExisting<InputManager>();
            return input?.Pointers.Read(Time.frameCount, key) ?? new PointerFrame(null, Time.frameCount, key, 0);
        }

        // Synthetic events have no physical contact. Keep their uGUI identity.
        internal static (int Id, int Serial) PressId(this PointerEventData data) =>
            (data.pointerId, data.Gesture().Serial);

        internal static GameObject HitAt(Vector2 position)
        {
            var system = EventSystem.current;
            if (system == null)
                return null;
            using var lease = UnityEngine.Pool.ListPool<RaycastResult>.Get(out var hits);
            system.RaycastAll(new PointerEventData(system) { position = position }, hits);
            return hits.Count > 0 ? hits[0].gameObject : null;
        }

        // A press and several moves can arrive before uGUI dispatches Down.
        // Only the control at the physical origin may start the gesture.
        internal static Vector2 PressOrigin(this PointerEventData data)
        {
            var frame = data.Gesture();
            return frame.Down >= 0 ? frame.Changes[frame.Down].Position : data.position;
        }

        // Menu presses need a fresh Began. The field HUD may register its
        // joystick a frame after the touch that first made it visible.
        internal static bool CanStart(this PointerEventData data, PointerFrame frame, bool requireTouchDown) =>
            !frame.Canceled && (!requireTouchDown || frame.Key.Touch == 0 || frame.Down >= 0) &&
            (data is not ExtendedPointerEventData { device: { } device } ||
                device.added && device.enabled);

        internal static bool StartedOn(this PointerEventData data, GameObject target, bool requireTouchDown = false)
        {
            var frame = data.Gesture();
            if (!data.CanStart(frame, requireTouchDown))
                return false;
            if (frame.Down < 0)
                return true;
            Vector2 origin = frame.Changes[frame.Down].Position;
            return origin == data.position || HitsTarget(origin, target);
        }

        private static bool HitsTarget(Vector2 position, GameObject target)
        {
            GameObject hit = HitAt(position);
            if (hit == null || target == null)
                return false;
            // Panel artwork is a child of the backdrop. Bubbling from
            // the panel must not turn a press inside it into a dismissal.
            if (target.TryGetComponent<NativeMenus.NativeMenuViewDriver>(out _))
                return hit == target;
            return ExecuteEvents.GetEventHandler<IPointerDownHandler>(hit) == target;
        }

        internal static bool IsCanceledPress(this PointerEventData data, MenuHighlightGroup group = null, bool tap = true)
        {
            if (data is not ExtendedPointerEventData { device: { } device } pointer)
                return false;

            if (!device.added || !device.enabled)
                return true;
            if (device is Touchscreen screen && pointer.touchId == 0)
            {
                TouchControl touch = pointer.control?.parent as TouchControl ?? screen.primaryTouch;
                return touch.phase.ReadValue() == TouchPhase.Canceled;
            }

            var frame = data.Gesture();
            if (frame.Canceled)
                return true;
            if (device is Touchscreen)
            {
                // The module can keep a control from an old slot when an ID
                // is reused. Only a recorded release can finish this contact.
                if (frame.Up < 0)
                    return true;
                var end = frame.Changes[frame.Up];
                // A reused touch overwrites uGUI's position before it dispatches
                // the old Up. Drags have a captured owner, taps still need a hit.
                if (tap && end.Dragged || end.Position != data.position && (tap || !frame.HasLaterTouch))
                    return true;
            }
            else if (device is Pointer penOrMouse && data.button == PointerEventData.InputButton.Left)
            {
                // A newer Down may already hold the button again. Only the
                // first physical release belongs to this uGUI click.
                if (penOrMouse.press.isPressed && !(frame.Released && frame.Serial != 0))
                    return true;
                // The cursor can move back onto a button after releasing outside it.
                if (tap && frame.Up >= 0 && frame.Changes[frame.Up].Position != data.position)
                {
                    if (!HitsTarget(frame.Changes[frame.Up].Position, data.pointerPress))
                        return true;
                }
            }

            return group != null && frame.TakenOverBefore(new PointerTarget(data.pointerPress, group.Presses), frame.Up);
        }

        // Input System mouse IDs can be positive. Only legacy events use the sign convention.
        internal static bool IsTouch(this PointerEventData data) => data is ExtendedPointerEventData pointer
            ? pointer.pointerType == UIPointerType.Touch || pointer.device is Touchscreen
            : data.pointerId >= 0;
    }
}
