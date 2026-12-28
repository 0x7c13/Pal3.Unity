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
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using UI;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class MazeRunningScriptScope : IDisposable
        {
            private const uint ScriptId = 60906;
            private readonly ScriptManager _scripts;
            private readonly SceFile _file;

            internal MazeRunningScriptScope(bool includeNativeSystemMenu = false)
            {
                _scripts = Get<ScriptManager>();
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(_file.ScriptBlocks.ContainsKey(ScriptId), Is.False);

                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
#if PAL3A
                if (includeNativeSystemMenu)
                {
                    writer.Write((ushort)180);
                    writer.Write((ushort)0);
                }
#endif
                // ScriptRunnerWaitUntilTimeCommand(30f) keeps the script alive without altering gameplay state.
                writer.Write((ushort)1);
                writer.Write((ushort)0);
                writer.Write(30f);

                _file.ScriptBlocks.Add(ScriptId, new SceScriptBlock
                {
                    Id = ScriptId,
                    Description = "Controlled F06 running script fixture",
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                });

                Assert.That(_scripts.AddScript(ScriptId), Is.True);
            }

            public void Dispose()
            {
                Call(_scripts, "ClearScripts");
                _file.ScriptBlocks.Remove(ScriptId);
            }
        }

        private sealed class MazeSceneTransitionSaveProbe : IDisposable,
            ICommandExecutor<SceneLeavingCurrentSceneNotification>,
            ICommandExecutor<ScenePreLoadingNotification>,
            ICommandExecutor<ScenePostLoadingNotification>
        {
            private readonly SaveManager _saves;
            private readonly SceneManager _scenes;

            internal int LeavingCount
            {
                get; private set;
            }

            internal int PreLoadingCount
            {
                get; private set;
            }

            internal int PostLoadingCount
            {
                get; private set;
            }

            internal bool AllBlockedDuringTransition { get; private set; } = true;

            internal MazeSceneTransitionSaveProbe(SaveManager saves, SceneManager scenes)
            {
                _saves = saves;
                _scenes = scenes;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(SceneLeavingCurrentSceneNotification command)
            {
                LeavingCount++;
                Sample();
            }

            public void Execute(ScenePreLoadingNotification command)
            {
                PreLoadingCount++;
                Sample();
            }

            public void Execute(ScenePostLoadingNotification command)
            {
                PostLoadingCount++;
                Sample();
            }

            private void Sample()
            {
                if (!_scenes.IsLoadingScene ||
                    _saves.CanSave() ||
                    _saves.SaveGameStateToSlot(99))
                {
                    AllBlockedDuringTransition = false;
                }
            }

            public void Dispose()
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }

        private static GameScene LoadMazeWithoutCombatNpcs(string city, string room)
        {
            GameScene scene = SceneStorageLoad(city, room);
            foreach (var actor in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc))
            {
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            }

            return scene;
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator SceneStorageMazeSaveAnywherePreservesAllProtectedStates()
        {
            yield return BootAndEnter();
            using var permission = new MazeSavingScope(true);
            using var files = new SceneStorageSlotScope();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var scenes = Get<SceneManager>();
            var states = Get<GameStateManager>();
            var playerActors = Get<PlayerActorManager>();

            GameScene maze = LoadMazeWithoutCombatNpcs("m02", "1");
            Assert.That(maze.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
            Assert.That(saves.CanSave(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            SaveManager.SaveSlotCardData baselineCard = saves.GetSlotCardData(99);

            // 1. Battle protection (Combat state and battle overworld suspension).
            Func<bool> previousCombatHold = states.HoldsCombatState;
            try
            {
                states.HoldsCombatState = () => true;
                Assert.That(states.TryGoToState(GameState.Combat), Is.True);
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);

                states.HoldsCombatState = () => false;
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                scenes.SuspendOverworldForBattle(maze);
                Assert.That(scenes.IsOverworldSuspendedForBattle, Is.True);
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
                bool previousNativeSave = saves.SystemMenuAllowsSave;
                try
                {
                    saves.SystemMenuAllowsSave = true;
                    states.TryGoToState(GameState.UI);
                    Assert.That(saves.CanSave(), Is.False, "Battle suspension overrides even SystemMenuAllowsSave.");
                }
                finally
                {
                    saves.SystemMenuAllowsSave = previousNativeSave;
                }
            }
            finally
            {
                if (scenes.IsOverworldSuspendedForBattle)
                {
                    scenes.ResumeOverworldAfterBattle(maze, restoreScene: true);
                }

                states.HoldsCombatState = previousCombatHold;
                states.TryGoToState(GameState.Gameplay);
            }

            Assert.That(saves.CanSave(), Is.True);

            // 2. Scripts, cutscenes, and control/input locks.
            Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

            using (new MazeRunningScriptScope())
            {
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
                states.TryGoToState(GameState.UI);
                Assert.That(saves.CanSave(), Is.False);
            }

            states.TryGoToState(GameState.Gameplay);
            Guid controlLocker = Guid.NewGuid();
            playerActors.AddControlLocker(controlLocker);
            try
            {
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            }
            finally
            {
                playerActors.RemoveControlLocker(controlLocker);
            }

            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            try
            {
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            }
            finally
            {
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                states.TryGoToState(GameState.Gameplay);
            }

            // 3. Scene transitions (leaving, pre-loading, post-loading).
            using (var transitionProbe = new MazeSceneTransitionSaveProbe(saves, scenes))
            {
                scenes.LoadScene("m02", "1");
                Assert.That(transitionProbe.LeavingCount, Is.EqualTo(1));
                Assert.That(transitionProbe.PreLoadingCount, Is.EqualTo(1));
                Assert.That(transitionProbe.PostLoadingCount, Is.EqualTo(1));
                Assert.That(transitionProbe.AllBlockedDuringTransition, Is.True);
            }

            Assert.That(scenes.IsLoadingScene, Is.False);
            LoadMazeWithoutCombatNpcs("m02", "1");
            Assert.That(saves.CanSave(), Is.True);

            // 4. Save restore protection.
            bool blockedDuringRestore = false;
            Assert.That(saves.TryLoadSlot(99, baselineCard.Revision, () =>
            {
                bool previousNativeSave = saves.SystemMenuAllowsSave;
                try
                {
                    saves.SystemMenuAllowsSave = true;
                    blockedDuringRestore = saves.IsRestoring &&
                        !saves.CanSave() &&
                        !saves.SaveGameStateToSlot(99);
                }
                finally
                {
                    saves.SystemMenuAllowsSave = previousNativeSave;
                }

                menu.HideMenu();
            }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            Assert.That(blockedDuringRestore, Is.True);
            yield return Wait(() => !saves.IsRestoring, "protected save restore finishes");
            Assert.That(saves.CanSave(), Is.True);

            // 5. Title/gallery replay and video playback protection.
            bool previousTitleReplay = saves.IsTitleReplayActive;
            try
            {
                saves.IsTitleReplayActive = true;
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
                bool previousNativeSave = saves.SystemMenuAllowsSave;
                try
                {
                    saves.SystemMenuAllowsSave = true;
                    states.TryGoToState(GameState.UI);
                    Assert.That(saves.CanSave(), Is.False);
                }
                finally
                {
                    saves.SystemMenuAllowsSave = previousNativeSave;
                    states.TryGoToState(GameState.Gameplay);
                }
            }
            finally
            {
                saves.IsTitleReplayActive = previousTitleReplay;
            }

            Assert.That(states.TryGoToState(GameState.VideoPlaying), Is.True);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

            // 6. Virtual scenes without full snapshot adapters.
            Func<NativeArchiveQueryScene> previousProvider = scenes.NativeArchiveQuerySceneProvider;
            try
            {
                scenes.NativeArchiveQuerySceneProvider = () => null;
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
                bool previousNativeSave = saves.SystemMenuAllowsSave;
                try
                {
                    saves.SystemMenuAllowsSave = true;
                    states.TryGoToState(GameState.UI);
                    Assert.That(saves.CanSave(), Is.False);
                }
                finally
                {
                    saves.SystemMenuAllowsSave = previousNativeSave;
                    states.TryGoToState(GameState.Gameplay);
                }
            }
            finally
            {
                scenes.NativeArchiveQuerySceneProvider = previousProvider;
            }

            // 7. Gallery opened from Title has no playable world and denies saving.
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && menu.IsInInitView, "return to title for gallery check");
            menu.Gallery.ShowVideos();
            yield return null;
            Assert.That(scenes.GetCurrentScene(), Is.Null);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            menu.HideMenu();
        }
    }
}
