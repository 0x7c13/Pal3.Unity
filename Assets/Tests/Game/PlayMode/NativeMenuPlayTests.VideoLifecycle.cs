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
    using System.Text;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using Data;
    using Input;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Script.Waiter;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;
    using Video;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        private const string OriginalMovie = "Pal3op";
        private const string SecondMovie = "1A";
#elif PAL3A
        private const string OriginalMovie = "Pal3a";
        private const string SecondMovie = "19f2";
#endif

        private static BinkVideoPlayer CurrentBink(VideoManager manager) =>
            Field(manager, "_playback") is { } playback ? (BinkVideoPlayer)Field(playback, "BinkPlayer") : null;

        private static bool BinkHasFrame(BinkVideoPlayer player) => player != null && player.IsPlaying &&
            (int)Field(player, "_presentedFrameIndex") >= 0 && ((RenderTexture)Field(player, "_targetTexture")).IsCreated();

        private sealed class VideoLifecycleErrors : IDisposable
        {
            private readonly List<string> _errors = new();

            internal VideoLifecycleErrors() => Application.logMessageReceived += Record;

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception or LogType.Assert)
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Record;
                Assert.That(_errors, Is.Empty);
            }
        }

        private sealed class VideoLifecycleHostScope : IDisposable
        {
            internal readonly VideoManager Manager = Get<VideoManager>();

            internal string InstalledName => OriginalMovie;
            internal BinkVideoPlayer Current => CurrentBink(Manager);
            internal Canvas Canvas => (Canvas)Field(Manager, "_videoPlayerUI");

            private readonly Dictionary<string, (bool Present, int Value)> _progress = new();

            internal VideoLifecycleHostScope()
            {
                var progress = Get<GameSettings>().Progress;
                foreach (string name in new[] { OriginalMovie, SecondMovie, "QA_VIDEO_BAD" })
                {
                    string key = (string)Field(progress, "_prefix") + (string)Call(progress, "MovieKey", name);
                    if (_progress.ContainsKey(key))
                        continue;
                    _progress.Add(key, (PlayerPrefs.HasKey(key), PlayerPrefs.GetInt(key)));
                    PlayerPrefs.DeleteKey(key);
                }
            }

            public void Dispose()
            {
                try
                {
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                }
                finally
                {
                    foreach (var pair in _progress)
                    {
                        if (pair.Value.Present)
                            PlayerPrefs.SetInt(pair.Key, pair.Value.Value);
                        else
                            PlayerPrefs.DeleteKey(pair.Key);
                    }
                    PlayerPrefs.Save();
                }
            }
        }

        private sealed class VideoLifecycleScript : IDisposable,
            ICommandExecutor<ScriptRunnerAddWaiterRequest>, ICommandExecutor<ScriptVarSetValueCommand>,
            ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private const uint Id = 60013;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;
            internal readonly PalScriptRunner Runner;
            internal IScriptRunnerWaiter Waiter;
            internal bool Marker;
            internal int Finished;

            internal VideoLifecycleScript(string movie)
            {
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_file, Is.Not.Null);
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                byte[] name = Encoding.ASCII.GetBytes(movie);
                writer.Write((ushort)115);
                writer.Write((ushort)0);
                writer.Write((ushort)name.Length);
                writer.Write(name);
                writer.Write((ushort)13);
                writer.Write((ushort)1);
                writer.Write(915);
                writer.Write((ushort)0);
                _file.ScriptBlocks.Add(Id, new SceScriptBlock
                {
                    Id = Id,
                    Description = "Controlled video 115 then local marker through real script runner",
                    ScriptData = stream.ToArray(),
                    UserVariables = new[] { new SceUserVarInfo { Type = 1, InitData = new byte[4] } },
                });
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
                Pal3.Instance.Execute(new GameStateChangeRequest(GameState.Cutscene));
                bool started = _scripts.TryAddScript(Id, false, out PalScriptRunner runner);
                if (!started)
                {
                    CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                    _file.ScriptBlocks.Remove(Id);
                }
                Assert.That(started, Is.True);
                Runner = runner;
            }

            private bool IsExecuting() => ReferenceEquals(Field(_scripts, "_executingScript"), Runner);

            public void Execute(ScriptRunnerAddWaiterRequest command)
            {
                if (IsExecuting())
                    Waiter = command.Waiter;
            }

            public void Execute(ScriptVarSetValueCommand command)
            {
                if (IsExecuting() && command.Variable == 0 && command.Value == 915)
                    Marker = true;
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (command.Matches(Runner))
                    Finished++;
            }

            public void Dispose()
            {
                try
                {
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                }
                finally
                {
                    CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                    _file.ScriptBlocks.Remove(Id);
                }
            }
        }

        private sealed class VideoLifecycleDispatchFault : IDisposable,
            ICommandExecutor<GameStateChangedNotification>, ICommandExecutor<ScriptRunnerAddWaiterRequest>
        {
            private readonly string _phase;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            internal PalScriptRunner Runner;
            internal IScriptRunnerWaiter CapturedWaiter;
            internal int Throws;

            internal VideoLifecycleDispatchFault(string phase)
            {
                _phase = phase;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            private bool ShouldThrow(string phase) => Throws == 0 && _phase == phase && Runner != null &&
                ReferenceEquals(Field(_scripts, "_executingScript"), Runner);

            public void Execute(GameStateChangedNotification command)
            {
                if (command.NewState == GameState.VideoPlaying && ShouldThrow("admission"))
                    ThrowOnce();
            }

            public void Execute(ScriptRunnerAddWaiterRequest command)
            {
                if (!ShouldThrow("waiter"))
                    return;
                CapturedWaiter = command.Waiter;
                ThrowOnce();
            }

            private void ThrowOnce()
            {
                Throws++;
                // Remain registered during dispatch; removing a subscriber here would mutate enumeration.
                throw new InvalidOperationException("Controlled video lifecycle " + _phase + " subscriber failure");
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecycleOriginalBinkReleasesItsScriptWaiterAndKeepsViewingUnlock()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var scope = new VideoLifecycleHostScope();
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.False);
            using var script = new VideoLifecycleScript(scope.InstalledName);
            yield return Wait(() => script.Waiter != null, "real command 115 installs its actual runner waiter");
            Assert.That(script.Marker, Is.False);
            Assert.That(script.Runner.IsWaitingFor(script.Waiter), Is.True);
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.True,
                "Viewing is published at command entry, before media completion.");
            yield return Wait(() => BinkHasFrame(scope.Current), "the original movie decodes its first frame");
            Assert.That(scope.Canvas.enabled, Is.True);
            yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => script.Marker && script.Finished == 1 && script.Runner.IsCompleted,
                "normal Skip releases the video waiter and the actual script executes its following command");
            Assert.That(script.Waiter.ShouldWait(), Is.False);
            Assert.That(scope.Canvas.enabled, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecycleBrokenLooseBinkFallsBackToArchiveWithoutReleasingTheScript()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var scope = new VideoLifecycleHostScope();
            var resources = Get<GameResourceProvider>();
            // Redirect loose-file discovery only. Mounted archives keep their real
            // absolute paths, and the player's original data stays untouched.
            var files = Field(resources, "_fileSystem");
            var rootField = files.GetType().GetField("_rootPath", Members);
            string original = resources.DataRoot;
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            string movie = Directory.CreateDirectory(Path.Combine(root, "movie")).FullName;
            try
            {
                string broken = Path.Combine(movie, OriginalMovie + ".bik");
                File.WriteAllBytes(broken, Array.Empty<byte>());
                rootField.SetValue(files, root + Path.DirectorySeparatorChar);
                Assert.That(resources.TryOpenBinkVideoStream(OriginalMovie, out Stream first), Is.True);
                using (first)
                    Assert.That(first.Length, Is.Zero, "The loose override is the first candidate.");

                using var script = new VideoLifecycleScript(OriginalMovie);
                yield return Wait(() => script.Waiter != null, "video command started");
                Assert.That(BinkHasFrame(scope.Current), Is.True, "the installed CPK delivered frame zero");
                Assert.That(script.Runner.IsWaitingFor(script.Waiter), Is.True);
                Assert.That(script.Marker, Is.False);
                Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(OriginalMovie), Is.True);
                using (var reopened = File.Open(broken, FileMode.Open, FileAccess.Read, FileShare.None))
                    Assert.That(reopened.Length, Is.Zero, "The failed decoder released the loose file.");
                yield return NaturalOpeningKey(Key.Escape);
                yield return Wait(() => script.Marker && script.Finished == 1, "skip releases the original waiter once");
                Assert.That(script.Waiter.ShouldWait(), Is.False);
                Assert.That(scope.Canvas.enabled, Is.False);
            }
            finally
            {
                rootField.SetValue(files, original);
                Directory.Delete(root, true);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator VideoLifecycleReplacingAndResettingBinkReleasesOnlyTheOwnedPlayer()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var scope = new VideoLifecycleHostScope();
            Pal3.Instance.Execute(new PlayVideoCommand(OriginalMovie));
            var first = scope.Current;
            yield return Wait(() => BinkHasFrame(first), "first movie plays");
            var completion = (Action)Field(first, "_onCompleted");
            var failure = (Action<Exception>)Field(first, "_onError");
            Pal3.Instance.Execute(new PlayVideoCommand(SecondMovie));
            var second = scope.Current;
            Assert.That(second, Is.Not.SameAs(first));
            completion();
            failure(new IOException("stale callback"));
            yield return Wait(() => BinkHasFrame(second), "second movie survives retired callbacks");
            Assert.That(first == null, Is.True);
            Assert.That(scope.Current, Is.SameAs(second));
            Assert.That(scope.Canvas.enabled, Is.True);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            yield return VideoLifecycleObserveClosed(scope);
            Assert.That(second == null, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator VideoLifecycleMissingMovieReleasesScriptAndAllowsRecovery()
        {
            yield return BootAndEnter();
            using var scope = new VideoLifecycleHostScope();
            using var script = new VideoLifecycleScript("QA_VIDEO_BAD");
            yield return Wait(() => script.Marker && script.Finished == 1, "script continues after a missing movie");
            Assert.That(script.Waiter.ShouldWait(), Is.False);
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked("QA_VIDEO_BAD"), Is.True);
            yield return VideoLifecycleObserveClosed(scope);
            Pal3.Instance.Execute(new PlayVideoCommand(OriginalMovie));
            yield return Wait(() => BinkHasFrame(scope.Current), "a valid film plays after a failed open");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecycleBinkEndReleasesScriptAndViewingState()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var scope = new VideoLifecycleHostScope();
            using var script = new VideoLifecycleScript(OriginalMovie);
            yield return Wait(() => BinkHasFrame(scope.Current), "first decoded frame");
            var player = scope.Current;
            player.ManualUpdate = true;
            double duration = player.DurationSeconds;
            Assert.That(duration, Is.GreaterThan(0));
            for (int tick = 0; tick < duration * 4 + 4 && player != null && player.IsPlaying; tick++)
            {
                player.Advance(.25);
                yield return null;
            }
            Assert.That(scope.Current, Is.Null);
            yield return Wait(() => script.Marker && script.Finished == 1 && script.Runner.IsCompleted,
                "the final frame resumes the original script once");
            Assert.That(script.Waiter.ShouldWait(), Is.False);
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(OriginalMovie), Is.True);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            yield return VideoLifecycleObserveClosed(scope);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecycleAdmissionAndWaiterDispatchFailuresReleaseTheCapturedSession()
        {
            foreach (string phase in new[] { "admission", "waiter" })
            {
                yield return BootAndEnter();
                using var errors = new VideoLifecycleErrors();
                using var scope = new VideoLifecycleHostScope();
                using var fault = new VideoLifecycleDispatchFault(phase);
                using var script = new VideoLifecycleScript(scope.InstalledName);
                fault.Runner = script.Runner;
                yield return Wait(() => script.Marker && script.Finished == 1 && script.Runner.IsCompleted,
                    "the real 115 caller continues after its one-shot " + phase + " subscriber failure");
                Assert.That(fault.Throws, Is.EqualTo(1));
                Assert.That(Field(scope.Manager, "_playback"), Is.Null,
                    "A throwing state/waiter subscriber must not strand the captured video session.");
                Assert.That(scope.Canvas.enabled, Is.False);
                Assert.That(scope.Current, Is.Null);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.False,
                    "Both dispatch failures precede the native onPlay viewing publication.");
                if (phase == "waiter")
                {
                    Assert.That(fault.CapturedWaiter, Is.Not.Null);
                    Assert.That(fault.CapturedWaiter.ShouldWait(), Is.False,
                        "Cancel the actual token even when subscriber ordering prevents another observer seeing it.");
                }
                if (script.Waiter != null)
                    Assert.That(script.Waiter.ShouldWait(), Is.False);

                // The original runner is finished. Reuse the formal manager through a normal command,
                // without adding another temporary script block or directly manipulating playback state.
                Pal3.Instance.Execute(new PlayVideoCommand(scope.InstalledName));
                Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.True);
                yield return Wait(() => BinkHasFrame(scope.Current), "real movie recovers after " + phase);
                Assert.That(fault.Throws, Is.EqualTo(1));
                yield return NaturalOpeningKey(Key.Escape);
                yield return VideoLifecycleObserveClosed(scope);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                AssertQaAudioMuted();
            }
        }

        private static IEnumerator VideoLifecycleObserveClosed(VideoLifecycleHostScope scope)
        {
            float until = Time.realtimeSinceStartup + 1;
            int frames = 0;
            do
            {
                yield return null;
                frames++;
                Assert.That(scope.Canvas.enabled, Is.False);
                Assert.That(scope.Current, Is.Null);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.Not.EqualTo(GameState.VideoPlaying));
            }
            while (frames < 3 || Time.realtimeSinceStartup < until);
        }
    }
}
