// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Linq;
    using Battle;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;

    public sealed partial class BattleAiSessionTests
    {
        [TestCase("PAL3", false)]
        [TestCase("PAL3A", false)]
        [TestCase("PAL3", true)]
        [TestCase("PAL3A", true)]
        public void CrossEncounterRepeatKeepsMagicAndReselectsTheNewLowestHpTarget(string variant, bool group)
        {
            var spell = Ability(9001, -20, true, group ? BattleTargetRange.OpponentAll : BattleTargetRange.OpponentSingle);
            var initial = Scenario(variant);
            initial.Participants[0].Skills.Add(new BattleSkill { Id = 9001, Level = 4, Mastered = true });
            var first = Create(initial, new[] { spell }, true, false);
            first.Session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(first.Session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 9001)), Is.True);
            var next = initial.Copy();
            next.Participants[1].InstanceId = "new-high";
            next.Participants.Add(Actor("new-low", BattleSide.Enemy, BattleSlot.Fire, 10));
            next.RepeatCommands.AddRange(first.Session.CaptureRepeatCommands());
            var second = Create(next, new[] { spell }, true, false);
            second.Session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(second.Session.RequestAiRepeat("A"), Is.True);
            BattleInput command = second.Session.Inputs.Last(input => input.Kind == BattleInputKind.Command);
            Assert.That(command.Action, Is.EqualTo(BattleAction.Skill));
            Assert.That(command.AbilityId, Is.EqualTo(9001));
            Assert.That(command.Target, Is.EqualTo(group ? null : "new-low"));
            for (int step = 0; step < 10; step++)
            {
                Assert.That(second.Session.Actors.Single(actor => actor.Id == "A").CastSlotActive,
                    Is.False, "Repeating an instant spell must never display a casting portrait.");
                second.Session.Step();
            }
            Replay(second);
        }

        [TestCase("PAL3", false)]
        [TestCase("PAL3A", false)]
        [TestCase("PAL3", true)]
        [TestCase("PAL3A", true)]
        public void AcceptedCommandMemorySurvivesAbortOrFaultAndRejectedInputDoesNotReplaceIt(string variant, bool fault)
        {
            var scenario = Scenario(variant);
            scenario.Participants[0].Skills.Add(new BattleSkill { Id = 9001, Level = 4, Mastered = true });
            var fixture = Create(scenario, new[] { Ability(9001, -20, true, BattleTargetRange.OpponentSingle) }, true, false);
            fixture.Session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(fixture.Session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 9001)), Is.True);
            Assert.That(fixture.Session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 9999)), Is.False);
            if (fault)
                fixture.Session.Fault("memory boundary");
            else
                fixture.Session.Abort("memory boundary");
            BattleRepeatCommand command = fixture.Session.CaptureRepeatCommands().Single();
            Assert.That(command.ActorIdentity, Is.Zero);
            Assert.That(command.Kind, Is.EqualTo(0x105));
            Assert.That(command.AbilityId, Is.EqualTo(9001));
            command.Kind = 0x103;
            Assert.That(fixture.Session.CaptureRepeatCommands().Single().Kind, Is.EqualTo(0x105));
        }

        [TestCase("PAL3", 0x103, 0, BattleAction.Attack)]
        [TestCase("PAL3A", 0x103, 0, BattleAction.Attack)]
        [TestCase("PAL3", 0x109, 0, BattleAction.Defend)]
        [TestCase("PAL3A", 0x109, 0, BattleAction.Defend)]
        [TestCase("PAL3", 0x10b, 0, BattleAction.Flee)]
        [TestCase("PAL3A", 0x10b, 0, BattleAction.Flee)]
        [TestCase("PAL3", 0x104, 9001, BattleAction.Skill)]
        [TestCase("PAL3A", 0x104, 9001, BattleAction.Skill)]
        [TestCase("PAL3", 0x106, 9001, BattleAction.Item)]
        [TestCase("PAL3A", 0x106, 9001, BattleAction.Item)]
        public void SeededOrdinarySkillItemAndSimpleCommandsUseTheOriginalRepeatPath(string variant, int kind, int ability, BattleAction action)
        {
            var scenario = Scenario(variant);
            bool item = kind == 0x106;
            if (ability > 0 && !item)
                scenario.Participants[0].Skills.Add(new BattleSkill { Id = ability, Level = 4, Mastered = true });
            if (item)
                scenario.Items.Add(new BattleItem { Id = ability, Count = 2 });
            scenario.RepeatCommands.Add(new BattleRepeatCommand { ActorIdentity = 0, Kind = kind, AbilityId = ability });
            var fixture = Create(scenario, ability > 0 ? new[] { Ability(ability, -20, false, BattleTargetRange.OpponentSingle, item: item) } : Array.Empty<BattleAbilityDefinition>(), true, false);
            fixture.Session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(fixture.Session.RequestAiRepeat("A"), Is.True);
            Assert.That(fixture.Session.Inputs.Last(input => input.Kind == BattleInputKind.Command).Action, Is.EqualTo(action));
            Replay(fixture);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void SeededMagicStillChecksResourcesAndDoesNotConsumeRandomDuringInitialization(string variant)
        {
            var scenario = Scenario(variant);
            scenario.Participants[0].Skills.Add(new BattleSkill { Id = 9001, Level = 4, Mastered = true });
            var abilities = new[] { Ability(9001, -20, true, BattleTargetRange.OpponentSingle, cost: 101) };
            var empty = Create(scenario, abilities, true, false);
            scenario.RepeatCommands.Add(new BattleRepeatCommand { ActorIdentity = 0, Kind = 0x105, AbilityId = 9001 });
            var seeded = Create(scenario, abilities, true, false);
            Assert.That(Trace(seeded.Session), Is.EqualTo(Trace(empty.Session)));
            seeded.Session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(seeded.Session.RequestAiRepeat("A"), Is.True);
            Assert.That(seeded.Session.Inputs.Last(input => input.Kind == BattleInputKind.Command).Action, Is.EqualTo(BattleAction.Attack));
            Assert.That(seeded.Session.CaptureRepeatCommands().Single().AbilityId, Is.EqualTo(9001));
            Replay(seeded);
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void CrossEncounterHealingMemoryChoosesTheCurrentLowestHpAlly(string variant)
        {
            var scenario = Scenario(variant);
            scenario.Participants[0].Vitals[0] = 900;
            scenario.Participants[0].Skills.Add(new BattleSkill { Id = 9001, Level = 4, Mastered = true });
            scenario.Participants.Add(Actor("B", BattleSide.Ally, BattleSlot.Fire, 20));
            scenario.RepeatCommands.Add(new BattleRepeatCommand { ActorIdentity = 0, Kind = 0x105, AbilityId = 9001 });
            var fixture = Create(scenario, new[] { Ability(9001, 20, true, BattleTargetRange.OwnSingle) }, true, false);
            fixture.Session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(fixture.Session.RequestAiRepeat("A"), Is.True);
            Assert.That(fixture.Session.Inputs.Last(input => input.Kind == BattleInputKind.Command).Target, Is.EqualTo("B"));
            Replay(fixture);
        }

        [Test]
        public void RepeatPayloadValidationAndCopiesKeepLegacyScenariosCompatible()
        {
            var scenario = Scenario();
            var json = JObject.Parse(JsonConvert.SerializeObject(scenario));
            json.Remove(nameof(BattleScenario.RepeatCommands));
            Assert.That(new BattleSetup(json.ToObject<BattleScenario>()).CreateInstance().RepeatCommands, Is.Empty);
            foreach (var invalid in new[]
            {
                new BattleRepeatCommand { ActorIdentity = -1, Kind = 0x103 },
                new BattleRepeatCommand { ActorIdentity = 5, Kind = 0x103 },
                new BattleRepeatCommand { ActorIdentity = 0, Kind = 0x999 },
                new BattleRepeatCommand { ActorIdentity = 0, Kind = 0x105 },
                new BattleRepeatCommand { ActorIdentity = 0, Kind = 0x109, AbilityId = 1 },
            })
            {
                var bad = scenario.Copy();
                bad.RepeatCommands.Add(invalid);
                Assert.Throws<ArgumentException>(() => new BattleSetup(bad));
            }
            scenario.RepeatCommands.Add(new BattleRepeatCommand { ActorIdentity = 0, Kind = 0x105, AbilityId = 9001 });
            var setup = new BattleSetup(scenario);
            scenario.RepeatCommands[0].AbilityId = 9999;
            var detached = setup.CreateInstance();
            detached.RepeatCommands[0].AbilityId = 9998;
            Assert.That(setup.CreateInstance().RepeatCommands.Single().AbilityId, Is.EqualTo(9001));
            var duplicate = setup.CreateInstance();
            duplicate.RepeatCommands.Add(duplicate.RepeatCommands[0].Copy());
            Assert.Throws<ArgumentException>(() => new BattleSetup(duplicate));
            duplicate.RepeatCommands = null;
            Assert.Throws<ArgumentException>(() => new BattleSetup(duplicate));
        }
    }
}
