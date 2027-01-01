// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using State;
    using UI.Toolkit;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private const string SystemArt = @"ui\gamemainui\system\";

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

        private int _deleteSlotSelection = 1;
        private (int Filter, int Slot) _deleteReturn;

        internal static string GetSavePortraitArtPath(int actorId)
        {
            if (actorId is < 0 or > 4)
            {
                return null;
            }

#if PAL3
            return $"{SystemArt}{Pal3SavePortraitPrefixes[actorId]}.tga";
#elif PAL3A
            return $"{SystemArt}{actorId + 1}zc.tga";
#endif
        }

        internal static string FormatSlotConfirmSummary(SaveManager.SaveSlotCardData card, bool traditional = false)
        {
            string T(string zh, string tw) => traditional ? tw : zh;

            string title = SaveSlotStore.IsAutoSaveSlot(card.Slot)
                ? T("自动存档", "自動存檔")
                : T("存档位 ", "存檔位 ") + card.Slot.ToString("00");
            if (!card.Readable)
            {
                string state = !card.Revision.Occupied
                    ? T("空存档位", "空存檔位")
                    : !card.Revision.CanVerify
                        ? T("无法核对（已保护）", "無法核對（已保護）")
                        : T("损坏或版本不兼容（已保护）", "損壞或版本不兼容（已保護）");
                return $"{title} · {state}";
            }

            string level = card.LeaderLevel is { } value ? $" · Lv.{value}" : string.Empty;
            string backup = card.RecoveredBackup ? T(" · 备份恢复", " · 備份恢復") : string.Empty;
            string money = card.Money.ToString("N0", CultureInfo.InvariantCulture);
            string date = card.Modified.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
            return $"{title} · {card.Location}{level}\n{T("金钱", "金錢")} {money} · {date}{backup}";
        }

        private async void ShowDeleteSlots()
        {
            string title = T("删除存档", "刪除存檔");

            void Back()
            {
                OpenSaves(UI.Saves.SavePage.Manage, filter: _deleteReturn.Filter, initialSlot: _deleteReturn.Slot);
                _saves.FocusAction(UI.Saves.SaveAction.Delete);
            }

            var owner = LibraryLoading(title, T("正在核对手动存档…", "正在核對手動存檔…"), Back);
            int[] slots;
            try
            {
                slots = await _saveManager.ListDeletableSlotsAsync();
            }
            catch (Exception error)
            {
                if (OwnsLibraryPage(owner))
                    LibraryMessage(title, error.Message, Back);
                return;
            }
            if (!OwnsLibraryPage(owner))
                return;
            // Slots are ordered by number. After deletion keep the next row, or the last one.
            int index = Array.FindIndex(slots, slot => slot >= _deleteSlotSelection);
            var page = new LibraryPage(title, Back)
            {
                Index = index >= 0 ? index : Math.Max(0, slots.Length - 1),
                Status = T("手动存档   ·   按编号排列", "手動存檔   ·   按編號排列"),
                Description = T("暂无可删除的手动存档。", "暫無可刪除的手動存檔。")
            };
            ShowSlotLibrary(page, slots, false, (entry, card) =>
            {
                if (!card.Readable || card.CompletionSave || !card.Revision.CanVerify)
                    return;
                entry.Danger = true;
                entry.Verb = T("删除…", "刪除…");
                entry.Detail += T("\n删除后无法恢复，请核对存档编号与时间。", "\n刪除後無法恢復，請核對存檔編號與時間。");
                entry.Open = () => ConfirmDelete(card);
            });
        }

        private void ConfirmDelete(SaveManager.SaveSlotCardData card)
        {
            _deleteSlotSelection = card.Slot;
            var revision = card.Revision.ForSelection(card.RecoveredBackup);
            PlayUiFeedbackSfx(SfxPopup);
            LibraryConfirm(T("删除存档", "刪除存檔"), FormatSlotConfirmSummary(card, UseTraditionalChinese),
                () => DeleteSlot(card.Slot, revision), ShowDeleteSlots, destructiveCaption: T("确认删除", "確認刪除"));
        }

#if PAL3A
        private void ShowCompletionSlot(bool inherit)
        {
            bool completion = !inherit;
            if (completion && !_completionSaveActive)
            {
                ShowSystem();
                return;
            }
            string title = completion ? T("通关存档", "通關存檔") : T("继承通关进度", "繼承通關進度");
            Action back = completion ? CloseCompletionSaveToSystem : ShowTitle;
            var page = new LibraryPage(title, back) { Status = T("通关专用   ·   98", "通關專用   ·   98") };
            int[] slots = { SaveManager.CompletionSaveSlotIndex };
            if (inherit)
            {
                page.Tool(T("导入通关档", "導入通關檔"), () => ShowOriginalCompletionPicker(fromInheritance: true));
                page.Tool(T("不继承", "不繼承"), () => LibraryConfirm(T("不继承", "不繼承"), T("不继承任何进度，开始新的故事？", "不繼承任何進度，開始新的故事？"),
                    () => BeginNewGame(null), () => ShowCompletionSlot(inherit: true)));
            }
            else
                page.Tool(T("结束保存", "結束保存"), ConfirmCompletionExit);
            ShowSlotLibrary(page, slots, inherit, (entry, card) =>
            {
                bool enabled = inherit
                    ? card.Readable && card.CompletionSave
                    : _saveManager.CanSaveCompletion && card.Slot == SaveManager.CompletionSaveSlotIndex &&
                        card.Revision.CanVerify && (!card.Revision.Occupied || card.Readable);
                if (!enabled)
                    return;
                entry.Verb = completion ? T("保存通关档", "保存通關檔") : T("继承进度", "繼承進度");
                entry.Detail += completion ? T("\n通关存档仅用于新故事继承。", "\n通關存檔僅用於新故事繼承。") : T("\n继承部分道具、金钱与记录。", "\n繼承部分道具、金錢與記錄。");
                entry.Open = inherit ? () => ConfirmInheritedSlot(card) : () => SelectCompletionSlot(card);
            });
        }

        private void SelectCompletionSlot(SaveManager.SaveSlotCardData card)
        {
            // Confirm against the exact primary or backup the player saw.
            var revision = card.Revision.ForSelection(card.RecoveredBackup);
            if (revision.Occupied)
            {
                var verified = _saveManager.GetSlotCardData(card.Slot);
                if (!revision.Matches(verified.Revision) || !verified.Readable ||
                    verified.RecoveredBackup != card.RecoveredBackup || verified.CompletionSave != card.CompletionSave)
                {
                    ShowCompletionSlot(inherit: false);
                    Pal3.Instance.Execute(new UIDisplayNoteCommand(T("存档位已变化，请重新选择", "存檔位已變化，請重新選擇")));
                    return;
                }
            }
            ConfirmCompletionSlot(card);
        }
#endif

        private void DeleteSlot(int slot, SaveSlotStore.SlotRevision revision)
        {
            if (_saveManager.TryDeleteSlot(slot, revision, out SaveSlotStore.DeleteOutcome outcome))
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand(T("存档已删除", "存檔已刪除")));
                ShowDeleteSlots();
                return;
            }

            if (outcome == SaveSlotStore.DeleteOutcome.SlotChanged)
            {
                SaveManager.SaveSlotCardData latest = _saveManager.GetSlotCardData(slot);
                if (latest.Readable && !latest.CompletionSave && latest.Revision.CanVerify)
                {
                    Pal3.Instance.Execute(new UIDisplayNoteCommand(T("存档位已变化，请重新确认", "存檔位已變化，請重新確認")));
                    ConfirmDelete(latest);
                    return;
                }

                string changedMessage = latest.CompletionSave
                    ? T("通关档供新游戏继承，无法删除", "通關檔供新遊戲繼承，無法刪除")
                    : !latest.Revision.Occupied
                    ? T("存档位已为空", "存檔位已為空")
                    : !latest.Revision.CanVerify
                        ? T("无法核对存档，删除失败", "無法核對存檔，刪除失敗")
                        : T("存档已损坏或版本不兼容，无法删除", "存檔已損壞或版本不兼容，無法刪除");
                Pal3.Instance.Execute(new UIDisplayNoteCommand(changedMessage));
                ShowDeleteSlots();
                return;
            }

            string message = outcome switch
            {
                SaveSlotStore.DeleteOutcome.NotOccupied => T("存档位为空", "存檔位為空"),
                SaveSlotStore.DeleteOutcome.Unverifiable => T("无法核对存档，删除失败", "無法核對存檔，刪除失敗"),
                SaveSlotStore.DeleteOutcome.ProtectedCorrupt => T("存档已损坏，无法删除", "存檔已損壞，無法刪除"),
                SaveSlotStore.DeleteOutcome.ProtectedNewerVersion => T("高版本存档受保护，无法删除", "高版本存檔受保護，無法刪除"),
#if PAL3A
                SaveSlotStore.DeleteOutcome.ProtectedCompletion => T("通关档供新游戏继承，无法删除", "通關檔供新遊戲繼承，無法刪除"),
#endif
                _ => T("存档删除失败", "存檔刪除失敗"),
            };
            Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
            ShowDeleteSlots();
        }

        private async void ShowSlotLibrary(LibraryPage page, int[] slots, bool inheritance,
            Action<LibraryPage.Entry, SaveManager.SaveSlotCardData> bind)
        {
            page.PreviewFirst = true;
            string loading = T("读取中…", "讀取中…");
            foreach (int slot in slots)
                page.Add(SaveSlotStore.IsAutoSaveSlot(slot) ? T("自动存档", "自動存檔") : T("存档 ", "存檔 ") + slot.ToString("00"), loading, null, loading);
            Texture2D preview = null;
            Texture ReplacePreview(Texture2D next)
            {
                if (preview != null)
                    UnityEngine.Object.Destroy(preview);
                return preview = next;
            }
            // An empty or still-loading row won't call Picture to retire the previous texture.
            page.Selected += _ => ReplacePreview(null);
            var cancellation = new CancellationTokenSource();
            page.Release = () =>
            {
                cancellation.Cancel();
                cancellation.Dispose();
                ReplacePreview(null);
            };
            ShowLibrary(page);
            var token = cancellation.Token;
            // Queue nearby slots first. SaveManager limits concurrent reads across all pages.
            var order = Enumerable.Range(0, slots.Length).OrderBy(i => Math.Abs(i - page.Index));
            await Task.WhenAll(order.Select(LoadSlotAsync));

            async Task LoadSlotAsync(int i)
            {
                int slot = slots[i];
                SaveSlotStore.ListPreview result;
                try
                {
                    result = await _saveManager.ReadListCardAsync(slot, token, inheritance);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception error)
                {
                    Debug.LogWarning(error.Message);
                    result = SaveSlotStore.UnavailableListPreview;
                }
                if (token.IsCancellationRequested)
                    return;
                var card = _saveManager.ResolveListCard(slot, result, inheritance);
                var entry = page.Rows[i];
                entry.Value = card.Readable ? card.Location : card.Revision.Occupied ? T("已保护", "已保護") : "空位";
                entry.Detail = FormatSlotConfirmSummary(card, UseTraditionalChinese);
                if (card.Readable && card.Screenshot?.Length > 0)
                {
                    entry.Crop = true;
                    entry.Picture = () => ReplacePreview(SaveScreenshot.Decode(card.Screenshot));
                    if (!string.IsNullOrEmpty(card.PreviewKey))
                    {
                        entry.DisplayPicture = async () =>
                        {
                            var current = preview;
                            try
                            {
                                var bytes = await _saveManager.ReadDisplayPreviewAsync(card, token);
                                if (token.IsCancellationRequested || !ReferenceEquals(current, preview) || bytes == null)
                                    return null;
                                var full = SaveScreenshot.Decode(bytes, true);
                                return full == null ? null : ReplacePreview(full);
                            }
                            catch (OperationCanceledException) when (token.IsCancellationRequested)
                            {
                                return null;
                            }
                        };
                    }
                }
                bind(entry, card);
                _library.RefreshRow(i);
            }
        }
    }
}
