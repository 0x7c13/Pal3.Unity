// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Audio
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Engine.DataLoader;
    using Engine.Extensions;
    using Engine.Services;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;

    public sealed partial class AudioManager : IDisposable,
        ICommandExecutor<PlaySfxCommand>,
        ICommandExecutor<PlayScriptMusicCommand>,
        ICommandExecutor<StopScriptMusicCommand>,
        ICommandExecutor<AttachSfxToGameEntityRequest>,
        ICommandExecutor<StopSfxPlayingAtGameEntityRequest>,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<ScenePreLoadingNotification>,
        ICommandExecutor<ScenePostLoadingNotification>,
        ICommandExecutor<ResetGameStateCommand>,
        ICommandExecutor<SettingChangedNotification>
    {
        private readonly IGameEntity _cameraEntity;

        private readonly AudioSource _musicPlayer;
        private StreamingMusic _musicStream;
        private readonly GameResourceProvider _resourceProvider;
        private readonly SceneManager _sceneManager;
        private readonly GameSettings _gameSettings;

        private float _musicVolume;
        private float _sfxVolume;

        private string _currentMusicClipName = string.Empty;
        private string _currentScriptMusic = string.Empty;
        private PlayScriptMusicCommand _suppressedCheckpointMusic;

        internal string CheckpointScriptMusic => _suppressedCheckpointMusic?.MusicName ?? _currentScriptMusic;

        internal int CheckpointScriptMusicLoop => _suppressedCheckpointMusic?.Loop ?? ScriptMusicLoop;

        internal int ScriptMusicLoop
        {
            get; private set;
        }

        internal float[] CaptureAudioLevels() => new[] { _sfxVolume, _sfxVolume, _musicVolume };

        private readonly Dictionary<string, CancellationTokenSource> _cameraSfx = new();

        // TODO: Maybe it is better to control movement sfx
        // by the player gameplay controller instead of AudioManager?
        private CancellationTokenSource _movementSfxCts;

        private CancellationTokenSource _sceneAudioCts = new();
        private CancellationTokenSource _musicCts = new();
        private CancellationTokenSource _retainedBattleMusic;
        private bool _resumeSceneMusicAfterBattle;
        private float _retainedMusicGain = 1f;

        private float EffectiveMusicVolume =>
            ReferenceEquals(_retainedBattleMusic, _musicCts) ? _musicVolume * _retainedMusicGain : _musicVolume;

        public AudioManager(IGameEntity cameraEntity,
            GameResourceProvider resourceProvider,
            SceneManager sceneManager,
            AudioSource musicSource,
            GameSettings gameSettings)
        {
            _cameraEntity = Requires.IsNotNull(cameraEntity, nameof(cameraEntity));
            _resourceProvider = Requires.IsNotNull(resourceProvider, nameof(resourceProvider));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _musicPlayer = Requires.IsNotNull(musicSource, nameof(musicSource));
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));

            _musicVolume = _gameSettings.MusicVolume;
            _musicPlayer.volume = _musicVolume;
            _sfxVolume = _gameSettings.SfxVolume;
            _buttonSource = CreateUiSource();
            _effectSource = CreateUiSource();
            _worldSfx.SetVolume(_sfxVolume);

            GameStateManager states = ServiceLocator.GetExisting<GameStateManager>();
            GameState currentState = states?.GetCurrentState() ?? GameState.UI;
            _worldSfx.SetStateReasons(
                video: currentState == GameState.VideoPlaying,
                combatState: currentState == GameState.Combat);
            _worldSfx.SetReason(WorldSfxMuteReasons.OverworldBattleSuspension, _sceneManager.IsOverworldSuspendedForBattle);
            SyncVariantWorldSfxState();
            _sceneManager.OverworldBattleSuspensionChanged += OnOverworldBattleSuspensionChanged;

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            _sceneManager.OverworldBattleSuspensionChanged -= OnOverworldBattleSuspensionChanged;
            ClearCameraSfx();
            _worldSfx.Clear();
#if PAL3
            DisposeNative2DSounds();
#endif
            DisposeUiFeedbackSounds();
            _videoMusicRestore = null;
            _retainedBattleMusic = null;
            CancelSceneAudio();
            _musicCts.Cancel();
            ReleaseMusic();
            _musicCts.Dispose();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Execute(SettingChangedNotification command)
        {
            if (command.SettingName == nameof(_gameSettings.MusicVolume))
            {
                _musicVolume = _gameSettings.MusicVolume;
                _musicPlayer.volume = EffectiveMusicVolume;
            }
            else if (command.SettingName == nameof(_gameSettings.SfxVolume))
            {
                _sfxVolume = _gameSettings.SfxVolume;
                _worldSfx.SetVolume(_sfxVolume);
#if PAL3
                ChangeNative2DSoundVolume();
#endif
                ChangeUiFeedbackVolume();
            }
        }

        private IEnumerator PlaySceneMusicAsync(string cityName, string sceneName)
        {
            string musicName = string.Empty;

            if (MusicConstants.SceneMusicInfo.TryGetValue($"{cityName}_{sceneName}".ToLower(), out var sceneMusic))
            {
                musicName = sceneMusic;
            }
            else if (MusicConstants.SceneMusicInfo.TryGetValue(cityName.ToLower(), out var sceneCityMusic))
            {
                musicName = sceneCityMusic;
            }

            if (string.IsNullOrEmpty(musicName) || musicName.Equals(AudioConstants.StopMusicName))
            {
                BeginMusicPlayback(string.Empty);
                yield break;
            }

            if (_musicPlayer.isPlaying &&
                string.Equals(_currentMusicClipName, musicName, StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            CancellationToken token = BeginMusicPlayback(musicName);
            string musicFileVirtualPath = FileConstants.GetMusicFileVirtualPath(musicName);

            yield return PlayMusicAsync(musicFileVirtualPath, -1, token, _musicPlaybackRevision);
        }

        private IEnumerator PlayAudioClipAsync(AudioSource audioSource,
            AudioClip audioClip,
            int loopCount,
            float interval,
            float volume,
            CancellationToken cancellationToken,
            bool isWorldSfx = false)
        {
            if (audioSource == null || !audioSource.isActiveAndEnabled || cancellationToken.IsCancellationRequested)
                yield break;

            if (loopCount == -1 && interval == 0f)
            {
                if (audioSource.clip != null)
                {
                    audioSource.Stop();
                }

                audioSource.clip = audioClip;
                audioSource.loop = true;
                if (isWorldSfx)
                {
                    _worldSfx.StartLoop(audioSource, new UnityWorldSfxSource(audioSource), volume);
                }
                else
                {
                    audioSource.volume = volume;
                    audioSource.Play();
                }
                yield break;
            }

            if (isWorldSfx)
            {
                _worldSfx.Register(audioSource, new UnityWorldSfxSource(audioSource), volume);
                _worldSfx.MarkStopped(audioSource);
                // Scale the source only, so live settings also reach playing one-shots.
                volume = 1f;
            }

            if (loopCount == -1 && interval > 0f)
            {
                var wait = new WaitForSecondsRealtime((float)WaveClipLoader.GetDurationSeconds(audioClip) + interval);
                while (!cancellationToken.IsCancellationRequested && audioSource != null)
                {
                    if (!audioSource.isActiveAndEnabled || isWorldSfx && _worldSfx.IsSuspended)
                    {
                        yield return null;
                        continue;
                    }

                    audioSource.PlayOneShot(audioClip, volume);
                    yield return wait;
                }
            }
            else
            {
                // A one-shot is owned by the source after PlayOneShot. Keep the
                // coroutine alive only when another repetition is due.
                WaitForSecondsRealtime wait = null;
                while (--loopCount >= 0 && !cancellationToken.IsCancellationRequested && audioSource != null)
                {
                    if (audioSource.isActiveAndEnabled && (!isWorldSfx || !_worldSfx.IsSuspended))
                    {
                        audioSource.PlayOneShot(audioClip, volume);
                    }

                    if (loopCount > 0)
                    {
                        wait ??= new WaitForSecondsRealtime((float)WaveClipLoader.GetDurationSeconds(audioClip));
                        yield return wait;
                    }
                }
            }
        }

        // Spatial Audio
        private IEnumerator AttachSfxToGameEntityAndPlaySfxAsync(IGameEntity parent,
            string sfxFilePath,
            string audioSourceName,
            int loopCount,
            float volume,
            float interval = 0f,
            CancellationToken cancellationToken = default)
        {
            if (parent.IsNullOrDisposed() || cancellationToken.IsCancellationRequested)
                yield break;

            AudioClip sfxAudioClip = null;

            yield return _resourceProvider.LoadAudioClipAsync(sfxFilePath, AudioType.WAV, streamAudio: true,
                audioClip => { sfxAudioClip = audioClip; });

            if (parent.IsNullOrDisposed() ||
                cancellationToken.IsCancellationRequested ||
                sfxAudioClip == null)
                yield break;

            if (parent.NativeObject == _cameraEntity.NativeObject &&
                !_cameraSfx.ContainsKey(audioSourceName))
            {
                yield break; // Means sfx is already stopped before it started due to the delay of the coroutine
            }

            IGameEntity audioSourceParent = parent.FindChild(audioSourceName);
            if (audioSourceParent == null)
            {
                audioSourceParent = GameEntityFactory.Create(audioSourceName, parent, worldPositionStays: true);
                audioSourceParent.Transform.Position = parent.Transform.Position;
            }

            AudioSource audioSource = audioSourceParent.GetOrAddComponent<AudioSource>();
            audioSource.spatialBlend = 1.0f;
            audioSource.rolloffMode = AudioRolloffMode.Linear;
            audioSource.maxDistance = 75f;

            yield return PlayAudioClipAsync(audioSource, sfxAudioClip, loopCount, interval, volume, cancellationToken, isWorldSfx: true);
        }

        private IEnumerator StartWithDelayAsync(
            float delayInSeconds,
            IEnumerator coroutine,
            CancellationToken cancellationToken)
        {
            if (delayInSeconds > 0)
            {
                yield return CoroutineYieldInstruction.WaitForSeconds(delayInSeconds);
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                yield return coroutine;
            }
        }

        private CancellationToken BeginMusicPlayback(string musicName, int loopCount = -1)
        {
            _musicPlaybackRevision++;
            _currentMusicLoopCount = loopCount;
            _currentMusicClipName = musicName;
            bool replacesRetainedTrack = ReferenceEquals(_retainedBattleMusic, _musicCts);
            _musicCts.Cancel();
            ReleaseMusic();
            _musicCts.Dispose();
            _musicCts = new CancellationTokenSource();
            if (replacesRetainedTrack)
                _musicPlayer.volume = _musicVolume;
            return _musicCts.Token;
        }

        private void ReleaseMusic()
        {
            if (_musicPlayer != null)
            {
                _musicPlayer.Stop();
                _musicPlayer.clip = null;
            }
            _musicStream?.Dispose();
            _musicStream = null;
        }

        private IEnumerator PlayMusicAsync(string musicFileVirtualPath,
            int loopCount,
            CancellationToken cancellationToken,
            int revision)
        {
            bool Current() => !cancellationToken.IsCancellationRequested && revision == _musicPlaybackRevision;
            if (!Current())
                yield break;

            // Video playback keeps the same owner and restarts the existing clip.
            StreamingMusic music = _musicStream ??= new StreamingMusic(() => _resourceProvider.OpenMusic(musicFileVirtualPath));
            if (music.Clip != null)
                music.PrepareSeek(0);
            while (Current() && !music.Ready)
                yield return null;
            if (!Current())
                yield break;

            try
            {
                _musicPlayer.clip = music.GetClip(musicFileVirtualPath);
            }
            catch (Exception error)
            {
                Engine.Logging.EngineLogger.LogException(error);
                ReleaseMusic();
                yield break;
            }
            _musicPlayer.volume = EffectiveMusicVolume;
            _musicPlayer.loop = loopCount == -1;
            do
            {
                _musicPlayer.Play();
                // A device interruption can transiently clear isPlaying. Only a
                // new owner, a stop or a decoder error ends an infinite cue.
                while (Current() && music.Error == null &&
                    (loopCount == -1 || _musicPlayer.isPlaying || AudioListener.pause))
                    yield return null;
                if (Current() && music.Error == null && loopCount > 1)
                {
                    music.PrepareSeek(0);
                    while (Current() && !music.Ready)
                        yield return null;
                }
            }
            while (Current() && music.Error == null && --loopCount > 0);

            if (Current())
            {
                if (music.Error != null)
                    Engine.Logging.EngineLogger.LogException(music.Error);
                ReleaseMusic();
            }
        }

        internal void BeginBattleMusic(bool hasSeparateTrack, bool replacesScriptMusic)
        {
            bool hasOverride = !string.IsNullOrEmpty(_currentScriptMusic);
            bool hasScriptTrack = hasOverride && !_currentScriptMusic.Equals(AudioConstants.StopMusicName,
                StringComparison.OrdinalIgnoreCase);
            _resumeSceneMusicAfterBattle = hasSeparateTrack &&
                (!hasOverride && !string.IsNullOrEmpty(_currentMusicClipName) ||
                 replacesScriptMusic && hasScriptTrack);
            if (replacesScriptMusic && (hasScriptTrack || _suppressedCheckpointMusic != null))
                StopScriptMusic(resumeSceneMusic: false);

            _musicPlayer.mute = hasSeparateTrack;
            _retainedBattleMusic = !hasSeparateTrack && !replacesScriptMusic && hasScriptTrack ? _musicCts : null;
            _retainedMusicGain = 1f;
            SetWorldSfxMuteReason(WorldSfxMuteReasons.BattleMusicSession, true);
        }

        internal void ApplyBattleResultMusic(float gain, bool stop)
        {
            if (!ReferenceEquals(_retainedBattleMusic, _musicCts) || _musicCts.IsCancellationRequested)
                return;

            _retainedMusicGain = gain;
            _musicPlayer.volume = EffectiveMusicVolume;
            if (stop)
            {
                // Cancel pending playback of the same track as well as the active source.
                _musicCts.Cancel();
                ReleaseMusic();
            }
        }

        internal void EndBattleMusic(bool restoreOverworld)
        {
            bool stoppedRetainedTrack = ReferenceEquals(_retainedBattleMusic, _musicCts) && _musicCts.IsCancellationRequested;
            bool resumeSceneMusic = restoreOverworld && _resumeSceneMusicAfterBattle &&
                string.IsNullOrEmpty(_currentScriptMusic) && !_musicPlayer.isPlaying;
            _resumeSceneMusicAfterBattle = false;
            _retainedBattleMusic = null;
            _retainedMusicGain = 1f;
            _musicPlayer.volume = _musicVolume;
            if (!restoreOverworld && string.IsNullOrEmpty(_currentScriptMusic))
            {
                BeginMusicPlayback(string.Empty);
            }
            _musicPlayer.mute = false;
            SetWorldSfxMuteReason(WorldSfxMuteReasons.BattleMusicSession, false);

            if (stoppedRetainedTrack)
                StopScriptMusic(restoreOverworld);
            else if (resumeSceneMusic)
                ResumeSceneMusic();
        }

        internal void MuteOverworldMusic() => _musicPlayer.mute = true;

        public string GetCurrentScriptMusic()
        {
            return _currentScriptMusic;
        }

        // Same-name plays may overlap. A stop cancels every pending load and repeat
        // for that source, even if a new play reuses the name in the same frame.
        private CancellationToken GetCameraSfxToken(string name)
        {
            if (!_cameraSfx.TryGetValue(name, out CancellationTokenSource owner))
            {
                owner = new CancellationTokenSource();
                _cameraSfx.Add(name, owner);
            }

            return owner.Token;
        }

        private void StopCameraSfx(string name)
        {
            if (_cameraSfx.Remove(name, out CancellationTokenSource owner))
            {
                owner.Cancel();
                owner.Dispose();
                Execute(new StopSfxPlayingAtGameEntityRequest(_cameraEntity, name, disposeSource: true));
            }
        }

        private void ClearCameraSfx()
        {
            foreach (string name in _cameraSfx.Keys.ToArray())
            {
                StopCameraSfx(name);
            }
        }

        private void DestroyAllSfxAudioSource()
        {
#if PAL3
            ClearNative2DSounds();
#endif
            ClearCameraSfx();
            _worldSfx.Clear();
        }

        private void ChangeAllSfxAudioSourceMuteSetting(bool mute)
        {
            SetWorldSfxUserMuted(mute);
        }

        public void Execute(PlaySfxCommand command)
        {
            if (_uiFeedbackDispatchDepth > 0 && command.LoopCount == 1)
            {
                PlayUiFeedbackSfx(command.SfxName);
                return;
            }

#if PAL3
            RequestNative2DSound(command.SfxName, command.LoopCount);
#elif PAL3A
            string sfxName = command.SfxName.ToUpperInvariant();
            if (command.LoopCount == -1)
            {
                StopCameraSfx(sfxName);
                return;
            }

            Pal3.Instance.StartCoroutine(AttachSfxToGameEntityAndPlaySfxAsync(
                _cameraEntity,
                _resourceProvider.GetSfxFilePath(sfxName),
                sfxName,
                loopCount: command.LoopCount == 0 ? -1 : command.LoopCount,
                1f,
                cancellationToken: GetCameraSfxToken(sfxName)));
#endif
        }

        internal CancellationToken BeginMovementSfx()
        {
            // A previous walk clip can finish loading after a cached run clip.
            CancelMovementSfx();
            _movementSfxCts = new CancellationTokenSource();
            return _movementSfxCts.Token;
        }

        private void CancelMovementSfx()
        {
            _movementSfxCts?.Cancel();
            _movementSfxCts?.Dispose();
            _movementSfxCts = null;
        }

        private void CancelSceneAudio()
        {
            CancelMovementSfx();
            _sceneAudioCts.Cancel();
            _sceneAudioCts.Dispose();
        }

        public void Execute(AttachSfxToGameEntityRequest request)
        {
            string sfxFilePath = _resourceProvider.GetSfxFilePath(request.SfxName);
            CancellationToken cancellationToken = request.AudioSourceName == AudioConstants.PlayerActorMovementSfxAudioSourceName
                ? BeginMovementSfx()
                : _sceneAudioCts.Token;
            Pal3.Instance.StartCoroutine(StartWithDelayAsync(request.StartDelayInSeconds,
                AttachSfxToGameEntityAndPlaySfxAsync(request.Parent,
                    sfxFilePath,
                    request.AudioSourceName,
                    request.LoopCount,
                    request.Volume,
                    request.Interval,
                    cancellationToken),
                cancellationToken));
        }

        public void Execute(StopSfxPlayingAtGameEntityRequest command)
        {
            if (command.AudioSourceName == AudioConstants.PlayerActorMovementSfxAudioSourceName)
            {
                CancelMovementSfx();
            }

            if (command.Parent == null || command.Parent.IsNativeObjectDisposed)
                return;

            IGameEntity audioSourceParent = command.Parent.FindChild(command.AudioSourceName);
            if (audioSourceParent.IsNullOrDisposed())
                return;

            AudioSource audioSource = audioSourceParent.GetComponentInChildren<AudioSource>();
            if (audioSource == null)
                return;

            audioSource.Stop();
            audioSource.clip = null;

            if (command.DisposeSource)
            {
                _worldSfx.Unregister(audioSource);
                // Destroy is deferred. A same-frame replay must find a fresh source.
                audioSourceParent.Name = string.Empty;
                audioSourceParent.Destroy();
            }
            else
            {
                _worldSfx.MarkStopped(audioSource);
            }
        }

        private bool SuppressCombatMusic(string name) =>
            !_gameSettings.IsTurnBasedCombatEnabled &&
            (MusicConstants.CombatMusicInfo.Values.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                string.Equals(name, "PI25A", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "PI25", StringComparison.OrdinalIgnoreCase));

        internal void RestoreScriptMusic(string name, int loop)
        {
            if (string.IsNullOrEmpty(name))
            {
                Pal3.Instance.Execute(new StopScriptMusicCommand());
                return;
            }

            var command = new PlayScriptMusicCommand(name, loop);
            if (SuppressCombatMusic(name))
            {
                // Keep the archived cue for another device without suppressing local scene music.
                StopScriptMusic(resumeSceneMusic: true);
                _suppressedCheckpointMusic = command;
                return;
            }
            Pal3.Instance.Execute(command);
        }

        public void Execute(PlayScriptMusicCommand command)
        {
            if (SuppressCombatMusic(command.MusicName))
                return;

            _suppressedCheckpointMusic = null;
            if (string.Equals(command.MusicName, AudioConstants.StopMusicName, StringComparison.OrdinalIgnoreCase))
            {
                // NONE is an explicit script override that must survive scene changes and checkpoints.
                _currentScriptMusic = AudioConstants.StopMusicName;
                ScriptMusicLoop = command.Loop;
                BeginMusicPlayback(string.Empty);
                return;
            }

            _currentScriptMusic = command.MusicName;
            ScriptMusicLoop = command.Loop;
            CancellationToken token = BeginMusicPlayback(command.MusicName, command.Loop == 0 ? -1 : command.Loop);
            string musicFileVirtualPath = FileConstants.GetMusicFileVirtualPath(command.MusicName);
            Pal3.Instance.StartCoroutine(PlayMusicAsync(musicFileVirtualPath,
                command.Loop == 0 ? -1 : command.Loop,
                token, _musicPlaybackRevision));
        }

        public void Execute(StopScriptMusicCommand command) => StopScriptMusic(resumeSceneMusic: true);

        private void StopScriptMusic(bool resumeSceneMusic)
        {
            _suppressedCheckpointMusic = null;
            if (string.IsNullOrEmpty(_currentScriptMusic))
                return;

            _currentScriptMusic = string.Empty;
            ScriptMusicLoop = 0;
            BeginMusicPlayback(string.Empty);

            if (resumeSceneMusic)
                ResumeSceneMusic();
        }

        private void ResumeSceneMusic()
        {
            if (_sceneManager.GetCurrentScene() is { } scene)
            {
                ScnSceneInfo sceneInfo = scene.GetSceneInfo();
                Pal3.Instance.StartCoroutine(PlaySceneMusicAsync(sceneInfo.CityName, sceneInfo.SceneName));
            }
        }

        public void Execute(ScenePreLoadingNotification command)
        {
            DiscardVideoMusic();
            DestroyAllSfxAudioSource();
            SetWorldSfxMuteReason(WorldSfxMuteReasons.BattleMusicSession, false);
            CancelSceneAudio();
            _sceneAudioCts = new CancellationTokenSource();
        }

#if PAL3A
        // M17/2001 starts P23 indefinitely. The portal and Pangu use their
        // own scene music, including when entered through an older save.
        internal static bool IsStaleWindMusic(string city, string room, string cue, int loop) =>
            loop == 0 && string.Equals(cue, "P23", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(city, "m18", StringComparison.OrdinalIgnoreCase) ||
             (string.Equals(city, "m02", StringComparison.OrdinalIgnoreCase) && room == "2"));
#endif

        public void Execute(ScenePostLoadingNotification command)
        {
#if PAL3A
            if (IsStaleWindMusic(command.NewSceneInfo.CityName, command.NewSceneInfo.SceneName, _currentScriptMusic, ScriptMusicLoop))
                StopScriptMusic(resumeSceneMusic: false);
#endif
            if (string.IsNullOrEmpty(_currentScriptMusic))
            {
                Pal3.Instance.StartCoroutine(
                    PlaySceneMusicAsync(command.NewSceneInfo.CityName, command.NewSceneInfo.SceneName));
            }
        }

        public void Execute(ResetGameStateCommand command)
        {
            _suppressedCheckpointMusic = null;
            DiscardVideoMusic();
            DestroyAllSfxAudioSource();
            SetWorldSfxMuteReason(WorldSfxMuteReasons.BattleMusicSession, false);
            CancelSceneAudio();
            _sceneAudioCts = new CancellationTokenSource();
            _currentScriptMusic = string.Empty;
            ScriptMusicLoop = 0;
            BeginMusicPlayback(string.Empty);
        }

        public void Execute(GameStateChangedNotification command)
        {
            GameStateManager states = ServiceLocator.GetExisting<GameStateManager>();
            if (states != null && (states.GetCurrentState() != command.NewState ||
                    command.TransitionGeneration != 0 && command.TransitionGeneration != states.TransitionGeneration))
                return;

            bool isVideo = command.NewState == GameState.VideoPlaying;
            bool isCombat = command.NewState == GameState.Combat;

            if (isVideo)
            {
                BeginVideoMusic(command.PreviousState);
                _musicPlayer.Stop();
                _musicPlayer.mute = true;
            }

            UpdateWorldSfxStateReasons(video: isVideo, combatState: isCombat);

            if (!isVideo && command.PreviousState == GameState.VideoPlaying)
            {
                if (!isCombat)
                {
                    _musicPlayer.mute = false;
                }

                EndVideoMusic(command.NewState);
            }
        }
    }
}
