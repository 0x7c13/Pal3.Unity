// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using UnityEngine;

    internal sealed class MedicineCraftingParticles
    {
        internal const int Count = 98;

        internal struct Particle
        {
            internal float X, Y, Rise, Gravity;
            internal int Direction;
            internal Color32 Color;
            internal bool Active, Visible;
            internal float Left, Top;
        }

        internal readonly Particle[] Particles = new Particle[Count];
        private readonly System.Random _random;
        private double _elapsed;
        private long _ticks;

        internal MedicineCraftingParticles(int seed)
        {
            _random = new System.Random(seed);
            for (int i = 0; i < Count; i++)
                Spawn(ref Particles[i], initial: true);
        }

        internal long Ticks => _ticks;

        internal void Advance(double seconds)
        {
            if (seconds <= 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
                return;
            _elapsed += seconds;
            long target = (long)Math.Floor(_elapsed * 60 + 1e-8);
            while (_ticks < target)
            {
                for (int i = 0; i < Count; i++)
                    Step(ref Particles[i]);
                _ticks++;
            }
        }

        private void Spawn(ref Particle p, bool initial)
        {
            int direction = p.Direction;
            p = new Particle
            {
                X = initial ? 40 : _random.Next(40),
                Y = 0,
                Rise = 2,
                Direction = direction,
                Color = new Color32((byte)(219 + _random.Next(10)), (byte)(36 + _random.Next(10)),
                    unchecked((byte)(252 + _random.Next(10))), (byte)(120 + _random.Next(135))),
                Gravity = 2 + _random.Next(8),
                Active = true,
                Visible = false,
            };
            p.Left = p.X - 40;
        }

        private void Step(ref Particle p)
        {
            if (!p.Active)
            {
                Spawn(ref p, initial: false);
                return;
            }
            int step = (int)(10 * .6f);
            if (p.Direction == 1)
            {
                p.X -= step;
                if (p.X <= p.Left)
                    p.Direction = 2;
            }
            else
            {
                p.X += step;
                if (p.Direction == 0 ? p.X > p.Left + 80 : p.X >= p.Left + 80)
                    p.Direction = 1;
                else if (p.X < p.Left)
                    p.Direction = 2;
            }
            p.Y = 80 - p.Rise;
            bool top = p.Y <= 16;
            p.Rise += p.Gravity * .6f;
            p.Color.a--;
            p.Active = !top && p.Color.a > 0;
            p.Visible = p.Active || !top;
        }
    }
}
#endif
