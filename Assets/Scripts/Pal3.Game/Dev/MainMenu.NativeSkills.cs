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

        private readonly struct NativeSkillColumnLayout
        {
            public readonly bool TwoColumn;
            public readonly float NameX;
            public readonly float NameWidth;
            public readonly float CostX;
            public readonly float CostWidth;
            public readonly float LvX;
            public readonly float LvWidth;
            public readonly float UsesX;
            public readonly float UsesWidth;

            public NativeSkillColumnLayout(
                bool twoColumn,
                float nameX,
                float nameWidth,
                float costX,
                float costWidth,
                float lvX = 0f,
                float lvWidth = 0f,
                float usesX = 0f,
                float usesWidth = 0f)
            {
                TwoColumn = twoColumn;
                NameX = nameX;
                NameWidth = nameWidth;
                CostX = costX;
                CostWidth = costWidth;
                LvX = lvX;
                LvWidth = lvWidth;
                UsesX = usesX;
                UsesWidth = usesWidth;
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

        internal void ShowNativeSkills(PlayerActorId actor, int page = 0, int? selected = null, float? scrollY = null)
        {
            if (!CheckPartyMember(actor))
            {
                return;
            }

            int actorId = (int)actor;
            _nativeActor = actorId;
            IReadOnlyList<PlayerActorId> team = _teamManager.GetActorsInMenuOrder();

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
            const string infoArt = @"ui\GameMainUI\Magic\Info.tga";
            DrawNativePicture(view, infoArt, infoRect);

            // Both original layers include a pale inset. Keep the frame and redraw the motif at native size.
            Rect panel = new Rect(infoRect.x + 17f, infoRect.y + 4f, 156f, 242f);
            DrawNativeSolidBox(view, "SkillDetailBackground", panel, Color.black);
            view.Picture(infoArt, new Rect(infoRect.x + 34f, infoRect.y + 32f, 118f, 192f),
                crop: new Rect(34f, 190f, 118f, 192f));

            // Mirror the lower half of the nameplate so its rounded corners have no pale fringe.
            Rect halfPlate = new Rect(infoRect.x + 45f, infoRect.y + 20f, 96f, 11f);
            Rect plateCrop = new Rect(45f, 383f, 96f, 11f);
            view.Picture(infoArt, halfPlate, crop: plateCrop);
            Image upperPlate = view.Picture(infoArt, halfPlate, crop: plateCrop);
            if (upperPlate != null)
            {
                upperPlate.rectTransform.localScale = new Vector3(1f, -1f, 1f);
            }

            DrawNativeSolidBox(view, "SkillDetailTint", panel, new Color32(76, 151, 104, 89));

            DrawNativePicture(view, @"ui\GameMainUI\Magic\ListFrame.tga", new Rect(212f, 125f, 372f, 394f));
            const float tabY = 124f;
            const float tabW = 41f;
            const float tabH = 52f;
            const float headerY = 180f;
            Rect scrollRect = new Rect(230f, 200f, 335f, 274f);
            Rect allTabRect = new Rect(531f, 132f, 46f, 34f);
#elif PAL3A
            Rect infoRect = new Rect(5f, 121f, 248f, 418f);
            DrawNativePicture(view, @"ui\gamemainui\communal\info.tga", infoRect);
            DrawNativePicture(view, @"ui\gamemainui\magic\xs.tga",
                new Rect(5f, 122f, 248f, 250f),
                preserveAspect: false, color: new Color(1f, 1f, 1f, 0.18f));

            DrawNativePicture(view, @"ui\gamemainui\communal\listframe.tga", new Rect(254f, 121f, 339f, 418f));
            const float tabY = 117f;
            const float tabW = 42f;
            const float tabH = 52f;
            const float headerY = 175f;
            Rect scrollRect = new Rect(264f, 196f, 318f, 304f);
            Rect allTabRect = new Rect(524f, 11f, 56f, 24f);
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

            bool isTechniqueTab = _nativeSkillFilter == NativeSkillFilter.Technique;
            const float rowHeight = 32f;
            const float rowStride = 34f;
            float contentHeight = Math.Max(scrollRect.height, filtered.Count * rowStride + 4f);
            ScrollRect scroll = view.Scroll("SkillScroll", scrollRect, contentHeight);
            float rowWidth = Math.Max(180f, scroll.content.sizeDelta.x - 2f);
            NativeSkillColumnLayout columns = BuildNativeSkillColumns(rowWidth, isTechniqueTab);

            // Column headers above list share the exact normalized divider geometry used by rows.
            TextMeshProUGUI hdrName = view.Text("SkillColName", "名称",
                new Rect(scrollRect.x + columns.NameX, headerY, columns.NameWidth, 18f), 12, NativeInk);
            hdrName.alignment = TextAlignmentOptions.MidlineLeft;
            hdrName.textWrappingMode = TextWrappingModes.NoWrap;
            hdrName.enableAutoSizing = true;
            hdrName.fontSizeMin = 10.5f;
            hdrName.fontSizeMax = 12f;
            hdrName.raycastTarget = false;

            TextMeshProUGUI hdrCost = view.Text("SkillColCost", "消耗",
                new Rect(scrollRect.x + columns.CostX, headerY, columns.CostWidth, 18f), 12, NativeInk);
            hdrCost.alignment = TextAlignmentOptions.Center;
            hdrCost.textWrappingMode = TextWrappingModes.NoWrap;
            hdrCost.enableAutoSizing = true;
            hdrCost.fontSizeMin = 10.5f;
            hdrCost.fontSizeMax = 12f;
            hdrCost.raycastTarget = false;

            if (!columns.TwoColumn)
            {
                TextMeshProUGUI hdrLv = view.Text("SkillColLv", "等级",
                    new Rect(scrollRect.x + columns.LvX, headerY, columns.LvWidth, 18f), 12, NativeInk);
                hdrLv.alignment = TextAlignmentOptions.Center;
                hdrLv.textWrappingMode = TextWrappingModes.NoWrap;
                hdrLv.enableAutoSizing = true;
                hdrLv.fontSizeMin = 10.5f;
                hdrLv.fontSizeMax = 12f;
                hdrLv.raycastTarget = false;

                TextMeshProUGUI hdrUses = view.Text("SkillColUses", "次数",
                    new Rect(scrollRect.x + columns.UsesX, headerY, columns.UsesWidth, 18f), 12, NativeInk);
                hdrUses.alignment = TextAlignmentOptions.Center;
                hdrUses.textWrappingMode = TextWrappingModes.NoWrap;
                hdrUses.enableAutoSizing = true;
                hdrUses.fontSizeMin = 10.5f;
                hdrUses.fontSizeMax = 12f;
                hdrUses.raycastTarget = false;
            }

            // Left detail panel elements padded inside the upper dark preview cavity, middle desc chamber, and lower short-effect footer.
#if PAL3
            float topInnerX = infoRect.x + 32f;
            float topInnerW = 122f;
            float nameY = infoRect.y + 33f;
            const int nameSize = 17;
            float typeY = infoRect.y + 59f;
            const float typeHeight = 32f;
            float masteryY = infoRect.y + 93f;
            const float masteryH = 50f;
            float costY = infoRect.y + 145f;
            const float costHeight = 32f;
            const int costSize = 13;
            Rect castButtonRect = new Rect(infoRect.x + 36f, infoRect.y + 189f, 114f, 30f);
            Rect descRect = new Rect(infoRect.x + 18f, infoRect.y + 263f, 154f, 108f);
            Rect effectRect = new Rect(infoRect.x + 18f, infoRect.y + 388f, 154f, 20f);
            const int effectFontSize = 13;
#elif PAL3A
            float topInnerX = infoRect.x + 21f;
            float topInnerW = 190f;
            float nameY = infoRect.y + 19f;
            const int nameSize = 17;
            float typeY = infoRect.y + 47f;
            const float typeHeight = 22f;
            float masteryY = infoRect.y + 77f;
            const float masteryH = 44f;
            float costY = infoRect.y + 127f;
            const float costHeight = 40f;
            const int costSize = 13;
            Rect castButtonRect = new Rect(infoRect.x + 59f, infoRect.y + 203f, 132f, 30f);
            Rect descRect = new Rect(infoRect.x + 13f, infoRect.y + 259f, 222f, 98f);
            Rect effectRect = new Rect(infoRect.x + 13f, infoRect.y + 374f, 222f, 34f);
            const int effectFontSize = 14;

            // Keep dynamic skill details readable over the red diagram without covering the baked right caption (x>=224).
            DrawNativeSolidBox(view, "SkillDetailTextBackdrop",
                new Rect(topInnerX, nameY - 3f, topInnerW, costY + costHeight - nameY + 6f),
                new Color32(10, 14, 34, 224));
#endif
#if PAL3
            Rect nameRect = new Rect(56f, 130f, 100f, 32f);
#elif PAL3A
            Rect nameRect = new Rect(topInnerX, nameY, topInnerW, 24f);
#endif
            TextMeshProUGUI detailName = view.Text("SkillDetailName", string.Empty,
                nameRect, nameSize, NativeLight);
            detailName.alignment = TextAlignmentOptions.Center;
            detailName.textWrappingMode = TextWrappingModes.NoWrap;
            detailName.enableAutoSizing = true;
            detailName.fontSizeMin = 13f;
            detailName.fontSizeMax = nameSize;
            detailName.raycastTarget = false;

            TextMeshProUGUI detailType = view.Text("SkillDetailType", string.Empty,
                new Rect(topInnerX, typeY, topInnerW, typeHeight), costSize, NativeLight);
            detailType.alignment = TextAlignmentOptions.Center;
            detailType.raycastTarget = false;

            TextMeshProUGUI detailMastery = view.Text("SkillDetailMastery", string.Empty,
                new Rect(topInnerX, masteryY, topInnerW, masteryH), costSize, NativeLight);
            detailMastery.alignment = TextAlignmentOptions.TopLeft;
            detailMastery.raycastTarget = false;

            TextMeshProUGUI detailCost = view.Text("SkillDetailCost", string.Empty,
                new Rect(topInnerX, costY, topInnerW, costHeight), costSize, NativeLight);
            detailCost.alignment = TextAlignmentOptions.TopLeft;
            detailCost.raycastTarget = false;

            TextMeshProUGUI detailDesc = NativeDescription("SkillDetailDesc", descRect, 14, out ScrollRect descriptionScroll);

            TextMeshProUGUI detailEffect = view.Text("SkillDetailEffect", string.Empty,
                effectRect, effectFontSize, NativeInk);
            detailEffect.alignment = TextAlignmentOptions.MidlineLeft;
            detailEffect.textWrappingMode = TextWrappingModes.NoWrap;
            detailEffect.overflowMode = TextOverflowModes.Ellipsis;
            detailEffect.enableAutoSizing = true;
            detailEffect.fontSizeMin = 11f;
            detailEffect.fontSizeMax = effectFontSize;
            detailEffect.raycastTarget = false;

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
                int? highlightId = view.Highlights.PreviewingDrag ? displayId : activeSkillId;
                foreach (KeyValuePair<int, Image> pair in rowHighlights)
                {
                    pair.Value.enabled = pair.Key == highlightId;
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
                    detailEffect.text = string.Empty;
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
                string usage = ShowNativeSkillUses(learned.Id) ? $"使用 {learned.Uses} 次 · " : string.Empty;
                detailMastery.text = $"熟练等级：Lv.{learned.Proficiency}\n{usage}{nextThresholdText}";
                detailCost.text = $"消耗：气 {info.SpConsumeValue}  神 {info.MpConsumeValue}";

                SplitNativeSkillDescription(info, out string longDescription, out string shortEffect);
                detailDesc.text = longDescription;
                detailEffect.text = shortEffect;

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
                float position = scroll.content.anchoredPosition.y;
                DrawRecoveryTargets(info.Name, info.TargetRangeType,
                    () => ShowNativeSkills(actor, page, skillId.Value, position),
                    target => _progress.CanUseFieldSkill(actor, skillId.Value, target),
                    Cast);

                (bool Used, string Upgrade, PlayerActorId[] EffectTargets) Cast(PlayerActorId? target)
                {
                    if (!_progress.TryUseFieldSkill(actor, skillId.Value, target, out int rank, out string learned,
                        out var effectTargets))
                        return (false, null, null);
                    if (rank == 0)
                        return (true, null, effectTargets);

                    string message = $"{_progress.GetName(actorId)}的「{info.Name}」升至 {rank} 级";
                    if (!string.IsNullOrEmpty(learned))
                        message += $"\n学会了「{learned}」";
                    return (true, message, effectTargets);
                }
            }

            castButton = NativeButton("施放", castButtonRect, () => CastSkill(activeSkillId));
            castButtonLabel = castButton.GetComponentInChildren<TextMeshProUGUI>();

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
                string rowArt = columns.TwoColumn
                    ? @"ui\GameMainUI\Magic\Skill_Grid.tga"
                    : @"ui\GameMainUI\Magic\Magic_Grid.tga";

                for (int i = 0; i < filtered.Count; i++)
                {
                    var entry = filtered[i];
                    float rowY = i * rowStride;
                    bool isFieldUsable = _progress.TryGetFieldSkill(actor, entry.Id, out _);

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
                    // The rim and detail belong to the last completed selection.
                    // A ScrollRect drag also selects its starting button on press.
                    row.transition = Selectable.Transition.None;
                    row.GetComponent<NativeMenuControl>().CommittedSelection = () => activeSkillId.HasValue
                        ? rowHighlights[activeSkillId.Value].GetComponentInParent<Button>() : castButton;

                    string displayName = isFieldUsable ? $"{entry.Name} [场外]" : entry.Name;
                    TextMeshProUGUI nameTxt = view.Text("Name", displayName,
                        new Rect(columns.NameX, 0f, columns.NameWidth, rowHeight), 14,
                        isFieldUsable ? NativeStatUp : NativeInk, row.transform);
                    nameTxt.alignment = TextAlignmentOptions.MidlineLeft;
                    nameTxt.textWrappingMode = TextWrappingModes.NoWrap;
                    nameTxt.overflowMode = TextOverflowModes.Ellipsis;
                    nameTxt.enableAutoSizing = true;
                    nameTxt.fontSizeMin = 11.5f;
                    nameTxt.fontSizeMax = 14f;
                    nameTxt.raycastTarget = false;

                    string costText = FormatNativeSkillCostShort(entry.Info);
                    TextMeshProUGUI costTxt = view.Text("Cost", costText,
                        new Rect(columns.CostX, 0f, columns.CostWidth, rowHeight), 12, NativeInk, row.transform);
                    costTxt.alignment = TextAlignmentOptions.Center;
                    costTxt.textWrappingMode = TextWrappingModes.NoWrap;
                    costTxt.overflowMode = TextOverflowModes.Ellipsis;
                    costTxt.enableAutoSizing = true;
                    costTxt.fontSizeMin = 10.5f;
                    costTxt.fontSizeMax = 12f;
                    costTxt.raycastTarget = false;

                    if (!columns.TwoColumn)
                    {
                        TextMeshProUGUI lvTxt = view.Text("Lv", $"Lv.{entry.Proficiency}",
                            new Rect(columns.LvX, 0f, columns.LvWidth, rowHeight), 12, NativeInk, row.transform);
                        lvTxt.alignment = TextAlignmentOptions.Center;
                        lvTxt.textWrappingMode = TextWrappingModes.NoWrap;
                        lvTxt.overflowMode = TextOverflowModes.Overflow;
                        lvTxt.enableAutoSizing = true;
                        lvTxt.fontSizeMin = 10.5f;
                        lvTxt.fontSizeMax = 12f;
                        lvTxt.raycastTarget = false;
                    }

                    if (!columns.TwoColumn && ShowNativeSkillUses(entry.Id))
                    {
                        TextMeshProUGUI usesTxt = view.Text("Uses", $"{entry.Uses}次",
                            new Rect(columns.UsesX, 0f, columns.UsesWidth, rowHeight), 12, NativeMutedInk, row.transform);
                        usesTxt.alignment = TextAlignmentOptions.Center;
                        usesTxt.textWrappingMode = TextWrappingModes.NoWrap;
                        usesTxt.overflowMode = TextOverflowModes.Ellipsis;
                        usesTxt.enableAutoSizing = true;
                        usesTxt.fontSizeMin = 10.5f;
                        usesTxt.fontSizeMax = 12f;
                        usesTxt.raycastTarget = false;
                    }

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

            UpdateSkillDetail(activeSkillId, lockSelection: true);

            DrawNativePartySidebar(view, team, actor, nextActor =>
            {
                PlayNativeSfx(NativeSfxOk);
                ShowNativeSkills(nextActor, 0, null);
            });
            WireNativeActorCycle(team, actor, nextActor => ShowNativeSkills(nextActor, 0, null));

            CompleteNativeList(scroll, preferred ?? castButton, scrollY ?? page * 8 * rowStride, revealSelection: !scrollY.HasValue);
        }

        private void DrawNativeSkillTopVitals(NativeMenuView view, int actorId, int totalLearned, int shownCount)
        {
            int[] cur = _progress.GetCurrentAttributes(actorId);
            int[] max = _progress.GetMaximumAttributes(actorId);

#if PAL3
            // PAL3 PropTopFrame/TopFrameRM.tga (256x119 at x=295..551) + TopFrameR interior (..565) is plain jade paper.
            Rect titleRect = new Rect(306f, 12f, 250f, 24f);
            Rect vitalsRect = new Rect(306f, 44f, 254f, 24f);
            Rect countRect = new Rect(306f, 76f, 250f, 20f);
#elif PAL3A
            // PAL3A topframexs.tga (256x122 at x=337..593) carries stylized 精/气/神 line art.
            // Keep the native artwork visible without an opaque paper wall; use light translucent readouts inside inner padding,
            // leaving room on the top-right (x=524..580) for the modern "全部" filter button well clear of the tabs below.
            Color stripTint = new Color32(232, 247, 255, 155);
            Rect titleRect = new Rect(350f, 12f, 168f, 22f);
            Rect vitalsRect = new Rect(350f, 48f, 230f, 24f);
            Rect countRect = new Rect(350f, 84f, 230f, 20f);
            DrawNativeSolidBox(view, "SkillTopTitleStrip", new Rect(348f, 11f, 172f, 24f), stripTint);
            DrawNativeSolidBox(view, "SkillTopVitalsStrip", new Rect(348f, 47f, 234f, 26f), stripTint);
            DrawNativeSolidBox(view, "SkillTopCountStrip", new Rect(348f, 83f, 234f, 22f), stripTint);
#endif

            TextMeshProUGUI title = view.Text("SkillTopTitle",
                $"仙术特技 · {GetNativeSkillFilterLabel(_nativeSkillFilter)}",
                titleRect, 16, NativeInk);
            title.alignment = TextAlignmentOptions.MidlineLeft;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.enableAutoSizing = true;
            title.fontSizeMin = 12f;
            title.fontSizeMax = 16f;
            title.raycastTarget = false;

            TextMeshProUGUI vitals = view.Text("SkillTopVitals",
                $"精 {cur[0]}/{max[0]}   气 {cur[1]}/{max[1]}   神 {cur[2]}/{max[2]}",
                vitalsRect, 13, NativeInk);
            vitals.alignment = TextAlignmentOptions.MidlineLeft;
            vitals.textWrappingMode = TextWrappingModes.NoWrap;
            vitals.enableAutoSizing = true;
            vitals.fontSizeMin = 11f;
            vitals.fontSizeMax = 13f;
            vitals.raycastTarget = false;

            TextMeshProUGUI count = view.Text("SkillTopCount",
                $"已习得 {totalLearned} 项 · 当前显示 {shownCount} 项",
                countRect, 12, NativeMutedInk);
            count.alignment = TextAlignmentOptions.MidlineLeft;
            count.textWrappingMode = TextWrappingModes.NoWrap;
            count.enableAutoSizing = true;
            count.fontSizeMin = 10.5f;
            count.fontSizeMax = 12f;
            count.raycastTarget = false;
        }

        private static NativeSkillColumnLayout BuildNativeSkillColumns(float rowWidth, bool twoColumn)
        {
#if PAL3
            // Raw PAL3 Magic_Grid.tga (332x32) baked vertical dividers at x=149, 222, 259; Skill_Grid.tga (332x32) at x=277.
            if (twoColumn)
            {
                float div1 = rowWidth * (277.5f / 332f);
                return new NativeSkillColumnLayout(
                    twoColumn: true,
                    nameX: 4f,
                    nameWidth: Math.Max(40f, div1 - 6f),
                    costX: div1 + 2f,
                    costWidth: Math.Max(30f, rowWidth - div1 - 5f));
            }

            float p3Div1 = rowWidth * (149.5f / 332f);
            float p3Div2 = rowWidth * (222.5f / 332f);
            float p3Div3 = rowWidth * (259.5f / 332f);
            return new NativeSkillColumnLayout(
                twoColumn: false,
                nameX: 4f,
                nameWidth: Math.Max(40f, p3Div1 - 6f),
                costX: p3Div1 + 2f,
                costWidth: Math.Max(24f, p3Div2 - p3Div1 - 4f),
                lvX: p3Div2 + 2f,
                lvWidth: Math.Max(20f, p3Div3 - p3Div2 - 4f),
                usesX: p3Div3 + 2f,
                usesWidth: Math.Max(24f, rowWidth - p3Div3 - 5f));
#elif PAL3A
            // Raw PAL3A magic_grid.tga (289x37) baked vertical dividers at x=139, 194, 235; skill_grid.tga (289x45) at x=194.
            if (twoColumn)
            {
                float div1 = rowWidth * (194.5f / 289f);
                return new NativeSkillColumnLayout(
                    twoColumn: true,
                    nameX: 4f,
                    nameWidth: Math.Max(40f, div1 - 6f),
                    costX: div1 + 2f,
                    costWidth: Math.Max(30f, rowWidth - div1 - 5f));
            }

            float p3aDiv1 = rowWidth * (139.5f / 289f);
            float p3aDiv2 = rowWidth * (194.5f / 289f);
            float p3aDiv3 = rowWidth * (235.5f / 289f);
            return new NativeSkillColumnLayout(
                twoColumn: false,
                nameX: 4f,
                nameWidth: Math.Max(40f, p3aDiv1 - 6f),
                costX: p3aDiv1 + 2f,
                costWidth: Math.Max(24f, p3aDiv2 - p3aDiv1 - 4f),
                lvX: p3aDiv2 + 2f,
                lvWidth: Math.Max(20f, p3aDiv3 - p3aDiv2 - 4f),
                usesX: p3aDiv3 + 2f,
                usesWidth: Math.Max(24f, rowWidth - p3aDiv3 - 5f));
#endif
        }

        private static void SplitNativeSkillDescription(SkillInfo info, out string longDescription, out string shortEffect)
        {
            string raw = (info.Description ?? string.Empty).Replace("\\n", "\n").Trim();
            int separatorIndex = raw.IndexOf('$');
            if (separatorIndex >= 0)
            {
                string narrative = raw.Substring(0, separatorIndex).Trim();
                string summary = raw.Substring(separatorIndex + 1).Replace("$", " ").Replace("\r", string.Empty).Replace("\n", " ").Trim();
                longDescription = FormatNativeDescription(narrative);
                shortEffect = string.IsNullOrWhiteSpace(summary)
                    ? BuildNativeSkillShortEffectFallback(info)
                    : summary;
                return;
            }

            longDescription = FormatNativeDescription(raw);
            shortEffect = BuildNativeSkillShortEffectFallback(info);
        }

        private static string BuildNativeSkillShortEffectFallback(SkillInfo info)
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
                return $"{DescribeNativeSkillCategory(info)} · {DescribeNativeTargetRange(info.TargetRangeType)}";
            }

            return string.Join(" ", parts);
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

        private static bool ShowNativeSkillUses(int id)
        {
#if PAL3
            return true;
#elif PAL3A
            // The ending checks a separate hidden counter, not the technique slot.
            return id != global::Pal3.Battle.BattlePal3ARules.SpiritCaptureSkill;
#endif
        }

        private static string FormatNativeSkillNextRank(int uses, int proficiency, SkillInfo info)
        {
            if (info.Type is not (SkillType.AssistMagic or SkillType.DamageMagic or SkillType.RecoverMagic) ||
                info.CumulativeUseThresholds == null || info.CumulativeUseThresholds.Length == 0)
            {
                return "熟练度：固定";
            }

            int maximumRank = Math.Min(4, info.CumulativeUseThresholds.Length);
            for (int rank = Math.Max(1, proficiency); rank < maximumRank; rank++)
            {
                int threshold = info.CumulativeUseThresholds[rank];
                if (threshold > uses)
                {
                    return $"距 Lv.{rank + 1} 还需 {threshold - uses} 次";
                }
            }

            return "已达最高熟练等级";
        }
    }
}
