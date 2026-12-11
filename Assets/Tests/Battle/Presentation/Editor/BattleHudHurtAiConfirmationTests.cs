// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;

    public sealed class BattleHudHurtAiConfirmationTests
    {
        private sealed class Catalog : IBattleCatalog
        {
            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => 0;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => 0;

            public int DamageDivisor(string actor) => 1;
        }

        private sealed class Rules : IBattleRules
        {
            private readonly BattleBasicRules _native = new();

            public int InitialGauge(BattleParticipant actor, BattleEncounter encounter, BattleRandom random) =>
                actor.Side == BattleSide.Ally ? BattleSession.FullGauge : 0;

            public int GaugePerStep(BattleParticipant actor) => _native.GaugePerStep(actor);

            public PhysicalHit Hit(BattleParticipant source, BattleParticipant target, bool guarding, BattleRandom random,
                bool targetAtHome = true, int damageDivisor = 1) => _native.Hit(source, target, guarding, random, targetAtHome, damageDivisor);
        }

        private static BattleSession Create(string variant)
        {
            var scenario = new BattleScenario { Variant = variant, Scene = "portable", DataFingerprint = "fixture", Encounter = BattleEncounter.AllyAmbush };
            foreach (string id in new[] { "A", "E" })
                scenario.Participants.Add(new BattleParticipant
                {
                    InstanceId = id,
                    ActorId = id == "A" ? 101 : 701,
                    Side = id == "A" ? BattleSide.Ally : BattleSide.Enemy,
                    Slot = BattleSlot.Water,
                    Attributes = new[] { 500, 100, 100, 60, 10, 3, 0, 0, 0, 0, 0, 0 },
                    Vitals = new[] { 500, 100, 100 },
                });
            var definitions = new BattleDefinitions(variant, scenario.DataFingerprint,
                Array.Empty<BattleAbilityDefinition>(), Array.Empty<BattleAbilityDefinition>(),
                scenario.Participants.Select(x => new BattleActorDefinition(new BattleActorData { InstanceId = x.InstanceId, Identity = x.Side == BattleSide.Ally ? 0 : -1 })));
            return new BattleSession(new BattleSetup(scenario), new Catalog(), new Rules(), definitions);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void PresenterCanConfirmItsChangedAiDraftWhileTheActiveControllerIsHurt(string variant)
        {
            var session = Create(variant);
            session.SetAiProfile("A", 0);
            session.Step();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object actor = ((IDictionary)typeof(BattleSession).GetField("_byId", flags).GetValue(session))["A"];
            typeof(BattleSession).GetMethod("PushBodyBlock", flags).Invoke(session, new[] { actor, (object)false });
            actor.GetType().GetField("HurtUntil").SetValue(actor, checked((int)session.SimulationTick + 30));
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.Actors.Single(x => x.Id == "A").Pose, Is.EqualTo(BattlePose.Hurt));
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            presenter.Open(BattleHudPage.Ai);
            Assert.That(presenter.ToggleAiDraft(5), Is.True);
            Assert.That(presenter.CommitAiDraft(), Is.True);
            Assert.That(session.GetAiProfile("A"), Is.EqualTo(33));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Commands));
        }
    }
}
