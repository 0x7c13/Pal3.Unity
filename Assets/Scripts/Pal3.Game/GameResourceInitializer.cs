// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Threading;
    using System.Threading.Tasks;
    using Constants;
    using Core.Command;
    using Core.Contract.Constants;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Gdb;
    using Core.FileSystem;
    using Core.Utilities;
    using Data;
    using GameSystems.Battle;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using Engine.Utilities;
    using Rendering.Material;
    using Scene;
    using Settings;
    using State;
    using SimpleFileBrowser;
    using UI;
    using UI.Toolkit;
    using Input;
    using UnityEngine;
    using UnityEngine.Assemblies;
    using Transform = UnityEngine.Transform;

    /// <summary>
    /// The Game Resource initializer
    /// Initialize file system and all required services.
    /// </summary>
    public sealed class GameResourceInitializer : GameEntityScript
    {
        [SerializeField] private GameObject startingComponent;
        private UnityEngine.UIElements.Label loadingText;
        private LibraryScreen _picker;
        private PlayerInputActions _pickerActions;
        private InputManager _pickerInput;

        private void ClosePicker()
        {
            _picker?.Close();
            _picker = null;
            _pickerInput?.Dispose();
            _pickerInput = null;
            _pickerActions?.Dispose();
            _pickerActions = null;
        }

        private CancellationTokenSource _resourceImportCancellation;
        private BattleStartupCache _battleStartupCache;
        private Scene.Details.ScenePackStore _warmingPacks;

        private bool InitializationRetired => !isActiveAndEnabled || _resourceImportCancellation is not { IsCancellationRequested: false };

        protected override void OnDisableGameEntity() => CancelStartup();

        private IEnumerator Start()
        {
            _resourceImportCancellation = new CancellationTokenSource();
            if (!Pal3.IsReloading)
                yield return StartupNotice.Show(transform, _resourceImportCancellation.Token);
            if (!InitializationRetired)
            {
                loadingText = StartupNotice.Loading(transform);
                loadingText.text = "正在加载游戏数据...";
                yield return null;
            }

            if (!InitializationRetired)
            {
                yield return InitResourceAsync();
            }

            // A failed import can end the coroutine without disabling the initializer.
            CancelStartup();
        }

        private void CancelStartup()
        {
            ClosePicker();
            // A successful startup has already handed the registered services to Pal3.
            if (_resourceImportCancellation == null)
                return;

            _resourceImportCancellation.Cancel();
            ReleaseImportCancellation();
            _battleStartupCache?.Dispose();
            _battleStartupCache = null;
            _warmingPacks?.DiscardCache();
            StopMonitoringPackMemory();
            GetComponent<ServiceLocator>()?.UnregisterAll();
            Pal3.ResetReloadState();
        }

        private void StopMonitoringPackMemory()
        {
            if (_warmingPacks == null)
                return;

            Application.lowMemory -= _warmingPacks.TrimCache;
            _warmingPacks = null;
        }

        private void ReleaseImportCancellation()
        {
            _resourceImportCancellation?.Dispose();
            _resourceImportCancellation = null;
        }

        private IEnumerator InitResourceAsync()
        {
            EngineLogger.Log("Initializing game resources...");

            // Create and init Crc32 hash
            Crc32Hash crcHash = new();
            crcHash.Init();
            ServiceLocator.Instance.Register<Crc32Hash>(crcHash);

            // Init settings store
            ITransactionalKeyValueStore settingsStore = new PlayerPrefsStore();

            // Init settings
            GameSettings gameSettings = new(settingsStore);
            gameSettings.InitOrLoadSettings();
            ServiceLocator.Instance.Register<GameSettings>(gameSettings);

            Task packWarmUp = Task.CompletedTask;
            if (!gameSettings.EnhancedGraphicsActive || !gameSettings.ToonSceneDetails)
                Scene.Details.ScenePackStore.DiscardCurrent();
#if !UNITY_WEBGL || UNITY_EDITOR
            else if (Scene.Details.ScenePackStore.Current.HasCapabilities)
            {
                // Keep decoding in parallel with game data and battle setup.
                _warmingPacks = Scene.Details.ScenePackStore.Current;
                Application.lowMemory += _warmingPacks.TrimCache;
                packWarmUp = _warmingPacks.WarmUpAsync(_resourceImportCancellation.Token);
            }
#endif

            // Init codepage
            int codepage = gameSettings.Language == Language.SimplifiedChinese ? 936 : 950;

            // Init file system
            Queue<string> gameDataFolderSearchLocations = new(gameSettings.GetGameDataFolderSearchLocations());
            ICpkFileSystem cpkFileSystem = null;
            string persistentDataRoot = gameSettings.PersistentDataRoot;

#if !UNITY_EDITOR && UNITY_ANDROID
            string localResourcePath = Path.Combine(persistentDataRoot, GameConstants.AppName);
            var localImporter = new ResourceDirectoryImporter(localResourcePath,
                path => InitializeImportedCpkFileSystem(path, crcHash, codepage));
            Exception recoveryError = null;
            yield return RunResourceOperationAsync(_ =>
            {
                localImporter.Recover();
                return null;
            }, CancellationToken.None, (_, error) => recoveryError = error);
            if (InitializationRetired)
            {
                yield break;
            }
            if (recoveryError != null)
            {
                loadingText.text = "游戏数据恢复失败，保留了原副本。请检查存储空间与访问权限后重试。";
                EngineLogger.LogWarning($"Resource directory recovery failed: {recoveryError}");
                yield return null;
            }
#endif

            if (GameDataLocationManager.IsManagedOverridePath(persistentDataRoot, gameSettings.PreferredGameDataFolderPath))
            {
                string preferredManagedPath = gameSettings.PreferredGameDataFolderPath;
                Exception managedRecoveryError = null;
                yield return RunResourceOperationAsync(_ =>
                {
                    GameDataLocationManager.RecoverManagedSlotIfNeeded(
                        persistentDataRoot,
                        preferredManagedPath,
                        path => InitializeImportedCpkFileSystem(path, crcHash, codepage));
                    return null;
                }, CancellationToken.None, (_, error) => managedRecoveryError = error);
                if (InitializationRetired)
                {
                    yield break;
                }
                if (managedRecoveryError != null)
                {
                    EngineLogger.LogWarning($"Managed game data override recovery failed: {managedRecoveryError}");
                }
            }

            var openSystemPicker = OriginalDocumentPicker.CreateGameDataFolderFactory();
            if (gameDataFolderSearchLocations.Count == 0 && openSystemPicker == null)
            {
                loadingText.text = "找不到游戏数据目录，请检查存储权限。";
                EngineLogger.LogError("No game data folder search locations found");
                yield break;
            }

            string pickedDuringStartup = null;
            while (gameDataFolderSearchLocations.Count > 0 || openSystemPicker != null)
            {
                if (InitializationRetired)
                {
                    yield break;
                }

                if (gameDataFolderSearchLocations.Count == 0)
                {
                    GameDataLocationManager.ManagedImportResult imported = null;
                    string[] protectedPaths = { gameSettings.PreferredGameDataFolderPath, gameSettings.GameDataFolderPath };
                    var picker = new StartupGameDataPicker();
                    using var cleanup = _resourceImportCancellation.Token.Register(() =>
                        GameDataLocationManager.ScheduleAbandonedManagedSlotCleanup(picker.ImportTask, persistentDataRoot, protectedPaths));
                    yield return picker.Pick(openSystemPicker,
                        (source, token) =>
                        {
                            imported = GameDataLocationManager.ImportFromStagedSelection(source, persistentDataRoot,
                                protectedPaths, path => InitializeImportedCpkFileSystem(path, crcHash, codepage), token);
                            return imported.InstalledPath;
                        },
                        message => loadingText.text = message, StartupNotice.Pressed, _resourceImportCancellation.Token);

                    if (InitializationRetired)
                        yield break;
                    if (imported == null)
                    {
                        // The user may have added a local copy in Files while the picker was open.
                        gameDataFolderSearchLocations = new Queue<string>(gameSettings.GetGameDataFolderSearchLocations());
                        loadingText.text = "正在重新查找游戏数据……";
                        continue;
                    }

                    pickedDuringStartup = imported.InstalledPath;
                    gameDataFolderSearchLocations.Enqueue(pickedDuringStartup);
                    cpkFileSystem = imported.FileSystem;
                }

                string gameDataFolderPath = gameDataFolderSearchLocations.Dequeue();
                Exception exception = null;

                if (cpkFileSystem == null)
                {
                    yield return InitFileSystemAsync(gameDataFolderPath,
                    crcHash, codepage, (fileSystem, ex) =>
                    {
                        cpkFileSystem = fileSystem;
                        exception = ex;
                    });
                }

                if (InitializationRetired)
                {
                    yield break;
                }

                if (cpkFileSystem != null) // Init file system successfully
                {
                    bool fromExplicitPick = !string.IsNullOrEmpty(pickedDuringStartup) &&
                        gameSettings.AreSameDirectoryPath(gameDataFolderPath, pickedDuringStartup);
                    if (openSystemPicker != null && fromExplicitPick)
                    {
                        if (!gameSettings.TrySaveStartupImport(gameDataFolderPath, out Exception saveError))
                        {
                            EngineLogger.LogWarning($"Unable to persist imported data location: {saveError}");
                            cpkFileSystem = null;
                            pickedDuringStartup = null;
                            string[] preserved = { gameSettings.PreferredGameDataFolderPath, gameSettings.GameDataFolderPath };
                            yield return RunResourceOperationAsync(_ =>
                            {
                                GameDataLocationManager.DeleteAbandonedManagedSlot(persistentDataRoot, gameDataFolderPath, preserved);
                                return null;
                            }, CancellationToken.None, (_, _) => { });
                            if (InitializationRetired)
                                yield break;
                            loadingText.text = "无法保存数据路径，请检查可用空间后轻触屏幕重试。";
                            do
                            {
                                yield return null;
                            }
                            while (!InitializationRetired && !StartupNotice.Pressed());
                            gameDataFolderSearchLocations = new Queue<string>(gameSettings.GetGameDataFolderSearchLocations());
                            continue;
                        }
                    }
                    else
                    {
                        gameSettings.RecordLoadedGameDataFolderPath(gameDataFolderPath, fromExplicitPick);
                        gameSettings.SaveSettings();
                    }
                    ServiceLocator.Instance.Register<ICpkFileSystem>(cpkFileSystem);

                    string[] protectedManagedPaths =
                    {
                        gameSettings.EffectiveGameDataFolderPath,
                        gameSettings.PreferredGameDataFolderPath,
                        gameSettings.GameDataFolderPath,
                    };
                    yield return RunResourceOperationAsync(_ =>
                    {
                        GameDataLocationManager.PruneUnusedManagedCopies(persistentDataRoot, protectedManagedPaths);
                        return null;
                    }, CancellationToken.None, (_, pruneError) =>
                    {
                        if (pruneError != null)
                        {
                            EngineLogger.LogWarning($"Unable to prune unused managed game data copies: {pruneError}");
                        }
                    });
                    if (InitializationRetired)
                    {
                        yield break;
                    }

                    break; // Stop searching when file system is initialized successfully
                }

                // If file system is not initialized successfully, retry with next search
                // location when there is any
                if (gameDataFolderSearchLocations.Count > 0 || openSystemPicker != null)
                    continue;

                if (exception != null)
                    EngineLogger.LogWarning($"Unable to load game data: {exception.Message}");

                string reason = string.IsNullOrEmpty(pickedDuringStartup) ? null : exception switch
                {
                    DirectoryNotFoundException => "所选目录不存在。",
                    FileNotFoundException => "所选目录缺少游戏数据文件。",
                    UnauthorizedAccessException => "没有权限读取所选目录。",
                    _ => "无法加载所选目录，请确认数据完整且属于当前作品。"
                };
                string userPickedGameDataFolderPath = null;
                while (string.IsNullOrEmpty(userPickedGameDataFolderPath))
                {
                    if (reason != null)
                    {
                        loadingText.text = reason + "\n点击屏幕、按空格或手柄确认键重新选择。";
                        do
                        {
                            yield return null;
                        }
                        while (!InitializationRetired && !StartupNotice.Pressed());
                        if (InitializationRetired)
                            yield break;
                    }
                    yield return WaitForUserToPickGameDataFolderAsync(crcHash, codepage, (path, imported, error) =>
                    {
                        userPickedGameDataFolderPath = path;
                        cpkFileSystem = imported;
                        exception = error;
                    });

                    if (InitializationRetired || exception is OperationCanceledException)
                    {
                        yield break;
                    }

                    reason = "尚未选择游戏数据目录。";
                }

                pickedDuringStartup = userPickedGameDataFolderPath;
                gameDataFolderSearchLocations.Enqueue(userPickedGameDataFolderPath);
                loadingText.text = "正在重新加载游戏数据...";
                yield return null;
            }

            // Create and register IFileReader<T> instances using reflection
            Assembly[] loadedAssemblies = CurrentAssemblies.GetLoadedAssemblies().ToArray();
            foreach (Assembly assembly in loadedAssemblies)
            {
                // Get all types that implement any version of IFileReader<>
                IEnumerable<Type> fileReaderTypes = assembly.GetTypes().Where(type =>
                    type.GetInterfaces().Any(_ => _.IsGenericType && _.GetGenericTypeDefinition() == typeof(IFileReader<>)));

                foreach (Type readerType in fileReaderTypes)
                {
                    Type fileType = readerType.GetInterfaces()
                        .First(_ => _.GetGenericTypeDefinition() == typeof(IFileReader<>)).GetGenericArguments()[0];
                    ServiceLocator.Instance.GetType()
                        .GetMethod(nameof(ServiceLocator.Instance.Register))!
                        .MakeGenericMethod(typeof(IFileReader<>).MakeGenericType(fileType))
                        .Invoke(ServiceLocator.Instance, new[] { Activator.CreateInstance(readerType) });
                }
            }

            loadingText.text = "正在初始化游戏资源...";
            yield return null; // Wait for next frame to make sure the text is updated
            if (InitializationRetired)
            {
                yield break;
            }

            // Init TextureFactory
            ITextureFactory textureFactory = new UnityTextureFactory();
            ServiceLocator.Instance.Register<ITextureFactory>(textureFactory);

            // Init TextureLoaderFactory
            TextureLoaderFactory textureLoaderFactory = new();
            ServiceLocator.Instance.Register<ITextureLoaderFactory>(textureLoaderFactory);

            // Init MaterialFactory
            IMaterialFactory materialFactory = new UnityMaterialFactory();
            ServiceLocator.Instance.Register<IMaterialFactory>(materialFactory);

            // Init command related services
            SceCommandTypeResolver sceCommandTypeResolver = new SceCommandTypeResolver();
            sceCommandTypeResolver.Init();
            ServiceLocator.Instance.Register<ISceCommandTypeResolver>(sceCommandTypeResolver);

            SceCommandParser sceCommandParser = new SceCommandParser(sceCommandTypeResolver);
            ServiceLocator.Instance.Register<ISceCommandParser>(sceCommandParser);

            SceCommandPreprocessor sceCommandPreprocessor = new SceCommandPreprocessor();
            sceCommandPreprocessor.Init(loadedAssemblies);
            ServiceLocator.Instance.Register<ISceCommandPreprocessor>(sceCommandPreprocessor);

            // Init scene object factory
            SceneObjectFactory sceneObjectFactory = new SceneObjectFactory();
            sceneObjectFactory.Init();
            ServiceLocator.Instance.Register<ISceneObjectFactory>(sceneObjectFactory);

            loadingText.text = "正在准备游戏...";
            yield return null;
            if (InitializationRetired)
                yield break;
            _battleStartupCache = new BattleStartupCache(cpkFileSystem.GetRootPath(), codepage, _resourceImportCancellation.Token);
            BattleEditor.BattlePreview.WarmUp();
            if (gameSettings.EnhancedGraphicsActive)
                Rendering.Toon.ToonSceneLighting.WarmUp();
            while (!InitializationRetired && !_battleStartupCache.IsCompleted)
                yield return null;
            if (InitializationRetired)
                yield break;
            try
            {
                _battleStartupCache.EnsureCompleted();
            }
            catch (Exception error)
            {
                loadingText.text = "游戏数据准备失败，请检查数据文件后重新启动。";
                EngineLogger.LogError($"Battle startup data could not be loaded: {error}");
                yield break;
            }

            if (!packWarmUp.IsCompleted)
            {
                loadingText.text = "正在准备插件...";
                while (!packWarmUp.IsCompleted && !InitializationRetired)
                    yield return null;
                if (InitializationRetired)
                    yield break;
            }

            // Active retries missing packs on demand. Optional packs must not block game startup.
            if (packWarmUp.IsFaulted)
                EngineLogger.LogWarning($"Plugin warm-up failed: {packWarmUp.Exception.GetBaseException().Message}");

            loadingText.text = $"正在启动 {GameConstants.AppNameCNShort}...";
            yield return null; // Wait for next frame to make sure the text is updated
            if (InitializationRetired)
            {
                yield break;
            }

            // Only create materials and register the provider once startup can hand them to Pal3.
            var materials = new GameMaterialManager(materialFactory, gameSettings.EnhancedGraphicsActive);
            GameResourceProvider provider;
            try
            {
                provider = new GameResourceProvider(cpkFileSystem, textureLoaderFactory, textureFactory, materials, gameSettings);
            }
            catch (Exception error)
            {
                materials.Dispose();
                loadingText.text = "游戏资源初始化失败，请检查数据文件后重新启动。";
                EngineLogger.LogError($"Game resources could not be loaded: {error}");
                yield break;
            }
            ServiceLocator.Instance.Register(provider);

            // Keep ownership through the last yield so retiring startup can still release it.
            ServiceLocator.Instance.Register(_battleStartupCache);
            _battleStartupCache = null;
            EngineLogger.Log("Game resources initialized");

            // Instantiate starting component
            GameObject startingGameObject = Instantiate(startingComponent, null);
            startingGameObject.name = startingComponent.name;

            // Pal3 now handles low-memory notifications. Keep the completed cache.
            StopMonitoringPackMemory();
            ReleaseImportCancellation();
            // Keep the loading layer behind the first frame until Pal3.Start creates the title.
            yield return null;
            FinalizeInit();
        }

        private IEnumerator WaitForUserToPickGameDataFolderAsync(Crc32Hash crcHash, int codepage,
            Action<string, ICpkFileSystem, Exception> callback)
        {
            Exception lastError = null;
            while (true)
            {
                if (InitializationRetired)
                {
                    callback(null, null, new OperationCanceledException("Resource initializer was disabled."));
                    yield break;
                }

                string selectedPath = null;
                bool done = false;
                _pickerActions = new PlayerInputActions();
                _pickerInput = new InputManager(_pickerActions);
                try
                {
                    GameFolderPicker.Show(null, page =>
                    {
                        if (page.Preview == LibraryPreview.Auto)
                            page.Preview = LibraryPreview.Text;
                        if (_picker == null)
                            _picker = LibraryScreen.Create(transform, _pickerInput, default,
                                () => !done && !InitializationRetired,
#if PAL3
                                false,
#elif PAL3A
                                true,
#endif
                                page, StartupNotice.BackgroundColor);
                        else
                            _picker.Show(page);
                    }, () => done = true, path =>
                    {
                        selectedPath = path;
                        done = true;
                    });
                    while (!done && !InitializationRetired)
                        yield return null;
                }
                finally
                {
                    ClosePicker();
                }

                if (InitializationRetired)
                {
                    callback(null, null, new OperationCanceledException("Resource initializer was disabled."));
                    yield break;
                }

                if (string.IsNullOrEmpty(selectedPath))
                {
                    callback(null, null, lastError);
                    yield break;
                }

#if !UNITY_EDITOR && UNITY_ANDROID
                // On Android 10+, the result is a content URI of the selected folder in
                // SAF (Storage Access Framework) format, so we need to copy it to the
                // persistent data path in order to use it with System.IO APIs
                if (FileBrowserHelpers.ShouldUseSAFForPath(selectedPath))
                {
                    string target = Path.Combine(Application.persistentDataPath, GameConstants.AppName);
                    var importer = new ResourceDirectoryImporter(target,
                        path => InitializeImportedCpkFileSystem(path, crcHash, codepage));
                    CancellationTokenSource cancellation = _resourceImportCancellation;
                    AndroidJavaObject copier = null;
                    try
                    {
                        copier = new AndroidJavaObject("com.jackil.pal3.ResourceDirectoryCopier", FileBrowserHelpers.Context);
                    }
                    catch (Exception error)
                    {
                        lastError = error;
                    }

                    ICpkFileSystem imported = null;
                    if (copier != null)
                    {
                        loadingText.text = "正在复制并检查游戏数据，请稍候（预计需要几分钟）...";
                        yield return RunResourceOperationAsync(token =>
                        {
                            AndroidJNI.AttachCurrentThread();
                            try
                            {
                                using (token.Register(() =>
                                {
                                    try
                                    {
                                        copier.Call("cancel");
                                    }
                                    catch (Exception error)
                                    {
                                        EngineLogger.LogWarning($"Unable to interrupt the resource provider; waiting for the copy worker: {error}");
                                    }
                                }))
                                {
                                    return importer.Import((stage, _) => copier.Call("copy", selectedPath, stage), token);
                                }
                            }
                            finally
                            {
                                copier.Dispose();
                                AndroidJNI.DetachCurrentThread();
                            }
                        }, cancellation.Token, (files, error) =>
                        {
                            imported = files;
                            lastError = error;
                        });
                    }

                    bool canceled = cancellation.IsCancellationRequested;
                    if (canceled || InitializationRetired)
                    {
                        callback(null, null, new OperationCanceledException("Resource initializer was disabled."));
                        yield break;
                    }

                    if (imported != null)
                    {
                        callback(target, imported, null);
                        yield break;
                    }

                    loadingText.text = "游戏数据复制或检查失败，原副本已保留。请检查空间、权限和数据完整性，再重新选择。";
                    EngineLogger.LogWarning($"Resource directory import failed: {lastError}");
                    yield return null;
                    continue;
                }
#endif

                callback(selectedPath, null, null);
                yield break;
            }
        }

        internal static IEnumerator RunResourceOperationAsync(Func<CancellationToken, ICpkFileSystem> operation,
            CancellationToken cancellationToken, Action<ICpkFileSystem, Exception> callback)
        {
            ICpkFileSystem result = null;
            Exception failure = null;
            Thread worker = new(() =>
            {
                try
                {
                    result = operation(cancellationToken);
                }
                catch (Exception error)
                {
                    failure = error;
                }
            })
            {
                IsBackground = true
            };
            worker.Start();
            while (worker.IsAlive)
            {
                yield return null;
            }

            worker.Join();
            callback(result, failure);
        }

        private void FinalizeInit()
        {
            foreach (Transform child in transform)
            {
                child.gameObject.Destroy();
            }

            // Since everything except for ServiceLocator will be destroyed,
            // we can just name the current game object as ServiceLocator
            gameObject.name = nameof(ServiceLocator);

            this.Destroy();
        }

        private IEnumerator InitFileSystemAsync(string gameDataFolderPath,
            Crc32Hash crcHash,
            int codepage,
            Action<ICpkFileSystem, Exception> callback)
        {
            ICpkFileSystem cpkFileSystem = null;
            string path = gameDataFolderPath;
            Exception exception = null;

            Thread fileSystemInitThread = new(() =>
            {
                try
                {
                    Stopwatch timer = Stopwatch.StartNew();
                    cpkFileSystem = InitializeImportedCpkFileSystem(path, crcHash, codepage);
                    EngineLogger.Log($"All CPK files mounted successfully in {timer.ElapsedMilliseconds} ms");
                }
                catch (Exception ex)
                {
                    exception = ex;
                }
                finally
                {
                    GC.Collect();
                }
            })
            {
                IsBackground = true,
                Priority = System.Threading.ThreadPriority.Highest
            };
            fileSystemInitThread.Start();

            while (fileSystemInitThread.IsAlive)
            {
                yield return null;
            }

            callback?.Invoke(cpkFileSystem, exception);
        }

        internal static ICpkFileSystem InitializeImportedCpkFileSystem(string gameRootPath, Crc32Hash crcHash, int codepage)
        {
            ICpkFileSystem files = InitializeCpkFileSystem(gameRootPath, crcHash, codepage);
            string database = FileConstants.CombatDataFolderVirtualPath + $"{GameConstants.AppName}_Softstar.gdb";
            using var reader = new SafeBinaryReader(files.ReadAllBytes(database));
            _ = new GdbFileReader().Read(reader, codepage);
            return files;
        }

        private static ICpkFileSystem InitializeCpkFileSystem(string gameRootPath, Crc32Hash crcHash, int codepage)
        {
            ICpkFileSystem cpkFileSystem = new CpkFileSystem(gameRootPath, crcHash, codepage);

            List<string> filesToMount = new()
            {
                FileConstants.BaseDataCpkFileRelativePath,
                FileConstants.MusicCpkFileRelativePath
            };

            foreach (string sceneCpkFileName in FileConstants.SceneCpkFileNames)
            {
                filesToMount.Add(FileConstants.GetSceneCpkFileRelativePath(sceneCpkFileName));
            }

#if PAL3A
            filesToMount.Add(FileConstants.ScnCpkFileRelativePath);
            filesToMount.Add(FileConstants.SceCpkFileRelativePath);
#endif

            foreach (string cpkFileRelativePath in filesToMount)
            {
                EngineLogger.Log($"Mounting CPK file: <{cpkFileRelativePath}>");
                cpkFileSystem.Mount(cpkFileRelativePath, codepage);
            }

            MountOptionalMovieCpks(cpkFileSystem, gameRootPath, codepage);

            return cpkFileSystem;
        }

        internal static IEnumerable<string> FindMovieArchiveCandidates(string gameRootPath)
        {
            var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true };
            string[] files = GameResourceProvider.GetMovieFolders(gameRootPath)
                .SelectMany(folder => GameResourceProvider.ReadMovieFolder(folder, options)
                    .Select(file => file.FullName)
                    .OrderByDescending(path => FileConstants.MovieCpkFileNames.Contains(Path.GetFileName(path), StringComparer.Ordinal))
                    .ThenBy(path => path, StringComparer.Ordinal))
                .ToArray();
            foreach (string cpkFileName in FileConstants.MovieCpkFileNames)
            {
                foreach (string path in files)
                    if (Path.GetFileName(path).Equals(cpkFileName, StringComparison.OrdinalIgnoreCase))
                        yield return Path.GetRelativePath(gameRootPath, path);
            }
        }

        private static void MountOptionalMovieCpks(ICpkFileSystem cpkFileSystem, string gameRootPath, int codepage)
        {
            var mounted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string relativePath in FindMovieArchiveCandidates(gameRootPath))
            {
                string name = Path.GetFileName(relativePath);
                if (mounted.Contains(name))
                    continue;
                try
                {
                    EngineLogger.Log($"Mounting optional movie CPK file: <{relativePath}>");
                    cpkFileSystem.Mount(relativePath, codepage);
                    mounted.Add(name);
                }
                catch (Exception ex)
                {
                    EngineLogger.LogWarning($"Failed to mount optional movie CPK <{relativePath}>: {ex.Message}");
                }
            }
        }
    }
}
