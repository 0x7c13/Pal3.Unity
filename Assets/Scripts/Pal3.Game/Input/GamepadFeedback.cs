// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Input
{
    using System;
    using System.Collections.Generic;
    using Battle;
    using UnityEngine.InputSystem;

    internal sealed class GamepadFeedback : IDisposable
    {
        private Gamepad _pad;
        private bool _enabled;
        private bool _paused;
        private double _now;
        private double _stopAt;
        private BattleSession _session;
        private IReadOnlyList<BattleEvent> _events;
        private int _nextEvent;

        internal void SelectDevice(InputDevice device)
        {
            if (_pad == device)
            {
                return;
            }

            Stop();
            _pad = device as Gamepad;
        }

        internal void Disable()
        {
            _enabled = false;
            Stop();
        }

        internal void SetPaused(bool paused)
        {
            _paused = paused;
            if (paused)
            {
                Stop();
            }
        }

        internal void Update(bool enabled, double now)
        {
            _enabled = enabled;
            _now = now;
            if (!enabled || now >= _stopAt)
            {
                Stop();
            }
        }

        internal void ProcessBattle(BattleSession session)
        {
            if (_session != session)
            {
                _session = session;
                _events = session?.Events;
                _nextEvent = 0;
            }

            if (_events == null)
            {
                return;
            }

            if (!_enabled || _paused || _pad == null)
            {
                _nextEvent = _events.Count;
                return;
            }

            // Merge area hits into one pulse.
            bool hit = false;
            bool critical = false;
            while (_nextEvent < _events.Count)
            {
                BattleEvent entry = _events[_nextEvent++];
                if (entry.IsAttackHit)
                {
                    hit = true;
                    critical |= entry.Critical;
                }
            }

            if (hit)
            {
                Hit(critical);
            }
        }

        internal void Hit(bool critical)
        {
            if (critical)
            {
                Pulse(.55f, .80f, .14);
            }
            else
            {
                Pulse(.18f, .38f, .07);
            }
        }

        internal void Shake(float duration)
        {
            Pulse(.40f, .18f, Math.Min(duration, .30));
        }

        private void Pulse(float low, float high, double duration)
        {
            if (!_enabled || _paused || _pad is not { added: true, enabled: true } || _now + duration <= _stopAt)
            {
                return;
            }

            _stopAt = _now + duration;
            _pad.SetMotorSpeeds(low, high);
        }

        internal void Stop()
        {
            if (_stopAt > 0)
            {
                _stopAt = 0;
                _pad.ResetHaptics();
            }
        }

        public void Dispose()
        {
            SelectDevice(null);
        }
    }
}
