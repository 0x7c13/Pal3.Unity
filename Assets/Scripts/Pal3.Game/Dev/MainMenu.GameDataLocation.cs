// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Constants;
    using Core.Command.SceCommands;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using Data;
    using Engine.Logging;
    using Settings;
    using SimpleFileBrowser;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private static readonly Rect GameDataBodyRect = new(60, 144, 680, 224);
        private static readonly Rect GameDataLoadingRect = new(60, 384, 680, 32);
        private static readonly Rect GameDataRow1FullButtonRect = new(60, 450, 680, 36);
        private static readonly Rect GameDataRow1LeftButtonRect = new(60, 450, 326, 36);
        private static readonly Rect GameDataRow1RightButtonRect = new(414, 450, 326, 36);
        private static readonly Rect GameDataRow2LeftButtonRect = new(60, 516, 326, 36);

        private Func<OriginalDocumentKind, IOriginalDocumentRequest> _openGameDataDocuments =
            OriginalDocumentPicker.CreateGameDataFolderFactory();

        private Func<string, ICpkFileSystem> _validateGameDataDirectory;
        private Func<string, bool> _isAndroidSafPath;
        private Action<string, string, CancellationToken> _copyAndroidSafDirectory;

        private OriginalImportSourcePage _gameDataLocationPage;
        private int _gameDataSelectionGeneration;

        private void ShowNativeGameDataSettings()
        {
            Button backButton = BeginSettingsFrame(ShowNativeSettings, sidebar: false, title: "游戏数据目录");
            var body = NativeDescription("Dialog body", GameDataBodyRect, 13, out var scroll);
            body.color = SettingsMuted;
            body.text = BuildGameDataStatusSummary();
            ResizeNativeDescription(body, scroll);

            NativeMenuLoadingIndicator loadingIndicator = _nativeView.LoadingIndicator("GameDataLoading", GameDataLoadingRect);
            loadingIndicator.StatusLabel.color = SettingsTextColor;
            loadingIndicator.StatusLabel.fontSize = 14;
            foreach (Image spoke in loadingIndicator.GetComponentsInChildren<Image>(true))
            {
                Color tint = SettingsValueText;
                tint.a = spoke.color.a;
                spoke.color = tint;
            }

            var entryButtons = new List<Button>();
            Button preferred;
            if (_openGameDataDocuments != null)
            {
                preferred = SettingsButton("文件 App", GameDataRow1LeftButtonRect,
                    () => Pal3.Instance.StartCoroutine(PickExternalGameDataFolder()));
                Button sandboxButton = SettingsButton("游戏目录", GameDataRow1RightButtonRect,
                    ShowSandboxGameDataFolderPicker);
                entryButtons.Add(preferred);
                entryButtons.Add(sandboxButton);
            }
            else
            {
                preferred = SettingsButton("选择数据目录", GameDataRow1FullButtonRect,
                    ShowSandboxGameDataFolderPicker);
                entryButtons.Add(preferred);
            }

            string resetLabel = _gameSettings.HasEmbeddedGameData() ? "恢复内置数据" : "恢复默认";
            Button resetButton = SettingsButton(
                resetLabel,
                GameDataRow2LeftButtonRect,
                ResetGameDataLocationToAutomatic,
                enabled: _gameSettings.CanResetGameDataFolderToAutomatic());
            entryButtons.Add(resetButton);

            CanvasGroup cancelGroup = backButton.gameObject.AddComponent<CanvasGroup>();
            _originalDocumentCancelButton = backButton;
            _gameDataLocationPage = new OriginalImportSourcePage(
                entryButtons.ToArray(),
                backButton,
                cancelGroup,
                loadingIndicator);

            NativeComplete(preferred);
        }

        private string BuildGameDataStatusSummary()
        {
            string runtimeRoot = _partyResources?.DataRoot;
            string effectiveSummary = GameDataLocationManager.DescribeEffectiveLocation(_gameSettings, runtimeRoot);
            string pendingSummary = GameDataLocationManager.DescribePendingLocation(_gameSettings, runtimeRoot);
            string sourceHint = _openGameDataDocuments != null
                ? "“文件 App”可从系统文件或云盘选择并导入受管副本；“游戏目录”可浏览已放入游戏文档的目录。"
                : "可选择同作品的兼容 Mod 或简／繁体原版数据根目录。";

            return $"当前生效：{effectiveSummary}\n\n" +
                   $"下次启动：{pendingSummary}\n\n" +
                   $"{sourceHint}\n校验通过后将在下次重启生效；原有游戏数据与存档不受影响。";
        }

        private void ResetGameDataLocationToAutomatic()
        {
            if (FileBrowserIsBusy() || !IsOpen || !_gameSettings.CanResetGameDataFolderToAutomatic())
            {
                return;
            }

            string effective = GetEffectiveGameDataRoot();
            string expectedAuto = _gameSettings.GetExpectedAutomaticGameDataFolderPath();
            bool alreadyOnAutomatic = !string.IsNullOrEmpty(effective) &&
                (!string.IsNullOrEmpty(expectedAuto)
                    ? _gameSettings.AreSameDirectoryPath(effective, expectedAuto)
                    : _gameSettings.IsAutomaticSearchLocation(effective));

            if (!_gameSettings.TryClearAndSavePreferredGameDataFolderPath(out Exception saveError))
            {
                EngineLogger.LogWarning($"Unable to reset game data folder setting: {saveError.GetBaseException().Message}");
                NativeMessage("保存失败", $"无法恢复默认游戏数据目录设置：{saveError.GetBaseException().Message}\n\n原有设置与游戏数据已保留。", ShowNativeGameDataSettings);
                return;
            }

            string message;
            if (alreadyOnAutomatic)
            {
                message = "已取消待生效的游戏数据目录更改，下次启动将继续使用当前默认数据。";
            }
            else if (_gameSettings.HasEmbeddedGameData())
            {
                message = "已恢复为内置游戏数据目录，请手动重启游戏以生效；原有数据与存档不受影响。";
            }
            else
            {
                message = "已恢复为自动检测游戏数据目录，请手动重启游戏以生效；原有数据与存档不受影响。";
            }

            NativeMessage("游戏数据目录", message, ShowNativeGameDataSettings);
        }

        private IEnumerator PickExternalGameDataFolder()
        {
            if (FileBrowserIsBusy() || !IsOpen || _openGameDataDocuments == null)
            {
                yield break;
            }

            GameDataFolderSession session = null;
            OriginalImportSourcePage page = _gameDataLocationPage;
            Button cancelButton = page?.CancelButton ?? _originalDocumentCancelButton;
            CanvasGroup cancelGroup = page?.CancelGroup ?? (cancelButton != null ? cancelButton.GetComponent<CanvasGroup>() : null);
            int generation = ++_gameDataSelectionGeneration;
            Action<bool> release = null;

            bool OwnsOperation() => ReferenceEquals(_releaseOriginalSaveReadMenu, release) &&
                IsOpen &&
                generation == _gameDataSelectionGeneration;

            release = _ =>
            {
                if (!ReferenceEquals(_releaseOriginalSaveReadMenu, release))
                {
                    return;
                }

                _releaseOriginalSaveReadMenu = null;
                _cancelOriginalDocuments = null;
                session?.Dispose();

                if (page != null)
                {
                    page.SetBusy(false);
                }
                else if (cancelGroup != null)
                {
                    cancelGroup.ignoreParentGroups = false;
                }

                if (!IsOpen)
                {
                    return;
                }

                _mainMenuCanvasGroup.interactable = true;
                if (page != null && page.IsAliveIn(_nativeView?.Content))
                {
                    _nativeView.RefreshNavigation();
                }

                SelectFirstButtonForEventSystem();
            };

            _releaseOriginalSaveReadMenu = release;
            _cancelOriginalDocuments = () => release(false);

            if (page != null)
            {
                page.SetBusy(true, "正在等待选择并读取游戏数据目录……");
            }
            else if (cancelGroup != null)
            {
                cancelGroup.ignoreParentGroups = true;
            }

            _mainMenuCanvasGroup.interactable = false;
            GameObject cancelObject = cancelButton != null ? cancelButton.gameObject : null;
            _eventSystem.firstSelectedGameObject = cancelObject;
            _eventSystem.SetSelectedGameObject(cancelObject);

            string persistentRoot = _gameSettings.PersistentDataRoot;
            string[] protectedPaths = GetProtectedGameDataPaths();
            int codepage = GetGameDataValidationCodepage();
            Func<string, ICpkFileSystem> validator = CreateGameDataValidator(codepage);

            try
            {
                IOriginalDocumentRequest request = _openGameDataDocuments(OriginalDocumentKind.GameDataFolder);
                if (!OwnsOperation())
                {
                    request?.Dispose();
                    yield break;
                }

                if (request == null)
                {
                    release(false);
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("无法打开系统文件夹选择器，可改从游戏目录选择。"));
                    yield break;
                }

                session = new GameDataFolderSession(request, (stagedPath, token) =>
                {
                    bool allowAtomicMove = ShouldAllowAtomicMoveFromNativeStaging(stagedPath);
                    GameDataLocationManager.ManagedImportResult imported = GameDataLocationManager.ImportFromStagedFolder(
                        stagedPath,
                        allowAtomicMove,
                        persistentRoot,
                        protectedPaths,
                        validator,
                        token);
                    return imported.InstalledPath;
                });

                OriginalDocumentSelection selected;
                do
                {
                    if (!OwnsOperation())
                    {
                        yield break;
                    }

                    selected = session.Poll();
                    if (selected.Status == OriginalDocumentStatus.Pending)
                    {
                        yield return null;
                    }
                }
                while (selected.Status == OriginalDocumentStatus.Pending);

                if (!OwnsOperation() || selected.Status == OriginalDocumentStatus.Cancelled)
                {
                    yield break;
                }

                if (selected.Status != OriginalDocumentStatus.Selected)
                {
                    EngineLogger.LogWarning($"Unable to read selected external game data folder: {selected.Error}");
                    release(false);
                    if (IsOpen)
                    {
                        string reason = string.IsNullOrWhiteSpace(selected.Error)
                            ? "无法读取所选游戏数据目录，请重试。"
                            : selected.Error;
                        NativeMessage("读取失败", $"{reason}\n\n原有设置与游戏数据已保留。", ShowNativeGameDataSettings);
                    }

                    yield break;
                }

                page?.UpdateStatus("正在导入并校验游戏数据目录……");

                Task<GameDataFolderImportOutcome> importTask;
                try
                {
                    importTask = session.StartImport();
                }
                catch (Exception startError)
                {
                    EngineLogger.LogWarning($"Unable to start external game data import: {startError.GetBaseException().Message}");
                    release(false);
                    if (IsOpen)
                    {
                        string message = GameDataLocationManager.FormatValidationError(null, startError);
                        NativeMessage("校验失败", $"{message}\n\n原有设置与游戏数据已保留。", ShowNativeGameDataSettings);
                    }

                    yield break;
                }

                yield return new WaitUntil(() => importTask.IsCompleted || !OwnsOperation());

                if (!OwnsOperation())
                {
                    ScheduleAbandonedManagedSlotCleanup(importTask, persistentRoot, protectedPaths);
                    yield break;
                }

                GameDataFolderImportOutcome outcome = importTask.Result;
                release(false);

                if (!IsOpen)
                {
                    if (!string.IsNullOrEmpty(outcome.InstalledPath))
                    {
                        ScheduleAbandonedManagedSlotCleanup(outcome.InstalledPath, persistentRoot, protectedPaths);
                    }

                    yield break;
                }

                if (outcome.Error != null)
                {
                    EngineLogger.LogWarning($"Game data folder validation failed: {outcome.Error.GetBaseException().Message}");
                    if (outcome.Error is not OperationCanceledException)
                    {
                        string message = GameDataLocationManager.FormatValidationError(null, outcome.Error);
                        NativeMessage("校验失败", $"{message}\n\n原有设置与游戏数据已保留。", ShowNativeGameDataSettings);
                    }

                    yield break;
                }

                PublishValidatedGameDataFolder(outcome.InstalledPath, isNewManagedCopy: true, persistentRoot: persistentRoot);
            }
            finally
            {
                if (ReferenceEquals(_releaseOriginalSaveReadMenu, release))
                {
                    release(false);
                }

                session?.Dispose();
            }
        }

        private void ShowSandboxGameDataFolderPicker()
        {
            if (FileBrowserIsBusy() || !IsOpen)
            {
                return;
            }

            _mainMenuCanvasGroup.interactable = false;
            _eventSystem.SetSelectedGameObject(null);
            FileBrowser.SetFilters(false);

            if (FileBrowser.ShowLoadDialog(
                paths =>
                {
                    _releaseOriginalSaveReadMenu = null;
                    if (!IsOpen)
                    {
                        return;
                    }

                    if (paths is not { Length: 1 } || string.IsNullOrWhiteSpace(paths[0]))
                    {
                        RestoreMenuFocus();
                        return;
                    }

                    Pal3.Instance.StartCoroutine(ProcessPickedGameDataFolder(paths[0]));
                },
                RestoreMenuFocus,
                FileBrowser.PickMode.Folders,
                allowMultiSelection: false,
                initialPath: ResolveInitialGameDataPickerPath(),
                title: $"请选择《{GameConstants.AppNameCNFull}》原始游戏数据根目录",
                loadButtonText: "选择"))
            {
                _releaseOriginalSaveReadMenu = fromBack =>
                {
                    if (!fromBack || !FileBrowser.TryDismissNavigationPopup())
                    {
                        FileBrowser.HideDialog(invokeCancelCallback: true);
                    }
                };
                FileBrowser.FocusFileList("Tab / 肩键切换控件");
            }
            else
            {
                RestoreMenuFocus();
            }

            void RestoreMenuFocus()
            {
                _releaseOriginalSaveReadMenu = null;
                if (!IsOpen)
                {
                    return;
                }

                _mainMenuCanvasGroup.interactable = true;
                SelectFirstButtonForEventSystem();
            }
        }

        private IEnumerator ProcessPickedGameDataFolder(string selectedPath)
        {
            if (FileBrowserIsBusy() || !IsOpen || string.IsNullOrWhiteSpace(selectedPath))
            {
                yield break;
            }

            bool isSaf = IsAndroidSafPath(selectedPath);
            int generation = ++_gameDataSelectionGeneration;
            var cancellation = new CancellationTokenSource();
            OriginalImportSourcePage page = _gameDataLocationPage != null && _gameDataLocationPage.IsAliveIn(_nativeView?.Content)
                ? _gameDataLocationPage
                : null;
            Action<bool> release = null;

            bool OwnsOperation() => ReferenceEquals(_releaseOriginalSaveReadMenu, release) &&
                IsOpen &&
                generation == _gameDataSelectionGeneration;

            release = fromBack =>
            {
                if (!ReferenceEquals(_releaseOriginalSaveReadMenu, release))
                {
                    return;
                }

                _releaseOriginalSaveReadMenu = null;
                _cancelOriginalDocuments = null;
                try
                {
                    cancellation.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Ignore concurrent disposal.
                }

                if (page != null)
                {
                    page.SetBusy(false);
                }

                if (!IsOpen)
                {
                    return;
                }

                _mainMenuCanvasGroup.interactable = true;
                if (page != null && page.IsAliveIn(_nativeView?.Content))
                {
                    _nativeView.RefreshNavigation();
                    SelectFirstButtonForEventSystem();
                }
                else if (fromBack)
                {
                    ShowNativeGameDataSettings();
                }
            };

            string loadingStatus = isSaf
                ? "正在复制并校验游戏数据目录（请稍候）……"
                : "正在校验游戏数据目录……";

            if (page != null)
            {
                _releaseOriginalSaveReadMenu = release;
                _cancelOriginalDocuments = () => release(false);
                page.SetBusy(true, loadingStatus);
                _mainMenuCanvasGroup.interactable = false;
                GameObject cancelObject = page.CancelButton != null ? page.CancelButton.gameObject : null;
                _eventSystem.firstSelectedGameObject = cancelObject;
                _eventSystem.SetSelectedGameObject(cancelObject);
            }
            else
            {
                ShowOriginalImportLoadingDialog("游戏数据目录", loadingStatus, () => release(true));
                _releaseOriginalSaveReadMenu = release;
                _cancelOriginalDocuments = () => release(false);
            }

            string persistentRoot = _gameSettings.PersistentDataRoot;
            string[] protectedPaths = GetProtectedGameDataPaths();
            int codepage = GetGameDataValidationCodepage();
            Func<string, ICpkFileSystem> validator = CreateGameDataValidator(codepage);
            CancellationToken token = cancellation.Token;

#if !UNITY_EDITOR && UNITY_ANDROID
            AndroidJavaObject androidCopier = null;
            if (isSaf && _copyAndroidSafDirectory == null)
            {
                try
                {
                    androidCopier = new AndroidJavaObject("com.jackil.pal3.ResourceDirectoryCopier", FileBrowserHelpers.Context);
                }
                catch (Exception copierError)
                {
                    EngineLogger.LogWarning($"Unable to create Android ResourceDirectoryCopier: {copierError.Message}");
                    release(false);
                    cancellation.Dispose();
                    if (IsOpen)
                    {
                        string message = GameDataLocationManager.FormatValidationError(null, copierError);
                        NativeMessage("校验失败", $"{message}\n\n原有设置与游戏数据已保留。", ShowNativeGameDataSettings);
                    }

                    yield break;
                }
            }
#endif

            Task<(string InstalledPath, bool IsManagedCopy, Exception Error)> work = Task.Run(() =>
            {
                try
                {
                    if (isSaf)
                    {
                        if (_copyAndroidSafDirectory != null)
                        {
                            token.ThrowIfCancellationRequested();
                            Action<string, CancellationToken> copyToStage =
                                (stage, ct) => _copyAndroidSafDirectory(selectedPath, stage, ct);
                            GameDataLocationManager.ManagedImportResult imported = GameDataLocationManager.ImportManagedCopy(
                                persistentRoot,
                                protectedPaths,
                                copyToStage,
                                validator,
                                token);
                            return (imported.InstalledPath, true, (Exception)null);
                        }

#if !UNITY_EDITOR && UNITY_ANDROID
                        AndroidJNI.AttachCurrentThread();
                        try
                        {
                            token.ThrowIfCancellationRequested();
                            using (token.Register(() =>
                            {
                                try
                                {
                                    androidCopier.Call("cancel");
                                }
                                catch (Exception cancelError)
                                {
                                    EngineLogger.LogWarning($"Unable to interrupt Android resource copier: {cancelError.Message}");
                                }
                            }))
                            {
                                GameDataLocationManager.ManagedImportResult imported = GameDataLocationManager.ImportManagedCopy(
                                    persistentRoot,
                                    protectedPaths,
                                    (stage, _) => androidCopier.Call("copy", selectedPath, stage),
                                    validator,
                                    token);
                                return (imported.InstalledPath, true, (Exception)null);
                            }
                        }
                        finally
                        {
                            androidCopier?.Dispose();
                            AndroidJNI.DetachCurrentThread();
                        }
#else
                        throw new NotSupportedException("SAF resource copy is only supported on Android.");
#endif
                    }

                    token.ThrowIfCancellationRequested();
                    _ = GameDataLocationManager.ValidateGameDataDirectory(
                        selectedPath,
                        crcHash: null,
                        codepage: codepage,
                        validator: validator);
                    token.ThrowIfCancellationRequested();
                    return (GameSettings.NormalizeDirectoryPath(selectedPath), false, (Exception)null);
                }
                catch (Exception error)
                {
                    return ((string)null, isSaf, error);
                }
            });

            _ = work.ContinueWith(
                _ => cancellation.Dispose(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            yield return new WaitUntil(() => work.IsCompleted || !OwnsOperation());

            if (!OwnsOperation())
            {
                _ = work.ContinueWith(completed =>
                {
                    if (completed.Status == TaskStatus.RanToCompletion &&
                        completed.Result.IsManagedCopy &&
                        !string.IsNullOrEmpty(completed.Result.InstalledPath))
                    {
                        GameDataLocationManager.DeleteAbandonedManagedSlot(
                            persistentRoot,
                            completed.Result.InstalledPath,
                            protectedPaths);
                    }
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                yield break;
            }

            (string installedPath, bool isManagedCopy, Exception error) = work.Result;
            release(false);

            if (!IsOpen)
            {
                if (isManagedCopy && !string.IsNullOrEmpty(installedPath))
                {
                    ScheduleAbandonedManagedSlotCleanup(installedPath, persistentRoot, protectedPaths);
                }

                yield break;
            }

            if (error != null)
            {
                EngineLogger.LogWarning($"Game data directory validation failed: {error.GetBaseException().Message}");
                if (error is not OperationCanceledException)
                {
                    string message = GameDataLocationManager.FormatValidationError(isSaf ? null : selectedPath, error);
                    NativeMessage("校验失败", $"{message}\n\n原有设置与游戏数据已保留。", ShowNativeGameDataSettings);
                }

                yield break;
            }

            PublishValidatedGameDataFolder(installedPath, isNewManagedCopy: isManagedCopy, persistentRoot: persistentRoot);
        }

        private void PublishValidatedGameDataFolder(string validatedPath, bool isNewManagedCopy, string persistentRoot)
        {
            string normalized = GameSettings.NormalizeDirectoryPath(validatedPath);
            string effective = GetEffectiveGameDataRoot();

            if (!_gameSettings.TrySetAndSavePreferredGameDataFolderPath(normalized, out Exception saveError))
            {
                EngineLogger.LogWarning($"Unable to save preferred game data folder: {saveError.GetBaseException().Message}");
                if (isNewManagedCopy && !string.IsNullOrEmpty(persistentRoot))
                {
                    // Use post-rollback protected paths so the abandoned new slot is cleaned up
                    // while never touching the preserved active/old preferred/saved roots.
                    ScheduleAbandonedManagedSlotCleanup(normalized, persistentRoot, GetProtectedGameDataPaths());
                }

                NativeMessage("保存失败", $"无法保存游戏数据目录设置：{saveError.GetBaseException().Message}\n\n原有设置与游戏数据已保留。", ShowNativeGameDataSettings);
                return;
            }

            string displayPath = GameDataLocationManager.FormatDisplayPath(_gameSettings, normalized);
            string message = !string.IsNullOrEmpty(effective) && _gameSettings.AreSameDirectoryPath(normalized, effective)
                ? $"已确认为当前正在使用的游戏数据目录，无需重启。\n\n当前目录：\n{displayPath}"
                : $"游戏数据目录校验通过，已设为下次启动优先目录。\n\n下次启动将使用：\n{displayPath}\n\n请手动重启游戏以加载新数据；原有游戏文件与存档均已保留。";

            NativeMessage("游戏数据目录", message, ShowNativeGameDataSettings);
        }

        private string GetEffectiveGameDataRoot()
        {
            return !string.IsNullOrEmpty(_gameSettings.EffectiveGameDataFolderPath)
                ? _gameSettings.EffectiveGameDataFolderPath
                : GameSettings.NormalizeDirectoryPath(_partyResources?.DataRoot);
        }

        private string[] GetProtectedGameDataPaths()
        {
            return new[]
            {
                GetEffectiveGameDataRoot(),
                _gameSettings.PreferredGameDataFolderPath,
                _gameSettings.GameDataFolderPath,
            };
        }

        private int GetGameDataValidationCodepage() =>
            _gameSettings.Language == Language.SimplifiedChinese ? 936 : 950;

        private Func<string, ICpkFileSystem> CreateGameDataValidator(int codepage)
        {
            if (_validateGameDataDirectory != null)
            {
                return _validateGameDataDirectory;
            }

            return path =>
            {
                var crc = new Crc32Hash();
                crc.Init();
                return GameResourceInitializer.InitializeImportedCpkFileSystem(path, crc, codepage);
            };
        }

        private bool IsAndroidSafPath(string selectedPath)
        {
            if (_isAndroidSafPath != null)
            {
                return _isAndroidSafPath(selectedPath);
            }

#if !UNITY_EDITOR && UNITY_ANDROID
            return FileBrowserHelpers.ShouldUseSAFForPath(selectedPath);
#else
            return false;
#endif
        }

        private string ResolveInitialGameDataPickerPath()
        {
#if !UNITY_EDITOR && UNITY_IOS
            return _gameSettings.PersistentDataRoot;
#elif !UNITY_EDITOR && UNITY_ANDROID
            return null;
#else
            string effective = GetEffectiveGameDataRoot();
            if (!string.IsNullOrEmpty(effective) && !_gameSettings.IsEmbeddedGameDataLocation(effective))
            {
                string trimmed = GameSettings.TrimDirectorySeparators(effective);
                string parent = Path.GetDirectoryName(trimmed);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    return parent;
                }
            }

            return null;
#endif
        }

        private static bool ShouldAllowAtomicMoveFromNativeStaging(string stagedPath)
        {
            if (string.IsNullOrWhiteSpace(stagedPath))
            {
                return false;
            }

            try
            {
                string stagingRoot = GameSettings.TrimDirectorySeparators(
                    Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PAL3OriginalDocuments")));
                string fullStaged = GameSettings.TrimDirectorySeparators(Path.GetFullPath(stagedPath));
                return fullStaged.StartsWith(stagingRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void ScheduleAbandonedManagedSlotCleanup(
            Task<GameDataFolderImportOutcome> importTask,
            string persistentRoot,
            string[] protectedPaths)
        {
            if (importTask == null)
            {
                return;
            }

            _ = importTask.ContinueWith(completed =>
            {
                if (completed.Status == TaskStatus.RanToCompletion &&
                    !string.IsNullOrEmpty(completed.Result?.InstalledPath))
                {
                    GameDataLocationManager.DeleteAbandonedManagedSlot(
                        persistentRoot,
                        completed.Result.InstalledPath,
                        protectedPaths);
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private static void ScheduleAbandonedManagedSlotCleanup(
            string slotPath,
            string persistentRoot,
            string[] protectedPaths)
        {
            if (string.IsNullOrEmpty(slotPath))
            {
                return;
            }

            _ = Task.Run(() => GameDataLocationManager.DeleteAbandonedManagedSlot(
                persistentRoot,
                slotPath,
                protectedPaths));
        }
    }
}
