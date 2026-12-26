// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using Constants;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using Core.Utilities;
    using Data;
    using Dev;
    using Engine.Services;
    using NUnit.Framework;
    using Settings;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator GameDataLocationSettingsFlowLoadingCancelWrongGameAndScreenshots()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            GameSettings settings = Get<GameSettings>();

            string previousPreferred = settings.PreferredGameDataFolderPath;
            string previousSaved = settings.GameDataFolderPath;
            float previousMusic = settings.MusicVolume;
            object previousOpenDocuments = Field(menu, "_openGameDataDocuments");
            object previousValidator = Field(menu, "_validateGameDataDirectory");
            object previousIsSaf = Field(menu, "_isAndroidSafPath");
            object previousCopySaf = Field(menu, "_copyAndroidSafDirectory");

            string tempRoot = Path.Combine(
                Path.GetTempPath(),
                "Pal3GameDataLocationPlayTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            string stagedValidDir = Path.Combine(tempRoot, "CustomMod_繁中版");
            string wrongGameDir = Path.Combine(tempRoot, "WrongGameData");
            CreatePlayModeSyntheticCpk(stagedValidDir, "MOD");
            Directory.CreateDirectory(Path.Combine(wrongGameDir, "scene"));
#if PAL3
            File.WriteAllBytes(Path.Combine(wrongGameDir, "scene", "SCN.CPK"), new byte[] { 1, 2, 3, 4 });
#elif PAL3A
            File.WriteAllBytes(Path.Combine(wrongGameDir, "scene", "T01.cpk"), new byte[] { 1, 2, 3, 4 });
#endif

            string installedManagedPath = null;
            Vector2Int captureSize = new(1280, 720);
            Action restoreSize = SetRenderSize(captureSize);
            try
            {
                yield return WaitForRenderSize(captureSize);

                // 1. Settings entry & layout fit + AFTER screenshot.
                menu.ShowMenu();
                Call(menu, "ShowNativeSettings");
                yield return null;
                AssertVisibleControlsFit(View(), "Settings");
                AssertExtraSettingsPageHasNoDuplicateAudioSlidersAndCompactLayout("GameData Settings 1280x720");
                yield return Activate(ButtonFor("游戏"), "mouse");
                Assert.That(
                    View().Selectables.OfType<Button>().Any(b => b.name.StartsWith("原版数据文字版本：", StringComparison.Ordinal)),
                    Is.True,
                    "Data language version button must be visible on all platforms.");
                yield return Activate(ButtonFor("数据与存档"), "mouse");
                Button dataEntry = ButtonFor("游戏资源：管理资源目录");
                Assert.That(dataEntry, Is.Not.Null);
                yield return CaptureSettingsNativeFrame(captureSize, "F07-SettingsEntry-1280x720");
                yield return CaptureSettingsNativeFrame(captureSize, "F10-Settings-no-audio-1280x720");

                // Inject external folder picker seam (simulating iOS Files App flow) and synthetic validator.
                GameDataLocationFakeRequest activeRequest = null;
                typeof(MainMenu).GetField("_openGameDataDocuments", Members).SetValue(
                    menu,
                    (Func<OriginalDocumentKind, IOriginalDocumentRequest>)(kind =>
                    {
                        Assert.That(kind, Is.EqualTo(OriginalDocumentKind.GameDataFolder));
                        return activeRequest;
                    }));

                using var enteredWorker = new ManualResetEventSlim();
                using var releaseWorker = new ManualResetEventSlim();
                bool blockWorker = false;

                typeof(MainMenu).GetField("_validateGameDataDirectory", Members).SetValue(
                    menu,
                    (Func<string, ICpkFileSystem>)(path =>
                    {
                        if (blockWorker)
                        {
                            enteredWorker.Set();
                            if (!releaseWorker.Wait(TimeSpan.FromSeconds(10)))
                            {
                                throw new TimeoutException("Test validation barrier timed out.");
                            }
                        }

                        var crc = new Crc32Hash();
                        crc.Init();
                        var fs = new CpkFileSystem(path, crc, 936);
                        fs.Mount("proof.cpk", 936);
                        string payload = Encoding.ASCII.GetString(fs.ReadAllBytes("proof.cpk\\proof.bin"));
                        if (payload != "MOD")
                        {
                            throw new InvalidDataException("Unexpected synthetic payload.");
                        }

                        return fs;
                    }));

                // 2. Open Game Data Location page & verify status text + AFTER screenshot.
                yield return Activate(dataEntry, "mouse");
                yield return null;
                Assert.That(View().Title, Is.EqualTo("游戏数据目录"));
                AssertVisibleControlsFit(View(), "GameDataLocation");
                RectTransform gameDataContent = (RectTransform)View().Content;
                RectTransform gameDataPanel = OriginalDocumentsFindPanelRect();
                Button gameDataBack = ButtonFor("关闭选项");
                Button gameDataReset = View().Selectables.OfType<Button>()
                    .Single(b => b.name is "恢复默认" or "恢复内置数据");
                Rect closeRect = OriginalDocumentsTopDownRect(gameDataContent, (RectTransform)gameDataBack.transform);
                Assert.That(closeRect.yMin, Is.EqualTo(52).Within(1));
                Assert.That(closeRect.xMax, Is.EqualTo(748).Within(1));
                AssertFooterBottomPadding(gameDataContent, gameDataPanel, (RectTransform)gameDataReset.transform, "GameData Reset");
                NativeMenuLoadingIndicator gameDataIndicator = OriginalDocumentsFindLoadingIndicator();
                AssertLoadingIndicatorHasNoEnclosingFrame(gameDataIndicator, "GameData page");
                Rect gameDataBodyRect = OriginalDocumentsTopDownRect(
                    gameDataContent,
                    (RectTransform)View().Content.GetComponentsInChildren<ScrollRect>(true).Single().transform);
                Rect gameDataLoadingRect = OriginalDocumentsTopDownRect(gameDataContent, (RectTransform)gameDataIndicator.transform);
                Rect gameDataRow1Rect = OriginalDocumentsTopDownRect(gameDataContent, (RectTransform)ButtonFor("文件 App").transform);
                Rect gameDataRow2Rect = OriginalDocumentsTopDownRect(gameDataContent, (RectTransform)gameDataReset.transform);
                Assert.That(gameDataLoadingRect.yMin, Is.GreaterThanOrEqualTo(gameDataBodyRect.yMax),
                    "GameData loading indicator must not overlap body scroll rect.");
                Assert.That(gameDataRow1Rect.yMin, Is.GreaterThanOrEqualTo(gameDataLoadingRect.yMax),
                    "GameData row 1 buttons must not overlap loading indicator.");
                Assert.That(gameDataRow2Rect.yMin, Is.GreaterThanOrEqualTo(gameDataRow1Rect.yMax),
                    "GameData row 2 footer buttons must not overlap row 1 buttons.");
                string bodyText = View().Content.GetComponentsInChildren<TextMeshProUGUI>()
                    .Single(t => t.name == "Dialog body").text;
                Assert.That(bodyText, Does.Contain("当前生效："));
                Assert.That(bodyText, Does.Contain("下次加载："));
                yield return CaptureSettingsNativeFrame(captureSize, "F07-GameDataPage-1280x720");
                yield return CaptureSettingsNativeFrame(captureSize, "F10-GameData-page-1280x720");

                // 3. Slow off-main-thread import -> verify loading state, AFTER screenshot, and cancel preserving old choice.
                blockWorker = true;
                enteredWorker.Reset();
                releaseWorker.Reset();
                activeRequest = new GameDataLocationFakeRequest
                {
                    Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { stagedValidDir }),
                };

                yield return Activate(ButtonFor("文件 App"), "mouse");
                yield return Wait(() => enteredWorker.IsSet, "background game data import entered worker");
                yield return null;

                NativeMenuLoadingIndicator activeLoadingIndicator = OriginalDocumentsFindLoadingIndicator();
                Assert.That(activeLoadingIndicator, Is.Not.Null);
                Assert.That(activeLoadingIndicator.gameObject.activeInHierarchy, Is.True,
                    "Loading indicator must be visible during background copy/validation.");
                Assert.That(activeLoadingIndicator.StatusLabel.text, Does.Contain("正在导入并校验"),
                    "GameData loading status must describe import and validation.");
                AssertLoadingIndicatorHasNoEnclosingFrame(activeLoadingIndicator, "GameData loading");
                yield return OriginalDocumentsAssertSpinnerMovesWhilePaused(activeLoadingIndicator, "GameData loading");
                Assert.That(ButtonFor("关闭选项").IsInteractable(), Is.True,
                    "Cancel/Back button must stay interactable while loading.");
                yield return CaptureSettingsNativeFrame(captureSize, "F07-GameDataLoading-1280x720");
                yield return CaptureSettingsNativeFrame(captureSize, "F10-GameData-loading-1280x720");

                // Cancel while worker is still blocked.
                yield return Activate(ButtonFor("关闭选项"), "touch");
                Assert.That(View().Title, Is.EqualTo("游戏设置"));
                releaseWorker.Set();
                yield return Wait(() => activeRequest.Disposals == 1, "cancelled native request releases after worker exits");
                Assert.That(settings.PreferredGameDataFolderPath, Is.EqualTo(previousPreferred),
                    "Cancelling during loading must preserve the old preference.");

                // 4. Late callback / menu hide isolation: closing menu mid-import must never publish preference.
                enteredWorker.Reset();
                releaseWorker.Reset();
                activeRequest = new GameDataLocationFakeRequest
                {
                    Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { stagedValidDir }),
                };
                Call(menu, "ShowNativeGameDataSettings");
                yield return null;
                yield return Activate(ButtonFor("文件 App"), "mouse");
                yield return Wait(() => enteredWorker.IsSet, "second background import entered worker");
                menu.HideMenu();
                releaseWorker.Set();
                yield return Wait(() => activeRequest.Disposals == 1, "closed menu releases request after worker exits");
                yield return null;
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(settings.PreferredGameDataFolderPath, Is.EqualTo(previousPreferred),
                    "Late worker completion after menu hide must never publish preferred path.");

                // 5. Wrong-game / invalid directory rejection preserves old settings and shows clear variant error dialog.
                blockWorker = false;
                object syntheticValidator = Field(menu, "_validateGameDataDirectory");
                typeof(MainMenu).GetField("_validateGameDataDirectory", Members).SetValue(menu, null);
                menu.ShowMenu();
                Call(menu, "ShowNativeGameDataSettings");
                yield return null;
                Pal3.Instance.StartCoroutine((IEnumerator)Call(menu, "ProcessPickedGameDataFolder", wrongGameDir));
                yield return Wait(() => View().Title == "校验失败", "wrong game directory rejected with failure dialog");
                string wrongGameDialogText = View().Content.GetComponentsInChildren<TextMeshProUGUI>()
                    .Single(t => t.name == "Dialog body").text;
#if PAL3
                Assert.That(wrongGameDialogText, Does.Contain("仙剑奇侠传三外传"));
#elif PAL3A
                Assert.That(wrongGameDialogText, Does.Contain("仙剑奇侠传三"));
#endif
                Assert.That(settings.PreferredGameDataFolderPath, Is.EqualTo(previousPreferred),
                    "Invalid/wrong-game selection must preserve previous preference.");
                yield return null; // Newly rebuilt dialog graphics must register before pointer hit-testing.
                yield return Activate(ButtonFor("确定"), "mouse");
                Assert.That(View().Title, Is.EqualTo("游戏数据目录"));
                typeof(MainMenu).GetField("_validateGameDataDirectory", Members).SetValue(menu, syntheticValidator);

                // 6. Successful validation publishes distinct managed versioned copy & shows restart notice + AFTER screenshot.
                activeRequest = new GameDataLocationFakeRequest
                {
                    Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { stagedValidDir }),
                };
                yield return Activate(ButtonFor("文件 App"), "mouse");
                yield return Wait(
                    () => !string.IsNullOrEmpty(settings.PreferredGameDataFolderPath) &&
                          ButtonFor("确定") != null,
                    "validated game data directory published with restart notice");

                installedManagedPath = settings.PreferredGameDataFolderPath;
                Assert.That(GameDataLocationManager.IsManagedOverridePath(settings.PersistentDataRoot, installedManagedPath), Is.True);
                Assert.That(settings.AreSameDirectoryPath(installedManagedPath, settings.EffectiveGameDataFolderPath), Is.False,
                    "Managed copy must be isolated in a distinct versioned directory from the active open root.");
                string noticeBody = View().Content.GetComponentsInChildren<TextMeshProUGUI>()
                    .Single(t => t.name == "Dialog body").text;
                Assert.That(noticeBody, Does.Contain("重新加载后生效"));
                yield return CaptureSettingsNativeFrame(captureSize, "F07-GameDataRestartNotice-1280x720");

                yield return null; // Newly rebuilt dialog graphics must register before pointer hit-testing.
                yield return Activate(ButtonFor("确定"), "mouse");
                Assert.That(View().Title, Is.EqualTo("游戏数据目录"));
                string updatedBody = View().Content.GetComponentsInChildren<TextMeshProUGUI>()
                    .Single(t => t.name == "Dialog body").text;
                Assert.That(updatedBody, Does.Contain("重新加载后生效"));

                // 7. Reset-to-default clears PreferredGameDataFolderPath & GameDataFolderPath and survives SaveSettings.
                Button resetButton = View().Selectables.OfType<Button>()
                    .Single(b => b.name is "恢复默认" or "恢复内置数据");
                Assert.That(resetButton.interactable, Is.True);
                yield return Activate(resetButton, "mouse");
                yield return Wait(() => ButtonFor("确定") != null, "reset confirmation notice shown");
                Assert.That(settings.PreferredGameDataFolderPath, Is.Empty);
                Assert.That(settings.GameDataFolderPath, Is.Empty);
                settings.MusicVolume = 0f;
                settings.SaveSettings();
                Assert.That(PlayerPrefs.HasKey(SettingsBase.PreferredGameDataFolderPathKey), Is.False);
                Assert.That(PlayerPrefs.HasKey(nameof(GameSettings.GameDataFolderPath)), Is.False);
                yield return null; // Newly rebuilt dialog graphics must register before pointer hit-testing.
                yield return Activate(ButtonFor("确定"), "mouse");

                // Also verify Android SAF copy seam runs off main thread and supports cancellation cleanly.
                bool safCancelled = false;
                using var safEntered = new ManualResetEventSlim();
                typeof(MainMenu).GetField("_isAndroidSafPath", Members).SetValue(
                    menu, (Func<string, bool>)(p => p.StartsWith("content://", StringComparison.Ordinal)));
                typeof(MainMenu).GetField("_copyAndroidSafDirectory", Members).SetValue(
                    menu,
                    (Action<string, string, CancellationToken>)((uri, stage, token) =>
                    {
                        safEntered.Set();
                        token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
                        safCancelled = token.IsCancellationRequested;
                        token.ThrowIfCancellationRequested();
                    }));

                Pal3.Instance.StartCoroutine((IEnumerator)Call(menu, "ProcessPickedGameDataFolder", "content://com.android.externalstorage/tree/primary%3APAL3"));
                yield return Wait(() => safEntered.IsSet, "SAF copy seam entered background worker");
                yield return Activate(ButtonFor("关闭选项"), "touch");
                yield return Wait(() => safCancelled, "SAF worker observed cancellation");
                Assert.That(settings.PreferredGameDataFolderPath, Is.Empty);
                AssertQaAudioMuted();
            }
            finally
            {
                restoreSize();
                typeof(MainMenu).GetField("_openGameDataDocuments", Members).SetValue(menu, previousOpenDocuments);
                typeof(MainMenu).GetField("_validateGameDataDirectory", Members).SetValue(menu, previousValidator);
                typeof(MainMenu).GetField("_isAndroidSafPath", Members).SetValue(menu, previousIsSaf);
                typeof(MainMenu).GetField("_copyAndroidSafDirectory", Members).SetValue(menu, previousCopySaf);

                if (string.IsNullOrEmpty(previousPreferred))
                {
                    PlayerPrefs.DeleteKey(SettingsBase.PreferredGameDataFolderPathKey);
                }
                else
                {
                    settings.SetPreferredGameDataFolderPath(previousPreferred);
                }

                settings.GameDataFolderPath = previousSaved;
                settings.MusicVolume = previousMusic;
                settings.SaveSettings();
                menu.HideMenu();

                if (!string.IsNullOrEmpty(installedManagedPath))
                {
                    GameDataLocationManager.DeleteAbandonedManagedSlot(
                        settings.PersistentDataRoot,
                        installedManagedPath,
                        new[] { settings.EffectiveGameDataFolderPath });
                }

                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator GameDataLocationPersistenceFailureShowsErrorCleansAbandonedCopyAndAllowsRetry()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            GameSettings originalSettings = (GameSettings)Field(menu, "_gameSettings");
            object previousOpenDocuments = Field(menu, "_openGameDataDocuments");
            object previousValidator = Field(menu, "_validateGameDataDirectory");

            string tempRoot = Path.Combine(
                Path.GetTempPath(),
                "Pal3GameDataFaultPlayTest_" + Guid.NewGuid().ToString("N"));
            string tempPersistent = Path.Combine(tempRoot, "Persistent");
            string tempStreaming = Path.Combine(tempRoot, "StreamingAssets");
            string stagedValidDir = Path.Combine(tempRoot, "ModCandidate");
            Directory.CreateDirectory(tempPersistent);
            Directory.CreateDirectory(tempStreaming);
            CreatePlayModeSyntheticCpk(stagedValidDir, "MOD");

            var faultyStore = new FaultInjectedPlayModeKeyValueStore();
            using var isolatedSettings = new GameSettings(
                faultyStore,
                tempStreaming,
                tempPersistent,
                RuntimePlatform.IPhonePlayer);
            isolatedSettings.InitOrLoadSettings();
            isolatedSettings.RecordLoadedGameDataFolderPath(originalSettings.EffectiveGameDataFolderPath);

            try
            {
                typeof(MainMenu).GetField("_gameSettings", Members).SetValue(menu, isolatedSettings);
                GameDataLocationFakeRequest activeRequest = null;
                typeof(MainMenu).GetField("_openGameDataDocuments", Members).SetValue(
                    menu,
                    (Func<OriginalDocumentKind, IOriginalDocumentRequest>)(_ => activeRequest));
                typeof(MainMenu).GetField("_validateGameDataDirectory", Members).SetValue(
                    menu,
                    (Func<string, ICpkFileSystem>)(path =>
                    {
                        var crc = new Crc32Hash();
                        crc.Init();
                        var fs = new CpkFileSystem(path, crc, 936);
                        fs.Mount("proof.cpk", 936);
                        return fs;
                    }));

                menu.ShowMenu();
                Call(menu, "ShowNativeGameDataSettings");
                yield return null;

                // 1. Fail persistence during publication of a newly imported managed copy.
                faultyStore.FailCommit = () => new IOException("Simulated disk full on commit");
                activeRequest = new GameDataLocationFakeRequest
                {
                    Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { stagedValidDir }),
                };
                yield return Activate(ButtonFor("文件 App"), "mouse");
                yield return Wait(() => View().Title == "保存失败", "persistence failure shows save-error dialog");

                string failDialog = View().Content.GetComponentsInChildren<TextMeshProUGUI>()
                    .Single(t => t.name == "Dialog body").text;
                Assert.That(failDialog, Does.Contain("原有设置与游戏数据已保留"));
                Assert.That(isolatedSettings.PreferredGameDataFolderPath, Is.Empty);
                Assert.That(faultyStore.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string _), Is.False);

                string managedRoot = GameDataLocationManager.GetManagedOverridesRoot(tempPersistent);
                yield return Wait(
                    () => !Directory.Exists(managedRoot) || Directory.GetFileSystemEntries(managedRoot).Length == 0,
                    "abandoned managed copy is cleaned up after failed publication");

                // Dismiss dialog and close menu (HideMenu calls SaveSettings) -> must NOT publish failed choice.
                yield return null; // Newly rebuilt dialog graphics must register before pointer hit-testing.
                yield return Activate(ButtonFor("确定"), "mouse");
                Assert.That(View().Title, Is.EqualTo("游戏数据目录"));
                faultyStore.FailCommit = null;
                menu.HideMenu();
                Assert.That(isolatedSettings.PreferredGameDataFolderPath, Is.Empty);
                Assert.That(faultyStore.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string _), Is.False);

                // 2. Retry same folder after fault clears -> publishes cleanly.
                menu.ShowMenu();
                Call(menu, "ShowNativeGameDataSettings");
                yield return null;
                activeRequest = new GameDataLocationFakeRequest
                {
                    Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { stagedValidDir }),
                };
                yield return Activate(ButtonFor("文件 App"), "mouse");
                yield return Wait(
                    () => !string.IsNullOrEmpty(isolatedSettings.PreferredGameDataFolderPath) && ButtonFor("确定") != null,
                    "retrying same selection after fault clears succeeds");
                string publishedSlot = isolatedSettings.PreferredGameDataFolderPath;
                Assert.That(Directory.Exists(publishedSlot), Is.True);
                yield return null; // Newly rebuilt dialog graphics must register before pointer hit-testing.
                yield return Activate(ButtonFor("确定"), "mouse");

                // 3. Fail persistence during Reset -> shows error, preserves preference, HideMenu does not clear it.
                faultyStore.FailCommit = () => new IOException("Simulated commit failure on reset");
                Button resetButton = View().Selectables.OfType<Button>()
                    .Single(b => b.name is "恢复默认" or "恢复内置数据");
                yield return Activate(resetButton, "mouse");
                yield return Wait(() => View().Title == "保存失败", "reset persistence failure shows save-error dialog");
                Assert.That(isolatedSettings.AreSameDirectoryPath(isolatedSettings.PreferredGameDataFolderPath, publishedSlot), Is.True);
                yield return null; // Newly rebuilt dialog graphics must register before pointer hit-testing.
                yield return Activate(ButtonFor("确定"), "mouse");

                faultyStore.FailCommit = null;
                menu.HideMenu();
                Assert.That(isolatedSettings.AreSameDirectoryPath(isolatedSettings.PreferredGameDataFolderPath, publishedSlot), Is.True);
                Assert.That(faultyStore.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string _), Is.True);

                // 4. Retry Reset after fault clears -> succeeds.
                menu.ShowMenu();
                Call(menu, "ShowNativeGameDataSettings");
                yield return null;
                Button retryResetButton = View().Selectables.OfType<Button>()
                    .Single(b => b.name is "恢复默认" or "恢复内置数据");
                yield return Activate(retryResetButton, "mouse");
                yield return Wait(() => ButtonFor("确定") != null && View().Title == "游戏数据目录",
                    "retrying reset after fault clears succeeds");
                Assert.That(isolatedSettings.PreferredGameDataFolderPath, Is.Empty);
                Assert.That(faultyStore.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string _), Is.False);
                AssertQaAudioMuted();
            }
            finally
            {
                typeof(MainMenu).GetField("_gameSettings", Members).SetValue(menu, originalSettings);
                typeof(MainMenu).GetField("_openGameDataDocuments", Members).SetValue(menu, previousOpenDocuments);
                typeof(MainMenu).GetField("_validateGameDataDirectory", Members).SetValue(menu, previousValidator);
                menu.HideMenu();

                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        private sealed class GameRestartScope : IDisposable
        {
            private readonly InputSettings.BackgroundBehavior _background = InputSystem.settings.backgroundBehavior;
            private readonly InputSettings.EditorInputBehaviorInPlayMode _editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            private readonly bool _runInBackground = Application.runInBackground;
            private readonly bool _ignoreMessages = LogAssert.ignoreFailingMessages;
            private readonly string _preferred = ReadPath(SettingsBase.PreferredGameDataFolderPathKey);
            private readonly string _legacy = ReadPath(nameof(GameSettings.GameDataFolderPath));

            internal string DataRoot { get; } = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");

            internal GameRestartScope()
            {
                Assert.That(Directory.Exists(DataRoot), Is.True, $"Missing test data directory for {GameConstants.AppName}");
                PlayerPrefs.SetString(SettingsBase.PreferredGameDataFolderPathKey, DataRoot);
            }

            private static string ReadPath(string key) => PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;

            private static void RestorePath(string key, string value)
            {
                if (value == null)
                    PlayerPrefs.DeleteKey(key);
                else
                    PlayerPrefs.SetString(key, value);
            }

            public void Dispose()
            {
                InputSystem.settings.backgroundBehavior = _background;
                InputSystem.settings.editorInputBehaviorInPlayMode = _editorInput;
                Application.runInBackground = _runInBackground;
                LogAssert.ignoreFailingMessages = _ignoreMessages;
                // Startup also persists the selected directory under the legacy key.
                RestorePath(SettingsBase.PreferredGameDataFolderPathKey, _preferred);
                RestorePath(nameof(GameSettings.GameDataFolderPath), _legacy);
                PlayerPrefs.Save();
            }
        }

        private static IEnumerator RestartGameThroughNotices()
        {
            LogAssert.ignoreFailingMessages = true;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            NaturalOpeningKeyboard();

            // Dispose the running game while its services still exist. The
            // game and locator are separate persistent singletons, so
            // removing only the locator leaves the old game alive and
            // prevents the new scene's game from initializing.
            foreach (Pal3 runningGame in UnityEngine.Object.FindObjectsByType<Pal3>(
                FindObjectsInactive.Include))
            {
                UnityEngine.Object.Destroy(runningGame.gameObject);
            }

            yield return null;

            ServiceLocator existingLocator = UnityEngine.Object.FindAnyObjectByType<ServiceLocator>();
            if (existingLocator != null)
            {
                UnityEngine.Object.Destroy(existingLocator.gameObject);
                yield return null;
            }

            yield return LoadGameThroughNotices();
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator GameDataLocationRestartReloadsPreferredOverrideAheadOfLegacyPath()
        {
            using var restart = new GameRestartScope();
            string brokenLegacyPath = Path.Combine(
                Path.GetTempPath(),
                "Pal3BrokenLegacyRoot_" + Guid.NewGuid().ToString("N"));
            PlayerPrefs.SetString(nameof(GameSettings.GameDataFolderPath), brokenLegacyPath);
            PlayerPrefs.Save();

            yield return RestartGameThroughNotices();
            yield return null;
            yield return Wait(() => UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?
                .GetAllRegisteredServices().OfType<MainMenu>().FirstOrDefault()?.IsOpen == true,
                "restarted Game scene initialized from preferred override");

            MuteQaVideoPlayback();

            GameSettings reloadedSettings = Get<GameSettings>();
            reloadedSettings.MusicVolume = 0f;
            reloadedSettings.SfxVolume = 0f;
            GameResourceProvider reloadedResources = Get<GameResourceProvider>();
            Assert.That(reloadedSettings.AreSameDirectoryPath(reloadedResources.DataRoot, restart.DataRoot), Is.True);
            Assert.That(reloadedSettings.AreSameDirectoryPath(reloadedSettings.EffectiveGameDataFolderPath, restart.DataRoot), Is.True);
            Assert.That(reloadedSettings.AreSameDirectoryPath(reloadedSettings.PreferredGameDataFolderPath, restart.DataRoot), Is.True);
            AssertQaAudioMuted();
        }

        private static void CreatePlayModeSyntheticCpk(string directory, string value)
        {
            Directory.CreateDirectory(directory);
            var crc = new Crc32Hash();
            crc.Init();
            byte[] payload = Encoding.ASCII.GetBytes(value);
            byte[] name = Encoding.ASCII.GetBytes("proof.bin\0");
            using var file = File.Create(Path.Combine(directory, "proof.cpk"));
            using var writer = new BinaryWriter(file);
            writer.Write(0x1a545352u);
            writer.Write(1u);
            writer.Write(128u);
            writer.Write(256u);
            writer.Write(1u);
            writer.Write(1u);
            writer.Write(0u);
            writer.Write(128u);
            writer.Write(1u);
            writer.Write(1u);
            writer.Write(0u);
            writer.Write((uint)(256 + payload.Length + name.Length));
            writer.Write(new byte[80]);
            writer.Write(crc.Compute("proof.bin", 936));
            writer.Write(0x10001u);
            writer.Write(0u);
            writer.Write(256u);
            writer.Write((uint)payload.Length);
            writer.Write((uint)payload.Length);
            writer.Write((uint)name.Length);
            writer.Write(new byte[256 - 128 - 28]);
            writer.Write(payload);
            writer.Write(name);
        }

        private sealed class GameDataLocationFakeRequest : IOriginalDocumentRequest
        {
            internal OriginalDocumentSelection Result = new(OriginalDocumentStatus.Pending);
            private int _disposals;

            internal int Disposals => Volatile.Read(ref _disposals);

            public OriginalDocumentSelection Poll() => Result;

            public void Dispose() => Interlocked.Increment(ref _disposals);
        }

        private sealed class FaultInjectedPlayModeKeyValueStore : ITransactionalKeyValueStore
        {
            private readonly InMemoryKeyValueStore _inner = new();

            internal Func<Exception> FailCommit;

            public void Set<T>(string key, T value) => _inner.Set(key, value);

            public bool TryGet<T>(string key, out T value) => _inner.TryGet(key, out value);

            public void DeleteKey(string key) => _inner.DeleteKey(key);

            public void Commit()
            {
                Exception error = FailCommit?.Invoke();
                if (error != null)
                {
                    throw error;
                }

                _inner.Commit();
            }
        }
    }
}
