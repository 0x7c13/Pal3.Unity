// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using Audio;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Data;
    using Input;
    using NUnit.Framework;
    using Script.Waiter;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.Video;
    using Video;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class VideoReentrantExit : IDisposable,
            ICommandExecutor<GameStateChangedNotification>, ICommandExecutor<ScriptRunnerAddWaiterRequest>
        {
            private readonly ICommandExecutorRegistry<ICommand> _registry = CommandExecutorRegistry<ICommand>.Instance;
            private readonly ICommandExecutor<GameStateChangedNotification>[] _original;
            private readonly VideoManager _video;
            private readonly AudioManager _audio;
            private bool _restored;
            internal readonly List<IScriptRunnerWaiter> Waiters = new();
            internal bool Armed;
            internal int Reentries;
            internal long ExitGeneration;
            internal long NewGeneration;
            internal VideoPlayer SecondPlayer;
            internal object SecondMusicSnapshot;

            internal VideoReentrantExit(VideoManager video, AudioManager audio)
            {
                _video = video;
                _audio = audio;
                _original = _registry.GetRegisteredExecutors<GameStateChangedNotification>().ToArray();
                try
                {
                    // Use only the public generic API: all other interfaces remain registered.
                    foreach (var handler in _original)
                        _registry.UnRegister<GameStateChangedNotification>(handler);
                    _registry.Register<GameStateChangedNotification>(this);
                    foreach (var handler in _original)
                        _registry.Register<GameStateChangedNotification>(handler);
                    _registry.Register<ScriptRunnerAddWaiterRequest>(this);
                    var arranged = _registry.GetRegisteredExecutors<GameStateChangedNotification>().ToArray();
                    Assert.That(arranged.Length, Is.EqualTo(_original.Length + 1));
                    Assert.That(arranged[0], Is.SameAs(this));
                    Assert.That(Array.FindIndex(arranged, handler => ReferenceEquals(handler, video)), Is.GreaterThan(0));
                    Assert.That(Array.FindIndex(arranged, handler => ReferenceEquals(handler, audio)), Is.GreaterThan(0));
                    Assert.That(arranged.Skip(1).Zip(_original, (actual, before) => ReferenceEquals(actual, before)).All(same => same),
                        Is.True, "The controlled early observer precedes every original handler in its original order.");
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Execute(ScriptRunnerAddWaiterRequest command) => Waiters.Add(command.Waiter);

            public void Execute(GameStateChangedNotification command)
            {
                if (!Armed || Reentries != 0 || command.PreviousState != GameState.VideoPlaying ||
                    command.NewState != GameState.Cutscene)
                    return;
                Reentries++;
                ExitGeneration = command.TransitionGeneration;
                // This is a genuine nested public command while the old exit notification still has
                // VideoManager and AudioManager ahead of it in the dispatcher's captured handler list.
                Pal3.Instance.Execute(new PlayVideoCommand("QA_VIDEO_SECOND"));
                NewGeneration = Get<GameStateManager>().TransitionGeneration;
                SecondPlayer = (VideoPlayer)Field(_video, "_videoPlayer");
                SecondMusicSnapshot = Field(_audio, "_videoMusicRestore");
            }

            public void Dispose()
            {
                if (_restored)
                    return;
                _restored = true;
                _registry.UnRegister<ScriptRunnerAddWaiterRequest>(this);
                foreach (var handler in _registry.GetRegisteredExecutors<GameStateChangedNotification>().ToArray())
                    _registry.UnRegister<GameStateChangedNotification>(handler);
                foreach (var handler in _original)
                    _registry.Register<GameStateChangedNotification>(handler);
                var restored = _registry.GetRegisteredExecutors<GameStateChangedNotification>().ToArray();
                Assert.That(restored.Length, Is.EqualTo(_original.Length));
                Assert.That(restored.Zip(_original, (actual, before) => ReferenceEquals(actual, before)).All(same => same),
                    Is.True, "Restore the exact original handler references and enumeration order before scene cleanup.");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(240000)]
        public IEnumerator VideoReentrancyOldExitCannotRetireTheSecondMovieOrConsumeItsMusicSnapshot()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var video = new VideoLifecycleHostScope();
            using var delayed = new VideoLifecycleServer(video.InstalledPath);
            errors.ExpectUrl(delayed.Url);
            AudioManager audio = Get<AudioManager>();
            AudioSource output = (AudioSource)Field(audio, "_musicPlayer");
            string cue = AudioConstants.ThemeMusicName;
            Assert.That(Get<GameResourceProvider>().FileExists(FileConstants.GetMusicFileVirtualPath(cue)), Is.True);
            Pal3.Instance.Execute(new PlayScriptMusicCommand(cue, 0));
            yield return VideoMusicObserveBindingWait(audio, output, cue,
                () => VideoReentrancyCachedMusic(cue) != null &&
                    ReferenceEquals(output.clip, VideoReentrancyCachedMusic(cue)), "actual installed MP3 binds before reentrant video setup");
            AudioClip clip = output.clip;
            Assert.That(clip.samples, Is.GreaterThan(0));
            Assert.That(clip.channels, Is.GreaterThan(0));
            var musicOwner = (CancellationTokenSource)Field(audio, "_musicCts");
            CancellationToken musicToken = musicOwner.Token;
            video.Manager.VideoPathResolver = name => name == video.InstalledName ? delayed.Url : video.InstalledPath;

            // Construct the script before the order scope, but do not yield until the early observer is installed.
            // Reverse disposal restores handlers before Script.Dispose's Reset destroys scene actor controllers.
            using var script = new VideoLifecycleScript(video.InstalledName);
            using var order = new VideoReentrantExit(video.Manager, audio);
            yield return Wait(() => script.Waiter != null && delayed.Received.IsSet,
                "the real first 115 caller is waiting on a native preparing player");
            VideoPlayer first = video.Current;
            var firstId = first.GetEntityId();
            Assert.That(first.isPrepared, Is.False);
            Assert.That(script.Marker, Is.False);
            Assert.That(order.Waiters.Count, Is.EqualTo(1));
            Assert.That(order.Waiters[0], Is.SameAs(script.Waiter));
            Assert.That(script.Waiter.ShouldWait(), Is.True);
            object firstSnapshot = Field(audio, "_videoMusicRestore");
            Assert.That(firstSnapshot, Is.Not.Null);
            Assert.That(output.mute, Is.True);
            order.Armed = true;
            yield return NaturalOpeningKey(Key.Escape);

            Assert.That(order.Reentries, Is.EqualTo(1));
            Assert.That(order.ExitGeneration, Is.GreaterThan(0));
            Assert.That(order.NewGeneration, Is.GreaterThan(order.ExitGeneration));
            Assert.That(Get<GameStateManager>().TransitionGeneration, Is.EqualTo(order.NewGeneration));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.VideoPlaying));
            Assert.That(Field(video.Manager, "_playback"), Is.Not.Null);
            Assert.That(video.Current, Is.SameAs(order.SecondPlayer));
            Assert.That(order.SecondPlayer.GetEntityId(), Is.Not.EqualTo(firstId));
            Assert.That(first == null, Is.True);
            Assert.That(order.Waiters.Count, Is.EqualTo(2));
            Assert.That(script.Waiter.ShouldWait(), Is.False);
            Assert.That(order.Waiters[1].ShouldWait(), Is.True,
                "The late old exit must not cancel the second session's independent waiter.");
            Assert.That(script.Marker, Is.False, "The original script remains paused while the second real movie owns VideoPlaying.");
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(video.InstalledName), Is.True);
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked("QA_VIDEO_SECOND"), Is.True);
            Assert.That(output.mute, Is.True, "Old exit AudioManager must not unmute a new active movie.");
            object secondSnapshot = Field(audio, "_videoMusicRestore");
            Assert.That(secondSnapshot, Is.Not.Null);
            Assert.That(secondSnapshot, Is.SameAs(order.SecondMusicSnapshot));
            Assert.That(secondSnapshot, Is.Not.SameAs(firstSnapshot));
            Assert.That(Field(secondSnapshot, "Owner"), Is.SameAs(musicOwner));
            Assert.That(Field(secondSnapshot, "Scene"), Is.SameAs(Get<global::Pal3.Game.Scene.SceneManager>().GetCurrentScene()));
            Assert.That((string)Field(secondSnapshot, "Music"), Is.EqualTo(cue));
            Assert.That((string)Field(secondSnapshot, "Script"), Is.EqualTo(cue));
            Assert.That((int)Field(secondSnapshot, "Loops"), Is.EqualTo(-1));
            Assert.That((bool)Field(secondSnapshot, "Restore"), Is.True);
            Assert.That(musicToken.IsCancellationRequested, Is.False);
            delayed.Release();
            using var second = new VideoLifecyclePlayerEvents(order.SecondPlayer);
            yield return Wait(() => second.Frames > 0 && second.HadTexture && second.Player.isPlaying,
                "second reentrant movie really decodes an installed WebM frame");
            Assert.That(second.Errors, Is.Empty);
            Assert.That(Field(audio, "_videoMusicRestore"), Is.SameAs(secondSnapshot));
            Assert.That(output.mute, Is.True);
            // Controlled output-buffer release distinguishes real MP3 rebind from merely unmuting a stopped source.
            // No synthetic clip or audible playback is introduced.
            output.clip = null;
            yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => script.Marker && script.Finished == 1 && script.Runner.IsCompleted,
                "second Skip permits the original 115 caller's actual marker and completion");
            Assert.That(order.Waiters[1].ShouldWait(), Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Field(video.Manager, "_playback"), Is.Null);
            Assert.That(video.Canvas.enabled, Is.False);
            Assert.That(Field(audio, "_videoMusicRestore"), Is.Null);
            Assert.That(output.mute, Is.False);
            yield return Wait(() => ReferenceEquals(output.clip, clip), "restore the same actual cached MP3 after the second movie");
            Assert.That(Field(audio, "_musicCts"), Is.SameAs(musicOwner));
            Assert.That(musicToken.IsCancellationRequested, Is.False);
            Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo(cue));
            Assert.That(order.Reentries, Is.EqualTo(1));
            yield return VideoLifecycleObserveClosed(video);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoReentrancyMovementCancellationKeepsTheNestedUiActionMap()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var video = new VideoLifecycleHostScope();
            PlayerInputActions actions = Get<PlayerInputActions>();
            InputAction movement = actions.Gameplay.Movement;
            Keyboard keyboard = NaturalOpeningKeyboard();
            int canceled = 0;
            int lookups = 0;
            void OnCanceled(InputAction.CallbackContext context)
            {
                if (canceled != 0)
                    return;
                canceled++;
                Pal3.Instance.Execute(new GameStateChangeRequest(GameState.UI));
            }
            video.Manager.VideoPathResolver = _ =>
            {
                lookups++;
                return video.InstalledPath;
            };
            bool subscribed = false;
            try
            {
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.UpArrow));
                yield return null;
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(movement.ReadValue<Vector2>().sqrMagnitude, Is.GreaterThan(.1f),
                    "Real held keyboard input must put Movement in progress before Disable can cancel it.");
                movement.canceled += OnCanceled;
                subscribed = true;
                Pal3.Instance.Execute(new PlayVideoCommand(video.InstalledName));
                Assert.That(canceled, Is.EqualTo(1), "The actual map Disable invokes the one-shot cancellation subscriber.");
                for (int frame = 0; frame < 3; frame++)
                {
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.UI));
                    string[] enabled = actions.asset.actionMaps.Where(map => map.enabled).Select(map => map.name).ToArray();
                    Assert.That(enabled, Is.EqualTo(new[] { actions.UI.Get().name }),
                        "Reconcile to final UI: the interrupted outer transition must not leave VideoPlaying enabled.");
                    Assert.That(actions.VideoPlaying.enabled, Is.False);
                    Assert.That(actions.Gameplay.enabled, Is.False);
                    Assert.That(Field(video.Manager, "_playback"), Is.Null);
                    Assert.That(video.Canvas.enabled, Is.False);
                    Assert.That(video.Current.isPlaying, Is.False);
                    Assert.That(lookups, Is.Zero);
                    Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(video.InstalledName), Is.False,
                        "A UI takeover during admission precedes media lookup and native viewing publication.");
                    yield return null;
                }
                AssertQaAudioMuted();
            }
            finally
            {
                if (subscribed)
                    movement.canceled -= OnCanceled;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                Pal3.Instance.Execute(new GameStateChangeRequest(GameState.Gameplay));
            }
        }

        private static AudioClip VideoReentrancyCachedMusic(string cue)
        {
            GameResourceProvider resources = Get<GameResourceProvider>();
            string path = resources.GetMusicFilePathInCacheFolder(FileConstants.GetMusicFileVirtualPath(cue));
            var cache = (Dictionary<string, AudioClip>)Field(resources, "_audioClipCache");
            return cache.GetValueOrDefault(path.ToLowerInvariant());
        }
    }
}
