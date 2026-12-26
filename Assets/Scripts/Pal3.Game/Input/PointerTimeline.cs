// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Input
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    internal static class TouchListGesture
    {
        // A quick swipe scrolls. Holding before dragging, or dragging past a
        // boundary where the content cannot move, browses the visible rows.
        internal static bool ShouldPreview(double heldSeconds, bool towardsEnd, bool atStart, bool atEnd) =>
            heldSeconds >= .15 || (towardsEnd ? atEnd : atStart);
    }

    internal enum PointerPhase
    {
        Began,
        Moved,
        Hover,
        Ended,
        Canceled
    }

    // A device can reuse a slot as soon as the previous contact ends.
    // Each input domain has its own live set. Zero means no physical press.
    internal sealed class PointerContacts
    {
        private readonly Dictionary<(int Device, int Touch), int> _live = new();
        private int _serial;

        internal int Begin((int Device, int Touch) key)
        {
            if (_serial == int.MaxValue)
                _serial = 0;
            _live[key] = ++_serial;
            return _serial;
        }

        internal int Current((int Device, int Touch) key) => _live.TryGetValue(key, out int serial) ? serial : 0;

        internal int End((int Device, int Touch) key) => _live.Remove(key, out int serial) ? serial : 0;

        internal IEnumerable<(int Device, int Touch)> ForDevice(int device)
        {
            // Interrupts are rare. Snapshot only on that path so callers can End
            // contacts without invalidating a live dictionary enumerator.
            if (_live.Count == 0)
                return Array.Empty<(int, int)>();
            var keys = new List<(int, int)>();
            foreach (var key in _live.Keys)
            {
                if (key.Device == device)
                    keys.Add(key);
            }
            return keys;
        }

        internal void Clear() => _live.Clear();
    }

    // Shared by all input maps. The list is the physical order, not uGUI's
    // dispatch order. A new Began after release always gets a fresh serial.
    internal sealed class PointerTimeline
    {
        private readonly PointerContacts _contacts = new();
        private readonly HashSet<int> _awaitingPress = new();
        private readonly Dictionary<(int Device, int Touch), PointerFrame> _frames = new();
        private readonly List<PointerChange> _changes = new();
        // uGUI dispatches the first press per device/contact. Later cycles
        // have their own serial and must never overwrite that first release.
        private Dictionary<int, PointerFrame> _reusedPresses;
        private int _frame = -1;

        internal IReadOnlyList<PointerChange> ChangesAt(int frame) =>
            frame == _frame ? _changes : Array.Empty<PointerChange>();

        internal PointerFrame Read(int frame, (int Device, int Touch) key)
        {
            if (frame == _frame && _frames.TryGetValue(key, out var result))
                return result;
            return new PointerFrame(this, frame, key, _contacts.Current(key));
        }

        internal bool TryPressAt(int frame, int index, out PointerFrame earlier, bool includeReusedPress = false)
        {
            earlier = default;
            if (frame != _frame || (uint)index >= (uint)_changes.Count)
                return false;
            var change = _changes[index];
            if (change.Phase != PointerPhase.Began)
                return false;

            earlier = Read(frame, change.Key);
            return earlier.Serial == change.Serial ||
                includeReusedPress && _reusedPresses != null && _reusedPresses.TryGetValue(change.Serial, out earlier);
        }

        internal void Record(int frame, (int Device, int Touch) key, PointerPhase phase,
            Vector2 position, bool dragged = false, float distanceSquared = 0f)
        {
            if (frame != _frame)
            {
                _frame = frame;
                _changes.Clear();
                _frames.Clear();
                _reusedPresses?.Clear();
            }

            // Several action maps can report the same physical edge.
            var contact = Read(frame, key);
            int serial;
            if (phase == PointerPhase.Began)
            {
                if (_contacts.Current(key) != 0)
                    return;
                if (key.Touch == 0)
                    _awaitingPress.Remove(key.Device);
                serial = _contacts.Begin(key);
            }
            else if (phase is PointerPhase.Ended or PointerPhase.Canceled)
            {
                serial = _contacts.End(key);
                if (serial == 0 && contact.Up >= 0)
                    return;
            }
            else
                serial = _contacts.Current(key);

            // Retain the furthest sample even when an out-and-back move is coalesced.
            // Each UI can apply its own drag threshold without changing uGUI's tap verdict.
            if (contact.Up < 0 && distanceSquared > contact.MaxDistanceSquared)
                contact.MaxDistanceSquared = distanceSquared;

            var change = new PointerChange(key, serial, phase, position, dragged);
            int index = _changes.Count;
            if (index > 0 && _changes[index - 1].Key == key && _changes[index - 1].Phase == phase)
            {
                // Preserve hover excursions. Dragging only needs the last position
                // before the next edge. Dragged already includes the whole path.
                if (phase == PointerPhase.Moved)
                {
                    _changes[index - 1] = change;
                    _frames[key] = contact;
                    return;
                }
                if (_changes[index - 1].Position == position)
                    return;
            }

            _changes.Add(change);
            if (contact.Up < 0)
            {
                contact.Record(change, index);
                _frames[key] = contact;
            }
            else if (serial != 0)
            {
                _reusedPresses ??= new();
                if (phase != PointerPhase.Began && !_reusedPresses.TryGetValue(serial, out contact))
                    return;
                contact.Record(change, index);
                _reusedPresses[serial] = contact;
            }
        }

        internal bool AwaitingPress((int Device, int Touch) key) =>
            key.Touch == 0 && _awaitingPress.Contains(key.Device);

        internal void Interrupt(int frame, int device, bool resetWhilePressed = false)
        {
            // A mouse reset can synthesize an Up which uGUI delivers in a
            // later frame. Wait for a physical Down before accepting it again.
            if (resetWhilePressed)
                _awaitingPress.Add(device);
            else
                _awaitingPress.Remove(device);
            foreach (var key in _contacts.ForDevice(device))
                Record(frame, key, PointerPhase.Canceled, default);
        }
    }

    internal readonly struct PointerChange
    {
        internal readonly (int Device, int Touch) Key;
        internal readonly int Serial;
        internal readonly PointerPhase Phase;
        internal readonly Vector2 Position;
        internal readonly bool Dragged;

        internal PointerChange((int, int) key, int serial, PointerPhase phase, Vector2 position, bool dragged)
        {
            Key = key;
            Serial = serial;
            Phase = phase;
            Position = position;
            Dragged = dragged;
        }
    }

    // A hit test is the only scene-specific part of the ordering rules.
    // Implementations are structs so checking a drag needs no closures or boxing.
    internal interface IPointerTarget
    {
        bool StartsHere(Vector2 position);

        bool TakesOver(Vector2 position, bool hover);
    }

    // Resolve the physical cutoff once, before choosing a live or replayed
    // control. A release can carry a final sample without a preceding Move.
    internal readonly struct PointerDrag
    {
        internal readonly int End;
        internal readonly bool Released;
        internal readonly bool Canceled;
        internal readonly Vector2? Position;

        internal PointerDrag(PointerFrame frame, int end)
        {
            End = end;
            Released = frame.Released && end == frame.Up;
            // A later cancellation cannot invalidate motion before takeover.
            Canceled = frame.Canceled && end >= frame.Up;
            Position = Released ? frame.Changes[end].Position : frame.LastMoveBefore(end);
            if (Canceled)
                Position = null;
        }
    }

    internal struct PointerFrame
    {
        private readonly PointerTimeline _timeline;
        internal readonly int Frame;
        internal readonly (int Device, int Touch) Key;
        internal readonly int Serial;
        internal int Down;
        internal int Move;
        internal int Up;
        internal float MaxDistanceSquared;

        internal PointerFrame(PointerTimeline timeline, int frame, (int Device, int Touch) key, int serial)
        {
            _timeline = timeline;
            Frame = frame;
            Key = key;
            Serial = serial;
            Down = Move = Up = -1;
            MaxDistanceSquared = 0f;
        }

        internal void Record(PointerChange change, int index)
        {
            if (change.Phase == PointerPhase.Began)
            {
                this = new PointerFrame(_timeline, Frame, Key, change.Serial) { Down = index };
            }
            else if (change.Phase is PointerPhase.Moved or PointerPhase.Hover)
                Move = index;
            else
                Up = index;
        }

        internal IReadOnlyList<PointerChange> Changes => _timeline?.ChangesAt(Frame) ?? Array.Empty<PointerChange>();

        internal bool Canceled => _timeline?.AwaitingPress(Key) == true ||
            Up >= 0 && Changes[Up].Phase == PointerPhase.Canceled;

        internal bool Released => Up >= 0 && !Canceled;

        internal bool HasLaterTouch
        {
            get
            {
                if (Up < 0 || Key.Touch == 0)
                    return false;
                var changes = Changes;
                for (int i = Up + 1; i < changes.Count; i++)
                {
                    if (changes[i].Key == Key && changes[i].Phase == PointerPhase.Began)
                        return true;
                }
                return false;
            }
        }

        internal int ReleaseOf((int Device, int Touch) key) => _timeline?.Read(Frame, key).Up ?? -1;

        internal bool TryEarlierPress(int index, out PointerFrame earlier, bool includeReusedPress = false) =>
            _timeline.TryPressAt(Frame, index, out earlier, includeReusedPress);

        // Skip the entire interval held by the first accepted finger. A second
        // finger rejected inside that interval must not block a fresh press.
        internal bool Overlaps<T>(T target, int lastDown, int busyThrough, bool includeReusedPress = false) where T : struct, IPointerTarget
        {
            if (Down < 0)
                return false;
            if (busyThrough >= Down)
                return true;
            for (int i = Math.Max(lastDown, busyThrough) + 1; i < Down; i++)
            {
                if (!TryEarlierPress(i, out var earlier, includeReusedPress) || !target.StartsHere(Changes[i].Position))
                    continue;
                i = earlier.DragEndBefore(target, Down);
                if (i >= Down)
                    return true;
            }
            return false;
        }

        internal bool CompletedBefore<T>(T target, int limit) where T : struct, IPointerTarget =>
            Released && Up < limit && !TakenOverBefore(target, Up);

        internal int DragEndBefore<T>(T target, int limit) where T : struct, IPointerTarget =>
            FirstTakeover(target, Up >= 0 ? Math.Min(Up, limit) : limit);

        internal PointerDrag ResolveDrag<T>(T target, int limit) where T : struct, IPointerTarget =>
            new(this, DragEndBefore(target, limit));

        internal Vector2? LastMoveBefore(int end)
        {
            if (Move < 0)
                return null;
            for (int i = Math.Min(Move, end - 1); i > Down; i--)
            {
                var change = Changes[i];
                if (change.Key == Key && change.Phase == PointerPhase.Moved)
                    return change.Position;
            }
            return null;
        }

        internal bool TakenOverBefore<T>(T target, int limit) where T : struct, IPointerTarget =>
            FirstTakeover(target, limit) < limit;

        private int FirstTakeover<T>(T target, int limit) where T : struct, IPointerTarget
        {
            for (int i = Down + 1; i < limit; i++)
            {
                var other = Changes[i];
                if (other.Key == Key)
                    continue;
                if ((other.Phase == PointerPhase.Began || other.Phase == PointerPhase.Hover && Key.Touch > 0) &&
                    target.TakesOver(other.Position, other.Phase == PointerPhase.Hover))
                    return i;
            }
            return limit;
        }
    }

    // Field controls are independent. Within one control only the first
    // contact may drag or start a hold. Prior completed taps may still click.
    internal sealed class ExclusivePressOrder
    {
        private (int Device, int Touch) _contact;
        private (int Frame, int Index) _release = (-1, -1);
        private (int Frame, int Down, int CarryInEnd) _latest = (-1, -1, -1);
        private int _pendingFrame = -1;
        private Dictionary<(int Id, int Serial), Vector2> _pending;

        internal void RememberTap(int frame, (int Id, int Serial) pointer, Vector2 origin = default)
        {
            if (_pendingFrame != frame)
            {
                _pendingFrame = frame;
                _pending?.Clear();
            }
            (_pending ??= new())[pointer] = origin;
        }

        internal bool TakeTap(int frame, (int Id, int Serial) pointer, out Vector2 origin)
        {
            origin = default;
            return _pendingFrame == frame && _pending.Remove(pointer, out origin);
        }

        internal void CancelTaps() => _pending?.Clear();

        internal bool TryCapture<T>(PointerFrame press, T target, bool held, int? tapPointer = null)
            where T : struct, IPointerTarget
        {
            int frame = press.Frame;
            if (_latest.Frame == frame && press.Down >= 0 && press.Down < _latest.Down)
            {
                if (tapPointer.HasValue && press.Up > press.Down && press.Up < _latest.Down &&
                    !press.Overlaps(target, -1, _latest.CarryInEnd))
                    RememberTap(frame, (tapPointer.Value, press.Serial), press.Changes[press.Down].Position);
                return false;
            }

            int end = _release.Frame == frame ? _release.Index : -1;
            if (held)
            {
                end = press.ReleaseOf(_contact);
                if (end < 0 || end >= press.Down)
                    return false;
            }
            if (press.Overlaps(target, -1, end))
                return false;

            // Same-frame presses are already in the timeline. Only carry an
            // earlier frame's hold into the next overlap check.
            _latest = (frame, press.Down, _latest.Frame == frame ? _latest.CarryInEnd : end);
            _contact = press.Key;
            return true;
        }

        internal void Released(PointerFrame press) => _release = (press.Frame, press.Up);
    }

    // Only out-of-order callbacks need buffering. Cancel also invalidates the
    // remainder of a flush if its first action closes or replaces the page.
    internal sealed class PointerDispatchQueue
    {
        private List<(int Order, Action Apply)> _pending;
        private int _frame = -1;
        private int _version;

        internal bool HasInputs(int frame) => _frame == frame && _pending is { Count: > 0 };

        internal void Add(int frame, int order, Action apply)
        {
            if (_frame != frame)
            {
                _frame = frame;
                _pending?.Clear();
            }
            (_pending ??= new()).Add((order, apply));
        }

        internal void Cancel()
        {
            _version++;
            _pending?.Clear();
        }

        internal void Flush(int frame)
        {
            if (!HasInputs(frame))
                return;
            var inputs = _pending;
            _pending = null;
            int version = _version;
            inputs.Sort((a, b) => a.Order.CompareTo(b.Order));
            foreach (var input in inputs)
            {
                if (version != _version)
                    break;
                input.Apply();
            }
        }
    }
}
