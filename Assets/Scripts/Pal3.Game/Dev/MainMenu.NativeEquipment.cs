// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Battle;
    using GameSystems.Team;
    using global::Pal3.Battle;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private readonly struct NativeEquipTabSpec
        {
            public readonly EquipmentSlot Slot;
            public readonly string Label;
            public readonly string ArtPrefix;
            public readonly string ActiveArtPath;
            public readonly string WordArtPath;
            public readonly float X;

            public NativeEquipTabSpec(EquipmentSlot slot, string label, string artPrefix,
                string activeArtPath, string wordArtPath, float x)
            {
                Slot = slot;
                Label = label;
                ArtPrefix = artPrefix;
                ActiveArtPath = activeArtPath;
                WordArtPath = wordArtPath;
                X = x;
            }
        }

#if PAL3
        private static readonly NativeEquipTabSpec[] NativeEquipTabs =
        {
            new NativeEquipTabSpec(EquipmentSlot.Weapon, "武器", @"ui\GameMainUI\Equip\Weapon", @"ui\GameMainUI\Equip\Weapon2.tga", @"ui\GameMainUI\Communal\wq_word.tga", 266f),
            new NativeEquipTabSpec(EquipmentSlot.Clothing, "防具", @"ui\GameMainUI\Equip\Cloth", @"ui\GameMainUI\Equip\Cloth2.tga", @"ui\GameMainUI\Communal\fj_word.tga", 332f),
            new NativeEquipTabSpec(EquipmentSlot.Hat, "头戴", @"ui\GameMainUI\Equip\Hat", @"ui\GameMainUI\Equip\Hat2.tga", @"ui\GameMainUI\Communal\tb_word.tga", 398f),
            new NativeEquipTabSpec(EquipmentSlot.Shoes, "足履", @"ui\GameMainUI\Equip\Shoes", @"ui\GameMainUI\Equip\Shoes2.tga", @"ui\GameMainUI\Communal\jb_word.tga", 464f),
            new NativeEquipTabSpec(EquipmentSlot.Accessory1, "佩戴", @"ui\GameMainUI\Equip\Adorn", @"ui\GameMainUI\Equip\Adorn2.tga", @"ui\GameMainUI\Communal\Adorn_word.tga", 529f),
        };
#elif PAL3A
        private static readonly NativeEquipTabSpec[] NativeEquipTabs =
        {
            new NativeEquipTabSpec(EquipmentSlot.Weapon, "武器", @"ui\gamemainui\equip\weapon", @"ui\gamemainui\equip\weapon2.tga", @"ui\gamemainui\communal\wz_wq.tga", 271f),
            new NativeEquipTabSpec(EquipmentSlot.Clothing, "防具", @"ui\gamemainui\equip\cloth", @"ui\gamemainui\equip\cloth2.tga", @"ui\gamemainui\communal\wz_fj.tga", 337f),
            new NativeEquipTabSpec(EquipmentSlot.Hat, "头戴", @"ui\gamemainui\equip\hat", @"ui\gamemainui\equip\hat2.tga", @"ui\gamemainui\communal\wz_tb.tga", 403f),
            new NativeEquipTabSpec(EquipmentSlot.Shoes, "足履", @"ui\gamemainui\equip\shoes", @"ui\gamemainui\equip\shoes2.tga", @"ui\gamemainui\communal\wz_jb.tga", 469f),
            new NativeEquipTabSpec(EquipmentSlot.Accessory1, "佩戴", @"ui\gamemainui\equip\adorn", @"ui\gamemainui\equip\adorn2.tga", @"ui\gamemainui\communal\wz_pd.tga", 535f),
        };
#endif

        private static readonly string[] NativeEquipSlotIcons =
        {
            @"ui\GameMainUI\Equip\WeaponIcon.tga",
            @"ui\GameMainUI\Equip\HatIcon.tga",
            @"ui\GameMainUI\Equip\ClothIcon.tga",
            @"ui\GameMainUI\Equip\ShoesIcon.tga",
            @"ui\GameMainUI\Equip\AdornIcon.tga",
            @"ui\GameMainUI\Equip\AdornIcon.tga",
        };

        private NativeInventorySortMode _nativeEquipSort = NativeInventorySortMode.Default;

        internal void ShowNativeEquipment(PlayerActorId actor, EquipmentSlot? slot = null, int fallbackRow = 0, int? selected = null,
            bool inspectEquipped = false, float scrollY = 0f)
        {
            if (!CheckPartyMember(actor))
            {
                return;
            }

            EquipmentSlot activeSlot = slot ?? EquipmentSlot.Weapon;
            int actorId = (int)actor;
            _nativeActor = actorId;
            IReadOnlyList<PlayerActorId> team = _teamManager.GetActorsInMenuOrder();

            NativeMenuView view = NativeBegin(NativeMenuPage.Equipment, "装备", CloseNativePartyPage);
            DrawNativePartyRightFrame(view, @"ui\GameMainUI\Equip\Frame.tga");
            TopAttributeLabels topStats = DrawNativeTopAttributeFrame(view, actor,
                @"ui\GameMainUI\Communal\EquipTopFrame\TopFrameRM.tga",
                @"ui\gamemainui\equip\topframezb.tga");

            Button equippedSlotButton = DrawNativeEquippedSlots(view, actor, activeSlot, out Image equippedSlotHighlight);

#if PAL3
            Rect infoRect = new Rect(10f, 125f, 232f, 414f);
            DrawNativePicture(view, @"ui\GameMainUI\Communal\Info.tga", infoRect);
            DrawNativePicture(view, GetNativeEquipWordArt(activeSlot), new Rect(198f, 142f, 14f, 31f), preserveAspect: true);

            DrawNativePicture(view, @"ui\GameMainUI\Equip\ListFrame.tga", new Rect(251f, 125f, 334f, 394f));
            const float tabY = 123f;
            const float tabH = 53f;
            const float sortY = 496f;
#elif PAL3A
            Rect infoRect = new Rect(5f, 121f, 248f, 418f);
            DrawNativePicture(view, @"ui\gamemainui\communal\info.tga", infoRect);
            DrawNativePicture(view, GetNativeEquipWordArt(activeSlot), new Rect(227f, 147f, 18f, 39f), preserveAspect: true);

            DrawNativePicture(view, @"ui\gamemainui\communal\listframe.tga", new Rect(254f, 121f, 339f, 418f));
            const float tabY = 117f;
            const float tabH = 52f;
            const float sortY = 513f;
#endif
            NativeListLayoutSpec listLayout = GetNativeListLayout(equipment: true);
            Rect scrollRect = listLayout.ScrollRect;

            for (int i = 0; i < NativeEquipTabs.Length; i++)
            {
                NativeEquipTabSpec tab = NativeEquipTabs[i];
                bool isCurrent = tab.Slot == activeSlot ||
                    (tab.Slot == EquipmentSlot.Accessory1 && activeSlot == EquipmentSlot.Accessory2);
                string art = isCurrent ? tab.ActiveArtPath : tab.ArtPrefix;
                EquipmentSlot targetSlot = tab.Slot == EquipmentSlot.Accessory1 && activeSlot == EquipmentSlot.Accessory1
                    ? EquipmentSlot.Accessory2
                    : tab.Slot;
                Button tabBtn = NativeButton(tab.Label, new Rect(tab.X, tabY, 42f, tabH), () =>
                {
                    PlayNativeSfx(NativeSfxOk);
                    ShowNativeEquipment(actor, targetSlot, 0, null);
                }, art);
                tabBtn.gameObject.name = "EquipTab " + tab.Label;
            }

            List<KeyValuePair<int, int>> candidates = CollectNativeEquipmentCandidates(actorId, activeSlot);
            int equippedId = _progress.GetEquipment(actorId, activeSlot);
            bool canUnequip = equippedId != 0 && PlayerProgressManager.CanManuallyUnequip(activeSlot);
            // A successful swap rebuilds this page. Hover and selection share one baseline.
            int[] baseline = GetEquipmentComparisonBaseline(actorId);

            int? selectedCandidate = null;
            if (!inspectEquipped && selected.HasValue && candidates.Any(pair => pair.Key == selected.Value))
            {
                selectedCandidate = selected.Value;
            }
            else if (!inspectEquipped && candidates.Count > 0)
            {
                selectedCandidate = candidates[Math.Clamp(fallbackRow, 0, candidates.Count - 1)].Key;
            }

            // Left detail & live stat comparison panel.
            float innerX = infoRect.x + 12f;
            float innerW = infoRect.width - 24f;
            RectTransform iconHost = view.Rect("EquipIconHost",
                new Rect(infoRect.x + (infoRect.width - 188) * .5f, infoRect.y + 15, 188, 172));
            TextMeshProUGUI detailName = view.Text("EquipDetailName", string.Empty,
                new Rect(innerX, infoRect.y + 187, innerW, 22), 17, NativeLight);
            detailName.alignment = TextAlignmentOptions.Center;
            detailName.raycastTarget = false;

#if PAL3
            // PAL3 Info.tga dark preview cavity ends at y+207 (border y+208..217) above the
            // y+232..244 horizontal divider, so place the ink status badge in the lower parchment
            // box below the divider while keeping the 68px description above the action buttons.
            Color badgeColor = NativeInk;
            const float badgeOffset = 247f;
#elif PAL3A
            // PAL3A info.tga dark preview cavity extends to y+244 above the y+245..256 divider,
            // so the light status badge fits inside the dark cavity without crossing the divider.
            Color badgeColor = NativeLight;
            const float badgeOffset = 211f;
#endif
            const float descriptionOffset = 268f;
            TextMeshProUGUI detailBadge = view.Text("EquipDetailBadge", string.Empty,
                new Rect(innerX, infoRect.y + badgeOffset, innerW, 20), 13, badgeColor);
            detailBadge.alignment = TextAlignmentOptions.Center;
            detailBadge.raycastTarget = false;

            TextMeshProUGUI detailDesc = NativeDescription("EquipDetailDesc",
                new Rect(innerX, infoRect.y + descriptionOffset, innerW, 68), 14, out ScrollRect descriptionScroll);

            Button equipActionButton = null;
            Button unequipActionButton = null;
            var rowHighlights = new Dictionary<int, Image>();
            int? shownModel = null;
            bool showingUnequipPreview = false;

            void ApplyPreview(int? candidateId, bool lockSelection, bool previewUnequip = false)
            {
                showingUnequipPreview = previewUnequip;
                if (lockSelection)
                {
                    selectedCandidate = candidateId;
                }

                int? highlightId = view.Highlights.PreviewingDrag ? candidateId : selectedCandidate;
                foreach (KeyValuePair<int, Image> pair in rowHighlights)
                {
                    SetNativeListRowSelected(pair.Value, pair.Key == highlightId);
                }

                int? previewCandidateId = previewUnequip ? null : (candidateId ?? selectedCandidate);
                equippedSlotHighlight.enabled = !previewUnequip && !previewCandidateId.HasValue;
                bool previewCanEquip = previewCandidateId.HasValue &&
                    _progress.CanEquip(actorId, activeSlot, previewCandidateId.Value);

                int compareTargetId = previewUnequip ? 0 : (previewCanEquip ? previewCandidateId.Value : equippedId);
                bool comparingChange = previewUnequip || previewCanEquip;
                int[] deltas = comparingChange
                    ? ComputeNativeEquipmentDeltas(actorId, activeSlot, compareTargetId, baseline)
                    : new int[12];

                UpdateTopAttributeComparison(topStats, baseline, deltas);

                int showItemId = previewUnequip ? equippedId : (previewCandidateId ?? equippedId);
                if (showItemId != 0 && _inventory.TryGetItemInfo(showItemId, out GameItemInfo item))
                {
                    if (shownModel != showItemId)
                    {
                        ClearNativeChildren(iconHost);
                        NativeItemIcon(showItemId, new Rect(0, 0, 188, 172), iconHost);
                        shownModel = showItemId;
                    }

                    detailName.text = item.Name;
                    if (previewUnequip)
                    {
                        detailBadge.text = $"卸下预览 · {EquipmentLabels[(int)activeSlot]}";
                    }
                    else if (previewCandidateId.HasValue)
                    {
                        detailBadge.text = previewCanEquip
                            ? $"候选装备 · 持有 {_inventory.GetQuantity(showItemId)}"
                            : $"不可装备 · 持有 {_inventory.GetQuantity(showItemId)}";
                    }
                    else
                    {
                        detailBadge.text = $"当前已装备 · {EquipmentLabels[(int)activeSlot]}";
                    }

                    bool unavailable = previewCandidateId.HasValue && !previewCanEquip;
                    string description = DescribeNativeEquipment(item, actorId, activeSlot, !unavailable);
                    if (unavailable)
                    {
                        description += $"\n{_progress.GetName(actorId)}不可装备此物品";
                    }
                    else if (comparingChange)
                    {
                        // The top panel already compares everything except maximum HP, SP and MP.
#if PAL3A
                        // The item line already shows its SP cap bonus. Keep the net
                        // change when taking it off or replacing another SP bonus.
                        if (deltas[1] > 0 && item.AttributeImpacts.TryGetValue(ActorAttributeType.Sp, out var sp) &&
                            sp.Type == AttributeImpactType.Absolute && sp.Value == deltas[1])
                        {
                            deltas[1] = 0;
                        }
#endif
                        string changes = FormatEquipmentAttributes(deltas, count: 3);
                        if (changes.Length > 0)
                        {
                            string action = previewUnequip ? "卸下" : "换装";
                            description += $"\n{action}上限变化：{changes}";
                        }
                    }

                    detailDesc.text = description;
                }
                else
                {
                    ClearNativeChildren(iconHost);
                    shownModel = null;
                    detailName.text = $"{EquipmentLabels[(int)activeSlot]}：空";
                    detailBadge.text = "当前未穿戴装备";
                    detailDesc.text = candidates.Count > 0
                        ? "悬停或点选右侧列表预览属性变化，点击“装备”按钮穿戴。"
                        : "背包中没有此部位的装备。";
                }

                ResizeNativeDescription(detailDesc, descriptionScroll);

                if (equipActionButton != null)
                {
                    bool enabled = selectedCandidate.HasValue &&
                        _progress.CanEquip(actorId, activeSlot, selectedCandidate.Value);
                    if (equipActionButton.interactable != enabled)
                    {
                        equipActionButton.interactable = enabled;
                        view.RefreshNavigation();
                    }
                }

                if (unequipActionButton != null)
                {
                    unequipActionButton.interactable = canUnequip;
                }
            }

            float contentHeight = Math.Max(scrollRect.height,
                candidates.Count > 0 ? (candidates.Count - 1) * listLayout.RowStride + listLayout.RowHeight : scrollRect.height);
            ScrollRect scroll = view.Scroll("EquipScroll", scrollRect, contentHeight, alwaysShowScrollbarTrack: true);

            void RefreshEquipment(int? candidate)
            {
                // MainEquipUI::FillEquipList keeps the row when the last copy leaves the bag.
                int row = candidates.FindIndex(pair => pair.Key == candidate);
                ShowNativeEquipment(actor, activeSlot, row, candidate, scrollY: scroll.content.anchoredPosition.y);
            }

            void PerformEquip(int itemId)
            {
                if (!CheckPartyMember(actor))
                {
                    return;
                }

                if (itemId == 0 && !canUnequip)
                {
                    PlayNativeSfx(NativeSfxError);
                    return;
                }

                if (itemId != 0 && !_progress.CanEquip(actorId, activeSlot, itemId))
                {
                    PlayNativeSfx(NativeSfxError);
                    Pal3.Instance.Execute(new UIDisplayNoteCommand($"{_progress.GetName(actorId)}不可装备{ItemName(itemId)}"));
                    ApplyPreview(itemId, lockSelection: true);
                    return;
                }

                if (_progress.TryEquipFromMenu(actorId, activeSlot, itemId))
                {
                    PlayNativeSfx(NativeSfxEquip);
                    Pal3.Instance.Execute(new UIDisplayNoteCommand(itemId == 0
                        ? $"已卸下{EquipmentLabels[(int)activeSlot]}"
                        : $"已装备{ItemName(itemId)}"));
                }
                else
                {
                    PlayNativeSfx(NativeSfxError);
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("未能更换装备"));
                }

                RefreshEquipment(itemId == 0 ? selectedCandidate : itemId);
            }

            float btnHalfW = (innerW - 8f) * 0.5f;
            bool canEquipInitial = selectedCandidate.HasValue &&
                _progress.CanEquip(actorId, activeSlot, selectedCandidate.Value);
            equipActionButton = NativeButton("装备",
                new Rect(innerX, infoRect.yMax - 74f, btnHalfW, 28f),
                () =>
                {
                    if (selectedCandidate.HasValue && _progress.CanEquip(actorId, activeSlot, selectedCandidate.Value))
                    {
                        PerformEquip(selectedCandidate.Value);
                    }
                }, enabled: canEquipInitial);

            unequipActionButton = NativeButton("卸下",
                new Rect(innerX + btnHalfW + 8f, infoRect.yMax - 74f, btnHalfW, 28f),
                () =>
                {
                    if (canUnequip)
                    {
                        PerformEquip(0);
                    }
                }, enabled: canUnequip);
            bool CanRestoreSelectedPreview() =>
                showingUnequipPreview && unequipActionButton != null && unequipActionButton.IsInteractable();

            void RestoreSelectedPreview()
            {
                if (CanRestoreSelectedPreview())
                    ApplyPreview(null, lockSelection: false);
            }

            IEnumerator RestoreSelectedPreviewAfterFocusChange()
            {
                // Layout changes can hide the scrollbar that is receiving focus.
                yield return null;
                if (CanRestoreSelectedPreview() && _eventSystem.currentSelectedGameObject != unequipActionButton.gameObject)
                    ApplyPreview(null, lockSelection: false);
            }

            void OnUnequipDeselect()
            {
                if (CanRestoreSelectedPreview())
                    Pal3.Instance.StartCoroutine(RestoreSelectedPreviewAfterFocusChange());
            }

            AttachNativeRowHook(equipActionButton.gameObject, () => ApplyPreview(null, lockSelection: false),
                previewOnTouchPress: true);
            AttachNativeRowHook(unequipActionButton.gameObject, () =>
            {
                if (canUnequip)
                {
                    ApplyPreview(null, lockSelection: false, previewUnequip: true);
                }
            }, onHoverExit: RestoreSelectedPreview, onDeselect: OnUnequipDeselect, previewOnTouchPress: true);

            NativeButton("填补空装备栏",
                new Rect(innerX, infoRect.yMax - 35f, innerW, 28f),
                () =>
                {
                    if (!CheckPartyMember(actor))
                    {
                        return;
                    }

                    int filled = _progress.FillEmptyEquipmentSlots(actorId);
                    if (filled == 0)
                    {
                        PlayNativeSfx(NativeSfxError);
                        Pal3.Instance.Execute(new UIDisplayNoteCommand("没有可填补的装备栏"));
                    }
                    else
                    {
                        PlayNativeSfx(NativeSfxEquip);
                        Pal3.Instance.Execute(new UIDisplayNoteCommand($"已填补 {filled} 个装备栏"));
                    }

                    RefreshEquipment(selectedCandidate);
                });

            // Optional X / Gamepad West unequip shortcut.
            AttachNativeWestKeyHandler(view.Content, () =>
            {
                if (canUnequip)
                {
                    PerformEquip(0);
                }
                else
                {
                    PlayNativeSfx(NativeSfxError);
                }
            });

            const string gridArtPath = @"ui\GameMainUI\Equip\List_Grid.tga";

            TextMeshProUGUI colName = view.Text("EquipColName", $"候选 · {EquipmentLabels[(int)activeSlot]}",
                new Rect(scrollRect.x + listLayout.NameRect.x, scrollRect.y - 20f, listLayout.NameRect.width, 18f), 14, NativeInk);
            colName.alignment = TextAlignmentOptions.MidlineLeft;
            colName.raycastTarget = false;
            TextMeshProUGUI colQty = view.Text("EquipColQty", "数量",
                new Rect(scrollRect.x + listLayout.QuantityRect.x, scrollRect.y - 20f, listLayout.QuantityRect.width, 18f), 14, NativeInk);
            colQty.alignment = TextAlignmentOptions.Midline;
            colQty.raycastTarget = false;

            Button preferred = null;
            Selectable CommittedSelection() => selectedCandidate.HasValue
                ? rowHighlights[selectedCandidate.Value].GetComponentInParent<Button>()
                : equippedSlotButton;

            unequipActionButton.GetComponent<NativeMenuControl>().CommittedSelection =
                () => showingUnequipPreview ? unequipActionButton : CommittedSelection();
            if (candidates.Count == 0)
            {
                DrawNativeEmptyListGridRows(view, scroll.content, listLayout, gridArtPath, 0);
                TextMeshProUGUI empty = view.Text("EmptyEquipList", "背包里没有此部位的物品",
                    new Rect(12f, 24f, listLayout.RowWidth - 24f, 28f), 15, NativeMutedInk, scroll.content);
                empty.alignment = TextAlignmentOptions.Center;
                empty.raycastTarget = false;
            }
            else
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    int itemId = candidates[i].Key;
                    int count = candidates[i].Value;
                    bool canEquip = _progress.CanEquip(actorId, activeSlot, itemId);
                    float rowY = i * listLayout.RowStride;

                    // Pointer clicks and navigation preview. Submit and double-click equip the focused candidate.
                    Button row = CreateNativeListRow(
                        view,
                        scroll.content,
                        listLayout,
                        gridArtPath,
                        "EquipRow " + itemId,
                        itemId,
                        count,
                        rowY,
                        selectedCandidate == itemId,
                        () =>
                        {
                            PlayNativeSfx(NativeSfxSelect);
                            ApplyPreview(itemId, lockSelection: true);
                        },
                        out Image highlight,
                        dimmed: !canEquip);
                    rowHighlights[itemId] = highlight;
                    row.GetComponent<NativeMenuControl>().CommittedSelection = CommittedSelection;

                    AttachNativeRowHook(row.gameObject,
                        () => ApplyPreview(itemId, lockSelection: false),
                        onSelect: () => ApplyPreview(itemId, lockSelection: true),
                        onHoverExit: () => ApplyPreview(null, lockSelection: false),
                        onMouseDoubleClick: () => PerformEquip(itemId),
                        onSubmit: () => PerformEquip(itemId));

                    if (selectedCandidate == itemId || preferred == null)
                    {
                        preferred = row;
                    }
                }

                DrawNativeEmptyListGridRows(view, scroll.content, listLayout, gridArtPath, candidates.Count);
            }

            scroll.content.anchoredPosition = new Vector2(0, Mathf.Clamp(scrollY, 0f, contentHeight - scrollRect.height));

            DrawNativeBagSortButtons(sortY, _nativeEquipSort, equipment: true, mode =>
            {
                _nativeEquipSort = mode;
                ShowNativeEquipment(actor, activeSlot, selected: selectedCandidate);
            });
            ApplyPreview(selectedCandidate, lockSelection: false);

            DrawNativePartySidebar(view, team, actor, nextActor =>
            {
                PlayNativeSfx(NativeSfxOk);
                ShowNativeEquipment(nextActor, activeSlot, 0, null);
            });
            WireNativeActorCycle(team, actor, nextActor => ShowNativeEquipment(nextActor, activeSlot, 0, null));

            NativeComplete(inspectEquipped ? equippedSlotButton : preferred ?? equipActionButton);
        }

        private Button DrawNativeEquippedSlots(NativeMenuView view, PlayerActorId actor, EquipmentSlot activeSlot,
            out Image activeHighlight)
        {
            int actorId = (int)actor;
            Button activeButton = null;
            activeHighlight = null;
#if PAL3
            // PAL3 right top-frame interior spans x=295..565 (270px); center the 244px 2-column control group (x=308..552)
            // with 13px left margin from TopFrameM divider and 14px right margin before TopFrameR inner border.
            const float startX = 308f;
#elif PAL3A
            const float startX = 338f;
#endif
            var leftSlots = new Button[3];
            for (int i = 0; i < 6; i++)
            {
                EquipmentSlot slot = (EquipmentSlot)i;
                int column = i / 3;
                int row = i % 3;
                float x = startX + column * 124f;
                float y = 8f + row * 36f;
                Rect bounds = new Rect(x, y, 120f, 32f);

                int equippedId = _progress.GetEquipment(actorId, slot);
                Button slotBtn = NativeButton(string.Empty, bounds, () =>
                {
                    PlayNativeSfx(NativeSfxOk);
                    ShowNativeEquipment(actor, slot, 0, null, inspectEquipped: true);
                }, @"ui\GameMainUI\Equip\Equip_Ctrl");
                slotBtn.gameObject.name = "EquipSlot " + EquipmentLabels[i];
                if (column == 0)
                    leftSlots[row] = slotBtn;
                else
                    view.LinkHorizontal(leftSlots[row], slotBtn);

                Image highlight = DrawNativeSolidBox(view, "EquippedHighlight", new Rect(0f, 0f, bounds.width, bounds.height),
                    NativeRowHighlight, slotBtn.transform);
                highlight.enabled = false;
                if (slot == activeSlot)
                {
                    activeButton = slotBtn;
                    activeHighlight = highlight;
                }

                DrawNativePicture(view, NativeEquipSlotIcons[i], new Rect(6f, 6f, 20f, 20f),
                    slotBtn.transform, preserveAspect: true);

                string equippedName = equippedId != 0 ? ItemName(equippedId) : $"{EquipmentLabels[i]}:空";
                TextMeshProUGUI label = view.Text("SlotLabel", equippedName,
                    new Rect(28f, 0f, 88f, 32f), 12,
                    equippedId != 0 ? NativeInk : NativeMutedInk, slotBtn.transform);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.raycastTarget = false;
            }

            return activeButton;
        }

        internal static bool MatchesNativeEquipmentSlot(EquipmentSlot slot, GameItemInfo item)
        {
            ItemType slotType = slot.ItemTypeForSlot();
            return slotType != ItemType.None && item.Type == slotType;
        }

        private List<KeyValuePair<int, int>> CollectNativeEquipmentCandidates(int actorId, EquipmentSlot slot)
        {
            // Original PAL3 MainEquipUI::FillEquipList (mainequipui.cpp:1716-1959) builds the full
            // TypeArrayBuild list for the active slot category and greys out items where user[Role] is false.
            var list = _inventory.GetItemsInBagOrder()
                .Where(pair => pair.Value > 0 &&
                    _inventory.TryGetItemInfo(pair.Key, out GameItemInfo item) &&
                    MatchesNativeEquipmentSlot(slot, item))
                .ToList();

            return _nativeEquipSort == NativeInventorySortMode.Priority
                ? list
                    .OrderByDescending(pair => _progress.CanEquip(actorId, slot, pair.Key) ? 1 : 0)
                    .ThenByDescending(pair => ScoreNativeEquipment(actorId, slot, pair.Key))
                    .ThenBy(pair => pair.Key)
                    .ToList()
                : SortNativeBagItems(list, _nativeEquipSort);
        }

        private int ScoreNativeEquipment(int actorId, EquipmentSlot slot, int itemId)
        {
            if (_progress.CanEquip(actorId, slot, itemId))
            {
                int[] contribution = _progress.PreviewEquipmentAttributes(actorId, slot, itemId);
                return contribution[3] * 3 + contribution[4] * 3 + contribution[5] * 2 + contribution[6] * 2 +
                    contribution[7] + contribution[8] + contribution[9] + contribution[10] + contribution[11];
            }

            if (!_inventory.TryGetItemInfo(itemId, out GameItemInfo item) || item.AttributeImpacts == null)
            {
                return 0;
            }

            int GetImpact(ActorAttributeType type) =>
                item.AttributeImpacts.TryGetValue(type, out AttributeImpact impact) ? impact.Value : 0;

            return GetImpact(ActorAttributeType.Attack) * 3 + GetImpact(ActorAttributeType.Defense) * 3 +
                GetImpact(ActorAttributeType.Speed) * 2 + GetImpact(ActorAttributeType.Luck) * 2 +
                GetImpact(ActorAttributeType.Water) + GetImpact(ActorAttributeType.Fire) +
                GetImpact(ActorAttributeType.Wind) + GetImpact(ActorAttributeType.Thunder) +
                GetImpact(ActorAttributeType.Earth);
        }

        private int[] GetEquipmentComparisonBaseline(int actorId)
        {
            // Compare vital caps and the currently displayed non-vital attributes.
            int[] current = _progress.GetCurrentAttributes(actorId);
            Array.Copy(_progress.GetMaximumAttributes(actorId), current, 3);
            return current;
        }

        private int[] ComputeNativeEquipmentDeltas(int actorId, EquipmentSlot slot, int candidateItemId, int[] baseline = null)
        {
            if (_progress.GetEquipment(actorId, slot) == candidateItemId)
            {
                return new int[12];
            }

            baseline ??= GetEquipmentComparisonBaseline(actorId);
            int[] deltas = _progress.PreviewEquipmentMaximumAttributes(actorId, slot, candidateItemId);
            for (int i = 0; i < deltas.Length; i++)
            {
                deltas[i] -= baseline[i];
            }

            return deltas;
        }

        private static void UpdateTopAttributeComparison(TopAttributeLabels labels, int[] current, int[] deltas)
        {
            ApplyStatLabel(labels.Attack, "武", current[3], deltas[3]);
            ApplyStatLabel(labels.Defense, "防", current[4], deltas[4]);
            ApplyStatLabel(labels.Speed, "速", current[5], deltas[5]);
            ApplyStatLabel(labels.Luck, "运", current[6], deltas[6]);
            ApplyStatLabel(labels.Water, "水", current[7], deltas[7]);
            ApplyStatLabel(labels.Fire, "火", current[8], deltas[8]);
            ApplyStatLabel(labels.Wind, "风", current[9], deltas[9]);
            ApplyStatLabel(labels.Thunder, "雷", current[10], deltas[10]);
            ApplyStatLabel(labels.Earth, "土", current[11], deltas[11]);
        }

        private static void ApplyStatLabel(TextMeshProUGUI label, string prefix, int baseValue, int delta)
        {
            if (label == null)
            {
                return;
            }

            if (delta > 0)
            {
                label.text = $"{prefix} {baseValue + delta} (+{delta})";
                label.color = NativeStatUp;
            }
            else if (delta < 0)
            {
                label.text = $"{prefix} {Math.Max(0, baseValue + delta)} ({delta})";
                label.color = NativeStatDown;
            }
            else
            {
                label.text = $"{prefix} {baseValue}";
                label.color = NativeInk;
            }
        }

        // A few original GDB stat lines disagree with their equipment effects.
        // Limit corrections to the affected variant and the original text.
        private static string NativeEquipmentDescription(GameItemInfo item)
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
                83009 => CorrectEnding("$风 防+40 速+1", "$防+40 速+1", "$風 防+40 速+1"),
                84122 => CorrectEnding("$雷 防+90 运+1", "$防+90 运+1", "$雷 防+90 運+1", "$防+90 運+1"),
#elif PAL3A
                // Passive equipment only grants poison resistance from the state table.
                8146 => CorrectEnding(" 15%概率隐身", "", " 15%概率隱身"),
                8148 when item.CriticalAttackAmplifyPercentage == 0 => CorrectEnding(" 爆击+10%", "", " 爆擊+10%"),
                8156 => CorrectEnding("$回到迷宫入口", "$土 回到迷宫入口", "$回到迷宮入口", "$土 回到迷宮入口"),
                80005 => CorrectEnding("气恢复2", "气上限+2 每回合气恢复2%", "氣恢復2", "氣上限+2 每回合氣恢復2%"),
                80012 => CorrectEnding("$防+28 运-1", "$防+28 速-1", "$防+28 運-1"),
                82104 or 82414 or 82513 when WeaponStateDisabled(ActorCombatStateType.PoisonFire) => CorrectEnding(" 火毒", ""),
                82204 or 82504 when WeaponStateDisabled(ActorCombatStateType.PoisonThunder) => CorrectEnding(" 雷毒", ""),
                82213 when WeaponStateDisabled(ActorCombatStateType.PoisonEarth) => CorrectEnding(" 土毒", ""),
                // Settlement counts experience bonuses from non-weapon slots only.
                82311 => CorrectEnding(" 经验+5%", "", " 經驗+5%"),
                82312 => CorrectEnding("$火 武+120", "$火 武+125"),
                82402 when WeaponStateDisabled(ActorCombatStateType.PoisonWater) => CorrectEnding(" 水毒", ""),
                82510 when WeaponStateDisabled(ActorCombatStateType.Forbidden) => CorrectEnding(" 禁", ""),
                83009 or 84024 or 84122 => CorrectEnding("气恢复4", "气上限+4 每回合气恢复4%", "氣恢復4", "氣上限+4 每回合氣恢復4%"),
#endif
                // Dying is derived from HP. Normal attacks only roll states before it.
                _ when item.Type == ItemType.Weapon && item.CombatStates.ContainsKey(ActorCombatStateType.Dying)
                    => CorrectEnding(" 濒死", "", " 瀕死"),
                _ => text,
            };

            string description = FormatNativeDescription(correctedText);
            if (item.CriticalAttackAmplifyPercentage > 0 &&
                !description.Contains("暴击") && !description.Contains("爆击") &&
                !description.Contains("暴擊") && !description.Contains("爆擊"))
            {
                description += $"\n暴击伤害+{item.CriticalAttackAmplifyPercentage}%";
            }

            if (item.AttackHitCount > 1 && !description.Contains("连击") && !description.Contains("連擊"))
            {
                description += $"\n连击×{item.AttackHitCount}";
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
                    8110 => "\n受物理攻击时有4%概率反弹",
                    8114 => "\n战斗开始时有10%概率隐身",
#elif PAL3A
                    8108 => "\n受物理攻击时有4%概率反弹",
                    8159 when !text.Contains('$') => "\n每回合气、神恢复5% 经验+5%",
#endif
                    _ when item.ItemSpecialType == ItemSpecialType.ExIncrease15Percent => "\n战后金钱+5% 战斗中使用药品恢复量+10%",
                    _ when (int)item.ItemSpecialType == 22 => "\n战斗中使用药品恢复量+10%",
                    _ when (int)item.ItemSpecialType == 23 => "\n普通攻击有5%概率尝试偷窃",
                    _ => string.Empty,
                };
            }

            return description;
        }

        private string DescribeNativeEquipment(GameItemInfo item, int actorId, EquipmentSlot slot, bool canPreview)
        {
            string description = NativeEquipmentDescription(item);
            if (canPreview && !item.Description.Contains('$'))
            {
                // Compare with an empty slot to show the item's own contribution,
                // including the current purification of Jing Tian's magic sword.
                int[] empty = _progress.PreviewEquipmentMaximumAttributes(actorId, slot, 0);
                int[] worn = _progress.PreviewEquipmentMaximumAttributes(actorId, slot, (int)item.Id);
                string stats = FormatEquipmentAttributes(worn, empty);
                if (stats.Length > 0)
                {
                    description += "\n" + stats;
                }
            }

            return description;
        }

        private static string FormatEquipmentAttributes(int[] values, int[] baseline = null, int count = 12)
        {
            const string names = "精气神武防速运水火风雷土";
            var sb = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                int delta = values[i] - (baseline?[i] ?? 0);
                if (delta != 0)
                {
                    sb.Append($"{names[i]}{delta:+0;-0} ");
                }
            }

            return sb.ToString().TrimEnd();
        }

        private static string GetNativeEquipWordArt(EquipmentSlot slot)
        {
            foreach (NativeEquipTabSpec tab in NativeEquipTabs)
            {
                if (tab.Slot == slot || (tab.Slot == EquipmentSlot.Accessory1 && slot == EquipmentSlot.Accessory2))
                {
                    return tab.WordArtPath;
                }
            }

            return NativeEquipTabs[0].WordArtPath;
        }
    }
}
