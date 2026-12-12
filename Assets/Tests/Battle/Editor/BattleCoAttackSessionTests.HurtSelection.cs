// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System.Reflection;
    using NUnit.Framework;
    using Pal3.Battle;

    public sealed partial class BattleCoAttackSessionTests
    {
        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void InstantMagicSelectedDuringHurtStillSubstitutesComboBeforeNewSealCheck(string variant)
        {
            var ability = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 301,
                Name = "combo trigger",
                IsMagic = true,
                SkillTypeId = 2,
                Range = BattleTargetRange.OpponentSingle
            });
            BattleSession session = Session(Scenario(variant), out _, out _, new[] { Combo(trigger: 301) }, ability, ready: new[] { "A" });
            session.Step();
            object actor = NativeActor(session, "A");
            typeof(BattleSession).GetMethod("PushBodyBlock", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(session, new[] { actor, (object)false });
            // Level four bypasses the interruptible auxiliary casting gauge.
            ((System.Collections.Generic.List<BattleSkill>)actor.GetType().GetField("Skills").GetValue(actor))[0].Level = 4;
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            typeof(BattleSession).GetMethod("ApplyState", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(session, new object[] { actor, BattleState.Seal, false, null, false, null, 0L, false });
            for (int tick = 0; tick < 4; tick++)
            {
                Step(session);
                Assert.That(session.CoAttacks.Count, Is.EqualTo(1));
                Assert.That(session.CoAttacks[0].Steps[(int)BattleCoAttackStep.GrabSource].Status,
                    Is.Not.EqualTo(BattleCoAttackStepStatus.Finished), "Substitution must still wait for the hurt body's queue.");
            }
            Step(session);
            Assert.That(session.CoAttacks.Count, Is.EqualTo(1));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void EndedComboRequestCannotRestartAfterResurrection(string variant)
        {
            var ability = new BattleAbilityDefinition(new BattleAbilityData { Id = 301, Name = "combo trigger", IsMagic = true, SkillTypeId = 2, Range = BattleTargetRange.OpponentSingle });
            BattleSession session = Session(Scenario(variant, party: true), out _, out _, new[] { Combo(trigger: 301) }, ability, ready: new[] { "A", "B" });
            session.Step();
            object actor = NativeActor(session, "A");
            ((System.Collections.Generic.List<BattleSkill>)actor.GetType().GetField("Skills").GetValue(actor))[0].Level = 4;
            typeof(BattleSession).GetMethod("PushBodyBlock", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(session, new[] { actor, (object)false });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            typeof(BattleSession).GetMethod("ApplyState", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(session, new object[] { actor, BattleState.Death, false, null, false, null, 0L, false });
            session.Step();
            typeof(BattleSession).GetMethod("ApplyState", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(session, new object[] { actor, BattleState.Death, true, null, false, null, 0L, false });
            typeof(BattleSession).GetMethod("ChangeHp", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(session, new object[] { actor, 100, null, 0L, "revival recovery", false, false, false });
            for (int i = 0; i < 20; i++)
                Step(session);
            Assert.That(session.CoAttacks.Count, Is.Zero);
            Assert.That(Actor(session, "A").Gauge, Is.EqualTo(BattleSession.FullGauge * 2 / 3));
        }

        [TestCase("PAL3", false)]
        [TestCase("PAL3A", false)]
        [TestCase("PAL3", true)]
        [TestCase("PAL3A", true)]
        public void LowProficiencyComboSubstitutionPrecedesSealAfterFirstSystemPass(string variant, bool hurt)
        {
            var ability = new BattleAbilityDefinition(new BattleAbilityData { Id = 301, Name = "combo trigger", IsMagic = true, SkillTypeId = 2, Range = BattleTargetRange.OpponentSingle });
            BattleSession session = Session(Scenario(variant), out _, out _, new[] { Combo(trigger: 301) }, ability, ready: new[] { "A" });
            session.Step();
            object actor = NativeActor(session, "A");
            if (hurt)
                typeof(BattleSession).GetMethod("PushBodyBlock", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(session, new[] { actor, (object)false });
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            session.Step();
            typeof(BattleSession).GetMethod("ApplyState", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(session, new object[] { actor, BattleState.Seal, false, null, false, null, 0L, false });
            for (int i = 0; i < 10; i++)
                Step(session);
            Assert.That(session.CoAttacks.Count, Is.EqualTo(1));
        }
    }
}
