// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.Serialization;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Battle;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using global::Pal3.Battle;

    public sealed class RareChestBattleFlushTests
    {
        private sealed class Catalog : IBattleCatalog
        {
            public AttackTiming Attack(string source, string target) => new(0, 10, new[] { 5 });

            public int GuardEntry(string actor) => 2;

            public int Hurt(string actor) => 2;

            public int SpImpact(string actor) => 8;

            public int Priority(string actor) => 0;

            public int DamageDivisor(string actor) => 1;
        }

        [TestCase(0)]
        [TestCase(15)]
        public void DirectBattleSettleRetiresPendingRareChestLevelWithoutOverwritingSettledVitals(int postBattleHp)
        {
            TeamManager team = CreateTeam(0, 1);
            using var inventory = new InventoryManager(CreateItems());
            using var favor = new FavorManager();
            using var progress = CreateProgress(team, inventory);
            var battle = new BattleProgress(team, progress, inventory, favor);

            int[] level1Max = progress.GetMaximumAttributes(0);
            Damage(progress, 0, hp: 10, sp: 5, mp: 8);

            var award = progress.AwardRareChestExperience(0);
            Assert.That(award.Level, Is.EqualTo(2));
            Assert.That(award.PendingLevel, Is.Not.Null);
            Assert.That(progress.GetMaximumAttributes(0), Is.EqualTo(level1Max),
                "Ordinary field delay preserves old maxima until 3.6s or a flush boundary.");
            Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(new[] { 10, 5, 8 }));
            Assert.That(progress.GetSkills(0), Is.Empty);

            int[] level2Max = progress.GetBaseAttributes(0, 2);
            var session = new BattleSession(new BattleSetup(new BattleScenario
            {
                Variant = "PAL3A",
                Scene = "rare-chest-flush",
                Encounter = BattleEncounter.Normal,
                Participants = new List<BattleParticipant>
                {
                    new()
                    {
                        InstanceId = "party:0",
                        ActorId = ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0],
                        Side = BattleSide.Ally,
                        Slot = BattleSlot.Water,
                        Level = 2,
                        Experience = progress.GetExperience(0),
                        AttributeSource = BattleAttributeSource.ExplicitEffective,
                        Attributes = level2Max,
                        Vitals = new[] { postBattleHp, 10, 12 },
                        Skills = progress.CaptureBattleSkills(0),
                    },
                    new()
                    {
                        InstanceId = "party:1",
                        ActorId = ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)1],
                        Side = BattleSide.Ally,
                        Slot = BattleSlot.Fire,
                        Level = 1,
                        Experience = 0,
                        AttributeSource = BattleAttributeSource.ExplicitEffective,
                        Attributes = new[] { 100, 50, 50, 20, 10, 5, 1, 0, 0, 0, 0, 0 },
                        Vitals = new[] { 100, 50, 50 },
                    },
                    new()
                    {
                        InstanceId = "enemy:0",
                        ActorId = 701,
                        Side = BattleSide.Enemy,
                        Slot = BattleSlot.Water,
                        AttributeSource = BattleAttributeSource.ExplicitEffective,
                        Attributes = new[] { 100, 50, 30, 40, 10, 3, 0, 0, 0, 0, 0, 0 },
                        Vitals = new[] { 0, 0, 0 },
                    },
                },
            }), new Catalog(), definitions: new BattleDefinitions("PAL3A", "", Array.Empty<BattleAbilityDefinition>(),
                Array.Empty<BattleAbilityDefinition>(), new[]
                {
                    new BattleActorDefinition(new BattleActorData { InstanceId = "party:0", Identity = 0 }),
                    new BattleActorDefinition(new BattleActorData { InstanceId = "party:1", Identity = 1 }),
                    new BattleActorDefinition(new BattleActorData { InstanceId = "enemy:0" }),
                }));

            Assert.That(session.Result.Status, Is.EqualTo(BattleSessionStatus.Completed));
            Assert.That(session.Result.Winner, Is.EqualTo(BattleSide.Ally));
            int settledHp = Math.Max(1, postBattleHp);
            Assert.That(session.Result.Actors.Single(actor => actor.Id == "party:0").Hp, Is.EqualTo(settledHp),
                "Native victory settlement revives knocked-out allies at one HP before field writeback.");
            battle.Settle(session);

            Assert.That(progress.GetLevel(0), Is.EqualTo(2));
            Assert.That(progress.GetMaximumAttributes(0), Is.EqualTo(level2Max));
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(settledHp));
            Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Does.Contain(4101));

            // The delayed 3.6s field callback fires after returning from battle.
            Assert.That(progress.ApplyRareChestLevel(award.PendingLevel), Is.Empty);
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(settledHp),
                "Expired chest timer must preserve the battle's settled vitals instead of refilling them.");
            Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Does.Contain(4101));
        }

        [Test]
        public void FieldMenuRecalculateAndHealingItemBoundariesFlushPendingRareChestLevelWithoutWastingItems()
        {
            TeamManager team = CreateTeam(0);
            using var inventory = new InventoryManager(CreateItems());
            inventory.TryAdd(6201, 2);
            using var progress = CreateProgress(team, inventory);

            Damage(progress, 0, hp: 10, sp: 5, mp: 8);
            var award = progress.AwardRareChestExperience(0);
            Assert.That(award.Level, Is.EqualTo(2));

            // Attempting to use a healing item flushes the pending refill first so the herb is not wasted.
            Assert.That(progress.TryUseFieldItem(6201, (PlayerActorId)0), Is.False);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
            Assert.That(progress.GetMaximumAttributes(0), Is.EqualTo(progress.GetBaseAttributes(0, 2)));
            Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(progress.GetMaximumAttributes(0).Take(3)));
            Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Does.Contain(4101));

            Damage(progress, 0, hp: 12, sp: 7, mp: 9);
            Assert.That(progress.ApplyRareChestLevel(award.PendingLevel), Is.Empty);
            Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(new[] { 12, 7, 9 }));
        }

        [Test]
        public void RecalculateAttributesAndEquipBoundariesFlushPendingRareChestLevelAtomically()
        {
            TeamManager team = CreateTeam(0);
            using var inventory = new InventoryManager(CreateItems());
            inventory.TryAdd(82102, 1);
            using var progress = CreateProgress(team, inventory);

            Damage(progress, 0, hp: 10, sp: 5, mp: 8);
            var first = progress.AwardRareChestExperience(0);
            Assert.That(first.Level, Is.EqualTo(2));

            progress.RecalculateAttributes(0);
            Assert.That(progress.GetMaximumAttributes(0), Is.EqualTo(progress.GetBaseAttributes(0, 2)));
            Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(progress.GetMaximumAttributes(0).Take(3)));
            Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Does.Contain(4101));

            Damage(progress, 0, hp: 20, sp: 6, mp: 7);
            Assert.That(progress.ApplyRareChestLevel(first.PendingLevel), Is.Empty);
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(20));

            var second = progress.AwardRareChestExperience(0);
            Assert.That(second.Level, Is.EqualTo(4));
            Assert.That(progress.TryEquip(0, EquipmentSlot.Weapon, 82102), Is.True);
            Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Does.Contain(4102));
            Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(progress.GetMaximumAttributes(0).Take(3)));

            Damage(progress, 0, hp: 5, sp: 4, mp: 3);
            Assert.That(progress.ApplyRareChestLevel(second.PendingLevel), Is.Empty);
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(5));
        }

        private static void Damage(PlayerProgressManager progress, int actorId, int hp, int sp, int mp)
        {
            progress.Execute(new ActorSetAttributeValueCommand(actorId, (int)ActorAttributeType.Hp, hp));
            progress.Execute(new ActorSetAttributeValueCommand(actorId, (int)ActorAttributeType.Sp, sp));
            progress.Execute(new ActorSetAttributeValueCommand(actorId, (int)ActorAttributeType.Mp, mp));
        }

        private static TeamManager CreateTeam(params int[] actors)
        {
            var team = (TeamManager)FormatterServices.GetUninitializedObject(typeof(TeamManager));
            FieldInfo formation = typeof(TeamManager).GetField("_formation", BindingFlags.Instance | BindingFlags.NonPublic);
            formation.SetValue(team, new Dictionary<PlayerActorId, ElementPosition>());
            team.RestoreFormation(actors.Select((actor, index) => (actor, index)).ToDictionary(item => item.actor, item => item.index));
            return team;
        }

        private static Dictionary<int, GameItemInfo> CreateItems() => new()
        {
            [6201] = new()
            {
                Id = 6201,
                Name = "止血草",
                Type = ItemType.Healing,
                PlaceOfUseType = PlaceOfUseType.Anywhere,
                TargetRangeType = TargetRangeType.FirstPartySingle,
                AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
                {
                    [ActorAttributeType.Hp] = new() { Type = AttributeImpactType.Absolute, Value = 50 },
                },
            },
            [82102] = new()
            {
                Id = 82102,
                Name = "测试长剑",
                Type = ItemType.Weapon,
                WeaponType = (WeaponType)1,
                ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
            },
        };

        private static PlayerProgressManager CreateProgress(TeamManager team, InventoryManager inventory) => new(
            new Dictionary<int, CombatActorInfo>
            {
                [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]] = new()
                {
                    Level = 1,
                    AttributeValues = new Dictionary<ActorAttributeType, int>
                    {
                        [ActorAttributeType.Hp] = 100,
                        [ActorAttributeType.Sp] = 100,
                        [ActorAttributeType.Mp] = 100,
                    },
                },
                [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)1]] = new()
                {
                    Level = 1,
                    AttributeValues = new Dictionary<ActorAttributeType, int>
                    {
                        [ActorAttributeType.Hp] = 100,
                        [ActorAttributeType.Sp] = 100,
                        [ActorAttributeType.Mp] = 100,
                    },
                },
            },
            CreateItems(),
            team,
            inventory,
            skills: new Dictionary<int, SkillInfo>
            {
                [4101] = new()
                {
                    Name = "Level two technique",
                    Type = SkillType.Technique,
                    LearningActorLevel = 2,
                    ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
                },
                [4102] = new()
                {
                    Name = "Level four technique",
                    Type = SkillType.Technique,
                    LearningActorLevel = 4,
                    ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
                },
            },
            experienceThresholds: Enumerable.Range(0, 100).Select(level => Math.Max(0, level - 1) * 50).ToArray());
    }
}
#endif
