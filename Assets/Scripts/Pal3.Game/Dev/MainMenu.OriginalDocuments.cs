// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using Engine.Logging;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private Func<OriginalDocumentKind, IOriginalDocumentRequest> _openOriginalDocuments = OriginalDocumentPicker.CreateFactory();
        private Action _cancelOriginalDocuments;
        private Button _originalDocumentCancelButton;

        private bool CanPickOriginalSave()
        {
            if (!IsOpen || !CheckLoadLocation() || FileBrowserIsBusy())
                return false;
            return true;
        }

        private bool FileBrowserIsBusy() => SimpleFileBrowser.FileBrowser.IsOpen || _releaseOriginalSaveReadMenu != null;

        private void ShowOriginalImportSources(OriginalDocumentKind kind, Action sandbox, Action back)
        {
            string title = kind switch
            {
                OriginalDocumentKind.Save => "导入原版存档",
                OriginalDocumentKind.Unlocks => "导入解锁记录",
                OriginalDocumentKind.Completion => "导入通关存档",
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
            NativeBegin(NativeMenuPage.Dialog, title, back, navigation: false);
            NativePanel(new Rect(165, 155, 470, 290));
            string selectionHint = kind == OriginalDocumentKind.Save
                ? "可选择一个 .arc 或文件夹（包含子文件夹），重复存档会跳过。"
                : kind == OriginalDocumentKind.Completion ? "请选择外传通关存档 pal3a98.arc。" : "请选择原版 .reg 或 registry.txt。";
            NativeDialogBody($"选择文件来源。\n“文件 App”可浏览 iCloud Drive 和其他文件提供方；“游戏目录”可浏览已拷入游戏的文件。\n{selectionHint}\n读取过程中可点“返回”取消。",
                new Rect(195, 180, 410, 135), 21);
            var external = NativeButton("文件 App", new Rect(205, 335, 170, 42),
                () => Pal3.Instance.StartCoroutine(PickOriginalExternalDocuments(kind)));
            NativeButton("游戏目录", new Rect(425, 335, 170, 42), sandbox);
            _originalDocumentCancelButton = NativeButton("返回", new Rect(315, 392, 170, 36), back);
            // The picker can close while its provider/reader is still busy.
            // Leave a real touch/controller escape from that wait rather than
            // disabling every control in the source page's parent group.
            _originalDocumentCancelButton.gameObject.AddComponent<CanvasGroup>();
            NativeComplete(external);
        }

        private IEnumerator PickOriginalExternalDocuments(OriginalDocumentKind kind)
        {
            if (FileBrowserIsBusy() || !IsOpen || _openOriginalDocuments == null ||
                kind == OriginalDocumentKind.Save && !CanPickOriginalSave())
                yield break;
#if PAL3
            if (kind == OriginalDocumentKind.Completion)
                yield break;
#endif
            OriginalDocumentSession session = null;
            Button cancelButton = _originalDocumentCancelButton;
            CanvasGroup cancelGroup = cancelButton != null ? cancelButton.GetComponent<CanvasGroup>() : null;
            int generation = _saveManager.OriginalImportGeneration;
            Action<bool> release = null;
            bool OwnsMenu() => ReferenceEquals(_releaseOriginalSaveReadMenu, release) && IsOpen &&
                generation == _saveManager.OriginalImportGeneration;
            release = _ =>
            {
                if (!ReferenceEquals(_releaseOriginalSaveReadMenu, release))
                    return;
                _releaseOriginalSaveReadMenu = null;
                _cancelOriginalDocuments = null;
                session?.Dispose();
                if (cancelGroup != null)
                    cancelGroup.ignoreParentGroups = false;
                if (!IsOpen)
                    return;
                _mainMenuCanvasGroup.interactable = true;
                SelectFirstButtonForEventSystem();
            };
            _releaseOriginalSaveReadMenu = release;
            _cancelOriginalDocuments = () => release(false);
            if (cancelGroup != null)
                cancelGroup.ignoreParentGroups = true;
            _mainMenuCanvasGroup.interactable = false;
            _eventSystem.SetSelectedGameObject(cancelButton != null ? cancelButton.gameObject : null);
            try
            {
                IOriginalDocumentRequest request = _openOriginalDocuments(kind);
                if (!OwnsMenu())
                {
                    request?.Dispose();
                    yield break;
                }
                if (request == null)
                {
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("无法打开系统文件选择器，可改从游戏目录选择。"));
                    yield break;
                }
                session = new OriginalDocumentSession(request, kind);
                OriginalDocumentSelection selected;
                do
                {
                    if (!OwnsMenu())
                        yield break;
                    selected = session.Poll();
                    if (selected.Status == OriginalDocumentStatus.Pending)
                        yield return null;
                }
                while (selected.Status == OriginalDocumentStatus.Pending);
                if (!OwnsMenu() || selected.Status == OriginalDocumentStatus.Cancelled)
                    yield break;
                if (selected.Status != OriginalDocumentStatus.Selected)
                {
                    EngineLogger.LogWarning($"Unable to read selected iOS documents: {selected.Error}");
                    Pal3.Instance.Execute(new UIDisplayNoteCommand($"读取失败：{selected.Error ?? "无法读取所选文件，请重试。"}"));
                    yield break;
                }

                Task<OriginalDocumentBytes> read = session.StartRead();
                if (kind == OriginalDocumentKind.Save)
                {
                    yield return new WaitUntil(() => read.IsCompleted || !OwnsMenu());
                    if (!OwnsMenu())
                        yield break;
                    OriginalDocumentBytes bytes = read.Result;
                    if (bytes.Error != null)
                        EngineLogger.LogWarning($"Unable to read original document: {bytes.Error.GetBaseException().Message}");
                    if (bytes.Error != null)
                        Pal3.Instance.Execute(new UIDisplayNoteCommand($"读取失败：{bytes.Error.GetBaseException().Message}"));
                    else if (bytes.Archives != null)
                    {
                        var result = _saveManager.ImportOriginalFolder(bytes.Archives, generation);
                        release(false);
#if PAL3
                        ShowNativeSaveSlots(NativeSaveMode.Load);
#elif PAL3A
                        ShowNativeSaveSlots(_nativeCurrentSaveMode);
#endif
                        NativeMessage("导入存档", result.Message, () => ShowNativeSaveSlots(NativeSaveMode.Load));
                    }
                    else if (!_saveManager.TryImportOriginalDocumentBytes(bytes.Data, bytes.Screenshot, generation, HideMenu))
                        ReportOriginalDocumentFailure(kind);
                }
                else
                {
                    OriginalProgressKind progressKind = OriginalProgressKind.Unlocks;
#if PAL3A
                    if (kind == OriginalDocumentKind.Completion)
                        progressKind = OriginalProgressKind.Completion;
#endif
                    yield return FinishOriginalProgressRead(ProjectOriginalDocumentRead(read), OwnsMenu, release, progressKind);
                }
            }
            finally
            {
                if (ReferenceEquals(_releaseOriginalSaveReadMenu, release))
                    release(false);
                session?.Dispose();
            }
        }

        private IEnumerator ReadOriginalSandboxFolder(string path, Action restore)
        {
            int generation = _saveManager.OriginalImportGeneration;
            Task<OriginalDocumentBytes> read = Task.Run(() => OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { path }));
            Action<bool> lease = null;
            bool cancelled = false;
            NativeBegin(NativeMenuPage.Dialog, "导入存档", () => lease?.Invoke(true), navigation: false);
            NativePanel(new Rect(165, 155, 470, 290));
            NativeDialogBody("正在读取存档文件夹……", new Rect(195, 190, 410, 110), 21);
            var back = NativeButton("返回", new Rect(315, 345, 170, 42), () => lease?.Invoke(true));
            NativeComplete(back);
            lease = fromBack =>
            {
                if (!ReferenceEquals(_releaseOriginalSaveReadMenu, lease))
                    return;
                cancelled = true;
                _releaseOriginalSaveReadMenu = null;
                _cancelOriginalDocuments = null;
                restore();
                if (fromBack && IsOpen)
                    ShowNativeSaveSlots(NativeSaveMode.Load);
            };
            _releaseOriginalSaveReadMenu = lease;
            _cancelOriginalDocuments = () => lease(false);
            yield return new WaitUntil(() => read.IsCompleted || cancelled);
            if (cancelled || !IsOpen || generation != _saveManager.OriginalImportGeneration)
            {
                lease(false);
                yield break;
            }
            _releaseOriginalSaveReadMenu = null;
            _cancelOriginalDocuments = null;
            restore();
            OriginalDocumentBytes bytes = read.Result;
            string message = bytes.Error != null ? $"读取失败：{bytes.Error.GetBaseException().Message}"
                : _saveManager.ImportOriginalFolder(bytes.Archives, generation).Message;
            NativeMessage("导入存档", message, () => ShowNativeSaveSlots(NativeSaveMode.Load));
        }

        private static async Task<(byte[] Data, Exception Error)> ProjectOriginalDocumentRead(Task<OriginalDocumentBytes> read)
        {
            OriginalDocumentBytes bytes = await read.ConfigureAwait(false);
            return (bytes.Data, bytes.Error);
        }

        private static void ReportOriginalDocumentFailure(OriginalDocumentKind kind) =>
            Pal3.Instance.Execute(new UIDisplayNoteCommand(kind switch
            {
                OriginalDocumentKind.Save => "读取失败，请选择当前作品的原版 .arc 存档，可同时选择配套 JPG。",
                OriginalDocumentKind.Completion => "导入失败，请选择外传原版通关存档。原有记录已保留。",
                _ => "导入失败，请选择当前作品的原版解锁记录。原有记录已保留。",
            }));
    }
}
