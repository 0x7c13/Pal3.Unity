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

    public sealed partial class BattlePal3AFormRulesTests
    {
        private sealed class InterruptedTransformNormalCatalog : IBattleCatalog, IBattleAbilityTimings, IBattlePal3AFormCatalog
        {
            private readonly int _hurtTicks;
            private readonly uint _formDuration;

            internal InterruptedTransformNormalCatalog(int hurtTicks = 10, uint formDuration = 192)
            {
                _hurtTicks = hurtTicks;
                _formDuration = formDuration;
            }

            public AttackTiming Attack(string source, string target) => new(0, 3, new[] { 1 });

            public AttackTiming Ability(string source, BattleAbilityDefinition ability) => new(0, 4, new[] { 2 }, preparationTicks: 1);

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => _hurtTicks;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => actor == "A" ? 0 : actor == "P" ? 2 : 5;

            public int DamageDivisor(string actor) => 1;

            public BattlePhysicalAnimation FormChangeAnimation(string actorId, bool transformed) =>
                new("z20", 2, 1f, Array.Empty<BattlePhysicalMarker>(), _formDuration);

            public void ActivatePal3AForm(string actorId, BattlePal3AFormKind kind)
            {
            }
        }

        private sealed class InterruptedTransformFullStageCatalog : IBattleCatalog, IBattleStageGeometry, IBattlePhysicalTimings,
            IBattleAbilityTimings, IBattleAbilityEffects, IBattleAbilityBodyAnimations, IBattlePal3AFormCatalog
        {
            private readonly Dictionary<string, BattlePhysicalStageProfile> _profiles = new(StringComparer.Ordinal);
            private readonly int _hurtTicks;
            private readonly uint _formDuration;

            internal InterruptedTransformFullStageCatalog(BattleScenario scenario, int hurtTicks = 10, uint formDuration = 192)
            {
                _hurtTicks = hurtTicks;
                _formDuration = formDuration;
                foreach (BattleParticipant actor in scenario.Participants)
                {
                    var animations = Enum.GetValues(typeof(BattlePose)).Cast<BattlePose>().ToDictionary(pose => pose, pose =>
                        pose == BattlePose.Hurt
                            ? new BattlePhysicalAnimation(pose.ToString(), hurtTicks, 10, null, checked((uint)hurtTicks * 96))
                            : new BattlePhysicalAnimation(pose.ToString(), 5, 10,
                                pose == BattlePose.Attacking ? new[] { new BattlePhysicalMarker(2, BattlePhysicalMarkerKind.Work) } : null, 480));
                    int identity = actor.Side == BattleSide.Ally ? actor.InstanceId == "A" ? 0 : 2 : -1;
                    _profiles.Add(actor.InstanceId, new BattlePhysicalStageProfile(scenario.Variant, actor.ActorId, identity, 1, 1, animations));
                }
            }

            public BattlePhysicalStageProfile Physical(string actor) => _profiles[actor];

            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => _hurtTicks;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => actor == "A" ? 0 : actor == "P" ? 2 : 5;

            public int DamageDivisor(string actor) => 1;

            public BattleMovementPoint InitialHome(string actor) => actor == "A"
                ? new BattleMovementPoint(0, 0, 0)
                : actor == "P"
                    ? new BattleMovementPoint(100, 0, 0)
                    : new BattleMovementPoint(200, 0, 0);

            public BattleMovementPoint FormationHome(string actor, BattleSlot slot) => InitialHome(actor);

            public BattleAttackPlan PlanAttack(string source, string target, BattleMovementPoint sourceHome, BattleMovementPoint targetHome) =>
                new(Attack(source, target), sourceHome, sourceHome, targetHome);

            public IReadOnlyList<BattleMovementPlan> PlanFormationMove(string actor, BattleMovementPoint from, BattleMovementPoint to, bool midpoint) =>
                new[] { new BattleMovementPlan(BattleMovementKind.Run, from, to) };

            public AttackTiming Ability(string actor, BattleAbilityDefinition ability) => new(0, 5, new[] { 1 }, bodyAnimationTicks: 5);

            public BattleAbilityStageProfile AbilityStage(string actor, BattleAbilityDefinition ability) => new(
                BattleAbilityStageKind.Skill,
                new BattleAbilityEffectBinding(-1, 0, 0),
                new BattleAbilityEffectBinding(-1, 0, 0),
                0f,
                BattleAbilityWorkBoundary.WorkTime,
                5,
                true);

            public IReadOnlyList<BattleMovementPlan> AbilityMovement(BattleActorSnapshot actor, BattleActorSnapshot target,
                BattleAbilityDefinition ability, BattleDefinitions definitions, bool returning) =>
                new[] { new BattleMovementPlan(BattleMovementKind.Run, actor.Position, actor.Home) };

            public BattlePhysicalAnimation AbilityBody(string actor, BattleAbilityDefinition ability) =>
                new("skill", 5, 10, gameBoxDuration: 480);

            public int? AbilityNativeAction(string actor, BattleAbilityDefinition ability) => 35;

            public BattlePhysicalAnimation AbilityMovementBody(string actor, BattleAbilityDefinition ability, BattleMovementKind kind, bool returning) =>
                Physical(actor).Animation(BattlePose.Moving);

            public BattlePhysicalAnimation FormChangeAnimation(string actorId, bool transformed) =>
                new("z20", 2, 1f, Array.Empty<BattlePhysicalMarker>(), _formDuration);

            public void ActivatePal3AForm(string actorId, BattlePal3AFormKind kind)
            {
            }
        }

        private sealed class StaggeredTransformRules : IBattleRules
        {
            internal readonly Dictionary<string, int> InitialGauges = new(StringComparer.Ordinal);
            internal int GaugeIncrement;

            public int InitialGauge(BattleParticipant actor, BattleEncounter encounter, BattleRandom random) =>
                InitialGauges.GetValueOrDefault(actor.InstanceId, BattleSession.FullGauge);

            public int GaugePerStep(BattleParticipant actor) => GaugeIncrement;

            public PhysicalHit Hit(BattleParticipant source, BattleParticipant target, bool guarding, BattleRandom random, bool targetAtHome = true, int damageDivisor = 1) =>
                new BattleBasicRules().Hit(source, target, guarding, random, targetAtHome, damageDivisor);
        }

        private static BattleSession CreateTransformInterruptedSession(bool fullStage, int hurtTicks = 10, uint formDuration = 192,
            StaggeredTransformRules rules = null, Action<BattleSession, BattleProgressSignal> progress = null)
        {
            var scenario = new BattleScenario
            {
                Variant = "PAL3A",
                Scene = "transform-interrupted",
                DataFingerprint = "transform-interrupted"
            };
            scenario.Pal3A.SpiritWheel.Charges = new[] { 3, 3, 3, 3, 3 };
            var nangong = new BattleParticipant
            {
                InstanceId = "A",
                ActorId = 101,
                Side = BattleSide.Ally,
                Slot = BattleSlot.Water,
                Attributes = new[] { 1000, 100, 200, 100, 50, 5, 10, 0, 0, 0, 0, 0 },
                Vitals = new[] { 777, 100, 200 }
            };
            var pengxu = new BattleParticipant
            {
                InstanceId = "P",
                ActorId = 103,
                Side = BattleSide.Ally,
                Slot = BattleSlot.Fire,
                Attributes = new[] { 2000, 100, 500, 100, 101, 5, 10, 0, 0, 0, 0, 0 },
                Vitals = new[] { 1000, 100, 500 }
            };
            var enemy = new BattleParticipant
            {
                InstanceId = "E",
                ActorId = 701,
                Side = BattleSide.Enemy,
                Slot = BattleSlot.Water,
                Attributes = new[] { 99999, 100, 500, 100, 30, 3, 0, 0, 0, 0, 0, 0 },
                Vitals = new[] { 99999, 100, 500 }
            };
            enemy.Skills.Add(new BattleSkill
            {
                Id = 4501,
                Level = 4,
                Mastered = true
            });
            scenario.Participants.AddRange(new[] { nangong, pengxu, enemy });

            var lethalSkill = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 4501,
                Name = "lethal strike",
                SkillTypeId = 0,
                SuccessRate = 100,
                Range = BattleTargetRange.OpponentSingle,
                Attributes = new[]
                {
                    new BattleAttributeEffect(0, BattleValueMode.Absolute, -100)
                }
            });
            var definitions = new BattleDefinitions("PAL3A", "transform-interrupted",
                new[] { lethalSkill },
                Array.Empty<BattleAbilityDefinition>(),
                new[]
                {
                    new BattleActorDefinition(new BattleActorData
                    {
                        InstanceId = "A",
                        Identity = 0
                    }),
                    new BattleActorDefinition(new BattleActorData
                    {
                        InstanceId = "P",
                        Identity = 2
                    }),
                    new BattleActorDefinition(new BattleActorData
                    {
                        InstanceId = "E"
                    })
                });
            IBattleCatalog catalog = fullStage
                ? new InterruptedTransformFullStageCatalog(scenario, hurtTicks, formDuration)
                : new InterruptedTransformNormalCatalog(hurtTicks, formDuration);
            var session = new BattleSession(new BattleSetup(scenario), catalog, rules ?? (IBattleRules)new ReadyRules(),
                definitions, progress: progress);
            session.SetAutomatic(BattleSide.Enemy, false);
            return session;
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void TransformWaitingWhileHurtDoesNotAwardConsumeOrTransformAfterHurtEnds(bool fullStage, bool die)
        {
            var signals = new List<BattleProgressSignal>();
            BattleSession session = CreateTransformInterruptedSession(fullStage, hurtTicks: 10, formDuration: 192,
                progress: (_, signal) => signals.Add(signal));
            Assert.That(session.Submit("A", BattleAction.Transform), Is.True);
            object actor = Actor(session, "A");
            Invoke(session, "PushBodyBlock", actor, false);
            session.Step();

            object stage = ProgressFormStage(session, "A");
            Assert.That(stage.GetType().GetField("Phase", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stage), Is.EqualTo(0));
            Assert.That(session.Pal3AForm("A").Pending, Is.True);
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False);

            if (die)
            {
                Invoke(session, "ChangeHp", actor, -999999, null, 0L, "killed while hurt before transform control started", false, false, false);
            }
            else
            {
                Assert.That(session.CancelAction("A"), Is.True);
            }

            for (int tick = 0; tick < 30; tick++)
            {
                session.Step();
            }

            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(session.Actors.Single(value => value.Id == "P").Alive, Is.True);
            BattleActorSnapshot nangong = session.Actors.Single(value => value.Id == "A");
            Assert.That(nangong.Alive, Is.EqualTo(!die));
            Assert.That(nangong.ModelAliveFlag, Is.EqualTo(!die));
            Assert.That((bool)Invoke(session, "PhysicalBodyIdle", actor), Is.True);
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False);
            Assert.That(session.Pal3AState.SpiritWheel.Charges, Is.EqualTo(new[] { 3, 3, 3, 3, 3 }));
            Assert.That(session.IsPal3ATransformed("A"), Is.False);
            Assert.That(session.Pal3AForm("A").Kind, Is.EqualTo(BattlePal3AFormKind.Human));
            Assert.That(session.Pal3AForm("A").Pending, Is.False);
            Assert.That(session.StageTasks.Any(task => task.Owner == "A" && task.Kind == "PAL3A form"), Is.False);
            Assert.That(session.Events.Any(entry => entry.Kind == BattleEventKind.Cancelled && entry.Source == "A"), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TransformKilledByEarlierQueuedEnemySkillBeforePhaseZeroDoesNotAwardConsumeOrTransform(bool fullStage)
        {
            var signals = new List<BattleProgressSignal>();
            var rules = new StaggeredTransformRules
            {
                GaugeIncrement = 10
            };
            rules.InitialGauges["E"] = BattleSession.FullGauge;
            rules.InitialGauges["A"] = BattleSession.FullGauge - (fullStage ? 30 : 20);
            rules.InitialGauges["P"] = 0;

            BattleSession session = CreateTransformInterruptedSession(fullStage, hurtTicks: 10, formDuration: 192,
                rules: rules, progress: (_, signal) => signals.Add(signal));
            Assert.That(session.WaitingActor, Is.EqualTo("E"));
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Skill, "A", 4501)), Is.True);

            for (int tick = 0; tick < (fullStage ? 3 : 2); tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.Actors.Single(value => value.Id == "A").Alive, Is.True);
            Assert.That(session.Submit("A", BattleAction.Transform), Is.True);

            for (int tick = 0; tick < 70; tick++)
            {
                session.Step();
            }

            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(session.Actors.Single(value => value.Id == "P").Alive, Is.True);
            BattleActorSnapshot nangong = session.Actors.Single(value => value.Id == "A");
            Assert.That(nangong.Hp, Is.Zero);
            Assert.That(nangong.Alive, Is.False);
            Assert.That(nangong.ModelAliveFlag, Is.False);
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False);
            Assert.That(session.Pal3AState.SpiritWheel.Charges, Is.EqualTo(new[] { 3, 3, 3, 3, 3 }));
            Assert.That(session.IsPal3ATransformed("A"), Is.False);
            Assert.That(session.Pal3AForm("A").Kind, Is.EqualTo(BattlePal3AFormKind.Human));
            Assert.That(session.Pal3AForm("A").Pending, Is.False);
            Assert.That(session.StageTasks.Any(task => task.Owner == "A" && task.Kind == "PAL3A form"), Is.False);
            Assert.That(session.Events.Any(entry => entry.Kind == BattleEventKind.Cancelled && entry.Source == "A"), Is.True);
        }

        [Test]
        public void TransformDeathBeforeStagePreparationDoesNotQueueAwardConsumeOrTransform()
        {
            var signals = new List<BattleProgressSignal>();
            BattleSession session = CreateTransformInterruptedSession(fullStage: false, progress: (_, signal) => signals.Add(signal));
            Assert.That(session.Submit("A", BattleAction.Transform), Is.True);
            Invoke(session, "ChangeHp", Actor(session, "A"), -999999, null, 0L, "killed before transform stage preparation", false, false, false);

            for (int tick = 0; tick < 20; tick++)
            {
                session.Step();
            }

            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(session.Actors.Single(value => value.Id == "P").Alive, Is.True);
            Assert.That(session.Actors.Single(value => value.Id == "A").Alive, Is.False);
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False);
            Assert.That(session.Pal3AState.SpiritWheel.Charges, Is.EqualTo(new[] { 3, 3, 3, 3, 3 }));
            Assert.That(session.IsPal3ATransformed("A"), Is.False);
            Assert.That(session.Pal3AForm("A").Kind, Is.EqualTo(BattlePal3AFormKind.Human));
            Assert.That(session.Pal3AForm("A").Pending, Is.False);
            Assert.That(session.StageTasks.Any(task => task.Owner == "A" && task.Kind == "PAL3A form"), Is.False);
        }

        [Test]
        public void TransformDeathDuringPreSwapPhaseCancelsWithoutPosthumousSwapOrTimeFreeze()
        {
            var signals = new List<BattleProgressSignal>();
            BattleSession session = CreateTransformInterruptedSession(fullStage: false, formDuration: 1920,
                progress: (_, signal) => signals.Add(signal));
            Assert.That(session.Submit("A", BattleAction.Transform), Is.True);
            session.Step();
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));
            Assert.That(session.IsPal3ATransformed("A"), Is.False);
            Assert.That(session.Pal3AForm("A").Pending, Is.True);

            long simulationTickBeforeDeath = session.SimulationTick;
            Invoke(session, "ChangeHp", Actor(session, "A"), -999999, null, 0L, "killed during pre-swap phase", false, false, false);

            for (int tick = 0; tick < 30; tick++)
            {
                session.Step();
            }

            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(session.SimulationTick, Is.GreaterThan(simulationTickBeforeDeath));
            Assert.That(typeof(BattleSession).GetField("_absoluteTimeActor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session), Is.Null);
            Assert.That(session.Actors.Single(value => value.Id == "A").Alive, Is.False);
            Assert.That(session.IsPal3ATransformed("A"), Is.False);
            Assert.That(session.Pal3AForm("A").Kind, Is.EqualTo(BattlePal3AFormKind.Human));
            Assert.That(session.Pal3AForm("A").Pending, Is.False);
            Assert.That(session.Pal3AState.SpiritWheel.Charges, Is.EqualTo(new[] { 3, 3, 3, 3, 3 }));
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TransformSuccessAndNaturalExpiryAwardProgressTwentyThreeOnEntryAndExit(bool fullStage)
        {
            var signals = new List<BattleProgressSignal>();
            BattleSession session = CreateTransformInterruptedSession(fullStage, formDuration: 192,
                progress: (_, signal) => signals.Add(signal));
            Assert.That(session.Submit("A", BattleAction.Transform), Is.True);

            for (int tick = 0; tick < 40 && (!session.IsPal3ATransformed("A") || session.Pal3AForm("A").Pending); tick++)
            {
                session.Step();
            }

            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(session.IsPal3ATransformed("A"), Is.True);
            Assert.That(session.Pal3AForm("A").Kind, Is.EqualTo(BattlePal3AFormKind.NangongFireBeast));
            Assert.That(session.Pal3AForm("A").Pending, Is.False);
            Assert.That(session.Pal3AForm("A").RoundLimit, Is.EqualTo(3));
            Assert.That(session.Pal3AState.SpiritWheel.Charges, Is.All.Zero);
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));

            object actor = Actor(session, "A");
            for (int round = 0; round <= session.Pal3AForm("A").RoundLimit; round++)
            {
                Invoke(session, "AdvancePal3AFormsOnRound", actor);
            }

            Assert.That(session.Pal3AForm("A").Pending, Is.True);
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(1));

            for (int tick = 0; tick < 40 && session.Pal3AForm("A").Pending; tick++)
            {
                session.Step();
            }

            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(session.IsPal3ATransformed("A"), Is.False);
            Assert.That(session.Pal3AForm("A").Kind, Is.EqualTo(BattlePal3AFormKind.Human));
            Assert.That(session.Pal3AForm("A").Pending, Is.False);
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(2));

            for (int tick = 0; tick < 5; tick++)
            {
                session.Step();
            }

            session.Abort();
            Assert.That(signals.Count(signal => signal.Index == 23), Is.EqualTo(2));
        }
    }
}
