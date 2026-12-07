// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using Core.Primitives;

    // The positional part of A4383C7. Admission, action lifetime and the
    // terminal process-counter publication belong to the scene object.
    internal sealed class NativeWaterMotion
    {
        private readonly float _speed;
        private readonly double _distance;
        private bool _initialized;
        private bool _completed;
        private GameBoxVector3 _origin;

        internal NativeWaterMotion(float speed, float distance)
        {
            if (!float.IsFinite(speed) || !float.IsFinite(distance))
                throw new ArgumentOutOfRangeException(nameof(speed), "Native water parameters must be finite.");
            _speed = speed;
            _distance = Math.Abs((double)distance);
        }

        internal bool Advance(ref GameBoxVector3 position, float objectDelta)
        {
            if (!float.IsFinite(objectDelta) || objectDelta < 0f)
                throw new ArgumentOutOfRangeException(nameof(objectDelta));
            if (!Finite(position))
                throw new ArgumentOutOfRangeException(nameof(position));
            if (_completed)
                return true;
            // Stage all arithmetic before committing either the callback's
            // origin or its result. Invalid caller data must not complete an
            // action or leave a partial positional write behind.
            GameBoxVector3 origin = _initialized ? _origin : position;
            GameBoxVector3 step = new GameBoxVector3(0f, _speed, 0f) * objectDelta;
            GameBoxVector3 next = position + step;
            if (!Finite(next))
                throw new ArgumentOutOfRangeException(nameof(objectDelta), "Native water position overflowed.");
            float displacement = GameBoxVector3.Distance(next, origin);
            if (!float.IsFinite(displacement))
                throw new ArgumentOutOfRangeException(nameof(objectDelta), "Native water displacement overflowed.");
            bool finished = (double)displacement >= _distance;

            // The original spills Length to Single, calculates the excess in
            // double, then spills the correction vector before adding it.
            if (finished)
            {
                float excess = (float)((double)displacement - _distance);
                next.Y = _speed < 0f ? next.Y + excess : next.Y - excess;
                if (!Finite(next))
                    throw new ArgumentOutOfRangeException(nameof(objectDelta), "Native water endpoint overflowed.");
            }
            _origin = origin;
            _initialized = true;
            _completed = finished;
            position = next;
            return finished;
        }

        private static bool Finite(GameBoxVector3 position) =>
            float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z);
    }
}
#endif
