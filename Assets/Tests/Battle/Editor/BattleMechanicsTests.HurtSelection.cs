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
    using NUnit.Framework;

    public sealed partial class BattleMechanicsTests
    {
        private static object HurtSelectionActor(BattleSession session, string id) =>
            ((IDictionary)typeof(BattleSession).GetField("_byId", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session))[id];

        private static void StartSelectionHurt(BattleSession session, int duration = 8)
        {
            object actor = HurtSelectionActor(session, "A");
            typeof(BattleSession).GetMethod("PushBodyBlock", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(session, new[] { actor, (object)false });
            actor.GetType().GetField("HurtUntil").SetValue(actor, checked((int)session.SimulationTick + duration));
        }

        private static void ChangeSelectionState(BattleSession session, string id, BattleState state)
        {
            typeof(BattleSession).GetMethod("ApplyState", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(session, new object[] { HurtSelectionActor(session, id), state, false, null, false, null, 0L, false });
        }

        [TestCase("PAL3", BattleAction.Attack)]
        [TestCase("PAL3A", BattleAction.Attack)]
        [TestCase("PAL3", BattleAction.Skill)]
        [TestCase("PAL3A", BattleAction.Skill)]
        [TestCase("PAL3", BattleAction.Item)]
        [TestCase("PAL3A", BattleAction.Item)]
        [TestCase("PAL3", BattleAction.Defend)]
        [TestCase("PAL3A", BattleAction.Defend)]
        public void ActiveHurtAcceptsOneCommandButWaitsForBodyBeforeExecutionAndPayment(string variant, BattleAction action)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants[0].Vitals[0] = 300;
            Learn(scenario.Participants[0], 301);
            scenario.Items.Add(new BattleItem { Id = 6201, Count = 1 });
            BattleSession session = Session(scenario, new[] { Magic(), Item() });
            session.Step(); // Native control has been acquired while the body was idle.
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            StartSelectionHurt(session);
            long hurtTick = session.SimulationTick;
            var command = new BattleCommand("A", action, action == BattleAction.Item ? "A" : action == BattleAction.Defend ? null : "E",
                action == BattleAction.Skill ? 301 : action == BattleAction.Item ? 6201 : 0);

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.CanSubmit(command), Is.Null);
            Assert.That(session.Submit(command), Is.True);
            Assert.That(session.Submit(command), Is.False, "An accepted command owns this turn exactly once.");
            Steps(session, 7);
            Assert.That(session.SimulationTick, Is.EqualTo(hurtTick + 7), "Manual input pauses ATB, not the body clock.");
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
            Assert.That(Actor(session, "A").Mp, Is.EqualTo(100));
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(1));
            Assert.That(session.Events.Any(entry => entry.Kind is BattleEventKind.Hit or BattleEventKind.ItemChanged), Is.False);

            Steps(session, 15);
            Assert.That(Actor(session, "A").Mp, Is.EqualTo(action == BattleAction.Skill ? 90 : 100));
            Assert.That(session.Inventory.Sum(item => item.Count), Is.EqualTo(action == BattleAction.Item ? 0 : 1));
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.Command && entry.Source == "A"), Is.EqualTo(1));
            Assert.That(Actor(session, "A").CurrentAction, Is.Null);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void LowProficiencyMagicChargesDuringHurtWithoutTakingItsBodyOrPayingCost(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            Learn(scenario.Participants[0], 301, level: 1);
            BattleSession session = Session(scenario, new[] { Magic() });
            session.Step();
            StartSelectionHurt(session, duration: 30);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            Steps(session, 5);
            Assert.That(Actor(session, "A").CastGauge, Is.GreaterThan(0), "Retail MagicWait starts its auxiliary gauge during ordinary hurt.");
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
            Assert.That(Actor(session, "A").Mp, Is.EqualTo(100));
            Steps(session, 25);
            Assert.That(Actor(session, "A").CastGauge, Is.GreaterThan(0));
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Casting));
            Assert.That(Actor(session, "A").Mp, Is.EqualTo(100));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void FirstManualControlStillWaitsForHurtBodyToBecomeIdle(string variant)
        {
            BattleSession session = Session(Scenario(variant), Array.Empty<BattleAbilityData>());
            StartSelectionHurt(session);
            Assert.That(session.WaitingActor, Is.Null);
            Assert.That(session.CanSubmit("A", BattleAction.Defend), Is.Not.Null);
            Steps(session, 7);
            Assert.That(session.WaitingActor, Is.Null);
            session.Step();
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
        }

        [TestCase("PAL3", BattleState.Sleep)]
        [TestCase("PAL3A", BattleState.Sleep)]
        [TestCase("PAL3", BattleState.Paralysis)]
        [TestCase("PAL3A", BattleState.Paralysis)]
        [TestCase("PAL3", BattleState.Forbidden)]
        [TestCase("PAL3A", BattleState.Forbidden)]
        public void StatusAfterHurtSelectionInvalidatesItemBeforeInventoryPayment(string variant, BattleState state)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Items.Add(new BattleItem { Id = 6201, Count = 1 });
            BattleSession session = Session(scenario, new[] { Item() });
            session.Step();
            StartSelectionHurt(session);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "A", 6201)), Is.True);
            ChangeSelectionState(session, "A", state);
            Steps(session, 15);
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(1));
            Assert.That(session.Events.Any(entry => entry.Kind == BattleEventKind.ItemChanged), Is.False);
            Assert.That(Actor(session, "A").CurrentAction, Is.Null);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void HurtSelectedItemWithDeadTargetCancelsBeforeInventoryPayment(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.Add(Participant("B", BattleSide.Ally, BattleSlot.Fire, 100));
            scenario.Items.Add(new BattleItem { Id = 6201, Count = 1 });
            BattleSession session = Session(scenario, new[] { Item() });
            session.Step();
            StartSelectionHurt(session);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "B", 6201)), Is.True);
            ChangeSelectionState(session, "B", BattleState.Death);
            Steps(session, 15);
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(1));
            Assert.That(session.Events.Any(entry => entry.Kind == BattleEventKind.ItemChanged), Is.False);
            Assert.That(Actor(session, "A").CurrentAction, Is.Null);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void DeathResurrectionDoesNotPayForAnEndedHurtSelectedItem(string variant)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.Add(Participant("B", BattleSide.Ally, BattleSlot.Fire, 100));
            scenario.Items.Add(new BattleItem { Id = 6201, Count = 1 });
            BattleSession session = Session(scenario, new[] { Item() });
            session.Step();
            StartSelectionHurt(session, 50);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "B", 6201)), Is.True);
            ChangeSelectionState(session, "A", BattleState.Death);
            session.Step();
            object actor = HurtSelectionActor(session, "A");
            typeof(BattleSession).GetMethod("ApplyState", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(session, new object[] { actor, BattleState.Death, true, null, false, null, 0L, false });
            typeof(BattleSession).GetMethod("ChangeHp", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(session, new object[] { actor, 100, null, 0L, "revival recovery", false, false, false });
            Assert.That(Actor(session, "A").Gauge, Is.EqualTo(BattleSession.FullGauge * 2 / 3));
            Steps(session, 80);
            Assert.That(session.Inventory.Sum(item => item.Count), Is.EqualTo(1));
            Assert.That(Actor(session, "A").Gauge, Is.EqualTo(BattleSession.FullGauge * 2 / 3));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void NegativeHpInterruptsAHurtSelectedFleeLikeExistingFleeWait(string variant)
        {
            BattleSession session = Session(Scenario(variant), Array.Empty<BattleAbilityData>());
            session.Step();
            StartSelectionHurt(session, 50);
            Assert.That(session.Submit("A", BattleAction.Flee), Is.True);
            session.Step(); // A complete system pass has elapsed after the accepted request.
            object actor = HurtSelectionActor(session, "A");
            typeof(BattleSession).GetMethod("ChangeHp", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(session, new object[] { actor, -1, null, 0L, "poison", false, false, false });
            Assert.That(session.Events.Single(e => e.Kind == BattleEventKind.Hit && e.Detail == "poison").IsAttackHit, Is.False);
            Assert.That(session.Events.Any(e => e.Kind == BattleEventKind.Interrupted && e.Source == "A"), Is.True);
            Assert.That(Actor(session, "A").CastGauge, Is.Zero);
            Assert.That(Actor(session, "A").Gauge, Is.Zero);
        }

        [TestCase("PAL3", true)]
        [TestCase("PAL3A", true)]
        [TestCase("PAL3", false)]
        [TestCase("PAL3A", false)]
        public void CapturedGroupAttackSurvivesDeadFocusedAnchor(string variant, bool hurt)
        {
            BattleScenario scenario = Scenario(variant);
            scenario.Participants.Add(Participant("E2", BattleSide.Enemy, BattleSlot.Fire));
            BattleSession session = Session(scenario, Array.Empty<BattleAbilityData>(), new[]
            {
                new BattleActorData { InstanceId = "A", Identity = 0, NormalAttackMode = 924, NormalAttackRange = BattleTargetRange.OpponentAll }
            });
            session.Step();
            if (hurt)
                StartSelectionHurt(session);
            Assert.That(session.Submit("A", BattleAction.Attack, "E"), Is.True);
            object actor = HurtSelectionActor(session, "A");
            object run = actor.GetType().GetField("Run").GetValue(actor);
            Assert.That((string[])run.GetType().GetField("Targets").GetValue(run), Is.EquivalentTo(new[] { "E", "E2" }));
            ChangeSelectionState(session, "E", BattleState.Death);
            Steps(session, 30);
            Assert.That(Actor(session, "E2").Hp, Is.LessThan(500), "A surviving captured target must still receive the multi-target attack.");
        }
    }
}
