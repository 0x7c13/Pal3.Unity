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
    using Constants;
    using Core.Command.SceCommands;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using Data;
    using Engine.Logging;
    using Settings;
    using SimpleFileBrowser;
    using State;
    using UI.Toolkit;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private readonly Func<OriginalDocumentKind, IOriginalDocumentRequest> _openGameDataDocuments =
            OriginalDocumentPicker.CreateGameDataFolderFactory();

        private void ShowGameDataSettings()
        {
            string root = _partyResources?.DataRoot;
            string current = GameDataLocationManager.DescribeEffectiveLocation(_gameSettings, root);
            string pending = GameDataLocationManager.DescribePendingLocation(_gameSettings, root);
            string paths = $"<color=#FFE0A3>当前生效</color>\n<noparse>{current}</noparse>\n\n" +
                $"<color=#FFE0A3>下次加载</color>\n<noparse>{pending}</noparse>\n\n";
            var page = new LibraryPage("游戏资源", ResumeSettings)
            {
                Status = "数据目录",
                RichText = true,
                Preview = LibraryPreview.Panel
            };
            if (_openGameDataDocuments != null)
                page.Add("文件 App", null, () => Pal3.Instance.StartCoroutine(PickExternalGameDataFolder()),
                    paths + "从系统文件或云盘导入文件夹或 ZIP 压缩包。游戏将保存独立副本。", "导入");
            page.Add(_openGameDataDocuments == null ? "选择数据目录" : "游戏目录", null, ShowSandboxGameDataFolderPicker,
                paths + "选择同一作品的原版数据或兼容 Mod 的根目录。\n目录内应包含 basedata 文件夹。\n\n重新加载后生效，外部原文件和存档将保留。", "浏览");
            bool reset = _gameSettings.CanResetGameDataFolderToAutomatic();
            bool managed = GameDataLocationManager.IsManagedOverridePath(Application.persistentDataPath, root) ||
                GameDataLocationManager.IsManagedOverridePath(Application.persistentDataPath, _gameSettings.PreferredGameDataFolderPath);
            const string cleanup = "重新加载后会清理不再使用的应用内导入副本。外部原文件和存档将保留。";
            void ResetFolder()
            {
                if (managed)
                    LibraryConfirm("恢复默认", cleanup, ResetGameDataLocationToAutomatic, ShowGameDataSettings);
                else
                    ResetGameDataLocationToAutomatic();
            }
            page.Add(_gameSettings.HasEmbeddedGameData() ? "恢复内置数据" : "恢复默认", reset ? null : "不可用",
                reset ? ResetFolder : null,
                paths + (reset ? "取消自定义目录，下次加载时使用默认数据。" + (managed ? cleanup : "原有文件与存档将保留。") : "当前没有可以恢复的默认目录。"), "恢复");
            ShowLibrary(page);
        }

        private void ResetGameDataLocationToAutomatic()
        {
            if (FileBrowserIsBusy() || !IsOpen || !_gameSettings.CanResetGameDataFolderToAutomatic())
            {
                return;
            }

            if (!_gameSettings.TryClearAndSavePreferredGameDataFolderPath(out Exception saveError))
            {
                EngineLogger.LogWarning($"Unable to reset game data folder setting: {saveError.GetBaseException().Message}");
                LibraryMessage("保存失败", $"无法恢复默认游戏数据目录设置：{saveError.GetBaseException().Message}\n\n原有设置与游戏数据已保留。", ShowGameDataSettings);
                return;
            }

            _reloadDataFolder = _gameSettings.HasPendingGameDataFolderChange();
            string message;
            if (!_reloadDataFolder)
            {
                message = "已取消待生效的游戏数据目录更改，继续使用当前默认数据。";
            }
            else if (_gameSettings.HasEmbeddedGameData())
            {
                message = "已恢复为内置游戏数据目录，重新加载后生效。外部原文件和存档将保留。";
            }
            else
            {
                message = "已恢复为自动检测游戏数据目录，重新加载后生效。外部原文件和存档将保留。";
            }

            LibraryMessage("游戏数据目录", message, ShowGameDataSettings);
        }

        private IEnumerator PickExternalGameDataFolder()
        {
            if (FileBrowserIsBusy() || !IsOpen || _openGameDataDocuments == null)
            {
                yield break;
            }

            GameDataFolderSession session = null;
            Action<bool> release = null;

            bool OwnsOperation() => ReferenceEquals(_releaseDocumentPicker, release) && IsOpen;

            release = fromBack =>
            {
                if (!ReferenceEquals(_releaseDocumentPicker, release))
                {
                    return;
                }

                _releaseDocumentPicker = null;
                session?.Dispose();

                if (fromBack && IsOpen)
                    ShowGameDataSettings();
            };

            LibraryLoading("游戏资源", "请选择游戏数据文件夹或 ZIP 压缩包。", () => release(true));
            _releaseDocumentPicker = release;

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
                    release(true);
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("无法打开系统文件选择器，可改从游戏目录选择。"));
                    yield break;
                }

                session = new GameDataFolderSession(request, (stagedPath, token) =>
                {
                    GameDataLocationManager.ManagedImportResult imported = GameDataLocationManager.ImportFromStagedSelection(
                        stagedPath,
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
                        LibraryMessage("读取失败", $"{reason}\n\n原有设置与游戏数据已保留。", ShowGameDataSettings);
                    }

                    yield break;
                }

                LibraryLoading("游戏资源", "正在导入并校验游戏数据目录……", () => release(true));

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
                        LibraryMessage("校验失败", $"{message}\n\n原有设置与游戏数据已保留。", ShowGameDataSettings);
                    }

                    yield break;
                }

                yield return new WaitUntil(() => importTask.IsCompleted || !OwnsOperation());

                if (!OwnsOperation())
                {
                    GameDataLocationManager.ScheduleAbandonedManagedSlotCleanup(importTask, persistentRoot, protectedPaths);
                    yield break;
                }

                GameDataFolderImportOutcome outcome = importTask.Result;
                release(outcome.Error is OperationCanceledException);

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
                        LibraryMessage("校验失败", $"{message}\n\n原有设置与游戏数据已保留。", ShowGameDataSettings);
                    }

                    yield break;
                }

                PublishValidatedGameDataFolder(outcome.InstalledPath, isNewManagedCopy: true, persistentRoot: persistentRoot);
            }
            finally
            {
                if (ReferenceEquals(_releaseDocumentPicker, release))
                {
                    release(true);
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

            GameFolderPicker.Show(ResolveInitialGameDataPickerPath(), page => ShowLibrary(page),
                ShowGameDataSettings, path =>
                {
                    if (!IsOpen)
                        return;
                    _menuInteractive = false;
                    Pal3.Instance.StartCoroutine(ProcessPickedGameDataFolder(path));
                });
        }

        private IEnumerator ProcessPickedGameDataFolder(string selectedPath)
        {
            if (FileBrowserIsBusy() || !IsOpen || string.IsNullOrWhiteSpace(selectedPath))
            {
                yield break;
            }

            bool isSaf = IsAndroidSafPath(selectedPath);
            var cancellation = new CancellationTokenSource();
            Action<bool> release = null;

            bool OwnsOperation() => ReferenceEquals(_releaseDocumentPicker, release) && IsOpen;

            release = fromBack =>
            {
                if (!ReferenceEquals(_releaseDocumentPicker, release))
                {
                    return;
                }

                _releaseDocumentPicker = null;
                try
                {
                    cancellation.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Ignore concurrent disposal.
                }

                if (fromBack && IsOpen)
                {
                    ShowGameDataSettings();
                }
            };

            string loadingStatus = isSaf
                ? "正在复制并校验游戏数据目录（请稍候）……"
                : "正在校验游戏数据目录……";

            _menuInteractive = true;
            LibraryLoading("游戏资源", loadingStatus, () => release(true));
            _releaseDocumentPicker = release;

            string persistentRoot = _gameSettings.PersistentDataRoot;
            string[] protectedPaths = GetProtectedGameDataPaths();
            int codepage = GetGameDataValidationCodepage();
            Func<string, ICpkFileSystem> validator = CreateGameDataValidator(codepage);
            CancellationToken token = cancellation.Token;

#if !UNITY_EDITOR && UNITY_ANDROID
            AndroidJavaObject androidCopier = null;
            if (isSaf)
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
                        LibraryMessage("校验失败", $"{message}\n\n原有设置与游戏数据已保留。", ShowGameDataSettings);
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
            release(error is OperationCanceledException);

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
                    LibraryMessage("校验失败", $"{message}\n\n原有设置与游戏数据已保留。", ShowGameDataSettings);
                }

                yield break;
            }

            PublishValidatedGameDataFolder(installedPath, isNewManagedCopy: isManagedCopy, persistentRoot: persistentRoot);
        }

        private void PublishValidatedGameDataFolder(string validatedPath, bool isNewManagedCopy, string persistentRoot)
        {
            string normalized = GameSettings.NormalizeDirectoryPath(validatedPath);

            if (!_gameSettings.TrySetAndSavePreferredGameDataFolderPath(normalized, out Exception saveError))
            {
                EngineLogger.LogWarning($"Unable to save preferred game data folder: {saveError.GetBaseException().Message}");
                if (isNewManagedCopy && !string.IsNullOrEmpty(persistentRoot))
                {
                    // Use post-rollback protected paths so the abandoned new slot is cleaned up
                    // while never touching the preserved active/old preferred/saved roots.
                    ScheduleAbandonedManagedSlotCleanup(normalized, persistentRoot, GetProtectedGameDataPaths());
                }

                LibraryMessage("保存失败", $"无法保存游戏数据目录设置：{saveError.GetBaseException().Message}\n\n原有设置与游戏数据已保留。", ShowGameDataSettings);
                return;
            }

            string displayPath = GameDataLocationManager.FormatDisplayPath(_gameSettings, normalized);
            _reloadDataFolder = _gameSettings.HasPendingGameDataFolderChange();
            string message = !_reloadDataFolder
                ? $"已确认为当前正在使用的游戏数据目录，无需重新加载。\n\n当前目录：\n{displayPath}"
                : $"游戏数据目录校验通过，重新加载后生效。\n\n将使用：\n{displayPath}\n\n原有游戏文件与存档均已保留。";

            LibraryMessage("游戏数据目录", message, ShowGameDataSettings);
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

        private static Func<string, ICpkFileSystem> CreateGameDataValidator(int codepage)
        {
            return path =>
            {
                var crc = new Crc32Hash();
                crc.Init();
                return GameResourceInitializer.InitializeImportedCpkFileSystem(path, crc, codepage);
            };
        }

        private static bool IsAndroidSafPath(string selectedPath)
        {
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
