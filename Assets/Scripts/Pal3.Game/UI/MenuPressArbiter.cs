// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using Input;
    using NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.UI;

    // Non-selectable press targets share the same eligibility check
    // for takeover prediction and actual capture.
    internal interface IMenuPressSurface
    {
        bool CanTakePress(MenuHighlightGroup group);
    }

    // One capture domain per menu, list or direction pad. Physical order
    // decides takeover. uGUI remains responsible for dispatching the clicks.
    internal sealed class MenuPressArbiter
    {
        private readonly MenuHighlightGroup _group;
        private readonly PointerCapture _capture = new();
        private MonoBehaviour _pressed;
        private MonoBehaviour _dragCandidate;
        private Action _cancelPress;
        private (MonoBehaviour Item, int Frame, int End) _lastDragRelease;
        private (int Frame, int Index) _lastDown = (-1, -1);
        private (int Frame, int Count) _retiredInputs;
        private int _clickFrame = -1;
        private HashSet<(MonoBehaviour Item, (int Id, int Serial) Pointer)> _completed;
        private HashSet<(int Id, int Serial)> _waitingClicks;
        private readonly PointerDispatchQueue _queue = new();
        private (PointerEventData Press, bool Released) _pendingSlider;
        private PointerFrame? _timelineSlider;
        private int _ignoreRecoveryFrame = -1;
        private bool _hasSliders;

        internal MenuPressArbiter(MenuHighlightGroup group) => _group = group;

        internal void Hover(MenuHighlight item)
        {
            if (_pressed == null || _pressed == item)
                return;
            if (_capture.IsTouch)
                RetireTouchOnHover();
            else if (_pressed is MenuHighlight button)
                button.ResetPressedVisual();
        }

        // A row already owns its press. Give a bare viewport the same capture
        // until the drag starts, so both observe takeover and device loss.
        internal bool PrepareDrag<T>(T owner, PointerEventData data) where T : MonoBehaviour, IMenuPressSurface
        {
            if (!owner.CanTakePress(_group))
                return false;
            var frame = data.Gesture(_group.Input);
            if (IsEarlierPress(frame) || !data.CanStart(frame, requireTouchDown: true) || !StartsDragOn(owner, data, frame))
            {
                if (CanBeginDrag(owner, data))
                    CancelPress(owner);
                return false;
            }
            bool hasChildPress = _pressed != null && _pressed.gameObject == data.pointerPress && _capture.Owns(data);
            if (!hasChildPress && !BeginPress(owner, data, null))
                return false;
            _dragCandidate = owner;
            return true;
        }

        private static bool StartsDragOn(MonoBehaviour owner, PointerEventData data, PointerFrame frame)
        {
            var hit = data.pointerPressRaycast.gameObject;
            if (frame.Down >= 0 && frame.Changes[frame.Down].Position != data.position)
            {
                // An arrow and the viewport share the same drag handler. Only
                // the original hit can tell us whether this press was disabled.
                hit = PointerEventExtensions.HitAt(frame.Changes[frame.Down].Position);
                if (hit == null || ExecuteEvents.GetEventHandler<IDragHandler>(hit) != owner.gameObject)
                    return false;
            }
            return hit == null || !IsInactiveScrollControl(hit.GetComponentInParent<Selectable>());
        }

        internal bool CanBeginDrag(MonoBehaviour owner, PointerEventData data) =>
            _dragCandidate == owner && _capture.Owns(data);

        private PointerFrame CurrentGesture => _timelineSlider is { } start && start.Frame == Time.frameCount
            ? start : PointerEventExtensions.Gesture(_capture.Contact, _group.Input);

        private int LastDown => _lastDown.Frame == Time.frameCount ? _lastDown.Index : -1;

        private bool Retired(PointerFrame frame) =>
            _retiredInputs.Frame == frame.Frame && frame.Down >= 0 && frame.Down < _retiredInputs.Count;

        internal bool IsEarlierPress(PointerFrame frame) => frame.Down >= 0 && (frame.Down < LastDown || Retired(frame));

        // uGUI clears selection before dispatching Down. Wait until its
        // selection guard has exited, and never displace a newer selection.
        internal void PreserveNavigation(Selectable selected, PointerEventData data)
        {
            var frame = data.Gesture(_group.Input);
            if (!Retired(frame) || _group.Input?.GetLastActiveInputDevice() is not (Keyboard or Gamepad))
                return;
            Defer(frame.Down, () =>
            {
                if (selected != null && selected.isActiveAndEnabled && selected.IsInteractable() &&
                    EventSystem.current != null && EventSystem.current.currentSelectedGameObject == null &&
                    _group.Input.GetLastActiveInputDevice() is Keyboard or Gamepad)
                    selected.Select();
            });
        }

        // The module may skip a Down entirely when a finger leaves its
        // original control before the first raycast. Retire the older owner
        // this frame, while the competing press is still in the input log.
        internal void CheckForMissedPress()
        {
            if (_pressed == null || _capture.Contact == default)
                return;
            var frame = CurrentGesture;
            // uGUI never sends EndDrag for a viewport tap below the drag threshold.
            if (_pressed == _dragCandidate && (frame.Up >= 0 || frame.Canceled))
                ReleaseCurrentPress();
            else if (frame.TakenOverBefore(new PointerTarget(_pressed.gameObject, this), frame.Changes.Count))
                RetireForTakeover(frame);
        }

        private bool RetirePreviousPress(PointerFrame frame, MonoBehaviour next)
        {
            bool completed = false;
            bool wait = _clickFrame == Time.frameCount && _completed is { Count: > 0 };
            if (frame.Down >= 0)
            {
                completed = SettleHeldPress(frame.Down);
                wait = ReplayEarlierPresses(frame, next, completed || wait);
                _lastDown = (Time.frameCount, frame.Down);
            }

            var old = (Item: _pressed, Pointer: _capture.Owner);
            // A replacement drag must stop track repeat or roll back an old preview.
            if (_pressed != next || next is IDragHandler)
                ReleaseCurrentPress();
            if (completed && old.Item is not IDragHandler && old.Pointer is { } pointer)
                RememberClick(old.Item, pointer, completed: true, defer: false);
            return wait || _queue.HasInputs(Time.frameCount);
        }

        // A held button whose Up physically preceded the replacement can click
        // immediately. A slider's final value is settled here instead.
        private bool SettleHeldPress(int limit)
        {
            if (_pressed == null || _pressed == _dragCandidate || _capture.Contact == default)
                return false;
            var previous = CurrentGesture;
            if (_pressed is not NativeMenuSlider slider)
                return previous.CompletedBefore(new PointerTarget(_pressed.gameObject, this), limit);
            SettleSlider(slider, previous, ResolveSlider(slider, previous, limit));
            return false;
        }

        // Pointer compaction can deliver a later Down before a complete tap
        // or drag. Replay accepted sliders once, even on the same control.
        private bool ReplayEarlierPresses(PointerFrame frame, MonoBehaviour next, bool wait)
        {
            for (int i = LastDown + 1; i < frame.Down; i++)
            {
                if (!frame.TryEarlierPress(i, out var earlier, includeReusedPress: true))
                    continue;
                var hit = PointerEventExtensions.HitAt(frame.Changes[i].Position);
                if (hit == null)
                    continue;
                if (hit.GetComponentInParent<NativeMenuSlider>() is { } slider && slider.Highlights == _group)
                {
                    if (DragOverlaps(slider, earlier))
                        continue;
                    ReplaySlider(slider, earlier, ResolveSlider(slider, earlier, frame.Down), wait);
                }
                else if (earlier.Released && earlier.Up > i && earlier.Up < frame.Down && frame.TryEarlierPress(i, out _) &&
                    WouldTakePress(hit, next.gameObject))
                    wait = true;
            }
            return wait;
        }

        // Slider and scrollbar drags belong to the first finger until
        // release or takeover, regardless of the order of uGUI callbacks.
        private bool DragOverlaps(MonoBehaviour item, PointerFrame frame)
        {
            int end = -1;
            if (_pressed == item)
            {
                if (frame.Down < 0)
                    return true;
                end = CurrentGesture.DragEndBefore(new PointerTarget(item.gameObject, this), frame.Down);
            }
            else if (_lastDragRelease.Item == item && _lastDragRelease.Frame == Time.frameCount)
                end = _lastDragRelease.End;
            return frame.Overlaps(new PointerTarget(item.gameObject, this), LastDown, end,
                includeReusedPress: item is NativeMenuSlider);
        }

        internal bool BeginButtonPress(MenuHighlight button, PointerEventData data)
        {
            if (!BeginPress(button, data, button.ResetPressedVisual, out bool waitForClick))
                return false;
            var frame = data.Gesture(_group.Input);
            var pointer = (data.pointerId, frame.Serial);
            // An earlier quantity step can enable the opposite arrow. For a
            // held press, snapshot its state after that step, before a future
            // frame can finish loading a previously disabled row.
            if (waitForClick && frame.Up < 0)
                DeferButtonState(button, pointer, frame.Down);
            else
                button.RecordButtonState(pointer);
            return true;
        }

        private void DeferButtonState(MenuHighlight button, (int Id, int Serial) pointer, int order) =>
            Defer(order, () =>
            {
                if (button != null && _pressed == button && _capture.Owner == pointer)
                    button.RecordButtonState(pointer);
            });

        internal bool BeginPress(MonoBehaviour item, PointerEventData data, Action cancel) =>
            BeginPress(item, data, cancel, out _);

        private bool BeginPress(MonoBehaviour item, PointerEventData data, Action cancel, out bool waitForClick)
        {
            var frame = data.Gesture(_group.Input);
            waitForClick = false;
            bool startingDrag = CanBeginDrag(item, data);
            if (!data.CanStart(frame, requireTouchDown: !startingDrag))
                return false;
            if (IsEarlierPress(frame))
            {
                if (item is NativeMenuSlider or NativeMenuScrollbar)
                    _group.RestoreSelection(item, data);
                if (Retired(frame) || frame.Up < 0 || frame.Up >= LastDown || !IsClickTarget(item))
                    return false;
                RememberClick(item, (data.pointerId, frame.Serial), completed: true);
                return true;
            }

            // Only a drag candidate can promote an already dispatched Down.
            if (!startingDrag && frame.Down >= 0 && frame.Down == LastDown)
                return false;

            // Check the origin after restoring focus for an earlier pointer.
            if (item is NativeMenuSlider or NativeMenuScrollbar &&
                (!data.StartedOn(item.gameObject) || DragOverlaps(item, frame)))
                return false;
            waitForClick = RetirePreviousPress(frame, item);
            if (waitForClick && IsClickTarget(item))
                RememberClick(item, (data.pointerId, frame.Serial), completed: false);
            _dragCandidate = null;
            _capture.Begin(data, frame, ReleaseCurrentPress);
            _pressed = item;
            _cancelPress = cancel;
            return true;
        }

        // Both halves of a reversed dispatch must agree on which controls
        // can complete their click after another pointer has taken over.
        private static bool IsClickTarget(MonoBehaviour item) =>
            item is MenuHighlight or MenuTapButton or NativeMenuViewDriver or NativeTitleSaveEditor;

        // Multiple taps can be queued in reverse order after uGUI removes
        // pointer slots. Keep each pending Up and sort their clicks together.
        private void RememberClick(MonoBehaviour item, (int Id, int Serial) pointer, bool completed, bool defer = true)
        {
            if (_clickFrame != Time.frameCount)
            {
                _clickFrame = Time.frameCount;
                _completed?.Clear();
                _waitingClicks?.Clear();
            }
            if (completed)
                (_completed ??= new()).Add((item, pointer));
            if (defer)
                (_waitingClicks ??= new()).Add(pointer);
        }

        // Map and dialogue controls include plain prefab Buttons. Their
        // last interception point is Up. Mirror the UI module's release
        // hit test only when a click is actually waiting for an earlier one.
        internal bool DeferPlainButton(Button button, PointerEventData data)
        {
            if (_clickFrame != Time.frameCount || _waitingClicks?.Contains(data.PressId()) != true ||
                !data.eligibleForClick || data.pointerClick != button.gameObject || data.Gesture(_group.Input).Up < 0 ||
                ExecuteEvents.GetEventHandler<IPointerClickHandler>(data.pointerCurrentRaycast.gameObject) != button.gameObject)
                return false;
            return DeferClick(button, data);
        }

        private bool TakeWaitingClick(PointerEventData data) =>
            _clickFrame == Time.frameCount && _waitingClicks?.Remove(data.PressId()) == true;

        internal (Mouse Device, Vector2 Position, double Time)? CurrentMouseClick
        {
            get; private set;
        }

        internal void DispatchNativeClick(NativeMenuButton button, PointerEventData data, Action afterClick, Func<bool> confirm)
        {
            // uGUI reuses its event data. Keep the source of this click even if
            // another pointer delays dispatch. Submit never enters this path.
            (Mouse Device, Vector2 Position, double Time)? click = data is ExtendedPointerEventData { device: Mouse mouse }
                ? (mouse, data.position, mouse.lastUpdateTime) : null;
            if (TakeWaitingClick(data))
                Defer(data.Gesture(_group.Input).Up, Apply);
            else
                Apply();

            void Apply()
            {
                if (button == null)
                    return;

                var previous = CurrentMouseClick;
                CurrentMouseClick = click;
                try
                {
                    button.ApplyClick(afterClick, confirm);
                }
                finally
                {
                    CurrentMouseClick = previous;
                }
            }
        }

        internal bool DeferClick(MonoBehaviour target, PointerEventData data)
        {
            if (!TakeWaitingClick(data))
                return false;
            // Standalone buttons outside a native page have no page driver.
            if (target is MenuTapButton && target.GetComponentInParent<NativeMenuViewDriver>() == null)
                return false;
            Defer(data.Gesture(_group.Input).Up, () => ApplyClick(target));
            return true;
        }

        private void ApplyClick(MonoBehaviour target)
        {
            if (target == null || !target.isActiveAndEnabled)
                return;
            if (target is Button button && button.IsInteractable())
                button.onClick.Invoke();
            else if (target is NativeMenuViewDriver backdrop && backdrop.AcceptsBackdrop(_group))
                backdrop.View.Back?.Invoke();
            else if (target is NativeTitleSaveEditor logo)
                logo.ApplyTap(_group);
        }

        // A preceding click can change the quantity or close the page. Keep
        // at most one pending slider, always belonging to the current capture.
        internal void BeginSlider(NativeMenuSlider slider, PointerEventData data)
        {
            if (!BeginPress(slider, data, slider.CancelPress, out bool wait))
                return;
            var frame = data.Gesture(_group.Input);
            if (frame.Down >= 0 && (wait || frame.Move >= 0 || data.position != frame.Changes[frame.Down].Position))
                data = NativeMenuSlider.SliderPress(frame, data.pointerId);
            if (!wait)
            {
                ApplySliderFrame(slider, frame, data);
                return;
            }
            _pendingSlider = (data, false);
            Defer(frame.Down, () => ApplyPendingSlider(slider, data, frame));
        }

        private void ApplyPendingSlider(NativeMenuSlider slider, PointerEventData data, PointerFrame frame)
        {
            if (slider == null || _pressed != slider || _pendingSlider.Press != data)
                return;
            bool released = _pendingSlider.Released;
            _pendingSlider = default;
            if (!slider.AcceptsInput)
            {
                CancelPress(slider);
                return;
            }
            ApplySliderFrame(slider, frame, data, released);
        }

        // Contacts without a matching uGUI Down need their moves and release
        // delivered by the timeline. Both paths start and settle identically.
        private void ApplySliderFrame(NativeMenuSlider slider, PointerFrame frame,
            PointerEventData press = null, bool released = false, PointerDrag? resolved = null)
        {
            int count = frame.Changes.Count;
            var drag = resolved ?? ResolveSlider(slider, frame, count);
            if (press != null)
            {
                bool preserveSelection = frame.Key.Touch != 0 && frame.TakenOverBefore(new PointerTarget(slider.gameObject, this), count);
                slider.StartSlider(press, preserveSelection);
                if (_pressed != slider)
                    return;
            }

            if (released || _timelineSlider.HasValue && drag.End < count)
                SettleSlider(slider, frame, drag, released ? press : null);
            else
                slider.ApplyMove(drag.Position);
        }

        internal void EndSlider(NativeMenuSlider slider, PointerEventData data)
        {
            if (!OwnsPress(slider, data))
                return;
            var frame = data.Gesture(_group.Input);
            SettleSlider(slider, frame, ResolveSlider(slider, frame, frame.Changes.Count), data);
        }

        private PointerDrag ResolveSlider(NativeMenuSlider slider, PointerFrame frame, int limit) =>
            frame.ResolveDrag(new PointerTarget(slider.gameObject, this), limit);

        private void SettleSlider(NativeMenuSlider slider, PointerFrame frame, PointerDrag drag, PointerEventData up = null)
        {
            bool completed = drag.Released;
            if (up != null)
            {
                // Synthetic and legacy pointers may have no timeline.
                completed = (completed || frame.Up < 0 && drag.End == frame.Changes.Count) && !up.IsCanceledPress(tap: false);
            }
            bool accepts = slider.AcceptsInput;
            if (accepts && _pendingSlider.Press != null && completed && up != null)
            {
                _pendingSlider.Released = true;
                return;
            }

            if (accepts)
            {
                if (_pendingSlider.Press == null)
                    slider.ApplyMove(drag.Position);
                else if (completed || drag.End != frame.Up)
                    ReplaySlider(slider, frame, drag, defer: true);
            }
            if (_pressed != slider)
                return;

            _lastDragRelease = (slider, Time.frameCount, drag.End);
            ClearCapture();
            slider.FinishSlider(up ?? new PointerEventData(EventSystem.current), canceled: !accepts || !completed);
        }

        // A completed press may reach us after a newer control has focus.
        // Apply the same motion without stealing its selection or capture.
        private void ReplaySlider(NativeMenuSlider slider, PointerFrame frame, PointerDrag drag, bool defer)
        {
            if (defer)
                Defer(frame.Down, () => slider.Replay(frame, drag));
            else
                slider.Replay(frame, drag);
        }

        private void Defer(int order, Action apply) => _queue.Add(Time.frameCount, order, apply);

        // Do not pick up a touch that opened the page underneath it.
        internal void RegisterSlider()
        {
            _hasSliders = true;
            _ignoreRecoveryFrame = Time.frameCount;
        }

        internal void FlushInputs()
        {
            int now = Time.frameCount;
            _queue.Flush(now);
            if (!_hasSliders || _ignoreRecoveryFrame == now)
                return;
            if (_timelineSlider is { } start && _pressed is NativeMenuSlider held)
            {
                var frame = CurrentGesture;
                if (held.AcceptsInput && frame.Serial == start.Serial)
                    ApplySliderFrame(held, frame);
                else
                    ReleaseCurrentPress();
            }

            // uGUI raycasts at the final position. A pointer that left the
            // track before dispatch can miss Down just like a reused ID.
            // LastDown excludes presses already handled or replayed.
            var timeline = _group.Input?.Pointers;
            if (timeline == null)
                return;
            var changes = timeline.ChangesAt(now);
            for (int i = LastDown + 1; i < changes.Count && _ignoreRecoveryFrame != now; i++)
            {
                var change = changes[i];
                if (!timeline.TryPressAt(now, i, out var frame, includeReusedPress: true))
                    continue;
                var hit = PointerEventExtensions.HitAt(change.Position);
                if (hit == null || hit.GetComponentInParent<NativeMenuSlider>() is not { } slider ||
                    slider.Highlights != _group || !slider.AcceptsInput || DragOverlaps(slider, frame) ||
                    InputSystem.GetDeviceById(frame.Key.Device) is not Pointer { enabled: true } device)
                    continue;
                var drag = ResolveSlider(slider, frame, changes.Count);
                if (drag.Canceled)
                    continue;

                SettleHeldPress(frame.Down);
                if (_pressed != null)
                    ReleaseCurrentPress();
                _lastDown = (now, frame.Down);
                _capture.BeginTimelinePress(frame, device, ReleaseCurrentPress);
                _timelineSlider = frame;
                _pressed = slider;
                _cancelPress = slider.CancelPress;
                ApplySliderFrame(slider, frame, NativeMenuSlider.SliderPress(frame, -1), resolved: drag);
            }
        }

        internal Selectable PressedControl => _pressed != null ? _pressed.GetComponent<Selectable>() : null;

        internal bool IsPressed(MonoBehaviour item) => _pressed == item;

        internal bool HasActivePress(MonoBehaviour item) => _pressed == item && _dragCandidate != item;

        // An older pointer can receive Up before the UI processes a new finger
        // that already pressed another control. Only check competing taps in
        // this group, leaving other panels and touches on blank space alone.
        internal bool WouldTakePress(Vector2 position, GameObject pressed) =>
            WouldTakePress(PointerEventExtensions.HitAt(position), pressed);

        // A visible but disabled track or arrow is not bare list space.
        private static bool IsInactiveScrollControl(Selectable target) =>
            target is MenuTapButton or NativeMenuScrollbar or NativeMenuSlider && !target.IsInteractable();

        private bool WouldTakePress(GameObject hit, GameObject pressed)
        {
            if (hit == null)
                return false;
            if (hit.TryGetComponent(out NativeMenuViewDriver backdrop) && backdrop.AcceptsBackdrop(_group))
                return true;

            // Resolve the actual control before considering its scroll parent.
            // A second finger on the same drag control cannot evict its owner.
            var target = hit.GetComponentInParent<Selectable>();
            if (IsInactiveScrollControl(target))
                return false;
            return target switch
            {
                NativeMenuSlider slider => slider.Highlights == _group && slider.gameObject != pressed,
                NativeMenuScrollbar bar => bar.Highlights == _group && bar.gameObject != pressed,
                MenuTapButton arrow => arrow.Highlights == _group,
                Button button when button.TryGetComponent(out MenuHighlight item) => item.Group == _group,
                _ => hit.GetComponentInParent<IMenuPressSurface>()?.CanTakePress(_group) == true,
            };
        }

        internal bool WouldTakeHover(Vector2 position, GameObject owner)
        {
            var hit = PointerEventExtensions.HitAt(position);
            var selectable = hit != null ? hit.GetComponentInParent<Selectable>() : null;
            if (selectable == null || selectable.gameObject == owner || !selectable.IsInteractable())
                return false;
            return selectable.GetComponent<MenuHighlight>()?.Group == _group ||
                selectable.GetComponent<NativeMenuControl>()?.View?.Highlights == _group;
        }

        private void RetireTouchOnHover()
        {
            // If Up is in the queue, its physical order relative to hover
            // determines eligibility. Let EndPress or BeginPress resolve it.
            var frame = CurrentGesture;
            if (frame.Up < 0)
                RetireForTakeover(frame);
        }

        private void RetireForTakeover(PointerFrame frame)
        {
            if (_pressed is NativeMenuSlider slider)
            {
                SettleSlider(slider, frame, ResolveSlider(slider, frame, frame.Changes.Count));
                return;
            }
            if (_pressed is NativeMenuScrollbar)
            {
                int end = frame.DragEndBefore(new PointerTarget(_pressed.gameObject, this), frame.Changes.Count);
                if (end < frame.Changes.Count)
                    _lastDragRelease = (_pressed, Time.frameCount, end);
            }
            // A takeover ends the current capture only. Earlier completed
            // clicks and slider changes still belong to the live page.
            ReleaseCurrentPress();
        }

        internal void TakeMouseHover(Selectable target)
        {
            if (_capture.IsTouch && _pressed != null && _pressed.gameObject != target.gameObject)
                RetireTouchOnHover();
        }

        internal bool OwnsPress(MonoBehaviour item, PointerEventData data) =>
            HasActivePress(item) && _capture.Owns(data);

        internal bool CanDrag(MonoBehaviour item, PointerEventData data)
        {
            if (_pendingSlider.Press != null || !OwnsPress(item, data))
                return false;
            var frame = data.Gesture(_group.Input);
            return !frame.TakenOverBefore(new PointerTarget(item.gameObject, this), frame.Move);
        }

        internal bool EndPress(MonoBehaviour item, PointerEventData data)
        {
            if (_clickFrame == Time.frameCount && _completed?.Remove((item, data.PressId())) == true)
                return true;
            if (!OwnsPress(item, data))
                return false;
            FinishPress(item, data.Gesture(_group.Input));
            return true;
        }

        private void FinishPress(MonoBehaviour item, PointerFrame frame)
        {
            if (item is NativeMenuScrollbar)
            {
                _lastDragRelease = (item, Time.frameCount, frame.DragEndBefore(new PointerTarget(item.gameObject, this), frame.Up));
            }
            ClearCapture();
        }

        // Navigation and input ownership can change before uGUI dispatches
        // already recorded presses. Only later physical Down events may start
        // a new gesture, even when both devices are used in one update.
        internal void RetirePendingPresses()
        {
            CancelDispatchedPresses();
            int now = Time.frameCount;
            int count = _group.Input?.Pointers.ChangesAt(now).Count ?? 0;
            _retiredInputs = (now, count);
            _lastDown = (now, count - 1);
        }

        internal void CancelPress()
        {
            _ignoreRecoveryFrame = Time.frameCount;
            CancelDispatchedPresses();
        }

        // uGUI delivers axis navigation before pointer callbacks. A newer
        // press in the same update must still be eligible for recovery.
        internal void CancelDispatchedPresses()
        {
            _completed?.Clear();
            _waitingClicks?.Clear();
            _queue.Cancel();
            ReleaseCurrentPress();
        }

        private void ReleaseCurrentPress()
        {
            Action cancel = _pressed != null && _pressed.isActiveAndEnabled ? _cancelPress : null;
            ClearCapture();
            cancel?.Invoke();
        }

        private void ClearCapture()
        {
            _dragCandidate = null;
            _pendingSlider = default;
            _timelineSlider = null;
            _capture.End();
            _pressed = null;
            _cancelPress = null;
        }

        internal void CancelPress(MonoBehaviour item)
        {
            if (_dragCandidate == item)
                _dragCandidate = null;
            if (_pressed == item)
                ReleaseCurrentPress();
        }

    }
}
