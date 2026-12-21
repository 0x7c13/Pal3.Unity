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
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Data;
    using Audio;
    using Core.Command.SceCommands;
    using Dev;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using GameSystems.Special;
    using MiniGames;
    using NUnit.Framework;
    using Script;
    using Settings;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;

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

        private sealed class EndingObserver : IDisposable, ICommandExecutor<ScriptFinishedRunningNotification>,
            ICommandExecutor<UIDisplayNoteCommand>
        {
            private readonly uint _id;
            private readonly string _note;
            internal bool Finished;
            internal bool ShowedResult;

            internal EndingObserver(bool caught)
            {
                _id = caught ? 1004u : 1005u;
                _note = caught ? "游戏胜利！" : "游戏失败！";
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (command.ScriptId == _id && !command.IsCanceled)
                    Finished = true;
            }

            public void Execute(UIDisplayNoteCommand command) => ShowedResult |= command.Note == _note;

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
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
                Get<SaveManager>(), Get<AudioManager>(), Get<GameSettings>().Progress, (TMPro.TMP_FontAsset)Field(menu, "_menuFont"),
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
        public IEnumerator TitleReplayCardsLaunchAppraisalAndSkiAndReturnWithoutStoryRewards()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            yield return Activate(ButtonFor("把臂同游"), "pad");
            Assert.That(View().Title, Is.EqualTo("把臂同游"));
            foreach (string label in new[] { "山洞之狼", "古董鉴定", "滑雪" })
                Assert.That(View().Selectables.OfType<UnityEngine.UI.Button>()
                    .Single(button => button.GetComponent<NativeMenuControl>().Label == label).interactable, Is.False);
            Call(menu, "StartTitleReplay", TitleMiniGame.Wolf);
            Assert.That(menu.TitleReplays.Active, Is.Null);
            Capture(View(), "TitleReplay-locked");
            Get<GameSettings>().Progress.MergeMiniGames(7);
            Call(menu, "ShowNativeTitleReplays");
            Capture(View(), "TitleReplay-unlocked");
            foreach (var game in new[] { TitleMiniGame.Appraisal, TitleMiniGame.Ski })
            {
                string label = game == TitleMiniGame.Appraisal ? "古董鉴定" : "滑雪";
                yield return Activate(ButtonFor(label), "pad");
                Assert.That(ButtonFor("开始游戏").interactable, Is.True);
                Assert.That(ButtonFor("开始游戏").GetComponentsInChildren<TMPro.TextMeshProUGUI>()
                    .Any(text => text.text == "开始游戏"), Is.True);
                Capture(View(), "TitleReplay-start-" + game);
                yield return Activate(ButtonFor("开始游戏"), "pad");
                var replay = menu.TitleReplays;
                Assert.That(replay.Active, Is.EqualTo(game));
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(Get<SaveManager>().CanSave(), Is.False);
                var screen = replay.Runtime.Current;
                if (game == TitleMiniGame.Ski)
                    screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                yield return Wait(() => screen.IsReady, "title minigame input");
                Assert.That(screen.Context.Economy, Is.TypeOf<global::Pal3.MiniGames.MiniGameSandboxState>());
                if (game == TitleMiniGame.Ski)
                {
                    if (!SkiNativeSession(screen).State.CanAcceptModal)
                    {
                        screen.Cancel();
                        Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Instructions));
                        yield return Pal3MiniGameSoundsFrame(screen);
                        yield return Pal3MiniGameSoundsFrame(screen, .625f);
                    }
                    screen.Cancel(); // Native Escape after the intro gate acknowledges and starts the run.
                    Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Running));
                    screen.Cancel();
                    yield return SkiNativeShowResult(screen, finishInCourseTick: false);
                    yield return SkiNativeResultReady(screen);
                    screen.Cancel();
                }
                else
                {
                    screen.Cancel();
                    screen.Cancel();
                }
                yield return Wait(() => replay.Active == null && menu.IsOpen, "minigame returns to title selection");
                yield return null;
                Assert.That(View().Title, Is.EqualTo("把臂同游"));
                Assert.That(Get<InventoryManager>().GetAllItems(), Is.Empty);
                Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);
                Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
            }
            yield return Activate(ButtonFor("返回标题"), "pad");
            Assert.That(View().Title, Is.EqualTo("标题"));
            yield return Activate(ButtonFor("旧的回忆"), "pad");
            yield return WaitForSaveRows();
            string loadPage = View().Title;
            Assert.That(loadPage, Is.EqualTo("读取进度").Or.EqualTo("自动存档"));
            yield return Activate(ButtonFor("设置"), "pad");
            Assert.That(View().Title, Is.EqualTo("游戏设置"));
            yield return Activate(ButtonFor("关闭设置"), "pad");
            Assert.That(View().Title, Is.EqualTo(loadPage));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleReplayWolfUsesBothNativeTitleEndingsAndNeverAwardsStoryItems()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            Get<GameSettings>().Progress.UnlockMiniGame(TitleMiniGame.Wolf);
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            var challenge = Get<SceneChallengeManager>();
            foreach (bool caught in new[] { true, false })
            {
                Call(menu, "ShowNativeTitleReplays");
                Call(menu, "ShowNativeReplayStart", TitleMiniGame.Wolf);
                Call(menu, "StartTitleReplay", TitleMiniGame.Wolf);
                yield return Wait(() => Get<Scene.SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("m18", "_b") == true &&
                    Get<ScriptManager>().GetNumberOfRunningScripts() == 0 && Get<GameStateManager>().GetCurrentState() == GameState.Gameplay,
                    "wolf cave initialized");
                yield return null;
                Assert.That(menu.TitleReplays.Active, Is.EqualTo(TitleMiniGame.Wolf));
                var pixels = ScreenEffectsPlayTests.CaptureCamera(UnityEngine.Camera.main, "TitleReplay-wolf");
                Assert.That(pixels.Count(pixel => pixel.r + pixel.g + pixel.b > 60), Is.GreaterThan(10000));
                if (caught)
                {
                    var protagonist = Get<Scene.SceneManager>().GetCurrentScene().GetActorGameEntity(0);
                    Vector3 before = protagonist.Transform.Position;
                    foreach (Key direction in new[] { Key.UpArrow, Key.RightArrow, Key.DownArrow, Key.LeftArrow })
                    {
                        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(direction));
                        for (int frame = 0; frame < 8; frame++)
                            yield return null;
                        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                        yield return null;
                        if (Vector3.Distance(before, protagonist.Transform.Position) > .01f)
                            break;
                    }
                    Assert.That(Vector3.Distance(before, protagonist.Transform.Position), Is.GreaterThan(.01f));
                }
                Assert.That(Get<SaveManager>().CanSave(), Is.False);
                Assert.That(Get<SaveManager>().SaveGameStateToSlot(2), Is.False);
                Assert.That(Get<PlayerGamePlayManager>().IsTitleReplay, Is.True);
                using var ending = new EndingObserver(caught);
                if (caught)
                {
                    var scene = Get<Scene.SceneManager>().GetCurrentScene();
                    Vector2Int tile = scene.GetActorGameEntity(1).GetComponent<ActorMovementController>().GetTilePosition();
                    Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
                    challenge.Update(0);
                }
                else
                {
                    var state = challenge.Capture();
                    state.Elapsed = 60;
                    challenge.Restore(state);
                    challenge.Update(0);
                }
                Assert.That(((PalScriptRunner)Field(challenge, "_callback")).ScriptId, Is.EqualTo(caught ? 96 : 95));
                Assert.That(challenge.Capture().WolfWins, Is.Zero);
                Assert.That(Get<InventoryManager>().GetAllItems(), Is.Empty);
                yield return Wait(() => menu.TitleReplays.Active == null && menu.IsOpen, "native wolf ending returns to title");
                yield return null;
                Assert.That(ending.ShowedResult, Is.True, "The scene ending must execute its actual result note.");
                Assert.That(ending.Finished, Is.True, "The child scene script must finish rather than be canceled by a title reset.");
                Assert.That(Get<Scene.SceneManager>().GetCurrentScene(), Is.Null);
                Assert.That(Get<InventoryManager>().GetAllItems(), Is.Empty);
                Assert.That(View().Title, Is.EqualTo("把臂同游"));
                Assert.That(Get<PlayerGamePlayManager>().IsTitleReplay, Is.False);
            }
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
            Assert.That(View().Title, Is.EqualTo("标题"));
            Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);
            Assert.That(menu.TitleReplays.Runtime, Is.Null);
        }
    }
}
#endif
