// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Title
{
    using UnityEngine;
    using UnityEngine.InputSystem;

    // This shortcut belongs to the credits, never to the normal navigation model.
    internal sealed class SaveEditorGesture
    {
        internal const int RequiredTaps = 13;
        internal const double TapTimeout = 3;
        internal const double HoldDuration = 7;

        private int _taps;
        private double _lastTap;
        private Gamepad _holding;
        private double _started;

        internal bool Tap()
        {
            double now = Time.unscaledTimeAsDouble;
            if (now - _lastTap > TapTimeout)
                _taps = 0;
            _lastTap = now;
            return ++_taps == RequiredTaps;
        }

        internal bool Held()
        {
            if (!StillHeld(_holding))
            {
                _holding = NewHold();
                _started = Time.unscaledTimeAsDouble;
                return false;
            }
            return Time.unscaledTimeAsDouble - _started >= HoldDuration;
        }

        internal void Reset()
        {
            _holding = null;
            _taps = 0;
        }

        internal static bool StillHeld(Gamepad pad) => pad != null && pad.added && pad.enabled &&
            pad.leftShoulder.isPressed && pad.rightShoulder.isPressed &&
            !pad.leftShoulder.wasReleasedThisFrame && !pad.rightShoulder.wasReleasedThisFrame;

        internal static Gamepad NewHold()
        {
            foreach (var pad in Gamepad.all)
            {
                if (StillHeld(pad) && (pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame))
                    return pad;
            }
            return null;
        }
    }
}
