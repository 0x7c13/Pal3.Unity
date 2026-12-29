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
        private int _frame = -1;

        internal IReadOnlyList<PointerChange> ChangesAt(int frame) =>
            frame == _frame ? _changes : Array.Empty<PointerChange>();

        internal PointerFrame Read(int frame, (int Device, int Touch) key)
        {
            if (frame == _frame && _frames.TryGetValue(key, out var result))
                return result;
            return new PointerFrame(this, frame, key, _contacts.Current(key));
        }

        internal void Record(int frame, (int Device, int Touch) key, PointerPhase phase,
            Vector2 position, bool dragged = false, float distanceSquared = 0f)
        {
            if (frame != _frame)
            {
                _frame = frame;
                _changes.Clear();
                _frames.Clear();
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
                // Dragging only needs the last position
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

    internal struct PointerFrame
    {
        private readonly PointerTimeline _timeline;
        internal readonly int Frame;
        internal readonly (int Device, int Touch) Key;
        internal readonly int Serial;
        internal int Down;
        internal int Up;
        internal float MaxDistanceSquared;

        internal PointerFrame(PointerTimeline timeline, int frame, (int Device, int Touch) key, int serial)
        {
            _timeline = timeline;
            Frame = frame;
            Key = key;
            Serial = serial;
            Down = Up = -1;
            MaxDistanceSquared = 0f;
        }

        internal void Record(PointerChange change, int index)
        {
            if (change.Phase == PointerPhase.Began)
            {
                this = new PointerFrame(_timeline, Frame, Key, change.Serial) { Down = index };
            }
            else if (change.Phase != PointerPhase.Moved)
                Up = index;
        }

        internal IReadOnlyList<PointerChange> Changes => _timeline?.ChangesAt(Frame) ?? Array.Empty<PointerChange>();

        internal bool Canceled => _timeline?.AwaitingPress(Key) == true ||
            Up >= 0 && Changes[Up].Phase == PointerPhase.Canceled;

        internal bool Released => Up >= 0 && !Canceled;

        // Toolkit can dispatch an earlier Up after Input System reused its slot for a new press.
        internal bool ReusedTouchSlot => Key.Touch != 0 && Down >= 2 && Up < 0 &&
            Changes[Down - 1].Key.Device == Key.Device &&
            Changes[Down - 1].Phase is PointerPhase.Ended or PointerPhase.Canceled;
    }
}
