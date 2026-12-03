// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private enum NativeSkillFilter
        {
            All = 0,
            Technique = 1,
            Water = 2,
            Fire = 3,
            Thunder = 4,
            Wind = 5,
            Earth = 6,
            Dual = 7,
        }

        private readonly struct NativeSkillTabSpec
        {
            public readonly NativeSkillFilter Filter;
            public readonly string Label;
            public readonly string ArtPrefix;
            public readonly string ActiveArtPath;
            public readonly float X;

            public NativeSkillTabSpec(NativeSkillFilter filter, string label, string artPrefix,
                string activeArtPath, float x)
            {
                Filter = filter;
                Label = label;
                ArtPrefix = artPrefix;
                ActiveArtPath = activeArtPath;
                X = x;
            }
        }

#if PAL3
        private static readonly NativeSkillTabSpec[] NativeSkillTabs =
        {
            new NativeSkillTabSpec(NativeSkillFilter.Technique, "特技", @"ui\GameMainUI\Magic\Skill", @"ui\GameMainUI\Magic\Skill2.tga", 229f),
            new NativeSkillTabSpec(NativeSkillFilter.Water, "水", @"ui\GameMainUI\Magic\Shui", @"ui\GameMainUI\Magic\Shui2.tga", 272f),
            new NativeSkillTabSpec(NativeSkillFilter.Fire, "火", @"ui\GameMainUI\Magic\Huo", @"ui\GameMainUI\Magic\Huo2.tga", 315f),
            new NativeSkillTabSpec(NativeSkillFilter.Thunder, "雷", @"ui\GameMainUI\Magic\Lei", @"ui\GameMainUI\Magic\Lei2.tga", 358f),
            new NativeSkillTabSpec(NativeSkillFilter.Wind, "风", @"ui\GameMainUI\Magic\Feng", @"ui\GameMainUI\Magic\Feng2.tga", 401f),
            new NativeSkillTabSpec(NativeSkillFilter.Earth, "土", @"ui\GameMainUI\Magic\Tu", @"ui\GameMainUI\Magic\Tu2.tga", 444f),
            new NativeSkillTabSpec(NativeSkillFilter.Dual, "双", @"ui\GameMainUI\Magic\Suang", @"ui\GameMainUI\Magic\Suang2.tga", 487f),
        };
#elif PAL3A
        private static readonly NativeSkillTabSpec[] NativeSkillTabs =
        {
            new NativeSkillTabSpec(NativeSkillFilter.Technique, "特技", @"ui\gamemainui\magic\skill", @"ui\gamemainui\magic\skill2.tga", 267f),
            new NativeSkillTabSpec(NativeSkillFilter.Water, "水", @"ui\gamemainui\magic\shui", @"ui\gamemainui\magic\shui2.tga", 313f),
            new NativeSkillTabSpec(NativeSkillFilter.Fire, "火", @"ui\gamemainui\magic\huo", @"ui\gamemainui\magic\huo2.tga", 357f),
            new NativeSkillTabSpec(NativeSkillFilter.Thunder, "雷", @"ui\gamemainui\magic\lei", @"ui\gamemainui\magic\lei2.tga", 402f),
            new NativeSkillTabSpec(NativeSkillFilter.Wind, "风", @"ui\gamemainui\magic\feng", @"ui\gamemainui\magic\feng2.tga", 447f),
            new NativeSkillTabSpec(NativeSkillFilter.Earth, "土", @"ui\gamemainui\magic\tu", @"ui\gamemainui\magic\tu2.tga", 492f),
            new NativeSkillTabSpec(NativeSkillFilter.Dual, "双", @"ui\gamemainui\magic\suang", @"ui\gamemainui\magic\suang2.tga", 537f),
        };
#endif

        private NativeSkillFilter _nativeSkillFilter = NativeSkillFilter.All;

        internal void ShowNativeSkills(PlayerActorId actor, int page = 0, int? selected = null)
        {
            if (!CheckPartyMember(actor))
            {
                return;
            }

            int actorId = (int)actor;
            _nativeActor = actorId;
            IReadOnlyList<PlayerActorId> team = _teamManager.GetActorsInTeam();

            (int Id, string Name, int Uses, int Proficiency)[] allSkills = _progress.GetSkills(actorId);
            if (selected.HasValue && _nativeSkillFilter != NativeSkillFilter.All &&
                _progress.TryGetSkillInfo(selected.Value, out SkillInfo selInfo) &&
                !MatchesNativeSkillFilter(selInfo, _nativeSkillFilter))
            {
                _nativeSkillFilter = NativeSkillFilter.All;
            }

            List<(int Id, string Name, int Uses, int Proficiency, SkillInfo Info)> filtered =
                CollectNativeSkills(allSkills, _nativeSkillFilter);

            int? initialSkillId = null;
            if (selected.HasValue && filtered.Any(entry => entry.Id == selected.Value))
            {
                initialSkillId = selected.Value;
            }
            else if (filtered.Count > 0)
            {
                int pageIndex = Math.Clamp(page, 0, Math.Max(0, (filtered.Count - 1) / 8));
                initialSkillId = filtered[Math.Clamp(pageIndex * 8, 0, filtered.Count - 1)].Id;
            }

            NativeMenuView view = NativeBegin(NativeMenuPage.Skills, "仙术", CloseNativePartyPage);
            DrawNativePartyRightFrame(view, @"ui\GameMainUI\Magic\Frame.tga");
            DrawNativeTopAttributeFrame(view, actor,
                @"ui\GameMainUI\Communal\PropTopFrame\TopFrameRM.tga",
                @"ui\gamemainui\magic\topframexs.tga");
            DrawNativeSkillTopVitals(view, actorId, allSkills.Length, filtered.Count);

#if PAL3
            Rect infoRect = new Rect(10f, 125f, 192f, 414f);
            DrawNativePicture(view, @"ui\GameMainUI\Magic\Info.tga", infoRect);
            DrawNativePicture(view, @"ui\GameMainUI\Magic\xs.tga",
                new Rect(infoRect.x + 34f, infoRect.y + 34f, infoRect.width - 68f, 186f),
                preserveAspect: true, color: new Color(1f, 1f, 1f, 0.35f));

            DrawNativePicture(view, @"ui\GameMainUI\Magic\ListFrame.tga", new Rect(212f, 125f, 372f, 414f));
            const float tabY = 124f;
            const float tabW = 41f;
            const float tabH = 52f;
            Rect scrollRect = new Rect(224f, 200f, 348f, 326f);
            Rect allTabRect = new Rect(531f, 132f, 46f, 34f);
#elif PAL3A
            Rect infoRect = new Rect(5f, 121f, 248f, 418f);
            DrawNativePicture(view, @"ui\gamemainui\communal\info.tga", infoRect);
            DrawNativePicture(view, @"ui\gamemainui\magic\xs.tga",
                new Rect(infoRect.x + 18f, infoRect.y + 14f, infoRect.width - 36f, 220f),
                preserveAspect: true, color: new Color(1f, 1f, 1f, 0.35f));

            DrawNativePicture(view, @"ui\gamemainui\communal\listframe.tga", new Rect(254f, 121f, 339f, 418f));
            const float tabY = 117f;
            const float tabW = 42f;
            const float tabH = 52f;
            Rect scrollRect = new Rect(266f, 198f, 316f, 328f);
            Rect allTabRect = new Rect(527, 94, 52, 25);
#endif

            for (int i = 0; i < NativeSkillTabs.Length; i++)
            {
                NativeSkillTabSpec tab = NativeSkillTabs[i];
                bool isCurrent = _nativeSkillFilter == tab.Filter;
                string art = isCurrent ? tab.ActiveArtPath : tab.ArtPrefix;
                NativeSkillFilter nextFilter = isCurrent ? NativeSkillFilter.All : tab.Filter;
                Button tabBtn = NativeButton(tab.Label, new Rect(tab.X, tabY, tabW, tabH), () =>
                {
                    PlayNativeSfx(NativeSfxOk);
                    _nativeSkillFilter = nextFilter;
                    ShowNativeSkills(actor, 0, null);
                }, art);
                tabBtn.gameObject.name = "SkillTab " + tab.Label;
            }

            Button allBtn = NativeButton("全部", allTabRect, () =>
            {
                PlayNativeSfx(NativeSfxOk);
                _nativeSkillFilter = NativeSkillFilter.All;
                ShowNativeSkills(actor, 0, null);
            });
            allBtn.gameObject.name = "SkillTabAll";
            if (_nativeSkillFilter == NativeSkillFilter.All)
            {
                DrawNativeOutline(view, new Rect(0f, 0f, allTabRect.width, allTabRect.height),
                    NativeGoldBorder, 2f, allBtn.transform);
            }

            // Column headers above list (aligned to viewport width excluding 22px scrollbar).
            float colW = scrollRect.width - 24f;
            TextMeshProUGUI hdrName = view.Text("SkillColName", "名称",
                new Rect(scrollRect.x + 6f, scrollRect.y - 20f, colW - 156f, 18f), 12, NativeInk);
            hdrName.alignment = TextAlignmentOptions.MidlineLeft;
            hdrName.raycastTarget = false;

            TextMeshProUGUI hdrCost = view.Text("SkillColCost", "消耗",
                new Rect(scrollRect.x + colW - 150f, scrollRect.y - 20f, 58f, 18f), 12, NativeInk);
            hdrCost.alignment = TextAlignmentOptions.Center;
            hdrCost.raycastTarget = false;

            TextMeshProUGUI hdrLv = view.Text("SkillColLv", "等级",
                new Rect(scrollRect.x + colW - 92f, scrollRect.y - 20f, 40f, 18f), 12, NativeInk);
            hdrLv.alignment = TextAlignmentOptions.Center;
            hdrLv.raycastTarget = false;

            TextMeshProUGUI hdrUses = view.Text("SkillColUses", "次数",
                new Rect(scrollRect.x + colW - 50f, scrollRect.y - 20f, 48f, 18f), 12, NativeInk);
            hdrUses.alignment = TextAlignmentOptions.MidlineRight;
            hdrUses.raycastTarget = false;

            // Left detail panel elements.
#if PAL3
            float topInnerX = infoRect.x + 44f;
            float topInnerW = infoRect.width - 88f;
            float nameY = infoRect.y + 30f;
            const int nameSize = 18;
            float typeY = infoRect.y + 60f;
            const float typeHeight = 36;
            float masteryY = infoRect.y + 104f;
            const float masteryH = 72f;
            float costY = infoRect.y + 183f;
            const int costSize = 13;
            float descInnerX = infoRect.x + 16f;
            float descInnerW = infoRect.width - 32f;
            float descY = infoRect.y + 258f;
            const float descH = 108f;
#elif PAL3A
            float topInnerX = infoRect.x + 18f;
            float topInnerW = infoRect.width - 36f;
            float nameY = infoRect.y + 18f;
            const int nameSize = 17;
            float typeY = infoRect.y + 44f;
            const float typeHeight = 20;
            float masteryY = infoRect.y + 68f;
            const float masteryH = 38f;
            float costY = infoRect.y + 110f;
            const int costSize = 13;
            float descInnerX = infoRect.x + 16f;
            float descInnerW = infoRect.width - 32f;
            float descY = infoRect.y + 266f;
            const float descH = 92f;
#endif
            TextMeshProUGUI detailName = view.Text("SkillDetailName", string.Empty,
                new Rect(topInnerX, nameY, topInnerW, 24f), nameSize, NativeLight);
            detailName.alignment = TextAlignmentOptions.Center;
            detailName.raycastTarget = false;

            TextMeshProUGUI detailType = view.Text("SkillDetailType", string.Empty,
                new Rect(topInnerX, typeY, topInnerW, typeHeight), 13, NativeLight);
            detailType.alignment = TextAlignmentOptions.Center;
            detailType.raycastTarget = false;

            TextMeshProUGUI detailMastery = view.Text("SkillDetailMastery", string.Empty,
                new Rect(topInnerX, masteryY, topInnerW, masteryH), 13, NativeLight);
            detailMastery.alignment = TextAlignmentOptions.TopLeft;
            detailMastery.raycastTarget = false;

            TextMeshProUGUI detailCost = view.Text("SkillDetailCost", string.Empty,
                new Rect(topInnerX, costY, topInnerW, 40f), costSize, NativeLight);
            detailCost.alignment = TextAlignmentOptions.TopLeft;
            detailCost.raycastTarget = false;

            TextMeshProUGUI detailDesc = NativeDescription("SkillDetailDesc", new Rect(descInnerX, descY, descInnerW, descH), 14, out ScrollRect descriptionScroll);

            string noteText = string.Empty;

            int? activeSkillId = initialSkillId;
            Button castButton = null;
            TextMeshProUGUI castButtonLabel = null;
            var rowHighlights = new Dictionary<int, Image>();
            var skillLookup = allSkills.ToDictionary(entry => entry.Id);

            void UpdateSkillDetail(int? skillId, bool lockSelection)
            {
                if (lockSelection)
                {
                    activeSkillId = skillId;
                }

                int? displayId = skillId ?? activeSkillId;
                foreach (KeyValuePair<int, Image> pair in rowHighlights)
                {
                    pair.Value.enabled = activeSkillId.HasValue && pair.Key == activeSkillId.Value;
                }

                if (!displayId.HasValue || !skillLookup.TryGetValue(displayId.Value, out var learned) ||
                    !_progress.TryGetSkillInfo(displayId.Value, out SkillInfo info))
                {
                    detailName.text = "尚未习得";
                    detailType.text = GetNativeSkillFilterLabel(_nativeSkillFilter);
                    detailMastery.text = string.Empty;
                    detailCost.text = string.Empty;
                    detailDesc.text = allSkills.Length == 0
                        ? "当前角色尚未习得任何仙术或特技。"
                        : "当前分类下暂无已习得技能。";
                    noteText = string.Empty;
                    ResizeNativeDescription(detailDesc, descriptionScroll);
                    if (castButton != null)
                    {
                        castButton.interactable = false;
                    }

                    if (castButtonLabel != null)
                    {
                        castButtonLabel.text = "无法施放";
                    }

                    return;
                }

                detailName.text = info.Name;
                detailType.text = $"{DescribeNativeSkillCategory(info)} · {DescribeNativeTargetRange(info.TargetRangeType)}";

                string nextThresholdText = FormatNativeSkillNextRank(learned.Uses, learned.Proficiency, info);
                detailMastery.text = $"熟练等级：Lv.{learned.Proficiency}\n使用 {learned.Uses} 次 · {nextThresholdText}";
                detailCost.text = $"消耗：气 {info.SpConsumeValue}  神 {info.MpConsumeValue}";
                detailDesc.text = FormatNativeDescription(info.Description);

                bool fieldUsable = _progress.TryGetFieldSkill(actor, displayId.Value, out _);
                if (fieldUsable)
                {
                    if (info.SpecialConsumeType == 10)
                    {
                        noteText = $"场外按恢复的精扣钱 · 需至少 {info.SpecialConsumeValue} 文";
                    }
                    else if (info.AttributeImpacts != null &&
                        info.AttributeImpacts.Values.Any(impact => impact.Type == AttributeImpactType.Percentage))
                    {
                        noteText = "场外按施术者等级恢复，可能无法回满";
                    }
                    else
                    {
                        noteText = "可在战斗外施放，点击“施放”选择目标";
                    }
                }
                else
                {
                    noteText = "仅限战斗中施放";
                }

                detailDesc.text += "\n<color=#DC307D>" + noteText + "</color>";
                ResizeNativeDescription(detailDesc, descriptionScroll);

                bool activeUsable = activeSkillId.HasValue && _progress.TryGetFieldSkill(actor, activeSkillId.Value, out _);
                if (castButton != null)
                {
                    if (castButton.interactable != activeUsable)
                    {
                        castButton.interactable = activeUsable;
                        view.RefreshNavigation();
                    }
                }

                if (castButtonLabel != null)
                {
                    castButtonLabel.text = activeUsable ? "施放" : "仅限战斗";
                }
            }

            void CastSkill(int? skillId)
            {
                if (!skillId.HasValue || !_progress.TryGetFieldSkill(actor, skillId.Value, out SkillInfo info))
                {
                    PlayNativeSfx(NativeSfxError);
                    return;
                }

                PlayNativeSfx(NativeSfxOk);
                ShowRecoveryTargets(info.Name, info.TargetRangeType,
                    () => ShowNativeSkills(actor, page, skillId.Value),
                    target => _progress.CanUseFieldSkill(actor, skillId.Value, target),
                    target => _progress.TryUseFieldSkill(actor, skillId.Value, target));
            }

            castButton = NativeButton("施放",
                new Rect(infoRect.x + (infoRect.width - 136f) * 0.5f, infoRect.yMax - 42f, 136f, 32f),
                () => CastSkill(activeSkillId));
            castButtonLabel = castButton.GetComponentInChildren<TextMeshProUGUI>();

            const float rowHeight = 32f;
            const float rowStride = 34f;
            float contentHeight = Math.Max(scrollRect.height, filtered.Count * rowStride + 4f);
            ScrollRect scroll = view.Scroll("SkillScroll", scrollRect, contentHeight);
            float rowWidth = Math.Max(180f, scroll.content.sizeDelta.x - 2f);

            Button preferred = null;
            if (filtered.Count == 0)
            {
                TextMeshProUGUI empty = view.Text("EmptySkillList",
                    allSkills.Length == 0 ? "尚未习得技能" : "此分类暂无已习得技能",
                    new Rect(12f, 24f, rowWidth - 24f, 28f), 15, NativeMutedInk, scroll.content);
                empty.alignment = TextAlignmentOptions.Center;
                empty.raycastTarget = false;
            }
            else
            {
                for (int i = 0; i < filtered.Count; i++)
                {
                    var entry = filtered[i];
                    float rowY = i * rowStride;
                    bool isFieldUsable = _progress.TryGetFieldSkill(actor, entry.Id, out _);
                    string rowArt = entry.Info.Type == SkillType.Technique
                        ? @"ui\GameMainUI\Magic\Skill_Grid.tga"
                        : @"ui\GameMainUI\Magic\Magic_Grid.tga";

                    Button row = NativeButton(string.Empty, new Rect(0f, rowY, rowWidth, rowHeight), () =>
                    {
                        PlayNativeSfx(NativeSfxSelect);
                        UpdateSkillDetail(entry.Id, lockSelection: true);
                    }, rowArt, parent: scroll.content);
                    row.gameObject.name = "SkillRow " + entry.Id;

                    Image highlight = DrawNativeSolidBox(view, "SelectHighlight",
                        new Rect(0f, 0f, rowWidth, rowHeight), NativeRowHighlight, row.transform);
                    highlight.enabled = activeSkillId == entry.Id;
                    rowHighlights[entry.Id] = highlight;

                    string displayName = isFieldUsable ? $"{entry.Name} [场外]" : entry.Name;
                    TextMeshProUGUI nameTxt = view.Text("Name", displayName,
                        new Rect(8f, 0f, rowWidth - 162f, rowHeight), 14,
                        isFieldUsable ? NativeStatUp : NativeInk, row.transform);
                    nameTxt.alignment = TextAlignmentOptions.MidlineLeft;
                    nameTxt.raycastTarget = false;

                    string costText = FormatNativeSkillCostShort(entry.Info);
                    TextMeshProUGUI costTxt = view.Text("Cost", costText,
                        new Rect(rowWidth - 152f, 0f, 58f, rowHeight), 12, NativeInk, row.transform);
                    costTxt.alignment = TextAlignmentOptions.Center;
                    costTxt.raycastTarget = false;

                    TextMeshProUGUI lvTxt = view.Text("Lv", $"Lv.{entry.Proficiency}",
                        new Rect(rowWidth - 94f, 0f, 40f, rowHeight), 12, NativeInk, row.transform);
                    lvTxt.alignment = TextAlignmentOptions.Center;
                    lvTxt.raycastTarget = false;

                    TextMeshProUGUI usesTxt = view.Text("Uses", $"{entry.Uses}次",
                        new Rect(rowWidth - 52f, 0f, 48f, rowHeight), 12, NativeMutedInk, row.transform);
                    usesTxt.alignment = TextAlignmentOptions.MidlineRight;
                    usesTxt.raycastTarget = false;

                    AttachNativeRowHook(row.gameObject,
                        () => UpdateSkillDetail(entry.Id, lockSelection: false),
                        onSelect: () => UpdateSkillDetail(entry.Id, lockSelection: true),
                        onHoverExit: () => UpdateSkillDetail(null, lockSelection: false),
                        onMouseDoubleClick: () =>
                        {
                            UpdateSkillDetail(entry.Id, lockSelection: true);
                            CastSkill(entry.Id);
                        });

                    if (activeSkillId == entry.Id || preferred == null)
                    {
                        preferred = row;
                    }
                }
            }

            if (filtered.Count > 8 && page > 0)
            {
                float maxScroll = Math.Max(1f, contentHeight - scrollRect.height);
                float offset = Math.Clamp(page * 8 * rowStride, 0f, maxScroll);
                scroll.verticalNormalizedPosition = 1f - offset / maxScroll;
            }

            UpdateSkillDetail(activeSkillId, lockSelection: true);

            DrawNativePartySidebar(view, team, actor, nextActor =>
            {
                PlayNativeSfx(NativeSfxOk);
                ShowNativeSkills(nextActor, 0, null);
            });
            WireNativeActorCycle(team, actor, nextActor => ShowNativeSkills(nextActor, 0, null));

            NativeComplete(preferred ?? castButton);
        }

        private void DrawNativeSkillTopVitals(NativeMenuView view, int actorId, int totalLearned, int shownCount)
        {
#if PAL3A
            DrawNativeHeaderPaper(view);
#endif
            int[] cur = _progress.GetCurrentAttributes(actorId);
            int[] max = _progress.GetMaximumAttributes(actorId);

            TextMeshProUGUI title = view.Text("SkillTopTitle",
                $"仙术特技 · {GetNativeSkillFilterLabel(_nativeSkillFilter)}",
                new Rect(348f, 12f, 224f, 24f), 17, NativeInk);
            title.alignment = TextAlignmentOptions.MidlineLeft;
            title.raycastTarget = false;

            TextMeshProUGUI vitals = view.Text("SkillTopVitals",
                $"精 {cur[0]}/{max[0]}   气 {cur[1]}/{max[1]}   神 {cur[2]}/{max[2]}",
                new Rect(348f, 44f, 232f, 22f), 13, NativeInk);
            vitals.alignment = TextAlignmentOptions.MidlineLeft;
            vitals.textWrappingMode = TextWrappingModes.NoWrap;
            vitals.enableAutoSizing = true;
            vitals.fontSizeMin = 11;
            vitals.fontSizeMax = 13;
            vitals.raycastTarget = false;

            TextMeshProUGUI count = view.Text("SkillTopCount",
                $"已习得 {totalLearned} 项 · 当前显示 {shownCount} 项",
                new Rect(348f, 74f, 228f, 20f), 12, NativeMutedInk);
            count.alignment = TextAlignmentOptions.MidlineLeft;
            count.raycastTarget = false;
        }

        private List<(int Id, string Name, int Uses, int Proficiency, SkillInfo Info)> CollectNativeSkills(
            (int Id, string Name, int Uses, int Proficiency)[] allSkills, NativeSkillFilter filter)
        {
            var result = new List<(int Id, string Name, int Uses, int Proficiency, SkillInfo Info)>();
            foreach (var entry in allSkills)
            {
                if (!_progress.TryGetSkillInfo(entry.Id, out SkillInfo info))
                {
                    continue;
                }

                if (MatchesNativeSkillFilter(info, filter))
                {
                    result.Add((entry.Id, entry.Name, entry.Uses, entry.Proficiency, info));
                }
            }

            return result;
        }

        private static bool MatchesNativeSkillFilter(SkillInfo info, NativeSkillFilter filter)
        {
            if (filter == NativeSkillFilter.All)
            {
                return true;
            }

            if (info.Type is SkillType.Technique or SkillType.WeaponMagic)
            {
                return filter == NativeSkillFilter.Technique;
            }

            int elementCount = info.ElementAttributes?.Count ?? 0;
            if (elementCount >= 2)
            {
                return filter == NativeSkillFilter.Dual;
            }

            if (elementCount == 1)
            {
                ObjectElementType element = info.ElementAttributes.First();
                return filter switch
                {
                    NativeSkillFilter.Water => element == ObjectElementType.Water,
                    NativeSkillFilter.Fire => element == ObjectElementType.Fire,
                    NativeSkillFilter.Wind => element == ObjectElementType.Wind,
                    NativeSkillFilter.Thunder => element == ObjectElementType.Thunder,
                    NativeSkillFilter.Earth => element == ObjectElementType.Earth,
                    _ => false,
                };
            }

            return filter == NativeSkillFilter.Technique;
        }

        private static string GetNativeSkillFilterLabel(NativeSkillFilter filter)
        {
            return filter switch
            {
                NativeSkillFilter.Technique => "特技",
                NativeSkillFilter.Water => "水系仙术",
                NativeSkillFilter.Fire => "火系仙术",
                NativeSkillFilter.Thunder => "雷系仙术",
                NativeSkillFilter.Wind => "风系仙术",
                NativeSkillFilter.Earth => "土系仙术",
                NativeSkillFilter.Dual => "双属性仙术",
                _ => "全部",
            };
        }

        private static string DescribeNativeSkillCategory(SkillInfo info)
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

        private static string DescribeNativeTargetRange(TargetRangeType range)
        {
            return range switch
            {
                TargetRangeType.FirstPartySingle => "我方单体",
                TargetRangeType.FirstPartyAll => "我方全体",
                TargetRangeType.EnemyPartySingle => "敌方单体",
                TargetRangeType.EnemyPartyAll => "敌方全体",
                TargetRangeType.EnemyPartyOneRow => "敌方一排",
                TargetRangeType.EnemyPartyOneColumn => "敌方一列",
                _ => "单体",
            };
        }

        private static string FormatNativeSkillCostShort(SkillInfo info)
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

        private static string FormatNativeSkillNextRank(int uses, int proficiency, SkillInfo info)
        {
            if (info.Type is not (SkillType.AssistMagic or SkillType.DamageMagic or SkillType.RecoverMagic) ||
                info.CumulativeUseThresholds == null || info.CumulativeUseThresholds.Length == 0)
            {
                return "熟练度：固定";
            }

            for (int i = 0; i < info.CumulativeUseThresholds.Length; i++)
            {
                int threshold = info.CumulativeUseThresholds[i];
                if (threshold > uses)
                {
                    return $"距 Lv.{proficiency + 1} 还需 {threshold - uses} 次";
                }
            }

            return "已达最高熟练等级";
        }
    }
}
