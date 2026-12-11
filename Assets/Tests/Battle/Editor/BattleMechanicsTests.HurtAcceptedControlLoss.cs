// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Linq;
    using Battle;
    using NUnit.Framework;

    public sealed partial class BattleMechanicsTests
    {
        [TestCase("PAL3", BattleState.Chaos, BattleAction.Attack)]
        [TestCase("PAL3A", BattleState.Chaos, BattleAction.Attack)]
        [TestCase("PAL3", BattleState.Madness, BattleAction.Attack)]
        [TestCase("PAL3A", BattleState.Madness, BattleAction.Attack)]
        [TestCase("PAL3", BattleState.Chaos, BattleAction.Skill)]
        [TestCase("PAL3A", BattleState.Chaos, BattleAction.Skill)]
        [TestCase("PAL3", BattleState.Madness, BattleAction.Skill)]
        [TestCase("PAL3A", BattleState.Madness, BattleAction.Skill)]
        [TestCase("PAL3", BattleState.Chaos, BattleAction.Item)]
        [TestCase("PAL3A", BattleState.Chaos, BattleAction.Item)]
        [TestCase("PAL3", BattleState.Madness, BattleAction.Item)]
        [TestCase("PAL3A", BattleState.Madness, BattleAction.Item)]
        public void ChaosAfterHurtAcceptanceDoesNotDiscardAnAlreadyOwnedNoncastingAction(string variant, BattleState state, BattleAction action)
        {
            foreach (bool hurt in new[] { false, true })
            {
                var scenario = Scenario(variant);
                scenario.Participants[0].Vitals[0] = 300;
                Learn(scenario.Participants[0], 301);
                scenario.Items.Add(new BattleItem { Id = 6201, Count = 1 });
                var session = Session(scenario, new[] { Magic(), Item() });
                session.Step();
                if (hurt)
                    StartSelectionHurt(session, 12);
                var command = new BattleCommand("A", action, action == BattleAction.Item ? "A" : "E",
                    action == BattleAction.Skill ? 301 : action == BattleAction.Item ? 6201 : 0);
                Assert.That(session.Submit(command), Is.True);
                long actionId = session.Events.Last(x => x.Kind == BattleEventKind.Command && x.Source == "A").ActionId;
                ChangeSelectionState(session, "A", state);
                Steps(session, 30);
                Assert.That(session.Events.Any(x => x.Kind == BattleEventKind.Cancelled && x.ActionId == actionId), Is.False);
                Assert.That(session.Events.Any(x => x.Kind == BattleEventKind.ActionEnded && x.ActionId == actionId), Is.True);
                if (action == BattleAction.Item)
                    Assert.That(session.Inventory.Sum(x => x.Count), Is.Zero);
                else if (action == BattleAction.Skill)
                    Assert.That(Actor(session, "A").Mp, Is.EqualTo(90));
                else
                    Assert.That(session.Events.Any(x => x.ActionId == actionId && x.Kind is BattleEventKind.Hit or BattleEventKind.Miss), Is.True);
            }
        }

        [TestCase("PAL3", BattleState.Chaos)]
        [TestCase("PAL3A", BattleState.Chaos)]
        [TestCase("PAL3", BattleState.Madness)]
        [TestCase("PAL3A", BattleState.Madness)]
        public void CompletedChantStillWaitingForHurtBodyIsInterruptedBeforeItsSpellStage(string variant, BattleState state)
        {
            var scenario = Scenario(variant);
            Learn(scenario.Participants[0], 301, level: 3);
            var session = Session(scenario, new[] { Magic() });
            session.Step();
            StartSelectionHurt(session, 200);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            long actionId = session.Events.Last(x => x.Kind == BattleEventKind.Command && x.Source == "A").ActionId;
            for (int i = 0; i < 100 && Actor(session, "A").CastGauge < BattleSession.FullCastGauge; i++)
                session.Step();
            object actor = HurtSelectionActor(session, "A");
            object run = actor.GetType().GetField("Run").GetValue(actor);
            Assert.That(Actor(session, "A").CastGauge, Is.EqualTo(BattleSession.FullCastGauge));
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
            Assert.That((int)actor.GetType().GetField("CastSpeed").GetValue(actor), Is.GreaterThan(0));
            Assert.That((bool)run.GetType().GetField("Casting").GetValue(run), Is.False);
            Assert.That((bool)run.GetType().GetField("AwaitingBodyIdle").GetValue(run), Is.True);
            Assert.That((bool)run.GetType().GetField("SystemStarted").GetValue(run), Is.False);
            Assert.That(run.GetType().GetField("StageHandle").GetValue(run), Is.Null);
            ChangeSelectionState(session, "A", state);
            Assert.That(session.Events.Any(x => x.Kind == BattleEventKind.Cancelled && x.ActionId == actionId), Is.True,
                "Filling the cast gauge during hurt does not transfer MagicWait to its spell stage.");
            Assert.That(Actor(session, "A").CurrentAction, Is.Null);
            Assert.That(Actor(session, "A").Gauge, Is.Zero);
            Assert.That(Actor(session, "A").CastGauge, Is.Zero);
            Steps(session, 20);
            Assert.That(Actor(session, "A").Mp, Is.EqualTo(100));
            Assert.That(session.Events.Any(x => x.ActionId == actionId && x.Kind == BattleEventKind.Hit), Is.False);
            Assert.That(session.StageTasks.Any(x => x.Owner == "A" && x.Kind == "ability"), Is.False);
        }

        [TestCase("PAL3", BattleState.Chaos, false)]
        [TestCase("PAL3A", BattleState.Chaos, false)]
        [TestCase("PAL3", BattleState.Madness, false)]
        [TestCase("PAL3A", BattleState.Madness, false)]
        [TestCase("PAL3", BattleState.Chaos, true)]
        [TestCase("PAL3A", BattleState.Chaos, true)]
        [TestCase("PAL3", BattleState.Madness, true)]
        [TestCase("PAL3A", BattleState.Madness, true)]
        public void LosingControlStillInterruptsHurtSelectedChantAndEscape(string variant, BattleState state, bool flee)
        {
            var scenario = Scenario(variant);
            Learn(scenario.Participants[0], 301, level: 1);
            var session = Session(scenario, new[] { Magic() });
            session.Step();
            StartSelectionHurt(session, 30);
            Assert.That(session.Submit(new BattleCommand("A", flee ? BattleAction.Flee : BattleAction.Skill,
                flee ? null : "E", flee ? 0 : 301)), Is.True);
            session.Step();
            ChangeSelectionState(session, "A", state);
            Steps(session, 10);
            Assert.That(session.Events.Any(x => x.Source == "A" && x.Kind is BattleEventKind.Cancelled or BattleEventKind.Interrupted), Is.True);
            Assert.That(Actor(session, "A").Mp, Is.EqualTo(100));
        }
    }
}
