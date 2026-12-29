// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Services
{
    using System;

    /// <summary>
    /// Tracks the time since the game started and the delta time between frames.
    /// </summary>
    public sealed class GameTimeProvider : IGameTimeProvider
    {
        public static GameTimeProvider Instance
        {
            get { return _instance ??= new GameTimeProvider(); }
        }

        private static GameTimeProvider _instance; // Singleton

        private GameTimeProvider() { } // Hide constructor, use Instance instead.

        public double TimeSinceStartup { get; private set; }

        public double UnscaledTimeSinceStartup
        {
            get; private set;
        }

        public double RealTimeSinceStartup => DateTime.UtcNow.Subtract(_startTimeUtc).TotalSeconds;

        public Func<bool> PauseRequested
        {
            get; set;
        }

        public bool IsPaused => PauseRequested?.Invoke() == true;

        public float DeltaTime => IsPaused ? 0f : _deltaTime;

        private float _deltaTime;

        private readonly DateTime _startTimeUtc = DateTime.UtcNow;

        public void Tick(float deltaTime) => Tick(deltaTime, deltaTime);

        public void Tick(float deltaTime, float unscaledDeltaTime)
        {
            if (IsPaused)
            {
                _deltaTime = 0f;
                return;
            }

            _deltaTime = deltaTime;
            TimeSinceStartup += deltaTime;
            UnscaledTimeSinceStartup += unscaledDeltaTime;
        }
    }
}
