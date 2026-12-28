// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Favor;
    using Inventory;
    using Team;
    using global::Pal3.Battle;

    internal sealed class TitleAchievementCollector
    {
        private readonly IDictionary<int, SkillInfo> _skills;
        private readonly HashSet<int> _collectibles;
        private readonly BattleDefinitions _magicDefinitions;
        private readonly int _eligibleSpells;

        internal TitleAchievementCollector(IDictionary<int, GameItemInfo> items, IDictionary<int, SkillInfo> skills)
        {
            _skills = skills;
            _collectibles = items.Where(pair => (int)pair.Value.Type is not (4 or 5 or 6 or 12 or 13))
                .Select(pair => pair.Key).ToHashSet();
            _eligibleSpells = skills.Values.Count(skill => IsCountedSpell(skill) &&
                skill.ApplicableActors?.Contains((PlayerActorId)0) == true);
            _magicDefinitions = new BattleDefinitions("PAL3A", "title spell layout", skills.Values.Select(skill =>
                new BattleAbilityDefinition(new BattleAbilityData
                {
                    Id = (int)skill.Id,
                    SkillTypeId = (int)skill.Type,
                    ElementMask = skill.ElementAttributes?.Aggregate(0, (mask, element) => mask | (1 << (int)element)) ?? 0,
                    ApplicableIdentities = skill.ApplicableActors?.Select(actor => (int)actor).ToArray() ?? Array.Empty<int>(),
                })), Array.Empty<BattleAbilityDefinition>(), Array.Empty<BattleActorDefinition>());
        }

        internal TitleAchievementFacts Capture(InventoryManager inventory, PlayerProgressManager actors,
            FavorManager favor, IReadOnlyCollection<int> craftedBlueprints, double seconds)
        {
            // Native temporarily borrows all five actors' equipment into the
            // bag. A positive-ID set gives the same normal-inventory snapshot
            // without mutating the player's bag or firing inventory events.
            var owned = inventory.GetAllItems().Where(item => item.Value > 0).Select(item => item.Key).ToHashSet();
            for (int actor = 0; actor < 5; actor++)
            {
                for (int slot = 0; slot < 6; slot++)
                {
                    int item = actors.GetEquipment(actor, (EquipmentSlot)slot);
                    if (item > 0)
                        owned.Add(item);
                }
            }
            return new TitleAchievementFacts
            {
                Levels = Enumerable.Range(0, 5).Select(actors.GetLevel).ToArray(),
                BaseVitals = Enumerable.Range(0, 5).Select(actors.GetTitleBaseVitals).ToArray(),
                Money = inventory.GetTotalMoney(),
                NativeFavor = Enumerable.Range(1, 4).Select(favor.GetFavorByActor).ToArray(),
                CollectedItemKinds = owned.Count(_collectibles.Contains),
                CollectibleItemKinds = _collectibles.Count,
                AllCrafted = Enumerable.Range(6301, 40).All(craftedBlueprints.Contains),
                PlayTimeSeconds = seconds,
                EligibleSpells = _eligibleSpells,
                MasteredSpells = CountMasteredPrefix(actors.CaptureBattleSkills(0)),
            };
        }

        internal int CountMasteredPrefix(IReadOnlyList<BattleSkill> skills)
        {
            // Capture includes the unlearned catalogue: its slots still reserve
            // their positions. Imported explicit slots take precedence.
            var layout = BattleMagicSlots.Capture("PAL3A", _magicDefinitions, 0, skills)
                .ToDictionary(slot => slot.SkillId, slot => (slot.Group, slot.Slot));
            (int Group, int Slot) Position(BattleSkill skill)
            {
                if (skill.NativeMagicGroup >= 0 && skill.NativeMagicSlot >= 0)
                    return (skill.NativeMagicGroup, skill.NativeMagicSlot);
                if (layout.TryGetValue(skill.Id, out var position))
                    return position;
                int mask = _skills[skill.Id].ElementAttributes?.Aggregate(0, (value, element) => value | (1 << (int)element)) ?? 0;
                return (BattleMagicSlots.Group(mask), int.MaxValue);
            }

            int count = 0;
            foreach (BattleSkill skill in skills.Where(skill => skill.Mastered && _skills.ContainsKey(skill.Id))
                         .OrderBy(skill => Position(skill).Group).ThenBy(skill => Position(skill).Slot).ThenBy(skill => skill.Id))
            {
                if (!IsCountedSpell(_skills[skill.Id]))
                    continue;
                // Native stores tiers 0..3; the remake exposes them as 1..4.
                if (skill.Level < 4)
                    break;
                count++;
            }
            return count;
        }

        private static bool IsCountedSpell(SkillInfo skill) => (int)skill.Type != 0 &&
            skill.ElementAttributes is { Count: 1 } && !skill.ElementAttributes.Contains(ObjectElementType.Water);
    }
}
#endif
