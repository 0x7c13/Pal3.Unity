// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using global::Pal3.MiniGames;

    public sealed class GhostHuntResultFlowTests
    {
        private static MiniGameSandboxState Economy(int money = 100) => new(new[] { 6617 }, new[] { "test" }, money);

        [Test]
        public void HighestWinRecordsBeforeCameraButCashTitleAndTaskHaveSeparateConfirmations()
        {
            var economy = Economy();
            var journal = new List<string>();
            var flow = new GhostHuntResultFlow(economy, level => journal.Add("win" + level), () => journal.Add("title then task"));
            flow.Begin(4);
            flow.Complete(true, 300);
            flow.Complete(true, 300);
            Assert.That(journal, Is.EqualTo(new[] { "win4" }));
            flow.Confirm();
            flow.Advance(4.99f);
            flow.Confirm();
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.VictoryCamera));
            Assert.That(economy.GetTotalMoney(), Is.EqualTo(100));
            flow.Advance(.01f);
            Assert.That(flow.CameraFraction, Is.EqualTo(1f));
            flow.Confirm();
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.ResultInformation));
            Assert.That(economy.GetTotalMoney(), Is.EqualTo(400));
            flow.Confirm();
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.AllClearInformation));
            Assert.That(journal, Has.Count.EqualTo(1));
            flow.Confirm();
            flow.Confirm();
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.Finished));
            Assert.That(flow.NextLevel, Is.Null);
            Assert.That(journal, Is.EqualTo(new[] { "win4", "title then task" }));
            Assert.That(economy.GetTotalMoney(), Is.EqualTo(400));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LowerWinPaysBeforeNextOrExitAndNeverCompletesTheAllClear(bool next)
        {
            var economy = Economy();
            int win = -1;
            var flow = new GhostHuntResultFlow(economy, level => win = level, () => Assert.Fail("Lower wins do not complete the highest stage."));
            flow.Begin(2);
            flow.Complete(true, 50);
            flow.Advance(5);
            flow.Confirm();
            Assert.That(win, Is.EqualTo(2));
            Assert.That(economy.GetTotalMoney(), Is.EqualTo(150));
            flow.Confirm();
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.ContinueChoice));
            flow.Confirm();
            Assert.That(economy.GetTotalMoney(), Is.EqualTo(150));
            flow.Choose(next);
            Assert.That(flow.NextLevel, Is.EqualTo(next ? 3 : (int?)null));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailureOpensRetryChoiceWithoutAnExtraConfirmationOrMoneyWinRecordOrTitle(bool retry)
        {
            var economy = Economy();
            var flow = new GhostHuntResultFlow(economy, _ => Assert.Fail("A loss is not a won level."), () => Assert.Fail("A loss is not an all-clear."));
            flow.Begin(3);
            flow.Complete(false, 999);
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice), "Native failure bypasses the victory-only any-key branch.");
            flow.Confirm();
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
            flow.Choose(retry);
            Assert.That(flow.NextLevel, Is.EqualTo(retry ? 3 : (int?)null));
            Assert.That(economy.GetTotalMoney(), Is.EqualTo(100));
        }

        [Test]
        public void CashOverflowDoesNotMarkOrDiscardTheHighestTitle()
        {
            var economy = Economy(int.MaxValue);
            int cleared = 0;
            var flow = new GhostHuntResultFlow(economy, allClear: () => cleared++);
            flow.Begin(4);
            flow.Complete(true, 1);
            flow.Advance(5);
            flow.Confirm();
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.CashOverflow));
            Assert.That(cleared, Is.Zero);
            flow.DiscardOverflowCash();
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.ResultInformation));
            flow.Confirm();
            Assert.That(cleared, Is.Zero);
            flow.Confirm();
            Assert.That(cleared, Is.EqualTo(1));
            Assert.That(economy.GetTotalMoney(), Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void AbandoningTheFlowBeforeLastConfirmationCannotGrantTheTitle()
        {
            int clears = 0;
            var flow = new GhostHuntResultFlow(Economy(), allClear: () => clears++);
            flow.Begin(4);
            flow.Complete(true, 1);
            flow.Advance(5);
            flow.Confirm();
            flow.Confirm();
            Assert.That(clears, Is.Zero);
            flow.Begin(0);
            Assert.That(flow.Stage, Is.EqualTo(GhostHuntResultStage.Playing));
            Assert.That(clears, Is.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => flow.Advance(float.NaN));
        }
    }
}
#endif
