// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections.Generic;

    // The END-dependent subset used by native55. Removed slots remain holes:
    // native430870 stops the group scan at the first invalid slot.
    internal sealed class NativeThreePhaseActionTimeline
    {
        internal enum Kind
        {
            Approach, Check, Disable, Rotation, Bridge, Enable
        }

        private sealed class Slot
        {
            internal Kind Kind;
            internal Func<bool> Poll;
            internal bool Valid = true;
            internal int State = 2;
        }

        private readonly List<Slot> _slots = new();
        private int _generation;

        internal float Clock
        {
            get; private set;
        }

        internal bool HasPendingActions => _slots.Exists(slot => slot.Valid && slot.State != 4);

        internal bool HasGroup => _slots.Count != 0;

        internal bool IsBlockedByHole
        {
            get
            {
                for (int index = 0; index < _slots.Count; index++)
                    if (!_slots[index].Valid)
                        return _slots.Exists(slot => slot.Valid && slot.State != 4);
                return false;
            }
        }

        internal void Clear()
        {
            _generation++;
            _slots.Clear();
        }

        internal void Add(Kind kind, Func<bool> poll)
        {
            _slots.Add(new Slot { Kind = kind, Poll = poll, State = _slots.Count == 0 ? 3 : 2 });
        }

        internal bool Contains(Kind kind) => _slots.Exists(slot => slot.Valid && slot.Kind == kind);

        internal void Remove(Kind kind)
        {
            foreach (Slot slot in _slots)
                if (slot.Valid && slot.Kind == kind)
                {
                    slot.State = 4;
                    slot.Valid = false;
                }
        }

        internal void Tick(float deltaTime)
        {
            Clock += deltaTime;
            int generation = _generation;
            for (int index = 0; index < _slots.Count && generation == _generation; index++)
            {
                Slot slot = _slots[index];
                if (!slot.Valid)
                    break;
                if (index > 0 && _slots[index - 1].State == 2)
                    break;
                if (slot.State == 2)
                {
                    if (index > 0 && _slots[index - 1].State != 4)
                        continue;
                    slot.State = 3;
                }
                if (slot.State == 3 && slot.Poll())
                    slot.State = 4;
            }
            if (_slots.Count > 0 && _slots.TrueForAll(slot => slot.Valid && slot.State == 4))
                Clear();
        }
    }
}
#endif
