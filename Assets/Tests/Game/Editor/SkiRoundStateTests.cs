// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using MiniGames;
    using NUnit.Framework;

    public sealed class SkiRoundStateTests
    {
        [TestCase(59f)]
        [TestCase(1f)]
        [TestCase(118f)]
        public void InstructionAndResultAdmissionUseSeparateUnscaledStrictSixHundredMillisecondWaits(float duration)
        {
            var state = new SkiRoundState(duration);
            Assert.That(state.Mode, Is.EqualTo(SkiRoundMode.Instructions));
            Assert.That(state.Seconds, Is.EqualTo(59));
            Assert.That(state.Start(), Is.False);
            state.Tick(0); // The original Wait first samples its wall-clock origin.
            state.Tick(615f / 1024); // 600.5859375ms lies inside integer-ms bin600.
            Assert.That(state.CanAcceptModal, Is.False);
            Assert.That(state.Start(), Is.False);
            state.Tick(1f / 1024); // Total601.5625ms; not a float boundary approximation to600.
            Assert.That(state.CanAcceptModal, Is.True);
            Assert.That(state.Start(), Is.True);
            Assert.That(state.CanAcceptModal, Is.False);
            Assert.That(state.Seconds, Is.EqualTo(59));
            Assert.That(state.Start(), Is.False);

            state.Tick(408f / 1024); // Align the unscaled UI clock to exactly1s. First Running sample only arms.
            Assert.That(state.Seconds, Is.EqualTo(59), "Duration scales only the running timer, not modal admission.");
            Assert.That(state.Finish(true), Is.True);
            state.Tick(3);
            Assert.That(state.ShowResult(true), Is.True);
            Assert.That(state.CanAcceptModal, Is.False, "Intro eligibility must not leak into the result dialog.");
            state.Tick(0);
            state.Tick(615f / 1024);
            Assert.That(state.CanAcceptModal, Is.False);
            state.Tick(1f / 1024);
            Assert.That(state.CanAcceptModal, Is.True);
            Assert.That(state.Mode, Is.EqualTo(SkiRoundMode.Result));
        }

        [Test]
        public void FiftyNineStrictAcceptedTicksReachZeroWithoutAnEarlyTimeoutOrNegativeSecond()
        {
            SkiRoundState state = Running();
            Assert.That(state.Seconds, Is.EqualTo(59));
            for (int accepted = 1; accepted <= 59; accepted++)
            {
                state.Tick(0); // A fresh call rearms after the previous Wait returned true.
                state.Tick(1);
                Assert.That(state.Seconds, Is.EqualTo(60 - accepted), "Exactly1000ms is not a timer tick.");
                state.Tick(1f / 512);
                Assert.That(state.Seconds, Is.EqualTo(59 - accepted));
            }
            Assert.That(state.Mode, Is.EqualTo(SkiRoundMode.Running), "The primitive exposes zero; the Session owns timeout Finish.");
            state.Tick(100);
            Assert.That(state.Seconds, Is.Zero);
            Assert.That(state.Finish(true), Is.True);
            Assert.That(state.Success, Is.False, "DispResult rejects a route-win signal at zero seconds.");
            Assert.That(state.Score, Is.Zero);
        }

        [Test]
        public void LongCallbacksDropOvershootAndRequireANewSampleBeforeTheNextTick()
        {
            SkiRoundState state = Running();
            state.Tick(20);
            Assert.That(state.Seconds, Is.EqualTo(59), "Even a long first callback only establishes the timer origin.");
            state.Tick(20);
            Assert.That(state.Seconds, Is.EqualTo(58), "One Wait call cannot catch up twenty elapsed seconds.");
            state.Tick(20);
            Assert.That(state.Seconds, Is.EqualTo(58), "The first call after acceptance rearms at its new time.");
            state.Tick(1);
            Assert.That(state.Seconds, Is.EqualTo(58));
            state.Tick(1f / 512);
            Assert.That(state.Seconds, Is.EqualTo(57));
        }

        [TestCase(59f, 1f, 1f / 512)]
        [TestCase(1f, 1f / 64, 1f / 64)]
        [TestCase(118f, 2f, 1f / 256)]
        public void DurationScalesTheRunningClockWhileItsDisplayStillStartsAtFiftyNine(float duration, float notYet, float crosses)
        {
            var state = new SkiRoundState(duration);
            ArmAndStart(state);
            Assert.That(state.Seconds, Is.EqualTo(59));
            state.Tick(0);
            state.Tick(notYet);
            Assert.That(state.Seconds, Is.EqualTo(59));
            state.Tick(crosses);
            Assert.That(state.Seconds, Is.EqualTo(58));
        }

        [Test]
        public void SnowballWarningBeginsWithAAndUsesStrictOneHundredSixtyMillisecondsWithoutCatchup()
        {
            SkiRoundState state = Running();
            Assert.That(state.WarningVisible, Is.False);
            state.NotifySnowball();
            Assert.That(state.WarningVisible, Is.True);
            Assert.That(state.WarningFrame, Is.Zero);
            state.Tick(0);
            state.Tick(.125f);
            state.NotifySnowball(); // Repeated collision does not rearm or restart an already displayed warning.
            state.Tick(9f / 256); // 160.15625ms, so integer elapsed remains160.
            Assert.That(state.WarningFrame, Is.Zero);
            state.Tick(1f / 1024);
            Assert.That(state.WarningFrame, Is.EqualTo(1));
            state.Tick(5);
            Assert.That(state.WarningFrame, Is.EqualTo(1), "The next call rearms instead of using old overshoot.");
            state.Tick(5);
            Assert.That(state.WarningFrame, Is.Zero, "Five seconds still causes only one A/B toggle.");
            Assert.That(state.Finish(false), Is.True);
            Assert.That(state.WarningVisible, Is.False);
            state.NotifySnowball();
            state.Tick(5);
            Assert.That(state.WarningVisible, Is.False);
        }

        [TestCase(59f, .3f)]
        [TestCase(1f, .3f)]
        [TestCase(118f, .3f)]
        [TestCase(59f, 0f)]
        [TestCase(59f, 100f)]
        public void SnowballReleaseUsesItsOwnStrictUnscaledDelayAndNeverStartsAfterFinish(float duration, float delaySeconds)
        {
            // The .3 cases exercise the constructor's actual native default, not a duplicate explicit argument.
            var state = delaySeconds == 0 || delaySeconds == 100
                ? new SkiRoundState(duration, delaySeconds)
                : new SkiRoundState(duration);
            ArmAndStart(state);
            state.Tick(200);
            Assert.That(state.BallReleased, Is.False, "Elapsed run time before the warning must not release a snowball.");
            state.NotifySnowball();
            state.Tick(200);
            Assert.That(state.BallReleased, Is.False, "The first Wait sample arms now, even after a long callback.");
            state.Tick(0);
            Assert.That(state.BallReleased, Is.False);
            if (delaySeconds == 0)
            {
                state.Tick(1f / 2048); // .48828125ms: integer elapsed still0, despite a positive delta.
                Assert.That(state.BallReleased, Is.False);
                state.NotifySnowball();
                state.Tick(1f / 1024); // Total1.46484375ms: strict >0 now succeeds.
            }
            else if (delaySeconds == 100)
            {
                state.Tick(50);
                Assert.That(state.BallReleased, Is.False);
                state.NotifySnowball();
                state.Tick(50);
                Assert.That(state.BallReleased, Is.False, "Exactly100000 unscaled milliseconds must still wait.");
                state.Tick(1f / 512);
            }
            else
            {
                state.Tick(307f / 1024); // 299.8046875ms.
                Assert.That(state.BallReleased, Is.False);
                state.NotifySnowball(); // Do not restart an existing warning or its original300ms clock.
                state.Tick(1f / 1024); // Total300.78125ms, so integer elapsed is exactly300.
                Assert.That(state.BallReleased, Is.False);
                state.Tick(1f / 1024); // Total301.7578125ms crosses the strict native Wait300.
            }
            Assert.That(state.BallReleased, Is.True);
            state.NotifySnowball();
            state.Tick(0);
            Assert.That(state.BallReleased, Is.True, "The one-shot release does not become another armed delay.");

            var interrupted = new SkiRoundState(duration, delaySeconds);
            ArmAndStart(interrupted);
            interrupted.NotifySnowball();
            interrupted.Tick(0);
            Assert.That(interrupted.BallReleased, Is.False);
            Assert.That(interrupted.Finish(false), Is.True);
            interrupted.Tick(200);
            Assert.That(interrupted.BallReleased, Is.False, "A pending warning cannot create a new ball during finishing.");
            Assert.That(interrupted.ShowResult(true), Is.True);
            interrupted.NotifySnowball();
            interrupted.Tick(200);
            Assert.That(interrupted.BallReleased, Is.False, "Result and late notifications cannot create it either.");
        }

        [Test]
        public void EntryFadeSkipsOnlyItsFirstEffectUpdateAndDoesNotRunTheInstructionTimer()
        {
            var state = new SkiRoundState();
            Assert.That(state.EntryFadeAlpha, Is.EqualTo(1));
            state.Tick(2.5f);
            Assert.That(state.EntryFadeAlpha, Is.EqualTo(1), "ScreenFadeIn alone overrides Update to skip the first call.");
            state.Tick(1.25f);
            Assert.That(state.EntryFadeAlpha, Is.EqualTo(.5f).Within(.000001f));
            state.Tick(1.25f);
            Assert.That(state.EntryFadeAlpha, Is.Zero);
            state.Tick(100);
            Assert.That(state.EntryFadeAlpha, Is.Zero);
            Assert.That(state.Seconds, Is.EqualTo(59));
            Assert.That(state.Mode, Is.EqualTo(SkiRoundMode.Instructions));
        }

        [Test]
        public void ExitFadeIntegratesItsFirstCallbackAndResultRequiresBothStrictCompletionAndStopped()
        {
            SkiRoundState state = Running();
            Assert.That(state.ShowResult(true), Is.False);
            Assert.That(state.Finish(true), Is.True);
            Assert.That(state.ExitFadeAlpha, Is.Zero);
            Assert.That(state.ShowResult(true), Is.False);
            state.Tick(.5f);
            Assert.That(state.ExitFadeAlpha, Is.EqualTo(.2f).Within(.000001f), "ScreenFadeOut inherits the non-skipping ScreenEffect.Update.");
            state.Tick(2);
            Assert.That(state.ExitFadeAlpha, Is.EqualTo(1));
            Assert.That(state.ExitFadeComplete, Is.False, "Opaque at exact2.5s does not yet end IsWaiting.");
            Assert.That(state.ShowResult(true), Is.False);
            state.Tick(1f / 64);
            Assert.That(state.ExitFadeComplete, Is.True);
            Assert.That(state.ShowResult(false), Is.False, "Fade completion cannot replace actual slider stop admission.");
            Assert.That(state.ShowResult(true), Is.True);
            Assert.That(state.Mode, Is.EqualTo(SkiRoundMode.Result));
            Assert.That(state.ShowResult(true), Is.False);
        }

        [Test]
        public void CollectionPreservesEncounterOrderAndOnlyAcceptsTheThreeUniqueNativeItemsWhileRunning()
        {
            var state = new SkiRoundState();
            Assert.That(state.Collect(6019), Is.False);
            state.NotifySnowball();
            Assert.That(state.WarningVisible, Is.False);
            ArmAndStart(state);
            Assert.That(state.Collect(6029), Is.True);
            Assert.That(state.Collect(6029), Is.False);
            Assert.That(state.Collect(0), Is.False);
            Assert.That(state.Collect(6301), Is.False, "Appraisal rewards must not become Ski pickups.");
            Assert.That(state.Collect(6017), Is.True);
            Assert.That(state.Collect(6019), Is.True);
            Assert.That(state.Collect(6017), Is.False);
            CollectionAssert.AreEqual(new[] { 6029, 6017, 6019 }, state.Collected);
            Assert.That(state.Finish(true), Is.True);
            Assert.That(state.Collect(6019), Is.False);
            state.Tick(3);
            Assert.That(state.ShowResult(true), Is.True);
            Assert.That(state.Collect(6017), Is.False);
            Assert.That(state.Finish(false), Is.False);
            CollectionAssert.AreEqual(new[] { 6029, 6017, 6019 }, state.Collected);
            Assert.That(state.Success, Is.True);
            Assert.That(state.Score, Is.EqualTo(2070)); // Native59*30 + three distinct pickups*100.
        }

        [TestCase(0, 0, 1770)]
        [TestCase(10, 1, 1570)]
        [TestCase(7, 3, 1860)]
        [TestCase(58, 2, 230)]
        public void SuccessfulScoreMatchesIndependentTimeAndPickupVectors(int elapsedTicks, int pickups, int expectedScore)
        {
            SkiRoundState state = Running();
            ConsumeSeconds(state, elapsedTicks);
            int[] ids = { 6029, 6017, 6019 };
            for (int index = 0; index < pickups; index++)
                Assert.That(state.Collect(ids[index]), Is.True);
            Assert.That(state.Score, Is.Zero, "An unfinished run is not already a rewarded success.");
            Assert.That(state.Finish(true), Is.True);
            Assert.That(state.Success, Is.True);
            Assert.That(state.Score, Is.EqualTo(expectedScore));
            Assert.That(state.Finish(false), Is.False);
            Assert.That(state.Score, Is.EqualTo(expectedScore));
            int seconds = state.Seconds;
            state.Tick(20);
            Assert.That(state.Seconds, Is.EqualTo(seconds), "Finishing no longer decrements the frozen result timer.");
            Assert.That(state.Score, Is.EqualTo(expectedScore));
        }

        [TestCase(0, false)]
        [TestCase(59, true)]
        public void ExplicitFailureOrZeroTimeScoresZeroEvenWithAllPickups(int elapsedTicks, bool requestedSuccess)
        {
            SkiRoundState state = Running();
            Assert.That(state.Collect(6019), Is.True);
            Assert.That(state.Collect(6029), Is.True);
            Assert.That(state.Collect(6017), Is.True);
            ConsumeSeconds(state, elapsedTicks);
            Assert.That(state.Finish(requestedSuccess), Is.True);
            Assert.That(state.Success, Is.False);
            Assert.That(state.Score, Is.Zero);
            Assert.That(state.Finish(true), Is.False);
            Assert.That(state.Start(), Is.False);
        }

        [Test]
        public void CancellingInstructionsCannotInventSuccessOrAcceptLateModeInvalidCalls()
        {
            var state = new SkiRoundState();
            Assert.That(state.Finish(true), Is.True, "The primitive accepts cancellation before a run, but never marks it successful.");
            Assert.That(state.Success, Is.False);
            Assert.That(state.Score, Is.Zero);
            Assert.That(state.Start(), Is.False);
            Assert.That(state.Finish(true), Is.False);
            Assert.That(state.Collect(6019), Is.False);
            state.NotifySnowball();
            Assert.That(state.WarningVisible, Is.False);
            state.Tick(3);
            Assert.That(state.ShowResult(true), Is.True);
            Assert.That(state.Start(), Is.False);
            Assert.That(state.Finish(true), Is.False);
            Assert.That(state.ShowResult(true), Is.False);
        }

        [Test]
        public void CollectedMessagesKeepTheirOwnNativeHoldAndFadeAndDuplicateContactCannotRestartThem()
        {
            SkiRoundState state = Running();
            Assert.That(state.Collect(6019), Is.True);
            Assert.That(state.CollectionAlpha(0), Is.EqualTo(1));
            state.Tick(1.5f);
            Assert.That(state.CollectionAlpha(0), Is.EqualTo(1));
            state.Tick(1.25f);
            Assert.That(state.CollectionAlpha(0), Is.EqualTo(127f / 255), "Native HeadMsg quantizes the halfway fade to BYTE127.");
            Assert.That(state.Collect(6029), Is.True);
            Assert.That(state.Collect(6019), Is.False);
            Assert.That(state.CollectionAlpha(0), Is.EqualTo(127f / 255), "Duplicate overlap must not reset the original toast clock.");
            Assert.That(state.CollectionAlpha(1), Is.EqualTo(1));
            state.Tick(1.25f);
            Assert.That(state.CollectionAlpha(0), Is.Zero, "The original type1 message ends at four seconds.");
            Assert.That(state.CollectionAlpha(1), Is.EqualTo(1));
            state.Tick(2.75f);
            Assert.That(state.CollectionAlpha(1), Is.Zero);
        }

        [Test]
        public void SeparateEffectPhaseLeavesSliderResultCheckBeforeTheCurrentFramesFadeUpdate()
        {
            SkiRoundState state = Running();
            state.Tick(0, advanceEffects: false);
            Assert.That(state.Finish(true), Is.True);
            state.Tick(3, advanceEffects: false);
            Assert.That(state.ExitFadeAlpha, Is.Zero, "The Ski UI clock is not the later screen-effect phase.");
            Assert.That(state.ShowResult(true), Is.False);
            state.TickEffects(2.5f);
            Assert.That(state.ExitFadeAlpha, Is.EqualTo(1));
            Assert.That(state.ShowResult(true), Is.False, "An opaque fade at exactly2.5 seconds is still active.");
            state.TickEffects(1f / 512);
            Assert.That(state.ExitFadeComplete, Is.True);
            Assert.That(state.Mode, Is.EqualTo(SkiRoundMode.Finishing), "The screen effect cannot run a second slider check in this callback.");
            Assert.That(state.ShowResult(true), Is.True);
            Assert.That(state.CanAcceptModal, Is.False);
        }

        [TestCase(59f)]
        [TestCase(118f)]
        public void ACoastingTimeoutOwnerCanContinueItsPendingBallWithoutRestoringTheWarning(float duration)
        {
            var state = new SkiRoundState(duration);
            state.Tick(0);
            state.Tick(.625f);
            Assert.That(state.Start(), Is.True);
            state.NotifySnowball();
            state.Tick(0);
            Assert.That(state.BallReleased, Is.False);
            Assert.That(state.Finish(false), Is.True);
            Assert.That(state.WarningVisible, Is.False);
            state.Tick(.5f, advanceEffects: false, advancePendingBall: true);
            Assert.That(state.BallReleased, Is.True, "Native timeout leaves the slider active after GameOver, so its independent300ms wait can still release.");
            Assert.That(state.WarningVisible, Is.False);
            Assert.That(state.Mode, Is.EqualTo(SkiRoundMode.Finishing));
            Assert.That(state.ExitFadeAlpha, Is.Zero, "The explicit delay continuation cannot also run the later screen-effect phase.");
        }

        private static SkiRoundState Running()
        {
            var state = new SkiRoundState();
            ArmAndStart(state);
            return state;
        }

        private static void ArmAndStart(SkiRoundState state)
        {
            state.Tick(0);
            state.Tick(.625f); // Unscaled integer625ms, safely beyond the native600ms modal wait.
            Assert.That(state.Start(), Is.True);
        }

        private static void ConsumeSeconds(SkiRoundState state, int count)
        {
            for (int tick = 0; tick < count; tick++)
            {
                state.Tick(0);
                state.Tick(65f / 64); // One native Wait acceptance per deliberately separate rearm/sample pair.
            }
        }
    }
}
#endif
