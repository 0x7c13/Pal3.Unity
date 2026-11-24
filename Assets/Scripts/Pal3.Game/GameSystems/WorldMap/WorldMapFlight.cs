// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.WorldMap
{
    using UnityEngine;

    internal sealed class WorldMapFlight
    {
        internal const float Speed = 120;
        internal const float FramesPerSecond = 5;

        internal Vector2 Position
        {
            get; private set;
        }

        internal string Direction { get; private set; } = "LU";
        internal int Destination { get; private set; } = -1;
        internal bool IsFlying => Destination >= 0;

        private Vector2 _target;

        internal void Place(int region)
        {
            Position = region >= 0 ? WorldMapDefinition.Regions[region].Point : Vector2.zero;
#if PAL3A
            if (region >= 0)
                Position -= Vector2.one * 32;
#endif
            Destination = -1;
            Direction = "LU";
        }

        internal void Begin(int region)
        {
            _target = WorldMapDefinition.Regions[region].Point;
            if (_target.x != Position.x)
                Direction = (_target.x > Position.x ? "R" : "L") + (_target.y > Position.y ? "D" : "U");
            // PAL3A checks direction first, then centers the 64x64 sprite on the destination.
#if PAL3A
            _target -= Vector2.one * 32;
#endif
            Destination = region;
        }

        internal bool Step(float seconds)
        {
            if (!IsFlying)
                return false;
            float step = Speed * Mathf.Max(0, seconds);
            // Native motion advances each axis independently, then clamps that axis at the target.
            Position = new Vector2(Mathf.MoveTowards(Position.x, _target.x, step),
                Mathf.MoveTowards(Position.y, _target.y, step));
            if (Position != _target)
                return false;
            Direction = Direction[0] + "U";
            return true;
        }

        internal void Cancel() => Destination = -1;
    }
}
