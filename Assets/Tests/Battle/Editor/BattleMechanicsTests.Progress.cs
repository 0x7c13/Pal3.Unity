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

    public sealed partial class BattleMechanicsTests
    {
        [TestCase("PAL3A", BattleEncounter.AllyAmbush, 20)]
        [TestCase("PAL3A", BattleEncounter.EnemyAmbush, 21)]
        [TestCase("PAL3", BattleEncounter.AllyAmbush, 0)]
        public void ProgressConstructorSignalsAreVariantScopedAndOnlyTheirCallbackMayGrant(string variant, BattleEncounter encounter, int expected)
        {
            var scenario = Scenario(variant);
            scenario.Encounter = encounter;
            var signals = new List<BattleProgressSignal>();
            var session = new BattleSession(new BattleSetup(scenario), new Catalog(), progress: (current, signal) =>
            {
                signals.Add(signal);
                Assert.Throws<InvalidOperationException>(() => current.Abort());
                Assert.Throws<InvalidOperationException>(() => current.Fault("reentry"));
                Assert.Throws<InvalidOperationException>(() => current.Step());
                Assert.Throws<InvalidOperationException>(() => current.Advance(.02));
                Assert.Throws<InvalidOperationException>(() => current.Submit("A", BattleAction.Attack));
                Assert.That(current.GrantProgressItem(6601), Is.EqualTo(1));
            });
            Assert.That(signals.Select(signal => signal.Index), Is.EqualTo(expected == 0 ? Array.Empty<int>() : new[] { expected }));
            Assert.That(session.ProgressAwards.Count, Is.EqualTo(expected == 0 ? 0 : 1));
            Assert.Throws<InvalidOperationException>(() => session.GrantProgressItem(6601));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ConstructorOutcomeRewardsAreCapturedAndReplayNeverCallsTheLiveObserver(bool win)
        {
            var scenario = Scenario("PAL3A");
            scenario.Encounter = BattleEncounter.Normal;
            scenario.Participants[win ? 1 : 0].Vitals[0] = 0;
            var setup = new BattleSetup(scenario);
            var catalog = new Catalog();
            int liveCalls = 0;
            var session = new BattleSession(setup, catalog, progress: (current, signal) =>
            {
                liveCalls++;
                Assert.That(signal.Index, Is.EqualTo(18));
                Assert.That(signal.Kind, Is.EqualTo(win ? BattleProgressSignalKind.IncrementCounter : BattleProgressSignalKind.ResetCounter));
                current.GrantProgressItem(6612);
            });
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed));
            Assert.That(session.Result.Items.Single(item => item.Id == 6612).Count, Is.EqualTo(1));
            var replay = BattleReplay.Recreate(setup, catalog, session);
            Assert.That(liveCalls, Is.EqualTo(1));
            Assert.That(replay.Result.Items.Single(item => item.Id == 6612).Count, Is.EqualTo(1));
            Assert.That(replay.ProgressAwards.Select(award => award.Sequence), Is.EqualTo(new[] { 1L }));
            session.Step();
            Assert.That(liveCalls, Is.EqualTo(1));
        }

        [Test]
        public void ProgressVictoryAwardReplaysInsideTheFinalStepBeforeInventoryFreezes()
        {
            var scenario = Scenario("PAL3A");
            scenario.Encounter = BattleEncounter.Normal;
            scenario.Participants[0].Attributes[3] = 10000;
            int liveAwards = 0;
            var session = Session(scenario, Array.Empty<BattleAbilityData>(), progress: (current, signal) =>
            {
                if (signal.Index == 18 && signal.Kind == BattleProgressSignalKind.IncrementCounter)
                {
                    liveAwards++;
                    current.GrantProgressItem(6612);
                }
            });
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit("A", BattleAction.Attack, "E"), Is.True);
            Steps(session, 120);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed));
            var replay = BattleReplay.Recreate(new BattleSetup(scenario), new Catalog(), session);
            Assert.That(replay.Result.Items.Single(item => item.Id == 6612).Count, Is.EqualTo(1));
            Assert.That(liveAwards, Is.EqualTo(1));
            Assert.That(replay.Events.Select(entry => (entry.Tick, entry.Kind, entry.RandomState)),
                Is.EqualTo(session.Events.Select(entry => (entry.Tick, entry.Kind, entry.RandomState))));
        }

        [Test]
        public void ProgressReplayPlayRejectsAnIncorrectAwardQuantityOnTheTerminalTick()
        {
            var scenario = Scenario("PAL3A");
            scenario.Encounter = BattleEncounter.Normal;
            scenario.Participants[0].Attributes[3] = 10000;
            var setup = new BattleSetup(scenario);
            var catalog = new Catalog();
            var session = new BattleSession(setup, catalog, new ReadyRules(), progress: (current, signal) =>
            {
                if (signal.Index == 18)
                    current.GrantProgressItem(6612);
            });
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit("A", BattleAction.Attack, "E"), Is.True);
            while (session.Status == BattleSessionStatus.Running && session.Tick < 50)
                session.Step();
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed));
            var award = session.ProgressAwards.Single();
            Assert.That(award.ActualCount, Is.EqualTo(1));
            Assert.That(session.Events.Last(entry => entry.Kind == BattleEventKind.ItemChanged).Tick, Is.EqualTo(session.Tick));
            var corrupted = new[] { new BattleProgressAward(award.Sequence, award.ItemId, 0) };
            Assert.Throws<InvalidOperationException>(() => BattleReplay.Play(setup, catalog, session.Inputs, session.Tick,
                new ReadyRules(), progressAwards: corrupted));
        }

        [Test]
        public void AwardReceiptsPreserveFullStackAndRejectMissingOrInvalidReplayBoundaries()
        {
            var scenario = Scenario("PAL3A");
            scenario.Items.Add(new BattleItem { Id = 6601, Count = 99 });
            var setup = new BattleSetup(scenario);
            var catalog = new Catalog();
            BattleDefinitions definitions = new("PAL3A", scenario.DataFingerprint,
                Array.Empty<BattleAbilityDefinition>(), Array.Empty<BattleAbilityDefinition>(),
                scenario.Participants.Select(actor => new BattleActorDefinition(new BattleActorData
                {
                    InstanceId = actor.InstanceId,
                    Identity = actor.Side == BattleSide.Ally ? 0 : -1
                })));
            var session = new BattleSession(setup, catalog, definitions: definitions, progress: (current, _) => current.GrantProgressItem(6601));
            session.Abort();
            Assert.That(session.ProgressAwards.Single().ActualCount, Is.Zero);
            Assert.That(BattleReplay.Recreate(setup, catalog, session).Inventory.Single().Count, Is.EqualTo(99));
            Assert.Throws<ArgumentException>(() => BattleReplay.Play(setup, catalog, session.Inputs, session.Tick,
                definitions: definitions, progressAwards: new[] { default(BattleProgressAward) }));
            Assert.Throws<InvalidOperationException>(() => BattleReplay.Play(setup, catalog, session.Inputs, session.Tick,
                definitions: definitions, progressAwards: new[] { new BattleProgressAward(999, 6601, 0) }));
        }

        [TestCase(6201, 2)]
        [TestCase(6206, 3)]
        [TestCase(4106, 6)]
        [TestCase(4105, 7)]
        public void TargetProgressCountsZeroRecoveryPerAcceptedTarget(int id, int expected)
        {
            var scenario = Scenario("PAL3A");
            scenario.Participants.Add(Participant("B", BattleSide.Ally, BattleSlot.Fire));
            var ability = id >= 6000 ? Item(id, 0) : new BattleAbilityData { Id = id, SkillTypeId = 0 };
            ability.Range = BattleTargetRange.OwnAll;
            if (ability.IsItem)
                scenario.Items.Add(new BattleItem { Id = id, Count = 1 });
            else
                Learn(scenario.Participants[0], id);
            var signals = new List<BattleProgressSignal>();
            var session = Session(scenario, new[] { ability }, new[] { new BattleActorData { InstanceId = "B", Identity = 1 } },
                progress: (_, signal) => signals.Add(signal));
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit(new BattleCommand("A", ability.IsItem ? BattleAction.Item : BattleAction.Skill, "A", id)), Is.True);
            Steps(session, 30);
            Assert.That(signals.Count(signal => signal.Index == expected), Is.EqualTo(2));
            Assert.That(Actor(session, "A").Hp, Is.EqualTo(500));
            Assert.That(Actor(session, "B").Hp, Is.EqualTo(500));
        }

        [TestCase(0)]
        [TestCase(4)]
        public void PhysicalProgressIsPerWorkBeforeTargetsAndCriticalDoesNotRequireDamage(int identity)
        {
            var scenario = Scenario("PAL3A");
            scenario.Participants.Add(Participant("E2", BattleSide.Enemy, BattleSlot.Fire));
            scenario.Participants[0].Attributes[6] = 200;
            var signals = new List<BattleProgressSignal>();
            var session = Session(scenario, Array.Empty<BattleAbilityData>(), new[]
            {
                new BattleActorData { InstanceId = "A", Identity = identity, NormalAttackRange = BattleTargetRange.OpponentAll },
                new BattleActorData { InstanceId = "E", InitialStates = new[] { BattleState.Invisible } },
                new BattleActorData { InstanceId = "E2", InitialStates = new[] { BattleState.Invisible } }
            }, progress: (_, signal) => signals.Add(signal));
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit("A", BattleAction.Attack, "E"), Is.True);
            Steps(session, 30);
            Assert.That(signals.Count(signal => signal.Index == 8 + identity), Is.EqualTo(1));
            Assert.That(signals.Count(signal => signal.Index == 13 + identity), Is.EqualTo(1));
            Assert.That(Actor(session, "E").Hp, Is.EqualTo(500));
        }

        [Test]
        public void BattleMoneyBelowFiftyCountsAtItsMutationAndIgnoresAbortAsDefeat()
        {
            var scenario = Scenario("PAL3A");
            scenario.Money = 60;
            var ability = new BattleAbilityData
            {
                Id = 4501,
                SkillTypeId = 0,
                Range = BattleTargetRange.OwnSingle,
                Costs = new[] { new BattleCost(10, BattleValueMode.Absolute, 20) }
            };
            Learn(scenario.Participants[0], ability.Id);
            var signals = new List<BattleProgressSignal>();
            var session = Session(scenario, new[] { ability }, progress: (_, signal) => signals.Add(signal));
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "A", ability.Id)), Is.True);
            Steps(session, 30);
            Assert.That(session.Money, Is.EqualTo(40));
            Assert.That(signals.Count(signal => signal.Index == 1), Is.EqualTo(1));
            session.Abort();
            Assert.That(signals.Any(signal => signal.Index == 18), Is.False);
        }

        [Test]
        public void DeathAndCapturedEnemyProgressPrecedeResultInventoryAndRepeatedCheckDoesNotPublishTwice()
        {
            var scenario = Scenario("PAL3A");
            scenario.Participants[0].Attributes[3] = 10000;
            scenario.Participants[1].ActorId = 7412;
            var signals = new List<BattleProgressSignal>();
            var session = Session(scenario, Array.Empty<BattleAbilityData>(), progress: (current, signal) =>
            {
                signals.Add(signal);
                if (signal.Index == 22)
                    current.GrantProgressItem(6623);
            });
            ((HashSet<string>)typeof(BattleSession).GetField("_spiritCapturedActors", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session)).Add("E");
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit("A", BattleAction.Attack, "E"), Is.True);
            Steps(session, 120);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed));
            Assert.That(signals.Count(signal => signal.Index == 19), Is.EqualTo(1));
            Assert.That(signals.Count(signal => signal.Index == 18), Is.EqualTo(1));
            Assert.That(signals.Count(signal => signal.Index == 22), Is.EqualTo(1));
            Assert.That(session.Result.Items.Single(item => item.Id == 6623).Count, Is.EqualTo(1));
            Assert.That(signals.Select(signal => signal.Sequence), Is.EqualTo(Enumerable.Range(1, signals.Count).Select(value => (long)value)));
        }

        [TestCase(0, 1)]
        [TestCase(99, 0)]
        public void CaptureTitleRewardsStayInInventoryAndReplayWithoutBecomingMonsterLoot(int initialTitles, int awarded)
        {
            var scenario = Scenario("PAL3A");
            scenario.Participants[0].Attributes[3] = 10000;
            scenario.Participants[1].ActorId = 7412;
            if (initialTitles > 0)
                scenario.Items.Add(new BattleItem { Id = 6623, Count = initialTitles });
            var session = Session(scenario, Array.Empty<BattleAbilityData>(), new[]
            {
                new BattleActorData { InstanceId = "E", LootItem = 6201, LootCount = 2 },
            }, progress: (current, signal) =>
            {
                if (signal.Index == 22)
                    Assert.That(current.GrantProgressItem(6623), Is.EqualTo(awarded));
            });
            MarkCaptured(session);
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit("A", BattleAction.Attack, "E"), Is.True);
            Steps(session, 120);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed));
            Assert.That(session.Result.Items.Single(item => item.Id == 6623).Count, Is.EqualTo(initialTitles + awarded));
            Assert.That(session.Result.Loot.Select(item => (item.Id, item.Count)), Is.EqualTo(new[] { (6201, 2) }));
            var presentation = new BattleResultPresentation("PAL3A", session.Result, session.Events);
            Assert.That(presentation.Sequence.Where(step => step.Kind == BattleResultStepKind.Item)
                .Select(step => (step.Id, step.Value)), Is.EqualTo(new[] { (6201, 2) }));

            var replay = BattleReplay.Recreate(new BattleSetup(scenario), new Catalog(), session, onCreated: MarkCaptured);
            Assert.That(replay.Result.Items.Single(item => item.Id == 6623).Count, Is.EqualTo(initialTitles + awarded));
            Assert.That(replay.ProgressAwards.Single().ActualCount, Is.EqualTo(awarded));
            Assert.That(Trace(replay), Is.EqualTo(Trace(session)));

            static void MarkCaptured(BattleSession current) =>
                ((HashSet<string>)typeof(BattleSession).GetField("_spiritCapturedActors", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(current)).Add("E");
        }

        [Test]
        public void ProgressCallbackRefusesControlAndAiMutatorsBeforeSideEffects()
        {
            var scenario = Scenario("PAL3A");
            scenario.Encounter = BattleEncounter.AllyAmbush;
            var setup = new BattleSetup(scenario);
            var catalog = new Catalog();
            var definitions = new BattleDefinitions("PAL3A", scenario.DataFingerprint,
                Array.Empty<BattleAbilityDefinition>(), Array.Empty<BattleAbilityDefinition>(),
                scenario.Participants.Select(actor => new BattleActorDefinition(new BattleActorData
                {
                    InstanceId = actor.InstanceId,
                    Identity = actor.Side == BattleSide.Ally ? 0 : -1
                })));
            int callbacks = 0;
            var session = new BattleSession(setup, catalog, new ReadyRules(), definitions, progress: (current, signal) =>
            {
                callbacks++;
                Assert.That(signal.Index, Is.EqualTo(20));
                Assert.That(current.WaitingActor, Is.EqualTo("A"));
                Assert.That(current.IsAutomatic(BattleSide.Enemy), Is.True);
                Assert.That(current.IsAutomatic(BattleSide.Ally), Is.False);
                Assert.That(current.GetAiProfile("A"), Is.Zero);
                Assert.Throws<InvalidOperationException>(() => current.SetAutomatic(BattleSide.Enemy, false));
                Assert.Throws<InvalidOperationException>(() => current.SetAiProfile("A", 1));
                Assert.Throws<InvalidOperationException>(() => current.SetAiAutoOnly(true));
                Assert.Throws<InvalidOperationException>(() => current.CommitAiControl("A", 33));
                Assert.Throws<InvalidOperationException>(() => current.RequestAiNormal("A"));
                Assert.Throws<InvalidOperationException>(() => current.RequestAiRepeat("A"));
                Assert.That(current.Inputs, Is.Empty);
                Assert.That(current.GrantProgressItem(6601), Is.EqualTo(1));
            });
            Assert.That(callbacks, Is.EqualTo(1));
            Assert.That(session.Inputs, Is.Empty);
            Assert.That(session.IsAutomatic(BattleSide.Enemy), Is.True);
            Assert.That(session.IsAutomatic(BattleSide.Ally), Is.False);
            Assert.That(session.GetAiProfile("A"), Is.Zero);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(Actor(session, "A").Gauge, Is.EqualTo(BattleSession.FullGauge));
            Assert.That(session.ProgressAwards.Single().ItemId, Is.EqualTo(6601));
            var replayBefore = BattleReplay.Recreate(setup, catalog, session);
            Assert.That(replayBefore.Inputs, Is.Empty);
            Assert.That(replayBefore.Inventory.Single(item => item.Id == 6601).Count, Is.EqualTo(1));

            session.SetAutomatic(BattleSide.Enemy, false);
            session.SetAiProfile("A", 1);
            session.SetAiAutoOnly(true);
            session.SetAiAutoOnly(false);
            Assert.That(session.CommitAiControl("A", 33), Is.True);
            Assert.That(session.IsAutomatic(BattleSide.Enemy), Is.False);
            Assert.That(session.GetAiProfile("A"), Is.EqualTo(33));
            Assert.That(Actor(session, "A").Gauge, Is.Zero);
            var replayAfter = BattleReplay.Recreate(setup, catalog, session);
            Assert.That(replayAfter.GetAiProfile("A"), Is.EqualTo(33));
        }

        private sealed class FastGaugeReadyRules : IBattleRules
        {
            private readonly int _allyGaugePerStep;
            private readonly BattleBasicRules _original = new();

            public FastGaugeReadyRules(int allyGaugePerStep) => _allyGaugePerStep = allyGaugePerStep;

            public int InitialGauge(BattleParticipant actor, BattleEncounter encounter, BattleRandom random) =>
                actor.Side == BattleSide.Ally ? BattleSession.FullGauge : 0;

            public int GaugePerStep(BattleParticipant actor) =>
                actor.Side == BattleSide.Ally ? _allyGaugePerStep : 0;

            public PhysicalHit Hit(BattleParticipant source, BattleParticipant target, bool guarding, BattleRandom random,
                bool targetAtHome = true, int damageDivisor = 1) =>
                _original.Hit(source, target, guarding, random, targetAtHome, damageDivisor);
        }

        private static Exception CaptureException(Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }

        [Test]
        public void ProgressCallbackRefusesInspectMagicMenuAndAiRequestsWithPopulatedRepeatHistory()
        {
            var scenario = Scenario("PAL3A");
            scenario.Encounter = BattleEncounter.Normal;
            scenario.FiveSpiritElement = 1;
            scenario.FiveSpiritForce = 2;
            scenario.Participants.Add(Participant("B", BattleSide.Ally, BattleSlot.Fire));
            Learn(scenario.Participants[0], 318);
            Learn(scenario.Participants[2], 4106);
            var magic = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 318,
                ApplicableIdentities = new[] { 0 },
                SkillTypeId = 3,
                IsMagic = true,
                Range = BattleTargetRange.OwnSingle,
                ElementMask = 1
            });
            var triggerSkill = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 4106,
                SkillTypeId = 0,
                Range = BattleTargetRange.OwnSingle
            });
            var setup = new BattleSetup(scenario);
            var catalog = new Catalog();
            catalog.Timings[4106] = new AttackTiming(0, 25, new[] { 15 });
            var definitions = new BattleDefinitions("PAL3A", scenario.DataFingerprint,
                new[] { magic, triggerSkill }, Array.Empty<BattleAbilityDefinition>(),
                scenario.Participants.Select(actor => new BattleActorDefinition(new BattleActorData
                {
                    InstanceId = actor.InstanceId,
                    Identity = actor.InstanceId == "A" ? 0 : actor.InstanceId == "B" ? 1 : -1
                })));
            bool armCallback = false;
            bool callbackCompleted = false;
            Exception unexpectedCallbackException = null;
            int callbackSignalIndex = 0;
            string callbackWaitingActor = null;
            int callbackInputsBefore = -1;
            int callbackInputsAfter = -1;
            Exception inspectException = null;
            Exception repeatException = null;
            Exception normalException = null;
            var session = new BattleSession(setup, catalog, new FastGaugeReadyRules(1000), definitions, progress: (current, signal) =>
            {
                if (!armCallback || signal.Index != 6)
                    return;
                try
                {
                    callbackSignalIndex = signal.Index;
                    callbackWaitingActor = current.WaitingActor;
                    callbackInputsBefore = current.Inputs.Count;
                    inspectException = CaptureException(() => current.InspectMagicMenuAbility("A", 318));
                    repeatException = CaptureException(() => current.RequestAiRepeat("A"));
                    normalException = CaptureException(() => current.RequestAiNormal("A"));
                    callbackInputsAfter = current.Inputs.Count;
                    callbackCompleted = true;
                }
                catch (Exception exception)
                {
                    unexpectedCallbackException = exception;
                }
            });
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.Submit("A", BattleAction.Defend), Is.True);
            Assert.That(Actor(session, "A").Ready, Is.False);
            Assert.That(Actor(session, "A").Gauge, Is.Zero);
            Assert.That(session.WaitingActor, Is.EqualTo("B"));
            Assert.That(session.Submit(new BattleCommand("B", BattleAction.Skill, "B", 4106)), Is.True);
            armCallback = true;
            for (int tick = 0; tick < 14 && session.WaitingActor != "A"; tick++)
                session.Step();
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False, session.Result?.Reason);
            Assert.That(Actor(session, "A").Ready, Is.True);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(callbackCompleted, Is.False, "Trigger marker should fire only after A is already ready.");
            for (int tick = 0; tick < 20 && !callbackCompleted; tick++)
                session.Step();
            Assert.That(unexpectedCallbackException, Is.Null);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False, session.Result?.Reason);
            Assert.That(callbackCompleted, Is.True);
            Assert.That(callbackSignalIndex, Is.EqualTo(6));
            Assert.That(callbackWaitingActor, Is.EqualTo("A"));
            Assert.That(inspectException, Is.InstanceOf<InvalidOperationException>());
            Assert.That(repeatException, Is.InstanceOf<InvalidOperationException>());
            Assert.That(normalException, Is.InstanceOf<InvalidOperationException>());
            Assert.That(callbackInputsAfter, Is.EqualTo(callbackInputsBefore));
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.InspectMagicMenuAbility("A", 318), Is.True);
            Assert.That(session.Inputs.Last().Kind, Is.EqualTo(BattleInputKind.MagicMenuFieldDenial));
            Assert.That(session.RequestAiRepeat("A"), Is.True);
            var replay = BattleReplay.Recreate(setup, catalog, session);
            Assert.That(replay.Inputs.Count, Is.EqualTo(session.Inputs.Count));
        }
    }
}
