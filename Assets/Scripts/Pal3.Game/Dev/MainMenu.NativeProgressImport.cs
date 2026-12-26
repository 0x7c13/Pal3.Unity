// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using Engine.Logging;
    using SimpleFileBrowser;
    using State;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private enum OriginalProgressKind
        {
            Unlocks,
#if PAL3A
            Completion,
#endif
        }

        private void ShowOriginalUnlockRecordPicker() => ShowOriginalProgressPicker(OriginalProgressKind.Unlocks);

        private static bool IsCompletionImport(OriginalProgressKind kind)
        {
#if PAL3A
            return kind == OriginalProgressKind.Completion;
#elif PAL3
            return false;
#endif
        }

        private void ShowOriginalProgressPicker(OriginalProgressKind kind)
        {
            if (_openOriginalDocuments == null)
            {
                ShowOriginalProgressSandboxPicker(kind);
                return;
            }
            if (!IsOpen || FileBrowserIsBusy() || _nativeGalleryVideoActive)
                return;
            OriginalDocumentKind documents = IsCompletionImport(kind)
                ? OriginalDocumentKind.Completion : OriginalDocumentKind.Unlocks;
            Action back = () => ShowNativeGalleryVideos();
#if PAL3A
            if (IsCompletionImport(kind))
                back = ReturnFromCompletionImport;
#endif
            ShowOriginalImportSources(documents, () => ShowOriginalProgressSandboxPicker(kind), back);
        }

        private void ShowOriginalProgressSandboxPicker(OriginalProgressKind kind)
        {
            if (FileBrowser.IsOpen || _releaseOriginalSaveReadMenu != null || _nativeGalleryVideoActive)
                return;
            _mainMenuCanvasGroup.interactable = false;
            _eventSystem.SetSelectedGameObject(null);
            Action<bool> release = null;
            bool reading = false;
            bool OwnsMenu() => ReferenceEquals(_releaseOriginalSaveReadMenu, release) && IsOpen;
            release = fromBack =>
            {
                if (!ReferenceEquals(_releaseOriginalSaveReadMenu, release))
                    return;
                if (FileBrowser.IsOpen)
                {
                    if (fromBack && FileBrowser.TryDismissNavigationPopup())
                        return;
                    FileBrowser.HideDialog(invokeCancelCallback: false);
                }

                bool returnFromLoading = fromBack && reading;
                reading = false;
                _cancelOriginalDocuments = null;
                RestoreOriginalUnlockImportFocus();
                if (returnFromLoading && IsOpen)
                {
#if PAL3A
                    if (IsCompletionImport(kind))
                    {
                        ReturnFromCompletionImport();
                    }
                    else
#endif
                    {
                        ShowNativeGalleryVideos();
                    }
                }
            };
            _releaseOriginalSaveReadMenu = release;
            bool completion = IsCompletionImport(kind);
            FileBrowser.SetFilters(true, completion ? new FileBrowser.Filter("外传通关存档", ".arc", ".save")
                : new FileBrowser.Filter("原版解锁记录", ".reg", ".txt"));
            if (!FileBrowser.ShowLoadDialog(paths =>
                {
                    if (!OwnsMenu())
                        return;
                    if (paths is not { Length: 1 })
                    {
                        release(false);
                        return;
                    }
                    string path = paths[0];
                    var read = StartOriginalUnlockRead(() =>
                    {
                        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        return SaveSlotStore.ReadBounded((buffer, count) => stream.Read(buffer, 0, count),
                            completion ? SaveSlotStore.MaximumFileBytes : OriginalUnlockRecords.MaximumBytes);
                    });
                    reading = true;
                    ShowOriginalImportLoadingDialog(
                        completion ? "导入通关存档" : "导入解锁记录",
                        completion ? "正在读取通关存档……" : "正在读取原版解锁记录……",
                        () => release(true));
                    _cancelOriginalDocuments = () => release(false);
                    Pal3.Instance.StartCoroutine(FinishOriginalProgressRead(read, OwnsMenu, release, kind));
                }, () => release(false), FileBrowser.PickMode.Files, allowMultiSelection: false,
                title: completion ? "选择外传通关档 .arc 或 .save" : "选择原版 .reg 或 registry.txt", loadButtonText: "导入"))
            {
                release(false);
                return;
            }
            FileBrowser.FocusFileList("Tab / 肩键切换控件", filenameCompletionExtension: completion ? ".arc" : ".reg");
        }

        private void RestoreOriginalUnlockImportFocus()
        {
            _originalSaveCancelFrame = UnityEngine.Time.frameCount;
            _releaseOriginalSaveReadMenu = null;
            if (!IsOpen)
                return;
            _mainMenuCanvasGroup.interactable = true;
            SelectFirstButtonForEventSystem();
        }

        private static Task<(byte[] Data, Exception Error)> StartOriginalUnlockRead(Func<byte[]> read) =>
            Task.Run(() =>
            {
                try
                {
                    return (read(), (Exception)null);
                }
                catch (Exception exception)
                {
                    return ((byte[])null, exception);
                }
            });

        private IEnumerator FinishOriginalUnlockRead(Task<(byte[] Data, Exception Error)> read,
            Func<bool> ownsMenu, Action<bool> release) =>
            FinishOriginalProgressRead(read, ownsMenu, release, OriginalProgressKind.Unlocks);

        private IEnumerator FinishOriginalProgressRead(Task<(byte[] Data, Exception Error)> read,
            Func<bool> ownsMenu, Action<bool> release, OriginalProgressKind kind)
        {
            yield return new WaitUntil(() => read.IsCompleted || !ownsMenu());
            if (!ownsMenu())
                yield break;
            (byte[] data, Exception error) = read.Result;
            string message;
#if PAL3A
            OriginalCompletionRecord completion = null;
#endif
            try
            {
                if (error != null)
                    throw new IOException("Unable to read original unlock records.", error);
#if PAL3A
                if (IsCompletionImport(kind))
                {
                    completion = _saveManager.ParseImportedCompletion(data);
                    message = string.Empty;
                }
                else
#endif
                {
                    var records = OriginalUnlockRecords.Read(data);
                    var result = _gameSettings.Progress.ImportOriginal(records);
#if PAL3
                    message = $"记录已合并：新增{result.Movies}个过场、{result.MiniGames}个小游戏解锁。";
#elif PAL3A
                    message = $"记录已合并：新增{result.Movies}个过场解锁。";
                    if (records.GhostLevel.HasValue)
                        message += $" 已恢复捉鬼起始档：第{_gameSettings.Progress.GhostStartingLevel + 1}档。";
#endif
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException or UnityException or PlayerPrefsException)
            {
                EngineLogger.LogWarning($"Unable to import original unlock records: {exception.GetBaseException().Message}");
                message = IsCompletionImport(kind) ? "导入失败，请选择外传 .arc 或 .save 通关存档。原有记录已保留。"
                    : "导入失败，请选择当前作品的原版解锁记录。原有记录已保留。";
            }
            release(false);
            if (!IsOpen)
                yield break;
#if PAL3A
            if (IsCompletionImport(kind))
            {
                if (completion != null)
                    ShowOriginalCompletionConfirmation(completion);
                else
                    ReturnFromCompletionImport();
            }
            else
#endif
                ShowNativeGalleryVideos();
            if (!string.IsNullOrEmpty(message))
                Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
        }
    }
}
