// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;

    /// <summary>
    /// Tracks per-save cumulative active play time in seconds independently of the monotonic world clock.
    /// </summary>
    internal sealed class PlayTimeTracker
    {
        private double _totalSeconds;

        internal double TotalSeconds => _totalSeconds;

        internal void Reset()
        {
            _totalSeconds = 0d;
        }

        internal void Restore(double seconds)
        {
            _totalSeconds = IsValid(seconds) ? seconds : 0d;
        }

        internal void Tick(float deltaTime, bool isActivePlay)
        {
            if (!isActivePlay || !float.IsFinite(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            _totalSeconds += deltaTime;
        }

        internal static bool IsValid(double seconds)
        {
            return double.IsFinite(seconds) && seconds >= 0d;
        }

        internal static bool ShouldCount(
            GameState state,
            bool isDebugging,
            bool hasActiveScene,
            bool isInInitView,
            bool isMainMenuOpen,
            bool isWorldMapVisible,
            bool isRestoring,
            bool hasActiveMiniGame,
            bool isWorldClockPaused)
        {
            if (isDebugging ||
                !hasActiveScene ||
                isInInitView ||
                isMainMenuOpen ||
                isWorldMapVisible ||
                isRestoring)
            {
                return false;
            }

            // Overlay minigames hosted by MiniGameHost enter GameState.UI and pause the world clock
            // solely to freeze scene scripts while the player is actively playing the minigame.
            if (hasActiveMiniGame)
            {
                return state == GameState.UI;
            }

            if (isWorldClockPaused)
            {
                return false;
            }

            return state is GameState.Gameplay or GameState.Cutscene or GameState.Combat;
        }

        internal static string Format(double seconds, bool includeSeconds = true)
        {
            if (!IsValid(seconds))
            {
                seconds = 0d;
            }

            long totalSeconds = seconds >= long.MaxValue ? long.MaxValue : (long)Math.Floor(seconds);
            long hours = totalSeconds / 3600L;
            int minutes = (int)((totalSeconds / 60L) % 60L);
            if (!includeSeconds)
                return $"{hours:00}:{minutes:00}";
            int remainingSeconds = (int)(totalSeconds % 60L);
            return $"{hours:00}:{minutes:00}:{remainingSeconds:00}";
        }
    }
}
