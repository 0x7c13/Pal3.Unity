// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using GameSystems.Special;
    using NUnit.Framework;

    public sealed class TitleAchievementRulesTests
    {
        // Native NameSys order, independently transcribed from the installed
        // resource. Runtime reads the user's resource rather than this fixture.
        private static readonly int[] Parameters =
        {
            100, 300, 300, 100, 200, 300, 200,
            3000, 3000, 3000, 3000, 3000, 300, 300, 300, 300, 300,
            200, 300, 150, 100, 1000, 50, 100, 100, 5000, 1,
            99, 99, 999, 9999999, 90, 60, 20, 90, 500, 100,
        };

        internal static TitleAchievementRules Rules() => TitleAchievementRules.Parse(
            "Begin, sec1\n; ignored $999&\n" + string.Join("\n", Parameters.Select((value, index) => $"P{index} ${value}& ; note")) + "\nEnd");

        private static TitleAchievementFacts OrdinaryFacts() => new()
        {
            Levels = Enumerable.Repeat(1, 5).ToArray(),
            NativeFavor = Enumerable.Repeat(20, 4).ToArray(),
            CollectibleItemKinds = 500,
            EligibleSpells = 1,
        };

        [Test]
        public void ParametersUseNativeOrderAndRejectIncompleteOrUnusableResourceData()
        {
            var rules = Rules();
            Assert.That(Enumerable.Range(1, 27).Select(rules.EventThreshold), Is.EqualTo(Parameters.Take(27)));
            Assert.Throws<InvalidDataException>(() => TitleAchievementRules.Parse("a $1&"));
            Assert.Throws<InvalidDataException>(() => TitleAchievementRules.Parse(string.Concat(Enumerable.Repeat("a $-1&\n", 37))));
            Assert.Throws<ArgumentOutOfRangeException>(() => rules.Increment(new TitleAchievementProgress(), 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => rules.Increment(new TitleAchievementProgress(), 28));
        }

        [TestCase(1, 6601)]
        [TestCase(2, 6604)]
        [TestCase(3, 6605)]
        [TestCase(4, 6606)]
        [TestCase(5, 6607)]
        [TestCase(6, 6608)]
        [TestCase(7, 6609)]
        [TestCase(18, 6612)]
        [TestCase(19, 6618)]
        [TestCase(20, 6619)]
        [TestCase(21, 6620)]
        [TestCase(22, 6623)]
        [TestCase(23, 6624)]
        [TestCase(24, 6625)]
        [TestCase(25, 6626)]
        [TestCase(26, 6627)]
        public void OrdinaryCountersAwardOnceAtTheNativeThresholdAndDoNotReconstructFromItems(int index, int item)
        {
            var rules = Rules();
            var state = new TitleAchievementProgress();
            state.Counters[index] = rules.EventThreshold(index) - 2;
            Assert.That(rules.Increment(state, index), Is.Zero);
            Assert.That(rules.Increment(state, index), Is.EqualTo(item));
            Assert.That(state.LatestTitleIndex, Is.EqualTo(index));
            Assert.That(rules.Increment(state, index), Is.Zero);
            Assert.That(state.Counters[index], Is.EqualTo(rules.EventThreshold(index)));
            TitleAchievementRules.ResetCounter(state, index);
            Assert.That(state.Counters[index], Is.Zero);
            Assert.That(TitleAchievementRules.HasTitle(state, index), Is.True);
            Assert.That(rules.Increment(state, index), Is.Zero, "A lost streak never revokes or regrants an earned title.");
        }

        [TestCase(8)]
        [TestCase(9)]
        [TestCase(10)]
        [TestCase(11)]
        [TestCase(12)]
        [TestCase(13)]
        [TestCase(14)]
        [TestCase(15)]
        [TestCase(16)]
        [TestCase(17)]
        public void AnyOneActorReachingItsThresholdSetsTheWholeGroupAndGrantsOneItem(int index)
        {
            var rules = Rules();
            var state = new TitleAchievementProgress();
            state.Counters[index] = rules.EventThreshold(index) - 1;
            bool critical = index >= 13;
            Assert.That(rules.Increment(state, index), Is.EqualTo(critical ? 6611 : 6610));
            Assert.That(state.MainFlags, Is.EqualTo(0x1FUL << (critical ? 13 : 8)));
            Assert.That(state.LatestTitleIndex, Is.EqualTo(index));
            foreach (int actor in Enumerable.Range(critical ? 13 : 8, 5))
                Assert.That(rules.Increment(state, actor), Is.Zero);
        }

        [Test]
        public void ImportedCountersRetainExactEqualitySignedOverflowAndDirectGhostAwardBehavior()
        {
            var rules = Rules();
            var state = new TitleAchievementProgress();
            state.Counters[8] = rules.EventThreshold(8);
            Assert.That(rules.Increment(state, 8), Is.Zero, "Native physical group uses equality, not >=.");
            state.Counters[13] = rules.EventThreshold(13);
            Assert.That(rules.Increment(state, 13), Is.EqualTo(6611));
            state.Counters[18] = int.MaxValue;
            Assert.That(rules.Increment(state, 18), Is.Zero);
            Assert.That(state.Counters[18], Is.EqualTo(int.MinValue));
            state.Counters[27] = int.MaxValue;
            Assert.That(rules.Increment(state, 27), Is.EqualTo(6617));
            Assert.That(state.Counters[27], Is.EqualTo(int.MinValue));
            Assert.That(rules.Increment(state, 27), Is.Zero);
        }

        [Test]
        public void CatalogueRecordsNewMovesEvenWhenTheTitleIsAlreadyOwned()
        {
            var state = new TitleAchievementProgress { MainFlags = 1UL << 29, CombinedAttackFlags = 0x1FF };
            Assert.That(TitleAchievementRules.RecordCombinedAttack(state, 9), Is.Zero);
            Assert.That(state.CombinedAttackFlags, Is.EqualTo(0x3FF));
        }

        [Test]
        public void CombinedAttackRequiresDistinctBitsAndRetainsNativePaddingCountBehavior()
        {
            var state = new TitleAchievementProgress();
            for (int i = 0; i < 9; i++)
            {
                Assert.That(TitleAchievementRules.RecordCombinedAttack(state, i), Is.Zero);
                Assert.That(TitleAchievementRules.RecordCombinedAttack(state, i), Is.Zero);
            }
            Assert.That(TitleAchievementRules.RecordCombinedAttack(state, 9), Is.EqualTo(6630));
            Assert.That(state.CombinedAttackFlags, Is.EqualTo(0x3FF));
            Assert.That(state.LatestTitleIndex, Is.EqualTo(29));
            Assert.That(TitleAchievementRules.RecordCombinedAttack(state, 9), Is.Zero);
            var imported = new TitleAchievementProgress { CombinedAttackFlags = 0x800001FF };
            Assert.That(TitleAchievementRules.RecordCombinedAttack(imported, 9), Is.Zero, "Native count is now eleven, not ten.");
            Assert.That(imported.CombinedAttackFlags, Is.EqualTo(0x800003FF));
        }

        [Test]
        public void DerivedChecksHonorStrictFavorAndTimeCollectionAndSpellBoundaries()
        {
            var rules = Rules();
            var state = new TitleAchievementProgress();
            var facts = OrdinaryFacts();
            facts.Levels = Enumerable.Repeat(99, 5).ToArray();
            facts.BaseVitals = Enumerable.Range(0, 5).Select(_ => Enumerable.Repeat(999, 3).ToArray()).ToArray();
            facts.BaseVitals[4][2] = 998;
            facts.Money = 9999998;
            facts.NativeFavor = new[] { 90, 91, 60, 59 };
            facts.CollectedItemKinds = 449;
            facts.PlayTimeSeconds = 359999.99;
            Assert.That(rules.Evaluate(state, facts), Is.EqualTo(new[] { 6602 }));
            facts.BaseVitals[4][2] = 999;
            facts.Money++;
            facts.NativeFavor = new[] { 91, 91, 60, 60 };
            facts.CollectedItemKinds = 450;
            facts.PlayTimeSeconds = 360000;
            facts.MasteredSpells = 1;
            Assert.That(rules.Evaluate(state, facts), Is.EqualTo(new[] { 6603, 6613, 6614, 6615, 6621, 8159, 6628, 6629 }));
            Assert.That(rules.Evaluate(state, facts), Is.Empty);
            state = new TitleAchievementProgress();
            facts = OrdinaryFacts();
            facts.NativeFavor = new[] { 19, 20, 0, 0 };
            Assert.That(rules.Evaluate(state, facts), Is.Empty);
            facts.NativeFavor[1] = 19;
            Assert.That(rules.Evaluate(state, facts), Is.EqualTo(new[] { 6616 }));
        }

        [Test]
        public void MenuEvaluationAwardsAllEligibleDependenciesInOrderThenSetsTheExactGoldenByte()
        {
            var rules = Rules();
            var state = new TitleAchievementProgress { MainFlags = ((1UL << 28) - 2) | (1UL << 43), GoldenStatue = 0x71 };
            for (int i = 0; i < 10; i++)
                TitleAchievementRules.RecordCombinedAttack(state, i);
            var facts = OrdinaryFacts();
            facts.Levels = Enumerable.Repeat(99, 5).ToArray();
            facts.BaseVitals = Enumerable.Range(0, 5).Select(_ => Enumerable.Repeat(999, 3).ToArray()).ToArray();
            facts.NativeFavor = Enumerable.Repeat(91, 4).ToArray();
            facts.Money = 9999999;
            facts.CollectedItemKinds = 450;
            facts.AllCrafted = true;
            facts.PlayTimeSeconds = 360000;
            facts.MasteredSpells = 1;
            Assert.That(rules.Evaluate(state, facts), Is.EqualTo(new[]
            {
                6602, 6603, 6613, 6614, 6615, 6621, 8159, 6622, 6628, 6629,
                6631, 6632, 6633, 6634, 6635, 6636, 6637, 6638,
            }));
            Assert.That(state.MainFlags, Is.EqualTo(((1UL << 48) - 1) & ~1UL & ~(1UL << 28)));
            Assert.That(state.LatestTitleIndex, Is.EqualTo(37));
            Assert.That(state.GoldenStatue, Is.EqualTo(0x10));
            state.GoldenStatue = 0;
            state.MainFlags |= 1UL << 63;
            rules.Evaluate(state, facts);
            Assert.That(state.GoldenStatue, Is.Zero, "Padding participates in native bit counting and is never silently masked.");
        }

        [TestCase(2147483648d, true)]
        [TestCase(4294967296d, false)]
        [TestCase(4295327296d, true)]
        [TestCase(9223372036854775808d, false)]
        [TestCase(double.PositiveInfinity, false)]
        [TestCase(double.NaN, false)]
        public void ImportedLargeTimeUsesNativeTruncationLowWordAndUnsignedHours(double seconds, bool expected)
        {
            var state = new TitleAchievementProgress();
            var facts = OrdinaryFacts();
            facts.PlayTimeSeconds = seconds;
            Rules().Evaluate(state, facts);
            Assert.That(TitleAchievementRules.HasTitle(state, 46), Is.EqualTo(expected));
        }

        [Test]
        public void SpellPrefixCanExceedTheDenominatorAndReservedBitsPreventTheGoldenStatue()
        {
            var rules = Rules();
            var facts = OrdinaryFacts();
            facts.EligibleSpells = 20;
            facts.MasteredSpells = 21;
            var state = new TitleAchievementProgress();
            Assert.That(rules.Evaluate(state, facts), Is.EqualTo(new[] { 6629 }));
            state.MainFlags = (((1UL << 48) - 1) & ~(1UL << 28) & ~(1UL << 1));
            rules.Evaluate(state, facts);
            Assert.That(state.GoldenStatue, Is.Zero, "Exactly 46 set bits is insufficient when reserved bit0 is set.");
        }

        [Test]
        public void BattleAwardSinkOverridesWorldInventoryAndManagerKeepsRuntimeRulesAfterRestore()
        {
            var world = new List<int>();
            var battle = new List<int>();
            using var manager = new TitleAchievementManager(Rules(), world.Add);
            var imported = new TitleAchievementProgress();
            imported.Counters[2] = 299;
            imported.Counters[3] = 299;
            manager.Restore(imported);
            manager.RecordEvent(2, battle.Add);
            manager.RecordEvent(2, battle.Add);
            manager.RecordEvent(3);
            Assert.That(world, Is.EqualTo(new[] { 6605 }));
            Assert.That(battle, Is.EqualTo(new[] { 6604 }));
            Assert.That(manager.Capture().Counters[2], Is.EqualTo(300));
            Assert.That(imported.Counters[2], Is.EqualTo(299));
            manager.Evaluate(OrdinaryFacts());
            Assert.That(world, Is.EqualTo(new[] { 6605, 6631 }));
        }
    }
}
#endif
