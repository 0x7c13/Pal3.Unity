// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using State;
    using TMPro;
    using UI;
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
            Auto,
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
        private static readonly string[] Pal3SavePortraitPrefixes =
        {
            "jt",
            "xj",
            "lk",
            "zx",
            "cq",
        };
#elif PAL3A
        private Rect NativeSaveSettingsRect => new(HasNativeToolbarSession && !_settingsSaveBrowser ? 516 : 434, 24, 74, 28);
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

        internal static int[] GetManualSaveSlots(int group)
        {
            int clamped = Math.Clamp(group, 0, SaveGroupCount - 1);
            int start = Math.Max(1, clamped * SaveSlotsPerGroup);
            int end = Math.Min(SaveSlotStore.ManualSlotCount, (clamped + 1) * SaveSlotsPerGroup - 1);
            return Enumerable.Range(start, end - start + 1).ToArray();
        }

        internal static string FormatNativeSlotConfirmSummary(SaveManager.SaveSlotCardData card)
        {
            string title = SaveSlotStore.IsAutoSaveSlot(card.Slot)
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
            if (!UseClassicTitle && mode is NativeSaveMode.Load or NativeSaveMode.Auto or NativeSaveMode.Save)
            {
                OpenSaves(mode == NativeSaveMode.Save ? UI.Saves.SavePage.Save : UI.Saves.SavePage.Load,
                    automatic: mode == NativeSaveMode.Auto);
                return;
            }
            BuildNativeSaveSlots(mode, null);
        }

        private void BuildNativeSaveSlots(NativeSaveMode mode, SaveSlotStore.ListPreview? recent)
        {
            bool findRecent = mode == NativeSaveMode.Load && _isInInitView && _nativePage == NativeMenuPage.Title;
            bool canSaveMode = !_isInInitView && _saveManager.CanSave();
#if PAL3A
            bool completion = mode == NativeSaveMode.Completion && _completionSaveActive;
            bool inherit = mode == NativeSaveMode.Inherit;
            _inheritanceLoadButton = null;
            _inheritanceCard = default;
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
                NativeSaveMode.Load or NativeSaveMode.Auto => NativeMenuPage.Load,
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
                NativeSaveMode.Auto => "自动存档",
                _ => "删除进度",
            };

            Action back = NativeSystemBack;
#if PAL3A
            if (!UseClassicTitle && mode == NativeSaveMode.Delete)
                back = () => OpenSaves(UI.Saves.SavePage.Manage);
            if (completion)
                back = CloseCompletionSaveToSystem;
            if (inherit)
                back = () => BeginNativeNewGame(null);
#endif
            bool showBack = _isInInitView || !HasNativeToolbarSession || _settingsSaveBrowser;
            NativeBegin(page, title, back, navigation: !showBack);
#if PAL3
            _nativeView.SystemPageRequested = direction =>
                {
                    if (direction > 0)
                    {
                        PlayNativeUiFeedbackSfx(NativeSfxPage);
                        ShowNativeSaveSlots(NativeSaveMode.Load);
                    }
                    else if (!_isInInitView && _saveManager.CanUseNativeSaveShortcut())
                    {
                        PlayNativeUiFeedbackSfx(NativeSfxPage);
                        ShowNativeSaveSlots(NativeSaveMode.Save);
                    }
                };
#endif
            bool canSaveButton = !_isInInitView && _saveManager.CanSave();
            if (_isInInitView)
            {
                NativeTitleBackground();
            }
            int firstPanelChild = _nativeView.Content.childCount;

#if PAL3
            _nativeView.Picture(SystemArt + "TopBar.tga", new Rect(40, 23, 584, 18));
            _nativeView.Picture(SystemArt + "BottomBar.tga", new Rect(40, 500, 583, 35));
            Button saveButton = NativeSavePushButton(
                "存储进度",
                new Rect(146, 5, 119, 32),
                SelectSaveMode(NativeSaveMode.Save),
                SystemArt + "Save",
                active: mode == NativeSaveMode.Save,
                enabled: canSaveButton,
                hoverArtPath: SystemArt + "Saveon.tga",
                activeArtPath: SystemArt + "Save1.tga");
            if (!_isInInitView && !canSaveButton)
            {
                BindNativeDisabledSound(saveButton);
            }

            NativeSavePushButton(
                "读取进度",
                new Rect(398, 5, 119, 32),
                SelectSaveMode(NativeSaveMode.Load),
                SystemArt + "Load",
                active: mode == NativeSaveMode.Load,
                enabled: true,
                hoverArtPath: SystemArt + "Loadon.tga",
                activeArtPath: SystemArt + "Load1.tga");

            NativeButton("自动存档", new Rect(277, 7, 108, 28), SelectSaveMode(NativeSaveMode.Auto),
                enabled: mode != NativeSaveMode.Auto);
            DrawNativeSaveGroupNavigation(mode, 504);
            Rect listBounds = new(12, 40, 633, 460);
            const float rowWidth = 609f;
            const float rowHeight = 92f;
#elif PAL3A
            _nativeView.Picture(SystemArt + "topbar.tga", new Rect(6, 2, 586, 19));
            DrawNativeSaveGroupNavigation(mode, 24);

            _nativeView.Picture(SystemArt + "bc.tga", new Rect(632, 55, 5, 445));
            _nativeView.Picture(SystemArt + "bottombar.tga", new Rect(6, 500, 632, 28));

            NativeSavePushButton(
                "储存进度",
                new Rect(completion || inherit ? 62 : 24, 500, 116, 32),
                SelectSaveMode(NativeSaveMode.Save),
                SystemArt + "save",
                active: mode == NativeSaveMode.Save,
                enabled: canSaveButton && !completion && !inherit,
                hoverArtPath: SystemArt + "save1.tga",
                activeArtPath: SystemArt + "save2.tga",
                disabledArtPath: SystemArt + "save3.tga");
            Button inheritanceLoad = NativeSavePushButton(
                "读取进度",
                new Rect(completion || inherit ? 258 : 174, 500, 116, 32),
                inherit ? LoadSelectedInheritance : SelectSaveMode(NativeSaveMode.Load),
                SystemArt + "load",
                active: mode == NativeSaveMode.Load || inherit,
                enabled: !completion && (!inherit || CanLoadSelectedInheritance()),
                hoverArtPath: SystemArt + "load1.tga",
                activeArtPath: SystemArt + "load2.tga",
                disabledArtPath: SystemArt + "load3.tga");
            if (inherit)
            {
                // Match the pending slot rows. Loading may finish between
                // the pointer update and LateUpdate, after a click was queued.
                _inheritanceLoadButton = inheritanceLoad;
                inheritanceLoad.enabled = false;
                inheritanceLoad.image.overrideSprite = inheritanceLoad.spriteState.disabledSprite;
            }
            NativeSavePushButton(
                "删除进度",
                new Rect(completion || inherit ? 454 : 484, 500, 116, 32),
                SelectSaveMode(NativeSaveMode.Delete),
                SystemArt + "scjd",
                active: mode == NativeSaveMode.Delete,
                enabled: !completion && !inherit,
                hoverArtPath: SystemArt + "scjd1.tga",
                activeArtPath: SystemArt + "scjd2.tga",
                disabledArtPath: SystemArt + "scjd3.tga");

            if (!completion && !inherit)
                NativeButton("自动存档", new Rect(330, 502, 112, 28), SelectSaveMode(NativeSaveMode.Auto),
                    enabled: mode != NativeSaveMode.Auto);

            Rect listBounds = new(6, 55, 621, 445);
            const float rowWidth = 597f;
            const float rowHeight = 89f;
#endif

            int[] slots = mode == NativeSaveMode.Auto ? SaveSlotStore.AutoSaveSlots : GetManualSaveSlots(_nativeSaveGroup);
            ScrollRect list = _nativeView.Scroll("Save slots", listBounds, slots.Length * rowHeight);
            var saveList = (NativeMenuScrollRect)list;
            saveList.RowStep = rowHeight;
            saveList.ArrowStepped = moved => PlayNativeUiFeedbackSfx(moved ? NativeSfxPage : NativeSfxError);
            var rows = new Button[slots.Length];
            var actions = new Action[slots.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                int index = i;
                int slot = slots[i];
                Button row = NativeButton(string.Empty, new Rect(0, i * rowHeight, rowWidth, rowHeight),
                    () => actions[index]?.Invoke(), GetSaveRowArtPrefix(), parent: list.content);
                row.name = mode == NativeSaveMode.Auto ? $"SaveSlot_Auto_{i + 1}" : $"SaveSlot_{slot:00}";
                // A pointer press on a pending row must not turn into a click when its data arrives.
                row.enabled = false;
                row.interactable = false;
                rows[i] = row;
#if PAL3A
                if (inherit)
                    row.gameObject.AddComponent<InheritanceRowSelection>().SelectedByKeyboard = () => UpdateInheritanceSelection(slot);
#endif
            }

            Action returnToPage = () => ShowNativeSaveSlots(mode);
            if (!_isInInitView)
            {
                Action exit = null;
#if PAL3A
                if (completion)
                    exit = ConfirmCompletionExit;
#endif
                NativeSystemControls(returnToPage, exit);
            }
#if PAL3
            // Keep the visible actions together at the right end of BottomBar.tga.
            float right = 610f;
            Rect TakeFooterButton(float width)
            {
                var bounds = new Rect(right - width, 504, width, 26);
                right = bounds.xMin - 8f;
                return bounds;
            }

            Rect backBounds = showBack ? TakeFooterButton(76) : default;
            Rect settingsBounds = !_settingsSaveBrowser ? TakeFooterButton(76) : default;
            if (mode == NativeSaveMode.Load)
                NativeButton("导入存档", TakeFooterButton(122), NativeClick(ShowOriginalSavePicker));

            if (!_settingsSaveBrowser)
                NativeButton("设置", settingsBounds, NativeClick(() => ShowSettingsFromSavePage(returnToPage)));

            if (showBack)
                NativeButton("返回", backBounds, NativeClick(back));
#elif PAL3A
            if (!_isInInitView && !_settingsSaveBrowser)
                NativeButton("设置", NativeSaveSettingsRect, NativeClick(() => ShowSettingsFromSavePage(returnToPage)));

            if (mode == NativeSaveMode.Load)
            {
                NativeButton("导入存档", new Rect(318, 24, 108, 28), NativeClick(ShowOriginalSavePicker));
            }

            if (_isInInitView && (mode == NativeSaveMode.Load || inherit))
            {
                NativeButton("导入通关档", new Rect(434, 24, 108, 28), NativeClick(ShowOriginalCompletionPicker));
            }

            if (inherit || completion || showBack)
                NativeButton(inherit ? "不继承" : "返回", new Rect(_isInInitView ? 550 : 516, 24, 74, 28), NativeClick(back));
#endif
            if (_isInInitView)
                CenterNativeSavePanel(firstPanelChild);
            // With disabled placeholders the first active button is an unrelated action
            // (e.g. Previous group). Do not route a second Submit to it during loading.
            _nativeView.DeferInitialSelection = true;
            NativeComplete();
            Pal3.Instance.StartCoroutine(FillSaveRows(mode, canSaveMode, list, slots, rows, actions, findRecent, recent));
#if PAL3A
            if (inherit)
                EnableInheritanceSpace();
#endif
        }

        private IEnumerator FillSaveRows(NativeSaveMode mode, bool canSaveMode, ScrollRect list, int[] slots,
            Button[] rows, Action[] actions, bool findRecent, SaveSlotStore.ListPreview? recent)
        {
            Transform page = _nativeView.Content;
            var move = _eventSystem.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>()?.move?.action;
            MoveDirection previousMove = ReadDirection();
            float showPendingAt = Time.realtimeSinceStartup + .1f;
            var pending = new TextMeshProUGUI[rows.Length];
            float initialScroll = 0f;

            MoveDirection ReadDirection()
            {
                Vector2 input = move?.ReadValue<Vector2>() ?? Vector2.zero;
                if (input.sqrMagnitude <= 0.25f)
                    return MoveDirection.None;

                // Match InputSystemUIInputModule: diagonals with equal axes move vertically.
                if (Mathf.Abs(input.x) > Mathf.Abs(input.y))
                    return input.x > 0 ? MoveDirection.Right : MoveDirection.Left;
                return input.y > 0 ? MoveDirection.Up : MoveDirection.Down;
            }

            bool CanApplyResults()
            {
                if (Time.realtimeSinceStartup >= showPendingAt)
                {
                    showPendingAt = float.PositiveInfinity;
                    for (int i = 0; i < rows.Length; i++)
                    {
                        if (!rows[i].enabled)
                        {
                            string label = mode == NativeSaveMode.Auto ? "自动" : $"{slots[i]:00}";
                            pending[i] = _nativeView.Text("Pending", $"{label}  读取中…",
                                new Rect(96, 27, 360, 34), 15, NativeSaveSubtle, rows[i].transform);
                        }
                    }
                }

                MoveDirection currentMove = ReadDirection();
                bool navigated = currentMove != MoveDirection.None && currentMove != previousMove;
                previousMove = currentMove;

                if (!_mainMenuCanvasGroup.interactable)
                    return false;
                if (_nativeView.DeferInitialSelection && (_eventSystem.currentSelectedGameObject != null ||
                    Mathf.Abs(list.content.anchoredPosition.y - initialScroll) >= 0.5f || navigated))
                {
                    _nativeView.DeferInitialSelection = false;
                    _nativeView.RefreshNavigation();
                }
                return true;
            }

            if (findRecent)
            {
                var lookup = _saveManager.MostRecentSlotAsync(list.destroyCancellationToken);
                do
                {
                    yield return null;
                    if (page == null || _nativeView?.Content != page || !IsOpen || lookup.IsCanceled)
                        yield break;
                } while (!CanApplyResults() || !lookup.IsCompleted);

                if (lookup.IsFaulted)
                    Debug.LogException(lookup.Exception);
                else if (_nativeView.DeferInitialSelection)
                {
                    (_nativeSelectedSaveSlot, recent) = lookup.Result;
                    if (SaveSlotStore.IsAutoSaveSlot(_nativeSelectedSaveSlot))
                    {
                        BuildNativeSaveSlots(NativeSaveMode.Auto, recent);
                        yield break;
                    }
                    int group = lookup.Result.Slot / SaveSlotsPerGroup;
                    if (group != _nativeSaveGroup)
                    {
                        _nativeSaveGroup = group;
                        BuildNativeSaveSlots(mode, recent);
                        yield break;
                    }
                }
            }

            int selected = Array.IndexOf(slots, _nativeSelectedSaveSlot);
            const int visible = 5;
            int start = Math.Max(0, selected - visible + 1);
            float rowHeight = ((RectTransform)rows[0].transform).sizeDelta.y;
            if (_nativeView.DeferInitialSelection)
            {
                initialScroll = start * rowHeight;
                list.content.anchoredPosition = new Vector2(0, initialScroll);
            }

            // Prioritize the preferred card, then the visible window. Only immutable data crosses threads.
            var order = new int[slots.Length];
            for (int i = 0; i < slots.Length; i++)
                order[i] = (start + i) % slots.Length;
            if (selected > start)
                (order[0], order[selected - start]) = (selected, start);

            bool InheritanceOnly(int slot)
            {
#if PAL3A
                return mode == NativeSaveMode.Inherit && slot == SaveManager.CompletionSaveSlotIndex;
#elif PAL3
                return false;
#endif
            }

            // A broken primary can be newer than the backup actually shown.
            // Bind the five automatic rows together once their previews are resolved.
            var history = mode == NativeSaveMode.Auto ? new List<SaveManager.SaveSlotCardData>() : null;
            var cancellation = list.destroyCancellationToken;
            for (int offset = 0; offset < slots.Length; offset += visible)
            {
                var batch = new Task<SaveSlotStore.ListPreview>[Math.Min(visible, slots.Length - offset)];
                for (int i = 0; i < batch.Length; i++)
                {
                    int slot = slots[order[offset + i]];
                    batch[i] = recent.HasValue && order[offset + i] == selected
                        ? Task.FromResult(recent.Value)
                        : _saveManager.ReadListCardAsync(slot, cancellation, InheritanceOnly(slot));
                }

                int next = 0;
                while (next < batch.Length)
                {
                    yield return null;
                    if (page == null || _nativeView?.Content != page)
                        yield break;
                    if (!CanApplyResults() || !batch[next].IsCompleted)
                        continue;

                    Button preferred = null;
                    while (next < batch.Length && batch[next].IsCompleted)
                    {
                        int index = order[offset + next];
                        var work = batch[next++];
                        if (work.IsCanceled)
                            yield break;
                        int slot = slots[index];
                        if (work.IsFaulted)
                            Debug.LogException(work.Exception);
                        var result = work.IsFaulted ? SaveSlotStore.UnavailableListPreview : work.Result;
                        var card = _saveManager.ResolveListCard(slot, result, InheritanceOnly(slot));
                        if (history != null)
                            history.Add(card);
                        else
                            BindRow(index, card);
                    }

                    if (history?.Count == slots.Length)
                    {
                        int rowIndex = 0;
                        foreach (var card in history.OrderByDescending(item => item.Modified.ToUniversalTime()))
                            BindRow(rowIndex++, card);
                    }

                    void BindRow(int index, SaveManager.SaveSlotCardData card)
                    {
#if PAL3A
                        if (mode == NativeSaveMode.Inherit && card.Slot == SaveManager.CompletionSaveSlotIndex)
                        {
                            _inheritanceCard = card;
                            _inheritanceLoadButton.interactable = CanLoadSelectedInheritance();
                            _inheritanceLoadButton.enabled = true;
                        }
#endif
                        Button row = rows[index];
                        bool enabled = IsSaveRowEnabled(mode, canSaveMode, card);
                        if (pending[index] != null)
                            pending[index].gameObject.SetActive(false);
                        row.interactable = enabled;
                        row.enabled = true;
                        if (enabled)
                        {
                            actions[index] = BuildSlotRowAction(mode, card);
                            if (preferred == null || card.Slot == _nativeSelectedSaveSlot)
                                preferred = row;
                        }

                        NativeSaveMode rowMode = mode;
#if PAL3A
                        if (mode == NativeSaveMode.Completion)
                            rowMode = NativeSaveMode.Save;
#endif
                        PopulateNativeSaveRow(row, rowMode, card, enabled);
                    }

                    if (_nativeView.DeferInitialSelection && (preferred != null || offset + next == slots.Length))
                    {
                        _nativeView.DeferInitialSelection = false;
                        _nativeView.Complete(preferred);
                    }
                    else
                    {
                        _nativeView.RefreshNavigation();
                    }
                }
            }
            _nativeView.ReleasePreviousImages();
        }

        private static bool IsSaveRowEnabled(NativeSaveMode mode, bool canSaveMode, SaveManager.SaveSlotCardData card)
        {
            int slot = card.Slot;
            return mode switch
            {
                NativeSaveMode.Save => canSaveMode && SaveManager.IsManualSaveSlot(slot) &&
                    card.Revision.CanVerify && (!card.Revision.Occupied || card.Readable),
#if PAL3A
                NativeSaveMode.Completion => canSaveMode && slot == SaveManager.CompletionSaveSlotIndex &&
                    card.Revision.CanVerify && (!card.Revision.Occupied || card.Readable),
                NativeSaveMode.Inherit => card.Readable,
#endif
                NativeSaveMode.Load or NativeSaveMode.Auto => card.Readable && !card.CompletionSave,
                NativeSaveMode.Delete => card.Readable && !card.CompletionSave && card.Revision.CanVerify,
                _ => false,
            };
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
            if (mode == NativeSaveMode.Auto)
            {
                var bounds = new Rect(52, y, 252, 26);
                SettingsFill("Auto save background", bounds, new Color32(12, 37, 58, 195));
                _nativeView.Text("Auto save history",
                    $"保留最近 {SaveSlotStore.AutoSaveSlots.Length} 次 · 至少间隔 {SaveManager.AutoSaveIntervalMinutes} 分钟",
                    bounds, 16, NativeLight).alignment = TextAlignmentOptions.Center;
                return;
            }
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
            NativeButton("上一组", new Rect(12, y, 76, 28),
                () => ChangeNativeSaveGroup(mode, _nativeSaveGroup - 1), enabled: _nativeSaveGroup > 0);
            NativeButton($"存档 {first:00}–{last:00}", new Rect(96, y, 130, 28),
                () => ShowNativeSaveGroupPicker(mode));
            NativeButton("下一组", new Rect(234, y, 76, 28),
                () => ChangeNativeSaveGroup(mode, _nativeSaveGroup + 1), enabled: _nativeSaveGroup < SaveGroupCount - 1);
#endif
        }

        private void ChangeNativeSaveGroup(NativeSaveMode mode, int group)
        {
            PlayNativeUiFeedbackSfx(NativeSfxPage);
            _nativeSaveGroup = Math.Clamp(group, 0, SaveGroupCount - 1);
            ShowNativeSaveSlots(mode);
        }

        private void ShowNativeSaveGroupPicker(NativeSaveMode mode)
        {
            PlayNativeUiFeedbackSfx(NativeSfxPopup);
            Action back = () => ShowNativeSaveSlots(mode);
            NativeBegin(NativeMenuPage.Dialog, "选择存档分组", back, navigation: false);
            NativePanel(new Rect(90, 94, 620, 414));
            _nativeView.Text("Save group title", "选择存档分组", new Rect(128, 116, 544, 36), 24, NativeLight);
            // The last slot number includes the reserved completion slot in PAL3A.
            int manualSlots = Enumerable.Range(1, SaveSlotStore.ManualSlotCount).Count(SaveManager.IsManualSaveSlot);
            string slotInfo = $"{manualSlots} 个手动存档位";
#if PAL3A
            slotInfo += $" · {SaveManager.CompletionSaveSlotIndex} 号为通关档";
#endif
            _nativeView.Text("Save group count", slotInfo, new Rect(128, 156, 544, 24), 16, NativeLight);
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
            NativeButton("返回", new Rect(310, 440, 180, 40), NativeClick(back));
            NativeComplete(preferred);
        }

        private Action BuildSlotRowAction(NativeSaveMode mode, SaveManager.SaveSlotCardData card)
        {
            int slot = card.Slot;
            // Bind the confirmation to the displayed primary/backup. The operation performs
            // full validation once, against the exact bytes it will use.
            SaveSlotStore.SlotRevision revision = card.Revision.ForSelection(card.RecoveredBackup);
            return () =>
            {
                _nativeSelectedSaveSlot = slot;
#if PAL3A
                if (slot == SaveManager.CompletionSaveSlotIndex && mode != NativeSaveMode.Inherit && revision.Occupied)
                {
                    var verified = _saveManager.GetSlotCardData(slot);
                    if (!revision.Matches(verified.Revision) || !verified.Readable ||
                        verified.RecoveredBackup != card.RecoveredBackup || verified.CompletionSave != card.CompletionSave)
                    {
                        ShowNativeSaveSlots(mode);
                        Pal3.Instance.Execute(new UIDisplayNoteCommand("存档位已变化，请重新选择"));
                        return;
                    }
                }
#endif
                string confirmSummary = FormatNativeSlotConfirmSummary(card);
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
                    case NativeSaveMode.Auto:
                    case NativeSaveMode.Load:
                        if (_isInInitView)
                        {
                            LoadSlot(slot, revision);
                        }
                        else
                        {
                            PlayNativeUiFeedbackSfx(NativeSfxPopup);
                            NativeConfirm(
                                confirmSummary,
                                "读取此存档",
                                () => ShowNativeSaveSlots(mode),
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
                            PlayNativeUiFeedbackSfx(NativeSfxPopup);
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
                            PlayNativeUiFeedbackSfx(NativeSfxPopup);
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
            bool isAuto = SaveSlotStore.IsAutoSaveSlot(card.Slot);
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
                isAuto ? 12 : 14,
                enabled ? NativeLight : NativeSaveMuted,
                parent);
            numberText.alignment = TextAlignmentOptions.Center;
            numberText.overflowMode = TextOverflowModes.Overflow;
            numberText.enableAutoSizing = true;
            numberText.fontSizeMin = 11.5f;
            numberText.fontSizeMax = isAuto ? 12.5f : 15f;
            numberText.margin = Vector4.zero;
            numberText.raycastTarget = false;
            if (isAuto)
            {
                numberText.lineSpacing = -12f;
            }
            else
            {
                numberText.textWrappingMode = TextWrappingModes.NoWrap;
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
            locationText.textWrappingMode = TextWrappingModes.NoWrap;
            locationText.enableAutoSizing = true;
            locationText.fontSizeMin = 14f;
            locationText.fontSizeMax = 16f;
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
                isAuto ? 13 : 14,
                enabled ? NativeLight : NativeSaveMuted,
                parent);
            numberText.alignment = TextAlignmentOptions.Center;
            numberText.overflowMode = TextOverflowModes.Overflow;
            numberText.enableAutoSizing = true;
            numberText.fontSizeMin = 11.5f;
            numberText.fontSizeMax = isAuto ? 14f : 15f;
            numberText.margin = Vector4.zero;
            numberText.raycastTarget = false;
            if (isAuto)
            {
                numberText.lineSpacing = -4f;
            }
            else
            {
                numberText.textWrappingMode = TextWrappingModes.NoWrap;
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

            void UpdatePortraits(bool lit)
            {
                foreach (NativeSavePortraitSlot slot in portraits)
                {
                    if (slot.Image != null)
                        slot.Image.sprite = lit ? slot.Bright : slot.Dark;
                }
            }

            int slotIndex = card.Slot;
            Action selected = portraits.Count > 0 ? () => _nativeSelectedSaveSlot = slotIndex : null;
#if PAL3A
            if (mode == NativeSaveMode.Inherit)
                selected = null;
#endif
            MenuHighlight.Attach(button, _nativeView.Highlights, UpdatePortraits, selected);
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

        private Action SelectSaveMode(NativeSaveMode mode) =>
            NativeClick(() => ShowNativeSaveSlots(mode), NativeSfxPage);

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
                hoverPath: active ? activeArtPath : hoverArtPath,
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
    }
}
