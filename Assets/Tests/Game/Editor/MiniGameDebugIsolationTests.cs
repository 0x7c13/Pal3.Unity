// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class MiniGameDebugIsolationTests
    {
        [Test]
        public void MiniGameDriverExternalPauseClearsHeldInputDropsResumeFrameAndPreservesClamping()
        {
            var host = new GameObject("MiniGameDriverExternalPauseTest");
            try
            {
                var driver = host.AddComponent<MiniGameDriver>();
                var deltas = new List<float>();
                int pauseNotifications = 0;
                int resumeSteps = 0;
                bool debugging = false;
                driver.IsExternallyPaused = () => debugging;
                driver.Step = deltas.Add;
                driver.ResumeStep = () => resumeSteps++;
                driver.Paused = () => pauseNotifications++;

                driver.Pump(0.02f, 0.33333334f);
                Assert.That(deltas, Is.EqualTo(new[] { 0.02f }).Within(1e-6f));
                Assert.That(pauseNotifications, Is.Zero);
                Assert.That(resumeSteps, Is.Zero);

                // Entering external pause clears held input once and stops live steps.
                debugging = true;
                driver.Pump(0.05f, 0.33333334f);
                driver.Pump(10f, 0.33333334f);
                Assert.That(pauseNotifications, Is.EqualTo(1));
                Assert.That(deltas.Count, Is.EqualTo(1));
                Assert.That(resumeSteps, Is.Zero);

                // First frame after leaving external pause invokes ResumeStep (0f, suppressed input)
                // instead of forwarding stale device edges or a multi-second delta spike.
                debugging = false;
                driver.Pump(12f, 0.33333334f);
                Assert.That(resumeSteps, Is.EqualTo(1));
                Assert.That(deltas.Count, Is.EqualTo(1));

                // Subsequent frames resume normal clamped single-callback delivery.
                driver.Pump(0.025f, 0.33333334f);
                driver.Pump(5f, 0.33333334f);
                Assert.That(deltas, Is.EqualTo(new[] { 0.02f, 0.025f, 0.1f }).Within(1e-6f));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

    }
}
