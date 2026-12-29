// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Saves
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Favor;
    using GameSystems.Team;
    using State;
    using ActorProgress = GameSystems.Team.PlayerProgressManager.ActorProgress;

    internal sealed partial class SaveEditor
    {
        private static readonly string[] EquipmentLabels = { "武器", "头部", "衣服", "鞋子", "饰品一", "饰品二" };
        private static readonly string[] FormationLabels = { "水", "火", "风", "雷", "土", "中" };

        private static readonly string[] EditorAttributes = { "精", "气", "神", "武", "防", "速", "运", "水", "火", "风", "雷", "土" };
        private static readonly string[] EditorItemTypes =
        {
            "其他", "药品", "投掷", "仙宝", "古董", "矿石", "剧情", "衣服", "头部", "鞋子", "饰品", "武器", "尸块", "图谱"
        };

        private string EditorItemName(int id) => id == 0 ? "未装备" :
            _resources.GetGameItemInfos().TryGetValue(id, out var item) && !string.IsNullOrWhiteSpace(item.Name)
                ? item.Name : $"物品 {id}";

        private EditorPage[] Sections() => new EditorPage[]
        {
            new("总览", "Tasks", EditorHome),
            new("角色", "Status", EditorStats, actor: true),
            new("物品", "Inventory", EditorItems, search: true),
            new("装备", "Equipment", EditorEquipment, actor: true),
            new("仙术", "Skills", EditorSkills, actor: true),
            new("队伍", "Formation", EditorParty, actor: true),
            new("战斗", "Options/fire", EditorCombat),
#if PAL3
            new("魔剑", "Sword", EditorSpecial),
#elif PAL3A
            new("五灵", "CatalogueIcons", EditorSpecial),
#endif
            new("世界", "Options/mountain", EditorWorld),
            new("快捷", "Options/common", EditorPresets)
        };

        private void EditorHome()
        {
            _editHint = "所有修改先保存在草稿里。另存副本后，读取新档即可生效。";
            EditorNumber("金钱", Editing.Money, 999999999, v => Editing.Money = v, display: $"{Editing.Money:N0} 文");
            for (int i = 0; i < 5; i++)
            {
                int actor = i;
                EditorLink(_progress.GetName(i), $"Lv. {_editDraft.Preview(i).Level}", () =>
                {
                    _editActor = actor;
                    SelectSection(Array.FindIndex(_sections, page => page.Build == EditorStats));
                });
            }
        }

        private void EditorStats()
        {
            int id = _editActor;
            var actor = _editDraft.Preview(id);
            var maximum = _editDraft.Maximum(id);
            _editHint = "调整等级将同步经验、特技并回满精气神。";
            EditorNumber("等级", actor.Level, 100, level => _editDraft.SetLevel(id, level), 1);
            EditorNumber("经验", actor.Experience, 999999999, v => _editDraft.Actor(id).Experience = v,
                hint: "仅修改累计经验。要同步等级和特技，请直接改等级。");
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                int value = actor.AttributeOverrides[i] ?? maximum[i];
                EditorNumber("当前" + EditorAttributes[i], value, maximum[i], v => _editDraft.Actor(id).AttributeOverrides[index] = v,
                    display: $"{value} / {maximum[i]}");
            }
            EditorSection("永久属性", "基础值 / 五灵", EditorBaseStats, true);
            // The picker treats the current choice as Back. Show a locale-only
            // poison too, so choosing None can clear it without healing HP.
            var poison = actor.RolePoison ?? actor.FieldPoison;
            string poisonLabel = actor.RolePoison == null && poison != null ? "场景中毒" : "中毒";
            EditorChoice(poisonLabel, (int?)poison + 1 ?? 0, new[] { "无", "风毒", "雷毒", "水毒", "火毒", "土毒" },
                v => _editDraft.Actor(id).SetFieldPoison(v == 0 ? null : (ActorCombatStateType)(v - 1)));
            EditorLink("完全恢复", NeedsRecovery(id) ? "回满 / 解毒" : "已恢复", () =>
            {
                if (NeedsRecovery(id))
                    EditorChange(_progress.GetName(id) + " · 完全恢复", () => RestoreEditorActor(id));
                else
                    _menu.LibraryMessage("无需修改", "精气神已满，且没有中毒。", DrawEditor);
            });
        }

        private bool NeedsRecovery(int id)
        {
            var actor = _editDraft.Preview(id);
            int[] max = _editDraft.Maximum(id);
            return actor.RolePoison.HasValue || actor.FieldPoison.HasValue || Enumerable.Range(0, 3).Any(i => actor.AttributeOverrides[i] is int v && v != max[i]);
        }

        private void RestoreEditorActor(int id)
        {
            var actor = _editDraft.Actor(id);
            Array.Clear(actor.AttributeOverrides, 0, 3);
            actor.SetFieldPoison(null);
        }

        private void EditorBaseStats()
        {
            int id = _editActor;
            var actor = _editDraft.Preview(id);
            var bases = _progress.GetBaseAttributes(id, actor.Level);
            var maximum = _editDraft.Maximum(id);
            _editHint = "左为基础值，右为装备后数值。改动将按等级和装备重算。";
            for (int i = 0; i < bases.Length; i++)
            {
                int index = i;
                int value = bases[i] + (actor.BaseAttributeAdjustments?[i] ?? 0);
                EditorNumber((i < 3 ? "上限 · " : "基础 · ") + EditorAttributes[i], value, 9999, v =>
                {
                    var target = _editDraft.Actor(id);
                    target.BaseAttributeAdjustments ??= new int[12];
                    target.BaseAttributeAdjustments[index] = v - bases[index];
                    _editDraft.RefreshStats(id);
                }, i == 0 ? 1 : 0, display: $"{value} / {maximum[i]}",
                    hint: "永久加成会保留到升级后。极端数值可能影响战斗平衡。",
                    warning: v => v > Math.Max(999, bases[index] * 3) ? "大幅提高基础属性会影响战斗平衡。" : null);
            }
        }

        private void EditorParty()
        {
            int id = _editActor;
            _editHint = "阵位冲突时交换在队角色。调整队伍可能影响剧情。";
            EditorChoice("队伍阵位", Editing.Formation.GetValueOrDefault(id, -1) + 1,
                new[] { "离队" }.Concat(FormationLabels).ToArray(), v => _editDraft.SetPosition(id, v - 1));
            int flags = Editing.Battle?.AiProfiles.GetValueOrDefault(id) ?? 0;
            EditorSection("自动战斗策略", (flags & 32) == 0 ? "手动" : (flags & 1) == 0 ? "需调整" : "自动", EditorStrategy, true);
            for (int i = 0; i < FavorManager.SlotCount; i++)
            {
                int actor = i;
#if PAL3
                string name = i == 5 ? "花楹" : _progress.GetName(i);
#elif PAL3A
                string name = i == 5 ? "旧版槽 5" : _progress.GetName(i);
#endif
                int offset = Editing.Favor.GetValueOrDefault(actor, FavorManager.InitialOffset(actor));
                EditorNumber(name + "好感", FavorManager.FromOffset(offset), 999,
                    value => Editing.Favor[actor] = FavorManager.ToOffset(value), -999, "好感是该角色的独立数值，包含 20 点基础好感。切换上方人物不会改变此项。",
                    target: name + "好感", warning: v => v < 0 ? NegativeFavorWarning : null);
            }
        }

#if PAL3
        private const string NegativeFavorWarning = "负好感会影响剧情判定，战斗好感最低按 0 计算。";
#elif PAL3A
        private const string NegativeFavorWarning = "部分称号将负好感当作极大的正数，可能意外获得高好感称号。";
#endif

        private void EditorStrategy()
        {
            int actor = _editActor;
            int flags = Editing.Battle?.AiProfiles.GetValueOrDefault(actor) ?? 0;
            bool automatic = (flags & 32) != 0;
            _editHint = automatic ? "关闭普通攻击会一并关闭自动战斗。" : "开启后可选择行动。";
            void Toggle(string label, int bit) =>
                EditorToggle(label, (flags & (1 << bit)) != 0, _ => _editDraft.ToggleStrategy(actor, bit));
            Toggle("自动战斗", 5);
            if (!automatic)
                return;
            if ((flags & 1) == 0)
                _editHint = "原策略缺少普攻。开启普通攻击或关闭自动战斗可修复。";
            Toggle("普通攻击", 0);
            Toggle("使用仙术", 1);
            Toggle("使用特技", 2);
            Toggle("使用物品", 3);
            Toggle("优先救援", 4);
        }

        private void EditorEquipment()
        {
            int id = _editActor;
            _editHint = "直接设置装备，背包数量不变。会重算装备属性。";
            foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
            {
                int equipped = _editDraft.Preview(id).Equipment[(int)slot];
                EditorSection(EquipmentLabels[(int)slot], EditorItemName(equipped), () =>
                {
                    _editHint = $"{_progress.GetName(id)}   ·   只显示可装备的物品";
                    void Option(int item)
                    {
                        string name = item == 0 ? "卸下" : $"{EditorItemName(item)}  {item}";
                        bool selected = _editDraft.Preview(id).Equipment[(int)slot] == item;
                        EditorLink(name, selected ? "当前" : "选择", selected ? EditorBack :
                            () => EditorChange($"{_progress.GetName(id)} · {EquipmentLabels[(int)slot]}   {EditorItemName(_editDraft.Preview(id).Equipment[(int)slot])} → {name}",
                                () => _editDraft.SetEquipment(id, slot, item), true), item);
                    }
                    Option(0);
                    foreach (int item in _resources.GetGameItemInfos().Keys.Where(item => _progress.CanEquip(id, slot, item)).OrderBy(i => i))
                        Option(item);
                }, search: true, item: equipped);
            }
        }

        private readonly List<(string Name, IEnumerable<KeyValuePair<int, GameItemInfo>> Items)> _filters = new();
        private int _filter;

        private void ChooseFilter()
        {
            var inventory = _editorPages.Peek();
            EditorPush("物品分类", () =>
            {
                _editHint = "切换分类会清除当前查找条件。";
                for (int i = 0; i < _filters.Count; i++)
                {
                    int index = i;
                    EditorLink(_filters[i].Name, i == _filter ? "当前" : $"{_filters[i].Items.Count()} 种", () =>
                    {
                        if (index != _filter)
                        {
                            _filter = index;
                            inventory.Query = "";
                            inventory.Focus = 0;
                        }
                        EditorBack();
                    });
                }
            }, choice: true, focus: _filter);
        }

        private void EditorItems()
        {
            if (_filters.Count == 0)
            {
                var all = _resources.GetGameItemInfos().Where(x => x.Key > 0).OrderBy(x => x.Key).ToArray();
                _filters.Add(("全部物品", all));
                // The draft snapshot changes on undo. Re-evaluate ownership against Editing each time.
                _filters.Add(("已持有", all.Where(p => Editing.Items.ContainsKey(p.Key))));
                _filters.Add(("常用消耗品", all.Where(p => p.Value.Type is ItemType.Healing or ItemType.Throwable)));
                _filters.Add(("余量不足", all.Where(p => Editing.Items.GetValueOrDefault(p.Key) is > 0 and < 10)));
                _filters.Add(("未持有", all.Where(p => !Editing.Items.ContainsKey(p.Key))));
                foreach (var group in all.GroupBy(p => p.Value.Type).OrderBy(g => g.Key))
                    _filters.Add((EditorItemTypes.ElementAtOrDefault((int)group.Key) ?? group.Key.ToString(), group));
            }
            var items = _filters[_filter].Items;
            _editHint = "设为 0 即移除。批量仅补充药品、投掷、矿石和尸块。";
            var page = _editorPages.Peek();
            var eligible = new List<int>();
            foreach (var (id, item) in items)
            {
                string label = $"{EditorItemName(id)}  {id}";
                if (!page.Matches(label))
                    continue;
                if (item.Type is ItemType.Healing or ItemType.Throwable or ItemType.Ore or ItemType.Corpse)
                    eligible.Add(id);
                string Warning(int count)
                {
#if PAL3A
                    if (SaveEditorDraft.TitleIndex(id) != 0)
                        return "称号物品会同步称号标记及相关进度。单独编辑标记请使用高级入口。";
#endif
                    if (item.Type == ItemType.Plot)
                        return "增删剧情道具可能使任务中断。";
                    return count > 99 ? "超过常规商店堆叠上限 99，可能影响交易和拾取。" : null;
                }
                EditorNumber(label, Editing.Items.GetValueOrDefault(id), 9999, v => _editDraft.SetQuantity(id, v),
                    hint: item.Description, item: id, warning: Warning);
            }
            if (eligible.Count > 0)
                page.Batch = () => EditorPad("批量补充至", 99, 1, 99, $"当前筛选跨页共 {eligible.Count} 种可补充物品。已有数量更多的保持不变。", count =>
                {
                    int[] ids = eligible.Where(id => Editing.Items.GetValueOrDefault(id) < count).ToArray();
                    if (ids.Length == 0)
                    {
                        _menu.LibraryMessage("无需补充", "符合条件的物品都已达到目标数量。", DrawEditor);
                        return;
                    }
                    EditorBatch($"将筛选结果中 {ids.Length} 种物品补至 {count} 件", () =>
                    {
                        foreach (int id in ids)
                            _editDraft.SetQuantity(id, count);
                    });
                });
        }

        private bool EditorLearnable(SkillInfo skill) => skill.Type is >= SkillType.Technique and <= SkillType.RecoverMagic &&
            skill.ApplicableActors?.Contains((PlayerActorId)_editActor) == true;

        private void EditorSkills()
        {
            _editHint = "可逐项修改已学、未学技能，也可一键习得本角色可用技能。";
            var all = _resources.GetSkillInfos().Where(p => p.Key > 0).OrderBy(p => p.Key).ToArray();
            var progress = _editDraft.Preview(_editActor);
            void Group(string title, Func<ActorProgress, int, SkillInfo, bool> matches) =>
                EditorSection(title, $"{all.Count(p => matches(progress, p.Key, p.Value))} 项",
                    () => EditorSkillList(all, matches), true, true);
            Group("本角色可学", (_, _, skill) => EditorLearnable(skill));
            Group("已习得", (actor, id, _) => actor.SkillUses.ContainsKey(id));
            Group("特技", (_, _, skill) => skill.Type == SkillType.Technique && EditorLearnable(skill));
            Group("仙术", (_, _, skill) => skill.Type != SkillType.Technique && EditorLearnable(skill));
            Group("全部技能", (_, _, _) => true);
            Group("未习得", (actor, id, skill) => EditorLearnable(skill) && !actor.SkillUses.ContainsKey(id));
            Group("待练满", (actor, id, skill) =>
                EditorLearnable(skill) && actor.SkillUses.ContainsKey(id) && SaveEditorDraft.NeedsMastery(actor, id, skill));
            var missing = all.Where(p => EditorLearnable(p.Value) && !progress.SkillUses.ContainsKey(p.Key)).ToArray();
            EditorLink("一键习得", missing.Length == 0 ? "已全部习得" : $"{missing.Length} 项", () =>
                EditorBatch(_progress.GetName(_editActor) + " · 习得全部适用仙术和特技", () =>
                {
                    foreach (var (id, skill) in missing)
                        _editDraft.SetSkill(_editActor, id, skill, 0);
                }, missing.Length > 0));
        }

        private void EditorSkillList(KeyValuePair<int, SkillInfo>[] all, Func<ActorProgress, int, SkillInfo, bool> matches)
        {
            _editHint = "选择技能可修改习得状态和使用次数。战斗时仍受角色限制。";
            int actor = _editActor;
            var progress = _editDraft.Preview(actor);
            var page = _editorPages.Peek();
            var eligible = new List<(int Id, SkillInfo Skill)>();
            foreach (var (id, skill) in all.Where(p => matches(progress, p.Key, p.Value)))
            {
                string state = progress.SkillUses.TryGetValue(id, out int uses)
                    ? $"Lv.{PlayerProgressManager.GetSkillProficiency(progress, id, skill)} · {uses} 次"
                    : EditorLearnable(skill) ? "未习得" : "非适用";
                string label = $"{skill.Name}  {id}";
                EditorSection(label, state, () => EditorSkill(actor, id, skill));
                if (page.Matches(label) && EditorLearnable(skill))
                    eligible.Add((id, skill));
            }
            if (eligible.Count > 0)
                page.Batch = () =>
                {
                    string name = _progress.GetName(actor);
                    var pending = eligible.Where(p => SaveEditorDraft.NeedsMastery(progress, p.Id, p.Skill)).ToArray();
                    if (pending.Length == 0)
                    {
                        _menu.LibraryMessage("无需修改", "符合条件的技能均已练满。", DrawEditor);
                        return;
                    }
                    EditorBatch($"{name} · 练满当前筛选中 {pending.Length} 项适用技能（含其他页）", () =>
                    {
                        foreach (var (id, skill) in pending)
                            _editDraft.MasterSkill(actor, id, skill);
                    });
                };
        }

        private void EditorSkill(int actor, int id, SkillInfo skill)
        {
            var progress = _editDraft.Preview(actor);
            bool known = progress.SkillUses.TryGetValue(id, out int uses);
            string name = $"{_progress.GetName(actor)} · {skill.Name} {id}";
            _editHint = name + "   " + (EditorLearnable(skill) ? ItemDetails.CleanServiceText(skill.Description) : "非适用技能，写入记录后仍受角色、武器和战斗规则限制。");
            EditorLink(known ? "遗忘" : "习得", known ? "已习得" : "未习得", () =>
                EditorChange(name + (known ? "   已习得 → 未习得" : "   未习得 → 已习得"), () => _editDraft.SetSkill(actor, id, skill, known ? -1 : 0)), toggle: known);
            EditorNumber("使用次数", uses, SaveEditorDraft.MaximumUses, v => _editDraft.SetSkill(actor, id, skill, v),
                hint: "修改次数将同步习得并按累计次数重算仙术等级。", target: name + " · 使用次数");
            int level = known ? PlayerProgressManager.GetSkillProficiency(progress, id, skill) : 0;
            bool magic = skill.Type is SkillType.AssistMagic or SkillType.DamageMagic or SkillType.RecoverMagic;
            EditorNumber("熟练等级", level, 4, v =>
            {
                int threshold = magic ? skill.CumulativeUseThresholds?.ElementAtOrDefault(v - 1) ?? 0 : uses;
                _editDraft.SetSkill(actor, id, skill, threshold, v);
            }, 1, "同步习得，仙术次数重置为该等级的起始次数。", known ? level.ToString() : "未习得", target: name + " · 熟练等级");
            string before = known ? $"Lv.{level} · {uses} 次" : "未习得";
            bool mastered = !SaveEditorDraft.NeedsMastery(progress, id, skill);
            EditorLink("练满", mastered ? "已练满" : "习得并满级", mastered ?
                () => _menu.LibraryMessage("无需修改", "该技能已练满。", DrawEditor) : () =>
                EditorChange($"{name}   {before} → Lv.4 · {SaveEditorDraft.MaximumUses} 次", () => _editDraft.MasterSkill(actor, id, skill)));
        }

        private void EditorBatch(string label, Action action, bool needed = true)
        {
            if (!needed)
            {
                _menu.LibraryMessage("无需修改", "已达到目标，未新增改动记录。", DrawEditor);
                return;
            }
            _menu.ConfirmAction(label + "？\n此操作可以撤销。", "确认修改", DrawEditor, () => EditorChange(label, action));
        }

        private void EditorPresets()
        {
            _editHint = "全员修改包括尚未入队的角色。已达到目标的角色保持不变。";
            void Batch<T>(string label, IEnumerable<T> candidates, Action<T> apply)
            {
                T[] pending = candidates.ToArray();
                EditorLink(label, pending.Length > 0 ? "一键修改" : "已达成", () =>
                    EditorBatch(label, () => Array.ForEach(pending, apply), pending.Length > 0));
            }

            var actors = Enumerable.Range(0, 5);
            Batch("全员恢复并解毒", actors.Where(NeedsRecovery), RestoreEditorActor);
            Batch("全员升至 100 级", actors.Where(i => _editDraft.Preview(i).Level < 100), i => _editDraft.SetLevel(i, 100));
            var skills = new List<(int Actor, int Id, SkillInfo Skill)>();
            foreach (int actor in actors)
            {
                var progress = _editDraft.Preview(actor);
                foreach (var (id, skill) in _resources.GetSkillInfos())
                {
                    if (id > 0 && skill.ApplicableActors?.Contains((PlayerActorId)actor) == true &&
                        skill.Type is >= SkillType.Technique and <= SkillType.RecoverMagic && SaveEditorDraft.NeedsMastery(progress, id, skill))
                        skills.Add((actor, id, skill));
                }
            }
            Batch("全员仙术特技练满", skills, p => _editDraft.MasterSkill(p.Actor, p.Id, p.Skill));
            EditorLink("金钱补至百万", Editing.Money < 1000000 ? "一键修改" : "已达成", () =>
                EditorBatch($"金钱   {Editing.Money} → 1000000", () => Editing.Money = 1000000, Editing.Money < 1000000));
            foreach (ItemType type in new[] { ItemType.Healing, ItemType.Throwable, ItemType.Ore, ItemType.Corpse })
                Batch(EditorItemTypes[(int)type] + "补至 99", _resources.GetGameItemInfos()
                    .Where(p => p.Key > 0 && p.Value.Type == type && Editing.Items.GetValueOrDefault(p.Key) < 99),
                    p => _editDraft.SetQuantity(p.Key, 99));
        }
    }
}
