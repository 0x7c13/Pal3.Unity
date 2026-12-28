// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Battle;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Team;
    using UI.Party;
#if PAL3
    using Engine.Services;
    using GameSystems.Special;
#endif

    public sealed partial class MainMenu
    {
        internal void ShowSpells(PlayerActorId actor, int? selected = null, SpellGroup group = SpellGroup.All, bool field = false)
        {
            if (!CheckPartyMember(actor))
                return;
            _selectedActor = (int)actor;
            var team = _teamManager.GetActorsInMenuOrder();
            var menu = BeginPartyPage(team, actor);
            var spells = new SpellMenu();
#if PAL3
            var crafting = ServiceLocator.Instance.Get<CraftingManager>();
            var recipes = crafting.GetRecipesForEntry(false);
#endif
            spells.Read = () =>
            {
                var caster = team[menu.Selected];
#if PAL3
                int page = Array.FindIndex(recipes, recipe => recipe.Actor == (int)caster);
                spells.Craft = page < 0 ? null : (id, category, fieldOnly) =>
                    crafting.ShowCrafting(page, () => ShowSpells(caster, id, category, fieldOnly));
#endif
                var book = new List<Spell>();
                foreach (var entry in _progress.GetSkills((int)caster))
                {
                    if (!_progress.TryGetSkillInfo(entry.Id, out var info))
                        continue;
                    SpellDetails.SplitSkillDescription(info, out string description, out string effect);
                    var spell = new Spell
                    {
                        Id = entry.Id,
                        Name = entry.Name,
                        Group = SpellDetails.SkillGroup(info),
                        Range = SpellDetails.DescribeTargetRange(info.TargetRangeType, UseTraditionalChinese),
                        Single = info.TargetRangeType == TargetRangeType.FirstPartySingle,
                        Description = description,
                        Effect = effect,
                        Cost = SpellDetails.FormatSkillCostShort(info).Replace("气", T("气", "氣")).Replace("无", T("无", "無")),
                        Uses = SpellDetails.ShowSkillUses(entry.Id) ? entry.Uses : -1,
                        Affordable = menu.Members[menu.Selected].Current[1] >= info.SpConsumeValue &&
                            menu.Members[menu.Selected].Current[2] >= info.MpConsumeValue
                    };
                    if (spell.Group != SpellGroup.Technique)
                    {
                        spell.Elements = string.Join(" · ", info.ElementAttributes.Select(e => T("水火风雷土", "水火風雷土")[(int)e]));
                        spell.Rank = entry.Proficiency;
                        var steps = info.CumulativeUseThresholds;
                        if (steps != null && entry.Proficiency < Math.Min(4, steps.Length))
                        {
                            int start = steps[entry.Proficiency - 1];
                            int end = steps[entry.Proficiency];
                            spell.Remaining = Math.Max(0, end - entry.Uses);
                            spell.Progress = 1f - (float)spell.Remaining / Math.Max(1, end - start);
                        }
                        else
                            spell.Progress = 1;
                    }
                    if (_progress.TryGetFieldSkill(caster, entry.Id, out _))
                        FieldPreview(spell, info, menu, team);
                    else
                    {
                        BattleCostPreview(spell, info, menu);
                        spell.Status = T("仅限战斗", "僅限戰鬥");
                    }
                    if (info.NextSkillId > 0 && _progress.TryGetSkillInfo((int)info.NextSkillId, out var next))
                    {
                        string hint = T("后续仙术  ", "後續仙術  ") + next.Name;
                        if (spell.Field)
                            spell.Training = hint;
                        else
                            spell.Effect += "   ·   " + hint;
                    }
                    book.Add(spell);
                }
                foreach (var dual in book.Where(s => s.Group == SpellGroup.Dual))
                    dual.Training = SpellRecipe(book, dual.Id);
                return book;
            };

            spells.Cast = (spell, target) =>
            {
                var caster = team[menu.Selected];
                bool used = _progress.TryUseFieldSkill(caster, spell.Id, target.HasValue ? team[target.Value] : null,
                    out int rank, out string learned, out _);
                PlayUiFeedbackSfx(used ? SfxOk : SfxError);
                if (!used)
                    return (false, T("当前无法施放", "目前無法施放"), false);

                var before = menu.Members;
                menu.Members = team.Select(PartyCard).ToArray();
                menu.Money = _inventory.GetTotalMoney();
                menu.FieldStatus = PartyFieldStatus();
                string notice = spell.Name;
                if (rank > 0)
                    notice += $"  ·  Lv. {rank}";
                if (!string.IsNullOrEmpty(learned))
                    notice += T("  习得", "  習得") + learned;
                else if (rank == 0 && target is int index)
                {
                    var after = menu.Members[index].Current;
                    int hp = after[0] - before[index].Current[0];
                    int mp = after[2] - before[index].Current[2];
                    notice += "  ·  " + before[index].Name;
                    if (hp > 0)
                        notice += $"  精 +{hp}";
                    if (mp > 0)
                        notice += $"  神 +{mp}";
                }
                return (true, notice, rank > 0 || !string.IsNullOrEmpty(learned));
            };
            _party = SpellScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu, spells, selected, group, field);
        }

        private string SpellRecipe(List<Spell> book, int id)
        {
            foreach (var source in book)
            {
                if (!_progress.TryGetSkillInfo(source.Id, out var info) || info.CompositeSkillIds == null)
                    continue;
                int n = Array.IndexOf(info.CompositeSkillIds, (uint)id);
                if (n < 0 || !_progress.TryGetSkillInfo((int)info.CompositeRequiredSkillIds[n], out var other))
                    continue;
                return $"{source.Name} Lv. {info.CompositeRequiredCurrentSkillLevels[n]}  ＋  " +
                    $"{other.Name} Lv. {info.CompositeRequiredSkillLevels[n]}  ＋  角色 Lv. {info.CompositeRequiredActorLevels[n]}";
            }
            return null;
        }

        private void BattleCostPreview(Spell spell, SkillInfo info, PartyMenu menu)
        {
            var caster = menu.Members[menu.Selected];
#if PAL3A
            if (spell.Id == BattlePal3ARules.PengxuTransformSkill)
            {
                spell.Cost = T("需满气", "需滿氣");
                spell.Affordable = caster.Current[1] >= caster.Maximum[1];
                return;
            }
#endif
            switch (info.SpecialConsumeType)
            {
                case 10:
                    spell.ExtraCost = $"{info.SpecialConsumeValue} 文";
                    spell.Affordable &= menu.Money >= info.SpecialConsumeValue;
                    break;
                case 16:
                    spell.ExtraCost = T("蛊 ×1", "蠱 ×1");
                    spell.Affordable &= _inventory.HaveItem(BattlePal3ARules.GuInventoryItem);
                    break;
#if PAL3A
                case 0 when BattleSpecialRules.UsesAbsoluteHpCost("PAL3A", spell.Id):
                    spell.ExtraCost = $"精 {info.SpecialConsumeValue}";
                    spell.Affordable &= caster.Current[0] >= info.SpecialConsumeValue;
                    break;
#endif
            }
        }

        private void FieldPreview(Spell spell, SkillInfo info, PartyMenu menu, IReadOnlyList<PlayerActorId> team)
        {
            var caster = menu.Members[menu.Selected];
            bool cures = PlayerProgressManager.IsPoisonRecoveryTechnique(info);
            bool paid = PlayerProgressManager.IsMoneyRecoverySkill(info);
            int price = 0;
            spell.Targets = new (string, int, int, bool)[team.Count];
            for (int n = 0; n < team.Count; n++)
            {
                var member = menu.Members[n];
                if (cures)
                {
                    bool poisoned = _progress.GetRolePoison((int)team[n]) is { } poison &&
                        info.CombatStateImpactTypes.GetValueOrDefault(poison) == CombatStateImpactType.Remove;
                    spell.Targets[n] = (poisoned ? "解毒" : "未中毒", 0, 0, poisoned);
                    continue;
                }

                var hp = PlayerProgressManager.FieldRecoveryRange(info, caster.Level, ActorAttributeType.Hp,
                    member.Maximum[0] - member.Current[0]);
                var mp = PlayerProgressManager.FieldRecoveryRange(info, caster.Level, ActorAttributeType.Mp,
                    member.Maximum[2] - member.Current[2]);
                string gain = hp.Max > 0 ? Amount(hp) : T("已满", "已滿");
                if (mp.Max > 0)
                    gain = hp.Max > 0 ? $"精{Amount(hp)}\n神{Amount(mp)}" : "神" + Amount(mp);
                spell.Targets[n] = (gain, hp.Max, mp.Max, hp.Max > 0 || mp.Max > 0);
                if (paid)
                    price += hp.Max;
            }

            if (paid)
            {
                spell.Description = T("按实际恢复的精扣钱，每点 1 文。", "按實際恢復的精扣錢，每點 1 文。");
                if (price > 0)
                    spell.ExtraCost = $"{price} 文";
                spell.Affordable &= menu.Money >= Math.Max(price, info.SpecialConsumeValue);
            }
            else if (spell.Id == 326)
                spell.Description = T("战斗中回满精，场外恢复量取决于施术者等级。", "戰鬥中回滿精，場外恢復量取決於施術者等級。");
            else if (info.CombatStateImpactTypes?.GetValueOrDefault(ActorCombatStateType.Death) == CombatStateImpactType.Remove &&
                info.AttributeImpacts != null && Restores(ActorAttributeType.Hp) && Restores(ActorAttributeType.Mp))
                spell.Description = T("战斗中可使人复生，场外也可为队友恢复精、神。", "戰鬥中可使人復生，場外也可為隊友恢復精、神。");

            bool Restores(ActorAttributeType type) => info.AttributeImpacts.TryGetValue(type, out var impact) &&
                PlayerProgressManager.IsVitalRecovery(type, impact);

            int index = info.MpConsumeValue > 0 ? 2 : 1;
            int cost = index == 2 ? info.MpConsumeValue : info.SpConsumeValue;
            int current = caster.Current[index];
            string vital = index == 2 ? "神" : T("气", "氣");
            spell.Status = current < cost ? vital + "不足" :
                !spell.Affordable ? "至少需 " + Math.Max(price, info.SpecialConsumeValue) + " 文" :
                !spell.Usable ? (cures ? T("无人中毒", "無人中毒") : T("全队已满", "全隊已滿")) :
                $"{vital} {current} → {current - cost}";

            static string Amount((int Min, int Max) limits) => limits.Min == limits.Max
                ? $"+{limits.Max}" : $"+{limits.Min}–{limits.Max}";
        }
    }
}
