// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using MiniGames;
    using NUnit.Framework;

    public sealed class AppraisalStateTests
    {
        [Test]
        public void StudyOverviewRequiresZoomAndBeginsWithSelectedItemThree()
        {
            int draws = 0;
            var state = new AppraisalState(60, () =>
            {
                draws++;
                return 1;
            });
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study));
            Assert.That(state.StudyZoomed, Is.False);
            Assert.That(state.Begin(), Is.False);
            Assert.That(state.SelectStudy(3), Is.True);
            Assert.That(state.StudyItem, Is.EqualTo(3));
            Assert.That(state.StudyZoomed, Is.True);
            Assert.That(draws, Is.Zero, "Browsing must not draw a comparison answer.");
            Assert.That(state.CloseStudyZoom(), Is.True);
            Assert.That(state.Begin(), Is.False, "The overview is not a hidden one-click start.");
            Assert.That(state.CloseStudyZoom(), Is.False);
            Assert.That(state.SelectStudy(3), Is.True);
            Assert.That(state.Begin(), Is.True);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
            Assert.That(state.CurrentItem, Is.EqualTo(3), "ReceiveApprFromExhibit carries the selected exhibit into comparison.");
            Assert.That(state.CorrectSide, Is.EqualTo(1));
            Assert.That(draws, Is.EqualTo(1));
            Assert.That(state.SelectedSide, Is.EqualTo(-1));
            Assert.That(state.Begin(), Is.False);
            Assert.That(state.SelectStudy(0), Is.False);
            Assert.That(state.CompletedMask, Is.Zero);
            Assert.That(state.SuccessfulMask, Is.Zero);
        }

        [Test]
        public void RepeatedSelectionOfTheCurrentExhibitDoesNotRedrawItsAnswer()
        {
            int draws = 0;
            var state = new AppraisalState(60, () => draws++ % 2);
            Assert.That(state.SelectStudy(2), Is.True);
            Assert.That(state.Begin(), Is.True);
            Assert.That(state.SelectQueue(2), Is.False);
            Assert.That(state.CorrectSide, Is.Zero);
            Assert.That(draws, Is.EqualTo(1));
            Assert.That(state.SelectQueue(3), Is.True);
            Assert.That(state.CorrectSide, Is.EqualTo(1));
        }

        [Test]
        public void QueueSelectionAndAnswerToggleLockJudgementUntilConfirmThenAcknowledgementSkipsCompletedItems()
        {
            AppraisalState state = BeginComparison(3);
            Assert.That(state.Confirm(), Is.False);
            Assert.That(state.SelectQueue(1), Is.True);
            Assert.That(state.CurrentItem, Is.EqualTo(1));
            Assert.That(state.SelectSide(0), Is.True);
            Assert.That(state.SelectedSide, Is.Zero);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
            Assert.That(state.CompletedMask, Is.Zero, "Selecting an answer does not judge it.");
            Assert.That(state.SelectQueue(4), Is.False);
            Assert.That(state.CurrentItem, Is.EqualTo(1));
            Assert.That(state.SelectSide(0), Is.True);
            Assert.That(state.SelectedSide, Is.EqualTo(-1), "Clicking the same result button pops it.");
            Assert.That(state.Confirm(), Is.False);
            Assert.That(state.SelectQueue(4), Is.True);
            Assert.That(state.SelectSide(0), Is.True);
            Assert.That(state.Confirm(), Is.True);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.CorrectAcknowledgement));
            Assert.That(state.CompletedMask, Is.Zero);
            Assert.That(state.SuccessfulMask, Is.Zero);
            Assert.That(state.SelectQueue(2), Is.False);
            Assert.That(state.Confirm(), Is.False);
            Assert.That(state.Acknowledge(), Is.True);
            Assert.That(state.CompletedMask, Is.EqualTo(16));
            Assert.That(state.SuccessfulMask, Is.EqualTo(16));
            Assert.That(state.CurrentItem, Is.Zero, "After item4 the original order wraps to0.");
            Assert.That(state.Acknowledge(), Is.False);
            Assert.That(state.SelectQueue(4), Is.False);
            Assert.That(state.SelectQueue(3), Is.True);
            CommitCorrectAnswer(state);
            Assert.That(state.CurrentItem, Is.Zero, "The cyclic successor skips already-completed4.");
            CommitCorrectAnswer(state);
            Assert.That(state.CurrentItem, Is.EqualTo(1));
            Assert.That(state.SelectQueue(2), Is.True);
            CommitCorrectAnswer(state);
            Assert.That(state.CurrentItem, Is.EqualTo(1), "After2 the search skips3,4,0 and finds unfinished1.");
            Assert.That(state.CompletedMask, Is.EqualTo(29));
            Assert.That(state.SuccessfulMask, Is.EqualTo(29));
            Assert.That(state.IsCompleted(1), Is.False);
            Assert.That(state.Success, Is.False);
        }

        [Test]
        public void ThreeMagnifierSlotsSpendOnlyOnAChosenModelAndRecoverNeverRefundsOrReusesThem()
        {
            AppraisalState state = BeginComparison();
            Assert.That(state.SelectSide(0), Is.True);
            Assert.That(state.ArmMagnifier(2), Is.True);
            Assert.That(state.MagnifiersRemaining, Is.EqualTo(3));
            Assert.That(state.UsedMagnifierMask, Is.Zero);
            Assert.That(state.SelectSide(1), Is.True);
            Assert.That(state.SelectedSide, Is.EqualTo(-1), "Native result buttons pop both answers while carrying a magnifier.");
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.MagnifierArmed));
            Assert.That(state.ArmedMagnifier, Is.EqualTo(2));
            Assert.That(state.Confirm(), Is.False);
            Assert.That(state.SelectQueue(1), Is.False);
            Assert.That(state.Recover(), Is.True);
            Assert.That(state.MagnifiersRemaining, Is.EqualTo(3), "Arming then putting it back has not consumed a slot.");
            Assert.That(state.UsedMagnifierMask, Is.Zero);
            Assert.That(state.ArmMagnifier(2), Is.True);
            Assert.That(state.Magnify(1), Is.True);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Magnified));
            Assert.That(state.ZoomedSide, Is.EqualTo(1));
            Assert.That(state.ArmedMagnifier, Is.EqualTo(-1));
            Assert.That(state.MagnifiersRemaining, Is.EqualTo(2));
            Assert.That(state.UsedMagnifierMask, Is.EqualTo(4));
            Assert.That(state.Magnify(0), Is.False);
            Assert.That(state.ArmMagnifier(0), Is.False);
            Assert.That(state.Confirm(), Is.False);
            Assert.That(state.Recover(), Is.True);
            Assert.That(state.ZoomedSide, Is.EqualTo(-1));
            Assert.That(state.ArmMagnifier(2), Is.False, "The actual used slot cannot be reused.");
            Assert.That(state.MagnifiersRemaining, Is.EqualTo(2));
            Assert.That(state.ArmMagnifier(0), Is.True);
            Assert.That(state.Magnify(0), Is.True);
            Assert.That(state.Recover(), Is.True);
            Assert.That(state.MagnifiersRemaining, Is.EqualTo(1));
            Assert.That(state.UsedMagnifierMask, Is.EqualTo(5));
            Assert.That(state.ArmMagnifier(1), Is.True);
            Assert.That(state.Magnify(1), Is.True);
            Assert.That(state.Recover(), Is.True);
            Assert.That(state.MagnifiersRemaining, Is.Zero);
            Assert.That(state.UsedMagnifierMask, Is.EqualTo(7));
            foreach (int slot in new[] { 0, 1, 2 })
                Assert.That(state.ArmMagnifier(slot), Is.False);
            Assert.That(state.Recover(), Is.False);
            CommitCorrectAnswer(state);
            Assert.That(state.SuccessfulMask, Is.EqualTo(1), "Exhausting magnifiers does not prevent ordinary judgement.");
        }

        [Test]
        public void NativeIntegerMillisecondsRequireStrictWaitAndEveryAcceptedTickMustRearmWithoutCatchup()
        {
            AppraisalState state = BeginComparison();
            Assert.That(state.ProgressValue, Is.EqualTo(620));
            state.Tick(60f); // The first eligible call arms even after a long interval.
            Assert.That(state.RemainingSeconds, Is.EqualTo(60));
            state.Tick(1f);
            Assert.That(state.RemainingSeconds, Is.EqualTo(60), "Exactly1000 native milliseconds is not a successful Wait.");
            state.Tick(1f / 4096);
            Assert.That(state.RemainingSeconds, Is.EqualTo(60), "A sub-millisecond excess still samples integer1000.");
            state.Tick(1f / 1024);
            Assert.That(state.Minute, Is.Zero);
            Assert.That(state.Second, Is.EqualTo(59));
            Assert.That(state.ProgressValue, Is.EqualTo(610));
            state.Tick(120f);
            Assert.That(state.RemainingSeconds, Is.EqualTo(59), "The next eligible call only rearms; it cannot deduct elapsed debt.");
            state.Tick(120f);
            Assert.That(state.RemainingSeconds, Is.EqualTo(58), "A long callback advances just one native second.");
            state.Tick(0f);
            state.Tick(0f);
            Assert.That(state.RemainingSeconds, Is.EqualTo(58));
        }

        [TestCase(60f, 1.001953125f)]
        [TestCase(120f, 2.00390625f)]
        public void TheSixtyFirstAcceptedNativeTickTimesOutAndTheDurationOptionOnlyScalesTheClock(float nominalSeconds, float interval)
        {
            AppraisalState state = BeginComparison(nominalSeconds: nominalSeconds);
            state.Tick(0f);
            for (int accepted = 1; accepted <= 60; accepted++)
            {
                state.Tick(interval);
                Assert.That(state.RemainingSeconds, Is.EqualTo(60 - accepted));
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing), "At0:00 the61st native tick has not occurred yet.");
                state.Tick(0f);
            }
            Assert.That(state.ProgressValue, Is.EqualTo(20));
            state.Tick(interval);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Result));
            Assert.That(state.RemainingSeconds, Is.Zero);
            Assert.That(state.Success, Is.False);
            Assert.That(state.SuccessfulMask, Is.Zero);
            Assert.That(state.Confirm(), Is.False);
            Assert.That(state.CancelRound(), Is.False);
            state.Tick(120f);
            Assert.That(state.RemainingSeconds, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MagnificationAndAcknowledgementPauseTheCounterButTheClockCanYieldOneImmediateTickOnResume(bool acknowledgement)
        {
            AppraisalState state = BeginComparison();
            state.Tick(0f);
            state.Tick(.5f);
            if (acknowledgement)
            {
                Assert.That(state.SelectSide(0), Is.True);
                Assert.That(state.Confirm(), Is.True);
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.CorrectAcknowledgement));
            }
            else
            {
                Assert.That(state.ArmMagnifier(0), Is.True);
                Assert.That(state.Magnify(1), Is.True);
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Magnified));
            }
            state.Tick(20f);
            Assert.That(state.RemainingSeconds, Is.EqualTo(60));
            Assert.That(state.CompletedMask, Is.Zero);
            Assert.That(acknowledgement ? state.Acknowledge() : state.Recover(), Is.True);
            state.Tick(0f);
            Assert.That(state.RemainingSeconds, Is.EqualTo(59), "The existing armed native timer sees time spent in the modal.");
            state.Tick(0f);
            state.Tick(.5f);
            Assert.That(state.RemainingSeconds, Is.EqualTo(59), "Resumption does not replay twenty seconds of debt.");
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
            Assert.That(state.SuccessfulMask, Is.EqualTo(acknowledgement ? 1 : 0));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        public void ScoreMatchesPrecomputedNativeVectorsBuiltThroughRealQueueAndMagnifierActions(int vector)
        {
            // Constants were independently calculated from native DisplayResultList,
            // not by copying its step-doubling loop into the test's expected-value path.
            (int[] Order, int SpentMirrors, int Mask, int Score)[] vectors =
            {
                (new int[0], 0, 0, 200),
                (new[] { 0 }, 0, 1, 280),
                (new[] { 4 }, 0, 16, 360),
                (new[] { 4, 0, 2 }, 0, 21, 920),
                (new[] { 4, 0, 2, 1, 3 }, 0, 31, 3200),
                (new[] { 4, 0, 2, 1, 3 }, 2, 31, 3120),
                (new[] { 4, 0, 2, 1, 3 }, 3, 31, 3080),
                (new int[0], 3, 0, 80),
            };
            var expected = vectors[vector];
            AppraisalState state = BeginComparison();
            for (int slot = 0; slot < expected.SpentMirrors; slot++)
            {
                Assert.That(state.ArmMagnifier(slot), Is.True);
                Assert.That(state.Magnify(slot % 2), Is.True);
                Assert.That(state.Recover(), Is.True);
            }
            foreach (int item in expected.Order)
            {
                if (item != state.CurrentItem)
                    Assert.That(state.SelectQueue(item), Is.True);
                CommitCorrectAnswer(state);
            }
            if (expected.Mask != 31)
                Assert.That(state.CancelRound(), Is.True);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Result));
            Assert.That(state.CompletedMask, Is.EqualTo(expected.Mask));
            Assert.That(state.SuccessfulMask, Is.EqualTo(expected.Mask));
            Assert.That(state.MagnifiersRemaining, Is.EqualTo(3 - expected.SpentMirrors));
            Assert.That(state.Score, Is.EqualTo(expected.Score));
            Assert.That(state.Success, Is.EqualTo(expected.Mask == 31));
            Assert.That(state.Acknowledge(), Is.False);
            Assert.That(state.Score, Is.EqualTo(expected.Score));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void WrongJudgementAndStudyOrComparisonCancellationNeverInventAFullSuccess(int scenario)
        {
            var state = new AppraisalState(60, () => 0);
            if (scenario != 0)
            {
                Assert.That(state.SelectStudy(0), Is.True);
                Assert.That(state.Begin(), Is.True);
                CommitCorrectAnswer(state);
            }
            if (scenario == 2)
            {
                Assert.That(state.SelectSide(1), Is.True); // The controlled provider always chooses0.
                Assert.That(state.Confirm(), Is.True);
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.FailedAcknowledgement));
                Assert.That(state.CancelRound(), Is.False);
                Assert.That(state.SuccessfulMask, Is.EqualTo(1));
                Assert.That(state.Acknowledge(), Is.True);
            }
            else
                Assert.That(state.CancelRound(), Is.True);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Result));
            Assert.That(state.Success, Is.False);
            Assert.That(state.CompletedMask, Is.EqualTo(scenario == 0 ? 0 : 1));
            Assert.That(state.SuccessfulMask, Is.EqualTo(scenario == 0 ? 0 : 1));
            Assert.That(state.Score, Is.EqualTo(scenario == 0 ? 200 : 280));
            Assert.That(state.Acknowledge(), Is.False);
            Assert.That(state.Begin(), Is.False);
            Assert.That(state.Confirm(), Is.False);
        }

        private static AppraisalState BeginComparison(int item = 0, float nominalSeconds = 60)
        {
            var state = new AppraisalState(nominalSeconds, () => 0);
            Assert.That(state.SelectStudy(item), Is.True);
            Assert.That(state.Begin(), Is.True);
            return state;
        }

        private static void CommitCorrectAnswer(AppraisalState state)
        {
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
            Assert.That(state.SelectSide(0), Is.True); // Known independent provider, never read CorrectSide to choose an answer.
            Assert.That(state.Confirm(), Is.True);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.CorrectAcknowledgement));
            Assert.That(state.Acknowledge(), Is.True);
        }
    }
}
#endif
