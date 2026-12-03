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
#if !UNITY_EDITOR && UNITY_ANDROID
            Pal3.Instance.StartCoroutine(PickOriginalProgressOnAndroid(kind));
#else
            Action<bool> release = null;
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
                RestoreOriginalUnlockImportFocus();
            };
            _releaseOriginalSaveReadMenu = release;
            bool completion = IsCompletionImport(kind);
            FileBrowser.SetFilters(true, completion ? new FileBrowser.Filter("外传通关存档", ".arc")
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
                    Pal3.Instance.StartCoroutine(FinishOriginalProgressRead(read, OwnsMenu, release, kind));
                }, () => release(false), FileBrowser.PickMode.Files, allowMultiSelection: false,
                title: completion ? "选择外传通关档 pal3a98.arc" : "选择原版 .reg 或 registry.txt", loadButtonText: "导入"))
            {
                release(false);
                return;
            }
            FileBrowser.FocusFileList("Tab / 肩键切换控件", filenameCompletionExtension: completion ? ".arc" : ".reg");
#endif
        }

        private void RestoreOriginalUnlockImportFocus()
        {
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
                    completion = _saveManager.ParseOriginalCompletion(data);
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
                message = IsCompletionImport(kind) ? "导入失败，请选择外传原版通关存档。原有记录已保留。"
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

#if !UNITY_EDITOR && UNITY_ANDROID
        private IEnumerator PickOriginalProgressOnAndroid(OriginalProgressKind kind)
        {
            using var picker = OpenAndroidOriginalSavePicker();
            Action<bool> release = null;
            bool OwnsMenu() => ReferenceEquals(_releaseOriginalSaveReadMenu, release) && IsOpen;
            release = fromBack =>
            {
                if (!ReferenceEquals(_releaseOriginalSaveReadMenu, release))
                    return;
                if (picker != null && !picker.Call<bool>("tryCancelPendingLaunch") &&
                    fromBack && !picker.Call<bool>("isComplete"))
                    return;
                RestoreOriginalUnlockImportFocus();
            };
            _releaseOriginalSaveReadMenu = release;
            try
            {
                if (picker == null)
                {
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("无法打开系统文件选择器"));
                    yield break;
                }
                while (OwnsMenu() && !picker.Call<bool>("isComplete"))
                    yield return null;
                if (!OwnsMenu())
                    yield break;
                if (picker.Call<bool>("hasFailed"))
                {
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("无法读取所选文件"));
                    yield break;
                }
                string[] uris = picker.Call<string[]>("getSelectedUris");
                if (uris is not { Length: 1 })
                {
                    if (uris is { Length: > 1 })
                        Pal3.Instance.Execute(new UIDisplayNoteCommand(IsCompletionImport(kind)
                            ? "请选择一个原版通关存档" : "请选择一个原版解锁记录文件"));
                    yield break;
                }
                AndroidJavaObject resolver = null;
                try
                {
                    using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                    resolver = activity?.Call<AndroidJavaObject>("getContentResolver");
                }
                catch (AndroidJavaException exception)
                {
                    EngineLogger.LogWarning($"Unable to access unlock document: {exception.Message}");
                }
                if (resolver == null)
                {
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("无法读取所选文件"));
                    yield break;
                }
                // Transfer the resolver to an immediately scheduled worker. It
                // remains owned there even if the menu/coroutine is canceled.
                var read = StartOriginalUnlockRead(() =>
                {
                    bool attached = AndroidJNI.AttachCurrentThread() == 0;
                    try
                    {
                        using var ownedResolver = resolver;
                        if (!attached)
                            throw new IOException("Unable to attach the Android unlock reader.");
                        return SaveManager.ReadOriginalSafDocument(ownedResolver, uris[0],
                            IsCompletionImport(kind) ? SaveSlotStore.MaximumFileBytes : OriginalUnlockRecords.MaximumBytes);
                    }
                    finally
                    {
                        if (attached)
                            AndroidJNI.DetachCurrentThread();
                    }
                });
                yield return FinishOriginalProgressRead(read, OwnsMenu, release, kind);
            }
            finally
            {
                if (OwnsMenu())
                    release(false);
            }
        }
#endif
    }
}
