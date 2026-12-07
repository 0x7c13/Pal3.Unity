// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MiniGameDriverClampsLiveSpikesPausesAndClearsHeldDirectionWithoutClampingManualAdvance()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();

            // 1. Live Ski session: spike clamping and pause/resume zeroing prevent teleporting.
            MiniGameScreen skiScreen = Pal3MiniGameSoundsOpen(true, 412);
            try
            {
                yield return Pal3MiniGameSoundsReady(skiScreen);
                yield return SkiNativeBegin(skiScreen);
                SkiSession ski = SkiNativeSession(skiScreen);
                var driver = skiScreen.Canvas.GetComponent<MiniGameDriver>();
                Assert.That(driver, Is.Not.Null);

                float startDistance = (float)Field(ski, "_distance");
                int startSeconds = ski.State.Seconds;

                // 15-second live hitch must clamp to <= 0.1s (single callback) instead of teleporting to finish.
                yield return null;
                driver.Pump(15f, Time.maximumDeltaTime);
                float afterSpike = (float)Field(ski, "_distance");
                Assert.That(ski.State.Mode, Is.EqualTo(SkiRoundMode.Running));
                Assert.That(afterSpike - startDistance, Is.GreaterThan(0f).And.LessThan(5f));
                Assert.That(ski.State.Seconds, Is.EqualTo(startSeconds));

                // Pause stops advancing; first resumed frame delivers 0f even after a multi-second suspend.
                driver.OnApplicationPause(true);
                yield return null;
                driver.Pump(10f, Time.maximumDeltaTime);
                Assert.That((float)Field(ski, "_distance"), Is.EqualTo(afterSpike));

                driver.OnApplicationPause(false);
                yield return null;
                driver.Pump(12f, Time.maximumDeltaTime);
                Assert.That((float)Field(ski, "_distance"), Is.EqualTo(afterSpike),
                    "First resumed frame must inject 0f delta.");

                // Subsequent live frame advances normally.
                yield return null;
                driver.Pump(0.05f, Time.maximumDeltaTime);
                Assert.That((float)Field(ski, "_distance"), Is.GreaterThan(afterSpike));

                // Direct deterministic Advance remains unclamped for tests.
                float beforeManual = (float)Field(ski, "_distance");
                yield return Pal3MiniGameSoundsFrame(skiScreen, 1.5f);
                Assert.That((float)Field(ski, "_distance") - beforeManual, Is.GreaterThan(10f),
                    "MiniGameScreen.Advance must stay unclamped for deterministic tests.");
            }
            finally
            {
                skiScreen.Dispose();
            }

            // 2. Real MiniGameScreen with DirectionButton: OnApplicationPause(true) clears held direction.
            MiniGameScreen appraisalScreen = Pal3MiniGameSoundsOpen(false, 412);
            try
            {
                yield return Pal3MiniGameSoundsReady(appraisalScreen);
                AppraisalNativeView(appraisalScreen).StudyTargets[0].onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(appraisalScreen);
                Assert.That(AppraisalNativeSession(appraisalScreen).State.StudyZoomed, Is.True);
                var driver = appraisalScreen.Canvas.GetComponent<MiniGameDriver>();
                MiniGamePointer hold = appraisalScreen.Root.GetComponentsInChildren<MiniGamePointer>(true)
                    .First(pointer => pointer.Released != null && pointer.gameObject.activeInHierarchy);
                hold.Pressed?.Invoke(Vector2.zero);
                Assert.That(appraisalScreen.Direction.sqrMagnitude, Is.GreaterThan(0.1f));

                driver.OnApplicationPause(true);
                Assert.That(appraisalScreen.Direction, Is.EqualTo(Vector2.zero),
                    "Application pause must clear held UI direction input.");
            }
            finally
            {
                appraisalScreen.Dispose();
            }
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MiniGameDriverClampsLiveSpikesPausesAndClearsHeldDirectionWithoutClampingManualAdvance()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();

            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            MiniGameScreen screen = GhostScreen(round);
            var driver = screen.Canvas.GetComponent<MiniGameDriver>();
            Assert.That(driver, Is.Not.Null);

            // Hold actual UI DirectionButton ("↑") and verify pause clears _heldDirection.
            Button upButton = screen.Root.GetComponentsInChildren<Button>(true).Single(button => button.name == "↑");
            MiniGamePointer upHold = upButton.GetComponent<MiniGamePointer>();
            upHold.Pressed?.Invoke(Vector2.zero);
            Assert.That(screen.Direction, Is.EqualTo(Vector2.up));

            GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
            float beforePauseTime = (float)Field(round, "_time");

            // Pause clears held direction and stops advancing timer even on multi-second pumps.
            driver.OnApplicationPause(true);
            Assert.That(screen.Direction, Is.EqualTo(Vector2.zero),
                "Application pause must clear held UI direction input.");
            yield return null;
            driver.Pump(10f, Time.maximumDeltaTime);
            Assert.That((float)Field(round, "_time"), Is.EqualTo(beforePauseTime));

            // Resume zeros the first frame even with a 12-second unscaledDeltaTime spike.
            driver.OnApplicationPause(false);
            yield return null;
            driver.Pump(12f, Time.maximumDeltaTime);
            Assert.That((float)Field(round, "_time"), Is.EqualTo(beforePauseTime),
                "First resumed frame must deliver 0f delta.");

            // Next live frame clamps a 10-second hitch to <= 0.1s (single callback).
            yield return null;
            driver.Pump(10f, Time.maximumDeltaTime);
            float expectedClamped = Mathf.Min(Time.maximumDeltaTime, MiniGameDriver.MaxLiveStepSeconds);
            Assert.That(beforePauseTime - (float)Field(round, "_time"), Is.EqualTo(expectedClamped).Within(1e-4f));

            // Direct deterministic MiniGameScreen.Advance stays unclamped.
            float beforeManual = (float)Field(round, "_time");
            yield return TitleGhostFrame(round, 2.5f);
            Assert.That(beforeManual - (float)Field(round, "_time"), Is.EqualTo(2.5f).Within(1e-4f),
                "MiniGameScreen.Advance must stay unclamped for deterministic tests.");
            AssertQaAudioMuted();
        }
#endif
    }
}
