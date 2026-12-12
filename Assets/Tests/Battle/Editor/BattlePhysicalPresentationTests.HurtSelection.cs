// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System.Linq;
    using NUnit.Framework;
    using Pal3.Battle;

    public sealed partial class BattlePhysicalPresentationTests
    {
        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void HurtSelectedSkillWaitsForRealPushedBodyBeyondEstimatedHurtTickAndDoesNotStallItsClock(string variant)
        {
            BattleSession session = Session(variant, out Catalog catalog, skill: true);
            catalog.AbilityBodyTicks = 5;
            session.Step();
            object actor = Actor(session, "A");
            Invoke(session, "PushBodyBlock", actor, false);
            // The actual body binding, rather than an early estimate, owns completion.
            actor.GetType().GetField("HurtUntil").SetValue(actor, checked((int)session.SimulationTick + 1));
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4201)), Is.True);
            long submitted = session.SimulationTick;
            int busySteps = 0;
            while ((bool)Invoke(session, "PhysicalBodyBusy", actor) && busySteps < 30)
            {
                Assert.That(session.StageTasks.Any(task => task.Kind == "ability"), Is.False);
                session.Step();
                busySteps++;
            }
            Assert.That(busySteps, Is.GreaterThan(1));
            Assert.That(busySteps, Is.LessThan(30), "Accepted input must not prevent the pushed body from advancing.");
            Assert.That(session.SimulationTick, Is.EqualTo(submitted + busySteps));
            Steps(session, 200);
            Assert.That(Snapshot(session, "A").CurrentAction, Is.Null);
            Assert.That(session.Events.Count(entry => entry.Kind == BattleEventKind.Hit && entry.Source == "A"), Is.EqualTo(1));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void HurtSelectedDefendDoesNotResetAlreadyAdvancingNextTurnGaugeWhenHurtEnds(string variant)
        {
            var rules = new Rules { GaugeIncrement = 35 };
            rules.InitialGauges["E"] = 0;
            BattleSession session = Session(variant, out _, rules: rules);
            session.Step();
            Invoke(session, "PushBodyBlock", Actor(session, "A"), false);
            Assert.That(session.Submit("A", BattleAction.Defend), Is.True);
            int previous = 0;
            for (int tick = 0; tick < 20; tick++)
            {
                Steps(session, 1);
                int gauge = Snapshot(session, "A").Gauge;
                Assert.That(gauge, Is.GreaterThanOrEqualTo(previous), "Next-turn ATB fell when the pending hurt body became idle at tick " + session.SimulationTick);
                previous = gauge;
            }
            Assert.That(previous, Is.GreaterThan(0));
        }
    }
}
