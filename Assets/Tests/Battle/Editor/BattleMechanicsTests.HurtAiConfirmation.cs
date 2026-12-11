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
        [TestCase("PAL3", 33)]
        [TestCase("PAL3A", 33)]
        [TestCase("PAL3", 2)]
        [TestCase("PAL3A", 2)]
        public void ActiveHurtAiProfileConfirmationWritesExactlyOneInputWithoutRequiringBodyIdle(string variant, int flags)
        {
            var session = Session(Scenario(variant), Array.Empty<BattleAbilityData>());
            session.SetAiProfile("A", 0);
            session.Step();
            StartSelectionHurt(session, 30);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
            int before = session.Inputs.Count;
            int gauge = Actor(session, "A").Gauge;
            Assert.That(session.RequestAiNormal("A"), Is.False);
            Assert.That(session.RequestAiRepeat("A"), Is.False);
            Assert.That(session.CanRequestAiRepeat("A"), Is.False);
            Assert.That(session.CommitAiControl("A", flags), Is.True);
            Assert.That(session.GetAiProfile("A"), Is.EqualTo(flags));
            Assert.That(session.Inputs.Skip(before).Count(x => x.Kind == BattleInputKind.AiControl), Is.EqualTo(1));
            Assert.That(Actor(session, "A").Gauge, Is.EqualTo(flags == 33 ? 0 : gauge));
            Assert.That(Actor(session, "A").Pose, Is.EqualTo(BattlePose.Hurt));
        }

        [Test]
        public void ActiveHurtMagicFieldInspectionStillDiscardsForbiddenPal3ARepeatMemory()
        {
            var scenario = Scenario("PAL3A");
            scenario.Encounter = BattleEncounter.Normal;
            scenario.FiveSpiritElement = 1;
            scenario.FiveSpiritForce = 2;
            Learn(scenario.Participants[0], 318);
            var magic = Magic(318, range: BattleTargetRange.OwnSingle);
            magic.SkillTypeId = 3;
            magic.ElementMask = 1;
            var session = Session(scenario, new[] { magic });
            session.Step();
            StartSelectionHurt(session, 30);
            var memory = (IDictionary)typeof(BattleSession).GetField("_aiLastCommands", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(session);
            memory[0] = new BattleAiCommand { Source = 0, Target = 0, Kind = 0x105, AbilityId = 318 };
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.InspectMagicMenuAbility("A", 318), Is.True);
            Assert.That(memory.Contains(0), Is.False);
            Assert.That(session.Inputs.Last().Kind, Is.EqualTo(BattleInputKind.MagicMenuFieldDenial));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void AiConfirmationBeforeFirstControlStillRejectsAHurtRole(string variant)
        {
            var session = Session(Scenario(variant), Array.Empty<BattleAbilityData>());
            StartSelectionHurt(session, 30);
            Assert.That(session.WaitingActor, Is.Null);
            Assert.That(session.CommitAiControl("A", 33), Is.False);
        }
    }
}
