// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;

    // Domain reasons remain diagnostics. Only known messages and typed cost
    // estimates cross this boundary into the player's description panel.
    public static class BattleHudDenialText
    {
        public static string ForAbility(BattleSession session, BattleHudPresenter presenter, BattleAbilityDefinition ability, bool detailed = false, bool traditional = false)
        {
            if (presenter == null || ability == null)
                return Format("", detailed: detailed, traditional: traditional);
            BattleAction action = ability.IsItem ? BattleAction.Item : BattleAction.Skill;
            return FormatAbilityReason(session, presenter, ability, presenter.Reason(action, ability.Id), detailed, traditional);
        }

        public static string ForAbility(BattleSession session, BattleHudPresenter presenter, BattleHudAbility ability, bool detailed = false, bool traditional = false)
        {
            if (presenter == null || ability?.Definition == null)
                return Format("", detailed: detailed, traditional: traditional);
            return FormatAbilityReason(session, presenter, ability.Definition, ability.Denied, detailed, traditional);
        }

        private static string FormatAbilityReason(BattleSession session, BattleHudPresenter presenter, BattleAbilityDefinition ability, string reason, bool detailed, bool traditional)
        {
            if (reason == null)
                return null;
            BattleAction action = ability.IsItem ? BattleAction.Item : BattleAction.Skill;
            IReadOnlyList<BattleCostEstimate> costs = IsResourceDenial(reason) && session != null && presenter.Controller != null
                ? session.GetCostEstimate(new BattleCommand(presenter.Controller, action, abilityId: ability.Id)) : null;
            return Format(reason, costs, detailed, traditional);
        }

        public static string Format(string reason, IEnumerable<BattleCostEstimate> costs = null, bool detailed = false, bool traditional = false)
        {
            string T(string simple, string alternate) => traditional ? alternate : simple;

            if (reason == null)
                return null;
            if (IsResourceDenial(reason))
            {
                // Keep the same first failing cost and pre-savings requirement
                // as CanSubmit; parsing the diagnostic would lose this context.
                if (costs != null)
                    foreach (BattleCostEstimate cost in costs)
                        if (cost.Required > cost.Available)
                        {
                            string resource = ResourceName(cost.Resource, traditional);
                            if (resource == null)
                                return detailed ? T("施放所需资源不足。", "施放所需資源不足。") : T("所需资源不足", "所需資源不足");
                            if (detailed)
                                return $"{resource}不足：需要 {cost.Required}，{T("当前", "當前")} {cost.Available}。";
                            string brief = $"{resource}不足：需{cost.Required}，{T("现", "現")}{cost.Available}";
                            return FitsBriefLine(brief) ? brief : resource + "不足";
                        }
                return detailed ? T("施放所需资源不足。", "施放所需資源不足。") : T("所需资源不足", "所需資源不足");
            }
            string text = reason switch
            {
                "先启用 AI，再设置此项。" =>
                    detailed ? T("先启用 AI，再设置此项。", "先啟用 AI，再設置此項。") : T("请先启用AI", "請先啟用AI"),
                "等待角色就绪" or "Actor is not ready." or "The protection controller is not ready." => T("等待角色就绪。", "等待角色就緒。"),
                "An earlier actor is waiting for input." =>
                    detailed ? T("请先为前一位角色下达指令。", "請先為前一位角色下達指令。") : "等待前位角色指令",
                "The battle has ended." => T("战斗已经结束。", "戰鬥已經結束。"),
                "The original combat movie is playing." => T("请等待战斗动画结束。", "請等待戰鬥動畫結束。"),
                "The encounter outcome is resolving." => T("正在结算战斗结果。", "正在結算戰鬥結果。"),
                "Finish formation control before submitting an action." => T("请先完成阵位调整。", "請先完成陣位調整。"),
                "定／眠期间不能行动。" => T("定／眠期间不能行动。", "定／眠期間不能行動。"),
                "乱／狂期间由原版异常状态 AI 接管。" =>
                    detailed ? T("乱／狂期间不能手动下达指令。", "亂／狂期間不能手動下達指令。") : T("乱／狂期间自动行动", "亂／狂期間自動行動"),
                "禁期间不能使用物品。" => T("禁期间不能使用物品。", "禁期間不能使用物品。"),
                "封期间不能施放仙术。" => T("封期间不能施放仙术。", "封期間不能施放仙術。"),
                "There is no legal target." => T("没有可选目标。", "沒有可選目標。"),
                "Choose a legal target for this action." => T("请选择可用目标。", "請選擇可用目標。"),
                "Choose a scene element before resolving allied rows or columns." => T("请先设置战场五灵属性。", "請先設置戰場五靈屬性。"),
                "This actor has not mastered the skill." => T("尚未学会此技能。", "尚未學會此技能。"),
                "This skill belongs to another character." => T("此角色不能使用该技能。", "此角色不能使用該技能。"),
                "The original skill proficiency must be 1–4." =>
                    detailed ? T("技能熟练等级无效，暂时无法使用。", "技能熟練等級無效，暫時無法使用。") : T("技能熟练等级无效", "技能熟練等級無效"),
                "This item cannot be used in combat." =>
                    detailed ? T("此物品不能在战斗中使用。", "此物品不能在戰鬥中使用。") : T("战斗中不可使用", "戰鬥中不可使用"),
                "Original enemies cannot use inventory items." => T("敌方不能使用背包物品。", "敵方不能使用背包物品。"),
                "No item remains in this battle inventory." =>
                    detailed ? T("此物品已用完或已被其他指令占用。", "此物品已用完或已被其他指令佔用。") : T("此物品无可用数量", "此物品無可用數量"),
                "The magic sword energy must be greater than 199.9." => T("魔剑能量不足。", "魔劍能量不足。"),
                "This actor has no captured magic sword with the selected weapon skill." =>
                    detailed ? T("请装备拥有此魔剑技的魔剑。", "請裝備擁有此魔劍技的魔劍。") : T("未装备相应魔剑技", "未裝備相應魔劍技"),
                "Transformation is exclusive to PAL3A." => T("此版本无法变身。", "此版本無法變身。"),
                "The original form transition is still running." => T("请等待变身结束。", "請等待變身結束。"),
                "Only Nangong Huang's human form can request the fire beast transformation." =>
                    detailed ? T("只有人形的南宫煌可以炎兽变身。", "只有人形的南宮煌可以炎獸變身。") : T("仅人形南宫煌可变身", "僅人形南宮煌可變身"),
                "All five spirit wheel charges must reach three." =>
                    detailed ? T("五灵轮各系均需充能至少三次。", "五靈輪各系均需充能至少三次。") : T("五灵轮各系需三次", "五靈輪各系需三次"),
                "朱仙变 requires Wang Pengxu's human form." =>
                    detailed ? T("只有人形的王蓬絮可以使用朱仙变。", "只有人形的王蓬絮可以使用朱仙變。") : T("仅人形王蓬絮可使用", "僅人形王蓬絮可使用"),
                "朱仙变 requires full SP before equipment savings." => T("气满后才能使用朱仙变。", "氣滿後才能使用朱仙變。"),
                "摄灵法阵 requires Nangong Huang in native slot zero." =>
                    detailed ? T("只有南宫煌可以使用摄灵法阵。", "只有南宮煌可以使用攝靈法陣。") : T("仅南宫煌可使用", "僅南宮煌可使用"),
                "The original fire beast form permits only physical attack, defense, or escape." =>
                    detailed ? T("炎兽形态只能普通攻击、防御或逃跑。", "炎獸形態只能普通攻擊、防禦或逃跑。") : T("炎兽仅可攻、防、逃", "炎獸僅可攻、防、逃"),
                "The original fairy beast form permits only magic, defense, or escape." =>
                    detailed ? T("朱仙形态只能施放仙术、防御或逃跑。", "朱仙形態只能施放仙術、防禦或逃跑。") : T("朱仙仅可术、防、逃", "朱仙僅可術、防、逃"),
                "Choose a PAL3A five-spirit wheel element." => T("请选择五灵轮属性。", "請選擇五靈輪屬性。"),
                "Choose the current controller." or "Choose the current ready controller." or "Choose the current ready allied controller." => T("请先选择当前就绪角色。", "請先選擇當前就緒角色。"),
                "The spirit wheel needs Nangong Huang as the current ready controller." => T("请等待南宫煌就绪。", "請等待南宮煌就緒。"),
                "This spirit wheel element needs nine charges." => T("此系五灵轮需充能九次。", "此系五靈輪需充能九次。"),
                "A formation panel is already open." => T("请先完成当前阵位调整。", "請先完成當前陣位調整。"),
                "Open the formation panel first." => T("请先打开阵位面板。", "請先打開陣位面板。"),
                "Only an allied participant can change formation." =>
                    detailed ? T("只有我方角色可以调整阵位。", "只有我方角色可以調整陣位。") : T("仅我方可调整阵位", "僅我方可調整陣位"),
                "Unknown formation slot." => T("请选择可用阵位。", "請選擇可用陣位。"),
                "The protection target is missing." => T("请选择援护对象。", "請選擇援護對象。"),
                "Original protection requires the living player in native slot 0 at the center." =>
                    detailed ? T("援护者须存活并位于中央阵位。", "援護者須存活並位於中央陣位。") : T("援护者须存活且居中", "援護者須存活且居中"),
                "No independent treasure use remains." =>
                    detailed ? T("仙宝使用次数已用完或已被其他指令占用。", "仙寶使用次數已用完或已被其他指令佔用。") : T("仙宝无可用次数", "仙寶無可用次數"),
                "Unknown skill or item." =>
                    detailed ? T("此技能或物品暂时无法使用。", "此技能或物品暫時無法使用。") : T("当前暂不可使用", "當前暫不可使用"),
                "This ability has an unsupported resource cost." => T("此技能的消耗暂未支持。", "此技能的消耗暫未支持。"),
                "The original form animation catalog is missing." or
                "The original spirit wheel presentation is missing." or
                "Spirit capture needs the original screen-space wheel layout." or
                "This attribute effect needs its original dedicated battle handler." or
                "This ability contains an unverified target range or derived/passive state operation." or
                "The magic sword needs its original effect completion director." or
                "This ability requires its original effect completion director." or
                "The ability has no verified action timeline." or
                "This ability requires a dedicated repeated-effect timeline." => T("此技能暂时无法使用。", "此技能暫時無法使用。"),
                "Random formation needs the original scene's formation positions." =>
                    detailed ? T("此战场暂时无法使用阵位变化。", "此戰場暫時無法使用陣位變化。") : T("当前无法变化阵位", "當前無法變化陣位"),
                "This treasure has no original usage counter in the selected variant." =>
                    detailed ? T("此仙宝在当前版本暂时无法使用。", "此仙寶在當前版本暫時無法使用。") : T("当前无法使用此仙宝", "當前無法使用此仙寶"),
                _ => T("当前无法使用。", "當前無法使用。")
            };
            return detailed ? text : text.TrimEnd('。');
        }

        // The narrowest native description band is 140 pixels at a 14-pixel
        // font. Large amounts keep their complete explanation in the tooltip.
        private static bool FitsBriefLine(string text)
        {
            int cells = 0;
            foreach (char character in text)
                cells += character < 0x80 ? 1 : 2;
            return cells <= 20;
        }

        private static bool IsResourceDenial(string reason) => reason?.StartsWith("Resource ", StringComparison.Ordinal) == true;

        private static string ResourceName(int resource, bool traditional) => resource switch
        {
            0 => "精",
            1 => (traditional ? "氣" : "气"),
            2 => "神",
            7 => "速度",
            8 => (traditional ? "運氣" : "运气"),
            10 => (traditional ? "金錢" : "金钱"),
            16 => (traditional ? "蠱" : "蛊"),
            _ => null
        };
    }
}
