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
        private sealed class Catalog : IBattleCatalog, IBattleStageGeometry
        {
            private readonly Dictionary<string, BattleParticipant> _actors;
            private readonly int _hurtTicks;

            public Catalog(BattleScenario scenario, int hurtTicks = 0)
            {
                _actors = scenario.Participants.ToDictionary(actor => actor.InstanceId);
                _hurtTicks = hurtTicks;
            }

            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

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
            int hurtTicks = 0, ModalEffects modal = null)
        {
            var setup = new BattleSetup(scenario);
            var catalog = new Catalog(scenario, hurtTicks);
            var definitions = new BattleDefinitions(scenario.Variant, scenario.DataFingerprint,
                Array.Empty<BattleAbilityDefinition>(), Array.Empty<BattleAbilityDefinition>(),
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
        public void HurtDuringTargetPressClearsCaptureWhileRetainingPendingPageAndRecoversForNewFinger(string variant, string cleanup)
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

            // Advance until the enemy hit puts A into hurt while A remains PendingInputActor.
            for (int tick = 0; tick < 200 && session.WaitingActor == "A"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.Not.EqualTo("A"));
            Assert.That(session.PendingInputActor, Is.EqualTo("A"));

            int commandsBefore = session.Inputs.Count(input => input.Kind == BattleInputKind.Command && input.Actor == "A");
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
            Assert.That(session.Inputs.Count(input => input.Kind == BattleInputKind.Command && input.Actor == "A"), Is.EqualTo(commandsBefore));

            for (int tick = 0; tick < 200 && session.WaitingActor != "A"; tick++)
            {
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            presenter.Synchronize(session);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter.Target, Is.EqualTo("E"));
            Assert.That(presenter.CapturedPointerId, Is.Null);

            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerDown, "target:E", 2)), Is.True);
            Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerUp, "target:E", 2)), Is.True);
            Assert.That(session.Inputs.Count(input => input.Kind == BattleInputKind.Command && input.Actor == "A"), Is.EqualTo(commandsBefore + 1));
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
    }
}
