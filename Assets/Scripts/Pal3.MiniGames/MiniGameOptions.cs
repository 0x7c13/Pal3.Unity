// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGames
{
    using System;

    public enum MiniGameKind
    {
        Appraisal, Fly, Encamp, Ski, Sailing, GhostHunt
    }

    [Serializable]
    public sealed class MiniGameOptions
    {
        public bool UseFixedSeed;
        public int Seed = 12345;
        public float AppraisalSeconds = 60;
        public float FlySpeedScale = 1;
        public float EncampSpeedScale = 1;
        public float SkiSeconds = 59;
        public float SkiSpeedScale = 1;
        public float SkiBallSpeedScale = 1;
        public float SkiBallDelay = .3f;
        public float SailingSpeedScale = 1;
        public int SailingHealth = 1000;
        public int SailingStart;
        public int EncampDirection;
        public int GhostStartingLevel = -1;
        public float GhostTimeScale = 1;
        public int GhostPlayerHealth = 100;
        public int GhostBossHealth = 360;

        public MiniGameOptions Copy() => (MiniGameOptions)MemberwiseClone();

        public void Validate()
        {
            foreach (float value in new[] { AppraisalSeconds, FlySpeedScale, EncampSpeedScale, SkiSeconds,
                SkiSpeedScale, SkiBallSpeedScale, SailingSpeedScale, GhostTimeScale })
                if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0 || value > 10000)
                    throw new ArgumentOutOfRangeException(nameof(value), "Timings and speed scales must be finite and positive.");
            if (!float.IsFinite(SkiBallDelay) || SkiBallDelay < 0 || SailingHealth <= 0 ||
                GhostPlayerHealth <= 0 || GhostBossHealth <= 0 || SailingStart is < 0 or > 1 ||
                GhostStartingLevel is < -1 or > 4 || EncampDirection is < 0 or > 3)
                throw new ArgumentOutOfRangeException(nameof(MiniGameOptions));
        }
    }

    public sealed class MiniGameRandom
    {
        private readonly Random _random;

        public MiniGameRandom(int seed) => _random = new Random(seed);

        public float Value => (float)_random.NextDouble();

        public int Range(int minimum, int maximum) => _random.Next(minimum, maximum);

        public float Range(float minimum, float maximum) => minimum + (maximum - minimum) * Value;
    }
}
