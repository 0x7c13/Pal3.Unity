// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;

    // The native warning camera moves one degree per callback. Its hold uses
    // an independent unscaled elapsed clock; the course rate does not apply here.
    internal sealed class SkiWarningCamera : IDisposable
    {
        private double _milliseconds;
        private double _holdStarted;
        private bool _holdArmed;
        private bool _begun;
        private bool _disposed;

        internal float YawOffset
        {
            get; private set;
        }

        internal bool Active
        {
            get; private set;
        }

        internal bool Returning
        {
            get; private set;
        }

        internal bool Begin()
        {
            if (_disposed || _begun)
                return false;
            _begun = true;
            Active = true;
            return true;
        }

        internal void Tick(float delta)
        {
            if (_disposed)
                return;
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
            _milliseconds += delta * 1000d;
            if (!Active)
                return;
            if (Returning)
            {
                YawOffset = Math.Max(0, YawOffset - 1);
                if (YawOffset == 0)
                {
                    Active = false;
                    Returning = false;
                }
                return;
            }
            YawOffset = Math.Min(80, YawOffset + 1);
            if (YawOffset < 80)
                return;
            double now = Math.Floor(_milliseconds);
            if (!_holdArmed)
            {
                _holdStarted = now;
                _holdArmed = true;
            }
            else if (now - _holdStarted > 2600)
            {
                Returning = true;
                _holdArmed = false;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            Active = false;
            Returning = false;
            YawOffset = 0;
        }
    }
}
#endif
