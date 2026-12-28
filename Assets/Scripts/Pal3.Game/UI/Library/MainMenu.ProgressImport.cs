// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using Engine.Logging;
    using State;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        internal void ShowOriginalUnlockRecordPicker() => ShowOriginalProgressPicker(OriginalDocumentKind.Unlocks);

        private void ShowOriginalProgressPicker(OriginalDocumentKind kind)
        {
            if (!IsOpen || FileBrowserIsBusy() || _gallery?.VideoActive == true)
                return;
            Action back = Gallery.ShowVideos;
#if PAL3A
            if (kind == OriginalDocumentKind.Completion)
                back = ReturnFromCompletionImport;
#endif
            if (_openOriginalDocuments == null)
                ShowOriginalProgressSandboxPicker(kind, back);
            else
                ShowOriginalImportSources(kind, () => ShowOriginalProgressSandboxPicker(kind, back), back);
        }

        private void ShowOriginalProgressSandboxPicker(OriginalDocumentKind kind, Action back)
        {
            if (_releaseDocumentPicker != null || _gallery?.VideoActive == true)
                return;
            bool completion = kind == OriginalDocumentKind.Completion;
            BrowseDocuments(completion ? "导入通关存档" : "导入解锁记录",
                kind, false, back, paths =>
            {
                Action<bool> release = null;
                bool OwnsMenu() => ReferenceEquals(_releaseDocumentPicker, release) && IsOpen;
                release = fromBack =>
                {
                    if (!ReferenceEquals(_releaseDocumentPicker, release))
                        return;
                    RestoreImportFocus();
                    if (fromBack && IsOpen)
                        back();
                };
                _releaseDocumentPicker = release;
                string path = paths[0];
                var read = StartOriginalProgressRead(() =>
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    return SaveSlotStore.ReadBounded((buffer, count) => stream.Read(buffer, 0, count),
                        completion ? SaveSlotStore.MaximumFileBytes : OriginalUnlockRecords.MaximumBytes);
                });
                ShowOriginalImportLoadingDialog(
                    completion ? "导入通关存档" : "导入解锁记录",
                    completion ? "正在读取通关存档……" : "正在读取原版解锁记录……",
                    () => release(true));
                Pal3.Instance.StartCoroutine(FinishOriginalProgressRead(read, OwnsMenu, release, kind));
            });
        }

        private void RestoreImportFocus()
        {
            _documentCancelFrame = UnityEngine.Time.frameCount;
            _releaseDocumentPicker = null;
            if (!IsOpen)
                return;
            _menuInteractive = true;
            _eventSystem.firstSelectedGameObject = null;
            _eventSystem.SetSelectedGameObject(null);
        }

        private static Task<(byte[] Data, Exception Error)> StartOriginalProgressRead(Func<byte[]> read) =>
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

        private IEnumerator FinishOriginalProgressRead(Task<(byte[] Data, Exception Error)> read,
            Func<bool> ownsMenu, Action<bool> release, OriginalDocumentKind kind)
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
                if (kind == OriginalDocumentKind.Completion)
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
                message = kind == OriginalDocumentKind.Completion ? "导入失败，请选择外传 .arc 或 .save 通关存档。原有记录已保留。"
                    : "导入失败，请选择当前作品的原版解锁记录。原有记录已保留。";
            }
            release(false);
            if (!IsOpen)
                yield break;
#if PAL3A
            if (kind == OriginalDocumentKind.Completion)
            {
                if (completion != null)
                    ShowOriginalCompletionConfirmation(completion);
                else
                    ReturnFromCompletionImport();
            }
            else
#endif
                Gallery.ShowVideos();
            if (!string.IsNullOrEmpty(message))
                Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
        }
    }
}
