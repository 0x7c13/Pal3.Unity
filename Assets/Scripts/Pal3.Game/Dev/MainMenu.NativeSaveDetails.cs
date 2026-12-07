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
#if PAL3A
            Completion,
            Inherit,
#endif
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
        // Original SystemUI.cpp:107-115 leaves BottomBar.tga (40,500,583,35) open across y=504..530 (h=26),
        // letting modern pagination and utility controls sit cleanly below all 5 full native save rows (y=40..500).
        private static readonly Rect NativeSaveSettingsRect = new(450, 504, 76, 26);

        private static readonly string[] Pal3SavePortraitPrefixes =
        {
            "jt",
            "xj",
            "lk",
            "zx",
            "cq",
        };
#elif PAL3A
        private static readonly Rect NativeSaveSettingsRect = new(432, 452, 90, 28);
#endif

        private int _nativeSaveGroup;
        private int _nativeSelectedSaveSlot = 1;
#if PAL3A
        private NativeSaveMode _nativeCurrentSaveMode;
#endif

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
#if PAL3A
            bool completion = mode == NativeSaveMode.Completion && _completionSaveActive;
            bool inherit = mode == NativeSaveMode.Inherit;
            _inheritanceLoadButton = null;
            if (mode == NativeSaveMode.Completion && !completion)
            {
                ShowNativeSystem();
                return;
            }
            if (completion)
                canSaveMode = _saveManager.CanSaveCompletion;
#endif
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

#if PAL3A
            _nativeCurrentSaveMode = mode;
#endif
            NativeMenuPage page = mode switch
            {
                NativeSaveMode.Save => NativeMenuPage.Save,
#if PAL3A
                NativeSaveMode.Completion => NativeMenuPage.Save,
                NativeSaveMode.Inherit => NativeMenuPage.Load,
#endif
                NativeSaveMode.Load => NativeMenuPage.Load,
                _ => NativeMenuPage.System,
            };
            string title = mode switch
            {
                NativeSaveMode.Save => "存储进度",
#if PAL3A
                NativeSaveMode.Completion => "通关存档",
                NativeSaveMode.Inherit => "继承通关进度",
#endif
                NativeSaveMode.Load => "读取进度",
                _ => "删除进度",
            };

            Action back = NativeSystemBack;
#if PAL3A
            if (completion)
                back = CloseCompletionSaveToSystem;
            if (inherit)
                back = () => BeginNativeNewGame(null);
#endif
            NativeBegin(page, title, back, navigation: !_isInInitView && HasNativeToolbarSession);
#if PAL3
            _nativeView.SystemPageRequested = direction =>
                {
                    if (direction > 0)
                        ShowNativeSaveSlots(NativeSaveMode.Load);
                    else if (!_isInInitView && _saveManager.CanUseNativeSaveShortcut())
                    {
                        _saveManager.NativeSaveShortcutEnabled = true;
                        ShowNativeSaveSlots(NativeSaveMode.Save);
                    }
                };
#endif
            bool canSaveButton = !_isInInitView && _saveManager.CanSaveWithoutShortcut();
            if (_isInInitView)
            {
                NativeTitleBackground();
            }
            int firstPanelChild = _nativeView.Content.childCount;

#if PAL3
            _nativeView.Picture(SystemArt + "TopBar.tga", new Rect(40, 23, 584, 18));
            _nativeView.Picture(SystemArt + "BottomBar.tga", new Rect(40, 500, 583, 35));
            NativeSavePushButton(
                "存储进度",
                new Rect(146, 5, 119, 32),
                () => ShowNativeSaveSlots(NativeSaveMode.Save),
                SystemArt + "Save",
                active: mode == NativeSaveMode.Save,
                enabled: canSaveButton,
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

            DrawNativeSaveGroupNavigation(mode, 504);
            Rect listBounds = new(12, 40, 633, 460);
            const float rowWidth = 609f;
            const float rowHeight = 92f;
#elif PAL3A
            _nativeView.Picture(SystemArt + "topbar.tga", new Rect(6, 2, 586, 22));
            DrawNativeSaveGroupNavigation(mode, 32);

            _nativeView.Picture(SystemArt + "bc.tga", new Rect(632, 60, 5, 440));
            _nativeView.Picture(SystemArt + "bottombar.tga", new Rect(6, 500, 632, 28));

            NativeSavePushButton(
                "储存进度",
                new Rect(62, 500, 116, 32),
                () => ShowNativeSaveSlots(NativeSaveMode.Save),
                SystemArt + "save",
                active: mode == NativeSaveMode.Save,
                enabled: canSaveButton && !completion && !inherit,
                hoverArtPath: SystemArt + "save1.tga",
                activeArtPath: SystemArt + "save2.tga",
                disabledArtPath: SystemArt + "save3.tga");
            Button inheritanceLoad = NativeSavePushButton(
                "读取进度",
                new Rect(258, 500, 116, 32),
                () =>
                {
                    if (inherit)
                        LoadSelectedInheritance();
                    else
                        ShowNativeSaveSlots(NativeSaveMode.Load);
                },
                SystemArt + "load",
                active: mode == NativeSaveMode.Load || inherit,
                enabled: !completion && (!inherit || CanLoadSelectedInheritance()),
                hoverArtPath: SystemArt + "load1.tga",
                activeArtPath: SystemArt + "load2.tga",
                disabledArtPath: SystemArt + "load3.tga");
            if (inherit)
                _inheritanceLoadButton = inheritanceLoad;
            NativeSavePushButton(
                "删除进度",
                new Rect(454, 500, 116, 32),
                () => ShowNativeSaveSlots(NativeSaveMode.Delete),
                SystemArt + "scjd",
                active: mode == NativeSaveMode.Delete,
                enabled: !completion && !inherit,
                hoverArtPath: SystemArt + "scjd1.tga",
                activeArtPath: SystemArt + "scjd2.tga",
                disabledArtPath: SystemArt + "scjd3.tga");

            // Calibrated modern PAL3A viewport: 4 unclipped native-height rows above the dedicated utility row.
            Rect listBounds = new(6, 68, 621, 356);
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
                    NativeSaveMode.Save => canSaveMode && SaveManager.IsManualSaveSlot(slot) &&
                        card.Revision.CanVerify && (!card.Revision.Occupied || card.Readable),
#if PAL3A
                    NativeSaveMode.Completion => canSaveMode && slot == SaveManager.CompletionSaveSlotIndex &&
                        card.Revision.CanVerify && (!card.Revision.Occupied || card.Readable),
                    NativeSaveMode.Inherit => card.Readable,
#endif
                    NativeSaveMode.Load => card.Readable && !card.CompletionSave,
                    NativeSaveMode.Delete => card.Readable && !card.CompletionSave && card.Revision.CanVerify,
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
#if PAL3A
                if (inherit)
                    button.gameObject.AddComponent<InheritanceRowSelection>().SelectedByKeyboard = () => UpdateInheritanceSelection(slot);
#endif

                if (enabled)
                {
                    firstEnabled ??= button;
                    if (slot == _nativeSelectedSaveSlot)
                    {
                        preferred = button;
                    }
                }

                NativeSaveMode rowMode = mode;
#if PAL3A
                if (completion)
                    rowMode = NativeSaveMode.Save;
#endif
                PopulateNativeSaveRow(button, rowMode, card, enabled);
            }

            preferred ??= firstEnabled;
            if (preferred != null)
            {
                NativeMenuView.RevealInScroll(list, (RectTransform)preferred.transform);
            }

            if (!_isInInitView)
            {
                Action exit = null;
#if PAL3A
                if (completion)
                    exit = ConfirmCompletionExit;
#endif
                NativeSystemControls(() => ShowNativeSaveSlots(mode), exit);
            }
#if PAL3
            if (mode == NativeSaveMode.Load)
            {
                NativeButton("导入原版存档", new Rect(320, 504, 122, 26), ShowOriginalSavePicker);
            }

            if (_isInInitView)
            {
                NativeButton("设置", NativeSaveSettingsRect, () =>
                {
                    _nativeSettingsReturn = () => ShowNativeSaveSlots(mode);
                    ShowNativeSettings();
                });
            }

            NativeButton("返回", new Rect(534, 504, 76, 26), NativeSystemBack);
#elif PAL3A
            if (mode == NativeSaveMode.Load)
            {
                NativeButton("导入原版", new Rect(12, 452, 108, 28), ShowOriginalSavePicker);
            }

            if (_isInInitView && (mode == NativeSaveMode.Load || inherit))
            {
                NativeButton("导入原版通关档", new Rect(128, 452, 156, 28), ShowOriginalCompletionPicker);
            }

            NativeButton(inherit ? "不继承" : "返回", new Rect(530, 452, 90, 28), back);
#endif
            if (_isInInitView)
                CenterNativeSavePanel(firstPanelChild);
            NativeComplete(preferred);
#if PAL3A
            if (inherit)
                EnableInheritanceSpace();
#endif
        }

        private void CenterNativeSavePanel(int firstChild)
        {
            var content = (RectTransform)_nativeView.Content;
            if (firstChild >= content.childCount)
                return;

            Vector2 minimum = new(float.MaxValue, float.MaxValue);
            Vector2 maximum = new(float.MinValue, float.MinValue);
            var corners = new Vector3[4];
            for (int i = firstChild; i < content.childCount; i++)
            {
                // Use the clipped scroll viewport, not the much taller list of save rows.
                ((RectTransform)content.GetChild(i)).GetWorldCorners(corners);
                foreach (Vector3 corner in corners)
                {
                    Vector2 point = content.InverseTransformPoint(corner);
                    minimum = Vector2.Min(minimum, point);
                    maximum = Vector2.Max(maximum, point);
                }
            }

            Vector2 offset = content.rect.center - (minimum + maximum) * .5f;
            for (int i = firstChild; i < content.childCount; i++)
                ((RectTransform)content.GetChild(i)).anchoredPosition += offset;
        }

        private void DrawNativeSaveGroupNavigation(NativeSaveMode mode, float y)
        {
            _nativeSaveGroup = Math.Clamp(_nativeSaveGroup, 0, SaveGroupCount - 1);
            _nativeView.ActorRequested = delta => ChangeNativeSaveGroup(mode,
                (_nativeSaveGroup + SaveGroupCount + delta) % SaveGroupCount);
            int first = Math.Max(1, _nativeSaveGroup * SaveSlotsPerGroup);
            int last = Math.Min(SaveSlotStore.ManualSlotCount, (_nativeSaveGroup + 1) * SaveSlotsPerGroup - 1);
#if PAL3
            NativeButton("上一组", new Rect(52, y, 66, 26),
                () => ChangeNativeSaveGroup(mode, _nativeSaveGroup - 1), enabled: _nativeSaveGroup > 0);
            NativeButton($"存档 {first:00}–{last:00}", new Rect(124, y, 108, 26),
                () => ShowNativeSaveGroupPicker(mode));
            NativeButton("下一组", new Rect(238, y, 66, 26),
                () => ChangeNativeSaveGroup(mode, _nativeSaveGroup + 1), enabled: _nativeSaveGroup < SaveGroupCount - 1);
#elif PAL3A
            NativeButton("上一组", new Rect(12, y, 96, 28),
                () => ChangeNativeSaveGroup(mode, _nativeSaveGroup - 1), enabled: _nativeSaveGroup > 0);
            NativeButton($"存档 {first:00}–{last:00}", new Rect(116, y, 400, 28),
                () => ShowNativeSaveGroupPicker(mode));
            NativeButton("下一组", new Rect(524, y, 96, 28),
                () => ChangeNativeSaveGroup(mode, _nativeSaveGroup + 1), enabled: _nativeSaveGroup < SaveGroupCount - 1);
#endif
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
#if PAL3A
                    case NativeSaveMode.Completion:
                        ConfirmCompletionSlot(card);
                        break;
                    case NativeSaveMode.Inherit:
                        UpdateInheritanceSelection(slot);
                        break;
#endif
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
                if (latest.Readable && !latest.CompletionSave && latest.Revision.CanVerify)
                {
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("存档位已变化，请重新确认"));
                    NativeConfirm(
                        FormatNativeSlotConfirmSummary(latest),
                        "删除存档",
                        () => ShowNativeSaveSlots(NativeSaveMode.Delete),
                        () => DeleteSlot(slot, latest.Revision));
                    return;
                }

                string changedMessage = latest.CompletionSave
                    ? "通关档供新游戏继承，无法删除"
                    : !latest.Revision.Occupied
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
#if PAL3A
                SaveSlotStore.DeleteOutcome.ProtectedCompletion => "通关档供新游戏继承，无法删除",
#endif
                _ => "存档删除失败",
            };
            Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
            ShowNativeSaveSlots(NativeSaveMode.Delete);
        }

        private void PopulateNativeSaveRow(Button button, NativeSaveMode mode, SaveManager.SaveSlotCardData card, bool enabled)
        {
            Transform parent = button.transform;
            bool isAuto = card.Slot == SaveManager.AutoSaveSlotIndex;
            bool isThreeDigits = !isAuto && card.Slot >= 100;
            string slotLabel = isAuto ? "自\n动" : card.Slot.ToString("00", CultureInfo.InvariantCulture);

#if PAL3
            // PAL3 Note0.tga (609x92, 1:1) vertical slot plaque interior spans x=35..52 (center 43.5), y=32..58 (center 45.0).
            Rect numberRect = isAuto
                ? new Rect(34.5f, 30f, 18f, 30f)
                : new Rect(33.5f, 32f, 20f, 26f);
            TextMeshProUGUI numberText = _nativeView.Text(
                "SlotNumber",
                slotLabel,
                numberRect,
                isAuto ? 12 : isThreeDigits ? 12 : 14,
                enabled ? NativeLight : NativeSaveMuted,
                parent);
            numberText.alignment = TextAlignmentOptions.Center;
            numberText.overflowMode = TextOverflowModes.Overflow;
            numberText.enableAutoSizing = true;
            numberText.fontSizeMin = 11.5f;
            numberText.fontSizeMax = isAuto ? 12.5f : isThreeDigits ? 12.5f : 15f;
            numberText.margin = Vector4.zero;
            numberText.raycastTarget = false;
            if (isAuto)
            {
                numberText.lineSpacing = -12f;
            }
            else
            {
                numberText.textWrappingMode = TextWrappingModes.NoWrap;
                if (isThreeDigits)
                {
                    numberText.characterSpacing = -6f;
                }
            }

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

            NativeSaveScreenshot(card.Screenshot, new Rect(490f, 12f, 93f, 69f), parent);
            List<NativeSavePortraitSlot> portraits = AddSavedPartyPortraits(
                parent,
                card.Party,
                startX: 104f,
                stepX: card.Party.Length > 4 ? 40f : 50f,
                portraitY: 8f,
                portraitWidth: card.Party.Length > 4 ? 38f : 48f,
                portraitHeight: 56f,
                levelY: 66f,
                levelHeight: 20f,
                levelFontSize: card.Party.Length > 4 ? 11 : 12);

            string locationLabel = card.RecoveredBackup ? $"{card.Location} [备份]" : card.Location;
            TextMeshProUGUI locationText = _nativeView.Text(
                "Location",
                locationLabel,
                new Rect(312f, 53f, 166f, 25f),
                16,
                NativeLight,
                parent);
            locationText.alignment = TextAlignmentOptions.MidlineLeft;
            locationText.overflowMode = TextOverflowModes.Truncate;

            TextMeshProUGUI moneyText = _nativeView.Text(
                "Money",
                $"金钱 {card.Money.ToString("N0", CultureInfo.InvariantCulture)}",
                new Rect(312f, 30f, 166f, 22f),
                15,
                NativeSaveCyan,
                parent);
            moneyText.alignment = TextAlignmentOptions.MidlineLeft;
            moneyText.overflowMode = TextOverflowModes.Truncate;

            TextMeshProUGUI dateText = _nativeView.Text(
                "SavedDate",
                card.Modified.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture),
                new Rect(312f, 7f, 166f, 22f),
                14,
                NativeSaveSubtle,
                parent);
            dateText.alignment = TextAlignmentOptions.MidlineLeft;
            dateText.overflowMode = TextOverflowModes.Truncate;
#elif PAL3A
            // PAL3A communal/note0.tga (597x89, 1:1) left vertical slot plaque interior spans x=3..20 (center 11.5), y=15..64 (center 39.5).
            Rect numberRect = isAuto
                ? new Rect(2.5f, 16f, 18f, 47f)
                : new Rect(1.5f, 24f, 20f, 31f);
            TextMeshProUGUI numberText = _nativeView.Text(
                "SlotNumber",
                slotLabel,
                numberRect,
                isAuto ? 13 : isThreeDigits ? 12 : 14,
                enabled ? NativeLight : NativeSaveMuted,
                parent);
            numberText.alignment = TextAlignmentOptions.Center;
            numberText.overflowMode = TextOverflowModes.Overflow;
            numberText.enableAutoSizing = true;
            numberText.fontSizeMin = 11.5f;
            numberText.fontSizeMax = isAuto ? 14f : isThreeDigits ? 12.5f : 15f;
            numberText.margin = Vector4.zero;
            numberText.raycastTarget = false;
            if (isAuto)
            {
                numberText.lineSpacing = -4f;
            }
            else
            {
                numberText.textWrappingMode = TextWrappingModes.NoWrap;
                if (isThreeDigits)
                {
                    numberText.characterSpacing = -6f;
                }
            }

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
                    ? (mode == NativeSaveMode.Save ? (enabled ? "可储存" : "不可储存") : "空")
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

            NativeSaveScreenshot(card.Screenshot, new Rect(488f, 12f, 100f, 66f), parent);
            List<NativeSavePortraitSlot> portraits = AddSavedPartyPortraits(
                parent,
                card.Party,
                startX: 32f,
                stepX: 52f,
                portraitY: 8f,
                portraitWidth: 50f,
                portraitHeight: 54f,
                levelY: 63f,
                levelHeight: 18f,
                levelFontSize: 12);

            TextMeshProUGUI dateText = _nativeView.Text(
                "SavedDate",
                card.Modified.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture),
                new Rect(338f, 7f, 140f, 20f),
                12,
                NativeSaveSubtle,
                parent);
            dateText.alignment = TextAlignmentOptions.MidlineLeft;
            dateText.overflowMode = TextOverflowModes.Truncate;

            TextMeshProUGUI moneyText = _nativeView.Text(
                "Money",
                $"金钱 {card.Money.ToString("N0", CultureInfo.InvariantCulture)}",
                new Rect(338f, 27f, 140f, 20f),
                14,
                NativeSaveCyan,
                parent);
            moneyText.alignment = TextAlignmentOptions.MidlineLeft;
            moneyText.overflowMode = TextOverflowModes.Truncate;

            TextMeshProUGUI locationText = _nativeView.Text(
                "Location",
                card.Location,
                new Rect(338f, 47f, 140f, 20f),
                14,
                NativeLight,
                parent);
            locationText.alignment = TextAlignmentOptions.MidlineLeft;
            locationText.overflowMode = TextOverflowModes.Truncate;

            string modeTag = card.CompletionSave ? "通关继承" : mode == NativeSaveMode.Save && !enabled ? "不可储存" : card.RecoveredBackup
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
                new Rect(338f, 67f, 140f, 17f),
                12,
                card.RecoveredBackup || mode == NativeSaveMode.Delete ? NativeSaveWarning : NativeSaveBadge,
                parent);
            tagText.alignment = TextAlignmentOptions.MidlineLeft;
            tagText.overflowMode = TextOverflowModes.Truncate;
#endif

            if (portraits.Count > 0)
            {
                NativeSaveRowHighlight highlight = button.gameObject.AddComponent<NativeSaveRowHighlight>();
                int slotIndex = card.Slot;
                Action selected = () => _nativeSelectedSaveSlot = slotIndex;
#if PAL3A
                if (mode == NativeSaveMode.Inherit)
                    selected = null;
#endif
                highlight.Configure(portraits.ToArray(), selected);
            }
        }

        private void NativeSaveScreenshot(byte[] bytes, Rect bounds, Transform parent)
        {
            if (_nativeView.Screenshot(bytes, bounds, parent) != null)
                return;
            var text = _nativeView.Text("Missing screenshot", "暂无截图", bounds, 12, NativeSaveSubtle, parent);
            text.alignment = TextAlignmentOptions.Center;
            text.margin = new Vector4(4, 4, 4, 4);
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
