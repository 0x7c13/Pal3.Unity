// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Team
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Core.Primitives;

    public sealed partial class PlayerProgressManager
    {
        private const int MaximumMedicineLevel = 99;
        internal const float FieldEffectsDuration = 60f;
        internal const int LuringPowderItemId = 6405;

        [Flags]
        internal enum FieldEffects
        {
            None = 0,
            RepelDetection = 1,
            Evade = 2,
            RevealEnemyCount = 4,
            LureMoreMonsters = 8,
            ExperienceBoost = 16,
        }

        private const FieldEffects SupportedFieldEffects = FieldEffects.RepelDetection | FieldEffects.Evade |
            FieldEffects.LureMoreMonsters | FieldEffects.ExperienceBoost
#if PAL3
            | FieldEffects.RevealEnemyCount
#endif
            ;

        internal const float FieldPoisonDamageInterval = 4f;
        internal const float FieldPoisonTravelLimit = 1200f; // 100 original navigation tiles.
        private const int MoneyRecoverySkillId = Variant == "PAL3A" ? 4106 : 4102;
        private const int PoisonRecoverySkillId = Variant == "PAL3A" ? 4105 : 4203;

        internal bool TryGetFieldItem(int itemId, out GameItemInfo item)
        {
            if (!_items.TryGetValue(itemId, out item) ||
                item.PlaceOfUseType is not (PlaceOfUseType.OutOfCombat or PlaceOfUseType.Anywhere) ||
                !IsAllyRange(item.TargetRangeType))
            {
                return false;
            }

            if (item.Type == ItemType.Healing)
                return HasVitalEffect(item.AttributeImpacts) ||
                    item.CombatStates?.Any(effect => IsPoison(effect.Key) && effect.Value.Value >= 2) == true;
            if (item.Type != ItemType.Treasure)
                return false;

            if (GetFieldItemEffect(itemId) != FieldEffects.None)
                return item.TargetRangeType == TargetRangeType.FirstPartyAll;

            if (item.TargetRangeType != TargetRangeType.FirstPartySingle)
                return false;

            int taughtSkill = GetTaughtSkill(item.ItemSpecialType);
            return item.ItemSpecialType == ItemSpecialType.LevelIncrease ||
                (taughtSkill > 0 && _skills.ContainsKey(taughtSkill)) ||
                item.AttributeImpacts?.Any(effect => IsPermanentBoost(effect.Key, effect.Value)) == true;
        }

        internal bool TryGetFieldSkill(PlayerActorId caster, int id, out SkillInfo skill)
        {
            if (!_skills.TryGetValue(id, out skill) || !_team.IsActorInTeam(caster) ||
                !Get((int)caster).SkillUses.ContainsKey(id) || !IsAllyRange(skill.TargetRangeType))
            {
                return false;
            }

            // 五毒归元 is available from the field technique list despite its GDB field flag.
            if (IsPoisonRecoveryTechnique(skill))
                return skill.ApplicableActors?.Contains(caster) == true &&
                    skill.CombatStateImpactTypes?.Any(effect =>
                        IsPoison(effect.Key) && effect.Value == CombatStateImpactType.Remove) == true;

            if (!HasVitalEffect(skill.AttributeImpacts))
                return false;

            // Both original field menus let the protagonist cast this technique despite the GDB flag.
            if (IsMoneyRecoverySkill(skill))
                return skill.ApplicableActors?.Contains(caster) == true;

            // The original technique list checks learned healing techniques independently of the spell field flag.
            return skill.SpecialConsumeType == -1 &&
                (skill.IsUsableOutsideCombat != 0 ||
                    (skill.Type == SkillType.Technique && skill.ApplicableActors?.Contains(caster) == true));
        }

        internal bool IsCorpse(int id) => _items.TryGetValue(id, out var item) && item.Type == ItemType.Corpse;

        internal List<int> CorpseHistoryFromBag(IEnumerable<KeyValuePair<int, int>> items) =>
            items.Where(item => item.Value > 0 && IsCorpse(item.Key)).Select(item => item.Key).ToList();

        internal bool TryGetSkillInfo(int id, out SkillInfo skill) => _skills.TryGetValue(id, out skill);

        internal bool CanUseFieldItem(int itemId, PlayerActorId? target) =>
            TryPreviewFieldItem(itemId, target, out _);

        internal bool TryPreviewFieldItem(int itemId, PlayerActorId? target, out int[] after)
        {
            after = null;
            if (!TryGetFieldItem(itemId, out var item) || _inventory.GetQuantity(itemId) == 0)
                return false;

            if (GetFieldItemEffect(itemId) != FieldEffects.None)
                return !target.HasValue;

            int taughtSkill = GetTaughtSkill(item.ItemSpecialType);
            if (taughtSkill != 0)
                return CanLearnFieldSkill(taughtSkill, target);
            if (CanUsePermanentItem(item, target))
                return true;
            var changes = ItemRecovery(item, target);
            if (target.HasValue)
                changes.TryGetValue(target.Value, out after);
            return changes.Count > 0 || FieldItemPoisonTargets(item, target).Any();
        }

        // Quick recovery is strictly single-target. Use the same clamped plan as the actual item use.
        internal bool TryPreviewMedicine(int id, PlayerActorId actor, out GameItemInfo item, out int[] after)
        {
            after = null;
            return _items.TryGetValue(id, out item) && item.Type == ItemType.Healing &&
                item.TargetRangeType == TargetRangeType.FirstPartySingle &&
                TryPreviewFieldItem(id, actor, out after);
        }

        internal bool TryUseFieldItem(int itemId, PlayerActorId? target)
        {
            if (!TryGetFieldItem(itemId, out var item))
                return false;
#if PAL3A
            FlushPendingRareChestLevels();
#endif

            FieldEffects effect = GetFieldItemEffect(itemId);
            if (effect != FieldEffects.None)
            {
                if (target.HasValue || !_inventory.TryTake(itemId, 1))
                    return false;

                ActorProgress protagonist = Get(0);
                RecalculatePartyAttributes(clampVitals: true);
                protagonist.ActiveFieldEffects = GetActiveFieldEffects(protagonist) | effect;
                protagonist.FieldExperienceBoostRemaining = FieldEffectsDuration;
                return true;
            }

            int taughtSkill = GetTaughtSkill(item.ItemSpecialType);
            if (taughtSkill != 0)
            {
                if (!CanLearnFieldSkill(taughtSkill, target) || !_inventory.TryTake(itemId, 1))
                    return false;

                Get((int)target.Value).SkillUses.Add(taughtSkill, 0);
                RecalculatePartyAttributes(clampVitals: true);
                return true;
            }

            bool applyBoost = CanUsePermanentItem(item, target);
            var changes = ItemRecovery(item, target);
            var poisonTargets = FieldItemPoisonTargets(item, target).ToArray();
            if ((!applyBoost && changes.Count == 0 && poisonTargets.Length == 0) || !_inventory.TryTake(itemId, 1))
                return false;

            ApplyFieldVitals(changes);
            foreach (PlayerActorId actor in poisonTargets)
                Get((int)actor).SetFieldPoison(null);
            if (applyBoost)
                ApplyPermanentItem((int)target.Value, item);
            RecalculatePartyAttributes(clampVitals: true);
#if PAL3A
            FieldItemUsed?.Invoke(itemId);
#endif
            return true;
        }

        private static FieldEffects GetFieldItemEffect(int itemId) => itemId switch
        {
            6402 => FieldEffects.RepelDetection,
#if PAL3
            6403 => FieldEffects.RevealEnemyCount,
#endif
            6404 => FieldEffects.Evade,
            LuringPowderItemId => FieldEffects.LureMoreMonsters,
            6406 => FieldEffects.ExperienceBoost,
            _ => FieldEffects.None,
        };

        // The original shares one timer between the protagonist's field effect flags.
        private static FieldEffects GetActiveFieldEffects(ActorProgress protagonist)
        {
            if (protagonist.FieldExperienceBoostRemaining <= 0f)
                return FieldEffects.None;

            // Earlier saves store only the remaining duration of 神炼水.
            return protagonist.ActiveFieldEffects == FieldEffects.None
                ? FieldEffects.ExperienceBoost
                : protagonist.ActiveFieldEffects;
        }

        internal bool HasFieldEffect(FieldEffects effect) => (GetActiveFieldEffects(Get(0)) & effect) != 0;

        internal uint GetContactEncounterCount(uint authoredCount) =>
            HasFieldEffect(FieldEffects.LureMoreMonsters) ? 6u : Math.Clamp(authoredCount, 1u, 6u);

        internal bool HasFieldExperienceBoost => HasFieldEffect(FieldEffects.ExperienceBoost);

        internal bool TryGetActiveFieldEffects(out FieldEffects effects, out float remainingSeconds)
        {
            if (!_progress.TryGetValue(0, out ActorProgress protagonist) ||
                !(protagonist.FieldExperienceBoostRemaining > 0f))
            {
                effects = FieldEffects.None;
                remainingSeconds = 0f;
                return false;
            }

            effects = GetActiveFieldEffects(protagonist) & SupportedFieldEffects;
            if (effects == FieldEffects.None)
            {
                remainingSeconds = 0f;
                return false;
            }

            remainingSeconds = Math.Clamp(protagonist.FieldExperienceBoostRemaining, 0f, FieldEffectsDuration);
            return true;
        }

        internal void UpdateFieldExperienceBoost(float elapsed)
        {
            ActorProgress protagonist = Get(0);
            if (protagonist.FieldExperienceBoostRemaining <= 0f)
                return;

            protagonist.FieldExperienceBoostRemaining = Math.Max(0f, protagonist.FieldExperienceBoostRemaining - elapsed);
            if (protagonist.FieldExperienceBoostRemaining == 0f)
                protagonist.ActiveFieldEffects = FieldEffects.None;
        }

        private static bool IsValidFieldEffects(int actorId, ActorProgress progress)
        {
            float remaining = progress.FieldExperienceBoostRemaining;
            FieldEffects effects = progress.ActiveFieldEffects;
            return remaining is >= 0f and <= FieldEffectsDuration &&
                (effects & ~SupportedFieldEffects) == 0 &&
                (actorId == 0 || remaining == 0f) &&
                (remaining != 0f || effects == FieldEffects.None);
        }

        internal ActorCombatStateType? GetFieldPoison(int actorId) => Get(actorId).FieldPoison;

        internal ActorCombatStateType? GetRolePoison(int actorId) => Get(actorId).RolePoison;

        // Both games keep a poison flag per role but only one timer in the scene locale.
        // SetCtrl carries that timer across equal poisons and otherwise starts at counter 1.
        internal void TransferFieldPoison(int previous, int current)
        {
            _progress.TryGetValue(previous, out ActorProgress from);
            if (previous == current)
            {
                // Native 204 still calls SetCtrl for the same leader. Keep a
                // matching timer, but re-read a different role flag once.
                if (from != null && from.RolePoison != from.FieldPoison)
                    ResetTimer(from);
                return;
            }

            if (_progress.TryGetValue(current, out ActorProgress to))
            {
                // SetCtrl reads the incoming role's fightstate, even if a
                // saved locale on that actor still names another poison.
                ResetTimer(to);
                if (to.FieldPoison.HasValue && from?.FieldPoison == to.FieldPoison)
                {
                    to.FieldPoisonCounter = from.FieldPoisonCounter;
                    to.FieldPoisonDistance = from.FieldPoisonDistance;
                    to.FieldPoisonLastPosition = from.FieldPoisonLastPosition;
                    to.FieldPoisonLastHurt = from.FieldPoisonLastHurt;
                    to.FieldPoisonTime = from.FieldPoisonTime;
                }
            }

            // Keep the outgoing locale intact until its timer has been copied.
            if (from?.FieldPoison != null || from?.NativeRolePoison != null)
                ResetTimer(from);

            static void ResetTimer(ActorProgress actor)
            {
                actor.SetFieldPoison(actor.RolePoison);
                if (actor.FieldPoison.HasValue)
                    actor.FieldPoisonCounter = 1;
            }
        }

        internal void ClearFieldPoisonPosition(int actorId)
        {
            if (_progress.TryGetValue(actorId, out ActorProgress progress))
                progress.FieldPoisonLastPosition = null;
        }

        internal (bool Acquired, int Lost, bool FirstHit) UpdateFieldPoisonPosition(
            PlayerActorId actor, FloorType floor, float elapsed, GameBoxVector3 position)
        {
            if (!_team.IsActorInTeam(actor))
                return default;

            ActorProgress progress = Get((int)actor);
            // Native role coordinates are planar. Elevation belongs to the rendered pose.
            position.Y = 0;
            float distance = 0f;
            if (progress.FieldPoisonLastPosition is { } last)
            {
                float dx = position.X - last.X;
                float dz = position.Z - last.Z;
                distance = MathF.Sqrt(dx * dx + dz * dz);
            }
            var result = ApplyFieldPoison((int)actor, progress, floor, elapsed, distance);
            if (progress.FieldPoison.HasValue)
                progress.FieldPoisonLastPosition = position;
            return result;
        }

        internal bool UpdateFieldPoison(PlayerActorId actor, FloorType floor, float elapsed, float distance) =>
            _team.IsActorInTeam(actor) && ApplyFieldPoison((int)actor, Get((int)actor), floor, elapsed, distance).Acquired;

        private (bool Acquired, int Lost, bool FirstHit) ApplyFieldPoison(
            int actorId, ActorProgress progress, FloorType floor, float elapsed, float distance)
        {
            ActorCombatStateType? terrainPoison = floor switch
            {
                FloorType.Wet => ActorCombatStateType.PoisonWater,
                FloorType.Wetland => ActorCombatStateType.PoisonWind,
                FloorType.Rock1 => ActorCombatStateType.PoisonFire,
                _ => null,
            };
            bool acquired = terrainPoison.HasValue && terrainPoison != progress.FieldPoison;
            if (acquired)
                progress.SetFieldPoison(terrainPoison);

            if (progress.FieldPoison is not { } poison)
                return default;

            int lost = 0;
            bool firstHit = acquired || progress.FieldPoisonCounter == 0;
            if (!firstHit)
                progress.FieldPoisonTime += elapsed;
            if (!acquired)
                progress.FieldPoisonDistance += distance;

            bool hit = firstHit || progress.FieldPoisonTime >= FieldPoisonDamageInterval;
            if (hit)
            {
                const int hp = (int)ActorAttributeType.Hp;
                var (current, maximum) = GetHp(actorId);
                if (poison == ActorCombatStateType.PoisonEarth)
                {
                    // An explicit zero is a valid native accumulator. Only legacy saves lack a counter.
                    progress.FieldPoisonLastHurt = firstHit || progress.FieldPoisonCounter == null
                        ? maximum * 0.5f
                        : Math.Min(float.MaxValue, progress.FieldPoisonLastHurt * 1.5f);
                }
                int damage = poison switch
                {
                    ActorCombatStateType.PoisonWind when firstHit => current - Math.Max(1, current / 2),
                    ActorCombatStateType.PoisonThunder when firstHit => maximum / 2 + maximum % 2,
                    ActorCombatStateType.PoisonWind or ActorCombatStateType.PoisonThunder => 1,
                    ActorCombatStateType.PoisonWater => maximum / 2 + maximum % 2,
                    ActorCombatStateType.PoisonFire => (int)(maximum * 0.05f),
                    ActorCombatStateType.PoisonEarth => progress.FieldPoisonLastHurt >= current
                        ? current : (int)progress.FieldPoisonLastHurt,
                    _ => 0,
                };
                if (maximum > 0)
                {
                    int remaining = Math.Max(1, current - damage);
                    progress.AttributeOverrides[hp] = remaining;
                    lost = Math.Max(0, current - remaining);
                }
                progress.FieldPoisonTime = 0f;
            }

            // Retain the missing-counter marker across intermediate saves until the next tick.
            if (progress.FieldPoisonCounter is { } counter)
                progress.FieldPoisonCounter = counter == int.MaxValue ? counter : counter + 1;
            else if (hit)
                progress.FieldPoisonCounter = 1;
            if (progress.FieldPoisonDistance >= FieldPoisonTravelLimit)
                progress.SetFieldPoison(null);
            return (acquired, lost, firstHit);
        }

        private IEnumerable<PlayerActorId> FieldItemPoisonTargets(GameItemInfo item, PlayerActorId? target)
        {
            if (item.CombatStates == null)
                return Array.Empty<PlayerActorId>();

            return FieldPoisonTargets(item.TargetRangeType, target, poison =>
                item.CombatStates.TryGetValue(poison, out ItemCombatStateValue effect) && effect.Value >= 2);
        }

        // Single-target previews already know the actor. Only party-wide effects need formation order.
        private IEnumerable<PlayerActorId> FieldTargets(TargetRangeType range, PlayerActorId? target)
        {
            if (range == TargetRangeType.FirstPartyAll)
            {
                foreach (var actor in _team.GetActorsInTeam())
                    yield return actor;
            }
            else if (target is { } member && _team.IsActorInTeam(member))
                yield return member;
        }

        private IEnumerable<PlayerActorId> FieldPoisonTargets(TargetRangeType range, PlayerActorId? target,
            Func<ActorCombatStateType, bool> removesPoison)
        {
            foreach (PlayerActorId actor in FieldTargets(range, target))
            {
                if (GetRolePoison((int)actor) is { } poison && removesPoison(poison))
                {
                    yield return actor;
                }
            }
        }

        private static bool IsPoison(ActorCombatStateType state) =>
            state is >= ActorCombatStateType.PoisonWind and <= ActorCombatStateType.PoisonEarth;

        private static bool IsValidFieldPoison(ActorProgress state)
        {
            if (state.NativeRolePoison is int role && role != NoNativePoison && !IsPoison((ActorCombatStateType)role))
                return false;
            return state.FieldPoison is { } poison
                ? IsPoison(poison) && state.FieldPoisonCounter is null or >= 0 &&
                    state.FieldPoisonLastHurt is >= 0f and <= float.MaxValue &&
                    (poison == ActorCombatStateType.PoisonEarth || state.FieldPoisonLastHurt == 0f) &&
                    state.FieldPoisonTime is >= 0f and < FieldPoisonDamageInterval &&
                    (state.FieldPoisonLastPosition is not { } last ||
                        (float.IsFinite(last.X) && float.IsFinite(last.Y) && float.IsFinite(last.Z))) &&
                    state.FieldPoisonDistance is >= 0f and < FieldPoisonTravelLimit
                : state.FieldPoisonLastPosition == null &&
                    state.FieldPoisonCounter == null && state.FieldPoisonLastHurt == 0f &&
                    state.FieldPoisonTime == 0f && state.FieldPoisonDistance == 0f;
        }

        internal bool CanUseFieldSkill(PlayerActorId caster, int id, PlayerActorId? target)
        {
            return TryGetFieldSkill(caster, id, out var skill) &&
                PlanFieldSkill(caster, skill, target, out _, out _) != null;
        }

        internal bool TryUseFieldSkill(PlayerActorId caster, int id, PlayerActorId? target,
            out int improvedRank, out string learnedSkill, out PlayerActorId[] effectTargets)
        {
            improvedRank = 0;
            learnedSkill = null;
            effectTargets = Array.Empty<PlayerActorId>();
#if PAL3A
            FlushPendingRareChestLevels();
#endif
            if (!TryGetFieldSkill(caster, id, out var skill))
                return false;

            var changes = PlanFieldSkill(caster, skill, target, out int moneyCost,
                out PlayerActorId[] poisonTargets, rollPower: true);
            if (changes == null || (moneyCost > 0 && !_inventory.TrySpendMoney(moneyCost)))
                return false;

            // MagicUI checks recipients before adding the caster's costs. 洒金笺 alone
            // checks for missing HP after healing (PAL3A 0x486118, 0x486533).
            effectTargets = moneyCost > 0
                ? changes.Keys.Where(actor => changes[actor][(int)ActorAttributeType.Hp] <
                    GetMaximumAttributes((int)actor)[(int)ActorAttributeType.Hp]).ToArray()
                : changes.Keys.Union(poisonTargets).ToArray();

            if (!changes.TryGetValue(caster, out int[] source))
            {
                source = GetCurrentAttributes((int)caster);
                changes.Add(caster, source);
            }
            source[(int)ActorAttributeType.Sp] -= Math.Max(0, skill.SpConsumeValue);
            source[(int)ActorAttributeType.Mp] -= Math.Max(0, skill.MpConsumeValue);
            ApplyFieldVitals(changes);
            foreach (PlayerActorId actor in poisonTargets)
                Get((int)actor).SetFieldPoison(null);

            ActorProgress progress = Get((int)caster);
            const int finalFieldRank = 4;
            int previousRank = GetSkillProficiency(progress, id, skill);
            int limit = Variant == "PAL3A" ? ushort.MaxValue : byte.MaxValue;
            if (progress.SkillUses[id] < limit)
                progress.SkillUses[id]++;
            int rank = GetSkillProficiency(progress, id, skill);
            if (rank > previousRank)
                improvedRank = rank;

            // Both field menus compare the zero-based tier. Battle settlement compares the displayed rank.
            if (improvedRank == finalFieldRank &&
                skill.NextSkillId is > 0 and <= int.MaxValue &&
                _skills.TryGetValue((int)skill.NextSkillId, out var next) &&
                (next.ApplicableActors == null || next.ApplicableActors.Contains(caster)) &&
                progress.Level >= skill.LearningActorLevel &&
                rank - 1 >= skill.NextSkillRequiredProficiency &&
                progress.SkillUses.TryAdd((int)skill.NextSkillId, 0))
            {
                learnedSkill = next.Name;
            }
            return true;
        }

        private bool HasFieldSkillCost(PlayerActorId caster, SkillInfo skill)
        {
            int[] current = GetCurrentAttributes((int)caster);
            return current[(int)ActorAttributeType.Sp] >= Math.Max(0, skill.SpConsumeValue) &&
                current[(int)ActorAttributeType.Mp] >= Math.Max(0, skill.MpConsumeValue);
        }

        internal static int GetTaughtSkill(ItemSpecialType type) => type switch
        {
            ItemSpecialType.LearnFireMagic => 306,
            ItemSpecialType.LearnThunderMagic => 311,
            ItemSpecialType.LearnWindMagic => 301,
            ItemSpecialType.LearnWaterMagic => 316,
            ItemSpecialType.LearnEarthMagic => 321,
            _ => 0,
        };

        private bool CanLearnFieldSkill(int skillId, PlayerActorId? target)
        {
            return target is { } actor && _team.IsActorInTeam(actor) &&
                _skills.TryGetValue(skillId, out SkillInfo skill) &&
                skill.ApplicableActors?.Contains(actor) == true &&
                !Get((int)actor).SkillUses.ContainsKey(skillId);
        }

        private bool CanUsePermanentItem(GameItemInfo item, PlayerActorId? target)
        {
            if (item.Type != ItemType.Treasure || target is not { } actor || !_team.IsActorInTeam(actor))
                return false;

            ActorProgress progress = Get((int)actor);
            if (item.ItemSpecialType == ItemSpecialType.LevelIncrease)
                return progress.Level < MaximumMedicineLevel;

            int[] adjustments = progress.BaseAttributeAdjustments;
            return item.AttributeImpacts?.Any(effect => IsPermanentBoost(effect.Key, effect.Value) &&
                (adjustments == null || adjustments[(int)effect.Key] < MaximumBaseAttributeAdjustment)) == true;
        }

        private void ApplyPermanentItem(int actorId, GameItemInfo item)
        {
            int[] vitals = GetCurrentAttributes(actorId);
            ActorProgress progress = Get(actorId);
            if (item.ItemSpecialType == ItemSpecialType.LevelIncrease)
            {
                progress.Level++;
#if PAL3A
                progress.Experience = MinimumExperience(progress.Level);
                LearnTechniquesForLevel(actorId, progress);
                // PAL3A restores the new level's loadout vitals before applying persistent bonuses.
                vitals = CalculateMaximumAttributes(actorId, progress, includePermanentBonuses: false);
                Array.Clear(progress.AttributeOverrides, 0, progress.AttributeOverrides.Length);
#endif
            }
            else
            {
                int[] adjustments = progress.BaseAttributeAdjustments ??= new int[12];
                foreach ((ActorAttributeType attribute, AttributeImpact impact) in item.AttributeImpacts)
                {
                    if (IsPermanentBoost(attribute, impact))
                        adjustments[(int)attribute] = (int)Math.Min(MaximumBaseAttributeAdjustment,
                            (long)adjustments[(int)attribute] + impact.Value);
                }
            }
            InvalidateAttributes(progress);

            int[] maximum = MaximumAttributes(actorId, progress);
            for (int index = 0; index < 3; index++)
                progress.AttributeOverrides[index] = Math.Clamp(vitals[index], 0, Math.Max(0, maximum[index]));
        }

        private static bool IsPermanentBoost(ActorAttributeType attribute, AttributeImpact impact) =>
            attribute is >= ActorAttributeType.Hp and <= ActorAttributeType.Earth &&
            impact.Type == AttributeImpactType.IncreaseMax && impact.Value > 0;

        private Dictionary<PlayerActorId, int[]> ItemRecovery(GameItemInfo item, PlayerActorId? target)
        {
            bool revives = item.CombatStates?.TryGetValue(ActorCombatStateType.Death, out var death) == true && death.Value == 2;
            return PlanRecovery(item.TargetRangeType, item.AttributeImpacts, target, revives);
        }

        private Dictionary<PlayerActorId, int[]> PlanFieldSkill(PlayerActorId caster, SkillInfo skill,
            PlayerActorId? target, out int moneyCost, out PlayerActorId[] poisonTargets, bool rollPower = false)
        {
            moneyCost = 0;
            poisonTargets = Array.Empty<PlayerActorId>();
            if (!HasFieldSkillCost(caster, skill))
                return null;

            int level = FieldSkillLevel(skill, GetLevel((int)caster));
            if (IsMoneyRecoverySkill(skill))
            {
                var changes = PlanMoneyRecovery(level, out moneyCost);
                return moneyCost > 0 && _inventory != null &&
                    _inventory.GetTotalMoney() >= Math.Max(moneyCost, skill.SpecialConsumeValue)
                    ? changes
                    : null;
            }

            bool revives = skill.CombatStateImpactTypes?.GetValueOrDefault(ActorCombatStateType.Death) == CombatStateImpactType.Remove;
            var recovery = PlanRecovery(skill.TargetRangeType, skill.AttributeImpacts, target, revives, level, rollPower);
            if (IsPoisonRecoveryTechnique(skill))
            {
                poisonTargets = FieldPoisonTargets(skill.TargetRangeType, target, poison =>
                    skill.CombatStateImpactTypes.GetValueOrDefault(poison) == CombatStateImpactType.Remove).ToArray();
            }
            return recovery.Count > 0 || poisonTargets.Length > 0 ? recovery : null;
        }

        private static int FieldSkillLevel(SkillInfo skill, int level)
        {
#if PAL3A
            // MagicUI 0x4862c3 adds one only on the single-target path.
            if (skill.TargetRangeType == TargetRangeType.FirstPartySingle)
                return level + 1;
#endif
            return level;
        }

        // Forecasts never advance the random stream. Actual casts still validate and roll in PlanFieldSkill.
        internal static (int Min, int Max) FieldRecoveryRange(SkillInfo skill, int level, ActorAttributeType attribute, int missing)
        {
            if (missing <= 0)
                return default;
            if (IsMoneyRecoverySkill(skill) && attribute == ActorAttributeType.Hp)
            {
                int amount = Math.Min(missing, MoneyRecoveryLimit(level));
                return (amount, amount);
            }
            if (skill.AttributeImpacts == null || !skill.AttributeImpacts.TryGetValue(attribute, out var impact) ||
                !IsVitalRecovery(attribute, impact))
                return default;

            var (power, spread) = FieldSpellPower(impact.Value, FieldSkillLevel(skill, level));
            if (spread == 0)
                return default;
            return ((int)Math.Min(missing, power - spread + 1), (int)Math.Min(missing, power + spread - 1));
        }

        internal static bool IsPoisonRecoveryTechnique(SkillInfo skill) =>
            skill.Id == PoisonRecoverySkillId && skill.Type == SkillType.Technique &&
            skill.SpecialConsumeType == -1 && skill.TargetRangeType == TargetRangeType.FirstPartySingle;

        internal static bool IsMoneyRecoverySkill(SkillInfo skill) =>
            skill.Id == MoneyRecoverySkillId && skill.SpecialConsumeType == 10 &&
            skill.SpecialConsumeImpactType == AttributeImpactType.Absolute &&
            skill.TargetRangeType == TargetRangeType.FirstPartyAll;

        private static int MoneyRecoveryLimit(int level) => 40 + 2 * level;

        private Dictionary<PlayerActorId, int[]> PlanMoneyRecovery(int level, out int moneyCost)
        {
            var changes = new Dictionary<PlayerActorId, int[]>();
            int recoverableHp = MoneyRecoveryLimit(level);
            const int hp = (int)ActorAttributeType.Hp;
            moneyCost = 0;

            // The field technique includes every active party member, even at zero HP.
            foreach (PlayerActorId actor in _team.GetActorsInTeam())
            {
                int[] current = GetCurrentAttributes((int)actor);
                int maximum = GetMaximumAttributes((int)actor)[hp];
                int currentHp = Math.Max(0, current[hp]);
                int recovered = Math.Min(maximum - currentHp, recoverableHp);
                if (recovered <= 0)
                    continue;

                current[hp] = currentHp + recovered;
                changes.Add(actor, current);
                moneyCost += recovered;
            }

            return changes;
        }

        private Dictionary<PlayerActorId, int[]> PlanRecovery(TargetRangeType range,
            Dictionary<ActorAttributeType, AttributeImpact> effects, PlayerActorId? target, bool revives,
            int? casterLevel = null, bool rollPower = false)
        {
            var result = new Dictionary<PlayerActorId, int[]>();
            if (effects == null)
                return result;

            foreach (PlayerActorId actor in FieldTargets(range, target))
            {
                int[] current = GetCurrentAttributes((int)actor);
                int[] maximum = MaximumAttributes((int)actor, Get((int)actor));
                bool affected = false;
                foreach ((ActorAttributeType attribute, AttributeImpact impact) in effects)
                {
                    if (!IsVitalRecovery(attribute, impact))
                        continue;

                    int index = (int)attribute;
                    if (current[index] >= maximum[index])
                        continue;

                    long delta;
                    if (casterLevel is { } level)
                    {
                        // Field spells use raw power even if the battle effect is a percentage.
                        delta = rollPower ? RollFieldSpellPower(impact.Value, level) : 0;
                        affected = true;
                    }
                    else
                    {
                        delta = impact.Type switch
                        {
                            AttributeImpactType.RecoverToMax => maximum[index],
                            AttributeImpactType.Percentage => (long)MathF.Round(maximum[index] * (float)impact.Value * 0.01f),
                            _ => impact.Value,
                        };
                    }
                    if (revives && index == (int)ActorAttributeType.Hp && current[index] <= 0)
                        delta = Math.Max(1, delta);

                    int updated = (int)Math.Min(Math.Max(0, maximum[index]), Math.Max(0, current[index]) + delta);
                    if (updated > current[index])
                    {
                        affected = true;
                        current[index] = updated;
                    }
                }
                if (affected)
                    result.Add(actor, current);
            }

            return result;
        }

        private static (long Amount, int Spread) FieldSpellPower(int power, int level)
        {
            long amount = (long)(power * (level / 20f) * 1.5f);
            return (amount, (int)MathF.Round(amount * 0.1f));
        }

        private static long RollFieldSpellPower(int power, int level)
        {
            var (amount, spread) = FieldSpellPower(power, level);
            if (spread == 0)
                return 0;

            int variation = UnityEngine.Random.Range(0, spread);
            return UnityEngine.Random.Range(0, 2) == 0 ? amount - variation : amount + variation;
        }

        private void ApplyFieldVitals(Dictionary<PlayerActorId, int[]> changes)
        {
            foreach ((PlayerActorId actor, int[] values) in changes)
            {
                ActorProgress progress = Get((int)actor);
                for (int index = 0; index < 3; index++)
                    progress.AttributeOverrides[index] = values[index];
            }
        }

        private static bool IsAllyRange(TargetRangeType range) =>
            range is TargetRangeType.FirstPartySingle or TargetRangeType.FirstPartyAll;

        private static bool HasVitalEffect(Dictionary<ActorAttributeType, AttributeImpact> effects) =>
            effects?.Any(effect => IsVitalRecovery(effect.Key, effect.Value)) == true;

        internal static bool IsVitalRecovery(ActorAttributeType attribute, AttributeImpact impact) =>
            attribute is >= ActorAttributeType.Hp and <= ActorAttributeType.Mp &&
            impact.Type is AttributeImpactType.Absolute or AttributeImpactType.Percentage or AttributeImpactType.RecoverToMax &&
            (impact.Value > 0 || impact.Type == AttributeImpactType.RecoverToMax);
    }
}
