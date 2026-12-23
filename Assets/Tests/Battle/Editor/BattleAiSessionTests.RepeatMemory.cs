// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;

    public sealed partial class BattleAiSessionTests
    {
        private static BattleAbilityDefinition WoodenSwordThrow() => new(new BattleAbilityData
        {
            Id = 82101,
            Name = "木剑",
            IsItem = true,
            ItemType = 11,
            Range = BattleTargetRange.OpponentSingle,
            EquipmentThrowHpDelta = -30
        });

        [Test]
        public void EquipmentThrowReservesTheLastPieceAndDoesNotSupplyAutomaticItems()
        {
            var gear = WoodenSwordThrow();
            var scenario = Scenario("PAL3A");
            scenario.Participants.Add(Actor("B", BattleSide.Ally, BattleSlot.Fire));
            scenario.Items.Add(new BattleItem { Id = gear.Id, Count = 1 });
            var session = Create(scenario, new[] { gear }, true, false).Session;
            session.SetAutomatic(BattleSide.Enemy, false);
            var ai = (BattleAi)typeof(BattleSession).GetField("_ai", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
            Assert.That(ai.Items, Is.Empty);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "E", gear.Id)), Is.True);
            Assert.That(session.CanChooseAction("B", BattleAction.Item, gear.Id), Does.Contain("No item remains"));
            session.Abort();
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(1));
            Assert.That(Snapshot(session, "E").Hp, Is.EqualTo(1000));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EquipmentThrowsStraddlingDeathRespectTheSeparateDataAndModelFlags(bool delaySecondThrow)
        {
            var gear = WoodenSwordThrow();
            var scenario = Scenario("PAL3A");
            scenario.Participants[1].Vitals[0] = 30;
            scenario.Participants.Add(Actor("B", BattleSide.Ally, BattleSlot.Fire));
            scenario.Items.Add(new BattleItem { Id = gear.Id, Count = 2 });
            var fixture = Create(scenario, new[] { gear }, true, false);
            BattleSession session = fixture.Session;
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "E", gear.Id)), Is.True);
            if (delaySecondThrow)
                session.Step();
            Assert.That(session.Submit(new BattleCommand("B", BattleAction.Item, "E", gear.Id)), Is.True);

            if (delaySecondThrow)
            {
                AdvanceUntil(session, () => session.Inventory.Single().Count == 1);
                Assert.That(Snapshot(session, "E").ModelAliveFlag, Is.True);
            }
            AdvanceUntil(session, () => session.Inventory.Count == 0);
            // Native HP writes still run until FixNativeState clears the alive flag.
            var deaths = session.Events.Where(e => e.Kind == BattleEventKind.Death && e.Target == "E").Select(e => e.Source);
            Assert.That(deaths, Is.EqualTo(delaySecondThrow ? new[] { "A" } : new[] { "A", "B" }));
            Assert.That(session.Events.Any(e => e.Kind == BattleEventKind.Miss), Is.False);
            Assert.That(session.Events.Single(e => e.Kind == BattleEventKind.Hit && e.Target == "E").ActualDelta, Is.EqualTo(-30));
            Replay(fixture);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ForbiddenBlocksManualItemsButOnlyEquipmentCanRepeat(bool equipment)
        {
            var item = equipment ? WoodenSwordThrow() : Ability(9001, -30, false, BattleTargetRange.OpponentSingle, item: true);
            var scenario = Scenario("PAL3A");
            scenario.Items.Add(new BattleItem { Id = item.Id, Count = 1 });
            scenario.RepeatCommands.Add(new BattleRepeatCommand { ActorIdentity = 0, Kind = 0x106, AbilityId = item.Id });
            scenario.Participants[0].Statuses.Add(new BattleStatus { Id = (int)BattleState.Forbidden, Rounds = 5 });
            var fixture = Create(scenario, new[] { item }, true, false);
            BattleSession session = fixture.Session;
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.CanChooseAction("A", BattleAction.Item, item.Id), Does.Contain("禁"));
            Assert.That(session.RequestAiRepeat("A"), Is.True);
            Assert.That(session.Inputs.Last(input => input.Kind == BattleInputKind.Command).Action,
                Is.EqualTo(equipment ? BattleAction.Item : BattleAction.Attack));
            if (equipment)
                AdvanceUntil(session, () => session.Inventory.Count == 0);
            Replay(fixture);
        }

        [TestCase(0x106)]
        [TestCase(0x10f)]
        public void EquipmentThrowConsumesAtImpactAndRepeatsOnlyFromTheBag(int savedKind)
        {
            var gear = WoodenSwordThrow();
            var scenario = Scenario("PAL3A");
            scenario.Items.Add(new BattleItem { Id = gear.Id, Count = 1 });
            var first = Create(scenario, new[] { gear }, true, false);
            BattleSession session = first.Session;
            session.SetAutomatic(BattleSide.Enemy, false);

            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Item, "E", gear.Id)), Is.True);
            session.Step();
            Assert.That(session.Inventory.Single().Count, Is.EqualTo(1));
            AdvanceUntil(session, () => session.Inventory.Count == 0);
            Assert.That(Snapshot(session, "E").Hp, Is.EqualTo(970));
            Replay(first);

            scenario.RepeatCommands.AddRange(session.CaptureRepeatCommands());
            Assert.That(scenario.RepeatCommands.Single().Kind, Is.EqualTo(0x10f));
            Assert.That(scenario.RepeatCommands.Single().AbilityId, Is.EqualTo(gear.Id));
            scenario.RepeatCommands.Single().Kind = savedKind;
            scenario.Participants[1].InstanceId = "next";
            var second = Create(scenario, new[] { gear }, true, false);
            second.Session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(second.Session.CaptureRepeatCommands().Single().Kind, Is.EqualTo(0x10f));
            Assert.That(second.Session.RequestAiRepeat("A"), Is.True);
            AdvanceUntil(second.Session, () => second.Session.Inventory.Count == 0);
            Assert.That(Snapshot(second.Session, "next").Hp, Is.EqualTo(970));
            Replay(second);

            scenario.Items.Clear();
            var empty = Create(scenario, new[] { gear }, true, false);
            empty.Session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(empty.Session.RequestAiRepeat("A"), Is.True);
            Assert.That(empty.Session.Inputs.Last(input => input.Kind == BattleInputKind.Command).Action, Is.EqualTo(BattleAction.Attack));
        }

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

        [Test]
        public void CrossEncounterHealingRepeatTargetsTheLowestHpAllyOrTheWholeParty(
            [Values("PAL3", "PAL3A")] string variant,
            [Values(0x104, 0x105, 0x106)] int kind,
            [Values(false, true)] bool group)
        {
            var scenario = Scenario(variant);
            scenario.Participants[0].Vitals[0] = 900;
            scenario.Participants[1].Vitals[0] = 1;
            scenario.Participants.Add(Actor("B", BattleSide.Ally, BattleSlot.Fire, 20));
            if (kind == 0x106)
                scenario.Items.Add(new BattleItem { Id = 9001, Count = 1 });
            else
                scenario.Participants[0].Skills.Add(new BattleSkill { Id = 9001, Level = 4, Mastered = true });
            scenario.RepeatCommands.Add(new BattleRepeatCommand { ActorIdentity = 0, Kind = kind, AbilityId = 9001 });
            BattleTargetRange range = group ? BattleTargetRange.OwnAll : BattleTargetRange.OwnSingle;
            var fixture = Create(scenario, new[] { Ability(9001, 20, kind == 0x105, range, item: kind == 0x106) }, true, false);
            BattleSession session = fixture.Session;
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.RequestAiRepeat("A"), Is.True);
            Assert.That(session.Inputs.Last(input => input.Kind == BattleInputKind.Command).Target, Is.EqualTo(group ? null : "B"));
            AdvanceUntil(session, () => Snapshot(session, "B").Hp > 20);
            Assert.That(Snapshot(session, "A").Hp, group ? Is.GreaterThan(900) : Is.EqualTo(900));
            Assert.That(Snapshot(session, "E").Hp, Is.EqualTo(1));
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
