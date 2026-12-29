// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Team;

    internal static class ItemDetails
    {
        internal static EquipmentSlot? ResolveEquipmentSlot(ItemType type) => type switch
        {
            ItemType.Weapon => EquipmentSlot.Weapon,
            ItemType.Hat => EquipmentSlot.Hat,
            ItemType.Cloth => EquipmentSlot.Clothing,
            ItemType.Shoes => EquipmentSlot.Shoes,
            ItemType.Wearable => EquipmentSlot.Accessory1,
            _ => null,
        };

        internal static (string Stats, string Description) ForService(GameItemInfo item, bool traditional = false)
        {
            // Equipment already lists its bonuses in the description. Only the
            // ancient value belongs on a separate line in the shop and forge.
            string ancient = item.AncientValue > 0 ? $"古值{item.AncientValue}" : string.Empty;
            if (ResolveEquipmentSlot(item.Type).HasValue)
            {
                return (ancient, EquipmentDescription(item, traditional));
            }

            var parts = new List<string>();
            if (item.AttributeImpacts != null)
            {
                void Append(ActorAttributeType attr, string label)
                {
                    if (item.AttributeImpacts.TryGetValue(attr, out AttributeImpact impact) &&
                        FormatImpact(label, impact, traditional) is { } effect)
                        parts.Add(effect);
                }

                Append(ActorAttributeType.Attack, "武");
                Append(ActorAttributeType.Defense, "防");
                Append(ActorAttributeType.Speed, "速");
                Append(ActorAttributeType.Luck, traditional ? "運" : "运");
                Append(ActorAttributeType.Hp, "精");
                Append(ActorAttributeType.Sp, traditional ? "氣" : "气");
                Append(ActorAttributeType.Mp, "神");
            }

            if (ancient.Length > 0)
                parts.Add(ancient);

            return (string.Join(" ", parts), CleanServiceText(item.Description));
        }

        internal static string CleanServiceText(string text) =>
            string.IsNullOrEmpty(text) ? string.Empty : text.Trim().Replace("$", "\n").Replace("\\n", "\n");

        internal static bool MatchesEquipmentSlot(EquipmentSlot slot, GameItemInfo item)
        {
            ItemType slotType = slot.ItemTypeForSlot();
            return slotType != ItemType.None && item.Type == slotType;
        }

        internal static bool MatchesInventoryCategory(GameItemInfo item, int category)
        {
            if (ResolveEquipmentSlot(item.Type).HasValue)
            {
                return false;
            }

#if PAL3
            return category switch
            {
                0 => item.Type == ItemType.Healing,
                1 => item.Type == ItemType.Treasure,
                2 => item.Type == ItemType.Throwable,
                3 => item.Type is ItemType.Corpse or ItemType.Ore,
                4 => item.Type == ItemType.Antique,
                _ => item.Type is ItemType.Plot or ItemType.None,
            };
#elif PAL3A
            return category switch
            {
                0 => item.Type == ItemType.Healing,
                1 => item.Type == ItemType.Throwable,
                2 => item.Type == ItemType.Treasure,
                3 => item.Type is ItemType.Corpse or ItemType.Ore or ItemType.Blueprint,
                _ => item.Type is ItemType.Plot or ItemType.Antique or ItemType.None,
            };
#endif
        }

        internal static string FormatImpact(string label, AttributeImpact impact, bool traditional = false)
        {
            if (impact.Type == AttributeImpactType.RecoverToMax)
                return label + (traditional ? "全滿" : "全满");
            if (impact.Value == 0)
                return null;

            string suffix = impact.Type == AttributeImpactType.IncreaseMax ? "上限" : string.Empty;
            string sign = impact.Value > 0 ? "+" : string.Empty;
            string unit = impact.Type == AttributeImpactType.Percentage ? "%" : string.Empty;
            return $"{label}{suffix}{sign}{impact.Value}{unit}";
        }

        internal static string FormatDescription(string description)
        {
            return string.IsNullOrWhiteSpace(description)
                ? "无详细说明。"
                : description.Trim().Replace('$', '\n');
        }

        internal static string EquipmentDescription(GameItemInfo item, bool useTraditional)
        {
            string text = item.Description.TrimEnd();
            string CorrectEnding(string original, string corrected, string traditional = null, string traditionalCorrection = null)
            {
                if (text.EndsWith(original, StringComparison.Ordinal))
                {
                    return text.Substring(0, text.Length - original.Length) + corrected;
                }

                return traditional != null && text.EndsWith(traditional, StringComparison.Ordinal)
                    ? text.Substring(0, text.Length - traditional.Length) + (traditionalCorrection ?? corrected)
                    : text;
            }

#if PAL3A
            // Weapon states are enabled by Flags, not by the probability field.
            bool WeaponStateDisabled(ActorCombatStateType state) =>
                item.CombatStates.TryGetValue(state, out var effect) && effect.Flags == 0;
#endif

            string correctedText = item.Id switch
            {
#if PAL3
                8113 => CorrectEnding("$火 运+1 经验+5%", "$火 经验+5%", "$火 運+1 經驗+5%", "$火 經驗+5%"),
                8131 => CorrectEnding("$火 武+10 速+1", "$火 武+15 速+1"),
                82206 => CorrectEnding("$水 武+60", "$火 武+60"),
                82211 when !item.CombatStates.TryGetValue(ActorCombatStateType.Seal, out var seal) || seal.Flags == 0
                    => CorrectEnding(" 封", ""),
                83009 => CorrectEnding("$风 防+40 速+1", "$防+40 速+1", "$風 防+40 速+1"),
                84122 => CorrectEnding("$雷 防+90 运+1", "$防+90 运+1", "$雷 防+90 運+1", "$防+90 運+1"),
#elif PAL3A
                // Passive equipment only grants poison resistance from the state table.
                8146 => CorrectEnding(" 15%概率隐身", "", " 15%概率隱身"),
                8148 when item.CriticalAttackAmplifyPercentage == 0 => CorrectEnding(" 爆击+10%", "", " 爆擊+10%"),
                // Maze travel belongs to the separate usable orb (6427).
                8156 => CorrectEnding("$回到迷宫入口", "$土", "$回到迷宮入口", "$土"),
                80005 => CorrectEnding("气恢复2", "气上限+2 每回合气恢复2%", "氣恢復2", "氣上限+2 每回合氣恢復2%"),
                80012 => CorrectEnding("$防+28 运-1", "$防+28 速-1", "$防+28 運-1"),
                80015 => CorrectEnding(" 速＋1", " 速+1"),
                82104 or 82414 or 82513 when WeaponStateDisabled(ActorCombatStateType.PoisonFire) => CorrectEnding(" 火毒", ""),
                82204 or 82504 when WeaponStateDisabled(ActorCombatStateType.PoisonThunder) => CorrectEnding(" 雷毒", ""),
                82213 when WeaponStateDisabled(ActorCombatStateType.PoisonEarth) => CorrectEnding(" 土毒", ""),
                82312 => CorrectEnding("$火 武+120", "$火 武+125"),
                82402 when WeaponStateDisabled(ActorCombatStateType.PoisonWater) => CorrectEnding(" 水毒", ""),
                82510 when WeaponStateDisabled(ActorCombatStateType.Forbidden) => CorrectEnding(" 禁", ""),
                84008 => CorrectEnding("防25 精恢复5%", "防+25 精恢复5%", "防25 精恢復5%", "防+25 精恢復5%"),
                83009 or 84024 or 84122 => CorrectEnding("气恢复4", "气上限+4 每回合气恢复4%", "氣恢復4", "氣上限+4 每回合氣恢復4%"),
#endif
                // Dying is derived from HP. Normal attacks only roll states before it.
                _ when item.Type == ItemType.Weapon && item.CombatStates.ContainsKey(ActorCombatStateType.Dying)
                    => CorrectEnding(" 濒死", "", " 瀕死"),
                _ => text,
            };

            string description = FormatDescription(correctedText);
            if (item.CriticalAttackAmplifyPercentage > 0 &&
                !description.Contains("暴击") && !description.Contains("爆击") &&
                !description.Contains("暴擊") && !description.Contains("爆擊"))
            {
                description += (useTraditional ? "\n暴擊傷害" : "\n暴击伤害") + $"+{item.CriticalAttackAmplifyPercentage}%";
            }

            if (item.SpecialSkillSuccessRate > 0 && !description.Contains("特技"))
            {
                description += $"\n特技成功率+{item.SpecialSkillSuccessRate}%";
            }

            if (item.CombatStates.TryGetValue(ActorCombatStateType.PoisonResist, out var resist) &&
                resist.Value != 0 && !description.Contains("避毒"))
            {
                description += "\n避毒";
            }

            // Match the accessory passives in BattleDefinitionCompiler and BattleSession.
            if (item.Type == ItemType.Wearable)
            {
                description += item.Id switch
                {
#if PAL3
                    8110 => useTraditional ? "\n受物理攻擊時有4%機率反彈" : "\n受物理攻击时有4%概率反弹",
                    8114 => useTraditional ? "\n戰鬥開始時有10%機率隱身" : "\n战斗开始时有10%概率隐身",
#elif PAL3A
                    8108 => useTraditional ? "\n受物理攻擊時有4%機率反彈" : "\n受物理攻击时有4%概率反弹",
                    8159 when !text.Contains('$') => useTraditional ? "\n每回合氣、神恢復5% 經驗+5%" : "\n每回合气、神恢复5% 经验+5%",
#endif
                    _ when item.ItemSpecialType == ItemSpecialType.ExIncrease15Percent =>
                        useTraditional ? "\n戰後金錢+5% 戰鬥中使用藥品恢復量+10%" : "\n战后金钱+5% 战斗中使用药品恢复量+10%",
                    _ when (int)item.ItemSpecialType == 22 =>
                        useTraditional ? "\n戰鬥中使用藥品恢復量+10%" : "\n战斗中使用药品恢复量+10%",
                    _ when (int)item.ItemSpecialType == 23 =>
                        useTraditional ? "\n普通攻擊有5%機率嘗試偷竊" : "\n普通攻击有5%概率尝试偷窃",
                    _ => string.Empty,
                };
            }

            return description;
        }
    }
}
