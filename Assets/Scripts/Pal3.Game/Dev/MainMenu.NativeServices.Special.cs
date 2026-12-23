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
    using Core.DataReader.Txt;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        internal sealed class NativeCraftingEntry
        {
            internal int Key;
            internal int ProductId;
            internal string ProductName;
            internal int ActorId;
            internal string ActorName;
            internal int BlueprintId;
#if PAL3A
            internal string BlueprintName;
            internal bool MissingBlueprint;
            internal string Portrait;
            internal string Speech;
            internal string Accept;
            internal string Decline;
            internal Func<string> Chat;
#endif
            internal bool IsMedicine;
            internal bool NeedsLearning;
            internal bool AlreadyCrafted;
            internal bool CanLearn;
            internal bool CanCraft;
            internal bool ProductFull;
            internal int SuccessChance;
            internal int RequiredFavor;
            internal int CurrentFavor;
            internal IReadOnlyList<(int ItemId, string Name, int Required, int Owned)> Materials;
            internal Action Learn;
            internal Action Craft;
        }

        internal sealed class NativeCraftingViewModel
        {
            internal bool IsSmeltingEntry;
            internal int FilterIndex;
            internal string[] Filters;
            internal IReadOnlyList<NativeCraftingEntry> Entries;
            internal int SelectedIndex;
            internal string Feedback;
            internal Action<int> SelectFilter;
            internal Action<int> SelectEntry;
            internal Action Talk;
            internal Action Back;
        }

        internal sealed class NativeLearnComposeMember
        {
            internal PlayerActorId Actor;
            internal string Name;
            internal int LearnedCount;
            internal bool AlreadyKnows;
            internal bool CanLearn;
            internal Action Select;
        }

#if PAL3
        private int _nativeSwordPurifyFace = -1;
        private (int Row, bool Decrease, float ScrollY)? _swordOfferingFocus;

        private enum SwordOfferingSort
        {
            Default,
            Price,
            AncientValue
        }

        private static readonly (string Label, ItemType Type)[] SwordOfferingTabs =
        {
            ("全部", ItemType.None),
            ("武器", ItemType.Weapon),
            ("衣服", ItemType.Cloth),
            ("帽子", ItemType.Hat),
            ("鞋子", ItemType.Shoes),
            ("饰品", ItemType.Wearable),
        };

        private ItemType _swordOfferingType;
        private bool _showSelectedOfferings;
        private SwordOfferingSort _swordEquipmentSort;
        private SwordOfferingSort _swordSelectedSort;

        internal sealed class NativeSwordOverviewModel
        {
            internal int AttackBonus;
            internal uint ChargeCoefficient;
            internal int ElementIndex;
            internal string SkillName;
            internal int LongjingshiCount;
            internal bool HasSword;
            internal bool FacesKnown;
            internal int PurifiedFaces;
            internal bool SwordSkillEnabled;
            internal bool CanOpenFlight;
            internal bool FlightRestrictedByScene;
            internal Action<int> SelectFace;
            internal Action ShowLegacyNotice;
            internal Action OpenFlight;
            internal Action OpenCrafting;
            internal Action Back;
        }

        internal sealed class NativeSwordOfferingItem
        {
            internal int ItemId;
            internal string Name;
            internal ItemType Type;
            internal int Price;
            internal int AncientValue;
            internal int Owned;
            internal int Selected;
        }

        internal sealed class NativeSwordPurifyModel
        {
            internal int Face;
            internal string ElementName;
            internal string SideName;
            internal int AncientTotal;
            internal int LongjingshiCount;
            internal int CurrentAttack;
            internal uint CurrentCharge;
            internal string CurrentSkill;
            internal int PreviewAttack;
            internal uint PreviewCharge;
            internal string PreviewSkill;
            internal bool CanConfirm;
            internal string Feedback;
            internal IReadOnlyList<NativeSwordOfferingItem> Candidates;
            internal Action<int> AddOne;
            internal Action<int> RemoveOne;
            internal Action ClearAll;
            internal Action Confirm;
            internal Action Back;
        }
#endif

        internal sealed class NativeCatalogueEntry
        {
            internal CombatActorInfo Actor;
            internal string[] SkillNames;
            internal string LootSummary;
        }

        internal sealed class NativeCatalogueViewModel
        {
            internal int SelectedRaceIndex;
            internal int PageDirection;
            internal int SelectedEntryIndex;
            internal int[] RaceCounts;
            internal IReadOnlyList<NativeCatalogueEntry> Entries;
            internal Action<int> SelectRace;
            internal Action<int> TurnPage;
            internal Action Back;
        }

        internal void NativeRenderSmeltingHome(Action smeltAction, Action talkAction, Action leaveAction)
        {
            _nativeServicePage = NativeMenuPage.Crafting;
            NativeBegin(NativeMenuPage.Crafting, "冶炼", leaveAction, navigation: false);

            var items = new List<(string Label, Action Action, bool Enabled)>
            {
                ("冶炼", smeltAction, smeltAction != null),
            };
            if (talkAction != null)
                items.Add(("交谈", talkAction, true));
            items.Add(("离开", leaveAction, true));

            Button preferred = RenderScrollFlagColumn(new Vector2(88, 118), items, bindDefaultSound: true);

            Rect card = new(266, 118, 452, 294);
            NativePanel(card);
            _nativeView.Picture(@"ui\assistant\Smelting\smt_Flag.tga", new Rect(card.x + 24, card.y + 24, 116, 116));
            _nativeView.Text("Smelt title", "铁匠冶炼",
                new Rect(card.x + 154, card.y + 34, 270, 34), 24, NativeAccentGold);
            _nativeView.Text("Smelt desc", "以尸块配以对应矿石，可冶炼出绝世神兵与珍稀防具。",
                new Rect(card.x + 154, card.y + 82, 270, 120), 18, NativeLight);

            NativeComplete(preferred);
        }

        private (float Y, bool WasVisible)? _craftListScroll;

        internal void NativeRenderCraftingView(NativeCraftingViewModel model)
        {
            _nativeServicePage = NativeMenuPage.Crafting;
            bool showToolbar = ShouldShowServiceToolbar(model.Back);
#if PAL3
            string beginTitle = model.IsSmeltingEntry ? "冶炼" : "药品合成";
#elif PAL3A
            string beginTitle = showToolbar ? "合成与制作" : "合成与赠送";
#endif
            NativeBegin(NativeMenuPage.Crafting, beginTitle, model.Back, navigation: showToolbar);

#if PAL3
            float maxY = showToolbar ? 536f : 548f;
            if (model.IsSmeltingEntry)
            {
                _nativeView.Picture(@"ui\assistant\Smelting\smt_Flag.tga", new Rect(20, 4, 38, 38));
                _nativeView.Text("Craft title", "铁匠冶炼", new Rect(64, 8, 250, 32), 21, NativeAccentGold);
            }
            else
            {
                _nativeView.Text("Craft title", "药品合成", new Rect(24, 8, 290, 32), 21, NativeAccentGold);
            }

            string listArt = @"ui\GameMainUI\Magic\ListFrame.tga";
            string rowArt = @"ui\GameMainUI\Magic\Skill_Grid.tga";
#elif PAL3A
            float maxY = showToolbar ? 536f : 540f;
            if (!showToolbar)
                _nativeView.Picture(@"ui\subgame\zshc\hcdb.tga", new Rect(0, 542, 800, 58));
            _nativeView.Text("Craft title", beginTitle, new Rect(24, 8, 290, 32), 21, NativeAccentGold);
            string listArt = NativeListFramePath;
            string rowArt = @"ui\GameMainUI\Magic\Skill_Grid.tga";
#endif

            // Filter tabs along top-right (all / smelting / medicine or PAL3A filters).
            Button activeFilterBtn = null;
            if (model.Filters != null && model.Filters.Length > 1 && model.SelectFilter != null)
            {
                const float tabX = 330f;
                const float tabGap = 6f;
                float tabW = Mathf.Min(116f, (450f - (model.Filters.Length - 1) * tabGap) / model.Filters.Length);
                for (int i = 0; i < model.Filters.Length; i++)
                {
                    int idx = i;
                    bool active = i == model.FilterIndex;
                    Button filterBtn = NativeArtLabelButton(model.Filters[i],
                        new Rect(tabX + i * (tabW + tabGap), 10, tabW, 28),
                        NativeClick(() => model.SelectFilter(idx)),
                        active ? NativeSelRowPath : NativeRawBtnPrefix, active ? NativeLight : NativeInk, 15);
                    if (active)
                        activeFilterBtn = filterBtn;
                }
            }

            int selIndex = model.Entries.Count > 0
                ? Math.Clamp(model.SelectedIndex, 0, model.Entries.Count - 1)
                : -1;
            NativeCraftingEntry selected = selIndex >= 0 ? model.Entries[selIndex] : null;

            // Left detail & materials workbench using Info.tga's dark showcase top and light paper bottom.
            Rect infoFrame = new(20, 44, 300, maxY - 52f);
            bool hasInfoArt = _nativeView.Picture(NativeInfoFramePath, infoFrame) != null;
            if (!hasInfoArt)
                NativePanel(infoFrame);

#if PAL3
            float showcaseTop = infoFrame.y + infoFrame.height * 0.048f;
            float showcaseBottom = infoFrame.y + infoFrame.height * 0.515f;
            float paperTop = infoFrame.y + infoFrame.height * 0.595f;
            float paperBottom = infoFrame.y + infoFrame.height * 0.885f;
#elif PAL3A
            float showcaseTop = infoFrame.y + infoFrame.height * 0.055f;
            float showcaseBottom = infoFrame.y + infoFrame.height * 0.565f;
            float paperTop = infoFrame.y + infoFrame.height * 0.625f;
            float paperBottom = infoFrame.y + infoFrame.height * 0.875f;
#endif
            float showcaseHeight = Mathf.Max(140f, showcaseBottom - showcaseTop);
            Color bottomInk = hasInfoArt ? NativeInk : NativeLight;
            Color bottomMuted = hasInfoArt ? NativeInkMuted : NativeAccentCyan;
            Color bottomGood = hasInfoArt ? NativeInkGood : NativeAccentCyan;
            Color bottomDanger = hasInfoArt ? NativeInkDanger : new Color(1f, 0.56f, 0.48f);

            ScrollRect listScroll = null;
            Button listPreferred = null;
            bool SelectedRecipeVisible() => listPreferred != null &&
                NativeMenuView.IsPartiallyVisibleInScroll(listScroll, (RectTransform)listPreferred.transform);

            Button actionPreferred = null;
            if (selected != null)
            {
                bool hasProdInfo = _inventory.TryGetItemInfo(selected.ProductId, out GameItemInfo prodInfo);

                // Top dark showcase: large 3D product preview + light/gold title + cyan metadata.
                float previewSize = Mathf.Clamp(Mathf.Min(infoFrame.width - 56f, showcaseHeight - 86f), 112f, 144f);
                NativeItemIcon(selected.ProductId,
                    new Rect(infoFrame.x + (infoFrame.width - previewSize) * 0.5f, showcaseTop + 4f, previewSize, previewSize));

#if PAL3
                _medicineSparkBounds = new Rect(infoFrame.x + (infoFrame.width - 80f) * .5f, showcaseTop + previewSize * .5f - 40f, 80f, 80f);
#endif
                float titleY = showcaseTop + previewSize + 8f;
                var prodTitle = _nativeView.Text("Craft product", selected.ProductName,
                    new Rect(infoFrame.x + 26f, titleY, infoFrame.width - 52f, 26f), 19, NativeAccentGold);
                prodTitle.alignment = TextAlignmentOptions.Center;
                prodTitle.overflowMode = TextOverflowModes.Ellipsis;

                var metaParts = new List<string>();
                if (!string.IsNullOrEmpty(selected.ActorName))
                    metaParts.Add($"制作者：{selected.ActorName}");
                if (selected.IsMedicine)
                    metaParts.Add($"成功率 {selected.SuccessChance}%");
                if (selected.RequiredFavor > 0)
                    metaParts.Add($"好感 {selected.CurrentFavor}/{selected.RequiredFavor}");
                if (selected.AlreadyCrafted)
                    metaParts.Add("已制作");

                string metaLine = string.Join(" · ", metaParts);
                var (statsLine, desc) = hasProdInfo ? NativeServiceItemDetails(prodInfo) : (string.Empty, string.Empty);
                string topSubtext = string.IsNullOrEmpty(metaLine)
                    ? statsLine
                    : string.IsNullOrEmpty(statsLine)
                        ? metaLine
                        : $"{metaLine}\n{statsLine}";
                if (!string.IsNullOrEmpty(topSubtext))
                {
                    float metaY = titleY + 28f;
                    float metaH = Mathf.Max(26f, showcaseBottom - metaY - 2f);
                    int metaFontSize = !string.IsNullOrEmpty(metaLine) && !string.IsNullOrEmpty(statsLine) ? 14 : 15;
                    var metaText = _nativeView.Text("Craft meta", topSubtext,
                        new Rect(infoFrame.x + 26f, metaY, infoFrame.width - 52f, metaH), metaFontSize, NativeAccentCyan);
                    metaText.alignment = TextAlignmentOptions.Top;
                    metaText.enableAutoSizing = true;
                    metaText.fontSizeMin = 12f;
                    metaText.fontSizeMax = metaFontSize;
                }

                // Bottom light parchment: scrollable materials list + full product description, above action button.
                float btnY = infoFrame.yMax - 44f;
                float detailH = Mathf.Max(64f, paperBottom - paperTop - 20f);
                Rect detailScrollRect = new(infoFrame.x + 28f, paperTop + 8, infoFrame.width - 56f, detailH);
                float detailInnerW = detailScrollRect.width - 22f;

                float materialsBlockH = 30f + selected.Materials.Count * 28f;
#if PAL3A
                materialsBlockH += 28f;
#endif
                float descBlockH = string.IsNullOrEmpty(desc)
                    ? 0f
                    : 8f + EstimateWrappedHeight(desc, detailInnerW - 16f, 15) + 16f;
                float detailContentH = Mathf.Max(detailH, materialsBlockH + descBlockH + 12f);
                ScrollRect detailScroll = _nativeView.Scroll("Craft detail", detailScrollRect, detailContentH, focusScrollbar: true);

                float matY = 8f;
                _nativeView.Text("Materials header", "所需材料",
                    new Rect(8f, matY, detailInnerW - 16f, 20f), 15, bottomMuted, detailScroll.content);
                matY += 22f;
#if PAL3A
                NativeItemIcon(selected.BlueprintId, new Rect(8f, matY + 2f, 22f, 22f), detailScroll.content);
                string blueprintState = selected.MissingBlueprint ? "未收集" : selected.NeedsLearning ? "待赠送" : "已赠送";
                _nativeView.Text("Blueprint", $"{selected.BlueprintName} · {blueprintState}",
                    new Rect(34f, matY + 2f, detailInnerW - 42f, 24f), 15,
                    selected.MissingBlueprint ? bottomDanger : bottomInk, detailScroll.content);
                matY += 28f;
#endif
                foreach ((int matId, string matName, int req, int owned) in selected.Materials)
                {
                    NativeItemIcon(matId, new Rect(8f, matY + 2f, 22f, 22f), detailScroll.content);
                    var matLabel = _nativeView.Text("Mat " + matId, $"{matName} × {req}",
                        new Rect(34f, matY + 2f, detailInnerW - 112f, 24f), 15, bottomInk, detailScroll.content);
                    matLabel.overflowMode = TextOverflowModes.Ellipsis;
                    var ownText = _nativeView.Text("Mat own " + matId, $"持有 {owned}",
                        new Rect(detailInnerW - 76f, matY + 2f, 68f, 24f), 14,
                        owned >= req ? bottomGood : bottomDanger, detailScroll.content);
                    ownText.alignment = TextAlignmentOptions.Right;
                    matY += 28f;
                }

                if (!string.IsNullOrEmpty(desc))
                {
                    float descY = matY + 6f;
                    _nativeView.Text("Craft desc text", desc,
                        new Rect(8f, descY, detailInnerW - 16f, Mathf.Max(24f, detailContentH - descY - 12)),
                        15, bottomInk, detailScroll.content);
                }

                // Primary action button.
#if PAL3A
                void ConfirmCraft(Action commit)
                {
                    var position = (listScroll.content.anchoredPosition.y, SelectedRecipeVisible());
                    bool finished = false;
                    void Finish(Action action)
                    {
                        if (finished)
                            return;
                        finished = true;
                        _craftListScroll = position;
                        action();
                    }

                    NativeConfirm(selected.Speech, string.IsNullOrEmpty(selected.Accept) ? "确认" : selected.Accept,
                        () => Finish(() => model.SelectEntry(selIndex)), () => Finish(commit),
                        string.IsNullOrEmpty(selected.Decline) ? "取消" : selected.Decline, false);
                }

                if (selected.NeedsLearning && selected.Learn != null)
                {
                    actionPreferred = NativeArtLabelButton($"赠予{selected.BlueprintName}",
                        new Rect(infoFrame.x + 24f, btnY, infoFrame.width - 48f, 34f),
                        () => ConfirmCraft(selected.Learn), selected.CanLearn ? NativeRawBtnPrefix : NativeRawBtnDisabled,
                        selected.CanLearn ? NativeInk : NativeInkMuted, 16, enabled: selected.CanLearn);
                }
                else
#endif
                {
                    string craftLabel = selected.ProductFull ? "持有已满" : selected.IsMedicine
                        ? "开始制药"
                        : model.IsSmeltingEntry
                            ? "开始冶炼"
                            : "确认制作";
                    actionPreferred = NativeArtLabelButton(craftLabel,
                        new Rect(infoFrame.x + 24f, btnY, infoFrame.width - 48f, 34f),
#if PAL3
                        () =>
                        {
                            _craftListScroll = (listScroll.content.anchoredPosition.y, SelectedRecipeVisible());
                            selected.Craft();
                        },
#elif PAL3A
                        () => ConfirmCraft(selected.Craft),
#endif
                        selected.CanCraft ? NativeRawBtnPrefix : NativeRawBtnDisabled,
                        selected.CanCraft ? NativeInk : NativeInkMuted, 17, enabled: selected.CanCraft);
                }
            }
            else
            {
#if PAL3
                string emptyMessage = model.IsSmeltingEntry
                    ? (model.FilterIndex == 1 ? "暂无材料齐备的冶炼配方。" : "暂无可冶炼的配方。")
                    : (model.FilterIndex == 1 ? "暂无材料齐备的药品配方。" : "尚未习得药品合成配方。");
#elif PAL3A
                string emptyMessage = model.FilterIndex switch
                {
                    1 => "暂无待赠送的图谱。",
                    3 => "已收集全部图谱。",
                    _ => "暂无可制作的配方。",
                };
#endif
                _nativeView.Text("Craft empty", emptyMessage,
                    new Rect(infoFrame.x + 28f, showcaseTop + (showcaseHeight - 64f) * 0.5f, infoFrame.width - 56f, 64f),
                    17, NativeLight)
                    .alignment = TextAlignmentOptions.Center;
            }

            // Right recipe list frame.
            const float listTop = 44f;
            string feedback = model.Feedback;
            float feedbackHeight = 70f;
            float portraitWidth = 0f;
#if PAL3A
            if (!string.IsNullOrEmpty(selected?.Speech) && string.IsNullOrEmpty(feedback))
                feedback = selected.Speech;
            // A completed recipe may disappear from the filter and leave another actor selected.
            if (string.IsNullOrEmpty(model.Feedback) && !string.IsNullOrEmpty(selected?.Portrait))
            {
                portraitWidth = 82f;
                feedbackHeight = 112f;
            }
#endif
            float rightBottom = string.IsNullOrWhiteSpace(feedback) ? maxY - 8f : maxY - feedbackHeight - 16f;
            Rect listFrame = new(330, listTop, 450, rightBottom - listTop);
            if (_nativeView.Picture(listArt, listFrame) == null)
                NativePanel(listFrame);

#if PAL3
            float headerY = listFrame.y + 13f;
            float scrollTop = listFrame.y + 42f;
            float scrollBottomInset = 16f;
#elif PAL3A
            float headerY = listFrame.y + Mathf.Round(listFrame.height * 0.08f);
            float scrollTop = headerY + 25f;
            float scrollBottomInset = 18f;
#endif
            Rect listScrollRect = new(listFrame.x + 18, scrollTop, listFrame.width - 36, listFrame.yMax - scrollBottomInset - scrollTop);
            const float rowH = 32f;
            const float rowStep = 36f;
            listScrollRect.height = Mathf.Floor(listScrollRect.height / rowStep) * rowStep;
            float contentH = Mathf.Max(listScrollRect.height, model.Entries.Count * rowStep);
            listScroll = _nativeView.Scroll("Craft list", listScrollRect, contentH);
            var resume = _craftListScroll;
            _craftListScroll = null;
            listScroll.content.anchoredPosition = new Vector2(0, Mathf.Clamp(resume?.Y ?? 0f, 0f, contentH - listScrollRect.height));
            float rowWidth = listScroll.content.sizeDelta.x - 2f;
#if PAL3
            float statusDivider = rowWidth * 277.5f / 332f;
#elif PAL3A
            float statusDivider = rowWidth * 194.5f / 289f;
#endif
            float statusX = statusDivider + 4f;
            float statusWidth = rowWidth - statusX - 4f;
            // The PAL3 status cell is only 56 pixels wide. Keep the maker on
            // the product side of the divider so a three-character name fits.
            bool hasMaker = model.Entries.Any(entry => !string.IsNullOrEmpty(entry.ActorName));
            float makerX = statusDivider - (hasMaker ? 68f : 0f);
            string nameHeader = "成品";
#if PAL3A
            bool showBlueprints = model.FilterIndex is 1 or 3;
            if (showBlueprints)
                nameHeader = "图谱与花种";
#endif
            _nativeView.Text("Recipe col name", nameHeader, new Rect(listScrollRect.x + 6, headerY, makerX - 10f, 24), 15, NativeInk);
            if (hasMaker)
                _nativeView.Text("Recipe col actor", "制作者", new Rect(listScrollRect.x + makerX, headerY, 64, 24), 15, NativeInk)
                    .alignment = TextAlignmentOptions.Midline;
            _nativeView.Text("Recipe col status", "状态", new Rect(listScrollRect.x + statusX, headerY, statusWidth, 24), 15, NativeInk)
                .alignment = TextAlignmentOptions.Midline;

            for (int i = 0; i < model.Entries.Count; i++)
            {
                int idx = i;
                NativeCraftingEntry entry = model.Entries[i];
                bool isSelected = idx == selIndex;
                Rect row = new(0, 2 + i * rowStep, rowWidth, rowH);
                string name = entry.ProductName;
                int icon = entry.ProductId;
#if PAL3A
                if (showBlueprints)
                {
                    name = entry.BlueprintName;
                    icon = entry.BlueprintId;
                }
#endif
                Button btn = NativeButton(name, row, NativeClick(() =>
                {
                    _craftListScroll = (listScroll.content.anchoredPosition.y, true);
                    model.SelectEntry(idx);
                }, NativeSfxSelect), rowArt, parent: listScroll.content);
                SuppressButtonDefaultText(btn);
                if (isSelected)
                    DrawNativeSolidBox(_nativeView, "Recipe selection", new Rect(0, 0, row.width, row.height), NativeRowHighlight, btn.transform);

                NativeItemIcon(icon, new Rect(6, 4, 24, 24), btn.transform);
                _nativeView.Text("Name", name,
                    new Rect(34, 4, makerX - 38f, 24), 16, NativeInk, btn.transform).overflowMode = TextOverflowModes.Ellipsis;

                if (!string.IsNullOrEmpty(entry.ActorName))
                    _nativeView.Text("Recipe maker", entry.ActorName, new Rect(makerX, 4, 64, 24), 14, NativeInk, btn.transform)
                        .alignment = TextAlignmentOptions.Midline;
                string status = entry.ProductFull ? "已满" :
                    entry.AlreadyCrafted ? "已制" : entry.CanCraft ? "可制作" :
                    string.IsNullOrEmpty(entry.ActorName) ? "缺材料" : "不可";
#if PAL3A
                if (entry.NeedsLearning)
                    status = entry.MissingBlueprint ? "未收集" : "待赠送";
#endif
                var stText = _nativeView.Text("Status", status,
                    new Rect(statusX, 4, statusWidth, 24), 14,
                    entry.CanCraft || entry.CanLearn ? NativeInkGood : NativeInkMuted, btn.transform);
                ConfigureTradeCellLabel(stText, TextAlignmentOptions.Midline, 14f, 11f, TextOverflowModes.Ellipsis);

                if (isSelected)
                    listPreferred = btn;
            }

            if (!string.IsNullOrWhiteSpace(feedback))
            {
                Rect fbRect = new(330, rightBottom + 8, 450, feedbackHeight);
                NativePanel(fbRect);
                string fbClean = CleanServiceText(feedback);
                float fbInnerH = fbRect.height - 22f;
                float fbTextW = fbRect.width - 66f - portraitWidth;
                ScrollRect fbScroll = _nativeView.Scroll("Craft feedback scroll",
                    new Rect(fbRect.x + 18 + portraitWidth, fbRect.y + 11, fbRect.width - 36 - portraitWidth, fbInnerH),
                    fbInnerH, focusScrollbar: true);
                var speech = _nativeView.Text("Craft feedback", fbClean,
                    new Rect(2, 2, fbTextW, fbInnerH - 8f), 16, NativeLight, fbScroll.content);
                ResizeNativeDescription(speech, fbScroll);
#if PAL3A
                if (portraitWidth > 0f)
                {
                    Image portrait = _nativeView.Picture(selected.Portrait, new Rect(342, fbRect.y + 4, 72, 74));
                    if (portrait != null)
                    {
                        portrait.name = "Craft portrait";
                        portrait.preserveAspect = true;
                    }
                    NativeArtLabelButton("闲聊", new Rect(340, fbRect.y + 79, 76, 27), NativeClick(() =>
                    {
                        speech.text = CleanServiceText(selected.Chat());
                        ResizeNativeDescription(speech, fbScroll);
                    }), NativeRawBtnPrefix, NativeInk, 15);
                }
#endif
            }

            if (!showToolbar)
            {
                if (model.Talk != null)
                {
                    NativeArtLabelButton("交谈", new Rect(330, 554, 104, 32), NativeClick(model.Talk), NativeRawBtnPrefix, NativeInk, 16);
                }

                if (model.Back != null)
                {
                    NativeArtLabelButton("返回", new Rect(model.Talk != null ? 446 : 330, 554, 104, 32),
                        NativeClick(model.Back), NativeRawBtnPrefix, NativeInk, 16);
                }
            }

            // Follow a visible recipe if the dialogue shrinks the list, but respect scrolling away.
            bool keepPosition = resume.HasValue &&
                (!resume.Value.WasVisible || SelectedRecipeVisible());
            NativeComplete(listPreferred ?? actionPreferred ?? activeFilterBtn, revealInitial: !keepPosition);
        }

        internal void NativeRenderLearnCompose(int productId, string productName,
            IReadOnlyList<NativeLearnComposeMember> members, Action noneAvailableConfirm)
        {
            // Mandatory one-shot learning: back MUST be null, navigation MUST be false, no exit button.
            _nativeServicePage = NativeMenuPage.Crafting;
            NativeBegin(NativeMenuPage.Crafting, "学习合成 · " + productName, back: null, navigation: false);

            Rect panel = new(86, 68, 628, 464);
            NativePanel(panel);

            _nativeView.Text("Learn heading", $"学习药品合成 · {productName}",
                new Rect(panel.x + 28, panel.y + 20, panel.width - 56, 34), 23, NativeAccentGold)
                .alignment = TextAlignmentOptions.Center;

            NativeItemIcon(productId, new Rect(panel.x + 42, panel.y + 66, 72, 72));
            string desc = _inventory.TryGetItemInfo(productId, out GameItemInfo item)
                ? CleanServiceText(item.Description)
                : string.Empty;
            string learnPrompt = string.IsNullOrEmpty(desc)
                ? "请选择要学习此配方的队友（每人最多掌握 6 种药品合成）："
                : $"请选择要学习此配方的队友（每人最多掌握 6 种药品合成）：\n{desc}";
            const float learnDescH = 92f;
            float learnDescW = panel.width - 186f;
            float learnDescContentH = Mathf.Max(learnDescH, EstimateWrappedHeight(learnPrompt, learnDescW, 16) + 10f);
            ScrollRect learnDescScroll = _nativeView.Scroll("Learn desc scroll",
                new Rect(panel.x + 128, panel.y + 66, panel.width - 156, learnDescH), learnDescContentH);
            _nativeView.Text("Learn desc", learnPrompt,
                new Rect(2, 2, learnDescW, learnDescContentH), 16, NativeLight, learnDescScroll.content);

            Button preferred = null;
            float cardY = panel.y + 174f;
            float cardW = members.Count > 0 ? Mathf.Min(110f, (panel.width - 64f) / members.Count - 8f) : 110f;
            float startX = panel.x + (panel.width - (cardW + 8f) * members.Count + 8f) * 0.5f;

            for (int i = 0; i < members.Count; i++)
            {
                NativeLearnComposeMember m = members[i];
                float cx = startX + i * (cardW + 8f);
                int portrait = NativePortraitIndex(m.Actor);
                string headArt = $@"ui\gamemainui\communal\rolehead{portrait}";
                _nativeView.Picture(headArt + "0.tga", new Rect(cx + (cardW - 65f) * 0.5f, cardY, 65, 86));

                _nativeView.Text("Member name " + i, m.Name,
                    new Rect(cx, cardY + 92, cardW, 24), 17, NativeLight).alignment = TextAlignmentOptions.Center;
                string badge = m.AlreadyKnows ? "已学会" : m.CanLearn ? $"已学 {m.LearnedCount}/6" : "已学满 6 种";
                _nativeView.Text("Member count " + i, badge,
                    new Rect(cx, cardY + 118, cardW, 22), 14,
                    m.CanLearn ? NativeAccentCyan : NativeDisabledLight).alignment = TextAlignmentOptions.Center;

                Button choose = NativeArtLabelButton(m.CanLearn ? "学习" : "已满",
                    new Rect(cx + 4, cardY + 146, cardW - 8, 32),
                    m.Select, m.CanLearn ? NativeRawBtnPrefix : NativeRawBtnDisabled,
                    m.CanLearn ? NativeInk : NativeInkMuted, 17, enabled: m.CanLearn);
                if (m.CanLearn)
                    preferred ??= choose;
            }

            if (noneAvailableConfirm != null)
            {
                preferred = NativeArtLabelButton("无人可以学习 · 确定",
                    new Rect(panel.x + (panel.width - 230f) * 0.5f, panel.yMax - 64, 230, 38),
                    noneAvailableConfirm, NativeRawBtnPrefix, NativeInk, 17);
            }

            NativeComplete(preferred);
        }

#if PAL3
        internal void NativeRenderSwordOverview(NativeSwordOverviewModel model)
        {
            _nativeServicePage = NativeMenuPage.Sword;
            _nativeSwordPurifyFace = -1;
            bool showToolbar = ShouldShowServiceToolbar(model.Back);
            NativeBegin(NativeMenuPage.Sword, "魔剑养成", model.Back, navigation: showToolbar);

            string[] elemKeys = { "shui", "huo", "lei", "feng", "tu" };
            string[] elemIcons = { "Sword_Shui", "Sword_Huo", "Sword_Lei", "Sword_Feng", "Sword_Tu" };
            string[] elemNames = { "水", "火", "雷", "风", "土" };
            Color[] skillColors =
            {
                new(154 / 255f, 222 / 255f, 249 / 255f),
                new(255 / 255f, 185 / 255f, 184 / 255f),
                new(202 / 255f, 183 / 255f, 255 / 255f),
                new(183 / 255f, 255 / 255f, 208 / 255f),
                new(255 / 255f, 236 / 255f, 183 / 255f),
            };

            // Left remark scroll (44, 14, 217, 357): split title into the top dark-teal header cavity
            // and keep the body inside the padded rectangular interior above the curved lower-left border.
            Rect remarkRect = new(44, 14, 217, 357);
            if (_nativeView.Picture(@"ui\GameMainUI\Sword\SwordRemark.tga", remarkRect) == null)
                NativePanel(remarkRect);

            int purifiedCount = 0;
            for (int f = 0; f < 10; f++)
            {
                if ((model.PurifiedFaces & (1 << f)) != 0)
                    purifiedCount++;
            }

            TextMeshProUGUI remarkTitle = _nativeView.Text("Sword remark title", "魔剑状态",
                new Rect(remarkRect.x + 48f, remarkRect.y + 12f, 152f, 26f),
                18, NativeAccentGold);
            remarkTitle.alignment = TextAlignmentOptions.Center;
            remarkTitle.raycastTarget = false;

            string remarkBody =
                $"武力加成：+{model.AttackBonus}\n" +
                $"同步率：{model.ChargeCoefficient}\n" +
                $"魔剑技：{model.SkillName}\n" +
                $"已净化：{(model.FacesKnown ? $"{purifiedCount}/10 面" : "未记录")}\n\n" +
                (model.HasSword ? "选择右侧未净化阴阳面进行净化。" : "景天装备魔剑后方可净化。");
            Rect remarkBodyRect = new(remarkRect.x + 26f, remarkRect.y + 52f, 166f, 236f);
            ScrollRect remarkScroll = _nativeView.Scroll("Sword remark scroll", remarkBodyRect, remarkBodyRect.height, focusScrollbar: true);
            float remarkTextW = Mathf.Max(80f, remarkScroll.content.sizeDelta.x - 8f);
            float remarkContentH = Mathf.Max(remarkBodyRect.height, EstimateWrappedHeight(remarkBody, remarkTextW, 15) + 12f);
            _nativeView.SetScrollContentHeight(remarkScroll, remarkContentH);
            TextMeshProUGUI remarkText = _nativeView.Text("Sword remark", remarkBody,
                new Rect(4f, 4f, remarkTextW, remarkContentH - 8f),
                15, NativeAccentCyan, remarkScroll.content);
            remarkText.raycastTarget = false;

            Button preferred = null;
            if (!model.FacesKnown && model.ShowLegacyNotice != null)
            {
                preferred = NativeArtLabelButton("净化记录说明", new Rect(44, 384, 217, 34),
                    NativeClick(model.ShowLegacyNotice), NativeRawBtnPrefix, NativeInk, 16);
            }

            if (model.OpenCrafting != null)
            {
                NativeArtLabelButton("药品合成", new Rect(44, 430, 144, 34),
                    NativeClick(model.OpenCrafting), NativeRawBtnPrefix, NativeInk, 16);
            }

            // Center sword frame (268, 4, 255, 533) with dedicated Sword.pol 3D model.
            Rect swordFrame = new(268, 4, 255, 533);
            _nativeView.Picture(@"ui\GameMainUI\Sword\SwordFrame.tga", swordFrame);
            int clampedElem = Math.Clamp(model.ElementIndex, 0, elemIcons.Length - 1);
            _nativeView.Picture($@"ui\GameMainUI\Sword\{elemIcons[clampedElem]}.tga", new Rect(470, 12, 32, 32));
            _nativeView.Text("Sword skill name", model.SkillName,
                new Rect(336, 16, 130, 28), 18, skillColors[clampedElem]).alignment = TextAlignmentOptions.Right;

            Rect swordModelRect = new(306, 52, 172, 418);
            if (!NativeModel(@"basedata.cpk\ui\GameMainUI\Sword\Data\Sword.pol", swordModelRect,
                swordFaces: model.FacesKnown ? model.PurifiedFaces : 0))
            {
                NativeItemIcon(6603, new Rect(338, 210, 116, 116));
            }

            // Sword Flight button (532, 26, 113, 72) when unlocked.
            if (model.SwordSkillEnabled && model.OpenFlight != null)
            {
                Button flightBtn = NativeButton("御剑飞行", new Rect(532, 26, 113, 72),
                    NativeClick(model.OpenFlight), @"ui\GameMainUI\Sword\yjfx", enabled: model.CanOpenFlight);
                if (model.CanOpenFlight)
                {
                    preferred ??= flightBtn;
                }
                else if (model.FlightRestrictedByScene)
                {
                    BindNativeDisabledSound(flightBtn, NativeSfxPopup);
                }
            }

            // SwordUI displays the crystal even when the counter reaches zero.
            _nativeView.Picture(@"ui\GameMainUI\Sword\Longjingshi.tga", new Rect(668, 48, 112, 112));
            NativeModel(@"basedata.cpk\ui\GameMainUI\Sword\Data\ljs.pol", new Rect(670, 47, 112, 112), crystal: true);
            _nativeView.Text("LJS count", $"龙精石 × {model.LongjingshiCount}",
                new Rect(656, 44, 140, 24), 16, NativeAccentGold).alignment = TextAlignmentOptions.Center;

            // Right Five-Element Yin/Yang purification column (684, 156, 109, 386).
            _nativeView.Picture(@"ui\GameMainUI\Sword\wulingControl.tga", new Rect(684, 156, 109, 386));
            string faceSound = model.LongjingshiCount > 0 ? NativeSfxOk : NativeSfxPopup;
            int[] rowYs = { 170, 243, 317, 391, 466 };
            for (int e = 0; e < 5; e++)
            {
                int yinFace = e * 2;
                int yangFace = e * 2 + 1;
                bool yinDone = model.FacesKnown && (model.PurifiedFaces & (1 << yinFace)) != 0;
                bool yangDone = model.FacesKnown && (model.PurifiedFaces & (1 << yangFace)) != 0;

                if (yinDone && yangDone)
                {
                    _nativeView.Picture($@"ui\GameMainUI\Sword\WuLingBtn\{elemKeys[e]}_perfect.tga",
                        new Rect(692, rowYs[e] - 6, 90, 65));
                    continue;
                }

                // Yin (lunar) face button on left.
                Rect yinRect = new(692, rowYs[e], 42, 52);
                if (yinDone)
                {
                    _nativeView.Picture($@"ui\GameMainUI\Sword\WuLingBtn\{elemKeys[e]}_lunar_over.tga", yinRect);
                }
                else
                {
                    bool canPurify = model.FacesKnown && model.HasSword;
                    int face = yinFace;
                    Button btn = NativeButton($"{elemNames[e]} · 阴面", yinRect,
                        NativeClick(() => model.SelectFace(face), faceSound),
                        $@"ui\GameMainUI\Sword\WuLingBtn\{elemKeys[e]}_lunar", enabled: canPurify);
                    if (canPurify)
                    {
                        preferred ??= btn;
                    }
                    else if (!model.HasSword)
                    {
                        BindNativeDisabledSound(btn);
                    }
                }

                // Yang (Positive) face button on right.
                Rect yangRect = new(734, rowYs[e], 42, 52);
                if (yangDone)
                {
                    _nativeView.Picture($@"ui\GameMainUI\Sword\WuLingBtn\{elemKeys[e]}_Positive_over.tga", yangRect);
                }
                else
                {
                    bool canPurify = model.FacesKnown && model.HasSword;
                    int face = yangFace;
                    Button btn = NativeButton($"{elemNames[e]} · 阳面", yangRect,
                        NativeClick(() => model.SelectFace(face), faceSound),
                        $@"ui\GameMainUI\Sword\WuLingBtn\{elemKeys[e]}_Positive", enabled: canPurify);
                    if (canPurify)
                    {
                        preferred ??= btn;
                    }
                    else if (!model.HasSword)
                    {
                        BindNativeDisabledSound(btn);
                    }
                }
            }

            if (!showToolbar && model.Back != null)
                NativeServiceExitButton(model.Back);

            NativeComplete(preferred);
        }

        private NativeSwordOfferingItem[] DrawSwordOfferingFilters(NativeSwordPurifyModel model, Rect frame)
        {
            void Refresh() => NativeRenderSwordPurify(model);

            void Option(string label, bool active, int index, int count, float y, Action click)
            {
                float step = (frame.width - 28f) / count;
                NativeArtLabelButton(label, new Rect(frame.x + 16f + index * step, frame.y + y, step - 4f, 32),
                    NativeClick(click), active ? NativeSelRowPath : NativeRawBtnPrefix, active ? NativeLight : NativeInk, 14);
            }

            int tabCount = SwordOfferingTabs.Length + 1;
            for (int i = 0; i < SwordOfferingTabs.Length; i++)
            {
                (string label, ItemType type) = SwordOfferingTabs[i];
                Option(label, !_showSelectedOfferings && _swordOfferingType == type, i, tabCount, 12, () =>
                {
                    _swordOfferingType = type;
                    _showSelectedOfferings = false;
                    Refresh();
                });
            }
            Option("已选", _showSelectedOfferings, tabCount - 1, tabCount, 12, () =>
            {
                _showSelectedOfferings = true;
                Refresh();
            });

            SwordOfferingSort sort = _showSelectedOfferings ? _swordSelectedSort : _swordEquipmentSort;
            void Order(string label, SwordOfferingSort value)
            {
                Option(label, sort == value, (int)value, 3, 50, () =>
                {
                    if (_showSelectedOfferings)
                        _swordSelectedSort = value;
                    else
                        _swordEquipmentSort = value;
                    Refresh();
                });
            }
            Order("默认顺序", SwordOfferingSort.Default);
            Order("按价格", SwordOfferingSort.Price);
            Order("按古值", SwordOfferingSort.AncientValue);

            IEnumerable<NativeSwordOfferingItem> items = model.Candidates;
            if (_showSelectedOfferings)
                items = items.Where(item => item.Selected > 0);
            else if (_swordOfferingType != ItemType.None)
                items = items.Where(item => item.Type == _swordOfferingType);

            // Both native lists sort by full price but show half the price.
            return sort switch
            {
                SwordOfferingSort.Price => items.OrderBy(item => item.Price).ToArray(),
                SwordOfferingSort.AncientValue => items.OrderBy(item => item.AncientValue).ToArray(),
                _ => items.ToArray(),
            };
        }

        internal void NativeRenderSwordPurify(NativeSwordPurifyModel model)
        {
            _nativeServicePage = NativeMenuPage.Sword;
            if (_nativeSwordPurifyFace != model.Face)
            {
                _nativeSwordPurifyFace = model.Face;
                _showSelectedOfferings = false;
                _swordOfferingType = ItemType.None;
                _swordEquipmentSort = SwordOfferingSort.Default;
                _swordSelectedSort = SwordOfferingSort.Default;
            }

            bool showToolbar = ShouldShowServiceToolbar(model.Back);
            NativeBegin(NativeMenuPage.Sword, $"{model.ElementName} · {model.SideName}", model.Back, navigation: showToolbar, toolbarSubpage: true);

            _nativeView.Picture(@"ui\GameMainUI\Sword\PurgeTitle.tga", new Rect(36, 8, 320, 48));
            _nativeView.Text("Purge subtitle", $"{model.ElementName} · {model.SideName} 净化",
                new Rect(368, 18, 220, 30), 20, NativeAccentGold);

            // Left candidate equipment list (SwordUI::CreatePurge style).
            Rect listFrame = new(24, 62, 384, 464);
            if (_nativeView.Picture(NativeListFramePath, listFrame) == null)
                NativePanel(listFrame);

            NativeSwordOfferingItem[] offerings = DrawSwordOfferingFilters(model, listFrame);
            const float rowH = 36f;
            const float rowStep = 38f;
            Rect scrollRect = new(listFrame.x + 16, listFrame.y + 112, listFrame.width - 32, listFrame.height - 130);
            float contentH = Mathf.Max(scrollRect.height, offerings.Length * rowStep);
            ScrollRect scroll = _nativeView.Scroll("Sword offerings", scrollRect, contentH);
            // Quantity changes keep the same sort order. A removed row in the
            // selected list hands focus to its neighbour without scrolling back to the top.
            var focus = _swordOfferingFocus;
            _swordOfferingFocus = null;
            int focusedIndex = Mathf.Min(focus?.Row ?? -1, offerings.Length - 1);
            if (focus.HasValue)
                scroll.content.anchoredPosition = new Vector2(0, Mathf.Clamp(focus.Value.ScrollY, 0f, contentH - scrollRect.height));
            float rowWidth = scroll.content.sizeDelta.x;
            float gridWidth = rowWidth - 68f;
            // Match SwordUI's four native grid columns, with room outside for the +/- controls.
            float nameDivider = gridWidth * 131f / 256f;
            float countDivider = gridWidth * 168f / 256f;
            float ancientDivider = gridWidth * 205f / 256f;
            float nameX = 32f;
            float nameWidth = nameDivider - nameX - 3f;
            float countX = nameDivider + 2f;
            float countWidth = countDivider - countX - 2f;
            float ancientX = countDivider + 2f;
            float ancientWidth = ancientDivider - ancientX - 2f;
            float priceX = ancientDivider + 2f;
            float priceWidth = gridWidth - priceX - 2f;

            void Column(string key, string label, float x, float width)
            {
                TextMeshProUGUI header = _nativeView.Text("Offer hdr " + key, label,
                    new Rect(scrollRect.x + x, listFrame.y + 85, width, 24), 14, NativeInk);
                ConfigureTradeCellLabel(header, TextAlignmentOptions.Midline, 14f, 12f, TextOverflowModes.Truncate);
            }
            Column("name", "祭品名称", 4f, nameDivider - 8f);
            Column("sel", "数量", countX, countWidth);
            Column("gu", "古值", ancientX, ancientWidth);
            Column("price", "卖价", priceX, priceWidth);

            Button focusedRowBtn = null;
            Button selectedRowBtn = null;
            Button firstRowBtn = null;
            for (int i = 0; i < offerings.Length; i++)
            {
                NativeSwordOfferingItem item = offerings[i];
                Rect row = new(0, 1 + i * rowStep, rowWidth, rowH);
                if (item.Selected > 0)
                    DrawNativeSolidBox(_nativeView, "Offering selection " + i, new Rect(0, row.y, gridWidth, rowH),
                        NativeRowHighlight, scroll.content);
                _nativeView.Picture(@"ui\GameMainUI\Sword\List_Grid.tga",
                    new Rect(0, row.y, gridWidth, rowH), scroll.content, crop: new Rect(0, 0, 256, 24));
                NativeItemIcon(item.ItemId, new Rect(4, row.y + 6, 24, 24), scroll.content);
                TextMeshProUGUI itemName = _nativeView.Text("Offer name " + i, item.Name,
                    new Rect(nameX, row.y, nameWidth, rowH), 15, NativeInk, scroll.content);
                ConfigureTradeCellLabel(itemName, TextAlignmentOptions.MidlineLeft, 15f, 13f, TextOverflowModes.Ellipsis);
                TextMeshProUGUI ancient = _nativeView.Text("Offer gu " + i, item.AncientValue.ToString(),
                    new Rect(ancientX, row.y, ancientWidth, rowH), 14, NativeInk, scroll.content);
                ConfigureTradeCellLabel(ancient, TextAlignmentOptions.MidlineRight, 14f, 12f, TextOverflowModes.Truncate);
                TextMeshProUGUI count = _nativeView.Text("Offer count " + i, $"{item.Selected}/{item.Owned}",
                    new Rect(countX, row.y, countWidth, rowH), 14, NativeInk, scroll.content);
                ConfigureTradeCellLabel(count, TextAlignmentOptions.MidlineRight, 14f, 10f, TextOverflowModes.Truncate);

                TextMeshProUGUI price = _nativeView.Text("Offer price " + i, (item.Price / 2).ToString(),
                    new Rect(priceX, row.y, priceWidth, rowH), 14, NativeInk, scroll.content);
                ConfigureTradeCellLabel(price, TextAlignmentOptions.MidlineRight, 14f, 11f, TextOverflowModes.Truncate);

                bool canSub = item.Selected > 0;
                bool canAdd = item.Selected < item.Owned && model.AncientTotal + item.AncientValue <= 300;
                int id = item.ItemId;
                int index = i;
                Button subBtn = NativeButton($"减少 {item.Name}", new Rect(gridWidth + 4, row.y + 4, 28, 28),
                    () =>
                    {
                        _swordOfferingFocus = (index, true, scroll.content.anchoredPosition.y);
                        PlayNativeUiFeedbackSfx(NativeSfxSelect);
                        model.RemoveOne(id);
                    }, canSub ? NativeAddBtnPrefix : NativeAddBtnDisabled,
                    enabled: canSub, parent: scroll.content);
                Button addBtn = NativeButton($"增加 {item.Name}", new Rect(gridWidth + 36, row.y + 4, 28, 28),
                    () =>
                    {
                        _swordOfferingFocus = (index, false, scroll.content.anchoredPosition.y);
                        PlayNativeUiFeedbackSfx(NativeSfxSelect);
                        model.AddOne(id);
                    }, canAdd ? NativeSubBtnPrefix : NativeSubBtnDisabled,
                    enabled: canAdd, parent: scroll.content);

                Button rowTarget = canAdd ? addBtn : canSub ? subBtn : null;
                if (i == focusedIndex)
                    focusedRowBtn = focus.Value.Decrease && canSub ? subBtn : rowTarget;
                if (item.Selected > 0 && rowTarget != null)
                    selectedRowBtn ??= rowTarget;
                if (rowTarget != null)
                    firstRowBtn ??= rowTarget;
            }

            if (offerings.Length == 0)
            {
                string empty = _showSelectedOfferings ? "尚未选择祭品。" : "本类没有可用的祭品。";
                _nativeView.Text("No offerings", empty,
                    new Rect(8, 28, scrollRect.width - 42, 48), 16, NativeInkMuted, scroll.content);
            }

            // Right live preview & confirmation panel.
            Rect right = new(420, 62, 356, 464);
            NativePanel(right);
            _nativeView.Picture(@"ui\GameMainUI\Sword\PurgeFlag.tga", new Rect(right.x + 118, right.y + 14, 117, 32));

            _nativeView.Text("Ancient meter", $"祭品古值：{model.AncientTotal} / 300",
                new Rect(right.x + 24, right.y + 56, right.width - 48, 28), 19,
                model.AncientTotal > 0 ? NativeAccentCyan : NativeLight);
            _nativeView.Text("Ljs cost", $"消耗龙精石 × 1（持有 {model.LongjingshiCount}）",
                new Rect(right.x + 24, right.y + 88, right.width - 48, 26), 17,
                model.LongjingshiCount > 0 ? NativeLight : new Color(1f, 0.56f, 0.48f));

            string previewText = model.AncientTotal > 0
                ? $"净化后属性预览：\n\n" +
                  $"武力加成：+{model.CurrentAttack}  →  +{model.PreviewAttack}\n" +
                  $"同步率：{model.CurrentCharge}  →  {model.PreviewCharge}\n" +
                  $"魔剑技：{model.CurrentSkill}  →  {model.PreviewSkill}"
                : $"当前属性：\n\n" +
                  $"武力加成：+{model.CurrentAttack}\n" +
                  $"同步率：{model.CurrentCharge}\n" +
                  $"魔剑技：{model.CurrentSkill}\n\n" +
                  "从左侧选择古值装备作为祭品（古值总计 1～300）。";
            const float previewH = 192f;
            ScrollRect previewScroll = _nativeView.Scroll("Sword preview scroll",
                new Rect(right.x + 22, right.y + 124, right.width - 44, previewH), previewH, focusScrollbar: true);
            TextMeshProUGUI previewLabel = _nativeView.Text("Sword preview", previewText,
                new Rect(6, 4, previewScroll.content.sizeDelta.x - 12f, previewH - 8f), 17, NativeLight, previewScroll.content);
            ResizeNativeDescription(previewLabel, previewScroll);

            if (!string.IsNullOrWhiteSpace(model.Feedback))
            {
                _nativeView.Text("Purify feedback", CleanServiceText(model.Feedback),
                    new Rect(right.x + 24, right.y + 322, right.width - 48, 42), 15, new Color(1f, 0.58f, 0.48f));
            }

            Button confirmBtn = NativeArtLabelButton("确认净化",
                new Rect(right.x + 24, right.y + 372, 148, 34),
                () => model.Confirm?.Invoke(), model.CanConfirm ? NativeRawBtnPrefix : NativeRawBtnDisabled,
                model.CanConfirm ? NativeInk : NativeInkMuted, 17, enabled: model.CanConfirm);
            NativeArtLabelButton("清空祭品",
                new Rect(right.x + 184, right.y + 372, 148, 34),
                () =>
                {
                    PlayNativeUiFeedbackSfx(NativeSfxOk);
                    model.ClearAll?.Invoke();
                }, model.AncientTotal > 0 ? NativeRawBtnPrefix : NativeRawBtnDisabled,
                model.AncientTotal > 0 ? NativeInk : NativeInkMuted, 16, enabled: model.AncientTotal > 0);
            Button backBtn = NativeArtLabelButton("返回魔剑",
                new Rect(right.x + 104, right.y + 416, 148, 32),
                () =>
                {
                    PlayNativeUiFeedbackSfx(NativeSfxOk);
                    model.Back?.Invoke();
                }, NativeRawBtnPrefix, NativeInk, 16);

            NativeComplete(focusedRowBtn ?? selectedRowBtn ?? (model.CanConfirm ? confirmBtn : firstRowBtn) ?? backBtn,
                revealInitial: !focus.HasValue);
        }
#endif

        internal void NativeRenderCatalogueView(NativeCatalogueViewModel model)
        {
            _nativeServicePage = NativeMenuPage.Catalogue;
            bool showToolbar = ShouldShowServiceToolbar(model.Back);
            NativeBegin(NativeMenuPage.Catalogue, "降妖谱", model.Back, navigation: showToolbar);

#if PAL3
            const string jbFolder = @"ui\GameMainUI\JusticeBook\";
#elif PAL3A
            const string jbFolder = @"ui\SubGame\JusticeBook\";
#endif
            var races = new (string Art, string Label)[]
            {
                ("Gods", "神"),
                ("Immortal", "仙"),
                ("Ghost", "鬼"),
                ("Demon", "妖"),
                ("Human", "人"),
                ("Magic", "魔"),
            };

            Rect bookRect = new(64, 44, 652, 492);
            Rect leftPage = new(100, 68, 278, 444);
            Rect rightPage = new(404, 68, 278, 444);
            bool nativeBook = NativeBookModel("basedata.cpk\\" + jbFolder + @"CVD\pgup.CVD", bookRect);
            bool hasLeftParchment = nativeBook;
            bool hasRightParchment = nativeBook;
            if (!nativeBook)
            {
                NativePanel(new Rect(82, 48, 616, 484));
                hasLeftParchment = _nativeView.Picture(NativeListFramePath, leftPage) != null;
                hasRightParchment = _nativeView.Picture(NativeListFramePath, rightPage) != null;
            }

            Color leftInk = hasLeftParchment ? NativeInk : NativeLight;
            Color rightInk = hasRightParchment ? NativeInk : NativeLight;
            Color leftMuted = hasLeftParchment ? NativeInkMuted : NativeAccentCyan;
            Color rightMuted = hasRightParchment ? NativeInkMuted : NativeAccentCyan;
            Color rightGood = hasRightParchment ? NativeInkGood : NativeAccentCyan;

            // Original 6 race bookmarks along left/right edges (y = 86..336, step 50).
            int activeRace = Math.Clamp(model.SelectedRaceIndex, 0, races.Length - 1);
            Button preferred = null;
            for (int i = 0; i < races.Length; i++)
            {
                int idx = i;
                bool active = i == activeRace;
                bool passed = i < activeRace;
                float bx = passed ? 0f : 706f;
                float by = 86f + i * 50f;
                string art = passed
                    ? jbFolder + "Pass" + races[i].Art + "0.tga"
                    : active
                        ? jbFolder + races[i].Art + "1.tga"
                        : jbFolder + races[i].Art;
                int raceCount = model.RaceCounts != null && i < model.RaceCounts.Length ? model.RaceCounts[i] : 0;
                Button tabBtn = NativeButton($"{races[i].Label}（{raceCount}）",
                    new Rect(bx, by, 79, 24), NativeClick(() => model.SelectRace(idx), NativeSfxPage), art);
                if (active)
                    preferred = tabBtn;
            }

            int total = model.Entries.Count;
            int currentIdx = total > 0 ? Math.Clamp(model.SelectedEntryIndex, 0, total - 1) : -1;
            NativeCatalogueEntry current = currentIdx >= 0 ? model.Entries[currentIdx] : null;

            // Left page: race heading + monster illustration + vitals & five-element attributes.
            _nativeView.Text("JB left hdr", $"{races[activeRace].Label}族（已收录 {total}）",
                new Rect(leftPage.x + 16, leftPage.y + 40, leftPage.width - 32, 24), 16, leftInk);

            if (current != null)
            {
                var leftName = _nativeView.Text("JB monster name", current.Actor.Name,
                    new Rect(leftPage.x + 16, leftPage.y + 68, leftPage.width - 32, 26), 19, leftInk);
                leftName.overflowMode = TextOverflowModes.Ellipsis;
                NativeMonsterModel(current.Actor, new Rect(leftPage.x + 21, leftPage.y + 100, 236, 200));

                CombatActorInfo a = current.Actor;
                int hp = GetCombatAttr(a, ActorAttributeType.Hp);
                int mp = GetCombatAttr(a, ActorAttributeType.Mp);
                int w = GetCombatElem(a, ElementType.Water);
                int f = GetCombatElem(a, ElementType.Fire);
                int wd = GetCombatElem(a, ElementType.Wind);
                int th = GetCombatElem(a, ElementType.Thunder);
                int ea = GetCombatElem(a, ElementType.Earth);

                _nativeView.Text("JB health", (nativeBook ? "" : "精：") + hp,
                    new Rect(148, 392, 170, 26), 18, leftInk);
                _nativeView.Text("JB spirit", (nativeBook ? "" : "神：") + mp,
                    new Rect(148, 420, 170, 26), 18, leftInk);
                var elements = new[] { ("水", w), ("火", f), ("雷", th), ("风", wd), ("土", ea) };
                for (int index = 0; index < elements.Length; index++)
                    _nativeView.Text("JB element " + index, elements[index].Item1 + elements[index].Item2,
                        new Rect(92 + index * 61, 464, 60, 26), 15, leftInk);

                // The original book texture already carries the five attribute captions.
                int[] stats = { GetCombatAttr(a, ActorAttributeType.Attack), GetCombatAttr(a, ActorAttributeType.Defense),
                    GetCombatAttr(a, ActorAttributeType.Speed), GetCombatAttr(a, ActorAttributeType.Luck), (int)a.Experience };
                string[] labels = { "武：", "防：", "速：", "运：", "经验：" };
                for (int index = 0; index < stats.Length; index++)
                    _nativeView.Text("JB attribute " + index, (nativeBook ? "" : labels[index]) + stats[index],
                        new Rect(466, 112 + index * 28, 85, 28), 18, rightInk);
                if (current.SkillNames != null)
                    for (int index = 0; index < Math.Min(4, current.SkillNames.Length); index++)
                        _nativeView.Text("JB skill " + index, current.SkillNames[index], new Rect(534, 140 + index * 26, 132, 20), 16, rightInk)
                            .alignment = TextAlignmentOptions.MidlineLeft;

                string desc = CleanServiceText(a.Description);
                if (!string.IsNullOrEmpty(current.LootSummary))
                    desc += "\n\n" + current.LootSummary;
                float descHeight = Mathf.Max(180, EstimateWrappedHeight(desc, 208, 16) + 16);
                ScrollRect descScroll = _nativeView.Scroll("JB desc scroll", new Rect(430, 267, 246, 180), descHeight);
                _nativeView.Text("JB desc", desc, new Rect(6, 6, 208, descHeight - 12), 16, rightInk, descScroll.content);
                _nativeView.Text("JB page num", $"{currentIdx + 1} / {total}", new Rect(600, 461, 74, 20), 14, rightMuted)
                    .alignment = TextAlignmentOptions.Right;
            }
            else
            {
                _nativeView.Text("JB empty", "尚未收录此族妖怪。",
                    new Rect(leftPage.x + 20, leftPage.y + 170, leftPage.width - 40, 72), 17, leftMuted)
                    .alignment = TextAlignmentOptions.Center;
            }

            // Original left / right page turn arrows.
            bool canPrev = model.TurnPage != null && (currentIdx > 0 || activeRace > 0);
            bool canNext = model.TurnPage != null && (currentIdx + 1 < total || activeRace + 1 < races.Length);
            Button previousPage = NativeButton("上一页", new Rect(64, 372, 22, 38),
                NativeClick(() => model.TurnPage(-1), NativeSfxPage),
                canPrev ? jbFolder + "Pgup" : jbFolder + "UnUp.tga", enabled: canPrev);
            Button nextPage = NativeButton("下一页", new Rect(694, 372, 22, 38),
                NativeClick(() => model.TurnPage(1), NativeSfxPage),
                canNext ? jbFolder + "Pgdw" : jbFolder + "UnDw.tga", enabled: canNext);
            if (!canPrev)
            {
                BindNativeDisabledSound(previousPage);
            }
            if (!canNext)
            {
                BindNativeDisabledSound(nextPage);
            }

            if (model.PageDirection > 0)
                preferred = canNext ? nextPage : previousPage;
            else if (model.PageDirection < 0)
                preferred = canPrev ? previousPage : nextPage;

            if (!showToolbar && model.Back != null)
                NativeServiceExitButton(model.Back);

            NativeComplete(preferred);
        }

#if PAL3A
        internal void NativeRenderTasksView(Task[] tasks, int selectedIndex, Action<int> selectTask,
            Action openCrafting, Action openCatalogue, Action back, Func<string, bool> isCompleted = null,
            byte[] picture = null, bool currentScene = false)
        {
            _nativeServicePage = NativeMenuPage.Tasks;
            bool showToolbar = ShouldShowServiceToolbar(back);
            float? offset = NativeListOffset("Task list");
            NativeBegin(NativeMenuPage.Tasks, "当前任务", back, navigation: showToolbar);

            // Original PAL3A RWTS layout from UIPos.pos (skip solid-cyan placeholder rwdt.tga).
            _nativeView.Picture(@"ui\gamemainui\rwts\tsk.tga", new Rect(11, 2, 407, 540));
            _nativeView.Picture(@"ui\gamemainui\rwts\xsk.tga", new Rect(104, 52, 223, 172));
            DrawNativeSolidBox(_nativeView, "Task list backing", new Rect(445, 48, 314, 439),
                new Color32(15, 39, 42, 184));
            _nativeView.Picture(@"ui\gamemainui\rwts\tp1.tga", new Rect(602, 3, 184, 64));
            _nativeView.Picture(@"ui\gamemainui\rwts\tp2.tga", new Rect(602, 483, 184, 64));
            _nativeView.Picture(@"ui\gamemainui\rwts\bk.tga", new Rect(759, 0, 41, 549));
            _nativeView.Picture(@"ui\gamemainui\rwts\rwmc.tga", new Rect(452, 54, 107, 22));

            int sel = tasks.Length > 0 ? Math.Clamp(selectedIndex, 0, tasks.Length - 1) : -1;
            if (sel >= 0)
            {
                Task current = tasks[sel];
                string kindBadge = current.IsMainTask ? "【主线任务】" : "【支线任务】";
                if (isCompleted?.Invoke(current.Id) == true)
                    kindBadge += " 已完成";
                RawImage image = _nativeView.Screenshot(picture, new Rect(110, 58, 211, 160), _nativeView.Content);
                if (image != null)
                {
                    image.name = "Task image";
                    DrawNativeSolidBox(_nativeView, "Task caption", new Rect(110, 194, 211, 24), new Color32(8, 22, 26, 195));
                    if (currentScene)
                        kindBadge += " · 当前场景";
                }
                TextMeshProUGUI badgeText = _nativeView.Text("Task badge", kindBadge,
                    image != null ? new Rect(110, 194, 211, 24) : new Rect(122f, 122f, 188f, 32f),
                    image != null ? 13 : 17, NativeAccentCyan);
                badgeText.alignment = TextAlignmentOptions.Center;
                badgeText.raycastTarget = false;

                // Lower horizontal strip of tsk.tga (native 22EFC at 148,290,158,32) owns Task.Title.
                TextMeshProUGUI titleText = _nativeView.Text("Task title", current.Title,
                    new Rect(145f, 291f, 154f, 24f), 14, NativeInk);
                titleText.alignment = TextAlignmentOptions.Center;
                titleText.textWrappingMode = TextWrappingModes.NoWrap;
                titleText.overflowMode = TextOverflowModes.Ellipsis;
                titleText.enableAutoSizing = true;
                titleText.fontSizeMin = 11.5f;
                titleText.fontSizeMax = 14f;
                titleText.raycastTarget = false;

                // Lower circular cavity of tsk.tga: keep scroll viewport & scrollbar fully inscribed inside circular inner border.
                string body = CleanServiceText(current.Description);
                Rect descRect = new(150f, 340f, 144f, 126f);
                ScrollRect descScroll = _nativeView.Scroll("Task desc scroll", descRect, descRect.height, focusScrollbar: true);
                float bodyW = Mathf.Max(80f, descScroll.content.sizeDelta.x - 8f);
                float contentH = Mathf.Max(descRect.height, EstimateWrappedHeight(body, bodyW, 14) + 12f);
                _nativeView.SetScrollContentHeight(descScroll, contentH);
                TextMeshProUGUI descText = _nativeView.Text("Task desc", body,
                    new Rect(4f, 2f, bodyW, contentH), 14, NativeInk, descScroll.content);
                descText.raycastTarget = false;
            }
            else
            {
                TextMeshProUGUI emptyText = _nativeView.Text("Task empty", "暂无当前任务",
                    new Rect(118f, 124f, 196f, 40f), 18, NativeLight);
                emptyText.alignment = TextAlignmentOptions.Center;
                emptyText.raycastTarget = false;
            }

            // Right task list using original rw0/1/2.tga (302x37) ribbons rendered at 276x36.
            // Local row label inset clears the left/right circular scroll medallions (raw x=0..34 and x=264..298).
            Rect listRect = new(448, 84, 308, 392);
            const float rowWidth = 276f;
            const float rowHeight = 36f;
            const float rowStep = 42f;
            const float rowLabelLeft = 38f;
            const float rowLabelRight = 40f;
            float listH = Mathf.Max(listRect.height, tasks.Length * rowStep + 8f);
            ScrollRect listScroll = _nativeView.Scroll("Task list", listRect, listH);

            Button preferred = null;
            for (int i = 0; i < tasks.Length; i++)
            {
                int idx = i;
                bool active = idx == sel;
                string prefix = active ? @"ui\gamemainui\rwts\rw1.tga" : @"ui\gamemainui\rwts\rw";
                Button btn = NativeButton(tasks[i].Title,
                    new Rect(0f, 2f + i * rowStep, rowWidth, rowHeight),
                    NativeClick(() => selectTask(idx), NativeSfxSelect), prefix, parent: listScroll.content);
                SuppressButtonDefaultText(btn);
                string label = isCompleted?.Invoke(tasks[i].Id) == true ? "已完成 · " + tasks[i].Title : tasks[i].Title;
                TextMeshProUGUI rowLabel = _nativeView.Text("Label", label,
                    new Rect(rowLabelLeft, 2f, rowWidth - rowLabelLeft - rowLabelRight, rowHeight - 4f),
                    15, NativeInk, btn.transform);
                rowLabel.alignment = TextAlignmentOptions.MidlineLeft;
                rowLabel.textWrappingMode = TextWrappingModes.NoWrap;
                rowLabel.overflowMode = TextOverflowModes.Ellipsis;
                rowLabel.raycastTarget = false;
                if (active)
                    preferred = btn;
            }

            // Clean shortcuts to PAL3A Crafting and JusticeBook when in main menu.
            Button shortcutFallback = null;
            if (showToolbar)
            {
                if (openCrafting != null)
                {
                    shortcutFallback = NativeArtLabelButton("合成制作", new Rect(448, 492, 118, 32),
                        NativeClick(openCrafting), NativeRawBtnPrefix, NativeInk, 16);
                }

                if (openCatalogue != null)
                {
                    Button catBtn = NativeArtLabelButton("降妖谱", new Rect(576, 492, 118, 32),
                        NativeClick(openCatalogue), NativeRawBtnPrefix, NativeInk, 16);
                    shortcutFallback ??= catBtn;
                }
            }
            else if (back != null)
            {
                NativeServiceExitButton(back);
            }

            CompleteNativeList(listScroll, preferred ?? shortcutFallback, offset);
        }
#endif

        private static int GetCombatAttr(CombatActorInfo actor, ActorAttributeType attr) =>
            actor.AttributeValues != null && actor.AttributeValues.TryGetValue(attr, out int val) ? val : 0;

        private static int GetCombatElem(CombatActorInfo actor, ElementType elem) =>
            actor.ElementAttributeValues != null && actor.ElementAttributeValues.TryGetValue(elem, out int val) ? val : 0;
    }
}
