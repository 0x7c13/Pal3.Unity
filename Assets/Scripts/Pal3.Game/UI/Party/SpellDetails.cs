// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;

    internal static class SpellDetails
    {
        internal static void SplitSkillDescription(SkillInfo info, out string longDescription, out string shortEffect)
        {
            string raw = (info.Description ?? string.Empty).Replace("\\n", "\n").Trim();
            int separatorIndex = raw.IndexOf('$');
            if (separatorIndex >= 0)
            {
                string narrative = raw.Substring(0, separatorIndex).Trim();
                string summary = raw.Substring(separatorIndex + 1).Replace("$", " ").Replace("\r", string.Empty).Replace("\n", " ").Trim();
                longDescription = ItemDetails.FormatDescription(narrative);
                shortEffect = string.IsNullOrWhiteSpace(summary)
                    ? BuildSkillShortEffectFallback(info)
                    : summary;
                return;
            }

            longDescription = ItemDetails.FormatDescription(raw);
            shortEffect = BuildSkillShortEffectFallback(info);
        }

        private static string BuildSkillShortEffectFallback(SkillInfo info)
        {
            var parts = new List<string>();
            string rangeShort = info.TargetRangeType switch
            {
                TargetRangeType.FirstPartySingle or TargetRangeType.EnemyPartySingle => "单",
                TargetRangeType.FirstPartyAll or TargetRangeType.EnemyPartyAll => "全",
                TargetRangeType.EnemyPartyOneRow => "一排",
                TargetRangeType.EnemyPartyOneColumn => "一列",
                _ => string.Empty,
            };
            if (!string.IsNullOrEmpty(rangeShort))
            {
                parts.Add(rangeShort);
            }

            if (info.AttributeImpacts != null)
            {
                void AppendImpact(ActorAttributeType attr, string label)
                {
                    if (!info.AttributeImpacts.TryGetValue(attr, out AttributeImpact impact))
                    {
                        return;
                    }

                    if (impact.Type == AttributeImpactType.RecoverToMax)
                    {
                        parts.Add($"{label}回满");
                        return;
                    }

                    if (impact.Value == 0)
                    {
                        return;
                    }

                    string sign = impact.Value > 0 ? "+" : string.Empty;
                    string suffix = impact.Type == AttributeImpactType.Percentage ? "%" : string.Empty;
                    parts.Add($"{label}{sign}{impact.Value}{suffix}");
                }

                AppendImpact(ActorAttributeType.Hp, "精");
                AppendImpact(ActorAttributeType.Sp, "气");
                AppendImpact(ActorAttributeType.Mp, "神");
                AppendImpact(ActorAttributeType.Attack, "武");
                AppendImpact(ActorAttributeType.Defense, "防");
                AppendImpact(ActorAttributeType.Speed, "速");
                AppendImpact(ActorAttributeType.Luck, "运");
            }

            if (parts.Count <= 1)
            {
                return $"{DescribeSkillCategory(info)} · {DescribeTargetRange(info.TargetRangeType)}";
            }

            return string.Join(" ", parts);
        }

        internal static SpellGroup SkillGroup(SkillInfo info)
        {
            if (info.Type is SkillType.Technique or SkillType.WeaponMagic || !(info.ElementAttributes?.Count > 0))
                return SpellGroup.Technique;
            if (info.ElementAttributes.Count > 1)
                return SpellGroup.Dual;
            return info.ElementAttributes.First() switch
            {
                ObjectElementType.Water => SpellGroup.Water,
                ObjectElementType.Fire => SpellGroup.Fire,
                ObjectElementType.Wind => SpellGroup.Wind,
                ObjectElementType.Thunder => SpellGroup.Thunder,
                ObjectElementType.Earth => SpellGroup.Earth,
                _ => SpellGroup.Technique
            };
        }

        private static string DescribeSkillCategory(SkillInfo info)
        {
            if (info.Type == SkillType.Technique)
            {
                return "特技";
            }

            if (info.Type == SkillType.WeaponMagic)
            {
                return "武器技";
            }

            int count = info.ElementAttributes?.Count ?? 0;
            if (count >= 2)
            {
                return "双属性仙术";
            }

            if (count == 1)
            {
                return info.ElementAttributes.First() switch
                {
                    ObjectElementType.Water => "水系仙术",
                    ObjectElementType.Fire => "火系仙术",
                    ObjectElementType.Wind => "风系仙术",
                    ObjectElementType.Thunder => "雷系仙术",
                    ObjectElementType.Earth => "土系仙术",
                    _ => "仙术",
                };
            }

            return "仙术";
        }

        internal static string DescribeTargetRange(TargetRangeType range, bool traditional = false)
        {
            return range switch
            {
                TargetRangeType.FirstPartySingle => traditional ? "我方單體" : "我方单体",
                TargetRangeType.FirstPartyAll => traditional ? "我方全體" : "我方全体",
                TargetRangeType.EnemyPartySingle => traditional ? "敵方單體" : "敌方单体",
                TargetRangeType.EnemyPartyAll => traditional ? "敵方全體" : "敌方全体",
                TargetRangeType.EnemyPartyOneRow => traditional ? "敵方一排" : "敌方一排",
                TargetRangeType.EnemyPartyOneColumn => traditional ? "敵方一列" : "敌方一列",
                _ => traditional ? "單體" : "单体",
            };
        }

        internal static string FormatSkillCostShort(SkillInfo info)
        {
            if (info.MpConsumeValue > 0 && info.SpConsumeValue > 0)
            {
                return $"气{info.SpConsumeValue}神{info.MpConsumeValue}";
            }

            if (info.MpConsumeValue > 0)
            {
                return $"神 {info.MpConsumeValue}";
            }

            if (info.SpConsumeValue > 0)
            {
                return $"气 {info.SpConsumeValue}";
            }

            return info.SpecialConsumeType == 10 ? "耗钱" : "无消耗";
        }

        internal static bool ShowSkillUses(int id)
        {
#if PAL3
            return true;
#elif PAL3A
            // The ending checks a separate hidden counter, not the technique slot.
            return id != global::Pal3.Battle.BattlePal3ARules.SpiritCaptureSkill;
#endif
        }
    }
}
