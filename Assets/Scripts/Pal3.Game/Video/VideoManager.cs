// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Video
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.DataReader.Bink;
    using Core.Command.SceCommands;
    using Core.Utilities;
    using Data;
    using Engine.Logging;
    using Input;
    using Script.Waiter;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;
    using UI.Toolkit;
    using UnityEngine.Video;

    public sealed partial class VideoManager : IDisposable,
        ICommandExecutor<PlayVideoCommand>,
        ICommandExecutor<SettingChangedNotification>,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private sealed class Playback
        {
            internal readonly GameState ReturnState;
            internal readonly WaitUntilCanceled Waiter = new();
            internal VideoPlayer Player;
            internal VideoFrameLayout Layout;
            internal BinkVideoPlayer BinkPlayer;
            internal RenderTexture BinkTargetTexture;
            internal VisualOverlay Overlay;
            internal Image Image;
            internal Coroutine Routine;
            internal VideoPlayer.EventHandler Completed;
            internal VideoPlayer.ErrorEventHandler Failed;
            internal bool Started;

            internal Playback(GameState returnState)
            {
                ReturnState = returnState;
            }
        }

        // Archive entries are immutable for the lifetime of this resource provider.
        private readonly Dictionary<string, BinkContentBounds> _movieBounds = new();
        private readonly GameResourceProvider _resourceProvider;
        private readonly GameStateManager _gameStateManager;
        private readonly PlayerInputActions _inputActions;
        private readonly VideoPlayer _videoPlayerTemplate;
        private readonly Action<string> _onPlay;
        private readonly GameSettings _settings;
        private Playback _playback;
        private bool _disposed;

        internal bool HasPicture => _playback?.Overlay != null;

        internal bool AudioPlaybackEnabled { get; set; } = true;

        public VideoManager(GameResourceProvider resourceProvider,
            GameStateManager gameStateManager,
            PlayerInputActions inputActions,
            VideoPlayer videoPlayer,
            Action<string> onPlay = null,
            GameSettings settings = null)
        {
            _resourceProvider = Requires.IsNotNull(resourceProvider, nameof(resourceProvider));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _inputActions = Requires.IsNotNull(inputActions, nameof(inputActions));
            _videoPlayerTemplate = Requires.IsNotNull(videoPlayer, nameof(videoPlayer));
            _onPlay = onPlay;
            _settings = settings;
            _videoPlayerTemplate.Stop();
            _videoPlayerTemplate.playOnAwake = false;
            _videoPlayerTemplate.enabled = false;
            _inputActions.VideoPlaying.SkipVideo.performed += SkipVideoPerformed;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        private float MovieVolume => _settings?.SfxVolume ?? 1f;

        public void Execute(SettingChangedNotification command)
        {
            if (command.SettingName != nameof(GameSettings.SfxVolume) || _playback == null || !AudioPlaybackEnabled)
                return;

            if (_playback.BinkPlayer != null)
                _playback.BinkPlayer.SetVolume(MovieVolume);
            else if (_playback.Player != null && _playback.Player.isPrepared)
                SetDirectVolume(_playback.Player);
        }

        private void SetDirectVolume(VideoPlayer player)
        {
            if (player.audioOutputMode != VideoAudioOutputMode.Direct || !player.canSetDirectAudioVolume)
                return;
            for (ushort track = 0; track < player.audioTrackCount && track < player.controlledAudioTrackCount; track++)
                player.SetDirectAudioVolume(track, MovieVolume);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _inputActions.VideoPlaying.SkipVideo.performed -= SkipVideoPerformed;
            Finish(_playback, restoreState: false);
        }

        private bool Owns(Playback playback) => playback != null && !_disposed && ReferenceEquals(playback, _playback) &&
            _videoPlayerTemplate != null && _gameStateManager.GetCurrentState() == GameState.VideoPlaying;

        private void Fail(Playback playback, string message, bool stopRoutine = true)
        {
            if (!ReferenceEquals(playback, _playback))
                return;
            EngineLogger.LogWarning($"Video playback skipped: {message}");
            Finish(playback, restoreState: true, stopRoutine);
            if (!_disposed && Pal3.Instance != null)
                Pal3.Instance.Execute(new UIDisplayNoteCommand("\u8fc7\u573a\u52a8\u753b\u65e0\u6cd5\u64ad\u653e\uff0c\u5df2\u8df3\u8fc7"));
        }

        internal static VideoRenderMode GetRenderMode(RuntimePlatform platform, string extension) =>
            platform == RuntimePlatform.Android && extension.Equals(".webm", StringComparison.OrdinalIgnoreCase)
                ? VideoRenderMode.RenderTexture : VideoRenderMode.APIOnly;

        private IEnumerator PlayAsync(Playback playback, string[] paths)
        {
            try
            {
                foreach (string path in paths)
                {
                    if (!Owns(playback))
                        yield break;

                    // A decoder may reject a container or codec on this platform.
                    // Try the next file without releasing the script or publishing another unlock.
                    string extension = Path.GetExtension(path);
                    string failure = null;
                    VideoPlayer player = null;
                    try
                    {
                        player = UnityEngine.Object.Instantiate(_videoPlayerTemplate, _videoPlayerTemplate.transform.parent);
                        playback.Player = player;
                        player.gameObject.name = "Owned video playback";
                        player.playOnAwake = false;
                        player.targetTexture = null;
                        player.renderMode = GetRenderMode(Application.platform, extension);
                        player.waitForFirstFrame = true;
                        player.source = VideoSource.Url;
                        player.url = new Uri(path).AbsoluteUri;
                        player.isLooping = false;
                        if (!AudioPlaybackEnabled)
                            player.audioOutputMode = VideoAudioOutputMode.None;
                        playback.Completed = source =>
                        {
                            if (!Owns(playback) || !ReferenceEquals(source, playback.Player))
                                return;
                            if (playback.Started)
                                Finish(playback, restoreState: true);
                            else
                                failure = "Video ended before the first frame.";
                        };
                        playback.Failed = (source, message) =>
                        {
                            if (!Owns(playback) || !ReferenceEquals(source, playback.Player))
                                return;
                            if (playback.Started)
                                Fail(playback, message);
                            else
                                failure = message ?? "Video decoder failed.";
                        };
                        player.loopPointReached += playback.Completed;
                        player.errorReceived += playback.Failed;
                        player.enabled = true;
                        player.Prepare();
                    }
                    catch (Exception exception)
                    {
                        failure = exception.Message;
                    }

                    double deadline = Time.realtimeSinceStartupAsDouble + 30;
                    while (Owns(playback) && failure == null && player != null && !player.isPrepared &&
                        Time.realtimeSinceStartupAsDouble < deadline)
                        yield return null;
                    if (!Owns(playback))
                        yield break;

                    if (failure == null && player != null && player.isPrepared)
                    {
                        try
                        {
                            if (player.renderMode == VideoRenderMode.RenderTexture)
                            {
                                // Let Unity copy Android WebM into a regular texture before the margin shaders sample it.
                                // Match the encoded frame so only VideoFrameLayout applies the display aspect ratio.
                                player.aspectRatio = VideoAspectRatio.Stretch;
                                player.targetTexture = new RenderTexture((int)player.width, (int)player.height, 0, RenderTextureFormat.ARGB32)
                                {
                                    name = "Owned WebM video",
                                    hideFlags = HideFlags.DontSave
                                };
                                if (!player.targetTexture.Create())
                                    throw new InvalidOperationException("Cannot create the WebM video target.");
                            }
                            SetDirectVolume(player);
                            player.Play();
                        }
                        catch (Exception exception)
                        {
                            failure = exception.Message;
                        }

                        while (Owns(playback) && player != null && failure == null &&
                            (player.frame < 0 || VideoFrameLayout.FrameTexture(player) == null) &&
                            Time.realtimeSinceStartupAsDouble < deadline)
                            yield return null;
                        if (!Owns(playback))
                            yield break;
                        if (failure == null && player != null && player.frame >= 0 && VideoFrameLayout.FrameTexture(player) is { } frame)
                        {
                            BindVideoTexture(playback, frame);
                            if (extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
                                extension.Equals(".webm", StringComparison.OrdinalIgnoreCase))
                                playback.Layout = VideoFrameLayout.Create(player, playback.Image);
                            playback.Started = true;
                            yield break;
                        }
                    }

                    EngineLogger.LogWarning($"Cannot play {path}: {failure ?? "Video preparation timed out."}");
                    ReleasePlayer(playback);
                }
                Fail(playback, "No playable version of the movie was found.", stopRoutine: false);
            }
            finally
            {
                playback.Routine = null;
                if (ReferenceEquals(playback, _playback) && !playback.Started)
                    Finish(playback, restoreState: true, stopRoutine: false);
            }
        }

        private void StartBinkPlayback(Playback playback, string path, Stream binkStream)
        {
            try
            {
                StartOwnedBinkPlayback(playback, path, binkStream);
            }
            catch
            {
                binkStream.Dispose();
                throw;
            }
        }

        private void StartOwnedBinkPlayback(Playback playback, string path, Stream binkStream)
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

            bool IsCurrent() => Owns(playback) && ReferenceEquals(binkPlayer, playback.BinkPlayer);

            // Loose replacements may change between plays. Never reuse their crop.
            bool archived = !Path.IsPathRooted(path);
            BinkContentBounds? bounds = archived && _movieBounds.TryGetValue(path, out var cached) ? cached : null;
            binkPlayer.Play(
                binkStream,
                targetTexture,
                volume: MovieVolume,
                onCompleted: () =>
                {
                    if (IsCurrent())
                        Finish(playback, restoreState: true);
                },
                onError: exception =>
                {
                    if (!IsCurrent())
                        return;
                    if (playback.Started)
                        Fail(playback, exception.Message);
                    else
                        EngineLogger.LogWarning($"Cannot start {path}: {exception.Message}");
                },
                onVideoSize: (width, height) =>
                {
                    if (!IsCurrent() || width <= 0 || height <= 0)
                        return;
                    if (targetTexture.IsCreated())
                        targetTexture.Release();
                    targetTexture.width = width;
                    targetTexture.height = height;
                    targetTexture.Create();
                    BindVideoTexture(playback, targetTexture);
                },
                audioEnabled: AudioPlaybackEnabled,
                contentBounds: bounds);

            // Play decodes frame zero synchronously. Only commit to this source
            // after it succeeds, so a bad loose replacement cannot mask the CPK.
            if (IsCurrent() && binkPlayer.IsPlaying)
            {
                if (archived)
                    _movieBounds[path] = binkPlayer.ContentBounds;
                playback.Started = true;
            }
        }

        private void BindVideoTexture(Playback playback, Texture targetTexture)
        {
            if (playback.Overlay == null)
            {
                playback.Overlay = VisualOverlay.Create(Pal3.Instance.transform, "Video", 100);
                playback.Overlay.Root.style.backgroundColor = Color.black;
                playback.Image = MenuPage.Add(playback.Overlay.Root, new Image(), default);
                CreateSkipHint(playback.Overlay.Root);
            }
            playback.Overlay.Layout = _ =>
            {
                if (playback.Layout == null && targetTexture != null)
                    VideoFrameLayout.Fit(playback.Image, targetTexture, (float)targetTexture.width / targetTexture.height);
            };
            playback.Overlay.Resize();
        }

        private static void ReleaseBinkPlayer(Playback playback)
        {
            BinkVideoPlayer binkPlayer = playback.BinkPlayer;
            playback.BinkPlayer = null;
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
        }

        private static void ReleasePlayer(Playback playback)
        {
            playback.Layout?.Dispose();
            playback.Layout = null;
            VideoPlayer player = playback.Player;
            playback.Player = null;
            if (player != null)
            {
                RenderTexture target = player.targetTexture;
                player.loopPointReached -= playback.Completed;
                player.errorReceived -= playback.Failed;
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
                    if (target != null)
                    {
                        player.targetTexture = null;
                        target.Release();
                        UnityEngine.Object.Destroy(target);
                    }
                    UnityEngine.Object.Destroy(player.gameObject);
                }
            }
        }

        private void Finish(Playback playback, bool restoreState, bool stopRoutine = true)
        {
            if (playback == null || !ReferenceEquals(playback, _playback))
                return;
            // Retire ownership before Stop/state notifications can re-enter.
            _playback = null;
            CancelSkipHold();
            if (playback.Overlay != null)
                playback.Overlay.Close();
            _skipHint = null;
            _skipProgress = null;
            playback.Waiter.CancelWait();
            if (stopRoutine && playback.Routine != null && Pal3.Instance != null)
                Pal3.Instance.StopCoroutine(playback.Routine);
            playback.Routine = null;
            ReleaseBinkPlayer(playback);
            ReleasePlayer(playback);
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
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(playback.Waiter));
                if (!Owns(playback))
                    return;
                // Native movie unlock is published on command entry, before
                // opening media, including a later failure or manual skip.
                _onPlay?.Invoke(command.Name);
                if (!Owns(playback))
                    return;

                // Prefer the original movie even if the directory contains a converted copy.
                foreach (var (path, binkStream) in _resourceProvider.OpenBinkVideoStreams(command.Name))
                {
                    if (!Owns(playback))
                    {
                        binkStream.Dispose();
                        return;
                    }
                    StartBinkPlayback(playback, path, binkStream);
                    if (!Owns(playback) || playback.Started)
                        return;
                    ReleaseBinkPlayer(playback);
                }

                string[] paths = _resourceProvider.GetVideoFilePaths(command.Name);
                if (paths.Length == 0)
                    throw new FileNotFoundException($"Cannot find a movie for: {command.Name}");
                if (!Owns(playback))
                    return;
                // Keep the skip indicator visible during preparation without showing the last movie's frame.
                BindVideoTexture(playback, Texture2D.blackTexture);
                Coroutine routine = Pal3.Instance.StartCoroutine(PlayAsync(playback, paths));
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
