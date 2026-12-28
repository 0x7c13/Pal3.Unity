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
    using System.Threading;
    using Constants;
    using Data;
    using UI;
    using Engine.Services;
    using NUnit.Framework;
    using Settings;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {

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

    }
}
