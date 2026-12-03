// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using NUnit.Framework;
    using Pal3.Battle;

    public sealed class BattleFleeOutcomePhysicalTests
    {
        private const int SelfKillSkillId = 4501;

        private const int LootItemId = 6201;

        private const int ProgressRewardItemId = 6618;

        private sealed class Catalog : IBattleCatalog, IBattlePhysicalTimings, IBattleAbilityTimings, IBattleStageGeometry, IBattlePal3AFormCatalog
        {
            private readonly string _variant;

            internal Catalog(string variant) => _variant = variant;

            public int Priority(string actor) => actor == "A" ? 0 : actor == "B" ? 1 : 5;

            public int GuardEntry(string actor) => 2;

            public int Hurt(string actor) => 5;

            public int SpImpact(string actor) => 0;

            public int DamageDivisor(string actor) => 1;

            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

            public AttackTiming Ability(string actor, BattleAbilityDefinition ability) =>
                ability.Id == SelfKillSkillId
                    ? new AttackTiming(0, 90, new[] { 70 }, preparationTicks: 10)
                    : new AttackTiming(0, 5, new[] { 2 });

            public BattlePhysicalStageProfile Physical(string actor)
            {
                var animations = Enum.GetValues(typeof(BattlePose)).Cast<BattlePose>().ToDictionary(
                    pose => pose,
                    pose => new BattlePhysicalAnimation(
                        pose.ToString(),
                        5,
                        10,
                        new[] { new BattlePhysicalMarker(4, BattlePhysicalMarkerKind.Over) }));
                return new BattlePhysicalStageProfile(
                    _variant,
                    actor == "E" ? 701 : actor == "A" ? 101 : 102,
                    actor == "E" ? -1 : actor == "A" ? 0 : 1,
                    1,
                    1,
                    animations);
            }

            public BattleMovementPoint InitialHome(string actor) => actor switch
            {
                "A" => new BattleMovementPoint(-300, 0, -300),
                "B" => new BattleMovementPoint(300, 0, 300),
                _ => new BattleMovementPoint(200, 0, 200)
            };

            public BattleMovementPoint FormationHome(string actor, BattleSlot slot) => InitialHome(actor);

            public IReadOnlyList<BattleMovementPlan> PlanFormationMove(string actor, BattleMovementPoint from, BattleMovementPoint to, bool crossing) =>
                new[] { new BattleMovementPlan(BattleMovementKind.Run, from, to) };

            public BattleAttackPlan PlanAttack(string source, string target, BattleMovementPoint from, BattleMovementPoint to) =>
                new(Attack(source, target), from, from, to);

            public BattlePhysicalAnimation FormChangeAnimation(string actorId, bool transformed) =>
                new(
                    "z20",
                    5,
                    10,
                    new[] { new BattlePhysicalMarker(4, BattlePhysicalMarkerKind.Over) });

            public void ActivatePal3AForm(string actorId, BattlePal3AFormKind kind)
            {
            }
        }

        private sealed class Rules : IBattleRules
        {
            private readonly bool _enemyReadyAtStart;

            private readonly bool _enemyReadyOnFirstStep;

            internal Rules(bool enemyReadyAtStart, bool enemyReadyOnFirstStep)
            {
                _enemyReadyAtStart = enemyReadyAtStart;
                _enemyReadyOnFirstStep = enemyReadyOnFirstStep;
            }

            public int InitialGauge(BattleParticipant actor, BattleEncounter encounter, BattleRandom random)
            {
                if (actor.InstanceId == "A")
                {
                    return BattleSession.FullGauge;
                }

                if (actor.InstanceId == "E")
                {
                    if (_enemyReadyAtStart)
                    {
                        return BattleSession.FullGauge;
                    }

                    if (_enemyReadyOnFirstStep)
                    {
                        return BattleSession.FullGauge - 1;
                    }
                }

                return 0;
            }

            public int GaugePerStep(BattleParticipant actor) => 1;

            public PhysicalHit Hit(BattleParticipant source, BattleParticipant target, bool guarding, BattleRandom random, bool targetAtHome = true, int damageDivisor = 1) =>
                new(-1, false, false);
        }

        private sealed class Audio : IBattleEffectDirector, IBattleAudio, IBattleMovementAudio
        {
            private long _nextHandle;

            public List<string> Cues
            {
                get;
            } = new();

            public long Start(BattleEffectRequest request) => ++_nextHandle;

            public bool IsRunning(long handle) => false;

            public void Stop(long handle)
            {
            }

            public void Advance(long frame, float scaledSeconds, float unscaledSeconds)
            {
            }

            public void PlaySound(string sound) => Cues.Add(sound);

            public void PlayMovementSound(string actor, string sound, bool loop) => Cues.Add("start:" + actor + ":" + sound + ":" + loop);

            public void StopMovementSound(string actor) => Cues.Add("stop:" + actor);

            public void StopBodySounds() => Cues.Add("clear");
        }

        private static BattleParticipant Participant(string id, BattleSide side, bool selfKillSkill = false)
        {
            var participant = new BattleParticipant
            {
                InstanceId = id,
                ActorId = side == BattleSide.Enemy ? 701 : id == "A" ? 101 : 102,
                Side = side,
                Slot = id == "B" ? BattleSlot.Fire : BattleSlot.Water,
                Level = id == "A" ? 20 : 10,
                Attributes = new[] { 100, 100, 100, 10, 10, id == "A" ? 29 : 3, id == "A" ? 20 : 10, 0, 0, 0, 0, 0 },
                Vitals = new[] { 100, 100, 100 }
            };
            if (selfKillSkill)
            {
                participant.Skills.Add(new BattleSkill
                {
                    Id = SelfKillSkillId,
                    Level = 4,
                    Mastered = true
                });
            }

            return participant;
        }

        private static (BattleSetup Setup, BattleDefinitions Definitions, BattleSession Session, Audio Audio, List<BattleProgressSignal> Signals) Create(
            string variant,
            bool enemyFlee = false,
            bool enemySelfKill = false,
            bool nangongStartsTransformed = false,
            bool grantProgressRewardOnVictory = false)
        {
            var scenario = new BattleScenario
            {
                Variant = variant,
                Scene = "portable",
                DataFingerprint = "flee-outcome-physical",
                Seed = 1,
                Money = 50
            };
            if (nangongStartsTransformed)
            {
                scenario.Pal3A.NangongStartsTransformed = true;
            }

            scenario.Participants.Add(Participant("A", BattleSide.Ally));
            scenario.Participants.Add(Participant("B", BattleSide.Ally));
            scenario.Participants.Add(Participant("E", BattleSide.Enemy, selfKillSkill: enemySelfKill));

            BattleAbilityDefinition[] skills = enemySelfKill
                ? new[]
                {
                    new BattleAbilityDefinition(new BattleAbilityData
                    {
                        Id = SelfKillSkillId,
                        Name = "enemy self kill",
                        IsMagic = false,
                        SkillTypeId = 0,
                        SuccessRate = 100,
                        Range = BattleTargetRange.OwnSingle,
                        Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, -1000) }
                    })
                }
                : Array.Empty<BattleAbilityDefinition>();

            var definitions = new BattleDefinitions(
                variant,
                scenario.DataFingerprint,
                skills,
                Array.Empty<BattleAbilityDefinition>(),
                scenario.Participants.Select(actor => new BattleActorDefinition(new BattleActorData
                {
                    InstanceId = actor.InstanceId,
                    Identity = actor.Side == BattleSide.Enemy ? -1 : actor.InstanceId == "A" ? 0 : 1,
                    EscapePercent = enemyFlee && actor.Side == BattleSide.Enemy ? 100 : 0,
                    ExperienceReward = actor.Side == BattleSide.Enemy ? 200 : 0,
                    MoneyReward = actor.Side == BattleSide.Enemy ? 350 : 0,
                    LootItem = actor.Side == BattleSide.Enemy ? LootItemId : 0,
                    LootCount = actor.Side == BattleSide.Enemy ? 2 : 0
                })));

            var signals = new List<BattleProgressSignal>();
            var audio = new Audio();
            var setup = new BattleSetup(scenario);
            var rules = new Rules(enemyReadyAtStart: enemySelfKill, enemyReadyOnFirstStep: enemyFlee);
            var session = new BattleSession(
                setup,
                new Catalog(variant),
                rules,
                definitions,
                effects: audio,
                progress: (current, signal) =>
                {
                    signals.Add(signal);
                    if (grantProgressRewardOnVictory &&
                        signal.Index == 18 &&
                        signal.Kind == BattleProgressSignalKind.IncrementCounter)
                    {
                        Assert.That(current.GrantProgressItem(ProgressRewardItemId), Is.EqualTo(1));
                    }
                });
            session.SetAutomatic(BattleSide.Ally, false);
            session.SetAutomatic(BattleSide.Enemy, false);
            return (setup, definitions, session, audio, signals);
        }

        private static BattleActorSnapshot Actor(BattleSession session, string id) =>
            session.Actors.Single(actor => actor.Id == id);

        private static void StepUntil(BattleSession session, Func<bool> condition, int limit = 1200)
        {
            while (!condition() && session.Status == BattleSessionStatus.Running && limit-- > 0)
            {
                session.Step();
            }

            Assert.That(session.Status, Is.Not.EqualTo(BattleSessionStatus.Faulted), session.Result?.Reason);
            Assert.That(condition(), Is.True, session.Result?.Reason);
        }

        private static void AssertReplayEquivalent(BattleSetup setup, string variant, BattleSession session, Audio audio)
        {
            var replayAudio = new Audio();
            BattleSession replay = BattleReplay.Recreate(setup, new Catalog(variant), session, replayAudio);
            Assert.That(replay.Status, Is.EqualTo(session.Status));
            Assert.That(replay.Result.Winner, Is.EqualTo(session.Result.Winner));
            Assert.That(replay.Result.Escaped, Is.EqualTo(session.Result.Escaped));
            Assert.That(replay.Result.MoneyBefore, Is.EqualTo(session.Result.MoneyBefore));
            Assert.That(replay.Result.MoneyAfter, Is.EqualTo(session.Result.MoneyAfter));
            Assert.That(
                replay.Result.Rewards.Select(reward => (reward.Actor, reward.ExperienceGained, reward.ExperienceAfter)),
                Is.EqualTo(session.Result.Rewards.Select(reward => (reward.Actor, reward.ExperienceGained, reward.ExperienceAfter))));
            Assert.That(
                replay.Result.Loot.Select(item => (item.Id, item.Count)),
                Is.EqualTo(session.Result.Loot.Select(item => (item.Id, item.Count))));
            Assert.That(
                replay.Result.Items.Select(item => (item.Id, item.Count)),
                Is.EqualTo(session.Result.Items.Select(item => (item.Id, item.Count))));
            Assert.That(replay.ProgressAwards, Is.EqualTo(session.ProgressAwards));
            Assert.That(
                replay.Events.Select(entry => (entry.Tick, entry.Kind, entry.Source, entry.Target, entry.ActionId, entry.ActualDelta, entry.RandomState)),
                Is.EqualTo(session.Events.Select(entry => (entry.Tick, entry.Kind, entry.Source, entry.Target, entry.ActionId, entry.ActualDelta, entry.RandomState))));
            Assert.That(replayAudio.Cues, Is.EqualTo(audio.Cues));
        }

        [Test]
        public void Pal3ALastEnemyFleeDuringRunningPartyEscapeCompletesAllyVictoryWithoutFault()
        {
            var (setup, _, session, audio, signals) = Create(
                "PAL3A",
                enemyFlee: true,
                grantProgressRewardOnVictory: true);

            Assert.That(session.Submit("A", BattleAction.Flee), Is.True, session.CanSubmit("A", BattleAction.Flee));

            StepUntil(session, () => session.FleeResult?.Success == true);
            Assert.That(Actor(session, "E").Fleeing, Is.True);
            Assert.That(Actor(session, "E").Escaped, Is.False);
            Assert.That(Actor(session, "A").Movement, Is.Not.Null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null);
            Assert.That(audio.Cues, Does.Contain("start:A:we011:False"));
            Assert.That(audio.Cues, Does.Contain("start:B:we001:False"));

            StepUntil(session, () => Actor(session, "E").Escaped);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running));
            Assert.That(session.IsResolvingOutcome, Is.True);
            Assert.That(
                signals.Where(signal => signal.Index == 18).Select(signal => signal.Kind),
                Is.EqualTo(new[] { BattleProgressSignalKind.IncrementCounter }));
            Assert.That(Actor(session, "A").Movement, Is.Not.Null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null);

            StepUntil(session, () => Actor(session, "A").Movement == null);
            Assert.That(Actor(session, "A").Position.X, Is.EqualTo(-800f));
            Assert.That(Actor(session, "A").Position.Z, Is.EqualTo(-800f));
            Assert.That(Actor(session, "B").Movement, Is.Not.Null, "Initiator must finish before the second ally.");
            Assert.That(Actor(session, "B").Position.X, Is.GreaterThan(-800f));
            Assert.That(Actor(session, "B").Position.Z, Is.GreaterThan(-800f));

            StepUntil(session, () => Actor(session, "B").Movement == null);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running));
            Assert.That(session.FleeResult, Is.Not.Null);
            Assert.That(session.StageTasks.All(task => task.Kind != "party flee"), Is.True);
            BattleMovementPoint stoppedPosition = Actor(session, "B").Position;
            Assert.That(stoppedPosition.X, Is.GreaterThan(-800f));
            Assert.That(stoppedPosition.Z, Is.GreaterThan(-800f));
            Assert.That(Actor(session, "B").Pose, Is.EqualTo(BattlePose.Idle));
            Assert.That(audio.Cues, Does.Contain("stop:B"));
            Assert.That(audio.Cues, Does.Not.Contain("clear"));

            for (int tick = 0; tick < 5; tick++)
            {
                session.Step();
            }

            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(Actor(session, "B").Movement, Is.Null);
            Assert.That(Actor(session, "B").Position, Is.EqualTo(stoppedPosition));
            Assert.That(Actor(session, "B").Pose, Is.EqualTo(BattlePose.Idle));

            StepUntil(session, () => session.Status != BattleSessionStatus.Running);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed), session.Result?.Reason);
            Assert.That(session.Result.Winner, Is.EqualTo(BattleSide.Ally));
            Assert.That(session.Result.Escaped, Is.False);
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False);
            Assert.That(session.StageTasks, Is.Empty);
            Assert.That(
                signals.Where(signal => signal.Index == 18).Select(signal => signal.Kind),
                Is.EqualTo(new[] { BattleProgressSignalKind.IncrementCounter }));
            Assert.That(session.ProgressAwards.Count, Is.EqualTo(1));
            Assert.That(session.ProgressAwards[0].ItemId, Is.EqualTo(ProgressRewardItemId));
            Assert.That(session.ProgressAwards[0].ActualCount, Is.EqualTo(1));
            Assert.That(session.Result.Items.Single(item => item.Id == ProgressRewardItemId).Count, Is.EqualTo(1));
            Assert.That(audio.Cues.IndexOf("stop:B"), Is.GreaterThanOrEqualTo(0));
            Assert.That(audio.Cues.IndexOf("stop:B"), Is.LessThan(audio.Cues.IndexOf("clear")));

            AssertReplayEquivalent(setup, "PAL3A", session, audio);
        }

        [Test]
        public void Pal3ALastEnemySelfKillDuringRunningPartyEscapeSettlesRewardsWithoutFault()
        {
            var (setup, _, session, audio, signals) = Create(
                "PAL3A",
                enemySelfKill: true,
                grantProgressRewardOnVictory: true);

            Assert.That(session.Submit("A", BattleAction.Flee), Is.True, session.CanSubmit("A", BattleAction.Flee));
            var enemySkill = new BattleCommand("E", BattleAction.Skill, "E", SelfKillSkillId);
            Assert.That(session.Submit(enemySkill), Is.True, session.CanSubmit(enemySkill));

            StepUntil(session, () => session.FleeResult?.Success == true);
            Assert.That(Actor(session, "E").Alive, Is.True);
            Assert.That(Actor(session, "A").Movement, Is.Not.Null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null);

            StepUntil(session, () => !Actor(session, "E").Alive);
            Assert.That(Actor(session, "E").Hp, Is.Zero);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running));
            Assert.That(session.IsResolvingOutcome, Is.True);
            Assert.That(
                signals.Where(signal => signal.Index == 18).Select(signal => signal.Kind),
                Is.EqualTo(new[] { BattleProgressSignalKind.IncrementCounter }));
            Assert.That(Actor(session, "A").Movement, Is.Not.Null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null);

            StepUntil(session, () => Actor(session, "A").Movement == null);
            Assert.That(Actor(session, "A").Position.X, Is.EqualTo(-800f));
            Assert.That(Actor(session, "A").Position.Z, Is.EqualTo(-800f));
            Assert.That(Actor(session, "B").Movement, Is.Not.Null, "Initiator must finish before the second ally.");
            Assert.That(Actor(session, "B").Position.X, Is.GreaterThan(-800f));
            Assert.That(Actor(session, "B").Position.Z, Is.GreaterThan(-800f));

            StepUntil(session, () => Actor(session, "B").Movement == null);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running));
            Assert.That(session.FleeResult, Is.Not.Null);
            Assert.That(session.StageTasks.All(task => task.Kind != "party flee"), Is.True);
            BattleMovementPoint stoppedPosition = Actor(session, "B").Position;
            Assert.That(stoppedPosition.X, Is.GreaterThan(-800f));
            Assert.That(stoppedPosition.Z, Is.GreaterThan(-800f));
            Assert.That(Actor(session, "B").Pose, Is.EqualTo(BattlePose.Idle));
            Assert.That(audio.Cues, Does.Contain("stop:B"));
            Assert.That(audio.Cues, Does.Not.Contain("clear"));

            for (int tick = 0; tick < 5; tick++)
            {
                session.Step();
            }

            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running), session.Result?.Reason);
            Assert.That(Actor(session, "B").Movement, Is.Null);
            Assert.That(Actor(session, "B").Position, Is.EqualTo(stoppedPosition));
            Assert.That(Actor(session, "B").Pose, Is.EqualTo(BattlePose.Idle));

            StepUntil(session, () => session.Status != BattleSessionStatus.Running);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed), session.Result?.Reason);
            Assert.That(session.Result.Winner, Is.EqualTo(BattleSide.Ally));
            Assert.That(session.Result.Escaped, Is.False);
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False);
            Assert.That(session.StageTasks, Is.Empty);
            Assert.That(
                signals.Where(signal => signal.Index == 18).Select(signal => signal.Kind),
                Is.EqualTo(new[] { BattleProgressSignalKind.IncrementCounter }));
            Assert.That(session.Result.MoneyBefore, Is.EqualTo(50));
            Assert.That(session.Result.MoneyAfter, Is.EqualTo(400));
            Assert.That(session.Result.Rewards.Single(reward => reward.Actor == "A").ExperienceGained, Is.EqualTo(100));
            Assert.That(session.Result.Rewards.Single(reward => reward.Actor == "B").ExperienceGained, Is.EqualTo(100));
            Assert.That(
                session.Result.Loot.Select(item => (item.Id, item.Count)),
                Is.EqualTo(new[] { (LootItemId, 2) }));
            Assert.That(session.Result.Items.Single(item => item.Id == LootItemId).Count, Is.EqualTo(2));
            Assert.That(session.Result.Items.Single(item => item.Id == ProgressRewardItemId).Count, Is.EqualTo(1));
            Assert.That(session.ProgressAwards.Count, Is.EqualTo(1));
            Assert.That(session.ProgressAwards[0].ItemId, Is.EqualTo(ProgressRewardItemId));
            Assert.That(audio.Cues.IndexOf("stop:B"), Is.GreaterThanOrEqualTo(0));
            Assert.That(audio.Cues.IndexOf("stop:B"), Is.LessThan(audio.Cues.IndexOf("clear")));

            AssertReplayEquivalent(setup, "PAL3A", session, audio);
        }

        [Test]
        public void Pal3ALastEnemySelfKillWithTransformedAllyDuringRunningFleeCompletesVictoryReturn()
        {
            var (setup, _, session, audio, signals) = Create(
                "PAL3A",
                enemySelfKill: true,
                nangongStartsTransformed: true,
                grantProgressRewardOnVictory: true);

            Assert.That(session.IsPal3ATransformed("A"), Is.True);
            Assert.That(session.Submit("A", BattleAction.Flee), Is.True, session.CanSubmit("A", BattleAction.Flee));
            var enemySkill = new BattleCommand("E", BattleAction.Skill, "E", SelfKillSkillId);
            Assert.That(session.Submit(enemySkill), Is.True, session.CanSubmit(enemySkill));

            StepUntil(session, () => session.FleeResult?.Success == true);
            StepUntil(session, () => !Actor(session, "E").Alive);
            Assert.That(Actor(session, "A").Movement, Is.Not.Null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null);

            StepUntil(session, () => Actor(session, "A").Movement == null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null, "Initiator must finish before the second ally.");

            StepUntil(session, () => Actor(session, "B").Movement == null);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running));
            Assert.That(audio.Cues, Does.Contain("stop:B"));
            Assert.That(audio.Cues, Does.Not.Contain("clear"));

            StepUntil(session, () => session.Status != BattleSessionStatus.Running);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed), session.Result?.Reason);
            Assert.That(session.Result.Winner, Is.EqualTo(BattleSide.Ally));
            Assert.That(session.Result.Escaped, Is.False);
            Assert.That(session.IsPal3ATransformed("A"), Is.False);
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False);
            Assert.That(
                signals.Where(signal => signal.Index == 18).Select(signal => signal.Kind),
                Is.EqualTo(new[] { BattleProgressSignalKind.IncrementCounter }));
            Assert.That(signals.Any(signal => signal.Index == 23), Is.False);
            Assert.That(session.Result.MoneyAfter, Is.EqualTo(400));
            Assert.That(session.Result.Rewards.Single(reward => reward.Actor == "A").ExperienceGained, Is.EqualTo(100));
            Assert.That(session.Result.Rewards.Single(reward => reward.Actor == "B").ExperienceGained, Is.EqualTo(100));
            Assert.That(session.Result.Items.Single(item => item.Id == ProgressRewardItemId).Count, Is.EqualTo(1));
            Assert.That(audio.Cues.IndexOf("stop:B"), Is.LessThan(audio.Cues.IndexOf("clear")));

            AssertReplayEquivalent(setup, "PAL3A", session, audio);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Pal3LastEnemyDeathOrFleeDuringRunningPartyEscapePreservesNativeEscapeContract(bool enemyFlee)
        {
            var (setup, _, session, audio, signals) = Create(
                "PAL3",
                enemyFlee: enemyFlee,
                enemySelfKill: !enemyFlee);

            Assert.That(session.Submit("A", BattleAction.Flee), Is.True, session.CanSubmit("A", BattleAction.Flee));
            if (!enemyFlee)
            {
                var enemySkill = new BattleCommand("E", BattleAction.Skill, "E", SelfKillSkillId);
                Assert.That(session.Submit(enemySkill), Is.True, session.CanSubmit(enemySkill));
            }

            StepUntil(session, () => session.FleeResult?.Success == true);
            StepUntil(session, () => enemyFlee ? Actor(session, "E").Escaped : !Actor(session, "E").Alive);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Running));
            Assert.That(Actor(session, "A").Movement, Is.Not.Null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null);

            StepUntil(session, () => Actor(session, "A").Movement == null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null, "Initiator must finish before the second ally.");
            Assert.That(Actor(session, "B").Position.X, Is.GreaterThan(-800f));

            StepUntil(session, () => session.Status != BattleSessionStatus.Running);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed), session.Result?.Reason);
            Assert.That(session.Result.Escaped, Is.True);
            Assert.That(session.Result.Winner, Is.Null);
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False);
            Assert.That(signals, Is.Empty);
            Assert.That(audio.Cues, Does.Contain("start:A:we011:False"));
            Assert.That(audio.Cues, Does.Contain("stop:A"));
            Assert.That(audio.Cues, Does.Contain("clear"));

            if (enemyFlee)
            {
                Assert.That(session.Result.MoneyAfter, Is.EqualTo(50));
                Assert.That(session.Result.Rewards.All(reward => reward.ExperienceGained == 0), Is.True);
                Assert.That(session.Result.Loot, Is.Empty);
            }
            else
            {
                Assert.That(session.Result.MoneyAfter, Is.EqualTo(400));
                Assert.That(session.Result.Rewards.Single(reward => reward.Actor == "A").ExperienceGained, Is.EqualTo(100));
                Assert.That(session.Result.Rewards.Single(reward => reward.Actor == "B").ExperienceGained, Is.EqualTo(100));
                Assert.That(
                    session.Result.Loot.Select(item => (item.Id, item.Count)),
                    Is.EqualTo(new[] { (LootItemId, 2) }));
            }

            AssertReplayEquivalent(setup, "PAL3", session, audio);
        }

        [Test]
        public void Pal3AOrdinaryRunningPartyEscapePreservesEscapeAndResetsProgressEighteen()
        {
            var (setup, _, session, audio, signals) = Create("PAL3A");

            Assert.That(session.Submit("A", BattleAction.Flee), Is.True, session.CanSubmit("A", BattleAction.Flee));

            StepUntil(session, () => session.FleeResult?.Success == true);
            Assert.That(Actor(session, "A").Movement, Is.Not.Null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null);

            StepUntil(session, () => Actor(session, "A").Movement == null);
            Assert.That(Actor(session, "B").Movement, Is.Not.Null, "Initiator must finish before the second ally.");
            Assert.That(Actor(session, "B").Position.X, Is.GreaterThan(-800f));

            StepUntil(session, () => session.Status != BattleSessionStatus.Running);
            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed), session.Result?.Reason);
            Assert.That(session.Result.Escaped, Is.True);
            Assert.That(session.Result.Winner, Is.Null);
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.Fault), Is.False);
            Assert.That(
                signals.Where(signal => signal.Index == 18).Select(signal => signal.Kind),
                Is.EqualTo(new[] { BattleProgressSignalKind.ResetCounter }));
            Assert.That(audio.Cues, Does.Contain("start:A:we011:False"));
            Assert.That(audio.Cues, Does.Contain("start:B:we001:False"));
            Assert.That(audio.Cues, Does.Contain("stop:A"));
            Assert.That(audio.Cues, Does.Contain("clear"));

            AssertReplayEquivalent(setup, "PAL3A", session, audio);
        }
    }
}
