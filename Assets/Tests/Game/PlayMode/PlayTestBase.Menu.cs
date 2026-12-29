// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using Command;
    using Command.Extensions;
    using Constants;
    using Core.Command;
    using Core.Contract.Enums;
    using Engine.Services;
    using GameSystems.Battle;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Script.Waiter;
    using Settings;
    using UI;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public abstract partial class PlayTestBase
    {
        private protected sealed class WaiterCapture : IDisposable, ICommandExecutor<ScriptRunnerAddWaiterRequest>
        {
            internal IScriptRunnerWaiter LastWaiter
            {
                get;
                private set;
            }

            internal WaiterCapture()
            {
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(ScriptRunnerAddWaiterRequest command)
            {
                LastWaiter = command.Waiter;
            }

            public void Dispose()
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }

        private protected static void RestoreTeamState(
            TeamManager teamManager,
            IReadOnlyList<PlayerActorId> initialTeam,
            Dictionary<PlayerActorId, ElementPosition> savedPositions)
        {
            foreach (PlayerActorId actor in initialTeam)
            {
                if (!teamManager.IsActorInTeam(actor))
                {
                    teamManager.AddActor(actor);
                }
            }

            foreach (PlayerActorId current in teamManager.GetActorsInTeam().ToList())
            {
                if (!initialTeam.Contains(current))
                {
                    teamManager.RemoveActor(current);
                }
            }

            foreach (KeyValuePair<PlayerActorId, ElementPosition> pair in savedPositions)
            {
                teamManager.TrySetFormationPosition(pair.Key, pair.Value);
            }
        }

        private protected sealed class GameRestartScope : IDisposable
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

        private protected static IEnumerator RestartGameThroughNotices()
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

        private protected static IEnumerator EditorTask(Task task, bool invalid = false)
        {
            yield return Wait(() => task.IsCompleted, "save editor operation");
            if (invalid)
                Assert.That(task.Exception?.GetBaseException(), Is.TypeOf<InvalidDataException>());
            else
                task.GetAwaiter().GetResult();
        }

#if PAL3
        private protected sealed class ReplayPreferences : IDisposable
        {
            private readonly string[] _keys;
            private readonly bool[] _existed;
            private readonly int[] _values;

            internal ReplayPreferences()
            {
                string prefix = ((string)Field(Get<GameSettings>().Progress, "_prefix")).Replace(".Movie.", ".MiniGame.");
                _keys = Enumerable.Range(1, 3).Select(id => prefix + id).ToArray();
                _existed = _keys.Select(PlayerPrefs.HasKey).ToArray();
                _values = _keys.Select(key => PlayerPrefs.GetInt(key)).ToArray();
                foreach (string key in _keys)
                    PlayerPrefs.DeleteKey(key);
            }

            public void Dispose()
            {
                for (int index = 0; index < _keys.Length; index++)
                    if (_existed[index])
                        PlayerPrefs.SetInt(_keys[index], _values[index]);
                    else
                        PlayerPrefs.DeleteKey(_keys[index]);
                PlayerPrefs.Save();
            }
        }
#endif

#if PAL3A
        private protected sealed class TitleSaveSlotScope : IDisposable
        {
            private readonly string _directory = Path.Combine(Application.persistentDataPath, "Saves", "PAL3A");
            private readonly Dictionary<string, byte[]> _files;

            internal TitleSaveSlotScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                Directory.CreateDirectory(_directory);
                _files = Directory.GetFiles(_directory, "slot_99.save*").ToDictionary(path => path, File.ReadAllBytes);
                foreach (string path in _files.Keys)
                    File.Delete(path);
            }

            public void Dispose()
            {
                Get<MainMenu>().HideMenu();
                foreach (string path in Directory.GetFiles(_directory, "slot_99.save*"))
                    File.Delete(path);
                foreach (var file in _files)
                    File.WriteAllBytes(file.Key, file.Value);
            }
        }

        private protected static void AssertTitleState(TitleAchievementProgress actual, TitleAchievementProgress expected)
        {
            Assert.That(actual, Is.Not.Null);
            Assert.That(actual.MainFlags, Is.EqualTo(expected.MainFlags));
            Assert.That(actual.CombinedAttackFlags, Is.EqualTo(expected.CombinedAttackFlags));
            Assert.That(actual.Counters, Is.EqualTo(expected.Counters));
            Assert.That(actual.LatestTitleIndex, Is.EqualTo(expected.LatestTitleIndex));
            Assert.That(actual.GoldenStatue, Is.EqualTo(expected.GoldenStatue));
        }
#endif

        private protected static IEnumerator WaitForRenderSize(Vector2Int size)
        {
            for (int frame = 0; frame < 12; frame++)
            {
                if (Screen.width == size.x && Screen.height == size.y)
                {
                    yield return null;
                    yield break;
                }

                yield return null;
            }

            Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size),
                "GameView must settle to the exact requested native render size before capture.");
        }
    }
}
