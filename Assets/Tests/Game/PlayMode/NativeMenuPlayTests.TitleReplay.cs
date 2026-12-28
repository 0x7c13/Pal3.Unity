// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Data;
    using Audio;
    using Core.Command.SceCommands;
    using Dev;
    using GamePlay;
    using GameSystems.MiniGames;
    using GameSystems.Special;
    using NUnit.Framework;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class ReplayPreferences : IDisposable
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleReplayListOpensAndReopensWithMenuNavigationEnabled()
        {
            yield return NaturalOpeningBootToTitle();
            var menu = Get<MainMenu>();
            var title = (UI.Title.TitlePresenter)Field(menu, "_title");
            if (title.Intro)
                yield return NaturalOpeningKey(UnityEngine.InputSystem.Key.Enter);
            yield return Wait(() => (bool)Field(Field(menu, "_titleScreen"), "_choicesVisible"), "title choices");
            if (!title.Collection)
                yield return ClickTitleRow(UI.Title.TitleAction.Collection);

            for (int i = 0; i < 2; i++)
            {
                Assert.That(Get<global::Pal3.Game.Input.InputManager>().GetPlayerInputActions().UI.enabled, Is.True);
                yield return ClickTitleRow(UI.Title.TitleAction.Replay);
                var library = (UI.Toolkit.LibraryScreen)Field(menu, "_library");
                Assert.That(library, Is.Not.Null);
                Assert.That(library.CurrentPage.Rows.Count, Is.EqualTo(3));
                yield return NaturalOpeningKey(UnityEngine.InputSystem.Key.Escape);
                yield return Wait(() => Field(menu, "_titleScreen") != null, "return from replay list");
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleReplayStartupFailureDoesNotInvokeTheCompletedCallback()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            var menu = Get<MainMenu>();
            Get<GameSettings>().Progress.UnlockMiniGame(TitleMiniGame.Appraisal);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            using var failing = new TitleReplayManager(Get<GameResourceProvider>(), Get<GameStateManager>(), Get<ScriptManager>(),
                Get<Scene.SceneManager>(), Get<GameSystems.Team.TeamManager>(), Get<PlayerGamePlayManager>(), Get<SceneChallengeManager>(),
                Get<SaveManager>(), Get<AudioManager>(), Get<GameSettings>().Progress,
                (UnityEngine.EventSystems.EventSystem)Field(menu, "_eventSystem"), () => throw new System.IO.InvalidDataException("Expected startup fault"));
            int returned = 0;
            Assert.Throws<System.IO.InvalidDataException>(() => failing.Start(TitleMiniGame.Appraisal, () => returned++));
            Assert.That(returned, Is.Zero);
            Assert.That(failing.Active, Is.Null);
            Assert.That(failing.Runtime, Is.Null);
            Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleReplayStoryEntriesUnlockAllThreeAndSaveLoadMergesTheirFlags()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            var progress = Get<GameSettings>().Progress;
            var host = Get<MiniGameHost>();
            host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartAppraisalsCommand()));
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Appraisal), Is.True);
            host.Current.Close();
            host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartSkiCommand(0)));
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Ski), Is.True);
            host.Current.Close();
            Pal3.Instance.Execute(new MiniGameStartCaveExperienceCommand());
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Wolf), Is.True);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            yield return BootAndEnter();
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(2), Is.True);
            string prefix = ((string)Field(progress, "_prefix")).Replace(".Movie.", ".MiniGame.");
            for (int id = 1; id <= 3; id++)
                PlayerPrefs.DeleteKey(prefix + id);
            Assert.That(progress.MiniGameUnlockMask, Is.Zero);
            Assert.That(saves.TryLoadSlot(2, saves.GetSlotPreview(2).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "title flags restored with actual save");
            Assert.That(progress.MiniGameUnlockMask, Is.EqualTo(7));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleReplayResetCancelsAnOpenGameWithoutReopeningItsSelection()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            Get<GameSettings>().Progress.MergeMiniGames(7);
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            Call(menu, "StartTitleReplay", TitleMiniGame.Ski);
            Assert.That(menu.TitleReplays.Active, Is.Not.Null);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            yield return null;
            Assert.That(menu.TitleReplays.Active, Is.Null);
            Assert.That(Field(Get<Dev.MainMenu>(), "_titleScreen"), Is.Not.Null);
            Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);
            Assert.That(menu.TitleReplays.Runtime, Is.Null);
        }
    }
}
#endif
