// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Coroutine
{
    using System;
    using Services;
    using UnityEngine;

    /// <summary>
    /// A static class that provides yield instructions for coroutines.
    /// </summary>
    public static class CoroutineYieldInstruction
    {
        /// <summary>
        /// Waits for the specified number of seconds before continuing the coroutine.
        /// </summary>
        /// <param name="seconds">The number of seconds to wait.</param>
        /// <returns>A yield instruction that waits for the specified number of seconds.</returns>
        public static object WaitForSeconds(float seconds)
        {
            return new WaitForSeconds(seconds);
        }

        /// <summary>
        /// Waits on the pausable world clock. UI and audio delays use WaitForSeconds instead.
        /// </summary>
        public static object WaitForGameSeconds(float seconds) => new GameSecondsWaiter(seconds);

        private sealed class GameSecondsWaiter : CustomYieldInstruction
        {
            private readonly float _seconds;
            private double? _startedAt;

            internal GameSecondsWaiter(float seconds) => _seconds = seconds;

            public override bool keepWaiting
            {
                get
                {
                    GameTimeProvider clock = GameTimeProvider.Instance;
                    _startedAt ??= clock.TimeSinceStartup;
                    if (clock.IsPaused || clock.TimeSinceStartup - _startedAt.Value < _seconds)
                        return true;
                    // Some scene animations reuse one delay for each loop iteration.
                    _startedAt = null;
                    return false;
                }
            }
        }

        /// <summary>
        /// Waits until the specified predicate returns true before continuing the coroutine.
        /// </summary>
        /// <param name="predicate">The predicate to evaluate.</param>
        /// <returns>A yield instruction that waits until the predicate returns true.</returns>
        public static object WaitUntil(Func<bool> predicate)
        {
            return new WaitUntil(predicate);
        }
    }
}
