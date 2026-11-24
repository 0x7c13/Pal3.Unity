// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using Core.Command.SceCommands;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        internal enum NativeSaveMode
        {
            Save,
            Load,
            Delete,
        }

        internal const int SaveGroupCount = 10;
        internal const int SaveSlotsPerGroup = 10;

        private const string CommunalArt = @"ui\gamemainui\communal\";

        private static readonly Color NativeSaveCyan = new Color32(31, 251, 255, 255);
        private static readonly Color NativeSaveSubtle = new Color32(226, 216, 184, 255);
        private static readonly Color NativeSaveMuted = new Color32(182, 174, 152, 225);
        private static readonly Color NativeSaveWarning = new Color32(255, 196, 128, 255);
        private static readonly Color NativeSaveBadge = new Color32(255, 216, 124, 255);
        private static readonly Color NativeSaveDisabledTint = new(0.55f, 0.55f, 0.55f, 0.85f);

#if PAL3
        private static readonly string[] Pal3SavePortraitPrefixes =
        {
            "jt",
            "xj",
            "lk",
            "zx",
            "cq",
        };
#endif

        private int _nativeSaveGroup;
        private int _nativeSelectedSaveSlot = 1;

        internal static string GetSaveRowArtPrefix()
        {
#if PAL3
            return SystemArt + "Note";
#elif PAL3A
            return CommunalArt + "note";
#endif
        }

        internal static string GetSavePortraitArtPath(int actorId, bool selected)
        {
            if (actorId is < 0 or > 4)
            {
                return null;
            }

#if PAL3
            string prefix = Pal3SavePortraitPrefixes[actorId];
            return selected
                ? $"{SystemArt}{prefix}.tga"
                : $"{SystemArt}{prefix}dk.tga";
#elif PAL3A
            int index = actorId + 1;
            return selected
                ? $"{SystemArt}{index}zc.tga"
                : $"{SystemArt}{index}dk.tga";
#endif
        }

        internal static int[] GetVisibleSaveSlots(NativeSaveMode mode, int group)
        {
            int clamped = Math.Clamp(group, 0, SaveGroupCount - 1);
            int start = Math.Max(1, clamped * SaveSlotsPerGroup);
            int end = Math.Min(SaveSlotStore.ManualSlotCount, (clamped + 1) * SaveSlotsPerGroup - 1);
            bool includeAuto = clamped == 0 && mode != NativeSaveMode.Save;
            int manualCount = Math.Max(0, end - start + 1);
            int[] slots = new int[manualCount + (includeAuto ? 1 : 0)];
            int cursor = 0;
            if (includeAuto)
            {
                slots[cursor++] = SaveManager.AutoSaveSlotIndex;
            }

            for (int slot = start; slot <= end; slot++)
            {
                slots[cursor++] = slot;
            }

            return slots;
        }

        internal static string FormatNativeSlotConfirmSummary(SaveManager.SaveSlotCardData card)
        {
            string title = card.Slot == SaveManager.AutoSaveSlotIndex
                ? "自动存档"
                : $"存档位 {card.Slot:00}";
            if (!card.Readable)
            {
                string state = !card.Revision.Occupied
                    ? "空存档位"
                    : !card.Revision.CanVerify
                        ? "无法核对（已保护）"
                        : "损坏或版本不兼容（已保护）";
                return $"{title} · {state}";
            }

            string level = card.LeaderLevel is { } value ? $" · Lv.{value}" : string.Empty;
            string backup = card.RecoveredBackup ? " · 备份恢复" : string.Empty;
            string money = card.Money.ToString("N0", CultureInfo.InvariantCulture);
            string date = card.Modified.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
            return $"{title} · {card.Location}{level}\n金钱 {money} · {date}{backup}";
        }

        private void ShowNativeSaveSlots(NativeSaveMode mode)
        {
            bool canSaveMode = !_isInInitView && _saveManager.CanSave();
            if (mode == NativeSaveMode.Save && !canSaveMode)
            {
                mode = NativeSaveMode.Load;
            }

#if PAL3
            if (mode == NativeSaveMode.Delete)
            {
                mode = NativeSaveMode.Load;
            }
#endif

            NativeMenuPage page = mode switch
            {
                NativeSaveMode.Save => NativeMenuPage.Save,
                NativeSaveMode.Load => NativeMenuPage.Load,
                _ => NativeMenuPage.System,
            };
            string title = mode switch
            {
                NativeSaveMode.Save => "存储进度",
                NativeSaveMode.Load => "读取进度",
                _ => "删除进度",
            };

            NativeBegin(page, title, NativeSystemBack, navigation: !_isInInitView && HasNativeToolbarSession);
            if (_isInInitView)
            {
                NativeTitleBackground();
            }

#if PAL3
            _nativeView.Picture(SystemArt + "TopBar.tga", new Rect(40, 23, 584, 20));
            _nativeView.Picture(SystemArt + "BottomBar.tga", new Rect(40, 500, 584, 37));
            NativeSavePushButton(
                "存储进度",
                new Rect(146, 5, 119, 32),
                () => ShowNativeSaveSlots(NativeSaveMode.Save),
                SystemArt + "Save",
                active: mode == NativeSaveMode.Save,
                enabled: canSaveMode,
                hoverArtPath: SystemArt + "Saveon.tga",
                activeArtPath: SystemArt + "Save1.tga");
            NativeSavePushButton(
                "读取进度",
                new Rect(398, 5, 119, 32),
                () => ShowNativeSaveSlots(NativeSaveMode.Load),
                SystemArt + "Load",
                active: mode == NativeSaveMode.Load,
                enabled: true,
                hoverArtPath: SystemArt + "Loadon.tga",
                activeArtPath: SystemArt + "Load1.tga");

            DrawNativeSaveGroupNavigation(mode, 44);
            Rect listBounds = new(12, 86, 646, 416);
            const float rowWidth = 609f;
            const float rowHeight = 92f;
#elif PAL3A
            _nativeView.Picture(SystemArt + "topbar.tga", new Rect(6, 2, 586, 22));
            DrawNativeSaveGroupNavigation(mode, 44);

            _nativeView.Picture(SystemArt + "bc.tga", new Rect(634, 60, 5, 442));
            _nativeView.Picture(SystemArt + "bottombar.tga", new Rect(6, 503, 632, 28));

            NativeSavePushButton(
                "储存进度",
                new Rect(18, 504, 116, 32),
                () => ShowNativeSaveSlots(NativeSaveMode.Save),
                SystemArt + "save",
                active: mode == NativeSaveMode.Save,
                enabled: canSaveMode,
                hoverArtPath: SystemArt + "save1.tga",
                activeArtPath: SystemArt + "save2.tga",
                disabledArtPath: SystemArt + "save3.tga");
            NativeSavePushButton(
                "读取进度",
                new Rect(242, 504, 116, 32),
                () => ShowNativeSaveSlots(NativeSaveMode.Load),
                SystemArt + "load",
                active: mode == NativeSaveMode.Load,
                enabled: true,
                hoverArtPath: SystemArt + "load1.tga",
                activeArtPath: SystemArt + "load2.tga",
                disabledArtPath: SystemArt + "load3.tga");
            NativeSavePushButton(
                "删除进度",
                new Rect(466, 504, 116, 32),
                () => ShowNativeSaveSlots(NativeSaveMode.Delete),
                SystemArt + "scjd",
                active: mode == NativeSaveMode.Delete,
                enabled: true,
                hoverArtPath: SystemArt + "scjd1.tga",
                activeArtPath: SystemArt + "scjd2.tga",
                disabledArtPath: SystemArt + "scjd3.tga");

            Rect listBounds = new(6, 86, 626, 414);
            const float rowWidth = 597f;
            const float rowHeight = 89f;
#endif

            int[] slots = GetVisibleSaveSlots(mode, _nativeSaveGroup);
            ScrollRect list = _nativeView.Scroll("Save slots", listBounds, slots.Length * rowHeight);
            Button preferred = null;
            Button firstEnabled = null;
            string rowArtPrefix = GetSaveRowArtPrefix();

            for (int i = 0; i < slots.Length; i++)
            {
                int slot = slots[i];
                SaveManager.SaveSlotCardData card = _saveManager.GetSlotCardData(slot);
                bool enabled = mode switch
                {
                    NativeSaveMode.Save => canSaveMode && card.Revision.CanVerify && (!card.Revision.Occupied || card.Readable),
                    NativeSaveMode.Load => card.Readable,
                    NativeSaveMode.Delete => card.Readable && card.Revision.CanVerify,
                    _ => false,
                };

                float y = i * rowHeight;
                Action select = BuildSlotRowAction(mode, card);
                Button button = NativeButton(
                    string.Empty,
                    new Rect(0f, y, rowWidth, rowHeight),
                    select,
                    rowArtPrefix,
                    enabled,
                    list.content);
                button.gameObject.name = slot == SaveManager.AutoSaveSlotIndex
                    ? "SaveSlot_Auto"
                    : $"SaveSlot_{slot:00}";

                if (enabled)
                {
                    firstEnabled ??= button;
                    if (slot == _nativeSelectedSaveSlot)
                    {
                        preferred = button;
                    }
                }

                PopulateNativeSaveRow(button, mode, card, enabled);
            }

            preferred ??= firstEnabled;
            if (preferred != null)
            {
                NativeMenuView.RevealInScroll(list, (RectTransform)preferred.transform);
            }

            if (!_isInInitView)
                NativeSystemControls(() => ShowNativeSaveSlots(mode));
#if PAL3
            if (mode == NativeSaveMode.Load)
            {
                NativeButton("导入原版存档", new Rect(48, 505, 152, 28), ShowOriginalSavePicker);
            }

            NativeButton("返回", new Rect(498, 505, 116, 28), NativeSystemBack);
#elif PAL3A
            if (mode == NativeSaveMode.Load)
            {
                NativeButton("导入原版", new Rect(138, 506, 100, 28), ShowOriginalSavePicker);
            }

            NativeButton("返回", new Rect(364, 506, 96, 28), NativeSystemBack);
#endif
            NativeComplete(preferred);
        }

        private void DrawNativeSaveGroupNavigation(NativeSaveMode mode, float y)
        {
            _nativeSaveGroup = Math.Clamp(_nativeSaveGroup, 0, SaveGroupCount - 1);
            _nativeView.ActorRequested = delta => ChangeNativeSaveGroup(mode,
                (_nativeSaveGroup + SaveGroupCount + delta) % SaveGroupCount);
            int first = Math.Max(1, _nativeSaveGroup * SaveSlotsPerGroup);
            int last = Math.Min(SaveSlotStore.ManualSlotCount, (_nativeSaveGroup + 1) * SaveSlotsPerGroup - 1);
            NativeButton("上一组", new Rect(16, y, 108, 36),
                () => ChangeNativeSaveGroup(mode, _nativeSaveGroup - 1), enabled: _nativeSaveGroup > 0);
            NativeButton($"存档 {first:00}–{last:00}", new Rect(140, y, 372, 36),
                () => ShowNativeSaveGroupPicker(mode));
            NativeButton("下一组", new Rect(528, y, 104, 36),
                () => ChangeNativeSaveGroup(mode, _nativeSaveGroup + 1), enabled: _nativeSaveGroup < SaveGroupCount - 1);
        }

        private void ChangeNativeSaveGroup(NativeSaveMode mode, int group)
        {
            _nativeSaveGroup = Math.Clamp(group, 0, SaveGroupCount - 1);
            ShowNativeSaveSlots(mode);
        }

        private void ShowNativeSaveGroupPicker(NativeSaveMode mode)
        {
            Action back = () => ShowNativeSaveSlots(mode);
            NativeBegin(NativeMenuPage.Dialog, "选择存档分组", back, navigation: false);
            NativePanel(new Rect(90, 94, 620, 414));
            _nativeView.Text("Save group title", "选择存档分组", new Rect(128, 116, 544, 36), 24, NativeLight);
            _nativeView.Text("Save group count", "99 个手动存档位 · 自动存档位于第一组", new Rect(128, 156, 544, 24), 16, NativeLight);
            Button preferred = null;
            for (int group = 0; group < SaveGroupCount; group++)
            {
                int target = group;
                int first = Math.Max(1, group * SaveSlotsPerGroup);
                int last = Math.Min(SaveSlotStore.ManualSlotCount, (group + 1) * SaveSlotsPerGroup - 1);
                Button button = NativeButton($"{first:00}–{last:00}",
                    new Rect(120 + group % 5 * 112, 202 + group / 5 * 100, 100, 76),
                    () => ChangeNativeSaveGroup(mode, target));
                if (group == _nativeSaveGroup)
                    preferred = button;
            }
            NativeButton("返回", new Rect(310, 440, 180, 40), back);
            NativeComplete(preferred);
        }

        private Action BuildSlotRowAction(NativeSaveMode mode, SaveManager.SaveSlotCardData card)
        {
            int slot = card.Slot;
            SaveSlotStore.SlotRevision revision = card.Revision;
            string confirmSummary = FormatNativeSlotConfirmSummary(card);

            // Capture the exact revision read for this card so stale external edits require re-confirmation.
            return () =>
            {
                _nativeSelectedSaveSlot = slot;
                switch (mode)
                {
                    case NativeSaveMode.Load:
                        if (_isInInitView)
                        {
                            LoadSlot(slot, revision);
                        }
                        else
                        {
                            NativeConfirm(
                                confirmSummary,
                                "读取此存档",
                                () => ShowNativeSaveSlots(NativeSaveMode.Load),
                                () => LoadSlot(slot, revision));
                        }

                        break;
                    case NativeSaveMode.Save:
                        if (!revision.CanVerify || (revision.Occupied && !card.Readable))
                        {
                            Pal3.Instance.Execute(new UIDisplayNoteCommand("存档受保护，无法覆盖"));
                            ShowNativeSaveSlots(NativeSaveMode.Save);
                        }
                        else if (revision.Occupied)
                        {
                            NativeConfirm(
                                confirmSummary,
                                "覆盖存档",
                                () => ShowNativeSaveSlots(NativeSaveMode.Save),
                                () => SaveSlot(slot, revision));
                        }
                        else
                        {
                            SaveSlot(slot, revision);
                        }

                        break;
                    case NativeSaveMode.Delete:
                        if (!revision.CanVerify || !card.Readable)
                        {
                            Pal3.Instance.Execute(new UIDisplayNoteCommand("存档受保护，无法删除"));
                            ShowNativeSaveSlots(NativeSaveMode.Delete);
                        }
                        else
                        {
                            NativeConfirm(
                                confirmSummary,
                                "删除存档",
                                () => ShowNativeSaveSlots(NativeSaveMode.Delete),
                                () => DeleteSlot(slot, revision));
                        }

                        break;
                }
            };
        }

        private void DeleteSlot(int slot, SaveSlotStore.SlotRevision revision)
        {
            if (_saveManager.TryDeleteSlot(slot, revision, out SaveSlotStore.DeleteOutcome outcome))
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("存档已删除"));
                ShowNativeSaveSlots(NativeSaveMode.Delete);
                return;
            }

            if (outcome == SaveSlotStore.DeleteOutcome.SlotChanged)
            {
                SaveManager.SaveSlotCardData latest = _saveManager.GetSlotCardData(slot);
                if (latest.Readable && latest.Revision.CanVerify)
                {
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("存档位已变化，请重新确认"));
                    NativeConfirm(
                        FormatNativeSlotConfirmSummary(latest),
                        "删除存档",
                        () => ShowNativeSaveSlots(NativeSaveMode.Delete),
                        () => DeleteSlot(slot, latest.Revision));
                    return;
                }

                string changedMessage = !latest.Revision.Occupied
                    ? "存档位已为空"
                    : !latest.Revision.CanVerify
                        ? "无法核对存档，删除失败"
                        : "存档已损坏或版本不兼容，无法删除";
                Pal3.Instance.Execute(new UIDisplayNoteCommand(changedMessage));
                ShowNativeSaveSlots(NativeSaveMode.Delete);
                return;
            }

            string message = outcome switch
            {
                SaveSlotStore.DeleteOutcome.NotOccupied => "存档位为空",
                SaveSlotStore.DeleteOutcome.Unverifiable => "无法核对存档，删除失败",
                SaveSlotStore.DeleteOutcome.ProtectedCorrupt => "存档已损坏，无法删除",
                SaveSlotStore.DeleteOutcome.ProtectedNewerVersion => "高版本存档受保护，无法删除",
                _ => "存档删除失败",
            };
            Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
            ShowNativeSaveSlots(NativeSaveMode.Delete);
        }

        private void PopulateNativeSaveRow(Button button, NativeSaveMode mode, SaveManager.SaveSlotCardData card, bool enabled)
        {
            Transform parent = button.transform;
            bool isAuto = card.Slot == SaveManager.AutoSaveSlotIndex;
            string slotLabel = isAuto ? "自动" : card.Slot.ToString("00", CultureInfo.InvariantCulture);

#if PAL3
            TextMeshProUGUI numberText = _nativeView.Text(
                "SlotNumber",
                slotLabel,
                new Rect(16f, 30f, 44f, 28f),
                isAuto ? 15 : 20,
                enabled ? NativeLight : NativeSaveMuted,
                parent);
            numberText.alignment = TextAlignmentOptions.Center;
            numberText.overflowMode = TextOverflowModes.Truncate;

            _nativeView.Picture(
                SystemArt + (mode == NativeSaveMode.Save ? "cc.tga" : "dq.tga"),
                new Rect(62f, 14f, 29f, 64f),
                parent);

            if (!card.Readable)
            {
                TextMeshProUGUI statusText = _nativeView.Text(
                    "SlotStatus",
                    GetUnreadableSlotStatusText(card),
                    new Rect(112f, 28f, 460f, 34f),
                    18,
                    card.Revision.Occupied ? NativeSaveWarning : NativeSaveMuted,
                    parent);
                statusText.alignment = TextAlignmentOptions.MidlineLeft;
                statusText.overflowMode = TextOverflowModes.Truncate;
                return;
            }

            List<NativeSavePortraitSlot> portraits = AddSavedPartyPortraits(
                parent,
                card.Party,
                startX: 96f,
                stepX: 56f,
                portraitY: 8f,
                portraitWidth: 52f,
                portraitHeight: 56f,
                levelY: 66f,
                levelHeight: 20f,
                levelFontSize: 13);

            string locationLabel = card.RecoveredBackup ? $"{card.Location} [备份]" : card.Location;
            TextMeshProUGUI locationText = _nativeView.Text(
                "Location",
                locationLabel,
                new Rect(384f, 10f, 211f, 24f),
                16,
                NativeLight,
                parent);
            locationText.alignment = TextAlignmentOptions.MidlineLeft;
            locationText.overflowMode = TextOverflowModes.Truncate;

            TextMeshProUGUI moneyText = _nativeView.Text(
                "Money",
                $"金钱 {card.Money.ToString("N0", CultureInfo.InvariantCulture)}",
                new Rect(384f, 36f, 211f, 22f),
                15,
                NativeSaveCyan,
                parent);
            moneyText.alignment = TextAlignmentOptions.MidlineLeft;
            moneyText.overflowMode = TextOverflowModes.Truncate;

            TextMeshProUGUI dateText = _nativeView.Text(
                "SavedDate",
                card.Modified.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture),
                new Rect(384f, 60f, 211f, 22f),
                14,
                NativeSaveSubtle,
                parent);
            dateText.alignment = TextAlignmentOptions.MidlineLeft;
            dateText.overflowMode = TextOverflowModes.Truncate;
#elif PAL3A
            TextMeshProUGUI numberText = _nativeView.Text(
                "SlotNumber",
                slotLabel,
                new Rect(14f, 26f, 44f, 34f),
                isAuto ? 15 : card.Slot >= 100 ? 17 : 19,
                enabled ? NativeLight : NativeSaveMuted,
                parent);
            numberText.alignment = TextAlignmentOptions.Center;
            numberText.overflowMode = TextOverflowModes.Truncate;

            if (!card.Readable)
            {
                TextMeshProUGUI statusText = _nativeView.Text(
                    "SlotStatus",
                    GetUnreadableSlotStatusText(card),
                    new Rect(72f, 26f, 396f, 34f),
                    17,
                    card.Revision.Occupied ? NativeSaveWarning : NativeSaveMuted,
                    parent);
                statusText.alignment = TextAlignmentOptions.MidlineLeft;
                statusText.overflowMode = TextOverflowModes.Truncate;

                string rightStatus = !card.Revision.Occupied
                    ? (mode == NativeSaveMode.Save ? "可储存" : "空")
                    : "已保护";
                TextMeshProUGUI badgeText = _nativeView.Text(
                    "SlotBadge",
                    rightStatus,
                    new Rect(488f, 32f, 100f, 24f),
                    13,
                    card.Revision.Occupied ? NativeSaveWarning : NativeSaveMuted,
                    parent);
                badgeText.alignment = TextAlignmentOptions.Center;
                badgeText.overflowMode = TextOverflowModes.Truncate;
                return;
            }

            List<NativeSavePortraitSlot> portraits = AddSavedPartyPortraits(
                parent,
                card.Party,
                startX: 62f,
                stepX: 54f,
                portraitY: 8f,
                portraitWidth: 50f,
                portraitHeight: 54f,
                levelY: 63f,
                levelHeight: 18f,
                levelFontSize: 12);

            TextMeshProUGUI locationText = _nativeView.Text(
                "Location",
                card.Location,
                new Rect(338f, 14f, 134f, 28f),
                15,
                NativeLight,
                parent);
            locationText.alignment = TextAlignmentOptions.MidlineLeft;
            locationText.overflowMode = TextOverflowModes.Truncate;

            TextMeshProUGUI moneyText = _nativeView.Text(
                "Money",
                $"金钱 {card.Money.ToString("N0", CultureInfo.InvariantCulture)}",
                new Rect(338f, 46f, 134f, 24f),
                14,
                NativeSaveCyan,
                parent);
            moneyText.alignment = TextAlignmentOptions.MidlineLeft;
            moneyText.overflowMode = TextOverflowModes.Truncate;

            TextMeshProUGUI dateText = _nativeView.Text(
                "SavedDate",
                card.Modified.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
                new Rect(488f, 12f, 100f, 22f),
                12,
                NativeLight,
                parent);
            dateText.alignment = TextAlignmentOptions.Center;
            dateText.overflowMode = TextOverflowModes.Truncate;

            TextMeshProUGUI timeText = _nativeView.Text(
                "SavedTime",
                card.Modified.ToString("HH:mm", CultureInfo.InvariantCulture),
                new Rect(488f, 35f, 100f, 22f),
                13,
                NativeSaveCyan,
                parent);
            timeText.alignment = TextAlignmentOptions.Center;
            timeText.overflowMode = TextOverflowModes.Truncate;

            string modeTag = card.RecoveredBackup
                ? "备份恢复"
                : mode switch
                {
                    NativeSaveMode.Save => "可覆盖",
                    NativeSaveMode.Delete => "可删除",
                    _ => "可读取",
                };
            TextMeshProUGUI tagText = _nativeView.Text(
                "ModeTag",
                modeTag,
                new Rect(488f, 58f, 100f, 20f),
                12,
                card.RecoveredBackup || mode == NativeSaveMode.Delete ? NativeSaveWarning : NativeSaveBadge,
                parent);
            tagText.alignment = TextAlignmentOptions.Center;
            tagText.overflowMode = TextOverflowModes.Truncate;
#endif

            if (portraits.Count > 0)
            {
                NativeSaveRowHighlight highlight = button.gameObject.AddComponent<NativeSaveRowHighlight>();
                int slotIndex = card.Slot;
                highlight.Configure(portraits.ToArray(), () => _nativeSelectedSaveSlot = slotIndex);
            }
        }

        private List<NativeSavePortraitSlot> AddSavedPartyPortraits(
            Transform parent,
            SaveManager.SavedPartyMemberPreview[] party,
            float startX,
            float stepX,
            float portraitY,
            float portraitWidth,
            float portraitHeight,
            float levelY,
            float levelHeight,
            int levelFontSize)
        {
            var result = new List<NativeSavePortraitSlot>(party.Length);
            int count = Math.Min(5, party.Length);
            for (int i = 0; i < count; i++)
            {
                SaveManager.SavedPartyMemberPreview member = party[i];
                float x = startX + i * stepX;
                string brightPath = GetSavePortraitArtPath(member.ActorId, selected: true);
                string darkPath = GetSavePortraitArtPath(member.ActorId, selected: false);
                Sprite bright = _nativeView.Art?.Get(brightPath);
                Sprite dark = _nativeView.Art?.Get(darkPath) ?? bright;

                if (dark != null)
                {
                    RectTransform portraitRect = _nativeView.Rect(
                        $"PartyPortrait_{member.ActorId}",
                        new Rect(x, portraitY, portraitWidth, portraitHeight),
                        parent);
                    Image image = portraitRect.gameObject.AddComponent<Image>();
                    image.sprite = dark;
                    image.preserveAspect = true;
                    image.raycastTarget = false;
                    result.Add(new NativeSavePortraitSlot(image, bright ?? dark, dark));
                }

                TextMeshProUGUI levelText = _nativeView.Text(
                    $"PartyLevel_{member.ActorId}",
                    $"Lv.{member.Level}",
                    new Rect(x, levelY, portraitWidth, levelHeight),
                    levelFontSize,
                    NativeSaveCyan,
                    parent);
                levelText.alignment = TextAlignmentOptions.Center;
                levelText.overflowMode = TextOverflowModes.Truncate;
            }

            return result;
        }

        private Button NativeSavePushButton(
            string label,
            Rect bounds,
            Action action,
            string artPrefix,
            bool active,
            bool enabled,
            string hoverArtPath,
            string activeArtPath,
            string disabledArtPath = null)
        {
            string normalPath = active ? activeArtPath : artPrefix + "0.tga";
            return NativeSaveSpriteButton(
                label,
                bounds,
                action,
                normalPath,
                hoverPath: hoverArtPath,
                pressedPath: activeArtPath,
                disabledPath: disabledArtPath,
                enabled: enabled);
        }

        private Button NativeSaveSpriteButton(
            string label,
            Rect bounds,
            Action action,
            string normalPath,
            string hoverPath,
            string pressedPath,
            string disabledPath,
            bool enabled)
        {
            Button button = NativeButton(label, bounds, action, normalPath, enabled);
            Sprite normal = _nativeView.Art?.Get(normalPath);
            if (normal == null)
            {
                return button;
            }

            Sprite hover = _nativeView.Art?.Get(hoverPath) ?? normal;
            Sprite pressed = _nativeView.Art?.Get(pressedPath) ?? hover;
            Sprite disabled = !string.IsNullOrEmpty(disabledPath) ? _nativeView.Art?.Get(disabledPath) : null;

            Image image = button.targetGraphic as Image;
            if (image != null)
            {
                image.sprite = normal;
                image.color = !enabled && disabled == null ? NativeSaveDisabledTint : Color.white;
            }

            button.transition = Selectable.Transition.SpriteSwap;
            button.spriteState = new SpriteState
            {
                highlightedSprite = hover,
                selectedSprite = hover,
                pressedSprite = pressed,
                disabledSprite = disabled ?? normal,
            };
            return button;
        }

        private static string GetUnreadableSlotStatusText(SaveManager.SaveSlotCardData card)
        {
            if (!card.Revision.Occupied)
            {
                return "空存档位";
            }

            return card.Revision.CanVerify
                ? "存档损坏或版本不兼容（已保护）"
                : "存档无法核对（已保护）";
        }

        private readonly struct NativeSavePortraitSlot
        {
            internal readonly Image Image;
            internal readonly Sprite Bright;
            internal readonly Sprite Dark;

            internal NativeSavePortraitSlot(Image image, Sprite bright, Sprite dark)
            {
                Image = image;
                Bright = bright;
                Dark = dark;
            }
        }

        private sealed class NativeSaveRowHighlight : MonoBehaviour,
            IPointerEnterHandler,
            IPointerExitHandler,
            ISelectHandler,
            IDeselectHandler
        {
            private NativeSavePortraitSlot[] _portraits = Array.Empty<NativeSavePortraitSlot>();
            private Action _onSelected;
            private bool _hovered;
            private bool _selected;

            internal void Configure(NativeSavePortraitSlot[] portraits, Action onSelected)
            {
                _portraits = portraits ?? Array.Empty<NativeSavePortraitSlot>();
                _onSelected = onSelected;
                ApplyState();
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                _hovered = true;
                ApplyState();
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _hovered = false;
                ApplyState();
            }

            public void OnSelect(BaseEventData eventData)
            {
                _selected = true;
                _onSelected?.Invoke();
                ApplyState();
            }

            public void OnDeselect(BaseEventData eventData)
            {
                _selected = false;
                ApplyState();
            }

            private void ApplyState()
            {
                bool lit = _hovered || _selected;
                for (int i = 0; i < _portraits.Length; i++)
                {
                    NativeSavePortraitSlot slot = _portraits[i];
                    if (slot.Image != null)
                    {
                        slot.Image.sprite = lit ? slot.Bright : slot.Dark;
                    }
                }
            }
        }
    }
}
