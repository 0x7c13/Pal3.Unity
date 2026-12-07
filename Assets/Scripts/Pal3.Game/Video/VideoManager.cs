// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Video
{
    using System;
    using System.Collections;
    using System.IO;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Utilities;
    using Data;
    using Engine.Logging;
    using Input;
    using Script.Waiter;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;
    using UnityEngine.Video;

    public sealed class VideoManager : IDisposable,
        ICommandExecutor<PlayVideoCommand>,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private sealed class Playback
        {
            internal readonly GameState ReturnState;
            internal readonly WaitUntilCanceled Waiter = new();
            internal VideoPlayer Player;
            internal BinkVideoPlayer BinkPlayer;
            internal RenderTexture BinkTargetTexture;
            internal RawImage Image;
            internal Texture PreviousTexture;
            internal AspectRatioFitter Fitter;
            internal float PreviousAspect;
            internal AspectRatioFitter.AspectMode PreviousAspectMode;
            internal Coroutine Routine;
            internal VideoPlayer.EventHandler Completed;
            internal VideoPlayer.ErrorEventHandler Failed;
            internal bool Started;

            internal Playback(GameState returnState)
            {
                ReturnState = returnState;
            }
        }

        private readonly GameResourceProvider _resourceProvider;
        private readonly GameStateManager _gameStateManager;
        private readonly PlayerInputActions _inputActions;
        private readonly VideoPlayer _videoPlayerTemplate;
        private readonly Canvas _videoPlayerUI;
        private readonly GameObject _videoBackground;
        private readonly Action<string> _onPlay;
        private readonly Func<string, string> _defaultVideoPathResolver;
        private VideoPlayer _videoPlayer;
        private WaitUntilCanceled _videoPlayingWaiter;
        private Playback _playback;
        private bool _disposed;

        internal Func<string, string> VideoPathResolver
        {
            get; set;
        }

        internal float PreparationTimeoutSeconds
        {
            get; set;
        } = 30f;

        internal bool AudioPlaybackEnabled { get; set; } = true;

        public VideoManager(GameResourceProvider resourceProvider,
            GameStateManager gameStateManager,
            PlayerInputActions inputActions,
            Canvas videoPlayerUI,
            VideoPlayer videoPlayer,
            Action<string> onPlay = null)
        {
            _resourceProvider = Requires.IsNotNull(resourceProvider, nameof(resourceProvider));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _inputActions = Requires.IsNotNull(inputActions, nameof(inputActions));
            _videoPlayerUI = Requires.IsNotNull(videoPlayerUI, nameof(videoPlayerUI));
            _videoPlayerTemplate = _videoPlayer = Requires.IsNotNull(videoPlayer, nameof(videoPlayer));
            _onPlay = onPlay;
            _defaultVideoPathResolver = _resourceProvider.GetVideoFilePath;
            VideoPathResolver = _defaultVideoPathResolver;
            _videoPlayerUI.enabled = false;
            _videoBackground = new GameObject("Video black background", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image))
            {
                hideFlags = HideFlags.DontSave,
                layer = _videoPlayerUI.gameObject.layer
            };
            var backgroundRect = (RectTransform)_videoBackground.transform;
            backgroundRect.SetParent(_videoPlayerUI.transform, false);
            backgroundRect.SetAsFirstSibling();
            backgroundRect.anchorMin = Vector2.zero;
            backgroundRect.anchorMax = Vector2.one;
            backgroundRect.offsetMin = Vector2.zero;
            backgroundRect.offsetMax = Vector2.zero;
            var backgroundImage = _videoBackground.GetComponent<Image>();
            backgroundImage.color = Color.black;
            backgroundImage.raycastTarget = false;
            _videoPlayerTemplate.Stop();
            _videoPlayerTemplate.playOnAwake = false;
            _videoPlayerTemplate.enabled = false;
            _inputActions.VideoPlaying.SkipVideo.performed += SkipVideoPerformed;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _inputActions.VideoPlaying.SkipVideo.performed -= SkipVideoPerformed;
            Finish(_playback, restoreState: false);
            if (_videoBackground != null)
                UnityEngine.Object.Destroy(_videoBackground);
        }

        private bool Owns(Playback playback) => playback != null && !_disposed && ReferenceEquals(playback, _playback) &&
            _videoPlayerUI != null && _gameStateManager.GetCurrentState() == GameState.VideoPlaying;

        private void SkipVideoPerformed(InputAction.CallbackContext _) => Finish(_playback, restoreState: true);

        private void StopVideoInternal(VideoPlayer source)
        {
            if (_playback != null && (ReferenceEquals(source, _playback.Player) ||
                (_playback.Player == null && ReferenceEquals(source, _videoPlayer))))
                Finish(_playback, restoreState: true);
        }

        private void Fail(Playback playback, string message, bool stopRoutine = true)
        {
            if (!ReferenceEquals(playback, _playback))
                return;
            EngineLogger.LogWarning($"Video playback skipped: {message}");
            Finish(playback, restoreState: true, stopRoutine);
            if (!_disposed && Pal3.Instance != null)
                Pal3.Instance.Execute(new UIDisplayNoteCommand("\u8fc7\u573a\u52a8\u753b\u65e0\u6cd5\u64ad\u653e\uff0c\u5df2\u8df3\u8fc7"));
        }

        private bool Prepare(Playback playback, string path)
        {
            try
            {
                VideoPlayer player = playback.Player;
                player.waitForFirstFrame = true;
                player.source = VideoSource.Url;
                player.url = path;
                player.isLooping = false;
                if (player.targetTexture != null && !player.targetTexture.IsCreated())
                    player.targetTexture.Create();
                player.Prepare();
                return Owns(playback);
            }
            catch (Exception exception)
            {
                Fail(playback, exception.Message, stopRoutine: false);
                return false;
            }
        }

        private IEnumerator PlayAsync(Playback playback, string path)
        {
            try
            {
                if (!Prepare(playback, path))
                    yield break;
                float timeout = PreparationTimeoutSeconds;
                if (!float.IsFinite(timeout) || timeout <= 0)
                    timeout = 30f;
                double deadline = Time.realtimeSinceStartupAsDouble + timeout;
                while (Owns(playback) && playback.Player != null && !playback.Player.isPrepared &&
                    Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                if (!Owns(playback) || playback.Player == null)
                    yield break;
                if (!playback.Player.isPrepared)
                {
                    Fail(playback, "Media preparation timed out.", stopRoutine: false);
                    yield break;
                }
                playback.Started = true;
                try
                {
                    playback.Player.Play();
                    if (Owns(playback))
                        _videoPlayerUI.enabled = true;
                }
                catch (Exception exception)
                {
                    Fail(playback, exception.Message, stopRoutine: false);
                }
            }
            finally
            {
                playback.Routine = null;
                if (ReferenceEquals(playback, _playback) && !playback.Started)
                    Finish(playback, restoreState: true, stopRoutine: false);
            }
        }

        private void StartBinkPlayback(Playback playback, Stream binkStream)
        {
            try
            {
                StartOwnedBinkPlayback(playback, binkStream);
            }
            catch
            {
                binkStream.Dispose();
                throw;
            }
        }

        private void StartOwnedBinkPlayback(Playback playback, Stream binkStream)
        {
            RenderTexture templateTexture = _videoPlayerTemplate.targetTexture;
            if (templateTexture == null)
                throw new InvalidOperationException("The video display has no target texture.");
            var targetTexture = new RenderTexture(templateTexture.descriptor) { name = "Owned Bink video", hideFlags = HideFlags.DontSave };
            playback.BinkTargetTexture = targetTexture;

            var host = new GameObject("Owned bink playback");
            host.transform.SetParent(_videoPlayerTemplate.transform.parent, false);
            BinkVideoPlayer binkPlayer = host.AddComponent<BinkVideoPlayer>();
            playback.BinkPlayer = binkPlayer;
            playback.Started = true;

            if (Owns(playback))
                _videoPlayerUI.enabled = true;

            binkPlayer.Play(
                binkStream,
                targetTexture,
                volume: 1.0f,
                onCompleted: () =>
                {
                    if (Owns(playback))
                        Finish(playback, restoreState: true);
                },
                onError: exception => Fail(playback, exception.Message),
                onVideoSize: (width, height) =>
                {
                    if (targetTexture.IsCreated())
                        targetTexture.Release();
                    targetTexture.width = width;
                    targetTexture.height = height;
                    targetTexture.Create();
                    if (playback.Image == null)
                    {
                        foreach (RawImage image in _videoPlayerUI.GetComponentsInChildren<RawImage>(true))
                        {
                            if (image.texture != templateTexture)
                                continue;
                            playback.Image = image;
                            playback.PreviousTexture = image.texture;
                            image.texture = targetTexture;
                            playback.Fitter = image.GetComponent<AspectRatioFitter>();
                            if (playback.Fitter != null)
                            {
                                playback.PreviousAspect = playback.Fitter.aspectRatio;
                                playback.PreviousAspectMode = playback.Fitter.aspectMode;
                            }
                            break;
                        }
                    }
                    if (playback.Fitter != null)
                    {
                        playback.Fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                        playback.Fitter.aspectRatio = (float)width / height;
                    }
                },
                audioEnabled: AudioPlaybackEnabled);
        }

        private void Finish(Playback playback, bool restoreState, bool stopRoutine = true)
        {
            if (playback == null || !ReferenceEquals(playback, _playback))
                return;
            // Retire ownership before Stop/state notifications can re-enter.
            _playback = null;
            _videoPlayingWaiter = null;
            _videoPlayer = _videoPlayerTemplate;
            if (_videoPlayerUI != null)
                _videoPlayerUI.enabled = false;
            if (playback.Image != null)
                playback.Image.texture = playback.PreviousTexture;
            if (playback.Fitter != null)
            {
                playback.Fitter.aspectRatio = playback.PreviousAspect;
                playback.Fitter.aspectMode = playback.PreviousAspectMode;
            }
            playback.Waiter.CancelWait();
            if (stopRoutine && playback.Routine != null && Pal3.Instance != null)
                Pal3.Instance.StopCoroutine(playback.Routine);
            playback.Routine = null;
            BinkVideoPlayer binkPlayer = playback.BinkPlayer;
            if (binkPlayer != null)
            {
                try
                {
                    binkPlayer.Stop();
                }
                catch (Exception exception)
                {
                    EngineLogger.LogWarning($"Bink video stop failed: {exception.Message}");
                }
                finally
                {
                    UnityEngine.Object.Destroy(binkPlayer.gameObject);
                }
            }
            RenderTexture binkTexture = playback.BinkTargetTexture;
            playback.BinkTargetTexture = null;
            if (binkTexture != null)
            {
                binkTexture.Release();
                UnityEngine.Object.Destroy(binkTexture);
            }
            VideoPlayer player = playback.Player;
            if (player != null)
            {
                player.loopPointReached -= playback.Completed;
                player.errorReceived -= playback.Failed;
                RenderTexture texture = player.targetTexture;
                try
                {
                    player.Stop();
                }
                catch (Exception exception)
                {
                    EngineLogger.LogWarning($"Video stop failed: {exception.Message}");
                }
                finally
                {
                    UnityEngine.Object.Destroy(player.gameObject);
                    if (texture != null)
                        texture.Release();
                }
            }
            if (restoreState && !_disposed && _gameStateManager.GetCurrentState() == GameState.VideoPlaying &&
                !_gameStateManager.TryGoToState(playback.ReturnState))
            {
                // A live script/locker may refuse Gameplay. Release its waiter
                // and let Cutscene continue instead of retaining VideoPlaying.
                _gameStateManager.TryGoToState(GameState.Cutscene);
            }
        }

        public void Execute(GameStateChangedNotification command)
        {
            if (_gameStateManager.GetCurrentState() != command.NewState ||
                command.TransitionGeneration != 0 && command.TransitionGeneration != _gameStateManager.TransitionGeneration)
                return;
            if (command.NewState != GameState.VideoPlaying)
                Finish(_playback, restoreState: false);
        }

        public void Execute(ResetGameStateCommand command) => Finish(_playback, restoreState: true);

        public void Execute(PlayVideoCommand command)
        {
            if (_disposed)
                return;
            GameState returnState = _playback?.ReturnState ?? _gameStateManager.GetCurrentState();
            if (returnState == GameState.VideoPlaying)
                returnState = _gameStateManager.PreviousState;
            if (returnState == GameState.VideoPlaying)
                returnState = GameState.Cutscene;
            Finish(_playback, restoreState: false);
            var playback = new Playback(returnState);
            _playback = playback;
            try
            {
                if (!_gameStateManager.TryGoToState(GameState.VideoPlaying))
                {
                    Finish(playback, restoreState: false);
                    return;
                }
                if (!Owns(playback))
                    return;
                _videoPlayingWaiter = playback.Waiter;
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(playback.Waiter));
                if (!Owns(playback))
                    return;
                // Native movie unlock is published on command entry, before
                // opening media, including a later failure or manual skip.
                _onPlay?.Invoke(command.Name);
                if (!Owns(playback))
                    return;

                bool usesCustomResolver = VideoPathResolver != null &&
                                          !Equals(VideoPathResolver, _defaultVideoPathResolver);
                string path;
                if (usesCustomResolver)
                {
                    path = VideoPathResolver(command.Name);
                }
                else if (!_resourceProvider.TryGetVideoFilePath(command.Name, out path))
                {
                    if (_resourceProvider.TryOpenBinkVideoStream(command.Name, out Stream binkStream))
                    {
                        if (!Owns(playback))
                        {
                            binkStream.Dispose();
                            return;
                        }
                        StartBinkPlayback(playback, binkStream);
                        return;
                    }

                    throw new FileNotFoundException($"Cannot find video file or .bik entry for: {command.Name}");
                }

                if (!Owns(playback))
                    return;
                // Native events carry only a VideoPlayer, not a request ID.
                // Each session gets a distinct component, so a retired native
                // callback can never be mistaken for the new preparation.
                VideoPlayer player = UnityEngine.Object.Instantiate(_videoPlayerTemplate, _videoPlayerTemplate.transform.parent);
                playback.Player = _videoPlayer = player;
                player.gameObject.name = "Owned video playback";
                player.playOnAwake = false;
                playback.Completed = source =>
                {
                    if (Owns(playback) && playback.Started && ReferenceEquals(source, playback.Player))
                        Finish(playback, restoreState: true);
                };
                playback.Failed = (source, message) =>
                {
                    if (Owns(playback) && ReferenceEquals(source, playback.Player))
                        Fail(playback, message);
                };
                player.loopPointReached += playback.Completed;
                player.errorReceived += playback.Failed;
                player.enabled = true;
                Coroutine routine = Pal3.Instance.StartCoroutine(PlayAsync(playback, path));
                if (Owns(playback) && !playback.Started)
                    playback.Routine = routine;
            }
            catch (Exception exception)
            {
                Fail(playback, exception.Message);
            }
        }
    }
}
