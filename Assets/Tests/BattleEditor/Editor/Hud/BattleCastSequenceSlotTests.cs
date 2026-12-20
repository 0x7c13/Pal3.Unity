// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    public sealed class BattleCastSequenceSlotTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private sealed class Catalog : IBattleCatalog, IBattleStageGeometry, IBattlePhysicalTimings, IBattleAbilityTimings
        {
            internal readonly BattleScenario Scenario;
            internal readonly Dictionary<string, BattlePhysicalStageProfile> Profiles = new();
            internal int AbilityBodyTicks = 8;

            internal Catalog(BattleScenario scenario)
            {
                Scenario = scenario;
                foreach (BattleParticipant actor in scenario.Participants)
                {
                    var animations = Enum.GetValues(typeof(BattlePose)).Cast<BattlePose>().ToDictionary(pose => pose,
                        pose => new BattlePhysicalAnimation(pose.ToString(), 5, 10,
                            pose == BattlePose.Attacking ? new[] { new BattlePhysicalMarker(2, BattlePhysicalMarkerKind.Work) } : null, 480));
                    Profiles.Add(actor.InstanceId, new BattlePhysicalStageProfile(scenario.Variant, actor.ActorId,
                        actor.Side == BattleSide.Ally ? actor.InstanceId == "A" ? 0 : 1 : -1, 1, 1, animations));
                }
            }

            public BattlePhysicalStageProfile Physical(string actor) => Profiles[actor];

            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

            public AttackTiming Ability(string actor, BattleAbilityDefinition ability) => new(0, AbilityBodyTicks, new[] { 2 }, bodyAnimationTicks: AbilityBodyTicks);

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => 8;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => actor == "A" ? 0 : actor == "B" ? 1 : 5;

            public int DamageDivisor(string actor) => 1;

            public BattleMovementPoint InitialHome(string actor) =>
                actor == "A" ? new(0, 0, 0) : actor == "B" ? new(100, 0, 0) : new(200, 0, 0);

            public BattleMovementPoint FormationHome(string actor, BattleSlot slot) => InitialHome(actor);

            public BattleAttackPlan PlanAttack(string source, string target, BattleMovementPoint sourceHome, BattleMovementPoint targetHome) =>
                new(Attack(source, target), sourceHome, sourceHome, targetHome);

            public IReadOnlyList<BattleMovementPlan> PlanFormationMove(string actor, BattleMovementPoint from, BattleMovementPoint to, bool midpoint) =>
                new[] { new BattleMovementPlan(BattleMovementKind.Run, from, to) };
        }

        private sealed class Rules : IBattleRules
        {
            internal readonly Dictionary<string, int> InitialGauges = new();
            internal int GaugeIncrement = 35;

            public int InitialGauge(BattleParticipant actor, BattleEncounter encounter, BattleRandom random) =>
                InitialGauges.GetValueOrDefault(actor.InstanceId, BattleSession.FullGauge);

            public int GaugePerStep(BattleParticipant actor) => GaugeIncrement;

            public PhysicalHit Hit(BattleParticipant source, BattleParticipant target, bool guarding, BattleRandom random, bool targetAtHome = true, int damageDivisor = 1) =>
                new(-10, false, false);
        }

        private static BattleActorSnapshot SnapshotActor(
            int gauge,
            int castGauge,
            bool castSlotActive,
            BattlePose pose,
            BattleAction? currentAction = null,
            bool alive = true,
            bool escaped = false)
        {
            var actor = new BattleActorSnapshot();
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Id), Members).SetValue(actor, "A");
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Gauge), Members).SetValue(actor, gauge);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.CastGauge), Members).SetValue(actor, castGauge);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.CastSlotActive), Members).SetValue(actor, castSlotActive);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Pose), Members).SetValue(actor, pose);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.CurrentAction), Members).SetValue(actor, currentAction);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.AliveFlag), Members).SetValue(actor, alive);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Escaped), Members).SetValue(actor, escaped);
            return actor;
        }

        private static BattleParticipant Participant(
            string id,
            BattleSide side,
            BattleSlot slot,
            int attack = 20,
            int defense = 10,
            int speed = 3,
            int hp = 500) =>
            new()
            {
                InstanceId = id,
                ActorId = side == BattleSide.Ally ? 101 : 7311,
                Side = side,
                Slot = slot,
                Level = 10,
                Vitals = new[] { hp, 50, 200 },
                Attributes = new[] { hp, 100, 200, attack, defense, speed, 10, 0, 0, 0, 0, 0 }
            };

        private static BattleAbilityDefinition Magic(int id = 301, int rank = 1, int power = -40) =>
            new(new BattleAbilityData
            {
                Id = id,
                Name = "test magic " + id,
                IsMagic = true,
                SpellRank = rank,
                SkillTypeId = 2,
                ElementMask = 2,
                Range = BattleTargetRange.OpponentSingle,
                Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 10) },
                Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, power) }
            });

        private static BattleSession CreateSession(
            string variant,
            out Catalog catalog,
            out Rules rules,
            bool secondAlly = false,
            int allyAttack = 20,
            int allyDefense = 10,
            int allySpeed = 3,
            int enemyAttack = 20,
            int enemyDefense = 10,
            int enemySpeed = 3,
            int magicProficiency = 1,
            bool scriptBattle = false,
            IEnumerable<BattleAbilityDefinition> extraAbilities = null,
            Action<Rules> configureRules = null,
            BattleSlot allySlot = BattleSlot.Water)
        {
            var scenario = new BattleScenario
            {
                Variant = variant,
                Scene = "test",
                DataFingerprint = "cast-slot-fixture",
                Seed = 7,
                Encounter = BattleEncounter.Normal,
                ScriptBattle = scriptBattle,
                Pal3A = variant == "PAL3A" ? new BattlePal3AState() : null
            };
            BattleParticipant ally = Participant("A", BattleSide.Ally, allySlot, allyAttack, allyDefense, allySpeed);
            ally.Skills.Add(new BattleSkill { Id = 301, Level = magicProficiency, Mastered = true });
            ally.Skills.Add(new BattleSkill { Id = 302, Level = 4, Mastered = true });
            scenario.Participants.Add(ally);
            if (secondAlly)
            {
                scenario.Participants.Add(Participant("B", BattleSide.Ally, BattleSlot.Fire, 20, 20, 3));
            }

            BattleParticipant enemy = Participant("E", BattleSide.Enemy, BattleSlot.Water, enemyAttack, enemyDefense, enemySpeed);
            enemy.Skills.Add(new BattleSkill { Id = 303, Level = 4, Mastered = true });
            enemy.Skills.Add(new BattleSkill { Id = 4100, Level = 1, Mastered = true });
            scenario.Participants.Add(enemy);

            var skills = new List<BattleAbilityDefinition> { Magic(301, 1, -40), Magic(302, 1, -40), Magic(303, 2, -30) };
            if (extraAbilities != null)
            {
                skills.AddRange(extraAbilities);
            }

            var actors = new List<BattleActorDefinition>
            {
                new(new BattleActorData { InstanceId = "A", Identity = 0 }),
                new(new BattleActorData { InstanceId = "E", Identity = -1 })
            };
            if (secondAlly)
            {
                actors.Add(new BattleActorDefinition(new BattleActorData { InstanceId = "B", Identity = 1 }));
            }

            var definitions = new BattleDefinitions(variant, scenario.DataFingerprint, skills, Array.Empty<BattleAbilityDefinition>(), actors);
            catalog = new Catalog(scenario);
            rules = new Rules();
            configureRules?.Invoke(rules);
            return new BattleSession(new BattleSetup(scenario), catalog, rules, definitions);
        }

        private static BattleActorSnapshot Actor(BattleSession session, string id) =>
            session.Actors.Single(actor => actor.Id == id);

        private static object LiveActor(BattleSession session, string id) =>
            ((IDictionary)typeof(BattleSession).GetField("_byId", Members).GetValue(session))[id];

        private static void Steps(BattleSession session, int count)
        {
            for (int i = 0; i < count; i++)
            {
                session.Step();
            }
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void FallenProtectionDraftCancelsTheHeldConfirmationWithoutSpendingTheTurn(string variant)
        {
            BattleSession session = CreateSession(variant, out _, out _, secondAlly: true,
                enemyAttack: 999, allySlot: BattleSlot.Center, configureRules: rules =>
                {
                    rules.InitialGauges["A"] = BattleSession.FullGauge - 1;
                    rules.InitialGauges["B"] = 0;
                });
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "B")), Is.True);
            session.Step();
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            Assert.That(presenter.Controller, Is.EqualTo("A"));
            presenter.Open(BattleHudPage.Protection);
            Assert.That(presenter.SetProtection("B"), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "end", 7)), Is.True);

            // Stop on the lethal hit, before the next step updates the death state.
            for (int i = 0; i < 70 && Actor(session, "B").Hp > 0; i++)
                session.Step();
            Assert.That(Actor(session, "B").Hp, Is.Zero);
            presenter.Synchronize(session);
            Assert.That(presenter.ProtectionSelection, Is.Null);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "end", 7)), Is.False);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Protection));
            Assert.That(session.CanSetProtection("A", "B"), Is.Not.Null);
            Assert.That(presenter.FocusedId, Is.EqualTo("end"));
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "protect:B")), Is.False);
            Assert.That(session.SetProtection("A", "B"), Is.False);
            session.Step();
            Assert.That(Actor(session, "B").Alive, Is.False);
            presenter.Synchronize(session);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm)), Is.True);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.SetProtection), Is.False);
        }

        [TestCase("PAL3", true)]
        [TestCase("PAL3", false)]
        [TestCase("PAL3A", true)]
        [TestCase("PAL3A", false)]
        public void RevivedBetweenHudUpdatesRetiresUnchangedProtectionConfirmation(string variant, bool synchronizeBeforeRelease)
        {
            BattleSession session = CreateSession(variant, out _, out _, secondAlly: true,
                allySlot: BattleSlot.Center, configureRules: rules =>
                {
                    rules.InitialGauges["B"] = 0;
                    rules.InitialGauges["E"] = 0;
                    rules.GaugeIncrement = 100;
                });
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.SetProtection("A", "B"), Is.True);
            session.Advance(BattleSession.FullGauge / 100 * BattleSession.StepSeconds);
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            presenter.Open(BattleHudPage.Protection);
            Assert.That(presenter.ProtectionSelection, Is.EqualTo("B"));
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "end", 7)), Is.True);

            // Two simulation ticks between HUD updates. The old OK press originally
            // confirmed an unchanged selection. It cannot reinstate it at a cost.
            DefeatAndReviveCompanion(session);
            Assert.That(Actor(session, "B").Hp, Is.EqualTo(100));
            Assert.That(session.ProtectionTarget, Is.Null);
            if (synchronizeBeforeRelease)
                presenter.Synchronize(session);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "end", 7)), Is.False);
            Assert.That(presenter.ProtectionSelection, Is.Null);
            Assert.That(session.ProtectionTarget, Is.Null);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.Inputs.Count(input => input.Kind == BattleInputKind.SetProtection), Is.EqualTo(1));

            Assert.That(presenter.SetProtection("B"), Is.True);
            presenter.Synchronize(session);
            Assert.That(presenter.CommitProtection(), Is.True);
            Assert.That(session.ProtectionTarget, Is.EqualTo("B"));
        }

        [TestCase("PAL3", false)]
        [TestCase("PAL3", true)]
        [TestCase("PAL3A", false)]
        [TestCase("PAL3A", true)]
        public void ProtectionPressCannotSelectACompanionRevivedBeforeRelease(string variant, bool synchronizeBeforeRelease)
        {
            BattleSession session = CreateSession(variant, out _, out _, secondAlly: true, allySlot: BattleSlot.Center);
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            presenter.Open(BattleHudPage.Protection);
            var press = new BattleHudIntent(BattleHudIntentKind.PointerDown, "protect:B", 7);
            var release = new BattleHudIntent(BattleHudIntentKind.PointerUp, "protect:B", 7);
            Assert.That(presenter.Handle(press), Is.True);

            DefeatAndReviveCompanion(session);
            if (synchronizeBeforeRelease)
                presenter.Synchronize(session);
            Assert.That(presenter.Handle(release), Is.False);
            Assert.That(presenter.ProtectionSelection, Is.Null);

            Assert.That(presenter.Handle(press), Is.True);
            Assert.That(presenter.Handle(release), Is.True);
            Assert.That(presenter.ProtectionSelection, Is.EqualTo("B"));
        }

        private static void DefeatAndReviveCompanion(BattleSession session)
        {
            object target = LiveActor(session, "B");
            MethodInfo changeHp = typeof(BattleSession).GetMethod("ChangeHp", Members);
            session.Step();
            changeHp.Invoke(session, new object[] { target, -9999, LiveActor(session, "E"), 0L, "hit", true, false, false });
            session.Step();
            typeof(BattleSession).GetMethod("ApplyState", Members).Invoke(session,
                new object[] { target, BattleState.Death, true, null, false, null, 0L, false });
            changeHp.Invoke(session, new object[] { target, 100, null, 0L, "revive", true, false, false });
        }

        private static string DataRoot()
        {
            string configured = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            string root = configured ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            if (!Directory.Exists(root) && configured == null)
            {
                Assert.Ignore("Original local data unavailable.");
            }

            return root;
        }

        [Test]
        public void CompanionDeathRetiresWorldPreviewWithoutCapturedPointer(
            [Values("PAL3", "PAL3A")] string variant, [Values] bool touch, [Values] bool draft)
        {
            BattleSession session = CreateSession(variant, out _, out _, secondAlly: true, allySlot: BattleSlot.Center);
            var hud = new BattleHudView();
            hud.BindBattle(session, null, null, null, null);
            hud.Presenter.Open(BattleHudPage.Protection);
            if (draft)
                Assert.That(hud.Presenter.SetProtection("B"), Is.True);
            else
                Assert.That(hud.Presenter.SetFocus("protect:B"), Is.True);
            if (touch && !draft)
            {
                typeof(BattleHudView).GetField("_touchPointer", Members).SetValue(hud, true);
                typeof(BattleHudView).GetField("_touchTargetArmed", Members).SetValue(hud, "protect:B");
            }
            else if (touch)
            {
                typeof(BattleHudView).GetField("_touchPointer", Members).SetValue(hud, true);
                typeof(BattleHudView).GetField("_touchWorldPointer", Members).SetValue(hud, 7);
                typeof(BattleHudView).GetField("_touchWorldPreview", Members).SetValue(hud, "protect:B");
                typeof(BattleHudView).GetField("_focusBeforeTouch", Members).SetValue(hud, "end");
            }
            else
            {
                typeof(BattleHudView).GetField("_pointerTarget", Members).SetValue(hud, "B");
            }
            Assert.That(hud.VisiblePointerActors(session), Is.EqualTo(new[] { "B" }));
            DefeatAndReviveCompanion(session);
            hud.BindBattle(session, null, null, null, null);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Protection));
            Assert.That(hud.VisiblePointerActors(session), Is.Empty);
            Assert.That(hud.Presenter.FocusedId, Is.EqualTo("protect:B"));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void AttackPortraitUsesLogicalCastSlotIndependentOfDisplayPose(string variant)
        {
            var layout = new BattleHudLayout(variant);
            float baseX = layout.AttackSequenceX - 3f - 20f;
            float baseY = layout.AttackSequenceY - 2f;

            // Zero second slot: Gauge is FullGauge when casting starts, so Pose overrides must NOT snap to slot 1 (+197).
            foreach (BattlePose pose in new[] { BattlePose.Casting, BattlePose.Fleeing, BattlePose.Hurt, BattlePose.Dodging, BattlePose.GuardHurt, BattlePose.Idle })
            {
                BattleActorSnapshot zeroCast = SnapshotActor(BattleSession.FullGauge, 0, castSlotActive: true, pose, BattleAction.Skill);
                Assert.That(layout.AttackPortrait(zeroCast), Is.EqualTo(new Vector2(baseX + 199f, baseY)), pose.ToString());
            }

            // Mid second slot while Hurt/Dodging stays at exact second-slot progress (+199 + 45).
            foreach (BattlePose pose in new[] { BattlePose.Hurt, BattlePose.Dodging })
            {
                BattleActorSnapshot midCast = SnapshotActor(BattleSession.FullGauge, BattleSession.FullCastGauge / 2, castSlotActive: true, pose, BattleAction.Skill);
                Assert.That(layout.AttackPortrait(midCast), Is.EqualTo(new Vector2(baseX + 199f + 45f, baseY)), pose.ToString());
            }

            // Full second slot stays at second-slot right edge (+199 + 90), even if Gauge is already 0 and Pose is Idle/Hurt/Dodging.
            foreach (BattlePose pose in new[] { BattlePose.Idle, BattlePose.Hurt, BattlePose.Dodging })
            {
                BattleActorSnapshot fullCast = SnapshotActor(0, BattleSession.FullCastGauge, castSlotActive: true, pose, BattleAction.Skill);
                Assert.That(layout.AttackPortrait(fullCast), Is.EqualTo(new Vector2(baseX + 199f + 90f, baseY)), pose.ToString());
            }

            // Inactive second slot always maps to first slot using Gauge, even during spell release (CastGauge still FullCastGauge)
            // or interrupted flee (Pose still Fleeing).
            BattleActorSnapshot releasing = SnapshotActor(0, BattleSession.FullCastGauge, castSlotActive: false, BattlePose.UsingSkill, BattleAction.Skill);
            Assert.That(layout.AttackPortrait(releasing), Is.EqualTo(new Vector2(baseX, baseY)));

            BattleActorSnapshot interruptedFlee = SnapshotActor(BattleSession.FullGauge / 2, 0, castSlotActive: false, BattlePose.Fleeing, BattleAction.Flee);
            Assert.That(layout.AttackPortrait(interruptedFlee), Is.EqualTo(new Vector2(baseX + 197f * 0.5f, baseY)));

            Assert.Throws<ArgumentNullException>(() => layout.AttackPortrait(null));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void CastingHurtAndDodgeKeepSecondSlotThroughZeroMidFullAndRelease(string variant)
        {
            // High ally defense causes enemy physical attack to deal nonnegative damage -> native MISS + Dodging pose.
            BattleSession session = CreateSession(
                variant,
                out Catalog catalog,
                out Rules rules,
                secondAlly: true,
                allyDefense: 300,
                enemyAttack: 20,
                configureRules: configured =>
                {
                    configured.GaugeIncrement = 35;
                    configured.InitialGauges["A"] = BattleSession.FullGauge;
                    configured.InitialGauges["B"] = BattleSession.FullGauge;
                    configured.InitialGauges["E"] = BattleSession.FullGauge;
                });
            var layout = new BattleHudLayout(variant);
            float slot2StartX = layout.AttackPortrait(BattleSession.FullGauge, 0, true).x;
            float slot2EndX = layout.AttackPortrait(0, BattleSession.FullCastGauge, true).x;
            float slot1ZeroX = layout.AttackPortrait(0, 0, false).x;

            // 1. Zero second slot while B holds manual pause: A's Gauge is FullGauge and CastGauge is 0, yet CastSlotActive is true.
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            Steps(session, 5);
            BattleActorSnapshot pausedZero = Actor(session, "A");
            Assert.That(session.WaitingActor, Is.EqualTo("B"));
            Assert.That((pausedZero.Gauge, pausedZero.CastGauge, pausedZero.CastSlotActive),
                Is.EqualTo((BattleSession.FullGauge, 0, true)));
            Assert.That(layout.AttackPortrait(pausedZero).x, Is.EqualTo(slot2StartX));

            // Release pause and send an enemy physical attack that will MISS (Dodging) mid-cast.
            Assert.That(session.Submit("B", BattleAction.Defend), Is.True);
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);

            // 2. Track every tick during MISS/Dodging: pose becomes Dodging while CastSlotActive stays true and X advances in slot 2.
            int dodgeTicks = 0;
            float previousDodgeX = slot2StartX;
            for (int tick = 0; tick < 80; tick++)
            {
                Steps(session, 1);
                BattleActorSnapshot current = Actor(session, "A");
                if (current.Pose == BattlePose.Dodging)
                {
                    dodgeTicks++;
                    float x = layout.AttackPortrait(current).x;
                    Assert.That(current.CastSlotActive, Is.True, "Dodging a missed attack while casting must keep slot 2.");
                    Assert.That(current.Gauge, Is.EqualTo(BattleSession.FullGauge));
                    Assert.That(current.CastGauge, Is.GreaterThan(0).And.LessThan(BattleSession.FullCastGauge));
                    Assert.That(x, Is.GreaterThanOrEqualTo(previousDodgeX).And.LessThan(slot2EndX));
                    previousDodgeX = x;
                }
                else if (dodgeTicks > 0 && current.Pose == BattlePose.Casting)
                {
                    break;
                }
            }

            Assert.That(dodgeTicks, Is.GreaterThan(0), "Expected real physical MISS to drive BattlePose.Dodging during casting.");
            Assert.That(session.Events.Any(entry => entry.Kind == BattleEventKind.Miss && entry.Target == "A"), Is.True);
            Assert.That(session.Events.Any(entry => entry.Kind is BattleEventKind.Cancelled or BattleEventKind.Interrupted && entry.Source == "A"), Is.False);

            // 3. Non-interrupting Hurt during continued casting: ChangeHp(showAction: true) queues Hurt without cancelling magic cast.
            MethodInfo changeHp = typeof(BattleSession).GetMethod("ChangeHp", Members);
            Assert.That(changeHp, Is.Not.Null);
            changeHp.Invoke(session, new object[] { LiveActor(session, "A"), -1, LiveActor(session, "E"), 0L, "non-interrupting hurt during cast", true, false, false });

            int hurtTicks = 0;
            float previousHurtX = layout.AttackPortrait(Actor(session, "A")).x;
            for (int tick = 0; tick < 60; tick++)
            {
                Steps(session, 1);
                BattleActorSnapshot current = Actor(session, "A");
                if (current.Pose == BattlePose.Hurt)
                {
                    hurtTicks++;
                    float x = layout.AttackPortrait(current).x;
                    Assert.That(current.CastSlotActive, Is.True, "Non-interrupting Hurt while casting must keep slot 2.");
                    Assert.That(current.CastGauge, Is.GreaterThan(0).And.LessThan(BattleSession.FullCastGauge));
                    Assert.That(x, Is.GreaterThanOrEqualTo(previousHurtX).And.LessThan(slot2EndX));
                    previousHurtX = x;
                }
                else if (hurtTicks > 0 && current.Pose == BattlePose.Casting)
                {
                    break;
                }
            }

            Assert.That(hurtTicks, Is.GreaterThan(0), "Expected non-interrupting hit to drive BattlePose.Hurt during casting.");
            Assert.That(Actor(session, "A").CastSlotActive, Is.True);

            // 4. Advance until full second slot (before next tick schedules the spell stage).
            for (int tick = 0; tick < 250 && Actor(session, "A").CastGauge < BattleSession.FullCastGauge; tick++)
            {
                if (session.WaitingActor is { } other)
                {
                    Assert.That(session.Submit(other, BattleAction.Defend), Is.True);
                }

                Steps(session, 1);
            }

            BattleActorSnapshot fullSlot = Actor(session, "A");
            Assert.That((fullSlot.Gauge, fullSlot.CastGauge, fullSlot.CastSlotActive),
                Is.EqualTo((0, BattleSession.FullCastGauge, true)));
            Assert.That(layout.AttackPortrait(fullSlot).x, Is.EqualTo(slot2EndX));

            // 5. Next tick schedules ability stage (release / 出手): CastSlotActive resets to false and portrait returns to slot 1 zero.
            Steps(session, 1);
            BattleActorSnapshot releasing = Actor(session, "A");
            Assert.That((releasing.Gauge, releasing.CastSlotActive), Is.EqualTo((0, false)));
            Assert.That(layout.AttackPortrait(releasing).x, Is.EqualTo(slot1ZeroX));

            for (int tick = 0; tick < 40 && Actor(session, "A").CurrentAction != null; tick++)
            {
                if (session.WaitingActor is { } other)
                {
                    Assert.That(session.Submit(other, BattleAction.Defend), Is.True);
                }

                Steps(session, 1);
            }

            Assert.That(Actor(session, "E").Hp, Is.LessThan(500), "Completed spell must still deal damage after surviving MISS/Hurt.");
            Assert.That(Actor(session, "A").CastSlotActive, Is.False);

            // A proficiency-4 spell consumes the turn immediately, with no portrait at the cast endpoint.
            BattleSession instant = CreateSession(
                variant,
                out Catalog instantCatalog,
                out Rules instantRules,
                configureRules: configured => configured.GaugeIncrement = 35);
            Assert.That(instant.Submit(new BattleCommand("A", BattleAction.Skill, "E", 302)), Is.True);
            BattleActorSnapshot instantFull = Actor(instant, "A");
            Assert.That((instantFull.Gauge, instantFull.CastGauge, instantFull.CastSlotActive),
                Is.EqualTo((0, BattleSession.FullCastGauge, false)));
            Assert.That(layout.AttackPortrait(instantFull).x, Is.EqualTo(slot1ZeroX));
            Steps(instant, 1);
            BattleActorSnapshot instantReleasing = Actor(instant, "A");
            Assert.That((instantReleasing.Gauge, instantReleasing.CastSlotActive), Is.EqualTo((0, false)));
            Assert.That(layout.AttackPortrait(instantReleasing).x, Is.EqualTo(slot1ZeroX));

            BattleSession replay = BattleReplay.Play(new BattleSetup(instantCatalog.Scenario), new Catalog(instantCatalog.Scenario),
                instant.Inputs, instant.Tick, instantRules, instant.Definitions);
            Assert.That(Actor(replay, "A").CastSlotActive, Is.EqualTo(instantReleasing.CastSlotActive));
            Assert.That((Actor(replay, "A").Gauge, Actor(replay, "A").CastGauge),
                Is.EqualTo((instantReleasing.Gauge, instantReleasing.CastGauge)));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void RealInterruptsDeathAndCancelReturnToFirstSlotWithLegalGauge(string variant)
        {
            var layout = new BattleHudLayout(variant);

            // 1. Physical hit real interrupt (HitBackMagic -> Gauge = FullGauge / 2, CastSlotActive = false).
            BattleSession physicalInterrupt = CreateSession(
                variant,
                out _,
                out _,
                allyDefense: 10,
                enemyAttack: 120,
                configureRules: configured => configured.GaugeIncrement = 35);
            Assert.That(physicalInterrupt.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            Assert.That(physicalInterrupt.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            for (int tick = 0; tick < 60 && Actor(physicalInterrupt, "A").CastSlotActive; tick++)
            {
                Steps(physicalInterrupt, 1);
            }

            BattleActorSnapshot afterPhysical = Actor(physicalInterrupt, "A");
            Assert.That(afterPhysical.CastSlotActive, Is.False);
            Assert.That(afterPhysical.CastGauge, Is.Zero);
            Assert.That(afterPhysical.Gauge, Is.EqualTo(BattleSession.FullGauge / 2));
            Assert.That(layout.AttackPortrait(afterPhysical).x, Is.EqualTo(layout.AttackPortrait(BattleSession.FullGauge / 2, 0, false).x));
            Assert.That(physicalInterrupt.Events.Any(entry => entry.Kind == BattleEventKind.Cancelled && entry.Source == "A"), Is.True);

            // 2. Magic hit real interrupt (SpellRank 2 -> Gauge = FullGauge - FullGauge * 2 / 8).
            BattleSession magicInterrupt = CreateSession(
                variant,
                out _,
                out _,
                configureRules: configured => configured.GaugeIncrement = 35);
            Assert.That(magicInterrupt.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            Assert.That(magicInterrupt.Submit(new BattleCommand("E", BattleAction.Skill, "A", 303)), Is.True);
            for (int tick = 0; tick < 40 && Actor(magicInterrupt, "A").CastSlotActive; tick++)
            {
                Steps(magicInterrupt, 1);
            }

            BattleActorSnapshot afterMagic = Actor(magicInterrupt, "A");
            int expectedMagicGauge = BattleSession.FullGauge - BattleSession.FullGauge * 2 / 8;
            Assert.That(afterMagic.CastSlotActive, Is.False);
            Assert.That(afterMagic.CastGauge, Is.Zero);
            Assert.That(afterMagic.Gauge, Is.EqualTo(expectedMagicGauge));
            Assert.That(layout.AttackPortrait(afterMagic).x, Is.EqualTo(layout.AttackPortrait(expectedMagicGauge, 0, false).x));

            // 3. Seal status real interrupt -> Gauge = 0, CastSlotActive = false.
            var sealSkill = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 4100,
                Name = "seal",
                Range = BattleTargetRange.OpponentSingle,
                States = new[] { new BattleStatusEffect(BattleState.Seal, false) }
            });
            BattleSession sealInterrupt = CreateSession(
                variant,
                out _,
                out _,
                extraAbilities: new[] { sealSkill },
                configureRules: configured => configured.GaugeIncrement = 35);
            Assert.That(sealInterrupt.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            Assert.That(sealInterrupt.Submit(new BattleCommand("E", BattleAction.Skill, "A", 4100)), Is.True);
            for (int tick = 0; tick < 30 && Actor(sealInterrupt, "A").CastSlotActive; tick++)
            {
                Steps(sealInterrupt, 1);
            }

            BattleActorSnapshot afterSeal = Actor(sealInterrupt, "A");
            Assert.That((afterSeal.Gauge, afterSeal.CastGauge, afterSeal.CastSlotActive), Is.EqualTo((0, 0, false)));

            // 4. Explicit CancelAction returns to slot 1 with CastGauge = 0 and CastSlotActive = false.
            BattleSession cancelled = CreateSession(
                variant,
                out _,
                out _,
                configureRules: configured =>
                {
                    configured.GaugeIncrement = 35;
                    configured.InitialGauges["A"] = BattleSession.FullGauge;
                    configured.InitialGauges["E"] = 0;
                });
            Assert.That(cancelled.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            Steps(cancelled, 3);
            Assert.That(Actor(cancelled, "A").CastGauge, Is.GreaterThan(0));
            Assert.That(Actor(cancelled, "A").CastSlotActive, Is.True);
            Assert.That(cancelled.CancelAction("A"), Is.True);
            BattleActorSnapshot afterCancel = Actor(cancelled, "A");
            Assert.That((afterCancel.Gauge, afterCancel.CastGauge, afterCancel.CastSlotActive),
                Is.EqualTo((BattleSession.FullGauge, 0, false)));

            // 5. Death during casting (lethal ChangeHp before FixNativeState flips Alive): CastSlotActive drops immediately.
            BattleSession lethal = CreateSession(
                variant,
                out _,
                out _,
                configureRules: configured =>
                {
                    configured.GaugeIncrement = 35;
                    configured.InitialGauges["A"] = BattleSession.FullGauge;
                    configured.InitialGauges["E"] = 0;
                });
            Assert.That(lethal.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            Steps(lethal, 3);
            Assert.That(Actor(lethal, "A").CastGauge, Is.GreaterThan(0));
            Assert.That(Actor(lethal, "A").CastSlotActive, Is.True);
            MethodInfo changeHp = typeof(BattleSession).GetMethod("ChangeHp", Members);
            changeHp.Invoke(lethal, new object[] { LiveActor(lethal, "A"), -9999, LiveActor(lethal, "E"), 0L, "lethal hit during cast", true, false, false });
            BattleActorSnapshot atDeathTick = Actor(lethal, "A");
            Assert.That((atDeathTick.Hp, atDeathTick.Gauge, atDeathTick.CastGauge, atDeathTick.CastSlotActive),
                Is.EqualTo((0, 0, 0, false)));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void FleeWaitDodgeInterruptAndAttemptTrackSecondSlotAccurately(string variant)
        {
            var layout = new BattleHudLayout(variant);

            // 1. Flee wait: zero second slot + MISS/Dodging stays in slot 2.
            BattleSession dodgeFlee = CreateSession(
                variant,
                out _,
                out _,
                allyDefense: 300,
                enemyAttack: 20,
                configureRules: configured => configured.GaugeIncrement = 35);
            Assert.That(dodgeFlee.Submit("A", BattleAction.Flee), Is.True);
            BattleActorSnapshot zeroFlee = Actor(dodgeFlee, "A");
            Assert.That((zeroFlee.Gauge, zeroFlee.CastGauge, zeroFlee.CastSlotActive),
                Is.EqualTo((BattleSession.FullGauge, 0, true)));

            Assert.That(dodgeFlee.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            int dodgeTicks = 0;
            for (int tick = 0; tick < 80; tick++)
            {
                Steps(dodgeFlee, 1);
                BattleActorSnapshot current = Actor(dodgeFlee, "A");
                if (current.Pose == BattlePose.Dodging)
                {
                    dodgeTicks++;
                    Assert.That(current.CastSlotActive, Is.True, "Dodging a missed hit while waiting to flee must keep slot 2.");
                    Assert.That(current.CastGauge, Is.GreaterThan(0));
                }
                else if (dodgeTicks > 0 && current.Pose == BattlePose.Fleeing)
                {
                    break;
                }
            }

            Assert.That(dodgeTicks, Is.GreaterThan(0));

            // 2. Real physical hit interrupts flee wait: CastSlotActive immediately drops to false even before FleeWait body ends.
            BattleSession interruptedFlee = CreateSession(
                variant,
                out _,
                out _,
                allyDefense: 10,
                enemyAttack: 120,
                configureRules: configured =>
                {
                    configured.GaugeIncrement = 0;
                    configured.InitialGauges["A"] = BattleSession.FullGauge;
                    configured.InitialGauges["E"] = 0;
                });
            Assert.That(interruptedFlee.Submit("A", BattleAction.Flee), Is.True);
            Steps(interruptedFlee, 3);
            Assert.That(Actor(interruptedFlee, "A").CastGauge, Is.GreaterThan(0));
            Assert.That(Actor(interruptedFlee, "A").CastSlotActive, Is.True);
            MethodInfo changeHp = typeof(BattleSession).GetMethod("ChangeHp", Members);
            changeHp.Invoke(interruptedFlee, new object[] { LiveActor(interruptedFlee, "A"), -10, LiveActor(interruptedFlee, "E"), 0L, "flee interrupt hit", true, false, false });
            BattleActorSnapshot rightAfterInterrupt = Actor(interruptedFlee, "A");
            Assert.That(rightAfterInterrupt.CurrentAction, Is.EqualTo(BattleAction.Flee));
            Assert.That((rightAfterInterrupt.Gauge, rightAfterInterrupt.CastGauge, rightAfterInterrupt.CastSlotActive),
                Is.EqualTo((0, 0, false)));
            Assert.That(layout.AttackPortrait(rightAfterInterrupt).x, Is.EqualTo(layout.AttackPortrait(0, 0, false).x));

            // 3. Script battle flee reaches full second slot, fails, and resets cleanly to slot 1.
            BattleSession failedFlee = CreateSession(
                variant,
                out _,
                out _,
                scriptBattle: true,
                configureRules: configured =>
                {
                    configured.GaugeIncrement = 35;
                    configured.InitialGauges["A"] = BattleSession.FullGauge;
                    configured.InitialGauges["E"] = 0;
                });
            Assert.That(failedFlee.Submit("A", BattleAction.Flee), Is.True);
            for (int tick = 0; tick < 300 && Actor(failedFlee, "A").CastGauge < BattleSession.FullCastGauge; tick++)
            {
                Steps(failedFlee, 1);
            }

            BattleActorSnapshot fullFlee = Actor(failedFlee, "A");
            Assert.That((fullFlee.Gauge, fullFlee.CastGauge, fullFlee.CastSlotActive),
                Is.EqualTo((0, BattleSession.FullCastGauge, true)));
            for (int tick = 0; tick < 40 && Actor(failedFlee, "A").CurrentAction != null; tick++)
            {
                Steps(failedFlee, 1);
            }

            BattleActorSnapshot afterFail = Actor(failedFlee, "A");
            Assert.That(failedFlee.FleeResult, Is.Not.Null);
            Assert.That(failedFlee.FleeResult.Success, Is.False);
            Assert.That((afterFail.CastGauge, afterFail.CastSlotActive), Is.EqualTo((0, false)));

            // 4. Enemy flee stays in slot 1 (CastSlotActive = false).
            BattleSession enemyFlee = CreateSession(variant, out _, out _, configureRules: configured => configured.GaugeIncrement = 0);
            MethodInfo startEnemyFlee = typeof(BattleSession).GetMethod("StartEnemyFlee", Members);
            Assert.That(startEnemyFlee, Is.Not.Null);
            startEnemyFlee.Invoke(enemyFlee, new[] { LiveActor(enemyFlee, "E") });
            Steps(enemyFlee, 2);
            BattleActorSnapshot fleeingEnemy = Actor(enemyFlee, "E");
            Assert.That(fleeingEnemy.Fleeing, Is.True);
            Assert.That(fleeingEnemy.CastSlotActive, Is.False);
        }

        [Test, Category("LocalGameData"), Category("OffscreenGraphics")]
        public void RealBattleHudRendersPortraitInSecondSlotDuringCastingDodgeAndHurt()
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);

            BattleParticipant ally = editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water);
            ally.Attributes[4] = 9999; // Guarantee enemy physical attack deals nonnegative damage -> native MISS + Dodging.
            ally.Attributes[5] = 3; // Slow casting speed so MISS and Hurt land clearly in mid second slot.
            ally.Vitals[2] = ally.Attributes[2] = Math.Max(ally.Attributes[2], 300);

            int enemyId = editor.Data.Database.CombatActorInfos.Keys
                .Where(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id))
                .OrderBy(id => id)
                .First();
            BattleParticipant enemy = editor.Data.CreateParticipant(enemyId, BattleSide.Enemy, BattleSlot.Water);
            enemy.Attributes[3] = 1;
            enemy.Attributes[5] = 3;

#if PAL3
            const Core.Contract.Enums.PlayerActorId primaryActor = Core.Contract.Enums.PlayerActorId.JingTian;
#elif PAL3A
            const Core.Contract.Enums.PlayerActorId primaryActor = Core.Contract.Enums.PlayerActorId.NanGongHuang;
#endif
            int magicId = editor.Data.Database.SkillInfos.Values
                .Where(skill => skill.Type == Core.Contract.Enums.SkillType.DamageMagic &&
                    skill.ApplicableActors.Contains(primaryActor) &&
                    skill.TargetRangeType is Core.Contract.Enums.TargetRangeType.EnemyPartySingle or Core.Contract.Enums.TargetRangeType.EnemyPartyAll &&
                    skill.SpecialSkillId == 0 &&
                    skill.SpecialConsumeType < 0 &&
                    skill.SpConsumeValue == 0)
                .OrderBy(skill => skill.MpConsumeValue)
                .ThenBy(skill => skill.Id)
                .Select(skill => (int)skill.Id)
                .First();
            ally.Skills.Clear();
            ally.Skills.Add(new BattleSkill { Id = magicId, Level = 1, Mastered = true });

            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.Normal,
                Seed = 11,
                Pal3A = BattleData.Variant == "PAL3A" ? new BattlePal3AState() : null
            };
            scenario.Participants.Add(ally);
            scenario.Participants.Add(enemy);
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            editor.Battle.SetAutomatic(BattleSide.Ally, false);
            editor.Battle.SetAutomatic(BattleSide.Enemy, false);

            // Make both actors ready so ally starts casting and enemy immediately attacks into the cast.
            object liveAlly = LiveActor(editor.Battle, ally.InstanceId);
            object liveEnemy = LiveActor(editor.Battle, enemy.InstanceId);
            liveAlly.GetType().GetField("Gauge", Members).SetValue(liveAlly, BattleSession.FullGauge);
            liveAlly.GetType().GetField("Ready", Members).SetValue(liveAlly, true);
            liveEnemy.GetType().GetField("Gauge", Members).SetValue(liveEnemy, BattleSession.FullGauge);
            liveEnemy.GetType().GetField("Ready", Members).SetValue(liveEnemy, true);

            Assert.That(editor.Battle.Submit(new BattleCommand(ally.InstanceId, BattleAction.Skill, enemy.InstanceId, magicId)), Is.True);
            Assert.That(editor.Battle.Submit(new BattleCommand(enemy.InstanceId, BattleAction.Attack, ally.InstanceId)), Is.True);

            var hud = new BattleHudView();
            var layout = new BattleHudLayout(BattleData.Variant);
            Vector2 canvasSize = new(960f, 720f);
            Rect area = new(40f, 40f, 800f, 600f);
            int repaints = 0;

            using var gui = new OffscreenGui(() =>
            {
                editor.Preview.View.SetViewportContext(area);
                EditorGUI.DrawRect(area, Color.black);
                hud.Draw(editor.Battle, editor.Data, editor.Preview, area, () => { }, _ => { });
                if (Event.current.type == EventType.Repaint)
                {
                    repaints++;
                }
            });

            void Paint()
            {
                int before = repaints;
                gui.Paint(canvasSize);
                Assert.That(repaints, Is.GreaterThan(before));
            }

            Rect SequencePortraitRect(string actorId)
            {
                var controls = (List<(string Id, Rect Rect)>)typeof(BattleHudView).GetField("_hitControls", Members).GetValue(hud);
                return controls.Single(control => control.Id == "inspect:" + actorId && control.Rect.y < 100f).Rect;
            }

            Color32[] ReadPixels()
            {
                RenderTexture buffer = gui.RenderTarget;
                Assert.That(buffer, Is.Not.Null);
                var image = new Texture2D(buffer.width, buffer.height, TextureFormat.RGBA32, false);
                RenderTexture previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = buffer;
                    image.ReadPixels(new Rect(0, 0, buffer.width, buffer.height), 0, 0);
                    image.Apply();
                    return image.GetPixels32();
                }
                finally
                {
                    RenderTexture.active = previous;
                    Object.DestroyImmediate(image);
                }
            }

            int CountDiffPixels(Color32[] a, Color32[] b, Rect canvasRect)
            {
                RenderTexture buffer = gui.RenderTarget;
                var viewport = new BattleHudViewport(area, default);
                Vector2 topLeft = viewport.ToViewport(canvasRect.position);
                Vector2 size = canvasRect.size * viewport.Scale;
                Vector2 scale = new(buffer.width / canvasSize.x, buffer.height / canvasSize.y);
                int minX = Mathf.Max(0, Mathf.FloorToInt(topLeft.x * scale.x));
                int maxX = Mathf.Min(buffer.width, Mathf.CeilToInt((topLeft.x + size.x) * scale.x));
                int minY = Mathf.Max(0, Mathf.FloorToInt(topLeft.y * scale.y));
                int maxY = Mathf.Min(buffer.height, Mathf.CeilToInt((topLeft.y + size.y) * scale.y));
                int diffCount = 0;
                for (int y = minY; y < maxY; y++)
                {
                    int row = (buffer.height - 1 - y) * buffer.width;
                    for (int x = minX; x < maxX; x++)
                    {
                        Color32 p = a[row + x];
                        Color32 q = b[row + x];
                        if (Math.Abs(p.r - q.r) + Math.Abs(p.g - q.g) + Math.Abs(p.b - q.b) >= 24)
                        {
                            diffCount++;
                        }
                    }
                }

                return diffCount;
            }

            // Advance until ally enters real BattlePose.Dodging while casting in mid second slot.
            for (int tick = 0; tick < 120 && Actor(editor.Battle, ally.InstanceId).Pose != BattlePose.Dodging; tick++)
            {
                editor.Battle.Step();
            }

            BattleActorSnapshot dodging = Actor(editor.Battle, ally.InstanceId);
            Assert.That(dodging.Pose, Is.EqualTo(BattlePose.Dodging));
            Assert.That(dodging.CastSlotActive, Is.True);
            Assert.That(dodging.CastGauge, Is.GreaterThan(0).And.LessThan(BattleSession.FullCastGauge));

            Paint();
            Rect dodgeRect = SequencePortraitRect(ally.InstanceId);
            Vector2 expectedDodgePoint = layout.AttackPortrait(dodging);
            Vector2 wrongSlot1Point = layout.AttackPortrait(dodging.Gauge, dodging.CastGauge, false);
            Assert.That(dodgeRect.position, Is.EqualTo(expectedDodgePoint));
            Assert.That(Math.Abs(dodgeRect.x - wrongSlot1Point.x), Is.GreaterThan(5f));

            // Compare against an in-memory baseline with the ally portrait temporarily hidden (Escaped=true).
            Color32[] withPortrait = ReadPixels();
            FieldInfo escapedField = liveAlly.GetType().GetField("Escaped", Members);
            escapedField.SetValue(liveAlly, true);
            Paint();
            Color32[] withoutPortrait = ReadPixels();
            escapedField.SetValue(liveAlly, false);
            Paint();
            Assert.That(CountDiffPixels(withPortrait, withoutPortrait, dodgeRect), Is.GreaterThan(30),
                "Ally portrait must visibly render inside its second-slot rect during Dodging.");

            // Now trigger a real non-interrupting Hurt while still casting and verify second-slot rect & pixels.
            MethodInfo changeHp = typeof(BattleSession).GetMethod("ChangeHp", Members);
            changeHp.Invoke(editor.Battle, new object[] { liveAlly, -1, liveEnemy, 0L, "hud hurt during cast", true, false, false });
            for (int tick = 0; tick < 40 && Actor(editor.Battle, ally.InstanceId).Pose != BattlePose.Hurt; tick++)
            {
                editor.Battle.Step();
            }

            BattleActorSnapshot hurt = Actor(editor.Battle, ally.InstanceId);
            Assert.That(hurt.Pose, Is.EqualTo(BattlePose.Hurt));
            Assert.That(hurt.CastSlotActive, Is.True);
            Assert.That(hurt.CastGauge, Is.GreaterThan(0).And.LessThan(BattleSession.FullCastGauge));

            Paint();
            Rect hurtRect = SequencePortraitRect(ally.InstanceId);
            Assert.That(hurtRect.position, Is.EqualTo(layout.AttackPortrait(hurt)));
            Assert.That(Math.Abs(hurtRect.x - layout.AttackPortrait(hurt.Gauge, hurt.CastGauge, false).x), Is.GreaterThan(5f));

            // Trigger a real cancel/interrupt and verify portrait moves to slot 1.
            Assert.That(editor.Battle.CancelAction(ally.InstanceId), Is.True);
            liveAlly.GetType().GetField("Gauge", Members).SetValue(liveAlly, BattleSession.FullGauge / 2);
            BattleActorSnapshot interrupted = Actor(editor.Battle, ally.InstanceId);
            Assert.That(interrupted.CastSlotActive, Is.False);
            Paint();
            Rect slot1Rect = SequencePortraitRect(ally.InstanceId);
            Assert.That(slot1Rect.position, Is.EqualTo(layout.AttackPortrait(BattleSession.FullGauge / 2, 0, false)));

            hud.Release();
            LogAssert.NoUnexpectedReceived();
        }
    }
}
