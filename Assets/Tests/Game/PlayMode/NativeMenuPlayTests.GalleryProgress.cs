// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Dev;
    using NUnit.Framework;
    using Script;
    using Settings;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class OpeningUnlockAtReset : IDisposable, ICommandExecutor<ResetGameStateCommand>
        {
            private readonly Func<bool> _isUnlocked;
            internal bool? FirstResetSawUnlock;

            internal OpeningUnlockAtReset(Func<bool> isUnlocked)
            {
                _isUnlocked = isUnlocked;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(ResetGameStateCommand command) => FirstResetSawUnlock ??= _isUnlocked();

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GalleryNewGameUnlocksTheOpeningBeforeResetAndAnyIntroScript()
        {
            yield return BootAndEnter();
#if PAL3A
            using var completion = new CompletionSaveScope();
#endif
            var menu = Get<MainMenu>();
            var progress = Get<GameSettings>().Progress;
#if PAL3
            const string opening = "001";
#elif PAL3A
            const string opening = "PAL3A";
#endif
            string key = (string)Field(progress, "_prefix") + opening;
            bool existed = PlayerPrefs.HasKey(key);
            int previous = PlayerPrefs.GetInt(key);
            try
            {
                PlayerPrefs.DeleteKey(key);
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                yield return null;
                Assert.That(progress.IsMovieUnlocked(opening), Is.False);
                using var observer = new OpeningUnlockAtReset(() => progress.IsMovieUnlocked(opening));
                // Invoke the actual title button synchronously: the opening
                // script stays queued, so it cannot mask a missing title mark.
                ButtonFor("新的故事").onClick.Invoke();
                Assert.That(observer.FirstResetSawUnlock, Is.True);
                Assert.That(progress.IsMovieUnlocked(opening), Is.True);
                Call(Get<ScriptManager>(), "ClearScripts");
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(progress.IsMovieUnlocked(opening), Is.True, "Starting/resetting a run keeps global viewing records.");
                Assert.That(new State.GlobalProgress(new Engine.Utilities.PlayerPrefsStore()).IsMovieUnlocked(opening), Is.True,
                    "A recreated preference reader sees the committed title mark without running the intro.");
            }
            finally
            {
                Call(Get<ScriptManager>(), "ClearScripts");
                if (existed)
                    PlayerPrefs.SetInt(key, previous);
                else
                    PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }
    }
}
