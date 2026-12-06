// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;

    public sealed class SkiSessionRecoveryTests
    {
        private const float NativeRate = 46.68f;
        private const float BaseSpeed = 10.86f * NativeRate / 20f;
        private const float MaximumSpeed = 28.86f * NativeRate / 20f;

        [Test]
        public void PostTumbleSpeedRecoveryMatchesNativeRateAcrossThirtyToTwoFortyFps()
        {
            float expectedOneSecond = .12f * NativeRate * NativeRate / 20f;
            int[] rates = { 30, 60, 120, 240 };

            foreach (int fps in rates)
            {
                float speed = 0f;
                float step = 1f / fps;
                for (int frame = 0; frame < fps; frame++)
                    speed = SkiSession.RecoverSpeed(speed, BaseSpeed, step);
                Assert.That(speed, Is.EqualTo(expectedOneSecond).Within(.001f), $"One-second recovery at {fps} FPS");

                for (int frame = 0; frame < fps; frame++)
                    speed = SkiSession.RecoverSpeed(speed, BaseSpeed, step);
                Assert.That(speed, Is.EqualTo(BaseSpeed).Within(.0001f), $"Full recovery after two seconds at {fps} FPS");
            }
        }

        [Test]
        public void SingleNativeTickMatchesNativeIncrementAndZeroOrBoostedSpeedArePreserved()
        {
            float singleNativeStep = SkiSession.RecoverSpeed(0f, BaseSpeed, 1f / NativeRate);
            Assert.That(singleNativeStep, Is.EqualTo(.12f * NativeRate / 20f).Within(.00001f));
            Assert.That(SkiSession.RecoverSpeed(0f, BaseSpeed, 0f), Is.Zero);
            Assert.That(SkiSession.RecoverSpeed(MaximumSpeed, BaseSpeed, .5f), Is.EqualTo(MaximumSpeed),
                "Recovery must never clamp down an accelerated speed above BaseSpeed.");
            Assert.Throws<ArgumentOutOfRangeException>(() => SkiSession.RecoverSpeed(0f, BaseSpeed, -.01f));
            Assert.Throws<ArgumentOutOfRangeException>(() => SkiSession.RecoverSpeed(0f, BaseSpeed, float.NaN));
        }
    }
}
#endif
