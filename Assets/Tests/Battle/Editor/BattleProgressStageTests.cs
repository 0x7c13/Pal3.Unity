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
        [TestCase(true, false, 4)]
        [TestCase(false, false, 5)]
        [TestCase(true, true, 0)]
        public void StealProgressUsesTheCompleted4101AttemptAndNeverCountsItsProbabilityRejection(bool hasLoot, bool rejected, int expected)
        {
            var scenario = Scenario("PAL3A");
            if (rejected)
                scenario.Participants[1].Attributes[6] = 1000000;
            var ability = Technique("PAL3A", BattleSpecialHandler.Steal, value: 0);
            ability.SuccessRate = rejected ? 0 : 100;
            Learn(scenario.Participants[0], ability.Id);
            var definitions = Definitions(scenario, new[] { ability }, new BattleActorData
            {
                InstanceId = "E",
                StealableMoney = hasLoot ? 100 : 0,
                StealableItemId = 6201,
                StealableItemCount = hasLoot ? 7 : 0
            });
            var signals = new List<BattleProgressSignal>();
            var setup = new BattleSetup(scenario);
            var session = new BattleSession(setup, new Catalog(), new ReadyRules(), definitions,
                progress: (_, signal) => signals.Add(signal));
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4101)), Is.True);
            Steps(session, 10);
            Assert.That(signals.Where(signal => signal.Index is 4 or 5).Select(signal => signal.Index),
                Is.EqualTo(expected == 0 ? Array.Empty<int>() : new[] { expected }));
            if (hasLoot && !rejected)
            {
                Assert.That(session.Money, Is.GreaterThan(0));
                Assert.That(session.Inventory.Single().Count, Is.GreaterThan(0));
            }
            Assert.That(BattleReplay.Recreate(setup, new Catalog(), session).Events.Last().RandomState,
                Is.EqualTo(session.Events.Last().RandomState));
        }
    }

    public sealed partial class BattleCoAttackSessionTests
    {
        [TestCase(501)]
        [TestCase(502)]
        [TestCase(503)]
        [TestCase(504)]
        [TestCase(505)]
        [TestCase(506)]
        [TestCase(507)]
        [TestCase(508)]
        [TestCase(509)]
        [TestCase(510)]
        public void CombinedProgressUsesTheComboRecordIdInsteadOfItsTriggerSkill(int comboId)
        {
            var signals = new List<BattleProgressSignal>();
            var ability = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 4101,
                SkillTypeId = 0,
                Range = BattleTargetRange.OpponentSingle
            });
            var session = Session(Scenario("PAL3A"), out _, out _, new[] { Combo(comboId, ability.Id) }, ability,
                progress: (_, signal) => signals.Add(signal));
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", ability.Id)), Is.True);
            for (int tick = 0; tick < 300 && !signals.Any(signal => signal.Kind == BattleProgressSignalKind.CombinedAttack); tick++)
                Step(session);
            Assert.That(signals.Where(signal => signal.Kind == BattleProgressSignalKind.CombinedAttack).Select(signal => signal.Index),
                Is.EqualTo(new[] { comboId - 501 }));
            Assert.That(signals.Any(signal => signal.Index is 4 or 5 && signal.Kind == BattleProgressSignalKind.IncrementCounter), Is.False);
        }

        [Test]
        public void CoAttackProgressCallbackRefusesCancelActionAndSkipWithoutCorruptingStageOrTargets()
        {
            var signals = new List<BattleProgressSignal>();
            var skill = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 4106,
                SkillTypeId = 0,
                Range = BattleTargetRange.OwnSingle
            });
            var scenario = Scenario("PAL3A", party: true, centerEnemy: true);
            scenario.Participants.Single(actor => actor.InstanceId == "B").Skills.Add(new BattleSkill { Id = skill.Id, Level = 1, Mastered = true });
            var combo = Combo(501, 0, range: 3, values: new[] { -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            bool skipRefusedWhileBlocking = false;
            bool cancelRefusedDuringValues = false;
            var session = Session(scenario, out Catalog catalog, out _, new[] { combo }, skill, progress: (current, signal) =>
            {
                signals.Add(signal);
                if (signal.Kind == BattleProgressSignalKind.IncrementCounter && signal.Index == 6)
                {
                    Assert.That(current.IsCoAttackPresentationBlockingInput, Is.True);
                    int beforeInputs = current.Inputs.Count;
                    Assert.Throws<InvalidOperationException>(() => current.SkipCoAttackPresentation());
                    Assert.Throws<InvalidOperationException>(() => current.CancelAction("A"));
                    Assert.That(current.Inputs.Count, Is.EqualTo(beforeInputs));
                    Assert.That(current.IsCoAttackPresentationBlockingInput, Is.True);
                    skipRefusedWhileBlocking = true;
                }
                else if (signal.Kind == BattleProgressSignalKind.CombinedAttack && !cancelRefusedDuringValues)
                {
                    int beforeInputs = current.Inputs.Count;
                    Assert.That(current.CoAttacks.Count, Is.EqualTo(1));
                    Assert.Throws<InvalidOperationException>(() => current.CancelAction("A"));
                    Assert.Throws<InvalidOperationException>(() => current.SkipCoAttackPresentation());
                    Assert.That(current.Inputs.Count, Is.EqualTo(beforeInputs));
                    Assert.That(current.CoAttacks.Count, Is.EqualTo(1));
                    Assert.That(current.GrantProgressItem(6602), Is.EqualTo(1));
                    cancelRefusedDuringValues = true;
                }
            }, "A", "B");
            catalog.Profile = new BattleComboStageProfile(439, 440, .2f, .2f, .1f, enemyCenter: new BattleMovementPoint(1500, 0, 0));
            Assert.That(session.Submit("A", BattleAction.Attack, "E"), Is.True);
            Assert.That(session.Submit(new BattleCommand("B", BattleAction.Skill, "B", skill.Id)), Is.True);
            Until(session, () => skipRefusedWhileBlocking, 40);
            Assert.That(session.IsCoAttackPresentationBlockingInput, Is.True);
            Assert.That(session.SkipCoAttackPresentation(), Is.True);
            Until(session, () => cancelRefusedDuringValues && session.CoAttacks.Count == 0, 400);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running));
            Assert.That(signals.Count(signal => signal.Kind == BattleProgressSignalKind.CombinedAttack), Is.EqualTo(2));
            Assert.That(Actor(session, "E").Hp, Is.LessThan(5000));
            Assert.That(Actor(session, "Z").Hp, Is.LessThan(5000));
            Assert.That(session.ProgressAwards.Single().ItemId, Is.EqualTo(6602));
        }
    }

    public sealed partial class BattleFleeTests
    {
        [Test]
        public void SuccessfulPartyFleeProgressResetsEighteenAndDoesNotAllocateCapturedEnemyTwentyTwo()
        {
            var signals = new List<BattleProgressSignal>();
            var session = Session("PAL3A", progress: (_, signal) => signals.Add(signal));
            ((HashSet<string>)typeof(BattleSession).GetField("_spiritCapturedActors", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session)).Add("E");
            typeof(BattleSession).GetField("_fleeAlwaysSucceeds", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(session, true);
            Assert.That(session.Submit("A", BattleAction.Flee), Is.True);
            Until(session, () => session.Result != null);
            Assert.That(session.Result.Escaped, Is.True);
            Assert.That(signals.Where(signal => signal.Index == 18).Select(signal => signal.Kind),
                Is.EqualTo(new[] { BattleProgressSignalKind.ResetCounter }));
            Assert.That(signals.Any(signal => signal.Index == 22), Is.False);
        }
    }

    public sealed partial class BattlePal3AFormRulesTests
    {
        private static object ProgressFormStage(BattleSession session, string actor) =>
            ((System.Collections.IEnumerable)typeof(BattleSession).GetField("_pal3AFormStages", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(session)).Cast<object>().Single(stage => ReferenceEquals(
                stage.GetType().GetField("Actor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stage), Actor(session, actor)));

        [TestCase(false)]
        [TestCase(true)]
        public void FormProgressWaitingForIdleDoesNotAwardBeforeCancellationOrDeath(bool die)
        {
            var signals = new List<BattleProgressSignal>();
            var session = Session(progress: (_, signal) => signals.Add(signal));
            Assert.That(session.Submit("A", BattleAction.Transform), Is.True);
            object actor = Actor(session, "A");
            actor.GetType().GetField("HurtUntil").SetValue(actor, 100);
            session.Step();
            object stage = ProgressFormStage(session, "A");
            Assert.That(stage.GetType().GetField("Phase", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stage), Is.EqualTo(0));
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False);
            if (die)
                Invoke(session, "ChangeHp", actor, -999999, null, 0L, "killed before transform control could start", false, false, false);
            else
                Assert.That(session.CancelAction("A"), Is.True);
            session.Step();
            actor.GetType().GetField("HurtUntil").SetValue(actor, 0);
            for (int tick = 0; tick < 20; tick++)
                session.Step();
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(session.Actors.Single(value => value.Id == "P").Alive, Is.True);
            Assert.That(session.Actors.Single(value => value.Id == "A").Alive, Is.EqualTo(!die));
            Assert.That(session.Pal3AForm("A").Pending, Is.False);
            Assert.That(session.IsPal3ATransformed("A"), Is.False);
            Assert.That(session.Pal3AForm("A").Kind, Is.EqualTo(BattlePal3AFormKind.Human));
            Assert.That(session.Pal3AState.SpiritWheel.Charges, Is.EqualTo(new[] { 3, 3, 3, 3, 3 }));
            Assert.That(session.StageTasks.Any(task => task.Owner == "A" && task.Kind == "PAL3A form"), Is.False);
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False);
            session.Abort();
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FormProgressPublishesOnFirstIdleForManualAndNaturalExpiryBeforeSwap(bool naturalExpiry)
        {
            var signals = new List<BattleProgressSignal>();
            var session = Session(nangong: naturalExpiry, catalog: new Catalog { FormDuration = 19200 },
                progress: (_, signal) => signals.Add(signal));
            object actor = Actor(session, "A");
            if (!naturalExpiry)
                Assert.That(session.Submit("A", BattleAction.Transform), Is.True);
            actor.GetType().GetField("HurtUntil").SetValue(actor, 100);
            if (naturalExpiry)
                for (int index = 0; index <= session.Pal3AForm("A").RoundLimit; index++)
                    Invoke(session, "AdvancePal3AFormsOnRound", actor);
            session.Step();
            object stage = ProgressFormStage(session, "A");
            Assert.That(stage.GetType().GetField("Phase", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stage), Is.EqualTo(0));
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False);
            actor.GetType().GetField("HurtUntil").SetValue(actor, 0);
            session.Step();
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));
            Assert.That(session.IsPal3ATransformed("A"), Is.EqualTo(naturalExpiry), "The count precedes the later model swap.");
            session.Step();
            session.Abort();
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));
        }

        [Test]
        public void FormProgressCountsNangongControlAndNaturalReturnButNotPresetPengxuOrCleanup()
        {
            var signals = new List<BattleProgressSignal>();
            var session = Session(nangong: true, pengxu: true, progress: (_, signal) => signals.Add(signal));
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False, "Opening flags do not run the transform control thread.");
            for (int index = 0; index <= session.Pal3AForm("A").RoundLimit; index++)
                Invoke(session, "AdvancePal3AFormsOnRound", Actor(session, "A"));
            for (int index = 0; index <= session.Pal3AForm("P").RoundLimit; index++)
                Invoke(session, "AdvancePal3AFormsOnRound", Actor(session, "P"));
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False, "Queued controls still wait for their first idle pass.");
            session.Step();
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));
            Invoke(session, "AdvancePal3AFormsOnRound", Actor(session, "A"));
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1), "Pending transitions do not restart their control thread.");
            session.Abort();
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));

            signals.Clear();
            session = Session(progress: (_, signal) => signals.Add(signal));
            Assert.That(session.Submit("A", BattleAction.Transform), Is.True);
            for (int tick = 0; tick < 10; tick++)
                session.Step();
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));
            session.Abort();
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));
        }

        [Test]
        public void VictoryProgressCannotBeReplacedByALateRunningFleeDuringVictoryReturn()
        {
            var signals = new List<BattleProgressSignal>();
            var session = Session(nangong: true, catalog: new Catalog { FormDuration = 1920 },
                progress: (_, signal) => signals.Add(signal));
            typeof(BattleSession).GetField("_fleeAlwaysSucceeds", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(session, true);
            Assert.That(session.Submit("A", BattleAction.Flee), Is.True, session.CanSubmit("A", BattleAction.Flee));
            for (int tick = 0; tick < 500 && session.FleeResult?.Success != true; tick++)
                session.Step();
            Assert.That(session.FleeResult?.Success, Is.True);
            Invoke(session, "ChangeHp", Actor(session, "E"), -999999, null, 0L, "enemy died while the party was running", false, false, false);
            for (int tick = 0; tick < 3000 && session.Status == BattleSessionStatus.Running; tick++)
                session.Step();
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed), session.Result?.Reason);
            Assert.That(session.Result.Winner, Is.EqualTo(BattleSide.Ally));
            Assert.That(session.Result.Escaped, Is.False);
            Assert.That(signals.Where(signal => signal.Index == 18).Select(signal => signal.Kind),
                Is.EqualTo(new[] { BattleProgressSignalKind.IncrementCounter }));
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False, "Victory return does not run the transform control thread.");
        }

        [Test]
        public void FormProgressCallbackRefusesCancelActionAndPreservesStageBodyAndCompletion()
        {
            var signals = new List<BattleProgressSignal>();
            bool cancelRefused = false;
            var session = Session(catalog: new Catalog { FormDuration = 384 }, progress: (current, signal) =>
            {
                signals.Add(signal);
                if (signal.Index != 23)
                    return;
                int beforeInputs = current.Inputs.Count;
                Assert.Throws<InvalidOperationException>(() => current.CancelAction("A"));
                Assert.That(current.Inputs.Count, Is.EqualTo(beforeInputs));
                Assert.That(current.GrantProgressItem(6623), Is.EqualTo(1));
                cancelRefused = true;
            });
            Assert.That(session.Submit("A", BattleAction.Transform), Is.True);
            session.Step();
            Assert.That(cancelRefused, Is.True);
            object stage = ProgressFormStage(session, "A");
            Assert.That(stage.GetType().GetField("Finished", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stage), Is.False);
            Assert.That(session.Pal3AForm("A").Pending, Is.True);
            Assert.That(typeof(BattleSession).GetField("_absoluteTimeActor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session),
                Is.EqualTo("A"));
            for (int tick = 0; tick < 200 && session.Pal3AForm("A").Pending; tick++)
                session.Step();
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running));
            Assert.That(session.IsPal3ATransformed("A"), Is.True);
            Assert.That(session.Pal3AForm("A").Pending, Is.False);
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));
            Assert.That(session.ProgressAwards.Single().ItemId, Is.EqualTo(6623));
        }
    }

    public sealed partial class BattleElementWheelTests
    {
        private sealed class TimingsOnlyCatalog : IBattleCatalog, IBattleAbilityTimings
        {
            private readonly int _preparationTicks;

            public TimingsOnlyCatalog(int preparationTicks = 0) => _preparationTicks = preparationTicks;

            public AttackTiming Attack(string actor, string target) => new(0, 3, new[] { 1 });

            public AttackTiming Ability(string actor, BattleAbilityDefinition ability) => new(0, 4, new[] { 2 }, preparationTicks: _preparationTicks);

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => 1;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => actor == "N" ? 0 : 1;

            public int DamageDivisor(string actor) => 1;
        }

        private static (BattleSession Session, BattleSetup Setup, TimingsOnlyCatalog Catalog) TimingsOnlyFixture(
            int charge = 9, int preparationTicks = 0, Action<BattleSession, BattleProgressSignal> progress = null)
        {
            var scenario = new BattleScenario { Variant = "PAL3A", Scene = "wheel-timings-only", DataFingerprint = "wheel", Seed = 12345 };
            scenario.Pal3A.SpiritWheel.Charges = Enumerable.Repeat(charge, 5).ToArray();
            scenario.Participants.Add(Participant("N", 101, BattleSide.Ally, BattleSlot.Water));
            scenario.Participants.Add(Participant("W", 102, BattleSide.Ally, BattleSlot.Fire));
            scenario.Participants.Add(Participant("E", 7311, BattleSide.Enemy, BattleSlot.Water));
            var definitions = new BattleDefinitions("PAL3A", "wheel", Enumerable.Range(264, 5).Select(id =>
                new BattleAbilityDefinition(new BattleAbilityData
                {
                    Id = id,
                    IsMagic = true,
                    SkillTypeId = 0,
                    Range = BattleTargetRange.None,
                    ElementMask = 1 << (id == 266 ? 3 : id == 267 ? 2 : id - 264),
                    Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 5) }
                })), Array.Empty<BattleAbilityDefinition>(), scenario.Participants.Select(actor => new BattleActorDefinition(new BattleActorData
                {
                    InstanceId = actor.InstanceId,
                    Identity = actor.InstanceId == "N" ? 0 : actor.InstanceId == "W" ? 1 : -1
                })));
            var setup = new BattleSetup(scenario);
            var catalog = new TimingsOnlyCatalog(preparationTicks);
            var session = new BattleSession(setup, catalog, new Rules(), definitions, progress: progress);
            session.SetAutomatic(BattleSide.Ally, false);
            session.SetAutomatic(BattleSide.Enemy, false);
            return (session, setup, catalog);
        }

        [Test]
        public void WheelProgressRunsOnceAtItsStageStart()
        {
            var signals = new List<BattleProgressSignal>();
            var (session, _, _) = Fixture(progress: (_, signal) => signals.Add(signal));
            Assert.That(session.SubmitElementWheel("N", 264), Is.True);
            Resolve(session);
            for (int tick = 0; tick < 10; tick++)
                session.Step();
            Assert.That(signals.Count(signal => signal.Index == 24), Is.EqualTo(1));
        }

        [TestCase(264, 0, 1)]
        [TestCase(268, 4, 5)]
        public void TimingsOnlyWheelProgressPublishesTwentyFourOnceConsumesNineChargesAndReplays(int id, int coreElement, int field)
        {
            var signals = new List<BattleProgressSignal>();
            var (session, setup, catalog) = TimingsOnlyFixture(progress: (current, signal) =>
            {
                signals.Add(signal);
                if (signal.Index == 24)
                    Assert.That(current.GrantProgressItem(6624), Is.EqualTo(1));
            });
            Assert.That(catalog, Is.Not.InstanceOf<IBattleAbilityEffects>());
            Assert.That(session.SubmitElementWheel("N", id), Is.True);
            Assert.That(signals.Any(signal => signal.Index == 24), Is.False);
            Assert.That(session.Pal3AState.SpiritWheel.Charges[coreElement], Is.EqualTo(9));
            Resolve(session);
            for (int tick = 0; tick < 10; tick++)
                session.Step();
            int[] expectedCharges = Enumerable.Repeat(9, 5).ToArray();
            expectedCharges[coreElement] = 0;
            Assert.That(signals.Count(signal => signal.Index == 24), Is.EqualTo(1));
            Assert.That(session.Pal3AState.SpiritWheel.Charges, Is.EqualTo(expectedCharges));
            Assert.That((session.FiveSpiritElement, session.FiveSpiritForce), Is.EqualTo((field, 1)));
            Assert.That(session.Actors.Single(actor => actor.Id == "N").ActionId, Is.Zero);
            Assert.That(session.Actors.Single(actor => actor.Id == "N").Mp, Is.Zero);
            Assert.That(session.Events.Any(entry => entry.Detail.StartsWith("skill cost", StringComparison.Ordinal)), Is.False);
            Assert.That(session.Inventory.Single(item => item.Id == 6624).Count, Is.EqualTo(1));
            var replay = BattleReplay.Recreate(setup, catalog, session);
            Assert.That(replay.Pal3AState.SpiritWheel.Charges, Is.EqualTo(expectedCharges));
            Assert.That((replay.FiveSpiritElement, replay.FiveSpiritForce), Is.EqualTo((field, 1)));
            Assert.That(replay.Inventory.Single(item => item.Id == 6624).Count, Is.EqualTo(1));
            Assert.That(replay.ProgressAwards, Is.EqualTo(session.ProgressAwards));
        }

        [Test]
        public void TimingsOnlyWheelUnacceptedOrCanceledBeforeStageStartDoesNotPublishTwentyFour()
        {
            var signals = new List<BattleProgressSignal>();
            var (unaccepted, _, _) = TimingsOnlyFixture(charge: 8, progress: (_, signal) => signals.Add(signal));
            Assert.That(unaccepted.SubmitElementWheel("N", 264), Is.False);
            for (int tick = 0; tick < 10; tick++)
                unaccepted.Step();
            Assert.That(signals.Any(signal => signal.Index == 24), Is.False);

            signals.Clear();
            var (canceled, _, _) = TimingsOnlyFixture(charge: 9, preparationTicks: 3, progress: (_, signal) => signals.Add(signal));
            Assert.That(canceled.SubmitElementWheel("N", 264), Is.True);
            canceled.Step();
            Assert.That(signals.Any(signal => signal.Index == 24), Is.False);
            Assert.That(canceled.CancelAction("N"), Is.True);
            for (int tick = 0; tick < 10; tick++)
                canceled.Step();
            Assert.That(signals.Any(signal => signal.Index == 24), Is.False);
            Assert.That(canceled.Pal3AState.SpiritWheel.Charges[0], Is.EqualTo(9));
            Assert.That(canceled.FiveSpiritElement, Is.Zero);
        }
    }

    public sealed partial class BattlePhysicalPresentationTests
    {
        [Test]
        public void ProtectionProgressOccursAtTheFirstProtectBodyRatherThanTargetSelection()
        {
            var signals = new List<BattleProgressSignal>();
            var session = Session("PAL3A", out _, party: true, progress: (_, signal) => signals.Add(signal));
            Assert.That(session.SetProtection("A", "B"), Is.True);
            Assert.That(signals.Any(signal => signal.Index == 25), Is.False);
            Actor(session, "B").GetType().GetField("Hp").SetValue(Actor(session, "B"), 50);
            Assert.That(Invoke(session, "SubmitCommand", new BattleCommand("E", BattleAction.Attack, "B"), true), Is.True);
            for (int tick = 0; tick < 200; tick++)
                Steps(session, 1);
            Assert.That(signals.Count(signal => signal.Index == 25), Is.EqualTo(1));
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
        public void ProgressCallbackRefusesFormationProtectionAndModalSkipAtEntry()
        {
            var nonModalEffects = new Effects { BlocksBattleTime = false };
            bool nonModalCompleted = false;
            Exception nonModalUnexpected = null;
            string nonModalWaitingActor = null;
            string nonModalCanBegin = null;
            string nonModalCanProtect = null;
            int nonModalInputsBefore = -1;
            int nonModalInputsAfter = -1;
            Exception beginFormationEx = null;
            Exception setProtectionEx = null;
            string nonModalControllerAfter = null;
            string nonModalProtectionAfter = null;
            int nonModalGrant = -1;
            var nonModalSession = Session("PAL3A", out _, party: true, effects: nonModalEffects,
                configure: scenario => scenario.Encounter = BattleEncounter.AllyAmbush,
                progress: (current, signal) =>
                {
                    if (signal.Index != 20)
                        return;
                    try
                    {
                        nonModalWaitingActor = current.WaitingActor;
                        nonModalCanBegin = current.CanBeginFormation("A");
                        nonModalCanProtect = current.CanSetProtection("A", "B");
                        nonModalInputsBefore = current.Inputs.Count;
                        beginFormationEx = CaptureException(() => current.BeginFormation("A"));
                        setProtectionEx = CaptureException(() => current.SetProtection("A", "B"));
                        nonModalControllerAfter = current.ActiveFormationController;
                        nonModalProtectionAfter = current.ProtectionTarget;
                        nonModalInputsAfter = current.Inputs.Count;
                        nonModalGrant = current.GrantProgressItem(6603);
                        nonModalCompleted = true;
                    }
                    catch (Exception exception)
                    {
                        nonModalUnexpected = exception;
                    }
                });
            Assert.That(nonModalUnexpected, Is.Null);
            Assert.That(nonModalSession.Status, Is.EqualTo(BattleSessionStatus.Running), nonModalSession.Result?.Reason);
            Assert.That(nonModalSession.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False, nonModalSession.Result?.Reason);
            Assert.That(nonModalCompleted, Is.True);
            Assert.That(nonModalWaitingActor, Is.EqualTo("A"));
            Assert.That(nonModalCanBegin, Is.Null);
            Assert.That(nonModalCanProtect, Is.Null);
            Assert.That(beginFormationEx, Is.InstanceOf<InvalidOperationException>());
            Assert.That(setProtectionEx, Is.InstanceOf<InvalidOperationException>());
            Assert.That(nonModalControllerAfter, Is.Null);
            Assert.That(nonModalProtectionAfter, Is.Null);
            Assert.That(nonModalInputsAfter, Is.EqualTo(nonModalInputsBefore));
            Assert.That(nonModalGrant, Is.EqualTo(1));
            Assert.That(nonModalSession.CanSetProtection("A", "B"), Is.Null);
            Assert.That(nonModalSession.SetProtection("A", "B"), Is.True);
            Assert.That(nonModalSession.ProtectionTarget, Is.EqualTo("B"));

            var modalEffects = new Effects { BlocksBattleTime = true };
            bool modalCompleted = false;
            Exception modalUnexpected = null;
            string modalWaitingActor = "unexpected";
            string modalCanBegin = null;
            string modalCanProtect = null;
            bool modalBlockedBefore = false;
            bool modalBlockedAfter = false;
            int modalInputsBefore = -1;
            int modalInputsAfter = -1;
            Exception skipModalEx = null;
            int modalGrant = -1;
            var modalSession = Session("PAL3A", out _, party: true, effects: modalEffects,
                configure: scenario => scenario.Encounter = BattleEncounter.AllyAmbush,
                progress: (current, signal) =>
                {
                    if (signal.Index != 20)
                        return;
                    try
                    {
                        modalWaitingActor = current.WaitingActor;
                        modalCanBegin = current.CanBeginFormation("A");
                        modalCanProtect = current.CanSetProtection("A", "B");
                        modalBlockedBefore = modalEffects.BlocksBattleTime;
                        modalInputsBefore = current.Inputs.Count;
                        skipModalEx = CaptureException(() => current.SkipModalPresentation());
                        modalBlockedAfter = modalEffects.BlocksBattleTime;
                        modalInputsAfter = current.Inputs.Count;
                        modalGrant = current.GrantProgressItem(6604);
                        modalCompleted = true;
                    }
                    catch (Exception exception)
                    {
                        modalUnexpected = exception;
                    }
                });
            Assert.That(modalUnexpected, Is.Null);
            Assert.That(modalSession.Status, Is.EqualTo(BattleSessionStatus.Running), modalSession.Result?.Reason);
            Assert.That(modalSession.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False, modalSession.Result?.Reason);
            Assert.That(modalCompleted, Is.True);
            Assert.That(modalWaitingActor, Is.Null);
            Assert.That(modalCanBegin, Is.Not.Null);
            Assert.That(modalCanProtect, Is.Not.Null);
            Assert.That(modalBlockedBefore, Is.True);
            Assert.That(skipModalEx, Is.InstanceOf<InvalidOperationException>());
            Assert.That(modalBlockedAfter, Is.True);
            Assert.That(modalInputsAfter, Is.EqualTo(modalInputsBefore));
            Assert.That(modalGrant, Is.EqualTo(1));
            Assert.That(modalSession.SkipModalPresentation(), Is.True);
            Assert.That(modalEffects.BlocksBattleTime, Is.False);
            Assert.That(modalSession.ProtectionTarget, Is.Null);
            Assert.That(modalSession.CanSetProtection("A", "B"), Is.Null);
            Assert.That(modalSession.SetProtection("A", "B"), Is.True);
            Assert.That(modalSession.ProtectionTarget, Is.EqualTo("B"));

            bool formationCompleted = false;
            Exception formationUnexpected = null;
            int formationSignalIndex = -1;
            int formationMoneyInCallback = -1;
            string formationControllerBefore = null;
            string canSwapFormation = "unexpected";
            int formationInputsBefore = -1;
            int formationInputsAfter = -1;
            Exception swapFormationEx = null;
            Exception endFormationEx = null;
            string formationControllerAfter = null;
            BattleSlot slotAfter = BattleSlot.Water;
            var formationRules = new Rules { GaugeIncrement = 10 };
            formationRules.InitialGauges["A"] = BattleSession.FullGauge - 10;
            formationRules.InitialGauges["B"] = 0;
            formationRules.InitialGauges["E"] = BattleSession.FullGauge;
            var formationScenario = new BattleScenario
            {
                Variant = "PAL3A",
                Scene = "fixture",
                DataFingerprint = "physical-native",
                Seed = 1,
                Money = 60
            };
            formationScenario.Participants.Add(Participant("A", 101, BattleSide.Ally, BattleSlot.Center));
            formationScenario.Participants.Add(Participant("B", 102, BattleSide.Ally, BattleSlot.Water));
            BattleParticipant enemy = Participant("E", 701, BattleSide.Enemy, BattleSlot.Water);
            enemy.Skills.Add(new BattleSkill { Id = 4501, Mastered = true, Level = 4 });
            formationScenario.Participants.Add(enemy);
            var delayedGpAbility = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 4501,
                Name = "enemy gp cost",
                SuccessRate = 100,
                Range = BattleTargetRange.OwnSingle,
                Costs = new[] { new BattleCost(10, BattleValueMode.Absolute, 20) }
            });
            var formationCatalog = new Catalog(formationScenario) { AbilityWorkSeconds = .2f };
            var formationDefinitions = new BattleDefinitions("PAL3A", formationScenario.DataFingerprint,
                new[] { delayedGpAbility }, Array.Empty<BattleAbilityDefinition>(),
                formationScenario.Participants.Select(actor => new BattleActorDefinition(new BattleActorData
                {
                    InstanceId = actor.InstanceId,
                    Identity = actor.InstanceId == "A" ? 0 : actor.InstanceId == "B" ? 1 : -1,
                    NormalAttackMode = 924,
                    NormalAttackRange = BattleTargetRange.OpponentSingle
                })));
            var formationSession = new BattleSession(new BattleSetup(formationScenario), formationCatalog, formationRules,
                formationDefinitions,
                progress: (current, signal) =>
                {
                    if (signal.Index != 1)
                        return;
                    try
                    {
                        formationSignalIndex = signal.Index;
                        formationMoneyInCallback = current.Money;
                        formationControllerBefore = current.ActiveFormationController;
                        canSwapFormation = current.CanSwapFormation("A", BattleSlot.Fire);
                        formationInputsBefore = current.Inputs.Count;
                        swapFormationEx = CaptureException(() => current.SwapFormation("A", BattleSlot.Fire));
                        endFormationEx = CaptureException(() => current.EndFormation("A"));
                        formationControllerAfter = current.ActiveFormationController;
                        slotAfter = current.Actors.Single(actor => actor.Id == "A").Slot;
                        formationInputsAfter = current.Inputs.Count;
                        formationCompleted = true;
                    }
                    catch (Exception exception)
                    {
                        formationUnexpected = exception;
                    }
                });
            formationSession.SetAutomatic(BattleSide.Enemy, false);
            var enemyDelayedGpCommand = new BattleCommand("E", BattleAction.Skill, "E", 4501);
            Assert.That(formationSession.WaitingActor, Is.EqualTo("E"));
            Assert.That(formationSession.CanSubmit(enemyDelayedGpCommand), Is.Null);
            Assert.That(formationSession.Submit(enemyDelayedGpCommand), Is.True);
            Steps(formationSession, 1);
            Assert.That(formationSession.StageTasks.Count(task => task.Owner == "E"), Is.EqualTo(1));
            Assert.That(formationSession.StageTasks.Count(task => task.Owner is "A" or "B"), Is.EqualTo(0));
            Assert.That(formationSession.Money, Is.EqualTo(60));
            Assert.That(formationCompleted, Is.False);
            Assert.That(formationSession.WaitingActor, Is.EqualTo("A"));
            string canBeginFormation = formationSession.CanBeginFormation("A");
            Assert.That(canBeginFormation, Is.Null, canBeginFormation);
            Assert.That(formationSession.BeginFormation("A"), Is.True);
            for (int tick = 0; tick < 200 && !formationCompleted; tick++)
                Steps(formationSession, 1);
            Assert.That(formationUnexpected, Is.Null);
            Assert.That(formationSession.Status, Is.EqualTo(BattleSessionStatus.Running), formationSession.Result?.Reason);
            Assert.That(formationSession.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False, formationSession.Result?.Reason);
            Assert.That(formationCompleted, Is.True);
            Assert.That(formationSignalIndex, Is.EqualTo(1));
            Assert.That(formationMoneyInCallback, Is.EqualTo(40));
            Assert.That(formationControllerBefore, Is.EqualTo("A"));
            Assert.That(canSwapFormation, Is.Null);
            Assert.That(swapFormationEx, Is.InstanceOf<InvalidOperationException>());
            Assert.That(endFormationEx, Is.InstanceOf<InvalidOperationException>());
            Assert.That(formationControllerAfter, Is.EqualTo("A"));
            Assert.That(slotAfter, Is.EqualTo(BattleSlot.Center));
            Assert.That(formationInputsAfter, Is.EqualTo(formationInputsBefore));
            Assert.That(formationSession.CanSwapFormation("A", BattleSlot.Fire), Is.Null);
            Assert.That(formationSession.SwapFormation("A", BattleSlot.Fire), Is.True);
            Assert.That(formationSession.EndFormation("A"), Is.True);
            Assert.That(formationSession.ActiveFormationController, Is.Null);
        }
    }
}
