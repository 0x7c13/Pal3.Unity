// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;

    public sealed class BattleHudInputPolicyAndPointerTests
    {
        private sealed class Catalog : IBattleCatalog, IBattleStageGeometry, IBattleAbilityTimings
        {
            private readonly Dictionary<string, BattleParticipant> _actors;
            private readonly int _hurtTicks;

            public Catalog(BattleScenario scenario, int hurtTicks = 0)
            {
                _actors = scenario.Participants.ToDictionary(actor => actor.InstanceId);
                _hurtTicks = hurtTicks;
            }

            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

            public AttackTiming Ability(string source, BattleAbilityDefinition ability) => new(0, 5, new[] { 2 });

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => _hurtTicks;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => actor switch
            {
                "A" => 0,
                "B" => 1,
                _ => 0
            };

            public int DamageDivisor(string actor) => 1;

            public BattleMovementPoint InitialHome(string actor) => FormationHome(actor, _actors[actor].Slot);

            public BattleMovementPoint FormationHome(string actor, BattleSlot slot) =>
                new((_actors[actor].Side == BattleSide.Enemy ? 1000 : 0) + 100 * (int)slot, 0, 0);

            public BattleAttackPlan PlanAttack(string source, string target, BattleMovementPoint sourceHome, BattleMovementPoint targetHome) =>
                new(Attack(source, target), sourceHome, targetHome, targetHome);

            public IReadOnlyList<BattleMovementPlan> PlanFormationMove(string actor, BattleMovementPoint home,
                BattleMovementPoint destination, bool midpoint) => Array.AsReadOnly(new[]
                {
                    new BattleMovementPlan(BattleMovementKind.Run, home, destination)
                });
        }

        private sealed class Rules : IBattleRules
        {
            private readonly Dictionary<string, int> _initialGauges;
            private readonly BattleBasicRules _original = new();

            public Rules(Dictionary<string, int> initialGauges)
            {
                _initialGauges = initialGauges;
            }

            public int InitialGauge(BattleParticipant actor, BattleEncounter encounter, BattleRandom random) =>
                _initialGauges.TryGetValue(actor.InstanceId, out int gauge) ? gauge : 0;

            public int GaugePerStep(BattleParticipant actor) => _original.GaugePerStep(actor);

            public PhysicalHit Hit(BattleParticipant source, BattleParticipant target, bool guarding, BattleRandom random,
                bool targetAtHome = true, int damageDivisor = 1) =>
                _original.Hit(source, target, guarding, random, targetAtHome, damageDivisor);
        }

        private sealed class ModalEffects : IBattleEffectDirector, IBattleModalEffects
        {
            public bool BlocksBattleTime
            {
                get; set;
            }

            public long Start(BattleEffectRequest request) => 1;

            public bool IsRunning(long handle) => false;

            public void Advance(long frame, float scaledSeconds, float unscaledSeconds)
            {
            }

            public void Stop(long handle)
            {
            }

            public bool SkipModalPresentation()
            {
                if (!BlocksBattleTime)
                {
                    return false;
                }

                BlocksBattleTime = false;
                return true;
            }
        }

        private static BattleParticipant Participant(string id, BattleSide side, BattleSlot slot) => new()
        {
            InstanceId = id,
            ActorId = side == BattleSide.Ally ? 101 : 701,
            Side = side,
            Slot = slot,
            Attributes = new[] { 500, 100, 100, 60, 10, 3, 0, 0, 0, 0, 0, 0 },
            Vitals = new[] { 500, 100, 100 }
        };

        private static BattleScenario Scenario(string variant)
        {
            var scenario = new BattleScenario
            {
                Variant = variant,
                Scene = "fixture",
                DataFingerprint = "fixture"
            };
            scenario.Participants.Add(Participant("A", BattleSide.Ally, BattleSlot.Water));
            scenario.Participants.Add(Participant("B", BattleSide.Ally, BattleSlot.Fire));
            scenario.Participants.Add(Participant("E", BattleSide.Enemy, BattleSlot.Water));
            return scenario;
        }

        private static BattleSession Session(BattleScenario scenario, Dictionary<string, int> initialGauges,
            int hurtTicks = 0, ModalEffects modal = null, IEnumerable<BattleAbilityDefinition> skills = null)
        {
            var setup = new BattleSetup(scenario);
            var catalog = new Catalog(scenario, hurtTicks);
            var definitions = new BattleDefinitions(scenario.Variant, scenario.DataFingerprint,
                skills?.ToArray() ?? Array.Empty<BattleAbilityDefinition>(), Array.Empty<BattleAbilityDefinition>(),
                scenario.Participants.Select(actor => new BattleActorDefinition(new BattleActorData
                {
                    InstanceId = actor.InstanceId,
                    Identity = actor.Side == BattleSide.Ally ? (actor.InstanceId == "A" ? 0 : 1) : -1,
                    NormalAttackMode = 924
                })).ToArray());
            var session = new BattleSession(setup, catalog, new Rules(initialGauges), definitions, effects: modal);
            session.SetAutomatic(BattleSide.Ally, false);
            session.SetAutomatic(BattleSide.Enemy, false);
            return session;
        }

        private static BattleActorSnapshot Actor(BattleSession session, string id) =>
            session.Actors.Single(actor => actor.Id == id);

        [Test]
        public void MagicCanBeConfirmedWhileEveryEnemyIsAwayAndTheCasterIsHit(
            [Values("PAL3", "PAL3A")] string variant,
            [Values(BattleTargetRange.OpponentSingle, BattleTargetRange.OwnAll, BattleTargetRange.OpponentAll)] BattleTargetRange range)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.Add(Participant("E2", BattleSide.Enemy, BattleSlot.Fire));
            scenario.Participants[0].Skills.Add(new BattleSkill { Id = 301, Level = 4, Mastered = true, NativeMagicGroup = 0, NativeMagicSlot = 0 });
            var magic = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 301,
                IsMagic = true,
                SkillTypeId = range == BattleTargetRange.OwnAll ? 1 : 2,
                ElementMask = 1,
                ApplicableIdentities = new[] { 0, 1 },
                Range = range
            });
            BattleSession session = Session(scenario, new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = 0,
                ["E"] = BattleSession.FullGauge,
                ["E2"] = BattleSession.FullGauge
            }, skills: new[] { magic });
            session.Step();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var actors = (System.Collections.IDictionary)typeof(BattleSession).GetField("_byId", flags).GetValue(session);
            var submit = typeof(BattleSession).GetMethod("SubmitCommand", flags);
            foreach (string id in new[] { "E", "E2" })
            {
                Assert.That(submit.Invoke(session, new object[] { new BattleCommand(id, BattleAction.Attack, "A"), true, false }), Is.True);
                actors[id].GetType().GetField("Position").SetValue(actors[id], new BattleMovementPoint(500, 0, 0));
                Assert.That(Actor(session, id).Position, Is.Not.EqualTo(Actor(session, id).Home));
            }
            typeof(BattleSession).GetMethod("PushBodyBlock", flags).Invoke(session, new object[] { actors["A"], false });
            actors["A"].GetType().GetField("HurtUntil").SetValue(actors["A"], (int)session.SimulationTick + 8);
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));

            var hud = new BattleHudPresenter();
            hud.Synchronize(session);
            int before = session.RecordedInputCount;
            Assert.That(hud.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "magic")), Is.True);
            Assert.That(hud.Abilities().Single(row => row.Definition.Id == 301).Denied, Is.Null);
            Assert.That(hud.ChooseAbility(301), Is.True);
            Assert.That(hud.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(session.RecordedInputCount, Is.EqualTo(before));
            Assert.That(hud.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "target:" + hud.Target)), Is.True);
            Assert.That(session.RecordedInputCount, Is.EqualTo(before + 1));
        }

        [TestCase("PAL3", "cancel")]
        [TestCase("PAL3A", "cancel")]
        [TestCase("PAL3", "up")]
        [TestCase("PAL3A", "up")]
        [TestCase("PAL3", "synchronize")]
        [TestCase("PAL3A", "synchronize")]
        public void ModalPresentationClearsPointerCaptureWithoutLosingPendingTargetAndAllowsNewFingerAfterRecovery(string variant, string cleanup)
        {
            var modal = new ModalEffects();
            BattleSession session = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = 400,
                ["E"] = 0
            }, modal: modal);
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "attack")), Is.True);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter.Target, Is.EqualTo("E"));
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "target:E", 1)), Is.True);
            Assert.That(presenter.CapturedPointerId, Is.EqualTo(1));

            int inputsBefore = session.RecordedInputCount;
            modal.BlocksBattleTime = true;
            Assert.That(session.WaitingActor, Is.Null);
            Assert.That(session.PendingInputActor, Is.EqualTo("A"));

            if (cleanup == "cancel")
            {
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: 1)), Is.True);
            }
            else if (cleanup == "up")
            {
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "target:E", 1)), Is.False);
            }
            else
            {
                presenter.Synchronize(session);
            }

            Assert.That(presenter.CapturedPointerId, Is.Null);
            Assert.That(presenter.Controller, Is.EqualTo("A"));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter.Target, Is.EqualTo("E"));
            Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBefore));

            modal.BlocksBattleTime = false;
            presenter.Synchronize(session);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter.Target, Is.EqualTo("E"));
            Assert.That(presenter.CapturedPointerId, Is.Null);

            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "target:E", 2)), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "target:E", 2)), Is.True);
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.Command && input.Actor == "A" && input.Target == "E"), Is.True);
        }

        [TestCase("PAL3", "cancel")]
        [TestCase("PAL3A", "cancel")]
        [TestCase("PAL3", "up")]
        [TestCase("PAL3A", "up")]
        [TestCase("PAL3", "synchronize")]
        [TestCase("PAL3A", "synchronize")]
        public void HurtDuringTargetPressRetainsActivePageAndAllowsConfirmationWhileBodyWaits(string variant, string cleanup)
        {
            BattleSession session = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge - 1,
                ["B"] = 0,
                ["E"] = BattleSession.FullGauge
            }, hurtTicks: 8);
            Assert.That(session.WaitingActor, Is.EqualTo("E"));
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            for (int tick = 0; tick < 200 && session.WaitingActor != "A"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));

            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "attack")), Is.True);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter.Target, Is.EqualTo("E"));
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "target:E", 1)), Is.True);
            Assert.That(presenter.CapturedPointerId, Is.EqualTo(1));

            for (int tick = 0; tick < 200 && Actor(session, "A").Pose != BattlePose.Hurt; tick++)
                session.Step();
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.PendingInputActor, Is.EqualTo("A"));
            int commandsBefore = session.Inputs.Count(input => input.Kind == BattleInputKind.Command && input.Actor == "A");
            if (cleanup == "cancel")
            {
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: 1)), Is.True);
                Assert.That(presenter.CapturedPointerId, Is.Null);
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "target:E", 2)), Is.True);
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "target:E", 2)), Is.True);
            }
            else
            {
                if (cleanup == "synchronize")
                {
                    presenter.Synchronize(session);
                    Assert.That(presenter.Controller, Is.EqualTo("A"));
                    Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
                    Assert.That(presenter.CapturedPointerId, Is.EqualTo(1));
                }
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "target:E", 1)), Is.True);
            }
            Assert.That(presenter.CapturedPointerId, Is.Null);
            Assert.That(session.Inputs.Count(input => input.Kind == BattleInputKind.Command && input.Actor == "A"), Is.EqualTo(commandsBefore + 1));
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
        }

        [TestCase("PAL3", "cancel")]
        [TestCase("PAL3A", "cancel")]
        [TestCase("PAL3", "up")]
        [TestCase("PAL3A", "up")]
        [TestCase("PAL3", "synchronize")]
        [TestCase("PAL3A", "synchronize")]
        public void FormationDragBlockedByModalClearsCaptureAndFormationActorWithoutLosingFormationPage(string variant, string cleanup)
        {
            var modal = new ModalEffects();
            BattleSession session = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = 400,
                ["E"] = 0
            }, modal: modal);
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            Assert.That(presenter.BeginFormation(), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "actor:A", 5)), Is.True);
            Assert.That(presenter.CapturedPointerId, Is.EqualTo(5));
            Assert.That(presenter.FormationActor, Is.EqualTo("A"));

            modal.BlocksBattleTime = true;
            Assert.That(session.WaitingActor, Is.Null);
            Assert.That(session.PendingInputActor, Is.EqualTo("A"));

            if (cleanup == "cancel")
            {
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: 5)), Is.True);
            }
            else if (cleanup == "up")
            {
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "slot:" + (int)BattleSlot.Earth, 5)), Is.False);
            }
            else
            {
                presenter.Synchronize(session);
            }

            Assert.That(presenter.CapturedPointerId, Is.Null);
            Assert.That(presenter.FormationActor, Is.Null);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Formation));
            Assert.That(Actor(session, "A").Slot, Is.EqualTo(BattleSlot.Water));

            modal.BlocksBattleTime = false;
            presenter.Synchronize(session);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Formation));
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "actor:B", 6)), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "slot:" + (int)BattleSlot.Earth, 6)), Is.True);
            Assert.That(Actor(session, "B").Slot, Is.EqualTo(BattleSlot.Earth));
        }

        [Test]
        public void AiPanelEditsConfiguredAttackAfterNormalShortcut(
            [Values("PAL3", "PAL3A")] string variant, [Values(false, true)] bool repeat)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.RemoveAll(actor => actor.InstanceId == "B");
            BattleSession session = Session(scenario, new Dictionary<string, int> { ["A"] = BattleSession.FullGauge });
            session.SetAiProfile("A", 1);
            Assert.That(repeat ? session.RequestAiRepeat("A") : session.RequestAiNormal("A"), Is.True);
            for (int tick = 0; tick < 5000 && session.WaitingActor != "A"; tick++)
            {
                if (session.WaitingActor == "E")
                {
                    session.Submit("E", BattleAction.Defend);
                }
                session.Step();
            }
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            var presenter = new BattleHudPresenter { AllowToolAiEditing = false };
            presenter.Synchronize(session);
            int inputs = session.RecordedInputCount;

            // An unchanged confirmation must leave the shortcut's temporary state alone.
            presenter.Open(BattleHudPage.Ai);
            Assert.That(presenter.AiFlags("A"), Is.EqualTo(1));
            Assert.That(presenter.CommitAiDraft(), Is.True);
            Assert.That(session.RecordedInputCount, Is.EqualTo(inputs));
            Assert.That(session.GetAiProfile("A"), Is.Zero);
            Assert.That(session.GetConfiguredAiProfile("A"), Is.EqualTo(1));

            // Explicitly clearing attack must commit even though the live bit is already off.
            presenter.Open(BattleHudPage.Ai);
            Assert.That(presenter.ToggleAiDraft(5), Is.True);
            Assert.That(presenter.ToggleAiDraft(0), Is.True);
            Assert.That(presenter.AiFlags("A"), Is.Zero);
            Assert.That(presenter.AiControlConsumesGauges, Is.False);
            Assert.That(presenter.CommitAiDraft(), Is.True);
            Assert.That(session.GetConfiguredAiProfile("A"), Is.Zero);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.RecordedInputCount, Is.EqualTo(inputs + 1));
            Assert.That(session.Inputs.Last().Kind, Is.EqualTo(BattleInputKind.AiControl));
            BattleSession replay = BattleReplay.Recreate(new BattleSetup(scenario), new Catalog(scenario), session);
            Assert.That(replay.GetConfiguredAiProfile("A"), Is.Zero);
            Assert.That(replay.WaitingActor, Is.EqualTo("A"));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void RuntimeAiPolicyRestrictsPanelToActingControllerWhilePreservingCostedAiControlAndEditorTools(string variant)
        {
            BattleSession session = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = 400,
                ["E"] = 0
            });
            session.SetAiProfile("E", 63);
            int enemyProfile = session.GetAiProfile("E");
            int allyBProfile = session.GetAiProfile("B");
            int allyAProfile = session.GetAiProfile("A");

            var runtimePresenter = new BattleHudPresenter { AllowToolAiEditing = false };
            runtimePresenter.Synchronize(session);
            Assert.That(runtimePresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "ai")), Is.True);
            Assert.That(runtimePresenter.Page, Is.EqualTo(BattleHudPage.Ai));
            Assert.That(runtimePresenter.AiActor, Is.EqualTo("A"));
            Assert.That(runtimePresenter.FocusItems().Any(item => item.Id.StartsWith("ai-actor:", StringComparison.Ordinal)), Is.False);

            // Hover, pointer press, confirm, and section cycling cannot switch away from the acting controller.
            Assert.That(runtimePresenter.SetFocus("ai-actor:E"), Is.False);
            Assert.That(runtimePresenter.SetFocus("ai-actor:B"), Is.False);
            Assert.That(runtimePresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "ai-actor:E")), Is.False);
            Assert.That(runtimePresenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "ai-actor:E", 1)), Is.False);
            Assert.That(runtimePresenter.Handle(new BattleHudIntent(BattleHudIntentKind.CycleNext)), Is.False);
            Assert.That(runtimePresenter.Handle(new BattleHudIntent(BattleHudIntentKind.CyclePrevious)), Is.False);
            Assert.That(runtimePresenter.AiActor, Is.EqualTo("A"));

            // Tightening policy after an authoring draft discards non-controller edits so enemy/ally debug profiles never write.
            var editorPresenter = new BattleHudPresenter();
            editorPresenter.Synchronize(session);
            Assert.That(editorPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "ai")), Is.True);
            Assert.That(editorPresenter.FocusItems().Any(item => item.Id == "ai-actor:E"), Is.True);
            Assert.That(editorPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "ai-actor:E")), Is.True);
            Assert.That(editorPresenter.AiActor, Is.EqualTo("E"));
            Assert.That(editorPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "flag:5")), Is.True);
            Assert.That(editorPresenter.AiFlags("E"), Is.Not.EqualTo(enemyProfile));

            int enemyProfileInputsBefore = session.Inputs.Count(input => input.Kind == BattleInputKind.AiProfile && input.Actor == "E");
            editorPresenter.AllowToolAiEditing = false;
            Assert.That(editorPresenter.AiActor, Is.EqualTo("A"));
            Assert.That(editorPresenter.AiFlags("E"), Is.EqualTo(enemyProfile));
            Assert.That(editorPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "end")), Is.True);
            Assert.That(session.GetAiProfile("E"), Is.EqualTo(enemyProfile));
            Assert.That(session.GetAiProfile("B"), Is.EqualTo(allyBProfile));
            Assert.That(session.Inputs.Count(input => input.Kind == BattleInputKind.AiProfile && input.Actor == "E"), Is.EqualTo(enemyProfileInputsBefore));

            // Costed acting-role AiControl still commits and clears gauges under runtime policy.
            Assert.That(runtimePresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "flag:5")), Is.True);
            int expectedA = BattleHudPresenter.ToggleAiFlag(allyAProfile, 5);
            Assert.That(runtimePresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "end")), Is.True);
            Assert.That(session.GetAiProfile("A"), Is.EqualTo(expectedA));
            Assert.That(session.GetAiProfile("E"), Is.EqualTo(enemyProfile));
            Assert.That(session.GetAiProfile("B"), Is.EqualTo(allyBProfile));
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.AiControl && input.Actor == "A" && input.AiFlags == expectedA), Is.True);
            Assert.That(Actor(session, "A").Gauge, Is.Zero);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void EditorAiPolicyPreservesFullCrossActorToolSelectionAndFreeDebugSetter(string variant)
        {
            BattleSession session = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = 400,
                ["E"] = 0
            });
            session.SetAiProfile("E", 63);
            int enemyBefore = session.GetAiProfile("E");
            int gaugeBefore = Actor(session, "A").Gauge;

            var presenter = new BattleHudPresenter();
            Assert.That(presenter.AllowToolAiEditing, Is.True);
            presenter.Synchronize(session);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "ai")), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.CycleNext)), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "ai-actor:E")), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "flag:5")), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "end")), Is.True);
            Assert.That(session.GetAiProfile("E"), Is.Not.EqualTo(enemyBefore));
            Assert.That(Actor(session, "A").Gauge, Is.EqualTo(gaugeBefore));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void OrdinaryHurtOnWaitingManualActorKeepsOtherGaugesPausedWhileAnimationsContinue(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.Add(Participant("E2", BattleSide.Enemy, BattleSlot.Fire));
            BattleSession session = Session(scenario, new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge - 1,
                ["B"] = 400,
                ["E"] = BattleSession.FullGauge,
                ["E2"] = 200
            }, hurtTicks: 8);

            Assert.That(session.WaitingActor, Is.EqualTo("E"));
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            for (int tick = 0; tick < 20 && session.WaitingActor != "A"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.PendingInputActor, Is.EqualTo("A"));
            int allyBGauge = Actor(session, "B").Gauge;
            int enemy2Gauge = Actor(session, "E2").Gauge;

            int hurtSteps = 0;
            bool sawEnemyFinishDuringWait = false;
            for (int tick = 0; tick < 50; tick++)
            {
                session.Step();
                if (Actor(session, "A").Pose == BattlePose.Hurt)
                {
                    hurtSteps++;
                    Assert.That(session.WaitingActor, Is.EqualTo("A"));
                    Assert.That(session.PendingInputActor, Is.EqualTo("A"));
                    Assert.That(session.CanSubmit("A", BattleAction.Defend), Is.Null);
                    Assert.That(Actor(session, "B").Gauge, Is.EqualTo(allyBGauge));
                    Assert.That(Actor(session, "E").Gauge, Is.Zero);
                    Assert.That(Actor(session, "E2").Gauge, Is.EqualTo(enemy2Gauge));
                    if (Actor(session, "E").CurrentAction == null)
                    {
                        sawEnemyFinishDuringWait = true;
                    }
                }
                else if (hurtSteps > 0 && session.WaitingActor == "A")
                {
                    break;
                }
            }

            Assert.That(hurtSteps, Is.GreaterThanOrEqualTo(7));
            Assert.That(sawEnemyFinishDuringWait, Is.True);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Idle));
            Assert.That(Actor(session, "E").CurrentAction, Is.Null);
            Assert.That(Actor(session, "B").Gauge, Is.EqualTo(allyBGauge));
            Assert.That(Actor(session, "E").Gauge, Is.Zero);
            Assert.That(Actor(session, "E2").Gauge, Is.EqualTo(enemy2Gauge));

            Assert.That(session.Submit("A", BattleAction.Defend), Is.True);
            session.Step();
            Assert.That(Actor(session, "B").Gauge, Is.GreaterThan(allyBGauge));
            Assert.That(Actor(session, "E").Gauge, Is.GreaterThan(0));
            Assert.That(Actor(session, "E2").Gauge, Is.GreaterThan(enemy2Gauge));
        }

        [TestCase("PAL3", "death")]
        [TestCase("PAL3A", "death")]
        [TestCase("PAL3", "sleep")]
        [TestCase("PAL3A", "sleep")]
        [TestCase("PAL3", "paralysis")]
        [TestCase("PAL3A", "paralysis")]
        [TestCase("PAL3", "madness")]
        [TestCase("PAL3A", "madness")]
        [TestCase("PAL3", "auto")]
        [TestCase("PAL3A", "auto")]
        public void ManualControlPauseReleasesOnLethalHitUncontrollableStateAndAutoToggleWithoutDeadlock(string variant, string mode)
        {
            BattleScenario scenario = Scenario(variant);
            if (mode == "death")
            {
                scenario.Participants[0].Vitals[0] = 1;
            }

            var skills = new List<BattleAbilityDefinition>();
            if (mode is "sleep" or "paralysis" or "madness")
            {
                BattleState status = mode == "sleep"
                    ? BattleState.Sleep
                    : mode == "paralysis"
                        ? BattleState.Paralysis
                        : BattleState.Madness;
                scenario.Participants[2].Skills.Add(new BattleSkill { Id = 4501, Level = 4, Mastered = true });
                skills.Add(new BattleAbilityDefinition(new BattleAbilityData
                {
                    Id = 4501,
                    Name = "control-release-" + mode,
                    SkillTypeId = 0,
                    SuccessRate = 100,
                    Range = BattleTargetRange.OpponentSingle,
                    Attributes = mode == "madness"
                        ? new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, -10) }
                        : Array.Empty<BattleAttributeEffect>(),
                    States = new[] { new BattleStatusEffect(status, false, 100) }
                }));
            }

            BattleSession session = Session(scenario, new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge - 1,
                ["B"] = 400,
                ["E"] = BattleSession.FullGauge
            }, hurtTicks: 8, skills: skills);

            BattleCommand enemyCommand = mode is "sleep" or "paralysis" or "madness"
                ? new BattleCommand("E", BattleAction.Skill, "A", 4501)
                : new BattleCommand("E", BattleAction.Attack, "A");
            Assert.That(session.Submit(enemyCommand), Is.True);
            for (int tick = 0; tick < 20 && session.WaitingActor != "A"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            int allyBGaugeBefore = Actor(session, "B").Gauge;

            if (mode == "auto")
            {
                for (int tick = 0; tick < 30 && Actor(session, "A").Pose != BattlePose.Hurt; tick++)
                {
                    session.Step();
                }

                Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
                Assert.That(Actor(session, "B").Gauge, Is.EqualTo(allyBGaugeBefore));
                session.SetAutomatic(BattleSide.Ally, true);
                Assert.That(session.PendingInputActor, Is.Null);
                session.Step();
                Assert.That(Actor(session, "B").Gauge, Is.GreaterThan(allyBGaugeBefore));

                for (int tick = 0; tick < 30 && Actor(session, "A").CurrentAction == null; tick++)
                {
                    session.Step();
                }

                Assert.That(Actor(session, "A").CurrentAction, Is.Not.Null);
                return;
            }

            for (int tick = 0; tick < 30; tick++)
            {
                session.Step();
                if (session.PendingInputActor == null)
                {
                    break;
                }
            }

            Assert.That(session.PendingInputActor, Is.Null);
            Assert.That(session.WaitingActor, Is.Null);
            int allyBGaugeAtRelease = Actor(session, "B").Gauge;
            session.Step();
            Assert.That(Actor(session, "B").Gauge, Is.GreaterThan(allyBGaugeAtRelease));

            for (int tick = 0; tick < 30; tick++)
            {
                session.Step();
            }

            if (mode == "death")
            {
                Assert.That(Actor(session, "A").Alive, Is.False);
            }
            else if (mode is "sleep" or "paralysis")
            {
                Assert.That(Actor(session, "A").Ready, Is.False);
            }
            else
            {
                Assert.That(session.Events.Any(entry => entry.Kind == BattleEventKind.Command && entry.Source == "A"), Is.True);
            }
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void HurtBeforeManualControlAcquiredDoesNotPrematurelyPauseOtherGauges(string variant)
        {
            BattleSession session = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge - 140,
                ["B"] = 400,
                ["E"] = BattleSession.FullGauge
            }, hurtTicks: 10);

            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            for (int tick = 0; tick < 20 && Actor(session, "A").Pose != BattlePose.Hurt; tick++)
            {
                session.Step();
            }

            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
            Assert.That(Actor(session, "A").Ready, Is.False);

            // A reaches FullGauge while already hurt before ever acquiring manual control.
            session.Step();
            Assert.That(Actor(session, "A").Ready, Is.True);
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
            Assert.That(session.WaitingActor, Is.Null);
            Assert.That(session.PendingInputActor, Is.Null);

            int allyBGaugeWhenReadyWhileHurt = Actor(session, "B").Gauge;
            session.Step();
            Assert.That(Actor(session, "B").Gauge, Is.GreaterThan(allyBGaugeWhenReadyWhileHurt));

            for (int tick = 0; tick < 30 && session.WaitingActor != "A"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.PendingInputActor, Is.EqualTo("A"));
            int allyBGaugeAtControl = Actor(session, "B").Gauge;
            session.Step();
            Assert.That(Actor(session, "B").Gauge, Is.EqualTo(allyBGaugeAtControl));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void TwoReadyManualAlliesKeepControlOwnershipOnFirstDuringHurtAndBlockReadyEnemyAi(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.Add(Participant("E2", BattleSide.Enemy, BattleSlot.Fire));
            BattleSession session = Session(scenario, new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge - 1,
                ["B"] = BattleSession.FullGauge - 1,
                ["E"] = BattleSession.FullGauge,
                ["E2"] = BattleSession.FullGauge - 1
            }, hurtTicks: 8);
            session.SetAiProfile("E2", 63);

            Assert.That(session.WaitingActor, Is.EqualTo("E"));
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            for (int tick = 0; tick < 20 && session.WaitingActor != "A"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(Actor(session, "B").Ready, Is.True);
            Assert.That(Actor(session, "E2").Ready, Is.True);

            for (int tick = 0; tick < 20 && Actor(session, "A").Pose != BattlePose.Hurt; tick++)
            {
                session.Step();
            }

            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
            while (Actor(session, "A").Pose == BattlePose.Hurt)
            {
                Assert.That(session.WaitingActor, Is.EqualTo("A"));
                Assert.That(session.PendingInputActor, Is.EqualTo("A"));
                Assert.That(session.Submit("B", BattleAction.Defend), Is.False);
                Assert.That(Actor(session, "E2").CurrentAction, Is.Null);
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(Actor(session, "E2").CurrentAction, Is.Null);
            Assert.That(session.Submit("A", BattleAction.Defend), Is.True);
            session.Step();
            Assert.That(session.WaitingActor, Is.EqualTo("B"));
            Assert.That(Actor(session, "E2").CurrentAction, Is.Null);
            Assert.That(session.Submit("B", BattleAction.Defend), Is.True);
            session.Step();
            Assert.That(Actor(session, "E2").CurrentAction, Is.Not.Null);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void ModalPresentationDuringHurtPreservesManualControlPauseAfterResume(string variant)
        {
            var modal = new ModalEffects();
            BattleSession session = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge - 1,
                ["B"] = 400,
                ["E"] = BattleSession.FullGauge
            }, hurtTicks: 8, modal: modal);

            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            for (int tick = 0; tick < 20 && session.WaitingActor != "A"; tick++)
            {
                session.Step();
            }

            int allyBGauge = Actor(session, "B").Gauge;
            for (int tick = 0; tick < 20 && Actor(session, "A").Pose != BattlePose.Hurt; tick++)
            {
                session.Step();
            }

            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
            Assert.That(Actor(session, "B").Gauge, Is.EqualTo(allyBGauge));

            modal.BlocksBattleTime = true;
            for (int tick = 0; tick < 5; tick++)
            {
                session.Step();
                Assert.That(session.WaitingActor, Is.Null);
                Assert.That(session.PendingInputActor, Is.EqualTo("A"));
                Assert.That(Actor(session, "B").Gauge, Is.EqualTo(allyBGauge));
            }

            modal.BlocksBattleTime = false;
            for (int tick = 0; tick < 30 && session.WaitingActor != "A"; tick++)
            {
                session.Step();
                Assert.That(Actor(session, "B").Gauge, Is.EqualTo(allyBGauge));
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(Actor(session, "B").Gauge, Is.EqualTo(allyBGauge));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void LowerIndexAllyRecoveringFromHurtDoesNotStealActiveManualControlFromSecondAlly(string variant)
        {
            BattleSession session = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge - 140,
                ["B"] = BattleSession.FullGauge - 140,
                ["E"] = BattleSession.FullGauge
            }, hurtTicks: 10);

            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            for (int tick = 0; tick < 10 && session.WaitingActor != "B"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("B"));
            Assert.That(session.PendingInputActor, Is.EqualTo("B"));
            Assert.That(session.IsInputPending("B"), Is.True);
            Assert.That(session.IsInputPending("A"), Is.False);
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));

            // Advance past A's hurt recovery; B must retain manual control until B releases it.
            bool sawARecoverWhileBOwnsControl = false;
            for (int tick = 0; tick < 15; tick++)
            {
                session.Step();
                Assert.That(session.WaitingActor, Is.EqualTo("B"));
                Assert.That(session.PendingInputActor, Is.EqualTo("B"));
                Assert.That(session.IsInputPending("B"), Is.True);
                Assert.That(session.IsInputPending("A"), Is.False);
                Assert.That(session.CanSubmit("A", BattleAction.Defend), Is.Not.Null);
                Assert.That(session.CanSubmit("B", BattleAction.Defend), Is.Null);
                Assert.That(Actor(session, "E").Gauge, Is.Zero);
                if (Actor(session, "A").Pose == BattlePose.Idle)
                {
                    sawARecoverWhileBOwnsControl = true;
                }
            }

            Assert.That(sawARecoverWhileBOwnsControl, Is.True);
            Assert.That(session.Submit("A", BattleAction.Defend), Is.False);
            Assert.That(session.Submit("B", BattleAction.Defend), Is.True);

            session.Step();
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.PendingInputActor, Is.EqualTo("A"));
            Assert.That(session.IsInputPending("A"), Is.True);
            Assert.That(session.CanSubmit("A", BattleAction.Defend), Is.Null);
            Assert.That(session.Submit("A", BattleAction.Defend), Is.True);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void ActiveSecondAllyHurtWhileLowerIndexAllyRecoversNeitherStealsControlNorLosesHudOwnership(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.Add(Participant("E2", BattleSide.Enemy, BattleSlot.Fire));
            BattleSession session = Session(scenario, new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge - 140,
                ["B"] = BattleSession.FullGauge - 140,
                ["E"] = BattleSession.FullGauge,
                ["E2"] = BattleSession.FullGauge - 70
            }, hurtTicks: 10);

            Assert.That(session.WaitingActor, Is.EqualTo("E"));
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);

            for (int tick = 0; tick < 10 && session.WaitingActor != "E2"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("E2"));
            Assert.That(session.Submit(new BattleCommand("E2", BattleAction.Attack, "B")), Is.True);

            for (int tick = 0; tick < 10 && session.WaitingActor != "B"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("B"));
            Assert.That(session.PendingInputActor, Is.EqualTo("B"));
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));

            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            Assert.That(presenter.Controller, Is.EqualTo("B"));
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "attack")), Is.True);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));

            bool sawARecoverWhileBHurt = false;
            for (int tick = 0; tick < 20; tick++)
            {
                session.Step();
                presenter.Synchronize(session);
                if (Actor(session, "B").Pose == BattlePose.Hurt)
                {
                    Assert.That(session.WaitingActor, Is.EqualTo("B"));
                    Assert.That(session.PendingInputActor, Is.EqualTo("B"));
                    Assert.That(session.IsInputPending("B"), Is.True);
                    Assert.That(session.IsInputPending("A"), Is.False);
                    Assert.That(session.CanSubmit("A", BattleAction.Defend), Is.Not.Null);
                    Assert.That(session.CanSubmit("B", BattleAction.Defend), Is.Null);
                    Assert.That(presenter.Controller, Is.EqualTo("B"));
                    Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
                    Assert.That(Actor(session, "E").Gauge, Is.Zero);
                    Assert.That(Actor(session, "E2").Gauge, Is.Zero);
                    if (Actor(session, "A").Pose == BattlePose.Idle)
                    {
                        sawARecoverWhileBHurt = true;
                    }
                }
                else if (sawARecoverWhileBHurt && session.WaitingActor == "B")
                {
                    break;
                }
            }

            Assert.That(sawARecoverWhileBHurt, Is.True);
            Assert.That(session.WaitingActor, Is.EqualTo("B"));
            Assert.That(session.PendingInputActor, Is.EqualTo("B"));
            Assert.That(session.CanSubmit("A", BattleAction.Defend), Is.Not.Null);
            Assert.That(presenter.Controller, Is.EqualTo("B"));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));

            Assert.That(session.Submit("B", BattleAction.Defend), Is.True);
            session.Step();
            presenter.Synchronize(session);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.PendingInputActor, Is.EqualTo("A"));
            Assert.That(presenter.Controller, Is.EqualTo("A"));
            Assert.That(session.Submit("A", BattleAction.Defend), Is.True);
        }

        private sealed class CountingItemCatalog : IBattleCatalog, IBattleAbilityTimings
        {
            public int AbilityCalls;

            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

            public AttackTiming Ability(string actor, BattleAbilityDefinition ability)
            {
                AbilityCalls++;
                return new(0, 5, new[] { 2 });
            }

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => 0;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => actor == "A" ? 0 : actor == "B" ? 1 : 2;

            public int DamageDivisor(string actor) => 1;
        }

        private sealed class ToggleModalEffects : IBattleEffectDirector, IBattleModalEffects
        {
            public bool BlocksBattleTime
            {
                get; set;
            }

            public long Start(BattleEffectRequest request) => 1;

            public bool IsRunning(long handle) => false;

            public void Advance(long frame, float scaledSeconds, float unscaledSeconds)
            {
            }

            public void Stop(long handle)
            {
            }

            public bool SkipModalPresentation()
            {
                if (!BlocksBattleTime)
                    return false;
                BlocksBattleTime = false;
                return true;
            }
        }

        private static (BattleSession Session, CountingItemCatalog Catalog, ToggleModalEffects Effects) RichItemSession(
            string variant, int recoveryItemCount, int stackCount = 99, bool bothAlliesReady = false,
            BattleAbilityData[] additionalItems = null)
        {
            var scenario = new BattleScenario
            {
                Variant = variant,
                Scene = "item-cache",
                SceneElement = 1,
                DataFingerprint = "item-cache",
                Money = 500
            };

            foreach ((string id, BattleSide side, BattleSlot slot, int hp, int mp) in new[]
            {
                ("A", BattleSide.Ally, BattleSlot.Water, 100, 50),
                ("B", BattleSide.Ally, BattleSlot.Fire, 100, 50),
                ("E", BattleSide.Enemy, BattleSlot.Water, 100, 50)
            })
            {
                var actor = new BattleParticipant
                {
                    InstanceId = id,
                    ActorId = side == BattleSide.Ally ? id == "A" ? 101 : 104 : 701,
                    Side = side,
                    Slot = slot,
                    Attributes = new[] { 200, 100, 100, 30, 10, 5, 0, 0, 0, 0, 0, 0 },
                    Vitals = new[] { hp, 100, mp }
                };
                actor.Skills.Add(new BattleSkill { Id = 301, Level = 4, Mastered = true });
                actor.Skills.Add(new BattleSkill { Id = 401, Level = 4, Mastered = true });
                actor.Skills.Add(new BattleSkill { Id = 402, Level = 4, Mastered = true });
                actor.Skills.Add(new BattleSkill { Id = 403, Level = 4, Mastered = true });
                scenario.Participants.Add(actor);
            }

            var items = new List<BattleAbilityDefinition>();
            for (int i = 0; i < recoveryItemCount; i++)
            {
                int id = 6201 + i;
                scenario.Items.Add(new BattleItem { Id = id, Count = stackCount });
                items.Add(new BattleAbilityDefinition(new BattleAbilityData
                {
                    Id = id,
                    Name = "Recovery " + id,
                    IsItem = true,
                    ItemType = 1,
                    Range = BattleTargetRange.OwnSingle,
                    Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, 50) }
                }));
            }

            // Single-count recovery item for reservation/consumption/cancellation checks.
            scenario.Items.Add(new BattleItem { Id = 6801, Count = 1 });
            items.Add(new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 6801,
                Name = "LastHerb",
                IsItem = true,
                ItemType = 1,
                Range = BattleTargetRange.OwnSingle,
                Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, 50) }
            }));

            // Non-battle-usable recovery item to ensure denied reasons are preserved, never masked.
            scenario.Items.Add(new BattleItem { Id = 6802, Count = 5 });
            items.Add(new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 6802,
                Name = "KeyItem",
                IsItem = true,
                ItemType = 1,
                BattleUsable = false,
                Range = BattleTargetRange.OwnSingle,
                Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, 50) }
            }));

            foreach (BattleAbilityData item in additionalItems ?? Array.Empty<BattleAbilityData>())
            {
                scenario.Items.Add(new BattleItem { Id = item.Id, Count = 1 });
                items.Add(new BattleAbilityDefinition(item));
            }

            // Attack item (category 1) for category switch and enemy target loss checks.
            scenario.Items.Add(new BattleItem { Id = 6901, Count = 3 });
            items.Add(new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 6901,
                Name = "ThunderBomb",
                IsItem = true,
                ItemType = 2,
                Range = BattleTargetRange.OpponentSingle,
                Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, -30) }
            }));

            var skills = new[]
            {
                new BattleAbilityDefinition(new BattleAbilityData
                {
                    Id = 301,
                    Name = "WaterSpell",
                    IsMagic = true,
                    ElementMask = 1,
                    Range = BattleTargetRange.OpponentSingle,
                    SkillTypeId = 2,
                    ApplicableIdentities = new[] { 0, 1 },
                    Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 20) }
                }),
                new BattleAbilityDefinition(new BattleAbilityData
                {
                    Id = 401,
                    Name = "ApplyForbidden",
                    Range = BattleTargetRange.OpponentSingle,
                    SkillTypeId = 0,
                    States = new[] { new BattleStatusEffect(BattleState.Forbidden, false) }
                }),
                new BattleAbilityDefinition(new BattleAbilityData
                {
                    Id = 402,
                    Name = "ApplySeal",
                    Range = BattleTargetRange.OpponentSingle,
                    SkillTypeId = 0,
                    States = new[] { new BattleStatusEffect(BattleState.Seal, false) }
                }),
                new BattleAbilityDefinition(new BattleAbilityData
                {
                    Id = 403,
                    Name = "DrainMp",
                    Range = BattleTargetRange.OpponentSingle,
                    SkillTypeId = 0,
                    Attributes = new[] { new BattleAttributeEffect(2, BattleValueMode.Absolute, -50) }
                })
            };

            var definitions = new BattleDefinitions(
                variant,
                scenario.DataFingerprint,
                skills,
                items,
                scenario.Participants.Select(actor => new BattleActorDefinition(new BattleActorData
                {
                    InstanceId = actor.InstanceId,
                    Identity = actor.Side == BattleSide.Ally ? actor.InstanceId == "A" ? 0 : 1 : -1,
                    NormalAttackRange = BattleTargetRange.OpponentSingle
                })));

            var gauges = new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = bothAlliesReady ? BattleSession.FullGauge : 0,
                ["E"] = 0
            };
            var catalog = new CountingItemCatalog();
            var effects = new ToggleModalEffects();
            var session = new BattleSession(new BattleSetup(scenario), catalog, new Rules(gauges), definitions, effects);
            session.SetAutomatic(BattleSide.Ally, false);
            session.SetAutomatic(BattleSide.Enemy, false);
            session.Step();
            return (session, catalog, effects);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void ItemTabsUseRecoveryAndStatusEffectsWithinTheSameInventoryType(string variant)
        {
            static BattleAbilityData Item(int id, int type, BattleState state, bool remove, bool heals = false)
            {
                return new BattleAbilityData
                {
                    Id = id,
                    Name = id.ToString(),
                    IsItem = true,
                    ItemType = type,
                    Range = type == 2 ? BattleTargetRange.OpponentSingle : BattleTargetRange.OwnSingle,
                    States = new[] { new BattleStatusEffect(state, remove) },
                    Attributes = heals
                        ? new[] { new BattleAttributeEffect(0, BattleValueMode.RecoverToMax, 0) }
                        : Array.Empty<BattleAttributeEffect>()
                };
            }

            var (session, _, _) = RichItemSession(variant, recoveryItemCount: 0, additionalItems: new[]
            {
                Item(6201, 1, BattleState.Dying, remove: true, heals: true),
                Item(6211, 1, BattleState.Death, remove: true),
                Item(6231, 1, BattleState.SpeedIncrease, remove: false),
                Item(6214, 1, BattleState.Paralysis, remove: true),
                Item(6103, 2, BattleState.PoisonEarth, remove: false),
                Item(6402, 3, BattleState.EvilResist, remove: false),
                Item(6803, 1, BattleState.PoisonResist, remove: false, heals: true)
            });
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            presenter.Open(BattleHudPage.Items);
            Assert.That(presenter.Abilities().Select(row => row.Definition.Id), Is.EqualTo(new[] { 6801, 6802, 6201, 6211, 6803 }));
            presenter.SetCategory(1);
            Assert.That(presenter.Abilities().Select(row => row.Definition.Id), Is.EqualTo(new[] { 6103, 6901 }));
            presenter.SetCategory(2);
            Assert.That(presenter.FocusItems().Single(row => row.Id == "category:2").Label, Is.EqualTo("状态"));
            Assert.That(presenter.Abilities().Select(row => row.Definition.Id), Is.EqualTo(new[] { 6231, 6214, 6803 }));
            Assert.That(presenter.ChooseAbility(6231), Is.True);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void ItemListSnapshotCachesRepeatedReadsAndIdleStepsWithinCallAndAllocationBudgets(string variant)
        {
            var (session, catalog, _) = RichItemSession(variant, recoveryItemCount: 100, stackCount: 99);
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            presenter.Open(BattleHudPage.Items);

            object random = typeof(BattleSession).GetField("_random", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(session);
            uint randomBefore = (uint)random.GetType().GetProperty("State").GetValue(random);
            int eventsBefore = session.Events.Count;
            int inputsBefore = session.RecordedInputCount;

            catalog.AbilityCalls = 0;
            IReadOnlyList<BattleHudAbility> coldAbilities = presenter.Abilities();
            IReadOnlyList<BattleHudFocus> coldFocus = presenter.FocusItems();
            // 100 recovery + 1 LastHerb = 101 battle-usable items reach catalog timing; KeyItem fails earlier on BattleUsable.
            Assert.That(coldAbilities.Count, Is.EqualTo(102));
            Assert.That(coldAbilities.Count(row => row.Denied == null), Is.EqualTo(101));
            Assert.That(coldAbilities.Single(row => row.Definition.Id == 6802).Denied, Is.EqualTo("This item cannot be used in combat."));
            Assert.That(coldFocus.Count, Is.EqualTo(105));
            Assert.That(catalog.AbilityCalls, Is.EqualTo(101), "Cold Abilities + FocusItems must share one snapshot and check each usable item once.");

            // Warm up internal navigation scratch buffer once before measuring steady-state allocations.
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Up)), Is.True);

            // Warm repeated reads, focus changes, and keyboard navigation across off-screen rows.
            catalog.AbilityCalls = 0;
            bool allSameAbilities = true;
            bool allSameFocus = true;
            bool allFocusedNonNull = true;
            bool allNavigated = true;
#if NET5_0_OR_GREATER
            long allocBeforeWarm = GC.GetAllocatedBytesForCurrentThread();
#endif
            for (int iteration = 0; iteration < 100; iteration++)
            {
                IReadOnlyList<BattleHudAbility> abilities = presenter.Abilities();
                IReadOnlyList<BattleHudFocus> focus = presenter.FocusItems();
                string focusedId = presenter.FocusedId;
                allSameAbilities &= ReferenceEquals(abilities, coldAbilities);
                allSameFocus &= ReferenceEquals(focus, coldFocus);
                allFocusedNonNull &= focusedId != null;
                allNavigated &= presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down));
            }
#if NET5_0_OR_GREATER
            long warmBytes = GC.GetAllocatedBytesForCurrentThread() - allocBeforeWarm;
            Assert.That(warmBytes, Is.Zero, "Warm repeated HUD reads and navigation must not rebuild lists or allocate per read.");
#endif
            Assert.That(allSameAbilities, Is.True);
            Assert.That(allSameFocus, Is.True);
            Assert.That(allFocusedNonNull, Is.True);
            Assert.That(allNavigated, Is.True);
            Assert.That(catalog.AbilityCalls, Is.Zero, "Warm repeated reads and navigation must not re-validate abilities.");

            // Idle simulation steps while waiting for manual input must keep the cached menu snapshot valid.
            catalog.AbilityCalls = 0;
            for (int step = 0; step < 60; step++)
            {
                session.Step();
                presenter.Synchronize(session);
                Assert.That(ReferenceEquals(presenter.Abilities(), coldAbilities), Is.True);
                Assert.That(ReferenceEquals(presenter.FocusItems(), coldFocus), Is.True);
            }

            Assert.That(catalog.AbilityCalls, Is.Zero, "Idle waiting ticks without state changes must not rebuild the item list.");
            Assert.That((uint)random.GetType().GetProperty("State").GetValue(random), Is.EqualTo(randomBefore), "Menu caching and validation must never consume RNG.");
            Assert.That(session.Events.Count, Is.EqualTo(eventsBefore), "Menu reads must remain strictly side-effect free.");
            Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBefore));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void ItemAndSkillMenuCacheInvalidatesImmediatelyAcrossPermissionInventoryAndTargetChanges(string variant)
        {
            var (session, catalog, effects) = RichItemSession(variant, recoveryItemCount: 42, stackCount: 99, bothAlliesReady: true);
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            presenter.Open(BattleHudPage.Items);

            // 1. Selection & denied-reason consistency on initial items list.
            IReadOnlyList<BattleHudAbility> recovery = presenter.Abilities();
            Assert.That(recovery.Count, Is.EqualTo(44));
            BattleHudAbility firstUsable = recovery.First(row => row.Definition.Id == 6201);
            BattleHudAbility lastHerb = recovery.Single(row => row.Definition.Id == 6801);
            BattleHudAbility keyItem = recovery.Single(row => row.Definition.Id == 6802);
            Assert.That(firstUsable.Count, Is.EqualTo(99));
            Assert.That(firstUsable.Denied, Is.Null);
            Assert.That(lastHerb.Denied, Is.Null);
            Assert.That(keyItem.Denied, Is.EqualTo("This item cannot be used in combat."));
            Assert.That(presenter.Reason(BattleAction.Item, 6802), Is.EqualTo(keyItem.Denied));
            Assert.That(presenter.ChooseAbility(6802), Is.False);
            Assert.That(presenter.Message, Is.EqualTo(keyItem.Denied));

            // 2. Modal presentation toggling externally must immediately invalidate cached usability.
            effects.BlocksBattleTime = true;
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6201).Denied,
                Is.EqualTo("The battle movie is playing or its frame is resuming."));
            Assert.That(presenter.ChooseAbility(6201), Is.False);
            effects.BlocksBattleTime = false;
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6201).Denied, Is.Null);

            // 3. Category switch (Recovery -> Attack -> Recovery) refreshes immediately.
            presenter.SetCategory(1);
            IReadOnlyList<BattleHudAbility> attackItems = presenter.Abilities();
            Assert.That(attackItems.Select(row => row.Definition.Id), Is.EqualTo(new[] { 6901 }));
            Assert.That(attackItems[0].Denied, Is.Null);
            presenter.SetCategory(0);
            Assert.That(presenter.Abilities().Count, Is.EqualTo(44));

            // 4. Commit reservation + actor handoff + cancellation: A reserves LastHerb (count 1) -> B immediately sees it denied -> cancel restores it.
            Assert.That(presenter.ChooseAbility(6801), Is.True);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter.Submit(), Is.True);
            Assert.That(presenter.Controller, Is.EqualTo("B"));
            presenter.Open(BattleHudPage.Items);
            BattleHudAbility reservedHerb = presenter.Abilities().Single(row => row.Definition.Id == 6801);
            Assert.That(reservedHerb.Denied, Is.EqualTo("No item remains in this battle inventory."));
            Assert.That(presenter.ChooseAbility(6801), Is.False);
            Assert.That(presenter.Message, Is.EqualTo(reservedHerb.Denied));

            Assert.That(session.CancelAction("A"), Is.True);
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6801).Denied, Is.Null,
                "Cancelling the reserving action must immediately restore item usability.");

            // 5. Inventory quantity/cap/depletion via session ChangeItem refreshes immediately without waiting for Synchronize.
            var changeItem = typeof(BattleSession).GetMethod("ChangeItem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            changeItem.Invoke(session, new object[] { 6201, -1, "B", "test consume" });
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6201).Count, Is.EqualTo(98));
            changeItem.Invoke(session, new object[] { 6201, 50, "B", "test cap at 99" });
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6201).Count, Is.EqualTo(99));
            changeItem.Invoke(session, new object[] { 6801, -1, "B", "test deplete" });
            Assert.That(presenter.Abilities().Any(row => row.Definition.Id == 6801), Is.False);
            Assert.That(presenter.ChooseAbility(6801), Is.False);
            Assert.That(presenter.Message, Is.EqualTo("No item remains in this battle inventory."));

            // 6. Status and resource changes invalidate Items and Magic immediately.
            var applyState = typeof(BattleSession).GetMethod("ApplyState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var actorsById = (System.Collections.IDictionary)typeof(BattleSession).GetField("_byId", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(session);
            object actorB = actorsById["B"];
            applyState.Invoke(session, new object[] { actorB, BattleState.Forbidden, false, 3, false, null, 0L, false });
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6201).Denied, Is.EqualTo("禁期间不能使用物品。"));
            Assert.That(presenter.ChooseAbility(6201), Is.False);
            applyState.Invoke(session, new object[] { actorB, BattleState.Forbidden, true, null, false, null, 0L, false });
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6201).Denied, Is.Null);

            presenter.Open(BattleHudPage.Magic);
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 301).Denied, Is.Null);
            var changeResource = typeof(BattleSession).GetMethod("ChangeResource", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            changeResource.Invoke(session, new object[] { actorB, 2, -40, null, 0L, "drain mp", false });
            BattleHudAbility lowMpSpell = presenter.Abilities().Single(row => row.Definition.Id == 301);
            Assert.That(lowMpSpell.Denied, Does.StartWith("Resource 2:"));
            Assert.That(presenter.ChooseAbility(301), Is.False);
            Assert.That(presenter.Message, Is.EqualTo(lowMpSpell.Denied));

            changeResource.Invoke(session, new object[] { actorB, 2, 40, null, 0L, "restore mp", false });
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 301).Denied, Is.Null);
            applyState.Invoke(session, new object[] { actorB, BattleState.Seal, false, 3, false, null, 0L, false });
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 301).Denied, Is.EqualTo("封期间不能施放仙术。"));
            applyState.Invoke(session, new object[] { actorB, BattleState.Seal, true, null, false, null, 0L, false });
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 301).Denied, Is.Null);

            // 7. Target availability loss (enemy turns invisible in PAL3 or flees) invalidates attack item immediately while recovery stays usable.
            presenter.Open(BattleHudPage.Items);
            presenter.SetCategory(1);
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6901).Denied, Is.Null);
            object enemyE = actorsById["E"];
            enemyE.GetType().GetField("Escaped").SetValue(enemyE, true);
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6901).Denied, Is.EqualTo("There is no legal target."));
            Assert.That(presenter.ChooseAbility(6901), Is.False);
            presenter.SetCategory(0);
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6201).Denied, Is.Null);
            enemyE.GetType().GetField("Escaped").SetValue(enemyE, false);
            presenter.SetCategory(1);
            Assert.That(presenter.Abilities().Single(row => row.Definition.Id == 6901).Denied, Is.Null);

            // 8. Selection and live submission succeed consistently for a usable item.
            Assert.That(presenter.ChooseAbility(6901), Is.True);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter.Submit(), Is.True);
            Assert.That(catalog.AbilityCalls, Is.GreaterThan(0));
        }

        [TestCase("PAL3", false)]
        [TestCase("PAL3A", false)]
        [TestCase("PAL3", true)]
        [TestCase("PAL3A", true)]
        public void CommandFormationAllowsAllyMagicWaitAndPreservesTheCast(string variant, bool bothReady)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants[0].Skills.Add(new BattleSkill { Id = 301, Level = 1, Mastered = true });
            var magic = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 301,
                IsMagic = true,
                SkillTypeId = 2,
                ElementMask = 1,
                Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 5) },
                ApplicableIdentities = new[] { 0 },
                Range = BattleTargetRange.OpponentSingle
            });
            BattleSession session = Session(scenario, new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = BattleSession.FullGauge - (bothReady ? 0 : 200)
            }, skills: new[] { magic });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            var presenter = new BattleHudPresenter();
            if (bothReady)
            {
                // Submission precedes the system thread's lineup-dependent combo check.
                Assert.That(session.WaitingActor, Is.EqualTo("B"));
                presenter.Synchronize(session);
                Assert.That(session.CanBeginFormation("B"), Is.Not.Null);
                Assert.That(presenter.FocusItems().Single(item => item.Id == "formation").Enabled, Is.False);
                session.Step();
            }
            else
            {
                for (int tick = 0; tick < 30 && session.WaitingActor != "B"; tick++)
                    session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("B"));
            int cast = Actor(session, "A").CastGauge;
            Assert.That(cast, bothReady ? Is.Zero : Is.InRange(1, BattleSession.FullCastGauge - 1));
            Assert.That(session.StageTasks.Any(task => task.Owner == "A"), Is.False);
            presenter.Synchronize(session);
            Assert.That(session.CanBeginFormation("B"), Is.Null);
            Assert.That(presenter.FocusItems().Single(item => item.Id == "formation").Enabled, Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "formation")), Is.True);
            Assert.That(session.SwapFormation("B", BattleSlot.Water), Is.True);
            Assert.That(session.EndFormation("B"), Is.True);
            Assert.That(Actor(session, "B").Gauge, Is.Zero);
            Assert.That(Actor(session, "A").CastGauge, Is.EqualTo(cast));
            Assert.That(Actor(session, "A").Slot, Is.EqualTo(BattleSlot.Fire));
            for (int tick = 0; tick < 220 && Actor(session, "A").CastGauge < BattleSession.FullCastGauge; tick++)
            {
                session.Step();
            }

            Assert.That(Actor(session, "A").CastGauge, Is.EqualTo(BattleSession.FullCastGauge));
            for (int tick = 0; tick < 100 && Actor(session, "A").CurrentAction != null; tick++)
            {
                session.Step();
            }

            Assert.That(Actor(session, "A").CurrentAction, Is.Null);
            Assert.That(Actor(session, "A").Mp, Is.EqualTo(95));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void CommandFormationFocusRecoversImmediatelyWhenAllyNumberStageTaskExpires(string variant)
        {
            BattleSession session = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge - 1,
                ["B"] = 0,
                ["E"] = BattleSession.FullGauge
            }, hurtTicks: 1);

            Assert.That(session.WaitingActor, Is.EqualTo("E"));
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "B")), Is.True);

            for (int tick = 0; tick < 40; tick++)
            {
                session.Step();
                if (session.WaitingActor == "A" &&
                    Actor(session, "E").CurrentAction == null &&
                    Actor(session, "B").Pose == BattlePose.Idle &&
                    session.StageTasks.Any(task => task.Owner == "B" && task.Kind is "resource number" or "miss number"))
                {
                    break;
                }
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(Actor(session, "E").CurrentAction, Is.Null);
            Assert.That(Actor(session, "B").Pose, Is.EqualTo(BattlePose.Idle));
            Assert.That(session.StageTasks.Any(task => task.Owner == "B" && task.Kind is "resource number" or "miss number"), Is.True);

            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            Assert.That(presenter.Controller, Is.EqualTo("A"));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(session.CanBeginFormation("A"), Is.EqualTo("我方角色仍有未结束的舞台任务。"));

            int eventsBefore = session.Events.Count;
            int inputsBefore = session.RecordedInputCount;
            BattleHudStateStamp stampWhileActive = session.CaptureHudStateStamp();

            IReadOnlyList<BattleHudFocus> blockedFocus = presenter.FocusItems();
            Assert.That(blockedFocus.Single(item => item.Id == "formation").Enabled, Is.False);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "formation")), Is.False);

            // Idle ticks while the number task is still active must not invalidate the cached focus list.
            for (int tick = 0; tick < 5; tick++)
            {
                session.Step();
                Assert.That(session.StageTasks.Any(task => task.Owner == "B" && task.Kind is "resource number" or "miss number"), Is.True);
                Assert.That(session.CaptureHudStateStamp(), Is.EqualTo(stampWhileActive));
                Assert.That(ReferenceEquals(presenter.FocusItems(), blockedFocus), Is.True);
            }

            bool expired = false;
            for (int tick = 0; tick < 200; tick++)
            {
                session.Step();
                if (session.StageTasks.All(task => task.Owner != "B"))
                {
                    expired = true;
                    break;
                }
            }

            Assert.That(expired, Is.True, "Ally number stage task must expire naturally via Step().");
            Assert.That(session.Events.Count, Is.EqualTo(eventsBefore), "Number task expiration should occur without unrelated battle events.");
            Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBefore), "Number task expiration should occur without unrelated inputs.");
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.CanBeginFormation("A"), Is.Null);
            Assert.That(session.CaptureHudStateStamp(), Is.Not.EqualTo(stampWhileActive));

            IReadOnlyList<BattleHudFocus> recoveredFocus = presenter.FocusItems();
            Assert.That(ReferenceEquals(recoveredFocus, blockedFocus), Is.False);
            Assert.That(recoveredFocus.Single(item => item.Id == "formation").Enabled, Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "formation")), Is.True);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Formation));
            Assert.That(session.ActiveFormationController, Is.EqualTo("A"));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void RepeatControlMatchesKeyboardRepeatGuardsAndClearsStaleCaptureOnControllerSwitch(string variant)
        {
            static void AdvanceUntilWaiting(BattleSession battle, string targetActor)
            {
                for (int tick = 0; tick < 2000 && battle.WaitingActor != targetActor; tick++)
                {
                    if (battle.WaitingActor is { } other && other != targetActor)
                    {
                        Assert.That(battle.Submit(other, BattleAction.Defend), Is.True,
                            $"Expected non-target waiting actor {other} to accept Defend while advancing to {targetActor}.");
                    }

                    battle.Step();
                }

                Assert.That(battle.WaitingActor, Is.EqualTo(targetActor));
            }

            // 1. Default focus and 8-direction command ring navigation remain unchanged, and
            //    no-history activation of "repeat" matches R (fallback to normal attack).
            var modal = new ModalEffects();
            BattleSession pointerSession = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = 0,
                ["E"] = 0
            }, modal: modal);
            BattleSession keyboardSession = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = 0,
                ["E"] = 0
            });

            var presenter = new BattleHudPresenter();
            presenter.Synchronize(pointerSession);
            Assert.That(presenter.Controller, Is.EqualTo("A"));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(presenter.FocusedId, Is.EqualTo("attack"), "Default focus on Commands must remain attack.");

            foreach (BattleHudDirection direction in Enum.GetValues(typeof(BattleHudDirection)))
            {
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: direction)), Is.True);
                Assert.That(presenter.FocusedId, Is.Not.EqualTo("repeat"),
                    $"Directional command ring navigation ({direction}) must not land on repeat.");
            }

            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Primary)), Is.True);
            Assert.That(presenter.FocusedId, Is.EqualTo("attack"));

            // Modal/cutscene suspends WaitingActor: repeat becomes disabled and rejects press/confirm.
            modal.BlocksBattleTime = true;
            presenter.Synchronize(pointerSession);
            Assert.That(presenter.FocusItems().Single(item => item.Id == "repeat").Enabled, Is.False);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "repeat", 1)), Is.False);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "repeat")), Is.False);
            modal.BlocksBattleTime = false;
            presenter.Synchronize(pointerSession);
            Assert.That(presenter.FocusItems().Single(item => item.Id == "repeat").Enabled, Is.True);

            // Unrelated pages must not expose "repeat".
            foreach (BattleHudPage page in new[] { BattleHudPage.Skills, BattleHudPage.Magic, BattleHudPage.Items, BattleHudPage.Ai, BattleHudPage.Protection })
            {
                presenter.Open(page);
                Assert.That(presenter.FocusItems().Any(item => item.Id == "repeat"), Is.False,
                    $"Repeat control must not appear on page {page}.");
                presenter.Back();
            }

            // Release outside or PointerCancel must never submit repeat.
            int inputsBeforeCancel = pointerSession.RecordedInputCount;
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "repeat", 2)), Is.True);
            Assert.That(pointerSession.RecordedInputCount, Is.EqualTo(inputsBeforeCancel), "PointerDown alone must not submit repeat.");
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "attack", 2)), Is.False);
            Assert.That(pointerSession.RecordedInputCount, Is.EqualTo(inputsBeforeCancel));

            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "repeat", 3)), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: 3)), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "repeat", 3)), Is.False);
            Assert.That(pointerSession.RecordedInputCount, Is.EqualTo(inputsBeforeCancel));

            // No-history tap on "repeat" uses the exact same fallback as keyboard Repeat (R).
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "repeat", 4)), Is.True);
            Assert.That(pointerSession.RecordedInputCount, Is.EqualTo(inputsBeforeCancel));
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "repeat", 4)), Is.True);

            var keyboardPresenter = new BattleHudPresenter();
            keyboardPresenter.Synchronize(keyboardSession);
            Assert.That(keyboardPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Repeat)), Is.True);

            BattleInput pointerFallbackRepeat = pointerSession.Inputs.Last(input => input.Kind == BattleInputKind.AiRepeat);
            BattleInput pointerFallbackCmd = pointerSession.Inputs.Last(input => input.Kind == BattleInputKind.Command);
            BattleInput keyFallbackRepeat = keyboardSession.Inputs.Last(input => input.Kind == BattleInputKind.AiRepeat);
            BattleInput keyFallbackCmd = keyboardSession.Inputs.Last(input => input.Kind == BattleInputKind.Command);
            Assert.That((pointerFallbackRepeat.Actor, pointerFallbackCmd.Actor, pointerFallbackCmd.Action, pointerFallbackCmd.Target),
                Is.EqualTo((keyFallbackRepeat.Actor, keyFallbackCmd.Actor, keyFallbackCmd.Action, keyFallbackCmd.Target)));
            Assert.That(pointerFallbackCmd.Action, Is.EqualTo(BattleAction.Attack));

            // 2. Repeating a previous non-attack action (Defend) matches keyboard Repeat (R).
            AdvanceUntilWaiting(pointerSession, "A");
            AdvanceUntilWaiting(keyboardSession, "A");
            Assert.That(pointerSession.Submit("A", BattleAction.Defend), Is.True);
            Assert.That(keyboardSession.Submit("A", BattleAction.Defend), Is.True);
            AdvanceUntilWaiting(pointerSession, "A");
            AdvanceUntilWaiting(keyboardSession, "A");

            presenter.Synchronize(pointerSession);
            keyboardPresenter.Synchronize(keyboardSession);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "repeat", 5)), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "repeat", 5)), Is.True);
            Assert.That(keyboardPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Repeat)), Is.True);

            BattleInput pointerDefendRepeat = pointerSession.Inputs.Last(input => input.Kind == BattleInputKind.Command);
            BattleInput keyDefendRepeat = keyboardSession.Inputs.Last(input => input.Kind == BattleInputKind.Command);
            Assert.That((pointerDefendRepeat.Actor, pointerDefendRepeat.Action), Is.EqualTo(("A", BattleAction.Defend)));
            Assert.That((pointerDefendRepeat.Actor, pointerDefendRepeat.Action), Is.EqualTo((keyDefendRepeat.Actor, keyDefendRepeat.Action)));

            // 3. Switching controller between PointerDown and PointerUp cannot submit stale or new actor action.
            BattleSession switchSession = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = BattleSession.FullGauge,
                ["B"] = BattleSession.FullGauge,
                ["E"] = 0
            });
            var switchPresenter = new BattleHudPresenter();
            switchPresenter.Synchronize(switchSession);
            Assert.That(switchPresenter.Controller, Is.EqualTo("A"));
            Assert.That(switchPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "repeat", 9)), Is.True);
            Assert.That(switchPresenter.CapturedPointerId, Is.EqualTo(9));

            Assert.That(switchSession.Submit("A", BattleAction.Defend), Is.True);
            Assert.That(switchSession.WaitingActor, Is.EqualTo("B"));
            int inputsAfterSwitch = switchSession.RecordedInputCount;

            // Even before Synchronize, releasing the old pointer must be rejected by WaitingActor guard.
            Assert.That(switchPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "repeat", 9)), Is.False);
            Assert.That(switchPresenter.CapturedPointerId, Is.Null);
            Assert.That(switchSession.RecordedInputCount, Is.EqualTo(inputsAfterSwitch));
            Assert.That(switchSession.WaitingActor, Is.EqualTo("B"));

            // Also verify with Synchronize occurring between PointerDown and PointerUp.
            switchPresenter.Synchronize(switchSession);
            Assert.That(switchPresenter.Controller, Is.EqualTo("B"));
            Assert.That(switchPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "repeat", 10)), Is.True);
            Assert.That(switchSession.Submit("B", BattleAction.Defend), Is.True);
            Assert.That(switchSession.WaitingActor, Is.Null);
            int inputsAfterB = switchSession.RecordedInputCount;
            switchPresenter.Synchronize(switchSession);
            Assert.That(switchPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "repeat", 10)), Is.False);
            Assert.That(switchSession.RecordedInputCount, Is.EqualTo(inputsAfterB));

            // 4. Enemy manual turn must never expose or accept the repeat control.
            BattleSession enemyTurnSession = Session(Scenario(variant), new Dictionary<string, int>
            {
                ["A"] = 0,
                ["B"] = 0,
                ["E"] = BattleSession.FullGauge
            });
            var enemyPresenter = new BattleHudPresenter();
            enemyPresenter.Synchronize(enemyTurnSession);
            Assert.That(enemyPresenter.Controller, Is.EqualTo("E"));
            Assert.That(enemyPresenter.FocusItems().Any(item => item.Id == "repeat"), Is.False);
            Assert.That(enemyPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "repeat", 11)), Is.False);
            Assert.That(enemyPresenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "repeat")), Is.False);
        }

        private sealed class FormAndSwordCatalog : IBattleCatalog, IBattleAbilityTimings, IBattlePal3AFormCatalog, IBattleMagicSwordTimings
        {
            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

            public AttackTiming Ability(string actor, BattleAbilityDefinition ability) => new(0, 5, new[] { 2 });

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => 0;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => actor switch
            {
                "A" => 0,
                "B" => 1,
                _ => 0
            };

            public int DamageDivisor(string actor) => 1;

            public BattlePhysicalAnimation FormChangeAnimation(string actorId, bool transformed) => new("form", 4, 2);

            public void ActivatePal3AForm(string actorId, BattlePal3AFormKind kind)
            {
            }

            public BattleMagicSwordStageProfile MagicSword(string actor, BattleAbilityDefinition ability) => new(-1, -1, 0, 0, 5);
        }

        private sealed class FastMemoryRules : IBattleRules
        {
            private readonly BattleBasicRules _original = new();

            public int InitialGauge(BattleParticipant actor, BattleEncounter encounter, BattleRandom random) =>
                actor.Side == BattleSide.Ally ? BattleSession.FullGauge : 0;

            public int GaugePerStep(BattleParticipant actor) => 20;

            public PhysicalHit Hit(BattleParticipant source, BattleParticipant target, bool guarding, BattleRandom random,
                bool targetAtHome = true, int damageDivisor = 1) =>
                _original.Hit(source, target, guarding, random, targetAtHome, damageDivisor);
        }

        private static BattleSession AbilityMemorySession(string variant, bool extraPrependedWaterSpell = false,
            bool upgradeSpell303Level = false, bool removeSkill402ForB = false, bool nangongStartsTransformed = false,
            int fiveSpiritElement = 0, int fiveSpiritForce = 0, bool enableMagicSword = false)
        {
            var scenario = new BattleScenario
            {
                Variant = variant,
                Scene = "memory",
                DataFingerprint = "memory",
                FiveSpiritElement = fiveSpiritElement,
                FiveSpiritForce = fiveSpiritForce
            };

            if (variant == "PAL3A")
            {
                scenario.Pal3A.NangongAbilitiesEnabled = true;
                scenario.Pal3A.NangongStartsTransformed = nangongStartsTransformed;
                scenario.Pal3A.SpiritWheel = new BattleSpiritWheel { Charges = new[] { 9, 9, 9, 9, 9 } };
            }

            BattleParticipant MakeAlly(string id, int actorId, BattleSlot slot, bool includePrependedWater, bool include402)
            {
                var participant = new BattleParticipant
                {
                    InstanceId = id,
                    ActorId = actorId,
                    Side = BattleSide.Ally,
                    Slot = slot,
                    Attributes = new[] { 1000, 100, 100, 30, 15, 5, 0, 0, 0, 0, 0, 0 },
                    Vitals = new[] { 1000, 100, 100 }
                };

                if (enableMagicSword && id == "A" && variant == "PAL3")
                {
                    participant.Equipment[0] = BattleMagicSwordRules.WeaponId;
                    participant.MagicSword = new BattleMagicSword { SkillId = 2224, Energy = 200f };
                }

                if (includePrependedWater)
                {
                    participant.Skills.Add(new BattleSkill { Id = 300, Level = 1, Mastered = true, NativeMagicGroup = 0, NativeMagicSlot = 0 });
                }

                participant.Skills.Add(new BattleSkill { Id = 301, Level = 1, Mastered = true, NativeMagicGroup = 0, NativeMagicSlot = includePrependedWater ? 1 : 0 });
                participant.Skills.Add(new BattleSkill { Id = 303, Level = upgradeSpell303Level ? 4 : 1, Mastered = true, NativeMagicGroup = 0, NativeMagicSlot = includePrependedWater ? 2 : 1 });
                participant.Skills.Add(new BattleSkill { Id = 302, Level = 1, Mastered = true, NativeMagicGroup = 1, NativeMagicSlot = 0 });
                participant.Skills.Add(new BattleSkill { Id = 304, Level = 1, Mastered = true, NativeMagicGroup = 1, NativeMagicSlot = 1 });
                participant.Skills.Add(new BattleSkill { Id = 305, Level = 1, Mastered = true, NativeMagicGroup = 1, NativeMagicSlot = 2 });
                participant.Skills.Add(new BattleSkill { Id = 401, Level = 1, Mastered = true });
                if (include402)
                {
                    participant.Skills.Add(new BattleSkill { Id = 402, Level = 1, Mastered = true });
                }

                participant.Skills.Add(new BattleSkill { Id = 403, Level = 1, Mastered = true });
                return participant;
            }

            scenario.Participants.Add(MakeAlly("A", 101, BattleSlot.Water, extraPrependedWaterSpell, include402: true));
            scenario.Participants.Add(MakeAlly("B", variant == "PAL3A" ? 102 : 104, BattleSlot.Fire, includePrependedWater: false, include402: !removeSkill402ForB));
            scenario.Participants.Add(new BattleParticipant
            {
                InstanceId = "E",
                ActorId = 701,
                Side = BattleSide.Enemy,
                Slot = BattleSlot.Water,
                Attributes = new[] { 5000, 100, 100, 10, 10, 1, 0, 0, 0, 0, 0, 0 },
                Vitals = new[] { 5000, 100, 100 }
            });

            scenario.Items.Add(new BattleItem { Id = 6201, Count = 5 });
            scenario.Items.Add(new BattleItem { Id = 6202, Count = 5 });
            scenario.Items.Add(new BattleItem { Id = 6203, Count = 1 });
            scenario.Items.Add(new BattleItem { Id = 6901, Count = 5 });
            scenario.Items.Add(new BattleItem { Id = 6902, Count = 5 });

            var skills = new List<BattleAbilityDefinition>
            {
                new(new BattleAbilityData { Id = 300, Name = "前置水术", IsMagic = true, ElementMask = 1, Range = BattleTargetRange.OpponentSingle, SkillTypeId = 2, ApplicableIdentities = new[] { 0, 1 }, Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 5) } }),
                new(new BattleAbilityData { Id = 301, Name = "水术一", IsMagic = true, ElementMask = 1, Range = BattleTargetRange.OpponentSingle, SkillTypeId = 2, ApplicableIdentities = new[] { 0, 1 }, Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 5) } }),
                new(new BattleAbilityData { Id = 303, Name = "水术二", IsMagic = true, ElementMask = 1, Range = BattleTargetRange.OpponentSingle, SkillTypeId = 2, ApplicableIdentities = new[] { 0, 1 }, Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 5) } }),
                new(new BattleAbilityData { Id = 302, Name = "火术一", IsMagic = true, ElementMask = 2, Range = BattleTargetRange.OpponentSingle, SkillTypeId = 2, ApplicableIdentities = new[] { 0, 1 }, Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 5) } }),
                new(new BattleAbilityData { Id = 304, Name = "火术二", IsMagic = true, ElementMask = 2, Range = BattleTargetRange.OpponentSingle, SkillTypeId = 2, ApplicableIdentities = new[] { 0, 1 }, Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 5) } }),
                new(new BattleAbilityData { Id = 305, Name = "高耗火术", IsMagic = true, ElementMask = 2, Range = BattleTargetRange.OpponentSingle, SkillTypeId = 2, ApplicableIdentities = new[] { 0, 1 }, Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 80) } }),
                new(new BattleAbilityData { Id = 401, Name = "特技一", Range = BattleTargetRange.OpponentSingle, SkillTypeId = 0, ApplicableIdentities = new[] { 0, 1 } }),
                new(new BattleAbilityData { Id = 402, Name = "特技二", Range = BattleTargetRange.OpponentSingle, SkillTypeId = 0, ApplicableIdentities = new[] { 0, 1 } }),
                new(new BattleAbilityData { Id = 403, Name = "特技三", Range = BattleTargetRange.OpponentSingle, SkillTypeId = 0, ApplicableIdentities = new[] { 0, 1 } }),
                new(new BattleAbilityData { Id = 2224, Name = "魔剑技", Range = BattleTargetRange.OpponentAll, SkillTypeId = 4, ApplicableIdentities = new[] { 0 } }),
                new(new BattleAbilityData { Id = 264, Name = "五灵轮水", Range = BattleTargetRange.None, SkillTypeId = 0, ApplicableIdentities = new[] { 0 } })
            };

            var items = new[]
            {
                new BattleAbilityDefinition(new BattleAbilityData { Id = 6201, Name = "止血草", IsItem = true, ItemType = 1, BattleUsable = true, Range = BattleTargetRange.OwnSingle, Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, 50) } }),
                new BattleAbilityDefinition(new BattleAbilityData { Id = 6202, Name = "金创药", IsItem = true, ItemType = 1, BattleUsable = true, Range = BattleTargetRange.OwnSingle, Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, 100) } }),
                new BattleAbilityDefinition(new BattleAbilityData { Id = 6203, Name = "最后丹", IsItem = true, ItemType = 1, BattleUsable = true, Range = BattleTargetRange.OwnSingle, Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, 200) } }),
                new BattleAbilityDefinition(new BattleAbilityData { Id = 6901, Name = "飞镖", IsItem = true, ItemType = 2, BattleUsable = true, Range = BattleTargetRange.OpponentSingle, Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, -20) } }),
                new BattleAbilityDefinition(new BattleAbilityData { Id = 6902, Name = "霹雳弹", IsItem = true, ItemType = 2, BattleUsable = true, Range = BattleTargetRange.OpponentSingle, Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, -40) } })
            };

            var definitions = new BattleDefinitions(variant, "memory", skills, items,
                scenario.Participants.Select(actor => new BattleActorDefinition(new BattleActorData
                {
                    InstanceId = actor.InstanceId,
                    Identity = actor.Side == BattleSide.Ally ? (actor.InstanceId == "A" ? 0 : 1) : -1,
                    NormalAttackMode = 924,
                    MagicSword = actor.MagicSword?.Capture(),
                    Equipment = actor.MagicSword == null ? Array.Empty<BattleEquipmentDefinition>() : new[]
                    {
                        new BattleEquipmentDefinition(new BattleEquipmentData { Id = BattleMagicSwordRules.WeaponId, Slot = 0 })
                    }
                })).ToArray());

            var session = new BattleSession(new BattleSetup(scenario), new FormAndSwordCatalog(),
                new FastMemoryRules(), definitions, effects: new ModalEffects());
            session.SetAutomatic(BattleSide.Ally, false);
            session.SetAutomatic(BattleSide.Enemy, false);
            session.Step();
            return session;
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void AbilityCursorMemoryRestoresItemsInBattleAndMagicSkillsAcrossBattlesWithFallbacks(string variant)
        {
            static void AdvanceTo(BattleSession session, BattleHudPresenter presenter, string actorId)
            {
                for (int tick = 0; tick < 3000; tick++)
                {
                    presenter.Synchronize(session);
                    if (session.WaitingActor == actorId && presenter.Controller == actorId)
                    {
                        return;
                    }

                    if (session.WaitingActor is { } other && other != actorId)
                    {
                        Assert.That(session.Submit(other, BattleAction.Defend), Is.True);
                    }

                    session.Step();
                }

                presenter.Synchronize(session);
                Assert.That(session.WaitingActor, Is.EqualTo(actorId));
                Assert.That(presenter.Controller, Is.EqualTo(actorId));
            }

            BattleSession battle1 = AbilityMemorySession(variant);
            var presenter1 = new BattleHudPresenter();
            presenter1.Synchronize(battle1);
            Assert.That(presenter1.Controller, Is.EqualTo("A"));

            // 1. Deliberate keyboard focus + cancel/back persists; passive hover and cancelled pointer press do not overwrite.
            presenter1.Open(BattleHudPage.Magic);
            presenter1.SetCategory(1);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:302"));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:304"));
            int revBeforeHover = presenter1.MenuViewRevision;
            Assert.That(presenter1.SetFocus("ability:302"), Is.True, "Passive hover focus updates current focus.");
            Assert.That(presenter1.MenuViewRevision, Is.EqualTo(revBeforeHover), "Passive hover must not trigger view scroll reset.");
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "ability:302", 11)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: 11)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Back)), Is.True);
            Assert.That(presenter1.Page, Is.EqualTo(BattleHudPage.Commands));

            int revBeforeReopen = presenter1.MenuViewRevision;
            presenter1.Open(BattleHudPage.Magic);
            Assert.That(presenter1.MenuViewRevision, Is.GreaterThan(revBeforeReopen));
            Assert.That(presenter1.Category, Is.EqualTo(1));
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:304"),
                "Deliberate navigation memory must survive Back and ignore passive hover or cancelled presses.");

            // 2. Touch/pointer activate without prior FocusNavigation remembers the activated spell ID per category.
            presenter1.SetCategory(0);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:301"));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "ability:303", 12)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "ability:303", 12)), Is.True);
            Assert.That(presenter1.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Back)), Is.True);
            Assert.That(presenter1.Page, Is.EqualTo(BattleHudPage.Magic));
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:303"));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Back)), Is.True);
            presenter1.Open(BattleHudPage.Magic);
            Assert.That(presenter1.Category, Is.EqualTo(0));
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:303"));
            presenter1.SetCategory(1);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:304"), "Switching categories restores each category's own remembered row.");
            presenter1.SetCategory(0);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:303"));
            presenter1.Back();

            // 3. Skills cursor memory + defending hands off cleanly to B without overwriting list memory.
            presenter1.Open(BattleHudPage.Skills);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "ability:402", 13)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "ability:402", 13)), Is.True);
            Assert.That(presenter1.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Back)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:402"));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Back)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "defend")), Is.True);

            // 4. Actor switch: B has completely independent category and row memory from A.
            Assert.That(presenter1.Controller, Is.EqualTo("B"));
            presenter1.Open(BattleHudPage.Magic);
            Assert.That(presenter1.Category, Is.EqualTo(0));
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:301"));
            presenter1.SetCategory(1);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "ability:304", 14)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "ability:304", 14)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Back)), Is.True);
            presenter1.Back();

            presenter1.Open(BattleHudPage.Skills);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:402"));
            presenter1.Back();

            // 5. Return to A: direct command did not overwrite Skills or Magic; test Items in-battle memory and depletion fallback.
            AdvanceTo(battle1, presenter1, "A");
            presenter1.Open(BattleHudPage.Skills);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:402"), "Direct sword/wheel command must not overwrite Skills row memory.");
            presenter1.Back();
            presenter1.Open(BattleHudPage.Magic);
            Assert.That(presenter1.Category, Is.EqualTo(0));
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:303"), "Direct sword/wheel command must not overwrite Magic row memory.");
            presenter1.Back();

            presenter1.Open(BattleHudPage.Items);
            presenter1.SetCategory(1);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "ability:6902", 15)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "ability:6902", 15)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Back)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:6902"));
            presenter1.Back();

            presenter1.Open(BattleHudPage.Items);
            Assert.That(presenter1.Category, Is.EqualTo(1));
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:6902"), "In-battle Items open must restore last item category and row.");

            // Consume count-1 item 6203 in Recovery (Category 0) -> next turn falls back safely when depleted.
            presenter1.SetCategory(0);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "ability:6203", 16)), Is.True);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "ability:6203", 16)), Is.True);
            Assert.That(presenter1.SelectTarget("A"), Is.True);
            AdvanceTo(battle1, presenter1, "A");
            presenter1.Open(BattleHudPage.Items);
            Assert.That(presenter1.Category, Is.EqualTo(0));
            Assert.That(presenter1.Abilities().Any(row => row.Definition.Id == 6203), Is.False, "Consumed count-1 item must leave the list.");
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:6201"), "Depleted remembered item must fall back safely to the first enabled row.");
            presenter1.SetCategory(1);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:6902"), "Other item categories retain their own in-battle remembered row.");
            presenter1.Back();

            // 6. Disabled-but-present spell stays highlighted when MP is insufficient.
            presenter1.Open(BattleHudPage.Magic);
            presenter1.SetCategory(1);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:305"));
            presenter1.Back();

            var changeResource = typeof(BattleSession).GetMethod("ChangeResource", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var byId = (System.Collections.IDictionary)typeof(BattleSession).GetField("_byId", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(battle1);
            changeResource.Invoke(battle1, new object[] { byId["A"], 2, -90, null, 0L, "drain mp", false });

            presenter1.Open(BattleHudPage.Magic);
            Assert.That(presenter1.Category, Is.EqualTo(1));
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:305"), "Insufficient-MP spell must stay highlighted when still present in list.");
            Assert.That(presenter1.FocusItems().Single(item => item.Id == "ability:305").Enabled, Is.False);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm)), Is.False, "Disabled remembered spell must not cast on Confirm.");
            Assert.That(presenter1.Page, Is.EqualTo(BattleHudPage.Magic));

            // Keep Water as A's last active magic category before cross-battle capture.
            presenter1.SetCategory(0);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:303"));
            presenter1.Back();

            // 7. Cross-battle handoff: Magic categories + Magic/Skill rows carry over (even with shifted index & upgraded level); Items do NOT.
            BattleHudMenuMemory captured = presenter1.CaptureMenuMemory();
            Assert.That(captured.AbilityRows.Keys.Any(key => key.Page == BattleHudPage.Items), Is.False,
                "Cross-battle menu memory must never persist item rows.");

            BattleSession battle2 = AbilityMemorySession(variant, extraPrependedWaterSpell: true, upgradeSpell303Level: true, removeSkill402ForB: true);
            var presenter2 = new BattleHudPresenter();
            presenter2.Synchronize(battle2);
            presenter2.RestoreMenuMemory(captured);

            presenter2.Open(BattleHudPage.Magic);
            Assert.That(presenter2.Category, Is.EqualTo(0));
            IReadOnlyList<BattleHudAbility> waterInBattle2 = presenter2.Abilities();
            Assert.That(waterInBattle2[2].Definition.Id, Is.EqualTo(303), "Spell 303 shifted from row 1 to row 2 after learning a new spell.");
            Assert.That(waterInBattle2[2].Level, Is.EqualTo(4));
            Assert.That(presenter2.FocusedId, Is.EqualTo("ability:303"),
                "Ability-ID memory must restore the shifted and upgraded spell rather than stale row index.");
            presenter2.SetCategory(1);
            Assert.That(presenter2.FocusedId, Is.EqualTo("ability:305"));
            presenter2.Back();

            presenter2.Open(BattleHudPage.Skills);
            Assert.That(presenter2.FocusedId, Is.EqualTo("ability:402"));
            presenter2.Back();

            presenter2.Open(BattleHudPage.Items);
            Assert.That(presenter2.Category, Is.EqualTo(0), "New battle must reset Items category.");
            Assert.That(presenter2.FocusedId, Is.EqualTo("ability:6201"), "New battle must not carry over previous battle's Items row.");
            presenter2.Back();

            // Verify B across battles: Magic restores 304, removed skill 402 falls back safely to 401.
            AdvanceTo(battle2, presenter2, "B");
            presenter2.Open(BattleHudPage.Magic);
            Assert.That(presenter2.Category, Is.EqualTo(1));
            Assert.That(presenter2.FocusedId, Is.EqualTo("ability:304"));
            presenter2.Back();
            presenter2.Open(BattleHudPage.Skills);
            Assert.That(presenter2.FocusedId, Is.EqualTo("ability:401"), "Removed skill must fall back safely to first enabled skill.");
            presenter2.Back();

            // Mutating presenter2 must not mutate the captured snapshot; null restore clears all memory.
            presenter2.Open(BattleHudPage.Magic);
            presenter2.SetCategory(0);
            Assert.That(captured.MagicCategories["B"], Is.EqualTo(1));
            presenter2.RestoreMenuMemory(null);
            presenter2.Open(BattleHudPage.Magic);
            Assert.That(presenter2.Category, Is.EqualTo(0));
            Assert.That(presenter2.FocusedId, Is.EqualTo("ability:301"));
        }

        [Test]
        public void SealedMagicCategoryGateRedirectsAndRestoresTargetCategoryRowInPal3A()
        {
            BattleSession battle = AbilityMemorySession("PAL3A", fiveSpiritElement: 0, fiveSpiritForce: 0);
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(battle);

            // Remember Water -> 303 and Fire -> 304, ending with Water (0) as active magic tab.
            presenter.Open(BattleHudPage.Magic);
            presenter.SetCategory(1);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter.FocusedId, Is.EqualTo("ability:304"));
            presenter.SetCategory(0);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter.FocusedId, Is.EqualTo("ability:303"));
            presenter.Back();

            BattleHudMenuMemory memory = presenter.CaptureMenuMemory();

            // Enter a PAL3A battle where enemy Water five-spirit field seals category 0 (Water) -> redirects to category 1 (Fire).
            BattleSession sealedBattle = AbilityMemorySession("PAL3A", fiveSpiritElement: 1, fiveSpiritForce: 2);
            var sealedPresenter = new BattleHudPresenter();
            sealedPresenter.Synchronize(sealedBattle);
            sealedPresenter.RestoreMenuMemory(memory);
            int inputsBefore = sealedBattle.RecordedInputCount;

            sealedPresenter.Open(BattleHudPage.Magic);
            Assert.That(sealedPresenter.Category, Is.EqualTo(1), "Enemy Water field must redirect sealed Water tab to Fire.");
            Assert.That(sealedPresenter.FocusedId, Is.EqualTo("ability:304"),
                "Ability focus restoration must run after RefreshMagicCategoryGate settles the redirected category.");
            Assert.That(sealedBattle.RecordedInputCount, Is.EqualTo(inputsBefore),
                "Opening a gated magic list must not record spurious field-denial inputs.");

            // Also verify Back() from Targets when the field seals the return category mid-target selection.
            BattleSession dynamicBattle = AbilityMemorySession("PAL3A", fiveSpiritElement: 0, fiveSpiritForce: 0);
            var dynamicPresenter = new BattleHudPresenter();
            dynamicPresenter.Synchronize(dynamicBattle);
            dynamicPresenter.RestoreMenuMemory(memory);
            dynamicPresenter.Open(BattleHudPage.Magic);
            Assert.That(dynamicPresenter.Category, Is.EqualTo(0));
            Assert.That(dynamicPresenter.ChooseAbility(303), Is.True);
            Assert.That(dynamicPresenter.Page, Is.EqualTo(BattleHudPage.Targets));

            typeof(BattleSession).GetField("_fiveSpiritElement", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(dynamicBattle, 1);
            typeof(BattleSession).GetField("_fiveSpiritForce", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(dynamicBattle, 2);

            dynamicPresenter.Back();
            Assert.That(dynamicPresenter.Page, Is.EqualTo(BattleHudPage.Magic));
            Assert.That(dynamicPresenter.Category, Is.EqualTo(1));
            Assert.That(dynamicPresenter.FocusedId, Is.EqualTo("ability:304"),
                "Back from Targets into a newly sealed category must restore the redirected category's remembered spell.");

            // Unsealing Water later still preserves Water's remembered spell 303.
            typeof(BattleSession).GetField("_fiveSpiritForce", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(dynamicBattle, 0);
            dynamicPresenter.Back();
            dynamicPresenter.Open(BattleHudPage.Magic);
            dynamicPresenter.SetCategory(0);
            Assert.That(dynamicPresenter.FocusedId, Is.EqualTo("ability:303"));
        }

        [Test]
        public void TransformedPal3AFormDoesNotOverwriteHumanMenuMemoryAcrossTurnsAndBattles()
        {
            BattleSession battle1 = AbilityMemorySession("PAL3A");
            var presenter1 = new BattleHudPresenter();
            presenter1.Synchronize(battle1);

            presenter1.Open(BattleHudPage.Magic);
            presenter1.SetCategory(1);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:304"));
            presenter1.Back();

            presenter1.Open(BattleHudPage.Skills);
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:402"));
            presenter1.Back();

            // Direct transform command from main Commands page must not clobber Skills or Magic cursor memory.
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, "transform")), Is.True);
            BattleHudMenuMemory afterTransform = presenter1.CaptureMenuMemory();

            // Battle 2 starts with Nangong already transformed (Skills/Magic blocked); exiting still preserves memory for Battle 3.
            BattleSession transformedBattle = AbilityMemorySession("PAL3A", nangongStartsTransformed: true);
            var presenter2 = new BattleHudPresenter();
            presenter2.Synchronize(transformedBattle);
            presenter2.RestoreMenuMemory(afterTransform);
            Assert.That(transformedBattle.IsPal3ATransformed("A"), Is.True);
            Assert.That(presenter2.FocusItems().Single(item => item.Id == "magic").Enabled, Is.False);
            Assert.That(presenter2.FocusItems().Single(item => item.Id == "skills").Enabled, Is.False);
            BattleHudMenuMemory afterTransformedBattle = presenter2.CaptureMenuMemory();

            BattleSession battle3 = AbilityMemorySession("PAL3A");
            var presenter3 = new BattleHudPresenter();
            presenter3.Synchronize(battle3);
            presenter3.RestoreMenuMemory(afterTransformedBattle);
            presenter3.Open(BattleHudPage.Magic);
            Assert.That(presenter3.Category, Is.EqualTo(1));
            Assert.That(presenter3.FocusedId, Is.EqualTo("ability:304"));
            presenter3.Back();
            presenter3.Open(BattleHudPage.Skills);
            Assert.That(presenter3.FocusedId, Is.EqualTo("ability:402"));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void DirectSwordAndElementWheelCommandsDoNotOverwriteListCursorMemory(string variant)
        {
            BattleSession battle = AbilityMemorySession(variant, enableMagicSword: variant == "PAL3");
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(battle);

            presenter.Open(BattleHudPage.Magic);
            presenter.SetCategory(1);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter.FocusedId, Is.EqualTo("ability:304"));
            presenter.Back();

            presenter.Open(BattleHudPage.Skills);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down)), Is.True);
            Assert.That(presenter.FocusedId, Is.EqualTo("ability:402"));
            presenter.Back();

            string directControl = variant == "PAL3" ? "sword" : "wheel:264";
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm, directControl)), Is.True,
                $"Expected direct control '{directControl}' to submit cleanly in {variant}.");

            BattleHudMenuMemory memory = presenter.CaptureMenuMemory();
            Assert.That(memory.MagicCategories["A"], Is.EqualTo(1));
            Assert.That(memory.AbilityRows[new BattleHudAbilityMemoryKey("A", BattleHudPage.Magic, 1)], Is.EqualTo(304));
            Assert.That(memory.AbilityRows[new BattleHudAbilityMemoryKey("A", BattleHudPage.Skills, 0)], Is.EqualTo(402));

            var restored = new BattleHudPresenter();
            restored.Synchronize(AbilityMemorySession(variant));
            restored.RestoreMenuMemory(memory);
            restored.Open(BattleHudPage.Magic);
            Assert.That(restored.Category, Is.EqualTo(1));
            Assert.That(restored.FocusedId, Is.EqualTo("ability:304"));
            restored.Back();
            restored.Open(BattleHudPage.Skills);
            Assert.That(restored.FocusedId, Is.EqualTo("ability:402"));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void CycleSectionRemembersSkillsCursorAcrossBackReopenAndNextBattleWhilePreservingCommandAndTargetCycling(string variant)
        {
            BattleSession battle1 = AbilityMemorySession(variant);
            var presenter1 = new BattleHudPresenter();
            presenter1.Synchronize(battle1);
            Assert.That(presenter1.Controller, Is.EqualTo("A"));

            // 1. Commands cycling still advances/rewinds enabled commands without mutating list memory.
            Assert.That(presenter1.Page, Is.EqualTo(BattleHudPage.Commands));
            string initialCommand = presenter1.FocusedId;
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.CycleNext)), Is.True);
            string nextCommand = presenter1.FocusedId;
            Assert.That(nextCommand, Is.Not.EqualTo(initialCommand));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.CyclePrevious)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo(initialCommand));
            Assert.That(presenter1.CaptureMenuMemory().AbilityRows, Is.Empty);

            // 2. Skills CycleNext/CyclePrevious (Tab / Gamepad LB/RB) records deliberate cursor memory across Back/reopen.
            presenter1.Open(BattleHudPage.Skills);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:401"));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.CycleNext)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:402"));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.CycleNext)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:403"));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.CyclePrevious)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:402"));
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.Back)), Is.True);
            Assert.That(presenter1.Page, Is.EqualTo(BattleHudPage.Commands));

            presenter1.Open(BattleHudPage.Skills);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:402"),
                "CycleSection on Skills must remember the last cycled ability across Back and reopen.");

            // Cycle forward once more to 403 and verify cross-battle memory handoff.
            Assert.That(presenter1.Handle(new BattleHudIntent(BattleHudIntentKind.CycleNext)), Is.True);
            Assert.That(presenter1.FocusedId, Is.EqualTo("ability:403"));
            presenter1.Back();

            BattleHudMenuMemory memory = presenter1.CaptureMenuMemory();
            Assert.That(memory.AbilityRows[new BattleHudAbilityMemoryKey("A", BattleHudPage.Skills, 0)], Is.EqualTo(403));

            BattleSession battle2 = AbilityMemorySession(variant);
            var presenter2 = new BattleHudPresenter();
            presenter2.Synchronize(battle2);
            presenter2.RestoreMenuMemory(memory);
            presenter2.Open(BattleHudPage.Skills);
            Assert.That(presenter2.FocusedId, Is.EqualTo("ability:403"),
                "Skills row chosen via CycleSection must restore across battles.");
            presenter2.Back();

            // 3. Target cycling still updates both FocusedId and Target without clobbering Skills memory.
            presenter2.Open(BattleHudPage.Items);
            Assert.That(presenter2.ChooseAbility(6201), Is.True);
            Assert.That(presenter2.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter2.Targets.Count, Is.EqualTo(2));
            string firstTarget = presenter2.Target;
            Assert.That(presenter2.FocusedId, Is.EqualTo("target:" + firstTarget));

            Assert.That(presenter2.Handle(new BattleHudIntent(BattleHudIntentKind.CycleNext)), Is.True);
            string secondTarget = presenter2.Target;
            Assert.That(secondTarget, Is.Not.EqualTo(firstTarget));
            Assert.That(presenter2.FocusedId, Is.EqualTo("target:" + secondTarget));

            Assert.That(presenter2.Handle(new BattleHudIntent(BattleHudIntentKind.CyclePrevious)), Is.True);
            Assert.That(presenter2.Target, Is.EqualTo(firstTarget));
            Assert.That(presenter2.FocusedId, Is.EqualTo("target:" + firstTarget));

            presenter2.Back();
            presenter2.Back();
            presenter2.Open(BattleHudPage.Skills);
            Assert.That(presenter2.FocusedId, Is.EqualTo("ability:403"),
                "Target cycling must not overwrite remembered Skills cursor.");
        }
    }
}
