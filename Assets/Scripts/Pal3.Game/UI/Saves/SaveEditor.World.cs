// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Saves
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using GameSystems.Special;
    using State;
    using global::Pal3.Battle;
    using Effects = GameSystems.Team.PlayerProgressManager.FieldEffects;

    internal sealed partial class SaveEditor
    {
        private void EditorWorld()
        {
            _editHint = "修改剧情变量或飞行区域可能导致事件无法继续，请保留原档。";
            EditorNumber("游戏时间（秒）", (int)Editing.PlayTimeSeconds, 99999999, v => Editing.PlayTimeSeconds = v);
            EditorToggle("下雨", Editing.RainActive, v => Editing.RainActive = v);
            EditorChoice("宠物行为", _editDraft.PetMode, new[] { "隐藏", "跟随", "单飞" }, _editDraft.SetPetMode);
            EditorSection("当前小地图", "全开 / 重置", () =>
            {
                _editHint = "仅影响当前场景。室外地图默认全开，重置后仍按游戏规则显示。";
                EditorLink("全部探索", "显示全图", () => EditorChange("当前小地图 · 全开", () => _editDraft.SetCurrentMapRevealed(true)));
                EditorLink("重置探索", "清除足迹", () => EditorBatch("重置当前小地图探索记录", () => _editDraft.SetCurrentMapRevealed(false)));
            });
            EditorSection("大地图", "区域状态", () =>
            {
                _editHint = "区域开放不代表当前剧情可以安全抵达。";
                for (int i = 0; i < WorldMapConstants.WorldMapRegions.Length; i++)
                {
                    int id = i;
                    string region = WorldMapConstants.WorldMapRegions[i];
                    if (region != "NONE")
                        EditorChoice(region, Editing.MapRegions.GetValueOrDefault(id), new[] { "隐藏", "可见", "可抵达" },
                            v => Editing.MapRegions[id] = v);
                }
            }, search: true);
            EditorLink("全局变量", "高级修改", () =>
                _menu.ConfirmAction("即使存档格式正确，修改主线或任务变量也可能使剧情中断。仅在了解变量含义时操作。",
                    "查看变量", DrawEditor, () => EditorPush("全局变量", EditorVariables, search: true)));
#if PAL3
            EditorToggle("水系法术效果", Editing.WaterMagicActive, v => Editing.WaterMagicActive = v);
            EditorChoice("龙葵形态", Editing.LongKuiMode, new[] { "蓝", "红" }, v => Editing.LongKuiMode = v);
#elif PAL3A
            EditorToggle("花朵开关", Editing.LegacyFlowerToggled, v => Editing.LegacyFlowerToggled = v);
            EditorNumber("角色模式", Editing.LegacyActorMode, 1, v => Editing.LegacyActorMode = v);
#endif
        }

        private const string VariableRisk = "直接改写剧情变量可能跳过事件或使流程中断，请核对编号和数值。";

        private void EditorVariables()
        {
            _editHint = "显示存档中的原始十进制编号。谨慎修改。";
            EditorLink("按编号修改", "32768 至 65535", () =>
                EditorPad("变量编号", ScriptConstants.MainStoryVariableId, ScriptConstants.GlobalVariableFlag, ushort.MaxValue,
                    "可指定存档中尚未出现的全局变量。", id =>
                    {
                        var key = (ushort)id;
                        int before = Editing.Variables.GetValueOrDefault(key);
                        EditorPad($"变量 {key}", before, int.MinValue, int.MaxValue, VariableRisk, v =>
                        {
                            if (v == before && Editing.Variables.ContainsKey(key))
                            {
                                DrawEditor();
                                return;
                            }
                            string start = Editing.Variables.ContainsKey(key) ? before.ToString() : "未设置";
                            string change = $"变量 {key}   {start} → {v}";
                            _menu.ConfirmAction(change + "\n" + VariableRisk, "仍然修改", DrawEditor,
                                () => EditorChange(change, () => Editing.Variables[key] = v));
                        });
                    }));
            foreach (var (id, value) in Editing.Variables.OrderBy(pair => pair.Key))
                EditorNumber((id == ScriptConstants.MainStoryVariableId ? "主线 " : "变量 ") + id, value, int.MaxValue,
                    v => Editing.Variables[id] = v, int.MinValue, VariableRisk, warning: _ => VariableRisk);
        }

        private void EditorCombat()
        {
            EditorSection("怪物图鉴", "逐项登记", () =>
            {
                foreach (var (id, info) in _resources.GetCombatActorInfos().OrderBy(p => p.Key))
                {
                    if (id <= 0 || info.Type == CombatActorType.MainActor)
                        continue;
                    EditorToggle($"{info.Name}  {id}", Editing.Battle?.DefeatedMonsters.Contains(id) == true, v =>
                    {
                        if (v)
                            _editDraft.Battle.RecordMonster(id);
                        else
                        {
                            _editDraft.Battle.DefeatedMonsters.Remove(id);
                            _editDraft.Battle.MonsterUpdates.View(id);
                        }
                    });
                }
            }, search: true);
            EditorSection("仙宝使用次数", "逐件修改", () =>
            {
                foreach (int id in _resources.GetGameItemInfos().Keys.Where(id => BattleSpecialRules.IsTreasure(GameSaveSnapshot.CurrentGame, id)))
                    EditorNumber(EditorItemName(id), _editDraft.TreasureUses(id),
                        byte.MaxValue, v => _editDraft.Battle.TreasureUses[id] = v,
                        warning: v => v > 3 ? "仙宝通常有 3 次使用机会。" : null);
            });
            EditorSection("野外状态", "共享计时", EditorEffects);
#if PAL3
            EditorSection("药品合成", "配方 / 熟练", EditorRecipes, true);
#endif
            EditorToggle("开启降妖谱", Editing.Special?.JusticeBookEnabled == true, v => _editDraft.Special.JusticeBookEnabled = v);
            EditorChoice("上场战果", (int)(Editing.Battle?.LastOutcome ?? EncounterOutcome.None),
                new[] { "无", "胜利", "逃跑", "战败" }, v => _editDraft.Battle.LastOutcome = (EncounterOutcome)v);
#if PAL3A
            EditorSection("战斗标记", "能力 / 变身", () =>
            {
                _editHint = "下战变身只影响下一场战斗。请留意剧情解锁条件。";
                string[] names = { "南宫煌特殊能力", "王蓬絮变身能力", "南宫煌下战变身", "王蓬絮下战变身", "保留燎日损失" };
                for (int i = 0; i < names.Length; i++)
                {
                    int mask = 1 << i;
                    EditorToggle(names[i], (Editing.CombatFlags & mask) != 0,
                        v => Editing.CombatFlags = v ? Editing.CombatFlags | mask : Editing.CombatFlags & ~mask);
                }
            });
            EditorNumber("损失精", Editing.LostHp, 9999999, v => Editing.LostHp = v);
            EditorNumber("损失神", Editing.LostMp, 9999999, v => Editing.LostMp = v);
#endif
        }

        private void EditorEffects()
        {
            var actor = _editDraft.Preview(0);
            Effects flags = actor.ActiveFieldEffects;
            if (actor.FieldExperienceBoostRemaining > 0 && flags == Effects.None)
                flags = Effects.ExperienceBoost;
            void Effect(string name, Effects bit)
            {
                EditorToggle(name, (flags & bit) != 0, active =>
                {
                    var target = _editDraft.Actor(0);
                    target.ActiveFieldEffects = active ? flags | bit : flags & ~bit;
                    target.FieldExperienceBoostRemaining = target.ActiveFieldEffects == Effects.None ? 0 : 60;
                });
            }
            Effect("驱魔", Effects.RepelDetection);
            Effect("隐身", Effects.Evade);
#if PAL3
            Effect("显示敌人数", Effects.RevealEnemyCount);
#endif
            Effect("引怪", Effects.LureMoreMonsters);
            Effect("经验加成", Effects.ExperienceBoost);
            if (flags != Effects.None)
                EditorNumber("剩余秒数", (int)Math.Ceiling(actor.FieldExperienceBoostRemaining), 60,
                    v => _editDraft.Actor(0).FieldExperienceBoostRemaining = v, 1);
        }

#if PAL3
        private void EditorRecipes()
        {
            int actor = _editActor;
            _editHint = "每人最多六种。设为 −1 遗忘，0 至 100 为熟练度。";
            foreach (int id in CraftingRules.MedicineIds)
            {
                int current = Editing.Special?.Compose.GetValueOrDefault(actor)?.GetValueOrDefault(id, -1) ?? -1;
                EditorNumber(EditorItemName(id), current, 100, value =>
                {
                    if (current == value)
                        return;

                    var compose = _editDraft.Special.Compose;
                    if (!compose.TryGetValue(actor, out var recipes))
                        compose[actor] = recipes = new Dictionary<int, int>();
                    if (value < 0)
                        recipes.Remove(id);
                    else if (recipes.Count >= 6 && !recipes.ContainsKey(id))
                        throw new InvalidOperationException("已达学习上限，请先将已学药方减至五种。");
                    else
                        recipes[id] = value;
                    _editDraft.Special.ClearMedicineRate(actor, id);
                }, -1, "设为 −1 遗忘配方。", current < 0 ? "未习得" : $"{current} / 100");
            }
        }

        private void EditorSpecial()
        {
            var special = SaveManager.ResolveSpecialState(Editing);
            EditorToggle("魔剑养成", special.SwordPurifyingEnabled, v => _editDraft.Special.SwordPurifyingEnabled = v);
            EditorToggle("御剑飞行", special.SwordSkillEnabled, v => _editDraft.Special.SwordSkillEnabled = v);
            EditorSection("魔剑属性", "力量 / 剑技", EditorSword);
            EditorSection("当铺", "投资 / 经营", () =>
            {
                var shop = Editing.Pawnshop ?? new PawnshopState();
                PawnshopState GetShop() => Editing.Pawnshop ??= new PawnshopState();
                EditorNumber("投资额", shop.Investment, 500000, v => GetShop().Investment = v);
                EditorChoice("经营方向", shop.Manage, new[] { "综合", "药材", "杂货", "珠宝" }, v => GetShop().Manage = v);
                string[] levels = { "高", "中", "低" };
                EditorChoice("期限", shop.Period, levels, v => GetShop().Period = v);
                EditorChoice("利息", shop.Accrual, levels, v => GetShop().Accrual = v);
                EditorChoice("赎回", shop.Unhock, levels, v => GetShop().Unhock = v);
            });
            EditorSection("星森", "追逐 / 奖励", () =>
            {
                for (int i = 0; i < 10; i++)
                {
                    int index = i;
                    var forest = SaveManager.ResolveSpecialState(Editing).StarForest;
                    EditorNumber($"星森 {i + 1} · 次数", forest.Captures[i], StarForestState.Threshold(i),
                        v => _editDraft.Special.StarForest.Captures[index] = v);
                    EditorToggle($"星森 {i + 1} · 已领奖", forest.Completed[i], v => _editDraft.Special.StarForest.Completed[index] = v);
                }
            });
            EditorNumber("许愿池投入", special.WishPoolMoney, 5099, v =>
            {
                _editDraft.Special.WishPoolMoney = v;
                if (v < 5000)
                    _editDraft.Special.WishPoolRewardClaimed = false;
            });
            EditorToggle("许愿池已领奖", special.WishPoolRewardClaimed, v =>
            {
                var target = _editDraft.Special;
                target.WishPoolRewardClaimed = v;
                if (v)
                    target.WishPoolMoney = Math.Max(5000, target.WishPoolMoney);
            });
            EditorSection("小游戏", "开放 / 挑战", () =>
            {
                _editHint = "读取后解锁会合并到全局记录。取消勾选不会清除全局进度。";
                string[] titles = { "捉狼", "鉴定", "滑雪" };
                for (int i = 0; i < titles.Length; i++)
                {
                    int bit = 1 << i;
                    EditorToggle(titles[i], (Editing.TitleMiniGames & bit) != 0,
                        v => Editing.TitleMiniGames = v ? Editing.TitleMiniGames | bit : Editing.TitleMiniGames & ~bit);
                }
                EditorInteger("捉狼胜场", Editing.Challenge?.WolfWins ?? 0, uint.MaxValue,
                    v => (Editing.Challenge ??= new SceneChallengeState()).WolfWins = (uint)v);
            });
        }

        private void RefreshEditorSword()
        {
            if (_editDraft.Preview(0).Equipment[0] == BattleMagicSwordRules.WeaponId)
                _editDraft.RefreshStats(0);
        }

        private void EditorSword()
        {
            var sword = Editing.Battle?.MagicSword ?? new BattleMagicSword();
            string[] elements = { "水", "火", "雷", "风", "土", "无" };
            EditorNumber("攻击加成", sword.AttackBonus, 9999, v =>
            {
                _editDraft.Battle.MagicSword.AttackBonus = v;
                RefreshEditorSword();
            }, warning: v => v > 220 ? "超过正常净化可达的攻击加成上限 220。" : null);
            EditorNumber("能量", (int)sword.Energy, 200, v => _editDraft.Battle.MagicSword.Energy = v);
            EditorInteger("充能系数", sword.ChargeCoefficient, uint.MaxValue, v => _editDraft.Battle.MagicSword.ChargeCoefficient = (uint)v,
                warning: v => v is < 1 or > 20 ? "正常充能系数为 1 至 20。设为 0 后游戏会按 1 处理。" : null);
            EditorChoice("五灵", (int)sword.SelectedElement, elements,
                v =>
                {
                    _editDraft.Battle.MagicSword.SelectedElement = (BattleSwordPurificationElement)v;
                    RefreshEditorSword();
                });
            var faces = SaveManager.ResolveSpecialState(Editing);
            int count = Enumerable.Range(0, 10).Count(i => (faces.PurifiedFaces & (1 << i)) != 0);
            EditorSection("净化剑面", faces.SwordFacesKnown ? $"{count} 面 · {sword.PurificationCount} 级" : "历史未知", () =>
            {
                var special = SaveManager.ResolveSpecialState(Editing);
                _editHint = special.SwordFacesKnown ? "共 10 面，威力计数最高 9 级。魔剑技可单独选择。" : "此档的剑面历史未知。修改会从空白起算并重设威力计数。";
                for (int i = 0; i < 10; i++)
                {
                    int mask = 1 << i;
                    int face = i;
                    EditorToggle(elements[i / 2] + " · 第" + (i % 2 + 1) + "面", (special.PurifiedFaces & mask) != 0,
                        v => _editDraft.SetSwordFace(face, v));
                }
            });
            string Skill(int id) => id == 0 ? "无" : _resources.GetSkillInfos().TryGetValue(id, out var skill) ? skill.Name : id.ToString();
            EditorSection("魔剑技", Skill(sword.SkillId), () =>
            {
                foreach (int id in Enumerable.Range(2201, 24).Prepend(0))
                {
                    bool selected = (Editing.Battle?.MagicSword.SkillId ?? 2224) == id;
                    EditorLink(Skill(id), selected ? "当前" : id.ToString(), selected ? EditorBack :
                        () => EditorChange("魔剑技 · " + Skill(id), () => _editDraft.Battle.MagicSword.SkillId = id, true));
                }
            });
        }
#elif PAL3A
        private TitleAchievementRules _editorTitleRules;

        private void EditorTitles(bool raw)
        {
            _editHint = raw ? "高级模式只改原始标记，不同步物品、同组标记和派生称号。" : "同组标记与称号物品同步增删。获得时也会检查派生称号。";
            foreach (int index in Enumerable.Range(1, 47).Where(i => i != 28))
            {
                if (!raw && index is (>= 9 and <= 12) or (>= 14 and <= 17))
                    continue;
                ulong mask = raw ? 1UL << index : TitleAchievementRules.TitleMask(index);
                ulong active = (Editing.Titles?.MainFlags ?? 0) & mask;
                string name = EditorItemName(TitleAchievementRules.ItemForTitle(index));
                string label = raw ? $"{name} {index}" : name;
                string state = active == mask ? "已获得" : active != 0 ? "部分 · 补齐" : "未获得";
                string change = $"{(raw ? "原始标记" : "称号")} · {label}   {state} → {(active == mask ? "未获得" : "已获得")}";
                EditorLink(label, state, () => EditorChange(change, () => _editDraft.SetTitle(index, active != mask, raw)), toggle: active == mask);
            }
        }

        private void EditorTitleProgress()
        {
            _editorTitleRules ??= TitleAchievementRules.Parse(_resources.ReadBaseDataText(@"datascript\NameSys.txt"));
            _editHint = "达到目标会补发称号。降低次数不会收回已获得的称号。";
            foreach (int index in Enumerable.Range(1, 27))
            {
                int threshold = index == 27 ? 1 : _editorTitleRules.EventThreshold(index);
                int current = Editing.Titles?.Counters[index] ?? 0;
                EditorNumber(EditorItemName(TitleAchievementRules.ItemForTitle(index)) + " " + index,
                    current, 9999999, v => _editDraft.SetTitleCounter(index, v, _editorTitleRules),
                    hint: $"达到 {threshold} 次即同步称号与物品。", display: $"{current} / {threshold}",
                    warning: v => v > threshold ? "数值高于该称号的达成目标，将同时获得该称号。" : null);
            }
            EditorToggle("金像", Editing.Titles?.GoldenStatue == 0x10, v =>
                (Editing.Titles ??= new TitleAchievementProgress()).GoldenStatue = (byte)(v ? 0x10 : 0));
        }

        private void EditorSpecial()
        {
            EditorSection("五灵轮", "灵力 / 次数", () =>
            {
                for (int i = 0; i < 5; i++)
                {
                    int index = i;
                    EditorNumber(FormationLabels[i] + "灵力", Editing.Battle?.SpiritCharges[i] ?? 0, 9,
                        v => _editDraft.Battle.SpiritCharges[index] = v);
                }
                EditorNumber("使用次数", Editing.Battle?.SpiritWheelUseCount ?? 0, 999999,
                    v => _editDraft.Battle.SpiritWheelUseCount = v);
            });
            EditorSection("制作图谱", "学会 / 制作", () =>
            {
                foreach (int id in Enumerable.Range(6301, 40))
                {
                    int state = Editing.Special?.CraftedBlueprints.Contains(id) == true ? 2 :
                        Editing.Special?.KnownBlueprints.Contains(id) == true ? 1 : 0;
                    EditorChoice($"{EditorItemName(id)}  {id}", state, new[] { "未知", "已学", "已制作" }, v =>
                    {
                        var target = _editDraft.Special;
                        if (v > 0)
                            target.KnownBlueprints.Add(id);
                        else
                            target.KnownBlueprints.Remove(id);
                        if (v == 2)
                            target.CraftedBlueprints.Add(id);
                        else
                            target.CraftedBlueprints.Remove(id);
                    });
                }
            }, search: true);
            EditorSection("称号", "同步物品", () => EditorTitles(false), search: true);
            EditorSection("称号进度", "事件计数", EditorTitleProgress, search: true);
            EditorSection("合击记录", "称号统计", () =>
            {
                _editHint = "集齐十种合击会获得对应称号和物品。取消其中一项会同步移除。";
                var combos = _resources.GetComboSkillInfos();
                for (int i = 0; i < 10; i++)
                {
                    int index = i;
                    string name = combos.TryGetValue(501 + i, out var combo) ? combo.Name : $"合击 {i + 1}";
                    EditorToggle(name, ((Editing.Titles?.CombinedAttackFlags ?? 0) & (1U << i)) != 0,
                        v => _editDraft.SetCombinedAttack(index, v));
                }
            });
            EditorLink("原始称号标记", "高级修改", () =>
                _menu.ConfirmAction("原始标记与背包和关联称号分开修改，可能影响后续奖励。通常请用「称号」。",
                    "查看标记", DrawEditor, () => EditorPush("原始称号标记", () => EditorTitles(true), search: true)));
            EditorSection("任务记录", "主线 / 支线", () =>
            {
                _editHint = "同类任务只保留一个当前阶段。曾开启、曾完成表示历史记录。修改不会改变剧情变量。";
                var tasks = _resources.GetGameResourceFile<Core.DataReader.Txt.TaskDefinitionFile>(FileConstants.DataScriptFolderVirtualPath + "task.txt");
                var journal = GameSystems.Task.TaskManager.GetEditorJournal(Editing, tasks);
                foreach (var task in tasks.Tasks)
                {
                    string id = task.Id;
                    string[] options = { "未开启", "进行中", "已完成" };
                    int state = 0;
                    if (journal.TryGetValue(id, out bool done))
                        state = done ? 2 : 1;
                    else if (Editing.CompletedTasks.Contains(id) || Editing.OpenedTasks.Contains(id))
                    {
                        // Historical entries must still allow selecting either live journal state.
                        state = options.Length;
                        options = options.Append(Editing.CompletedTasks.Contains(id) ? "曾完成" : "曾开启").ToArray();
                    }
                    EditorChoice(id + " " + task.Title, state, options,
                        v => GameSystems.Task.TaskManager.EditTask(Editing, tasks, id, v));
                }
            }, search: true);
            bool completed = Editing.CompletedTasks.Contains("041");
            var ghost = GameSystems.MiniGames.GhostHuntingMiniGame.ResolveProgress(Editing.GhostHunt, completed);
            EditorNumber("捉鬼已通关卡", ghost.LastWonLevel + 1, 5, v =>
            {
                ghost.LastWonLevel = v - 1;
                Editing.GhostHunt = ghost;
            });
            if (completed)
                EditorLink("捉鬼已领奖", "任务 041", () => _menu.LibraryMessage("捉鬼奖励", "任务 041 已完成，读档时视为已领奖。请先调整任务记录。", DrawEditor));
            else
                EditorToggle("捉鬼已领奖", ghost.PrizeClaimed, v =>
                {
                    ghost.PrizeClaimed = v;
                    Editing.GhostHunt = ghost;
                });
        }
#endif
    }
}
