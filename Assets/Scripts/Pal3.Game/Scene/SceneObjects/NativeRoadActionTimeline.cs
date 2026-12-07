// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections.Generic;

    // The A49 subset of the native action scheduler. Positive delays are
    // relative to the previous slot's START, negative delays to its END.
    internal sealed class NativeRoadActionTimeline
    {
        private enum Status
        {
            Waiting, Running, Done
        }

        private sealed class Slot
        {
            internal readonly float Delay;
            internal readonly Func<bool> Poll;
            internal Status State;
            internal float Started;

            internal Slot(float delay, Func<bool> poll)
            {
                Delay = delay;
                Poll = poll;
            }
        }

        private readonly List<Slot> _slots = new();
        private int _generation;
        private Slot _linkedSlot;

        internal float Clock
        {
            get; private set;
        }

        internal float? MotionStartedAt => _slots.Count > 1 && _slots[1].State != Status.Waiting ? _slots[1].Started : null;

        internal float? LinkedStartedAt => _linkedSlot?.State is Status.Running or Status.Done ? _linkedSlot.Started : null;

        internal bool HasPendingActions => _slots.Exists(slot => slot.State != Status.Done);

        internal void Clear()
        {
            _generation++;
            _slots.Clear();
            _linkedSlot = null;
        }

        internal void Begin(Func<bool> sound, Func<bool> motion, float linkedDelay, Func<bool> linked)
        {
            Clear();
            _slots.Add(new Slot(0, sound) { State = Status.Running, Started = Clock });
            _slots.Add(new Slot(0, motion));
            if (linked != null)
            {
                _linkedSlot = new Slot(linkedDelay, linked);
                _slots.Add(_linkedSlot);
            }
        }

        internal void AppendRunning(Func<bool> poll) =>
            _slots.Add(new Slot(0, poll) { State = Status.Running, Started = Clock });

        internal void Tick(float deltaTime)
        {
            Clock += deltaTime;
            int generation = _generation;
            for (int index = 0; index < _slots.Count && generation == _generation; index++)
            {
                Slot slot = _slots[index];
                if (index > 0 && _slots[index - 1].State == Status.Waiting)
                    break;
                if (slot.State == Status.Waiting)
                {
                    bool ready = index == 0
                        ? slot.Delay > 0 && Clock - slot.Started >= slot.Delay
                        : slot.Delay < 0 ? _slots[index - 1].State == Status.Done
                        : Clock - _slots[index - 1].Started >= slot.Delay;
                    if (!ready)
                        continue;
                    slot.State = Status.Running;
                    slot.Started = Clock;
                }
                if (slot.State == Status.Running && slot.Poll())
                    slot.State = Status.Done;
            }
        }
    }
}
#endif
