// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using Engine.Logging;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private enum OriginalDocumentUiStyle
        {
            Ios,
            Android,
        }

        private sealed class OriginalImportSourcePage
        {
            private static readonly Color DisabledEntryLabelTint = new(0.42f, 0.42f, 0.42f, 0.85f);

            private readonly Button[] _entryButtons;
            private readonly CanvasGroup[] _entryGroups;
            private readonly TextMeshProUGUI[] _entryLabels;
            private readonly Color[] _entryLabelColors;
            private readonly NativeMenuControl[] _entryControls;

            internal Button CancelButton
            {
                get;
            }

            internal CanvasGroup CancelGroup
            {
                get;
            }

            internal NativeMenuLoadingIndicator LoadingIndicator
            {
                get;
            }

            internal OriginalImportSourcePage(
                Button[] entryButtons,
                Button cancelButton,
                CanvasGroup cancelGroup,
                NativeMenuLoadingIndicator loadingIndicator)
            {
                _entryButtons = entryButtons;
                _entryGroups = new CanvasGroup[entryButtons.Length];
                _entryLabels = new TextMeshProUGUI[entryButtons.Length];
                _entryLabelColors = new Color[entryButtons.Length];
                _entryControls = new NativeMenuControl[entryButtons.Length];

                for (int i = 0; i < entryButtons.Length; i++)
                {
                    Button button = entryButtons[i];
                    if (button == null)
                    {
                        continue;
                    }

                    CanvasGroup group = button.GetComponent<CanvasGroup>();
                    if (group == null)
                    {
                        group = button.gameObject.AddComponent<CanvasGroup>();
                    }
                    _entryGroups[i] = group;
                    TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                    _entryLabels[i] = label;
                    _entryLabelColors[i] = label != null ? label.color : Color.white;
                    _entryControls[i] = button.GetComponent<NativeMenuControl>();
                }

                CancelButton = cancelButton;
                CancelGroup = cancelGroup;
                LoadingIndicator = loadingIndicator;
            }

            internal bool IsAliveIn(Transform content)
            {
                return content != null && CancelButton != null && CancelButton.transform.IsChildOf(content);
            }

            internal void SetBusy(bool busy, string statusMessage = null)
            {
                for (int i = 0; i < _entryButtons.Length; i++)
                {
                    CanvasGroup group = _entryGroups[i];
                    if (group != null)
                    {
                        group.interactable = !busy;
                        group.blocksRaycasts = !busy;
                        group.alpha = busy ? 0.48f : 1f;
                    }

                    TextMeshProUGUI label = _entryLabels[i];
                    if (label != null)
                    {
                        label.color = busy
                            ? Color.Lerp(_entryLabelColors[i], DisabledEntryLabelTint, 0.55f)
                            : _entryLabelColors[i];
                    }

                    if (busy && _entryControls[i] != null && _entryControls[i].FocusVisual != null)
                    {
                        _entryControls[i].FocusVisual.SetActive(false);
                    }
                }

                if (CancelGroup != null)
                {
                    CancelGroup.ignoreParentGroups = busy;
                }

                if (busy && CancelButton != null)
                {
                    CancelButton.navigation = new Navigation
                    {
                        mode = Navigation.Mode.None,
                    };
                }

                if (LoadingIndicator != null)
                {
                    if (busy)
                    {
                        LoadingIndicator.Show(statusMessage);
                    }
                    else
                    {
                        LoadingIndicator.Hide();
                    }
                }
            }

            internal void UpdateStatus(string statusMessage)
            {
                LoadingIndicator?.Show(statusMessage);
            }
        }

        private static readonly Rect OriginalImportPanelRect = new(90, 75, 620, 450);
        private static readonly Rect OriginalImportTitleRect = new(126, 95, 548, 36);
        private static readonly Rect OriginalImportBodyRect = new(126, 141, 548, 200);
        private static readonly Rect OriginalImportLoadingRect = new(126, 350, 548, 36);
        private static readonly Rect OriginalImportLeftButtonRect = new(148, 396, 232, 48);
        private static readonly Rect OriginalImportRightButtonRect = new(420, 396, 232, 48);
        private static readonly Rect OriginalImportCenterButtonRect = new(284, 396, 232, 48);
        private static readonly Rect OriginalImportBackButtonRect = new(284, 460, 232, 44);
        private static readonly Rect OriginalImportLoadingBodyRect = new(126, 141, 548, 160);
        private static readonly Rect OriginalImportLoadingStatusRect = new(126, 344, 548, 40);
        private static readonly Rect OriginalImportLoadingBackRect = new(284, 456, 232, 48);

        private Func<OriginalDocumentKind, IOriginalDocumentRequest> _openOriginalDocuments = OriginalDocumentPicker.CreateFactory();
        private Func<OriginalDocumentKind, string[], OriginalDocumentBytes> _readOriginalDocuments;
        private OriginalDocumentUiStyle _originalDocumentUiStyle =
#if !UNITY_EDITOR && UNITY_ANDROID
            OriginalDocumentUiStyle.Android;
#else
            OriginalDocumentUiStyle.Ios;

#endif
        private Action _cancelOriginalDocuments;
        private Button _originalDocumentCancelButton;
        private OriginalImportSourcePage _originalImportSourcePage;

        private bool CanPickOriginalSave()
        {
            if (!IsOpen || !CheckLoadLocation() || FileBrowserIsBusy())
                return false;
            return true;
        }

        private bool FileBrowserIsBusy() => SimpleFileBrowser.FileBrowser.IsOpen || _releaseOriginalSaveReadMenu != null;

        private void ShowOriginalImportSources(OriginalDocumentKind kind, Action sandbox, Action back) =>
            ShowDocumentSources(kind, sandbox, back, null);

        private void ShowDocumentSources(OriginalDocumentKind kind, Action sandbox, Action back, Action<OriginalDocumentBytes> edit)
        {
            string title = edit != null ? "打开存档副本" : kind switch
            {
                OriginalDocumentKind.Save or OriginalDocumentKind.SaveFolder => "导入存档",
                OriginalDocumentKind.Unlocks => "导入解锁记录",
                OriginalDocumentKind.Completion => "导入通关存档",
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
            NativeBegin(NativeMenuPage.Dialog, title, back, navigation: false);
            NativePanel(OriginalImportPanelRect);
            _nativeView.Text("Dialog title", title, OriginalImportTitleRect, 26, NativeLight);

            Button preferred;
            Button[] entryButtons;
            if (_originalDocumentUiStyle == OriginalDocumentUiStyle.Android)
            {
                if (edit != null)
                {
                    NativeDialogBody("选择本作的一个 .arc 或 .save 存档。不会载入游戏或覆盖原文件。", OriginalImportBodyRect, 21);
                    preferred = NativeButton("选择文件", OriginalImportCenterButtonRect,
                        () => Pal3.Instance.StartCoroutine(PickOriginalExternalDocuments(kind, edit)));
                    entryButtons = new[] { preferred };
                }
                else if (kind is OriginalDocumentKind.Save or OriginalDocumentKind.SaveFolder)
                {
                    NativeDialogBody("可选单个或多个 .arc / .save（可带配套 JPG），或选择存档文件夹（包含子文件夹）。\n重复存档会跳过，槽位不足会提示。\n支持本机与云盘，读取时可返回取消。",
                        OriginalImportBodyRect, 21);
                    preferred = NativeButton("选择文件", OriginalImportLeftButtonRect,
                        () => Pal3.Instance.StartCoroutine(PickOriginalExternalDocuments(OriginalDocumentKind.Save)));
                    Button folderButton = NativeButton("选择文件夹", OriginalImportRightButtonRect,
                        () => Pal3.Instance.StartCoroutine(PickOriginalExternalDocuments(OriginalDocumentKind.SaveFolder)));
                    entryButtons = new[] { preferred, folderButton };
                }
                else
                {
                    string selectionHint = kind == OriginalDocumentKind.Completion
                        ? "请选择外传通关存档 .arc 或 .save。"
                        : "请选择原版 .reg 或 registry.txt。";
                    NativeDialogBody($"选择系统文件。\n支持从本机存储或云盘提供方选择。\n{selectionHint}\n读取过程中可点“返回”取消。",
                        OriginalImportBodyRect, 21);
                    preferred = NativeButton("选择文件", OriginalImportCenterButtonRect,
                        () => Pal3.Instance.StartCoroutine(PickOriginalExternalDocuments(kind)));
                    entryButtons = new[] { preferred };
                }
            }
            else
            {
                string selectionHint = edit != null ? "请选择一个 .arc 或 .save 存档。" : kind is OriginalDocumentKind.Save or OriginalDocumentKind.SaveFolder
                    ? "可选择一个 .arc / .save 或文件夹（包含子文件夹），重复存档会跳过。"
                    : kind == OriginalDocumentKind.Completion ? "请选择外传通关存档 .arc 或 .save。" : "请选择原版 .reg 或 registry.txt。";
                NativeDialogBody($"选择文件来源。\n“文件 App”可浏览 iCloud Drive 和其他文件提供方；“游戏目录”可浏览已拷入游戏的文件。\n{selectionHint}\n读取过程中可点“返回”取消。",
                    OriginalImportBodyRect, 21);
                preferred = NativeButton("文件 App", OriginalImportLeftButtonRect,
                    () => Pal3.Instance.StartCoroutine(PickOriginalExternalDocuments(kind, edit)));
                Button sandboxButton = NativeButton("游戏目录", OriginalImportRightButtonRect, sandbox);
                entryButtons = new[] { preferred, sandboxButton };
            }

            NativeMenuLoadingIndicator loadingIndicator = _nativeView.LoadingIndicator("OriginalImportLoading", OriginalImportLoadingRect);
            _originalDocumentCancelButton = NativeButton("返回", OriginalImportBackButtonRect, back);
            // The picker can close while its provider/reader is still busy.
            // Leave a real touch/controller escape from that wait rather than
            // disabling every control in the source page's parent group.
            CanvasGroup cancelGroup = _originalDocumentCancelButton.gameObject.AddComponent<CanvasGroup>();
            _originalImportSourcePage = new OriginalImportSourcePage(entryButtons, _originalDocumentCancelButton, cancelGroup, loadingIndicator);
            NativeComplete(preferred);
        }

        private void ShowOriginalImportLoadingDialog(string title, string statusMessage, Action cancel)
        {
            NativeBegin(NativeMenuPage.Dialog, title, cancel, navigation: false);
            NativePanel(OriginalImportPanelRect);
            _nativeView.Text("Dialog title", title, OriginalImportTitleRect, 26, NativeLight);
            NativeDialogBody("后台正在读取所选文件，请稍候。\n读取过程中可点“返回”取消。", OriginalImportLoadingBodyRect, 21);
            _nativeView.LoadingIndicator("OriginalImportLoading", OriginalImportLoadingStatusRect, statusMessage);
            _originalDocumentCancelButton = NativeButton("返回", OriginalImportLoadingBackRect, cancel);
            NativeComplete(_originalDocumentCancelButton);
        }

        private static string GetOriginalPendingStatus(OriginalDocumentKind kind) => kind switch
        {
            OriginalDocumentKind.SaveFolder => "正在等待选择或读取存档文件夹……",
            OriginalDocumentKind.Completion => "正在等待选择或读取通关存档……",
            OriginalDocumentKind.Unlocks => "正在等待选择或读取解锁记录……",
            _ => "正在等待选择或读取存档……",
        };

        private static string GetOriginalReadingStatus(OriginalDocumentKind kind) => kind switch
        {
            OriginalDocumentKind.SaveFolder => "正在读取并导入存档文件夹……",
            OriginalDocumentKind.Completion => "正在读取通关存档……",
            OriginalDocumentKind.Unlocks => "正在读取原版解锁记录……",
            _ => "正在读取并导入存档……",
        };

        private IEnumerator PickOriginalExternalDocuments(OriginalDocumentKind kind, Action<OriginalDocumentBytes> edit = null)
        {
            bool isSave = kind is OriginalDocumentKind.Save or OriginalDocumentKind.SaveFolder;
            if (FileBrowserIsBusy() || !IsOpen || _openOriginalDocuments == null ||
                isSave && edit == null && !CanPickOriginalSave())
                yield break;
#if PAL3
            if (kind == OriginalDocumentKind.Completion)
                yield break;
#endif
            OriginalDocumentSession session = null;
            OriginalImportSourcePage sourcePage = _originalImportSourcePage;
            Button cancelButton = sourcePage?.CancelButton ?? _originalDocumentCancelButton;
            CanvasGroup cancelGroup = sourcePage?.CancelGroup ?? (cancelButton != null ? cancelButton.GetComponent<CanvasGroup>() : null);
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
                if (sourcePage != null)
                {
                    sourcePage.SetBusy(false);
                }
                else if (cancelGroup != null)
                {
                    cancelGroup.ignoreParentGroups = false;
                }

                if (!IsOpen)
                    return;
                _mainMenuCanvasGroup.interactable = true;
                if (sourcePage != null && sourcePage.IsAliveIn(_nativeView?.Content))
                {
                    _nativeView.RefreshNavigation();
                }

                SelectFirstButtonForEventSystem();
            };
            _releaseOriginalSaveReadMenu = release;
            _cancelOriginalDocuments = () => release(false);
            if (sourcePage != null)
            {
                sourcePage.SetBusy(true, GetOriginalPendingStatus(kind));
            }
            else if (cancelGroup != null)
            {
                cancelGroup.ignoreParentGroups = true;
            }

            _mainMenuCanvasGroup.interactable = false;
            GameObject cancelObject = cancelButton != null ? cancelButton.gameObject : null;
            _eventSystem.firstSelectedGameObject = cancelObject;
            _eventSystem.SetSelectedGameObject(cancelObject);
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
                    string unavailable = _originalDocumentUiStyle == OriginalDocumentUiStyle.Android
                        ? "无法打开系统文件选择器。"
                        : "无法打开系统文件选择器，可改从游戏目录选择。";
                    Pal3.Instance.Execute(new UIDisplayNoteCommand(unavailable));
                    yield break;
                }
                session = new OriginalDocumentSession(request, kind, _readOriginalDocuments);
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
                    EngineLogger.LogWarning($"Unable to read selected original documents: {selected.Error}");
                    Pal3.Instance.Execute(new UIDisplayNoteCommand($"读取失败：{selected.Error ?? "无法读取所选文件，请重试。"}"));
                    yield break;
                }

                sourcePage?.UpdateStatus(edit == null ? GetOriginalReadingStatus(kind) : "正在读取存档副本……");
                Task<OriginalDocumentBytes> read = session.StartRead();
                if (isSave)
                {
                    yield return new WaitUntil(() => read.IsCompleted || !OwnsMenu());
                    if (!OwnsMenu())
                        yield break;
                    OriginalDocumentBytes bytes = read.Result;
                    if (bytes.Error != null)
                        EngineLogger.LogWarning($"Unable to read original document: {bytes.Error.GetBaseException().Message}");
                    if (bytes.Error != null)
                        Pal3.Instance.Execute(new UIDisplayNoteCommand($"读取失败：{bytes.Error.GetBaseException().Message}"));
                    else if (edit != null)
                    {
                        release(false);
                        edit(bytes);
                    }
                    else if (bytes.Archives != null)
                    {
                        var import = ImportOriginalFolderMessage(bytes.Archives, generation, OwnsMenu);
                        yield return new WaitUntil(() => import.IsCompleted || !OwnsMenu());
                        if (!OwnsMenu())
                            yield break;
                        release(false);
                        ShowSaveImportResult(import.Result);
                    }
                    else if (!_saveManager.TryImportOriginalDocumentBytes(bytes.Data, bytes.Screenshot, generation, HideMenu, bytes.ArchiveName))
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

        private IEnumerator ReadOriginalSandboxSelection(string[] paths, Action restore)
        {
            int generation = _saveManager.OriginalImportGeneration;
            string[] selection = (string[])paths.Clone();
            bool singleFolder = selection is { Length: 1 } && Directory.Exists(selection[0]);
            using var cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            var reader = _readOriginalDocuments;
            Task<OriginalDocumentBytes> read = Task.Run(() => reader != null
                ? reader(OriginalDocumentKind.Save, selection)
                : OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, selection, token));
            Action<bool> lease = null;
            bool cancelled = false;
            ShowOriginalImportLoadingDialog(
                "导入存档",
                singleFolder ? "正在读取存档文件夹……" : "正在读取所选存档……",
                () => lease?.Invoke(true));
            lease = fromBack =>
            {
                if (!ReferenceEquals(_releaseOriginalSaveReadMenu, lease))
                    return;
                cancelled = true;
                cancellation.Cancel();
                _releaseOriginalSaveReadMenu = null;
                _cancelOriginalDocuments = null;
                restore();
                if (fromBack && IsOpen)
                    ShowNativeSaveSlots(NativeSaveMode.Load);
            };
            _releaseOriginalSaveReadMenu = lease;
            _cancelOriginalDocuments = () => lease(false);
            bool OwnsMenu() => !cancelled && ReferenceEquals(_releaseOriginalSaveReadMenu, lease) &&
                IsOpen && generation == _saveManager.OriginalImportGeneration;
            try
            {
                yield return new WaitUntil(() => read.IsCompleted || !OwnsMenu());
                if (!OwnsMenu())
                    yield break;
                OriginalDocumentBytes bytes = read.Result;
                string message;
                if (bytes.Error != null)
                {
                    message = $"读取失败：{bytes.Error.GetBaseException().Message}";
                }
                else
                {
                    var import = ImportOriginalFolderMessage(bytes.Archives, generation, OwnsMenu);
                    yield return new WaitUntil(() => import.IsCompleted || !OwnsMenu());
                    if (!OwnsMenu())
                        yield break;
                    message = import.Result;
                }
                lease(false);
                ShowSaveImportResult(message);
            }
            finally
            {
                lease(false);
            }
        }

        private void ShowSaveImportResult(string message) =>
            NativeMessage(T("导入存档", "匯入存檔"), message, () => ShowNativeSaveSlots(NativeSaveMode.Load));

        private async Task<string> ImportOriginalFolderMessage(OriginalArchiveBytes[] archives, int generation, Func<bool> ownsMenu)
        {
            try
            {
                var result = await _saveManager.ImportOriginalFolderAsync(archives, generation, ownsMenu);
                return result.Message;
            }
            catch (Exception exception)
            {
                EngineLogger.LogWarning($"Unable to import original saves: {exception}");
                return $"导入失败：{exception.GetBaseException().Message}";
            }
        }

        private static async Task<(byte[] Data, Exception Error)> ProjectOriginalDocumentRead(Task<OriginalDocumentBytes> read)
        {
            OriginalDocumentBytes bytes = await read.ConfigureAwait(false);
            return (bytes.Data, bytes.Error);
        }

        private static void ReportOriginalDocumentFailure(OriginalDocumentKind kind) =>
            Pal3.Instance.Execute(new UIDisplayNoteCommand(kind switch
            {
                OriginalDocumentKind.Save or OriginalDocumentKind.SaveFolder => "读取失败，请选择当前作品的 .arc 或 .save 存档，可同时选择配套 JPG。",
                OriginalDocumentKind.Completion => "导入失败，请选择外传 .arc 或 .save 通关存档。原有记录已保留。",
                _ => "导入失败，请选择当前作品的原版解锁记录。原有记录已保留。",
            }));
    }
}
