// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Team;
#if PAL3A
    using GameSystems.Special;
#endif
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private enum NativeInventorySortMode
        {
            Default = 0,
            Price = 1,
            Priority = 2,
            ById = 3,
        }

        private readonly struct NativeInventoryTabSpec
        {
            public readonly string Label;
            public readonly string ArtPrefix;
            public readonly string ActiveArtPath;
            public readonly string WordArtPath;

            public NativeInventoryTabSpec(string label, string artPrefix, string activeArtPath, string wordArtPath)
            {
                Label = label;
                ArtPrefix = artPrefix;
                ActiveArtPath = activeArtPath;
                WordArtPath = wordArtPath;
            }
        }

#if PAL3
        private static readonly NativeInventoryTabSpec[] NativeInventoryTabs =
        {
            new NativeInventoryTabSpec("恢复", @"ui\GameMainUI\Prop\Resume", @"ui\GameMainUI\Prop\Resume2.tga", @"ui\GameMainUI\Communal\Resume_word.tga"),
            new NativeInventoryTabSpec("仙宝", @"ui\GameMainUI\Prop\Treasure", @"ui\GameMainUI\Prop\Treasure2.tga", @"ui\GameMainUI\Communal\Treasure_word.tga"),
            new NativeInventoryTabSpec("攻击", @"ui\GameMainUI\Prop\Attack", @"ui\GameMainUI\Prop\Attack2.tga", @"ui\GameMainUI\Communal\Attack_word.tga"),
            new NativeInventoryTabSpec("尸块", @"ui\GameMainUI\Prop\Smelt", @"ui\GameMainUI\Prop\Smelt2.tga", @"ui\GameMainUI\Communal\Smelt_word.tga"),
            new NativeInventoryTabSpec("古董", @"ui\GameMainUI\Prop\Ancient", @"ui\GameMainUI\Prop\Ancient2.tga", @"ui\GameMainUI\Communal\Ancient_word.tga"),
            new NativeInventoryTabSpec("特殊", @"ui\GameMainUI\Prop\Special", @"ui\GameMainUI\Prop\Special2.tga", @"ui\GameMainUI\Communal\Special_word.tga"),
        };

        private static readonly float[] NativeInventoryTabX = { 266f, 319f, 372f, 425f, 478f, 529f };
#elif PAL3A
        private static readonly NativeInventoryTabSpec[] NativeInventoryTabs =
        {
            new NativeInventoryTabSpec("恢复", @"ui\gamemainui\prop\resume", @"ui\gamemainui\prop\resume2.tga", @"ui\gamemainui\communal\wz_hf.tga"),
            new NativeInventoryTabSpec("攻击", @"ui\gamemainui\prop\attack", @"ui\gamemainui\prop\attack2.tga", @"ui\gamemainui\communal\wz_gj.tga"),
            new NativeInventoryTabSpec("仙宝", @"ui\gamemainui\prop\treasure", @"ui\gamemainui\prop\treasure2.tga", @"ui\gamemainui\communal\wz_xb.tga"),
            new NativeInventoryTabSpec("合成", @"ui\gamemainui\prop\smelt", @"ui\gamemainui\prop\smelt2.tga", @"ui\gamemainui\communal\wz_hc.tga"),
            new NativeInventoryTabSpec("特殊", @"ui\gamemainui\prop\special", @"ui\gamemainui\prop\special2.tga", @"ui\gamemainui\communal\wz_wp.tga"),
        };

        private static readonly float[] NativeInventoryTabX = { 271f, 337f, 403f, 469f, 535f };
#endif

#if PAL3
        private NativeInventorySortMode _nativeInventorySort = NativeInventorySortMode.Default;
#elif PAL3A
        // Start in function order, matching the shop. SortUse still restores stack order.
        private NativeInventorySortMode _nativeInventorySort = NativeInventorySortMode.ById;
#endif

        internal void ShowNativeInventory(int category = 0, int page = 0, int? selected = null,
            (int Row, float ScrollY)? resume = null)
        {
            category = Math.Clamp(category, 0, NativeInventoryTabs.Length - 1);
            IReadOnlyList<PlayerActorId> team = _teamManager.GetActorsInMenuOrder();
            PlayerActorId inspected = ResolveNativePartyActor(_nativeActor, team);
            _nativeActor = (int)inspected;

            NativeMenuView view = NativeBegin(NativeMenuPage.Inventory, "物品", CloseNativePartyPage);
#if PAL3A
            object inventoryPage = _nativePaperweightInventoryPage = new object();
            var paperweightSelection = _nativePaperweightMenuSelection;
#endif
            DrawNativePartyRightFrame(view, @"ui\GameMainUI\Prop\Frame.tga");
            if (team.Count > 0)
            {
                DrawNativeTopAttributeFrame(view, inspected,
                    @"ui\GameMainUI\Communal\PropTopFrame\TopFrameRM.tga",
                    @"ui\gamemainui\prop\topframewp.tga");
            }

            List<KeyValuePair<int, int>> items = CollectNativeInventoryItems(category);
            int? initialItemId = null;
            if (selected.HasValue && items.Any(pair => pair.Key == selected.Value))
            {
                initialItemId = selected.Value;
            }
            else if (items.Count > 0)
            {
                // MainPropUI::FillList keeps the same row after the last unit is consumed.
                int itemIndex = Math.Clamp(resume?.Row ?? page * 10, 0, items.Count - 1);
                initialItemId = items[itemIndex].Key;
            }

            NativeInventoryTabSpec activeTab = NativeInventoryTabs[category];
            DrawNativeInventoryHeaderSummary(view, activeTab.Label, items.Count);

#if PAL3
            Rect infoRect = new Rect(10f, 125f, 232f, 414f);
            DrawNativePicture(view, @"ui\GameMainUI\Communal\Info.tga", infoRect);
            DrawNativePicture(view, activeTab.WordArtPath, new Rect(198f, 142f, 14f, 31f), preserveAspect: true);

            DrawNativePicture(view, @"ui\GameMainUI\Equip\ListFrame.tga", new Rect(251f, 125f, 334f, 394f));
            const float tabY = 123f;
            const float tabH = 53f;
            const float sortY = 496f;
#elif PAL3A
            Rect infoRect = new Rect(5f, 121f, 248f, 418f);
            DrawNativePicture(view, @"ui\gamemainui\communal\info.tga", infoRect);
            DrawNativePicture(view, activeTab.WordArtPath, new Rect(227f, 147f, 18f, 39f), preserveAspect: true);

            DrawNativePicture(view, @"ui\gamemainui\communal\listframe.tga", new Rect(254f, 121f, 339f, 418f));
            const float tabY = 117f;
            const float tabH = 52f;
            const float sortY = 513f;
#endif
            NativeListLayoutSpec listLayout = GetNativeListLayout(equipment: false);
            Rect scrollRect = listLayout.ScrollRect;

            for (int i = 0; i < NativeInventoryTabs.Length; i++)
            {
                int tabIndex = i;
                NativeInventoryTabSpec tab = NativeInventoryTabs[i];
                bool isCurrent = tabIndex == category;
                string art = isCurrent ? tab.ActiveArtPath : tab.ArtPrefix;
                Button tabBtn = NativeButton(tab.Label, new Rect(NativeInventoryTabX[i], tabY, 42f, tabH), () =>
                {
                    PlayNativeSfx(NativeSfxOk);
                    ShowNativeInventory(tabIndex, 0, null);
                }, art);
                tabBtn.gameObject.name = "PropTab " + tab.Label;
            }

            // Left detail panel elements updated dynamically on hover or select.
#if PAL3
            float infoInnerX = infoRect.x + 14f;
            float infoInnerW = infoRect.width - 28f;
            // PAL3 Info.tga dark preview cavity spans screen x=36..211 (width 176, center 123.5).
            // Use 13pt Unity TMP inside [40..208] so real max price/count strings remain crisp and strictly inside cavity.
            float previewInnerX = infoRect.x + 30f;
            const float previewInnerW = 168f;
            const float iconW = 160f;
            const float iconH = 138f;
            float iconY = infoRect.y + 24f;
            float nameY = infoRect.y + 164f;
            const float nameH = 22f;
            const int nameSize = 17;
            float metaY = infoRect.y + 188f;
            const int metaSize = 13;
            float descY = infoRect.y + 250f;
            const float descH = 110f;
#elif PAL3A
            float infoInnerX = infoRect.x + 16f;
            float infoInnerW = infoRect.width - 32f;
            float previewInnerX = infoInnerX;
            float previewInnerW = infoInnerW;
            const float iconW = 188f;
            const float iconH = 172f;
            float iconY = infoRect.y + 15f;
            float nameY = infoRect.y + 187f;
            const float nameH = 24f;
            const int nameSize = 18;
            float metaY = infoRect.y + 213f;
            const int metaSize = 14;
            float descY = infoRect.y + 266f;
            const float descH = 92f;
#endif
            RectTransform iconHost = view.Rect("DetailIconHost",
                new Rect(infoRect.x + (infoRect.width - iconW) * 0.5f, iconY, iconW, iconH));
            TextMeshProUGUI detailName = view.Text("DetailName", string.Empty,
                new Rect(previewInnerX, nameY, previewInnerW, nameH), nameSize, NativeLight);
            detailName.alignment = TextAlignmentOptions.Center;
            detailName.raycastTarget = false;

            TextMeshProUGUI detailMeta = view.Text("DetailMeta", string.Empty,
                new Rect(previewInnerX, metaY, previewInnerW, 20f), metaSize, NativeLight);
            detailMeta.alignment = TextAlignmentOptions.Center;
            detailMeta.textWrappingMode = TextWrappingModes.NoWrap;
            detailMeta.raycastTarget = false;

            TextMeshProUGUI detailDesc = NativeDescription("DetailDesc", new Rect(infoInnerX, descY, infoInnerW, descH), 14, out ScrollRect descriptionScroll);

            int? activeItemId = initialItemId;
            Button useButton = null;
            TextMeshProUGUI useButtonLabel = null;
            var rowHighlights = new Dictionary<int, Image>();
            int? shownModel = null;

            void UpdateInventoryDetail(int? itemId, bool lockSelection)
            {
#if PAL3A
                if (!IsOpen || !ReferenceEquals(inventoryPage, _nativePaperweightInventoryPage) ||
                    !ReferenceEquals(paperweightSelection, _nativePaperweightMenuSelection))
                    return;
#endif
                if (lockSelection)
                {
                    activeItemId = itemId;
                }

                int? displayId = itemId ?? activeItemId;
                int? highlightId = view.Highlights.PreviewingDrag ? displayId : activeItemId;
                foreach (KeyValuePair<int, Image> pair in rowHighlights)
                {
                    SetNativeListRowSelected(pair.Value, pair.Key == highlightId);
                }

                if (!displayId.HasValue || !_inventory.TryGetItemInfo(displayId.Value, out GameItemInfo item) ||
                    _inventory.GetQuantity(displayId.Value) <= 0)
                {
                    ClearNativeChildren(iconHost);
                    shownModel = null;
                    detailName.text = "无物品";
                    detailMeta.text = string.Empty;
                    detailDesc.text = "当前分类中没有持有物品。";
                    ResizeNativeDescription(detailDesc, descriptionScroll);
                    if (useButton != null)
                    {
                        useButton.interactable = false;
                    }

                    if (useButtonLabel != null)
                    {
                        useButtonLabel.text = "不可使用";
                    }

                    return;
                }

                if (shownModel != displayId)
                {
                    ClearNativeChildren(iconHost);
                    NativeItemIcon(displayId.Value, new Rect(0f, 0f, iconW, iconH), iconHost);
                    shownModel = displayId;
                }
                int qty = _inventory.GetQuantity(displayId.Value);
                detailName.text = item.Name;
                detailMeta.text = item.Price > 0 ? $"持有 {qty}  ·  价值 {item.Price} 文" : $"持有 {qty}";
                detailDesc.text = FormatNativeDescription(item.Description);
                detailDesc.text += "\n<color=#DC307D>" + BuildNativeItemEffectSummary(displayId.Value, item) + "</color>";
                ResizeNativeDescription(detailDesc, descriptionScroll);

                string useLabel = "使用";
                bool canUse = activeItemId.HasValue && CanUseNativeInventoryItem(activeItemId.Value, out useLabel);
                if (useButton != null)
                {
                    if (useButton.interactable != canUse)
                    {
                        useButton.interactable = canUse;
                        view.RefreshNavigation();
                    }
                }

                if (useButtonLabel != null)
                {
                    useButtonLabel.text = useLabel;
                }
            }

            float contentHeight = Math.Max(scrollRect.height,
                items.Count > 0 ? (items.Count - 1) * listLayout.RowStride + listLayout.RowHeight : scrollRect.height);
            ScrollRect scroll = view.Scroll("ItemScroll", scrollRect, contentHeight, alwaysShowScrollbarTrack: true);

            (int Row, float ScrollY) BagPosition(int? id) =>
                (items.FindIndex(pair => pair.Key == id), scroll.content.anchoredPosition.y);

            void TriggerInventoryUse(int? targetItemId)
            {
#if PAL3A
                if (!IsOpen || !ReferenceEquals(inventoryPage, _nativePaperweightInventoryPage) ||
                    !ReferenceEquals(paperweightSelection, _nativePaperweightMenuSelection))
                    return;
#endif
                if (!targetItemId.HasValue)
                {
                    PlayNativeSfx(NativeSfxError);
                    return;
                }

                int id = targetItemId.Value;
                var position = BagPosition(id);
                ExecuteNativeInventoryItem(id, category, () => ShowNativeInventory(category, page, id, position));
            }

            useButton = NativeButton("使用",
                new Rect(infoRect.x + (infoRect.width - 144f) * 0.5f, infoRect.yMax - 39f, 144f, 32f),
                () => TriggerInventoryUse(activeItemId));
#if PAL3
            BindNativeDisabledSound(useButton);
#endif
            useButtonLabel = useButton.GetComponentInChildren<TextMeshProUGUI>();

            const string gridArtPath = @"ui\GameMainUI\Prop\List_Grid.tga";
            TextMeshProUGUI colName = view.Text("ColName", "名称",
                new Rect(scrollRect.x + listLayout.NameRect.x, scrollRect.y - 20f, listLayout.NameRect.width, 18f), 14, NativeInk);
            colName.alignment = TextAlignmentOptions.MidlineLeft;
            colName.raycastTarget = false;
            TextMeshProUGUI colQty = view.Text("ColQty", "数量",
                new Rect(scrollRect.x + listLayout.QuantityRect.x, scrollRect.y - 20f, listLayout.QuantityRect.width, 18f), 14, NativeInk);
            colQty.alignment = TextAlignmentOptions.Midline;
            colQty.raycastTarget = false;

            Button preferred = null;
            if (items.Count == 0)
            {
                DrawNativeEmptyListGridRows(view, scroll.content, listLayout, gridArtPath, 0);
                TextMeshProUGUI empty = view.Text("EmptyList", "此分类暂无物品",
                    new Rect(12f, 24f, listLayout.RowWidth - 24f, 28f), 15, NativeMutedInk, scroll.content);
                empty.alignment = TextAlignmentOptions.Center;
                empty.raycastTarget = false;
            }
            else
            {
                for (int i = 0; i < items.Count; i++)
                {
                    int itemId = items[i].Key;
                    int count = items[i].Value;
                    bool unavailableMedicine = IsUnavailableMedicine(itemId);
                    float rowY = i * listLayout.RowStride;

                    Button row = CreateNativeListRow(
                        view,
                        scroll.content,
                        listLayout,
                        gridArtPath,
                        "ItemRow " + itemId,
                        itemId,
                        count,
                        rowY,
                        activeItemId == itemId,
                        () =>
                        {
                            // Submit also clicks the row. For unusable medicine only inspection plays Select.
                            if (!unavailableMedicine)
                                PlayNativeSfx(NativeSfxSelect);
                            UpdateInventoryDetail(itemId, lockSelection: true);
                        },
                        out Image highlight,
                        dimmed: unavailableMedicine);
                    rowHighlights[itemId] = highlight;
                    row.GetComponent<NativeMenuControl>().CommittedSelection = () => activeItemId.HasValue
                        ? rowHighlights[activeItemId.Value].GetComponentInParent<Button>() : useButton;

                    AttachNativeRowHook(row.gameObject,
                        () => UpdateInventoryDetail(itemId, lockSelection: false),
                        onSelect: () => UpdateInventoryDetail(itemId, lockSelection: true),
                        onHoverExit: () => UpdateInventoryDetail(null, lockSelection: false),
                        onSingleClick: unavailableMedicine ? () => PlayNativeSfx(NativeSfxSelect) : null,
                        onMouseDoubleClick: () =>
                        {
                            UpdateInventoryDetail(itemId, lockSelection: true);
                            TriggerInventoryUse(itemId);
                        },
                        onSubmit: () =>
                        {
#if PAL3A
                            // Placing a paperweight is a separate puzzle confirmation.
                            if (category == 4 && paperweightSelection != null)
                                return;
#endif
                            if (unavailableMedicine || CanUseNativeInventoryItem(itemId, out _))
                                TriggerInventoryUse(itemId);
                        });

                    if (activeItemId == itemId || preferred == null)
                    {
                        preferred = row;
                    }
                }

                DrawNativeEmptyListGridRows(view, scroll.content, listLayout, gridArtPath, items.Count);
            }

            float offset = resume?.ScrollY ?? page * 10 * listLayout.RowStride;
            scroll.content.anchoredPosition = new Vector2(0, Mathf.Clamp(offset, 0f, contentHeight - scrollRect.height));

            DrawNativeBagSortButtons(sortY, _nativeInventorySort, equipment: false, mode =>
            {
                _nativeInventorySort = mode;
                ShowNativeInventory(category, page, activeItemId);
            });
            UpdateInventoryDetail(activeItemId, lockSelection: true);

            void InspectActor(PlayerActorId selectedActor)
            {
                _nativeActor = (int)selectedActor;
                ShowNativeInventory(category, page, activeItemId, BagPosition(activeItemId));
            }

            DrawNativePartySidebar(view, team, inspected, selectedActor =>
            {
                PlayNativeSfx(NativeSfxOk);
                InspectActor(selectedActor);
            });
            WireNativeActorCycle(team, inspected, InspectActor);

            NativeComplete(preferred ?? useButton, revealInitial: !resume.HasValue);
        }

        private void DrawNativeInventoryHeaderSummary(NativeMenuView view, string categoryLabel, int count)
        {
#if PAL3
            Rect summaryBounds = new(295f, 0f, 256f, 119f);
#elif PAL3A
            Rect summaryBounds = new(337f, 0f, 256f, 122f);
            DrawNativeHeaderPaper(view);
#endif
            TextMeshProUGUI title = view.Text("InvSummaryTitle", $"行囊 · {categoryLabel}",
                new Rect(348f, 16f, 224f, 26f), 18, NativeInk);
            title.alignment = TextAlignmentOptions.MidlineLeft;
            title.raycastTarget = false;

            string sortName = _nativeInventorySort switch
            {
                NativeInventorySortMode.Price => "按价格排序",
#if PAL3
                NativeInventorySortMode.ById => "按编号排序",
                NativeInventorySortMode.Priority => "可用优先",
#elif PAL3A
                NativeInventorySortMode.ById => "按功能排序",
                NativeInventorySortMode.Default => "按使用序排列",
#endif
                _ => "默认排序",
            };
            TextMeshProUGUI sub = view.Text("InvSummaryMeta", $"共 {count} 种物品  ·  {sortName}",
                new Rect(348f, 48f, 224f, 22f), 13, NativeMutedInk);
            sub.alignment = TextAlignmentOptions.MidlineLeft;
            sub.raycastTarget = false;

#if PAL3A
            if (!CraftingManager.IsCraftingUnlocked(_userVariableStore))
                return;
#endif
            NativeButton("合成制作", new Rect(summaryBounds.center.x - 64f, 76f, 128f, 28f),
                NativeClick(() => ShowNativeSpecial(NativeMenuPage.Crafting)));
        }

        private void DrawNativeBagSortButtons(float sortY, NativeInventorySortMode current, bool equipment,
            Action<NativeInventorySortMode> select)
        {
            // Keep the same 303-pixel strip for both pages. PAL3 retains the remake's
            // usability/attribute ranking alongside the original three controls.
#if PAL3
            const string useLabel = "默认排序";
            const float width = 72f;
            const float stride = 77f;
#elif PAL3A
            string useLabel = equipment ? "默认排序" : "使用序";
            const float width = 93f;
            const float stride = 105f;
#endif
            float x = 269f;
            void AddSort(NativeInventorySortMode mode, string label, string art = null)
            {
                bool selected = mode == current;
                string artPath = selected && art != null ? art + "2.tga" : art;
                Button button = NativeButton(label, new Rect(x, sortY, width, 20f), NativeClick(() => select(mode)), artPath);
                button.gameObject.name = (equipment ? "EquipSort " : "Sort ") + label;
                if (selected && art == null)
                    button.GetComponentInChildren<TextMeshProUGUI>().color = NativeStatUp;
                x += stride;
            }

            AddSort(NativeInventorySortMode.Default, useLabel, @"ui\GameMainUI\Communal\SortUse");
            AddSort(NativeInventorySortMode.Price, "价格排序", @"ui\GameMainUI\Communal\SortPrice");
#if PAL3
            AddSort(NativeInventorySortMode.ById, "功能排序", @"ui\GameMainUI\Communal\SortFunc");
            AddSort(NativeInventorySortMode.Priority, equipment ? "属性排序" : "可用优先");
#elif PAL3A
            AddSort(equipment ? NativeInventorySortMode.Priority : NativeInventorySortMode.ById,
                equipment ? "属性排序" : "功能排序", @"ui\GameMainUI\Communal\SortFunc");
#endif
        }

        private List<KeyValuePair<int, int>> SortNativeBagItems(List<KeyValuePair<int, int>> items,
            NativeInventorySortMode mode)
        {
            int Price(KeyValuePair<int, int> pair) =>
                _inventory.TryGetItemInfo(pair.Key, out GameItemInfo info) ? info.Price : 0;

            // Both pages build a fresh list with one stack per item ID.
            if (mode == NativeInventorySortMode.ById)
            {
                items.Sort(static (a, b) => a.Key.CompareTo(b.Key));
                return items;
            }

            return mode switch
            {
#if PAL3
                NativeInventorySortMode.Price => items.OrderBy(Price).ThenBy(pair => pair.Key).ToList(),
#elif PAL3A
                NativeInventorySortMode.Price => items.OrderByDescending(Price).ThenBy(pair => pair.Key).ToList(),
#endif
                _ => items,
            };
        }

        private List<KeyValuePair<int, int>> CollectNativeInventoryItems(int category)
        {
            var list = new List<KeyValuePair<int, int>>();
            foreach (KeyValuePair<int, int> pair in _inventory.GetItemsInBagOrder())
            {
                if (pair.Value <= 0 || !_inventory.TryGetItemInfo(pair.Key, out GameItemInfo item))
                {
                    continue;
                }

                if (MatchesNativeInventoryCategory(item, category))
                {
                    list.Add(pair);
                }
            }

            return _nativeInventorySort == NativeInventorySortMode.Priority
                ? list
                    .OrderByDescending(pair => CanUseNativeInventoryItem(pair.Key, out _) ? 1 : 0)
                    .ThenByDescending(pair => pair.Value)
                    .ThenBy(pair => pair.Key)
                    .ToList()
                : SortNativeBagItems(list, _nativeInventorySort);
        }

        internal static bool MatchesNativeInventoryCategory(GameItemInfo item, int category)
        {
            if (item.Type is ItemType.Weapon or ItemType.Hat or ItemType.Cloth or ItemType.Shoes or ItemType.Wearable)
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

        private bool IsUnavailableMedicine(int itemId)
        {
#if PAL3
            if (!_inventory.TryGetItemInfo(itemId, out GameItemInfo item) || item.Type != ItemType.Healing)
                return false;

            // Use the same target eligibility as the confirmation page (including revival and poison).
            return item.TargetRangeType == TargetRangeType.FirstPartyAll
                ? !_progress.CanUseFieldItem(itemId, null)
                : !_teamManager.GetActorsInMenuOrder().Any(actor => _progress.CanUseFieldItem(itemId, actor));
#elif PAL3A
            return false;
#endif
        }

        private bool CanUseNativeInventoryItem(int itemId, out string label)
        {
            if (!_inventory.TryGetItemInfo(itemId, out GameItemInfo item) || _inventory.GetQuantity(itemId) <= 0)
            {
                label = "不可使用";
                return false;
            }
#if PAL3A
            if (MatchesNativeInventoryCategory(item, 4) && _nativePaperweightMenuSelection != null)
            {
                label = "放置";
                return _nativePaperweightMenuSelection.CanSelect(itemId);
            }
#endif

            if (itemId == NavigationBeeItemId)
            {
                bool inMaze = IsInMaze();
                label = inMaze ? "使用" : "仅限迷宫";
                return inMaze;
            }

            if (itemId == EarthOrbItemId)
            {
                bool usable = CanUseEarthOrb();
                label = usable ? "使用" : "此地禁飞";
                return usable;
            }

#if PAL3
            if (itemId == SeekingMouseItemId)
            {
                label = "使用";
                return true;
            }
#endif

            if (_progress.TryGetFieldItem(itemId, out _))
            {
                if (itemId == PlayerProgressManager.LuringPowderItemId && !IsInMaze())
                {
                    label = "仅限迷宫";
                    return false;
                }

                label = "使用";
                return !IsUnavailableMedicine(itemId);
            }

            label = item.PlaceOfUseType == PlaceOfUseType.Combat ? "仅限战斗" : "不可使用";
            return false;
        }

        private void ExecuteNativeInventoryItem(int itemId, int category, Action back)
        {
#if PAL3A
            if (category == 4 && _nativePaperweightMenuSelection != null)
            {
                if (!TrySubmitNativePaperweightItem(itemId))
                    PlayNativeSfx(NativeSfxError);
                return;
            }
#endif
            if (!_inventory.TryGetItemInfo(itemId, out GameItemInfo item) || _inventory.GetQuantity(itemId) <= 0)
            {
                PlayNativeSfx(NativeSfxError);
                back();
                return;
            }

            if (itemId == NavigationBeeItemId)
            {
                if (!TryUseNavigationBee())
                {
                    PlayNativeSfx(NativeSfxError);
                    string message = IsInMaze() ? "此处无法使用引路蜂。" : "引路蜂只能在迷宫中使用。";
                    NativeMessage(item.Name, message, back);
                    return;
                }

                PlayNativeSfx(NativeSfxOk);
                return;
            }

            if (itemId == EarthOrbItemId)
            {
                if (!CanUseEarthOrb())
                {
                    PlayNativeSfx(NativeSfxError);
                    NativeMessage(item.Name, "当前场景无法使用土灵珠。", back);
                    return;
                }

                PlayNativeSfx(NativeSfxOk);
                UseEarthOrb();
                return;
            }

#if PAL3
            if (itemId == SeekingMouseItemId)
            {
                PlayNativeSfx(NativeSfxOk);
                UseSeekingMouse();
                return;
            }
#endif

            if (_progress.TryGetFieldItem(itemId, out _))
            {
                if (IsUnavailableMedicine(itemId))
                {
                    PlayNativeSfx(NativeSfxError);
                    return;
                }

                bool IsAvailable()
                {
                    return itemId != PlayerProgressManager.LuringPowderItemId || IsInMaze();
                }

                if (!IsAvailable())
                {
                    PlayNativeSfx(NativeSfxError);
                    NativeMessage(item.Name, "此物品只能在迷宫中使用。", back);
                    return;
                }

                PlayNativeSfx(NativeSfxOk);
                DrawRecoveryTargets(item.Name, item.TargetRangeType, back,
                    target => IsAvailable() && _progress.CanUseFieldItem(itemId, target), Use, ItemSparkColor(item), itemId: itemId);

                (bool Used, string Upgrade, PlayerActorId[] EffectTargets) Use(PlayerActorId? target)
                {
                    if (!IsAvailable() || !_progress.TryUseFieldItem(itemId, target))
                        return (false, null, null);

                    // The original menu flashes just the invoking portrait even for party buffs.
                    return (true, null, new[] { target ?? (PlayerActorId)_nativeActor });
                }
                return;
            }

            PlayNativeSfx(NativeSfxError);
            NativeMessage(item.Name, "此物品无法在战斗外直接使用。", back);
        }

        internal static string NativeAttributeImpact(string label, AttributeImpact impact)
        {
            if (impact.Type == AttributeImpactType.RecoverToMax)
                return $"{label}全满";
            if (impact.Value == 0)
                return null;

            string suffix = impact.Type == AttributeImpactType.IncreaseMax ? "上限" : string.Empty;
            string sign = impact.Value > 0 ? "+" : string.Empty;
            string unit = impact.Type == AttributeImpactType.Percentage ? "%" : string.Empty;
            return $"{label}{suffix}{sign}{impact.Value}{unit}";
        }

        private static Color32 ItemSparkColor(GameItemInfo item)
        {
            bool Affects(ActorAttributeType type) => item.AttributeImpacts.TryGetValue(type, out var impact) && impact.Value != 0;
            if (Affects(ActorAttributeType.Hp))
                return new Color32(168, 168, 28, 255);
            if (Affects(ActorAttributeType.Sp))
                return new Color32(88, 168, 28, 255);
            if (Affects(ActorAttributeType.Mp))
                return new Color32(28, 88, 168, 255);
            return new Color32(138, 84, 224, 255);
        }

        private static string BuildNativeItemEffectSummary(int itemId, GameItemInfo item)
        {
            var sb = new StringBuilder();
            if (itemId == NavigationBeeItemId)
            {
                return "迷宫中指引出口路线";
            }

            if (itemId == EarthOrbItemId)
            {
                return "在迷宫中传送至迷宫入口";
            }

#if PAL3
            if (itemId == SeekingMouseItemId)
            {
                return "探查当前场景宝箱方位";
            }
#endif

            if (item.ItemSpecialType == ItemSpecialType.LevelIncrease)
            {
                sb.Append("等级+1 ");
            }
            else if (item.ItemSpecialType is >= ItemSpecialType.LearnFireMagic and <= ItemSpecialType.LearnEarthMagic)
            {
                sb.Append("习得对应五灵仙术 ");
            }

            if (item.AttributeImpacts != null)
            {
                string[] attrNames = { "精", "气", "神", "武", "防", "速", "运", "水", "火", "风", "雷", "土" };
                foreach (KeyValuePair<ActorAttributeType, AttributeImpact> pair in item.AttributeImpacts)
                {
                    int idx = (int)pair.Key;
                    if (idx < 0 || idx >= attrNames.Length)
                    {
                        continue;
                    }

                    if (NativeAttributeImpact(attrNames[idx], pair.Value) is { } effect)
                        sb.Append(effect).Append(' ');
                }
            }

            if (item.CombatStates != null)
            {
                if (item.CombatStates.TryGetValue(ActorCombatStateType.Death, out ItemCombatStateValue death) && death.Value == 2)
                {
                    sb.Append("复活 ");
                }

                if (item.CombatStates.Any(pair =>
                    pair.Key is >= ActorCombatStateType.PoisonWind and <= ActorCombatStateType.PoisonEarth &&
                    pair.Value.Value >= 2))
                {
                    sb.Append("解毒 ");
                }
            }

            if (item.TargetRangeType == TargetRangeType.FirstPartyAll)
            {
                sb.Append("(我方全体)");
            }

            return sb.ToString().Trim();
        }
    }
}
