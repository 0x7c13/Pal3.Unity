// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using Engine.Logging;
    using State;
    using UI.Toolkit;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private enum OriginalDocumentUiStyle
        {
            Ios,
            Android,
        }

        private Func<OriginalDocumentKind, IOriginalDocumentRequest> _openOriginalDocuments = OriginalDocumentPicker.CreateFactory();
        private Func<OriginalDocumentKind, string[], OriginalDocumentBytes> _readOriginalDocuments;
        private OriginalDocumentUiStyle _originalDocumentUiStyle =
#if !UNITY_EDITOR && UNITY_ANDROID
            OriginalDocumentUiStyle.Android;
#else
            OriginalDocumentUiStyle.Ios;

#endif

        private bool CanPickOriginalSave()
        {
            if (!IsOpen || !CheckLoadLocation() || FileBrowserIsBusy())
                return false;
            return true;
        }

        private bool FileBrowserIsBusy() => _releaseDocumentPicker != null;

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
            var page = new LibraryPage(title, back) { Status = "选择来源", Illustration = Expansion ? "Spring" : "Courtyard" };
            string hint = edit != null ? "打开一个 .arc 或 .save 文件。只修改草稿，原件保留。"
                : kind == OriginalDocumentKind.Completion ? "选择外传通关存档，核对后再写入通关位。"
                : kind == OriginalDocumentKind.Unlocks ? "选取 .reg 或 registry.txt，合并解锁记录。"
                : _originalDocumentUiStyle == OriginalDocumentUiStyle.Ios
                    ? "选择一个存档，可同时选择对应的 JPEG 配图。批量导入请选择文件夹，只写入空位并跳过重复存档。"
                    : "单个存档会载入游戏。批量导入只写入空位，跳过重复存档。";
            void Pick(OriginalDocumentKind target) =>
                Pal3.Instance.StartCoroutine(PickOriginalExternalDocuments(target, edit));
            page.Add("选择文件", "系统", () => Pick(kind), hint, "浏览");
            if (edit == null && kind == OriginalDocumentKind.Save && _originalDocumentUiStyle == OriginalDocumentUiStyle.Android)
                page.Add("选择文件夹", "系统", () => Pick(OriginalDocumentKind.SaveFolder), "包含子文件夹，重复存档会跳过。", "浏览");
            if (_originalDocumentUiStyle == OriginalDocumentUiStyle.Ios)
                page.Add("游戏目录", "本机", sandbox, hint, "浏览");
            ShowLibrary(page);
        }

        private void ShowOriginalImportLoadingDialog(string title, string statusMessage, Action cancel) =>
            LibraryLoading(title, statusMessage, cancel);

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
            var sourcePage = _library.CurrentPage;
            LibraryPage loading = null;
            int generation = _saveManager.OriginalImportGeneration;
            Action<bool> release = null;
            bool OwnsMenu() => ReferenceEquals(_releaseDocumentPicker, release) && IsOpen &&
                generation == _saveManager.OriginalImportGeneration;
            release = _ =>
            {
                if (!ReferenceEquals(_releaseDocumentPicker, release))
                    return;
                _releaseDocumentPicker = null;
                session?.Dispose();
                if (IsOpen && _library != null && _library.Displays(loading))
                    ShowLibrary(sourcePage);
            };
            _releaseDocumentPicker = release;
            loading = LibraryLoading(sourcePage.Title, GetOriginalPendingStatus(kind), () => release(true));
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

                loading.Description = edit == null ? GetOriginalReadingStatus(kind) : "正在读取存档副本……";
                _library.Show(loading);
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
                    else
                    {
                        release(false);
                        LibraryConfirm("导入存档", $"普通存档将直接载入，当前未保存的进度会丢失。\n{bytes.ArchiveName}", () =>
                        {
                            if (!_saveManager.TryImportOriginalDocumentBytes(bytes.Data, bytes.Screenshot, generation, HideMenu, bytes.ArchiveName))
                            {
                                ShowLibrary(sourcePage);
                                ReportOriginalDocumentFailure(kind);
                            }
                            else if (IsOpen && !_saveManager.IsRestoring)
                                ShowLoadPage();
                        }, () => ShowLibrary(sourcePage));
                    }
                }
                else
                {
                    yield return FinishOriginalProgressRead(ProjectOriginalDocumentRead(read), OwnsMenu, release, kind);
                }
            }
            finally
            {
                if (ReferenceEquals(_releaseDocumentPicker, release))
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
                if (!ReferenceEquals(_releaseDocumentPicker, lease))
                    return;
                cancelled = true;
                cancellation.Cancel();
                _releaseDocumentPicker = null;
                restore();
                if (fromBack && IsOpen)
                    ShowLoadPage();
            };
            _releaseDocumentPicker = lease;
            bool OwnsMenu() => !cancelled && ReferenceEquals(_releaseDocumentPicker, lease) &&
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
            LibraryMessage(T("导入存档", "匯入存檔"), message, ShowLoadPage);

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

        private void ShowOriginalSavePicker()
        {
            if (_openOriginalDocuments != null && !CanPickOriginalSave())
                return;
            if (_openOriginalDocuments == null)
                ShowOriginalSaveSandboxPicker();
            else
                ShowOriginalImportSources(OriginalDocumentKind.Save, ShowOriginalSaveSandboxPicker, ShowLoadPage);
        }

        private void ShowOriginalSaveSandboxPicker()
        {
            if (!CheckLoadLocation() || FileBrowserIsBusy())
                return;

            BrowseDocuments("导入存档", OriginalDocumentKind.Save, true, ShowLoadPage, paths =>
            {
                bool folder = paths.Length == 1 && Directory.Exists(paths[0]);
                if (!folder)
                {
                    if (!SaveScreenshot.SelectOriginalDocumentBatch(paths, Path.GetFileName, out var selected))
                    {
                        _library.SetStatus(T("请核对截图是否与所选存档匹配", "請核對截圖是否與所選存檔匹配"));
                        return;
                    }
                    if (selected.Length == 1)
                    {
                        ConfirmOriginalSave(selected[0].ArchivePath, selected[0].ScreenshotPath);
                        return;
                    }
                }
                string source = folder ? paths[0] : $"已选择 {paths.Length} 个文件";
                LibraryConfirm("批量导入", "将存档写入空位，跳过重复存档。文件夹包含子文件夹。\n" + source, () =>
                    Pal3.Instance.StartCoroutine(ReadOriginalSandboxSelection(paths, () => _documentCancelFrame = Time.frameCount)), ShowLoadPage);
            });
        }

        private void ConfirmOriginalSave(string archive, string picture)
        {
            LibraryConfirm("导入存档", $"普通存档将直接载入，当前未保存的进度会丢失。\n{Path.GetFileName(archive)}", () =>
            {
                if (!_saveManager.TryImportOriginalSave(archive, HideMenu, picture))
                    LibraryMessage("读取失败", "请选择当前作品的 .arc 或 .save 存档。", ShowLoadPage);
                else if (!_saveManager.IsRestoring && IsOpen)
                    ShowLoadPage();
            }, ShowLoadPage);
        }
    }
}
