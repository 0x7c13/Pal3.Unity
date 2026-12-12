// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using NUnit.Framework;

    public sealed partial class BattleSpecialMechanicsTests
    {
        private sealed class Catalog : IBattleCatalog, IBattleAbilityTimings
        {
            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

            public AttackTiming Ability(string source, BattleAbilityDefinition ability) => new(0, 5, new[] { 2 });

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => 0;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => 0;

            public int DamageDivisor(string actor) => 1;
        }

        private sealed class ReadyRules : IBattleRules
        {
            private readonly BattleBasicRules _original = new();

            public int InitialGauge(BattleParticipant actor, BattleEncounter encounter, BattleRandom random) => BattleSession.FullGauge;

            public int GaugePerStep(BattleParticipant actor) => _original.GaugePerStep(actor);

            public PhysicalHit Hit(BattleParticipant source, BattleParticipant target, bool guarding, BattleRandom random, bool targetAtHome = true, int damageDivisor = 1)
                => _original.Hit(source, target, guarding, random, targetAtHome, damageDivisor);
        }

        private static BattleParticipant Participant(string id, BattleSide side, BattleSlot slot = BattleSlot.Water, int hp = 500) => new()
        {
            InstanceId = id,
            ActorId = side == BattleSide.Ally ? 101 : 701,
            Side = side,
            Slot = slot,
            Attributes = new[] { 500, 100, 100, 100, 0, 3, 0, 0, 0, 0, 0, 0 },
            Vitals = new[] { hp, 100, 100 }
        };

        private static BattleScenario Scenario(string variant = "PAL3")
        {
            var scenario = new BattleScenario { Variant = variant, Scene = "fixture", DataFingerprint = "special", Seed = 1 };
            scenario.Participants.Add(Participant("A", BattleSide.Ally));
            scenario.Participants.Add(Participant("E", BattleSide.Enemy));
            return scenario;
        }

        private static BattleAbilityData Technique(string variant, BattleSpecialHandler handler, int attribute = 0, int value = -20)
        {
            int id = handler switch
            {
                BattleSpecialHandler.HalfActualHpAbsorb => variant == "PAL3" ? 4201 : 4301,
                BattleSpecialHandler.ReturnedMpAbsorb => variant == "PAL3" ? 4304 : 4504,
                BattleSpecialHandler.Steal => 4101,
                BattleSpecialHandler.MoneyRecovery => variant == "PAL3" ? 4102 : 4106,
                _ => variant == "PAL3" ? 4305 : 4206
            };
            return new BattleAbilityData
            {
                Id = id,
                Handler = handler,
                SkillTypeId = 0,
                Range = BattleTargetRange.OpponentSingle,
                Attributes = value == 0 ? Array.Empty<BattleAttributeEffect>() : new[] { new BattleAttributeEffect(attribute, BattleValueMode.Absolute, value) }
            };
        }

        private static void Learn(BattleParticipant actor, int id, int level = 4) => actor.Skills.Add(new BattleSkill { Id = id, Level = level, Mastered = true });

        private static BattleDefinitions Definitions(BattleScenario scenario, IEnumerable<BattleAbilityData> abilities, params BattleActorData[] actors)
        {
            BattleAbilityDefinition[] all = abilities.Select(data => new BattleAbilityDefinition(data)).ToArray();
            var overrides = actors.ToDictionary(actor => actor.InstanceId);
            return new BattleDefinitions(scenario.Variant, scenario.DataFingerprint, all.Where(ability => !ability.IsItem), all.Where(ability => ability.IsItem),
                scenario.Participants.Select(actor => new BattleActorDefinition(overrides.GetValueOrDefault(actor.InstanceId) ??
                    new BattleActorData { InstanceId = actor.InstanceId, Identity = actor.Side == BattleSide.Ally ? 0 : -1 })));
        }

        private static BattleSession Session(BattleScenario scenario, IEnumerable<BattleAbilityData> abilities, params BattleActorData[] actors)
        {
            var session = new BattleSession(new BattleSetup(scenario), new Catalog(), new ReadyRules(), Definitions(scenario, abilities, actors));
            session.SetAutomatic(BattleSide.Enemy, false);
            return session;
        }

        private static BattleActorSnapshot Actor(BattleSession session, string id) => session.Actors.Single(actor => actor.Id == id);

        private static void Steps(BattleSession session, int count = 2)
        {
            for (int index = 0; index < count; index++)
                session.Step();
            Assert.That(session.Status, Is.Not.EqualTo(BattleSessionStatus.Faulted), session.Result?.Reason);
        }

        [TestCase("PAL3", 98, 7, 1, 99, 7)]
        [TestCase("PAL3A", 98, 7, 1, 99, 7)]
        [TestCase("PAL3", 99, 7, 1, 99, 7)]
        [TestCase("PAL3A", 99, 7, 1, 99, 7)]
        [TestCase("PAL3", 90, 2, 1, 92, 2)]
        [TestCase("PAL3A", 90, 2, 1, 92, 2)]
        [TestCase("PAL3", int.MaxValue, 1, 1, int.MaxValue, 1)]
        [TestCase("PAL3A", int.MaxValue, 1, 1, int.MaxValue, 1)]
        [TestCase("PAL3", 0, 150, 20, 104, 104)]
        [TestCase("PAL3A", 0, 150, 20, 104, 104)]
        public void InventoryCapsGainsWithoutRemovingExistingStockOrReducingNewEntries(string variant, int before, int pool, int seed, int expected, int requested)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Seed = seed;
            if (before > 0)
                scenario.Items.Add(new BattleItem { Id = 6201, Count = before });
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.Steal, value: 0);
            Learn(scenario.Participants[0], ability.Id);
            BattleSession session = Session(scenario, new[] { ability },
                new BattleActorData { InstanceId = "E", StealableItemId = 6201, StealableItemCount = pool });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", ability.Id)), Is.True);
            Steps(session);
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(expected));
            Assert.That(session.StealPools.Single(value => value.Actor == "E").ItemCount, Is.EqualTo(pool - requested));
            BattleEvent gain = session.Events.Single(entry => entry.Kind == BattleEventKind.ItemChanged);
            Assert.That((gain.RequestedDelta, gain.ActualDelta), Is.EqualTo((requested, expected - before)));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void HalfHpAbsorptionUsesActualOverkillLossAndRunsBeforeLethalSettlement(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants[0].Vitals[0] = 400;
            scenario.Participants[1].Vitals[0] = 5;
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.HalfActualHpAbsorb);
            ability.Costs = new[] { new BattleCost(1, BattleValueMode.Absolute, 10) };
            Learn(scenario.Participants[0], ability.Id);
            BattleSession session = Session(scenario, new[] { ability });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", ability.Id)), Is.True);
            Steps(session);
            Assert.That(Actor(session, "A").Hp, Is.EqualTo(402));
            Assert.That(Actor(session, "A").Sp, Is.EqualTo(90));
            for (int index = 0; index < 1000 && session.Status == BattleSessionStatus.Running; index++)
                session.Step();
            Assert.That(session.Result.Winner, Is.EqualTo(BattleSide.Ally));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void MpAbsorptionUsesTheVariantsDisplayedResourceReturn(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.ForEach(actor => actor.Vitals[2] = 0);
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.ReturnedMpAbsorb, 2, -150);
            Learn(scenario.Participants[0], ability.Id);
            BattleSession session = Session(scenario, new[] { ability });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", ability.Id)), Is.True);
            Steps(session);
            Assert.That(Actor(session, "A").Mp, Is.EqualTo(variant == "PAL3" ? 100 : 0));
            Assert.That(Actor(session, "E").Mp, Is.Zero);
            // Original full call chain: PAL3A showNum clamps the returned loss to zero;
            // PAL3 does not display target MP and returns the warped request.
            Assert.That(session.Events.Single(entry => entry.Detail == "native returned MP absorption").RequestedDelta,
                Is.EqualTo(variant == "PAL3" ? 161 : 0));
        }

        [TestCase("PAL3", 0, 60)] // 洒金笺 charges for the last selected ally when the higher slot is dead.
        [TestCase("PAL3", 490, 110)]
        [TestCase("PAL3A", 490, 110)]
        [TestCase("PAL3", 500, 120)]
        [TestCase("PAL3A", 500, 120)]
        public void MoneyRecoveryChecksTheWholePartyButOnlyChargesTheLastReturnedRecovery(string variant, int lastHp, int moneyAfter)
        {
            BattleScenario scenario = Scenario(variant);
            int required = lastHp == 0 ? 80 : 120;
            scenario.Money = required - 1;
            scenario.Participants[0].Level = 10;
            scenario.Participants[0].Vitals[0] = 400;
            scenario.Participants.Add(Participant("B", BattleSide.Ally, BattleSlot.Fire, lastHp));
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.MoneyRecovery, 0, 80);
            ability.Range = BattleTargetRange.OwnAll;
            ability.Costs = new[] { new BattleCost(10, BattleValueMode.Absolute, 80) };
            Learn(scenario.Participants[0], ability.Id);
            var actors = new[] { new BattleActorData { InstanceId = "A", Identity = 0 }, new BattleActorData { InstanceId = "B", Identity = 1 } };
            BattleSession denied = Session(scenario, new[] { ability }, actors);
            Assert.That(denied.CanSubmit(new BattleCommand("A", BattleAction.Skill, null, ability.Id)), Does.Contain(required.ToString()));
            scenario.Money = 120;
            BattleSession session = Session(scenario, new[] { ability }, actors);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, null, ability.Id)), Is.True);
            Steps(session);
            Assert.That(Actor(session, "A").Hp, Is.EqualTo(460));
            Assert.That(session.Money, Is.EqualTo(moneyAfter));
            Steps(session, 1);
            var costs = session.Events.Where(entry => entry.Kind == BattleEventKind.NumberShown && entry.Resource == 10);
            Assert.That(costs.Select(entry => entry.RequestedDelta),
                Is.EqualTo(moneyAfter == 120 ? Array.Empty<int>() : new[] { moneyAfter - 120 }));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void MoneyThrowRequiresAndPaysRawThreeThousandInsteadOfTheRedundantOneThousandCheck(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.MoneyThrow);
            ability.Costs = new[] { new BattleCost(10, BattleValueMode.Absolute, 3000) };
            Learn(scenario.Participants[0], ability.Id);
            scenario.Money = 2999;
            Assert.That(Session(scenario, new[] { ability }).CanSubmit(new BattleCommand("A", BattleAction.Skill, "E", ability.Id)), Does.Contain("3000"));
            scenario.Money = 3000;
            BattleSession session = Session(scenario, new[] { ability });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", ability.Id)), Is.True);
            Steps(session);
            Assert.That(session.Money, Is.Zero);
            Steps(session, 1);
            BattleEvent cost = session.Events.Single(entry => entry.Kind == BattleEventKind.NumberShown && entry.Resource == 10);
            Assert.That(cost.Target, Is.EqualTo("A"));
            Assert.That(cost.RequestedDelta, Is.EqualTo(-3000));
            Assert.That(cost.DurationSeconds, Is.EqualTo(3f));
        }

        [TestCase("PAL3", 1000)]
        [TestCase("PAL3A", 3000)]
        public void ModifiedMoneyThrowCostKeepsTheReleasedVariantSpecificMinimum(string variant, int minimum)
        {
            BattleScenario scenario = Scenario(variant);
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.MoneyThrow);
            ability.Costs = new[] { new BattleCost(10, BattleValueMode.Absolute, 500) };
            Learn(scenario.Participants[0], ability.Id);
            scenario.Money = minimum - 1;
            Assert.That(Session(scenario, new[] { ability }).Submit(new BattleCommand("A", BattleAction.Skill, "E", ability.Id)), Is.False);
            scenario.Money = minimum;
            BattleSession session = Session(scenario, new[] { ability });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", ability.Id)), Is.True);
            Steps(session);
            Assert.That(session.Money, Is.EqualTo(minimum - 500));
        }

        [TestCase("PAL3", false, 0)]
        [TestCase("PAL3A", false, 0)]
        [TestCase("PAL3", true, 100)]
        [TestCase("PAL3A", true, 100)]
        public void PoisonDragonGallKillsOnlyTheUnpoisonedAndOtherwiseRemovesPoison(string variant, bool poisoned, int hpAfter)
        {
            BattleScenario scenario = Scenario(variant);
            var target = Participant("B", BattleSide.Ally, BattleSlot.Fire, 100);
            if (poisoned)
                target.Statuses.Add(new BattleStatus { Id = (int)BattleState.PoisonWater, Rounds = 5 });
            scenario.Participants.Add(target);
            scenario.Items.Add(new BattleItem { Id = 6230, Count = 1 });
            var item = new BattleAbilityData
            {
                Id = 6230,
                IsItem = true,
                Handler = BattleSpecialHandler.PoisonDragonGall,
                ItemType = 1,
                Range = BattleTargetRange.OwnSingle,
                States = Enumerable.Range(0, 5).Select(state => new BattleStatusEffect((BattleState)state, true)).ToArray()
            };
            BattleSession session = Session(scenario, new[] { item });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "B", 6230)), Is.True);
            Steps(session);
            Assert.That(Actor(session, "B").Hp, Is.EqualTo(hpAfter));
            Assert.That(Actor(session, "B").States, Is.Empty);
            Assert.That(session.Inventory, Is.Empty);
        }

        [TestCase("PAL3", false)]
        [TestCase("PAL3A", false)]
        [TestCase("PAL3", true)]
        [TestCase("PAL3A", true)]
        public void RandomPoisonConsumesOneRollOnlyWhenNoPoisonOrResistanceBlocksIt(string variant, bool alreadyPoisoned)
        {
            BattleScenario scenario = Scenario(variant);
            if (alreadyPoisoned)
                scenario.Participants[1].Statuses.Add(new BattleStatus { Id = (int)BattleState.PoisonWater, Rounds = 5 });
            var ability = new BattleAbilityData { Id = 254, IsMagic = true, Handler = BattleSpecialHandler.RandomPoison, Range = BattleTargetRange.OpponentSingle };
            Learn(scenario.Participants[0], ability.Id);
            BattleSession session = Session(scenario, new[] { ability });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 254)), Is.True);
            Steps(session);
            Assert.That(Actor(session, "E").States.Single().State, Is.EqualTo(alreadyPoisoned ? BattleState.PoisonWater : BattleState.PoisonThunder));
            Assert.That(session.Events.Last().RandomState, Is.EqualTo(alreadyPoisoned ? 1u : 2745024u));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void TreasureConsumesItsIndependentUseAtStartWithoutDeletingInventoryAndCancellationDoesNotRefund(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Items.Add(new BattleItem { Id = 6119, Count = 1 });
            scenario.TreasureUses.Add(new BattleItem { Id = 6119, Count = 1 });
            var item = new BattleAbilityData { Id = 6119, IsItem = true, IsTreasure = true, ItemType = 2, Range = BattleTargetRange.OpponentSingle };
            BattleDefinitions definitions = Definitions(scenario, new[] { item });
            BattleSession session = new(new BattleSetup(scenario), new Catalog(), new ReadyRules(), definitions);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "E", 6119)), Is.True);
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(1));
            Assert.That(session.TreasureUses.Single().Count, Is.EqualTo(1));
            Steps(session, 1);
            Assert.That(session.TreasureUses.Single().Count, Is.Zero);
            Assert.That(session.CancelAction("A"), Is.True);
            Steps(session);
            var replay = BattleReplay.Play(new BattleSetup(scenario), new Catalog(), session.Inputs, session.Tick, new ReadyRules(), definitions);
            Assert.That(replay.TreasureUses.Single().Count, Is.Zero);
            Assert.That(replay.Inventory.Single().Count, Is.EqualTo(1));
            Assert.That(scenario.TreasureUses.Single().Count, Is.EqualTo(1));
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.TreasureUseChanged), Is.EqualTo(1));
        }

        [TestCase("PAL3", false)]
        [TestCase("PAL3A", false)]
        [TestCase("PAL3", true)]
        [TestCase("PAL3A", true)]
        public void CancellingAnItemBeforeTheFirstSystemPassRetainsItsStockAndUseCounter(string variant, bool treasure)
        {
            BattleScenario scenario = Scenario(variant);
            int id = treasure ? 6119 : 6201;
            scenario.Items.Add(new BattleItem { Id = id, Count = 1 });
            if (treasure)
                scenario.TreasureUses.Add(new BattleItem { Id = id, Count = 1 });
            var item = new BattleAbilityData { Id = id, IsItem = true, IsTreasure = treasure, ItemType = 2, Range = BattleTargetRange.OpponentSingle };
            BattleSession session = Session(scenario, new[] { item });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "E", id)), Is.True);
            Assert.That(session.CancelAction("A"), Is.True);
            Steps(session, 10);
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(1));
            if (treasure)
                Assert.That(session.TreasureUses.Single().Count, Is.EqualTo(1));
            Assert.That(session.Events.Any(entry => entry.Kind is BattleEventKind.ItemChanged or BattleEventKind.TreasureUseChanged), Is.False);
        }

        [Test]
        public void Pal3aHasNoPoisonPearlResourceAndTreasureSnapshotsRejectDuplicateOrOutOfByteRangeCounters()
        {
            BattleScenario scenario = Scenario("PAL3A");
            scenario.TreasureUses.Add(new BattleItem { Id = 6125, Count = 1 });
            Assert.That(scenario.Validate(), Is.Not.Empty);
            scenario.TreasureUses[0] = new BattleItem { Id = 6119, Count = 256 };
            Assert.That(scenario.Validate(), Is.Not.Empty);
            scenario.TreasureUses[0].Count = 1;
            scenario.TreasureUses.Add(scenario.TreasureUses[0].Copy());
            Assert.That(scenario.Validate(), Is.Not.Empty);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void StealUsesIndependentInstancePoolsMoneyThenItemsAndReplaysTheNativeTwoRollVector(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.Add(Participant("E2", BattleSide.Enemy, BattleSlot.Fire));
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.Steal, value: 0);
            Learn(scenario.Participants[0], ability.Id);
            var actors = new[] { "E", "E2" }.Select(id => new BattleActorData { InstanceId = id, StealableMoney = 100, StealableItemId = 6201, StealableItemCount = 7 }).ToArray();
            BattleDefinitions definitions = Definitions(scenario, new[] { ability }, actors);
            BattleSession session = new(new BattleSetup(scenario), new Catalog(), new ReadyRules(), definitions);
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4101)), Is.True);
            Steps(session);
            Assert.That(session.Money, Is.EqualTo(42));
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(2));
            Assert.That(session.StealPools.Single(pool => pool.Actor == "E").Money, Is.EqualTo(58));
            Assert.That(session.StealPools.Single(pool => pool.Actor == "E").ItemCount, Is.EqualTo(5));
            Assert.That(session.StealPools.Single(pool => pool.Actor == "E2").Money, Is.EqualTo(100));
            Assert.That(session.Events.Any(entry => entry.Kind == BattleEventKind.NumberShown && entry.Resource == 10), Is.False);
            Assert.That(session.Events.Last().RandomState, Is.EqualTo(3357800067u));
            BattleSession replay = BattleReplay.Play(new BattleSetup(scenario), new Catalog(), session.Inputs, session.Tick, new ReadyRules(), definitions);
            Assert.That(replay.Money, Is.EqualTo(session.Money));
            Assert.That(replay.StealPools.Single(pool => pool.Actor == "E").ItemCount, Is.EqualTo(5));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void AttackStealPassiveUsesThePostHitProbabilityThenMoneyAndItemRolls(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Seed = 494;
            var glove = new BattleEquipmentDefinition(new BattleEquipmentData { Id = 8130, Slot = 4, AttackStealPercent = 5 });
            BattleSession session = Session(scenario, Array.Empty<BattleAbilityData>(),
                new BattleActorData { InstanceId = "A", Identity = 0, Equipment = new[] { glove } },
                new BattleActorData { InstanceId = "E", StealableMoney = 100, StealableItemId = 6201, StealableItemCount = 7 });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Attack, "E")), Is.True);
            Steps(session);
            Assert.That(session.Money, Is.EqualTo(16));
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(6));
            Assert.That(session.Events.Last().RandomState, Is.EqualTo(3346129948u));
        }

        [TestCase("PAL3", 0)]
        [TestCase("PAL3A", 6)]
        public void EnemyItemTheftUsesTheOrderedRecoveryEntryPoolAndVariantSpecificRemovalQuantity(string variant, int remaining)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Seed = 494;
            scenario.Items.AddRange(new[] { new BattleItem { Id = 6202, Count = 3 }, new BattleItem { Id = 6113, Count = 5 }, new BattleItem { Id = 6201, Count = 7 } });
            BattleAbilityData[] items = new[] { 6201, 6202, 6113 }.Select(id => new BattleAbilityData
            {
                Id = id,
                IsItem = true,
                ItemType = id == 6113 ? 2 : 1,
                Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, 1) }
            }).ToArray();
            BattleSession session = Session(scenario, items, new BattleActorData { InstanceId = "E", NormalAttackMode = 914 });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Defend)), Is.True);
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            Steps(session);
            Assert.That(session.Inventory.FirstOrDefault(item => item.Id == 6201)?.Count ?? 0, Is.EqualTo(remaining));
            Assert.That(session.Inventory.Single(item => item.Id == 6202).Count, Is.EqualTo(3));
            Assert.That(session.Inventory.Single(item => item.Id == 6113).Count, Is.EqualTo(5));
            Assert.That(session.InventoryEntries.First().Id, Is.EqualTo(6202));
            Assert.That(session.Events.Last().RandomState, Is.EqualTo(1652494221u));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void TreasureWithoutAnExplicitUseSnapshotIsRejectedWithoutConsumingInventory(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Items.Add(new BattleItem { Id = 6119, Count = 1 });
            var item = new BattleAbilityData { Id = 6119, IsItem = true, IsTreasure = true, ItemType = 2, Range = BattleTargetRange.OpponentSingle };
            BattleSession session = Session(scenario, new[] { item });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "E", 6119)), Is.False);
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(1));
            Assert.That(session.Events.Any(entry => entry.Kind == BattleEventKind.TreasureUseChanged), Is.False);
        }

        [TestCase(false, 0, -100, 0)]
        [TestCase(false, 5, -95, 5)]
        [TestCase(false, 100, 0, 100)]
        [TestCase(true, 5, -45, 5)]
        [TestCase(true, 100, 0, 50)]
        public void NativeMoneyShieldVectorsApplyAfterGuardAndUseMoneyBeforeHp(bool guard, int money, int remaining, int paid)
        {
            int request = guard ? -50 : -100;
            Assert.That(BattleSpecialRules.ShieldedHpRequest(request, money, out int payment), Is.EqualTo(remaining));
            Assert.That(payment, Is.EqualTo(paid));
        }

        [TestCase(1000)]
        [TestCase(10)]
        [TestCase(0)]
        public void MoneyShieldShowsOnlyTheAmountPaidAndAnyUncoveredDamage(int money)
        {
            BattleSession session = AttackCastingActorWithMoneyShield(money, 1);
            Steps(session, 3);
            BattleEvent[] numbers = session.Events.Where(entry => entry.Kind == BattleEventKind.NumberShown).ToArray();
            Assert.That(numbers.All(entry => entry.Target == "A"), Is.True);
            int paid = money - session.Money;
            Assert.That(numbers.Where(entry => entry.Resource == 10).Select(entry => entry.RequestedDelta),
                Is.EqualTo(money > 0 ? new[] { -paid } : Array.Empty<int>()));
            if (money == 1000)
            {
                Assert.That(paid, Is.Positive);
                Assert.That(Actor(session, "A").Hp, Is.EqualTo(1));
                Assert.That(numbers.Single().DurationSeconds, Is.EqualTo(3f));
            }
            else
            {
                Assert.That(session.Money, Is.Zero);
                Assert.That(Actor(session, "A").Hp, Is.Zero);
                BattleEvent hit = session.Events.Single(entry => entry.Kind == BattleEventKind.Hit);
                Assert.That(numbers.Single(entry => entry.Resource == 0).RequestedDelta, Is.EqualTo(hit.RequestedDelta + paid));
            }
        }

        private static BattleSession AttackCastingActorWithMoneyShield(int money, int hp)
        {
            BattleScenario scenario = Scenario();
            scenario.Money = money;
            scenario.Participants[0].Vitals[0] = hp;
            var ability = new BattleAbilityData { Id = 301, IsMagic = true, Range = BattleTargetRange.OpponentSingle };
            Learn(scenario.Participants[0], 301, 1);
            BattleSession session = Session(scenario, new[] { ability }, new BattleActorData { InstanceId = "A", Identity = 0, MoneyShield = true });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            return session;
        }

        [Test]
        public void MoneyShieldPreventsHpAndSleepChangesButThePhysicalSecondSlotInterruptPrecedesPayment()
        {
            BattleSession session = AttackCastingActorWithMoneyShield(1000, 500);
            Steps(session);
            Assert.That(Actor(session, "A").Hp, Is.EqualTo(500));
            Assert.That(Actor(session, "A").CurrentAction, Is.Null);
            Assert.That(Actor(session, "A").Gauge, Is.GreaterThanOrEqualTo(5750));
            Assert.That(session.Money, Is.LessThan(1000));
        }

        [TestCase("PAL3", 415139642u)]
        [TestCase("PAL3A", 3357800067u)]
        public void StartupInvisibilityRollFollowsEveryInitialGaugeAndDuplicateCharmsStillRollOnce(string variant, uint seedAfter)
        {
            BattleScenario scenario = Scenario(variant);
            var charm = new BattleEquipmentDefinition(new BattleEquipmentData { Id = 8114, Slot = 4, StartupInvisibility = true });
            BattleDefinitions definitions = Definitions(scenario, Array.Empty<BattleAbilityData>(), new BattleActorData { InstanceId = "A", Identity = 0, Equipment = new[] { charm, charm } });
            var session = new BattleSession(new BattleSetup(scenario), new Catalog(), new BattleBasicRules(), definitions);
            Assert.That(Actor(session, "A").Gauge, Is.EqualTo(1955));
            Assert.That(Actor(session, "E").Gauge, Is.EqualTo(2517));
            Assert.That(session.Events.Last().RandomState, Is.EqualTo(seedAfter));
            Assert.That(Actor(session, "A").States, Is.Empty);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void StealDualRewardShowsActualMoneyAndItemNameWithoutDuplicateGrantOrRngChange(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.Steal, value: 0);
            var item = new BattleAbilityData { Id = 6201, Name = "止血草", IsItem = true, ItemType = 1 };
            Learn(scenario.Participants[0], ability.Id);
            BattleDefinitions definitions = Definitions(scenario, new[] { ability, item },
                new BattleActorData { InstanceId = "E", StealableMoney = 100, StealableItemId = 6201, StealableItemCount = 7 });
            var setup = new BattleSetup(scenario);
            var session = new BattleSession(setup, new Catalog(), new ReadyRules(), definitions);
            session.SetAutomatic(BattleSide.Enemy, false);

            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4101)), Is.True);
            Steps(session);

            Assert.That(session.Money, Is.EqualTo(42));
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(2));
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.ResourceChanged && entry.Resource == 10), Is.EqualTo(1));
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.ItemChanged && entry.AbilityId == 6201), Is.EqualTo(1));
            Assert.That(session.Events.Last().RandomState, Is.EqualTo(3357800067u));
            Assert.That(session.StageTasks.All(task => task.Kind == "ability"), Is.True);

            BattleStageMessageSnapshot message = session.StageMessages.Single();
            Assert.That(message.Kind, Is.EqualTo(BattleStageMessageKind.ResultGetItem));
            Assert.That(message.AllowTrail, Is.True);
            Assert.That(message.Text, Is.EqualTo("得到 42 文钱\n得到 止血草 2"));

            // Replay at the same tick produces the exact same message, pool, and rewards.
            BattleSession replay = BattleReplay.Play(setup, new Catalog(), session.Inputs, session.Tick, new ReadyRules(), definitions);
            Assert.That(replay.StageMessages.Single().Text, Is.EqualTo(message.Text));
            Assert.That(replay.Money, Is.EqualTo(42));
            Assert.That(replay.Inventory.Single().Count, Is.EqualTo(2));

            // After the ability task completes, the stage queue empties while steal feedback stays visible for 3.0s without re-granting.
            for (int index = 0; index < 10; index++)
                session.Step();
            Assert.That(session.StageTasks, Is.Empty);
            Assert.That(session.StageMessages.Single().Text, Is.EqualTo("得到 42 文钱\n得到 止血草 2"));

            for (int index = 10; index < 150; index++)
                session.Step();
            Assert.That(session.StageMessages.Single().Text, Is.EqualTo("得到 42 文钱\n得到 止血草 2"));
            Assert.That(session.Money, Is.EqualTo(42));
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(2));

            session.Step();
            Assert.That(session.StageMessages, Is.Empty);
            Assert.That(session.StageMessageReferences, Is.Empty);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void AttackStealPassiveShowsResultMessageWithoutChangingRngOrGrantingTwice(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Seed = 494;
            var glove = new BattleEquipmentDefinition(new BattleEquipmentData { Id = 8130, Slot = 4, AttackStealPercent = 5 });
            var item = new BattleAbilityData { Id = 6201, Name = "天仙玉露", IsItem = true, ItemType = 1 };
            BattleSession session = Session(scenario, new[] { item },
                new BattleActorData { InstanceId = "A", Identity = 0, Equipment = new[] { glove } },
                new BattleActorData { InstanceId = "E", StealableMoney = 100, StealableItemId = 6201, StealableItemCount = 7 });

            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Attack, "E")), Is.True);
            Steps(session);

            Assert.That(session.Money, Is.EqualTo(16));
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(6));
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.ResourceChanged && entry.Resource == 10), Is.EqualTo(1));
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.ItemChanged && entry.AbilityId == 6201), Is.EqualTo(1));
            Assert.That(session.Events.Last().RandomState, Is.EqualTo(3346129948u));

            BattleStageMessageSnapshot message = session.StageMessages.Single();
            Assert.That(message.Kind, Is.EqualTo(BattleStageMessageKind.ResultGetItem));
            Assert.That(message.Text, Is.EqualTo("得到 16 文钱\n得到 天仙玉露 6"));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void EmptyStealPoolShowsClearFailureMessageForSkillAndAttackPassive(string variant)
        {
            BattleScenario skillScenario = Scenario(variant);
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.Steal, value: 0);
            Learn(skillScenario.Participants[0], ability.Id);
            BattleSession skillSession = Session(skillScenario, new[] { ability },
                new BattleActorData { InstanceId = "E", StealableMoney = 0, StealableItemId = 0, StealableItemCount = 0 });

            Assert.That(skillSession.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4101)), Is.True);
            Steps(skillSession);
            Assert.That(skillSession.Events.Any(entry => entry.Kind == BattleEventKind.Miss), Is.True);
            Assert.That(skillSession.StageMessages.Single().Kind, Is.EqualTo(BattleStageMessageKind.ResultGetItem));
            Assert.That(skillSession.StageMessages.Single().Text, Is.EqualTo("未偷到任何物品"));
            Assert.That(skillSession.Money, Is.Zero);
            Assert.That(skillSession.Inventory, Is.Empty);

            BattleScenario passiveScenario = Scenario(variant);
            passiveScenario.Seed = 494;
            var glove = new BattleEquipmentDefinition(new BattleEquipmentData { Id = 8130, Slot = 4, AttackStealPercent = 5 });
            BattleSession passiveSession = Session(passiveScenario, Array.Empty<BattleAbilityData>(),
                new BattleActorData { InstanceId = "A", Identity = 0, Equipment = new[] { glove } },
                new BattleActorData { InstanceId = "E", StealableMoney = 0, StealableItemId = 0, StealableItemCount = 0 });

            Assert.That(passiveSession.Submit(new BattleCommand("A", BattleAction.Attack, "E")), Is.True);
            Steps(passiveSession);
            Assert.That(passiveSession.Events.Any(entry => entry.Kind == BattleEventKind.Miss), Is.True);
            Assert.That(passiveSession.StageMessages.Single().Kind, Is.EqualTo(BattleStageMessageKind.ResultGetItem));
            Assert.That(passiveSession.StageMessages.Single().Text, Is.EqualTo("未偷到任何物品"));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void StealFeedbackReportsActualIncreaseUnderInventoryAndMoneyCaps(string variant)
        {
            BattleAbilityData ability = Technique(variant, BattleSpecialHandler.Steal, value: 0);
            var item = new BattleAbilityData { Id = 6201, Name = "止血草", IsItem = true, ItemType = 1 };

            BattleSession RunSteal(int initialMoney, int initialItemCount, int stealMoney, int stealItemCount)
            {
                BattleScenario scenario = Scenario(variant);
                scenario.Money = initialMoney;
                if (initialItemCount > 0)
                    scenario.Items.Add(new BattleItem { Id = 6201, Count = initialItemCount });
                Learn(scenario.Participants[0], ability.Id);
                BattleSession session = Session(scenario, new[] { ability, item },
                    new BattleActorData
                    {
                        InstanceId = "E",
                        StealableMoney = stealMoney,
                        StealableItemId = stealItemCount > 0 ? 6201 : 0,
                        StealableItemCount = stealItemCount
                    });
                Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4101)), Is.True);
                Steps(session);
                return session;
            }

            // Item already at 99 cap: actual increase is 0, must never falsely report obtaining it.
            BattleSession fullItem = RunSteal(0, 99, 0, 7);
            Assert.That(fullItem.Inventory.Single().Count, Is.EqualTo(99));
            Assert.That(fullItem.StageMessages.Single().Text, Is.EqualTo("止血草已达上限，未获得"));
            Assert.That(fullItem.StageMessages.Single().Text, Does.Not.Contain("得到"));

            // Item at 98: requested 7, actual increase is 1.
            BattleSession partialItem = RunSteal(0, 98, 0, 7);
            Assert.That(partialItem.Inventory.Single().Count, Is.EqualTo(99));
            Assert.That(partialItem.StageMessages.Single().Text, Is.EqualTo("得到 止血草 1（已达上限）"));

            // Money already at int.MaxValue cap: actual increase is 0.
            BattleSession fullMoney = RunSteal(int.MaxValue, 0, 100, 0);
            Assert.That(fullMoney.Money, Is.EqualTo(int.MaxValue));
            Assert.That(fullMoney.StageMessages.Single().Text, Is.EqualTo("金钱已达上限，未获得"));
            Assert.That(fullMoney.StageMessages.Single().Text, Does.Not.Contain("得到"));

            // Money at int.MaxValue - 5: requested 42, actual increase is 5.
            BattleSession partialMoney = RunSteal(int.MaxValue - 5, 0, 100, 0);
            Assert.That(partialMoney.Money, Is.EqualTo(int.MaxValue));
            Assert.That(partialMoney.StageMessages.Single().Text, Is.EqualTo("得到 5 文钱（已达上限）"));

            // Dual steal: money succeeds normally (42), item capped at 99 (0).
            BattleSession moneyOkItemFull = RunSteal(0, 99, 100, 7);
            Assert.That(moneyOkItemFull.Money, Is.EqualTo(42));
            Assert.That(moneyOkItemFull.Inventory.Single().Count, Is.EqualTo(99));
            Assert.That(moneyOkItemFull.StageMessages.Single().Text, Is.EqualTo("得到 42 文钱\n止血草已达上限，未获得"));

            // Dual steal: both money and item capped at 0 actual gain.
            BattleSession bothFull = RunSteal(int.MaxValue, 99, 100, 7);
            Assert.That(bothFull.Money, Is.EqualTo(int.MaxValue));
            Assert.That(bothFull.Inventory.Single().Count, Is.EqualTo(99));
            Assert.That(bothFull.StageMessages.Single().Text, Is.EqualTo("金钱已达上限，未获得\n止血草已达上限，未获得"));
            Assert.That(bothFull.StageMessages.Single().Text, Does.Not.Contain("得到"));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void StealFeedbackClearsImmediatelyOnSettlementAndAbortWithoutResidue(string variant)
        {
            BattleScenario lethalScenario = Scenario(variant);
            lethalScenario.Participants[1].Vitals[0] = 10;
            BattleAbilityData lethalSteal = Technique(variant, BattleSpecialHandler.Steal, value: -50);
            var item = new BattleAbilityData { Id = 6201, Name = "止血草", IsItem = true, ItemType = 1 };
            Learn(lethalScenario.Participants[0], lethalSteal.Id);
            BattleSession lethalSession = Session(lethalScenario, new[] { lethalSteal, item },
                new BattleActorData { InstanceId = "E", StealableMoney = 100, StealableItemId = 6201, StealableItemCount = 7 });

            Assert.That(lethalSession.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4101)), Is.True);
            for (int index = 0; index < 200 && lethalSession.Status == BattleSessionStatus.Running; index++)
                lethalSession.Step();
            Assert.That(lethalSession.Status, Is.EqualTo(BattleSessionStatus.Completed));
            Assert.That(lethalSession.StageMessages, Is.Empty);
            Assert.That(lethalSession.StageMessageReferences, Is.Empty);

            BattleScenario abortScenario = Scenario(variant);
            BattleAbilityData steal = Technique(variant, BattleSpecialHandler.Steal, value: 0);
            Learn(abortScenario.Participants[0], steal.Id);
            BattleSession abortSession = Session(abortScenario, new[] { steal, item },
                new BattleActorData { InstanceId = "E", StealableMoney = 100, StealableItemId = 6201, StealableItemCount = 7 });

            Assert.That(abortSession.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4101)), Is.True);
            Steps(abortSession);
            Assert.That(abortSession.StageMessages.Count, Is.EqualTo(1));
            abortSession.Abort();
            Assert.That(abortSession.StageMessages, Is.Empty);
            Assert.That(abortSession.StageMessageReferences, Is.Empty);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void SameTickAoeAttackStealQueuesSuccessBeforeEmptyPoolWithoutDuplicateGrantOrRngChange(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.Add(Participant("E2", BattleSide.Enemy, BattleSlot.Fire));
            var glove = new BattleEquipmentDefinition(new BattleEquipmentData { Id = 8130, Slot = 4, AttackStealPercent = 100 });
            var item = new BattleAbilityData { Id = 6201, Name = "天仙玉露", IsItem = true, ItemType = 1 };
            BattleDefinitions definitions = Definitions(scenario, new[] { item },
                new BattleActorData { InstanceId = "A", Identity = 0, NormalAttackRange = BattleTargetRange.OpponentAll, Equipment = new[] { glove } },
                new BattleActorData { InstanceId = "E", StealableMoney = 100, StealableItemId = 6201, StealableItemCount = 7 },
                new BattleActorData { InstanceId = "E2", StealableMoney = 0, StealableItemId = 0, StealableItemCount = 0 });
            var setup = new BattleSetup(scenario);
            var session = new BattleSession(setup, new Catalog(), new ReadyRules(), definitions);
            session.SetAutomatic(BattleSide.Ally, false);
            session.SetAutomatic(BattleSide.Enemy, false);

            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Attack, "E")), Is.True);
            Steps(session);

            // Both targets resolved steal on the exact same tick: E succeeded, E2 missed on an empty pool.
            BattleEvent[] poolChanges = session.Events.Where(entry => entry.Kind == BattleEventKind.StealPoolChanged && entry.Target == "E").ToArray();
            BattleEvent emptyMiss = session.Events.Single(entry => entry.Kind == BattleEventKind.Miss && entry.Target == "E2" &&
                entry.Detail == "nothing remains in the independent stealable pool");
            Assert.That(poolChanges, Is.Not.Empty);
            Assert.That(poolChanges.All(entry => entry.Tick == emptyMiss.Tick), Is.True);

            int stolenMoney = session.Money;
            int stolenItemCount = session.Inventory.SingleOrDefault(entry => entry.Id == 6201)?.Count ?? 0;
            Assert.That(stolenMoney > 0 || stolenItemCount > 0, Is.True);
            string expectedSuccessText = string.Join("\n", new[]
            {
                stolenMoney > 0 ? $"得到 {stolenMoney} 文钱" : null,
                stolenItemCount > 0 ? stolenItemCount == 1 ? "得到 天仙玉露" : $"得到 天仙玉露 {stolenItemCount}" : null
            }.Where(line => line != null));

            long stealTick = session.SimulationTick;
            var random = (BattleRandom)typeof(BattleSession).GetField("_random", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
            uint randomAfterSteal = random.State;
            Assert.That(randomAfterSteal, Is.EqualTo(variant == "PAL3" ? 3750785579u : 1924036713u));
            int moneyEventCount = session.Events.Count(entry => entry.Kind == BattleEventKind.ResourceChanged && entry.Resource == 10);
            int itemEventCount = session.Events.Count(entry => entry.Kind == BattleEventKind.ItemChanged && entry.AbilityId == 6201);
            int expectedPoolMoney = session.StealPools.Single(pool => pool.Actor == "E").Money;
            int expectedPoolItems = session.StealPools.Single(pool => pool.Actor == "E").ItemCount;

            // Target 1's reward must be displayed first (never overwritten by Target 2's empty-pool miss).
            BattleStageMessageSnapshot firstMessage = session.StageMessages.Single();
            Assert.That(firstMessage.Kind, Is.EqualTo(BattleStageMessageKind.ResultGetItem));
            Assert.That(firstMessage.AllowTrail, Is.True);
            Assert.That(firstMessage.Text, Is.EqualTo(expectedSuccessText));
            long firstRefId = firstMessage.ReferenceId;
            Assert.That(PendingResultStageMessageCount(session), Is.EqualTo(1));

            // The two physical hit damage numbers activate on the next tick and consume their display offsets;
            // capture the RNG baseline right after so we prove message expiry/queue promotion never consumes RNG.
            session.Step();
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.NumberShown), Is.EqualTo(2));
            uint randomAfterNumbers = random.State;

            // First message stays visible across its full 3.0s window (150 simulation ticks).
            for (int index = 1; index < 150; index++)
                session.Step();
            Assert.That(session.SimulationTick, Is.EqualTo(stealTick + 150));
            Assert.That(session.StageMessages.Single().ReferenceId, Is.EqualTo(firstRefId));
            Assert.That(session.StageMessages.Single().Text, Is.EqualTo(expectedSuccessText));
            Assert.That(PendingResultStageMessageCount(session), Is.EqualTo(1));
            Assert.That(random.State, Is.EqualTo(randomAfterNumbers));

            // On the next tick (3.02s), the first expires and Target 2's empty-pool message starts its own 3.0s window.
            session.Step();
            Assert.That(session.SimulationTick, Is.EqualTo(stealTick + 151));
            BattleStageMessageSnapshot secondMessage = session.StageMessages.Single();
            Assert.That(secondMessage.Kind, Is.EqualTo(BattleStageMessageKind.ResultGetItem));
            Assert.That(secondMessage.ReferenceId, Is.GreaterThan(firstRefId));
            Assert.That(secondMessage.Text, Is.EqualTo("未偷到任何物品"));
            Assert.That(PendingResultStageMessageCount(session), Is.Zero);
            Assert.That(random.State, Is.EqualTo(randomAfterNumbers));
            long secondRefId = secondMessage.ReferenceId;

            for (int index = 0; index < 150; index++)
                session.Step();
            Assert.That(session.SimulationTick, Is.EqualTo(stealTick + 301));
            Assert.That(session.StageMessages.Single().ReferenceId, Is.EqualTo(secondRefId));
            Assert.That(session.StageMessages.Single().Text, Is.EqualTo("未偷到任何物品"));
            Assert.That(random.State, Is.EqualTo(randomAfterNumbers));

            // After Target 2's 3.0s window ends, both active and queued state are completely empty.
            session.Step();
            Assert.That(session.SimulationTick, Is.EqualTo(stealTick + 302));
            Assert.That(session.StageMessages, Is.Empty);
            Assert.That(session.StageMessageReferences, Is.Empty);
            Assert.That(PendingResultStageMessageCount(session), Is.Zero);
            Assert.That(ActiveStealStageMessageOwner(session), Is.Null);

            // No duplicate reward grants, no pool drift, and zero RNG changes across queued playback.
            Assert.That(session.Money, Is.EqualTo(stolenMoney));
            Assert.That(session.Inventory.SingleOrDefault(entry => entry.Id == 6201)?.Count ?? 0, Is.EqualTo(stolenItemCount));
            Assert.That(session.StealPools.Single(pool => pool.Actor == "E").Money, Is.EqualTo(expectedPoolMoney));
            Assert.That(session.StealPools.Single(pool => pool.Actor == "E").ItemCount, Is.EqualTo(expectedPoolItems));
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.ResourceChanged && entry.Resource == 10), Is.EqualTo(moneyEventCount));
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.ItemChanged && entry.AbilityId == 6201), Is.EqualTo(itemEventCount));
            Assert.That(random.State, Is.EqualTo(randomAfterNumbers));

            // Replay reproduces the exact queued messages at each boundary tick.
            BattleSession replayFirst = BattleReplay.Play(setup, new Catalog(), session.Inputs, stealTick, new ReadyRules(), definitions);
            Assert.That(replayFirst.StageMessages.Single().Text, Is.EqualTo(expectedSuccessText));
            BattleSession replaySecond = BattleReplay.Play(setup, new Catalog(), session.Inputs, stealTick + 151, new ReadyRules(), definitions);
            Assert.That(replaySecond.StageMessages.Single().Text, Is.EqualTo("未偷到任何物品"));
            BattleSession replayEnd = BattleReplay.Play(setup, new Catalog(), session.Inputs, stealTick + 302, new ReadyRules(), definitions);
            Assert.That(replayEnd.StageMessages, Is.Empty);
            Assert.That(replayEnd.Money, Is.EqualTo(stolenMoney));
            Assert.That(replayEnd.Inventory.SingleOrDefault(entry => entry.Id == 6201)?.Count ?? 0, Is.EqualTo(stolenItemCount));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void SameTickAoeAttackStealClearsQueuedMessagesOnLethalSettlementAndAbort(string variant)
        {
            var glove = new BattleEquipmentDefinition(new BattleEquipmentData { Id = 8130, Slot = 4, AttackStealPercent = 100 });
            var item = new BattleAbilityData { Id = 6201, Name = "天仙玉露", IsItem = true, ItemType = 1 };

            BattleSession CreateAoeSession(int enemyHp)
            {
                BattleScenario scenario = Scenario(variant);
                scenario.Participants[1].Vitals[0] = enemyHp;
                scenario.Participants.Add(Participant("E2", BattleSide.Enemy, BattleSlot.Fire, enemyHp));
                BattleSession created = Session(scenario, new[] { item },
                    new BattleActorData { InstanceId = "A", Identity = 0, NormalAttackRange = BattleTargetRange.OpponentAll, Equipment = new[] { glove } },
                    new BattleActorData { InstanceId = "E", StealableMoney = 100, StealableItemId = 6201, StealableItemCount = 7 },
                    new BattleActorData { InstanceId = "E2", StealableMoney = 0, StealableItemId = 0, StealableItemCount = 0 });
                created.SetAutomatic(BattleSide.Ally, false);
                created.SetAutomatic(BattleSide.Enemy, false);
                return created;
            }

            // Lethal AoE attack queues 2 steal messages and immediately clears active + pending on settlement.
            BattleSession lethalSession = CreateAoeSession(1);
            Assert.That(lethalSession.Submit(new BattleCommand("A", BattleAction.Attack, "E")), Is.True);
            Steps(lethalSession);
            Assert.That(lethalSession.StageMessages.Count, Is.EqualTo(1));
            Assert.That(PendingResultStageMessageCount(lethalSession), Is.EqualTo(1));
            for (int index = 0; index < 200 && lethalSession.Status == BattleSessionStatus.Running; index++)
                lethalSession.Step();
            Assert.That(lethalSession.Status, Is.EqualTo(BattleSessionStatus.Completed));
            Assert.That(lethalSession.StageMessages, Is.Empty);
            Assert.That(lethalSession.StageMessageReferences, Is.Empty);
            Assert.That(PendingResultStageMessageCount(lethalSession), Is.Zero);
            Assert.That(ActiveStealStageMessageOwner(lethalSession), Is.Null);

            // Abort while a second steal message is pending clears both active and queued entries immediately.
            BattleSession abortSession = CreateAoeSession(500);
            Assert.That(abortSession.Submit(new BattleCommand("A", BattleAction.Attack, "E")), Is.True);
            Steps(abortSession);
            Assert.That(abortSession.StageMessages.Count, Is.EqualTo(1));
            Assert.That(PendingResultStageMessageCount(abortSession), Is.EqualTo(1));
            abortSession.Abort();
            Assert.That(abortSession.StageMessages, Is.Empty);
            Assert.That(abortSession.StageMessageReferences, Is.Empty);
            Assert.That(PendingResultStageMessageCount(abortSession), Is.Zero);
            Assert.That(ActiveStealStageMessageOwner(abortSession), Is.Null);
        }

        private static int PendingResultStageMessageCount(BattleSession session)
        {
            var queue = (Queue<(BattleSide Side, string Text)>)typeof(BattleSession)
                .GetField("_pendingResultStageMessages", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(session);
            return queue.Count;
        }

        private static object ActiveStealStageMessageOwner(BattleSession session) =>
            typeof(BattleSession)
                .GetField("_stealStageMessageOwner", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(session);
    }
}
