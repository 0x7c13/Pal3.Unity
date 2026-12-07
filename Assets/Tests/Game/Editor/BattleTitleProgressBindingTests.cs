// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using GameSystems.Special;
    using NUnit.Framework;
    using global::Pal3.Battle;

    public sealed class BattleTitleProgressBindingTests
    {
        private sealed class Catalog : IBattleCatalog
        {
            public AttackTiming Attack(string source, string target) => new(0, 10, new[] { 5 });

            public int GuardEntry(string actor) => 2;

            public int Hurt(string actor) => 2;

            public int SpImpact(string actor) => 8;

            public int Priority(string actor) => 0;

            public int DamageDivisor(string actor) => 1;
        }

        private static BattleSetup Setup(bool win = false) => new(new BattleScenario
        {
            Variant = "PAL3A",
            Scene = "binding-fixture",
            Encounter = BattleEncounter.EnemyAmbush,
            Participants = new List<BattleParticipant>
            {
                new() { InstanceId = "ally", ActorId = 101, Side = BattleSide.Ally,
                    Attributes = new[] { 100, 50, 30, 40, 10, 3, 0, 0, 0, 0, 0, 0 }, Vitals = new[] { 100, 0, 30 } },
                new() { InstanceId = "enemy", ActorId = 701, Side = BattleSide.Enemy,
                    Attributes = new[] { 100, 50, 30, 40, 10, 3, 0, 0, 0, 0, 0, 0 }, Vitals = new[] { win ? 0 : 100, 0, 30 } },
            },
        });

        private static TitleAchievementProgress NearAmbush()
        {
            var result = new TitleAchievementProgress { Counters = NearCounters(21, 99) };
            result.Counters[18] = 17;
            return result;
        }

        private static int[] NearCounters(int index, int count)
        {
            var counters = new int[28];
            counters[index] = count;
            return counters;
        }

        [Test]
        public void ConstructorVictoryAwardsBeforeFrozenResultButPublishesOnlyAfterSuccessfulEntry()
        {
            var fallback = new List<(int, int)>();
            using var titles = new TitleAchievementManager(TitleAchievementRulesTests.Rules(), _ => Assert.Fail("Wrong global award sink."));
            titles.Restore(new TitleAchievementProgress { Counters = NearCounters(18, 199) });
            var binding = titles.PrepareBattle((item, count) => fallback.Add((item, count)));
            var session = new BattleSession(Setup(win: true), new Catalog(), progress: binding.Record);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed));
            Assert.That(session.Result.Items.Single(item => item.Id == 6612).Count, Is.EqualTo(1));
            Assert.That(titles.Capture().Counters[18], Is.EqualTo(199), "A successful constructor alone does not publish a formal encounter.");
            binding.Activate(session);
            Assert.That(titles.Capture().Counters[18], Is.EqualTo(200));
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 18), Is.True);
            binding.MarkInventoryDelivered(session);
            binding.Detach();
            binding.Detach();
            Assert.That(fallback, Is.Empty, "Inventory settlement already includes this award.");
            Assert.Throws<InvalidOperationException>(() => session.GrantProgressItem(6612));
        }

        [Test]
        public void FailedPreparationDiscardsPrivateProgressAndItsAwards()
        {
            var fallback = new List<(int, int)>();
            using var titles = new TitleAchievementManager(TitleAchievementRulesTests.Rules());
            titles.Restore(NearAmbush());
            var binding = titles.PrepareBattle((item, count) => fallback.Add((item, count)));
            var session = new BattleSession(Setup(), new Catalog(), progress: binding.Record);
            Assert.That(session.Inventory.Single(item => item.Id == 6620).Count, Is.EqualTo(1));
            binding.Detach();
            Assert.That(titles.Capture().Counters[21], Is.EqualTo(99));
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 21), Is.False);
            Assert.That(fallback, Is.Empty);
        }

        [Test]
        public void ActiveCancellationPreservesAnUnsettledAwardExactlyOnceAndRejectsLateSignals()
        {
            var fallback = new List<(int, int)>();
            using var titles = new TitleAchievementManager(TitleAchievementRulesTests.Rules(), _ => Assert.Fail("Wrong global award sink."));
            titles.Restore(NearAmbush());
            var binding = titles.PrepareBattle((item, count) => fallback.Add((item, count)));
            var session = new BattleSession(Setup(), new Catalog(), progress: binding.Record);
            binding.Activate(session);
            session.Fault("fixture cancellation");
            binding.Detach();
            binding.Detach();
            Assert.That(fallback, Is.EqualTo(new[] { (6620, 1) }));
            Assert.That(titles.Capture().Counters[21], Is.EqualTo(100));
            Assert.That(titles.Capture().Counters[18], Is.EqualTo(17), "Fault does not manufacture a defeat.");
            binding.Record(session, default);
            Assert.That(titles.Capture().Counters[26], Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReplacedProgressCannotReceiveOldBattleAwards(bool reset)
        {
            var fallback = new List<(int, int)>();
            using var titles = new TitleAchievementManager(TitleAchievementRulesTests.Rules());
            titles.Restore(NearAmbush());
            var binding = titles.PrepareBattle((item, count) => fallback.Add((item, count)));
            var session = new BattleSession(Setup(), new Catalog(), progress: binding.Record);
            binding.Activate(session);
            if (reset)
                titles.Execute(new ResetGameStateCommand());
            else
                titles.Restore(null);
            binding.Detach();
            Assert.That(fallback, Is.Empty);
            Assert.That(titles.Capture().MainFlags, Is.Zero);
            Assert.That(titles.Capture().Counters[21], Is.Zero);
        }

        [Test]
        public void ExplicitInvalidationPreventsFallbackBeforeAnyResetHandlerHasRun()
        {
            var fallback = new List<(int, int)>();
            using var titles = new TitleAchievementManager(TitleAchievementRulesTests.Rules());
            titles.Restore(NearAmbush());
            var binding = titles.PrepareBattle((item, count) => fallback.Add((item, count)));
            var session = new BattleSession(Setup(), new Catalog(), progress: binding.Record);
            binding.Activate(session);
            binding.Discard();
            binding.Detach();
            Assert.That(fallback, Is.Empty);
            titles.Execute(new ResetGameStateCommand());
            Assert.That(titles.Capture().MainFlags, Is.Zero);
        }

        [Test]
        public void PreparationCannotOverwriteNewerProgressOrConsumeAnotherSession()
        {
            using var titles = new TitleAchievementManager(TitleAchievementRulesTests.Rules());
            titles.Restore(NearAmbush());
            var binding = titles.PrepareBattle((_, _) => Assert.Fail("Preparation is not a committed award."));
            var session = new BattleSession(Setup(), new Catalog(), progress: binding.Record);
            titles.RecordEvent(26);
            Assert.Throws<InvalidOperationException>(() => binding.Activate(session));
            Assert.That(titles.Capture().Counters[26], Is.EqualTo(1));
            Assert.That(titles.Capture().Counters[21], Is.EqualTo(99));
            Assert.Throws<InvalidOperationException>(() => new BattleSession(Setup(), new Catalog(), progress: binding.Record));
            binding.Detach();
        }
    }
}
#endif
