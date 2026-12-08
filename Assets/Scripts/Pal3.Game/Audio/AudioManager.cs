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
    using Engine.Extensions;
    using Engine.Services;
    using GameSystems.Battle;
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
        private readonly GameResourceProvider _resourceProvider;
        private readonly SceneManager _sceneManager;
        private readonly GameSettings _gameSettings;

        private float _musicVolume;
        private float _sfxVolume;

        private string _currentMusicClipName = string.Empty;
        private string _currentScriptMusic = string.Empty;
        private readonly List<string> _playingSfxSourceNames = new();

        // TODO: Maybe it is better to control movement sfx
        // by the player gameplay controller instead of AudioManager?
        private bool _playerMovementSfxInProgress;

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
            _sfxVolume = _gameSettings.SfxVolume;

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
            _worldSfx.Clear();
#if PAL3
            DisposeNative2DSounds();
#endif
            DisposeUiFeedbackSounds();
            _videoMusicRestore = null;
            _retainedBattleMusic = null;
            _sceneAudioCts.Cancel();
            _sceneAudioCts.Dispose();
            _musicCts.Cancel();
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
                _musicPlayer.Stop();
                yield break;
            }

            if (_musicPlayer.isPlaying &&
                string.Equals(_currentMusicClipName, musicName, StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            CancellationToken token = BeginMusicPlayback(musicName);
            string musicFileVirtualPath = FileConstants.GetMusicFileVirtualPath(musicName);
            string musicFileCachePath = _resourceProvider.GetMusicFilePathInCacheFolder(musicFileVirtualPath);

            yield return PlayMusicAsync(musicFileVirtualPath, musicFileCachePath, -1, token, _musicPlaybackRevision);
        }

        private IEnumerator PlayAudioClipAsync(AudioSource audioSource,
            AudioClip audioClip,
            int loopCount,
            float interval,
            float volume,
            CancellationToken cancellationToken,
            Func<bool> isCurrent = null,
            bool isWorldSfx = false)
        {
            if (audioSource == null || !audioSource.isActiveAndEnabled || cancellationToken.IsCancellationRequested || isCurrent?.Invoke() == false)
                yield break;

            if (loopCount == -1 && interval == 0f)
            {
                if (audioSource.clip != null)
                {
                    audioSource.Stop();
                }

                audioSource.clip = audioClip;
                audioSource.volume = volume;
                audioSource.loop = true;
                if (isWorldSfx)
                {
                    StartWorldSfxLoop(audioSource);
                }
                else
                {
                    audioSource.Play();
                }
            }
            else if (loopCount == -1 && interval > 0f)
            {
                if (isWorldSfx)
                {
                    _worldSfx.MarkStopped(audioSource);
                }

                while (!cancellationToken.IsCancellationRequested && audioSource != null && isCurrent?.Invoke() != false)
                {
                    if (!audioSource.isActiveAndEnabled || isWorldSfx && _worldSfx.IsSuspended)
                    {
                        yield return null;
                        continue;
                    }

                    audioSource.PlayOneShot(audioClip, volume);
                    yield return CoroutineYieldInstruction.WaitForSeconds(audioClip.length + interval);
                }
            }
            else
            {
                if (isWorldSfx)
                {
                    _worldSfx.MarkStopped(audioSource);
                }

                while (--loopCount >= 0 && !cancellationToken.IsCancellationRequested && audioSource != null && isCurrent?.Invoke() != false)
                {
                    if (audioSource.isActiveAndEnabled && (!isWorldSfx || !_worldSfx.IsSuspended))
                    {
                        audioSource.PlayOneShot(audioClip, volume);
                    }

                    yield return CoroutineYieldInstruction.WaitForSeconds(audioClip.length);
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

            yield return _resourceProvider.LoadAudioClipAsync(sfxFilePath, AudioType.WAV, streamAudio: false,
                audioClip => { sfxAudioClip = audioClip; });

            if (parent.IsNullOrDisposed() ||
                cancellationToken.IsCancellationRequested ||
                sfxAudioClip == null)
                yield break;

            if (parent.NativeObject != _cameraEntity.NativeObject &&
                audioSourceName == AudioConstants.PlayerActorMovementSfxAudioSourceName &&
                _playerMovementSfxInProgress == false)
            {
                yield break; // Means movement sfx is already stopped before it started due to the delay of the coroutine
            }

            if (parent.NativeObject == _cameraEntity.NativeObject &&
                !_playingSfxSourceNames.Contains(audioSourceName))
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
            RegisterWorldSfxSource(audioSource);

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
            _musicCts.Dispose();
            _musicCts = new CancellationTokenSource();
            if (replacesRetainedTrack)
            {
                _musicPlayer.Stop();
                _musicPlayer.volume = _musicVolume;
            }
            return _musicCts.Token;
        }

        private IEnumerator PlayMusicAsync(string musicFileVirtualPath,
            string musicFileCachePath,
            int loopCount,
            CancellationToken cancellationToken,
            int revision)
        {
            bool Current() => !cancellationToken.IsCancellationRequested && revision == _musicPlaybackRevision;
            if (!Current())
                yield break;
            yield return _resourceProvider.ExtractAndMoveMp3FileToCacheFolderAsync(musicFileVirtualPath, musicFileCachePath);
            if (!Current())
                yield break;

            AudioClip musicClip = null;
            yield return _resourceProvider.LoadAudioClipAsync(musicFileCachePath, AudioType.MPEG, streamAudio: true,
                audioClip => { musicClip = audioClip; });

            if (musicClip == null || !Current())
                yield break;

            float volume = loopCount == -1 ? EffectiveMusicVolume : _musicVolume;
            yield return PlayAudioClipAsync(_musicPlayer, musicClip, loopCount, 0f, volume, cancellationToken, Current);
        }

        internal void BeginBattleMusic(bool hasSeparateTrack, bool replacesScriptMusic)
        {
            bool hasOverride = !string.IsNullOrEmpty(_currentScriptMusic);
            bool hasScriptTrack = hasOverride && !_currentScriptMusic.Equals(AudioConstants.StopMusicName,
                StringComparison.OrdinalIgnoreCase);
            _resumeSceneMusicAfterBattle = hasSeparateTrack &&
                (!hasOverride && !string.IsNullOrEmpty(_currentMusicClipName) ||
                 replacesScriptMusic && hasScriptTrack);
            if (replacesScriptMusic && hasScriptTrack)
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
                _musicPlayer.Stop();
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
                _musicPlayer.Stop();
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

        private void DestroyAllSfxAudioSource()
        {
#if PAL3
            ClearNative2DSounds();
#endif
            // Destroy current playing sfx
            foreach (IGameEntity audioSourceParent in _playingSfxSourceNames
                         .Select(sfxName => _cameraEntity.FindChild(sfxName)))
            {
                if (audioSourceParent?.GetComponent<AudioSource>() is { } audioSource)
                {
                    _worldSfx.Unregister(audioSource);
                    audioSource.Stop();
                }

                audioSourceParent?.Destroy();
            }

            _playingSfxSourceNames.Clear();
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
            string sfxName = command.SfxName.ToUpper();
            int loopCount = command.LoopCount;

            switch (loopCount)
            {
                case 0: // start playing sfx indefinitely for the given sfxName
                    _playingSfxSourceNames.Add(sfxName);
                    Pal3.Instance.StartCoroutine(AttachSfxToGameEntityAndPlaySfxAsync(
                        _cameraEntity,
                        _resourceProvider.GetSfxFilePath(sfxName),
                        sfxName, // use sfx name as audio source name
                        loopCount: -1, // loop indefinitely
                        _sfxVolume,
                        interval: 0f,
                        _sceneAudioCts.Token));
                    break;
                case -1: // stop playing sfx by sfxName
                    _playingSfxSourceNames.Remove(sfxName);
                    Execute(new StopSfxPlayingAtGameEntityRequest(
                        _cameraEntity,
                        sfxName,
                        disposeSource: true));
                    break;
                default:
                {
                    _playingSfxSourceNames.Add(sfxName);
                    string sfxFilePath = _resourceProvider.GetSfxFilePath(sfxName);
                    CancellationToken cancellationToken = _sceneAudioCts.Token;
                    Pal3.Instance.StartCoroutine(AttachSfxToGameEntityAndPlaySfxAsync(
                        _cameraEntity,
                        sfxFilePath,
                        sfxName, // use sfx name as audio source name
                        loopCount,
                        _sfxVolume,
                        interval: 0f,
                        cancellationToken));
                    break;
                }
            }
#endif
        }

        public void Execute(AttachSfxToGameEntityRequest request)
        {
            if (request.AudioSourceName == AudioConstants.PlayerActorMovementSfxAudioSourceName)
            {
                _playerMovementSfxInProgress = true;
            }

            string sfxFilePath = _resourceProvider.GetSfxFilePath(request.SfxName);
            CancellationToken cancellationToken = _sceneAudioCts.Token;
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
                _playerMovementSfxInProgress = false;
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
                audioSourceParent.Destroy();
            }
            else
            {
                _worldSfx.MarkStopped(audioSource);
            }
        }

        public void Execute(PlayScriptMusicCommand command)
        {
            if (string.Equals(command.MusicName, AudioConstants.StopMusicName, StringComparison.OrdinalIgnoreCase))
            {
                // NONE is an explicit script override that must survive scene changes and checkpoints.
                _currentScriptMusic = AudioConstants.StopMusicName;
                BeginMusicPlayback(string.Empty);
                _musicPlayer.Stop();
                return;
            }

            // Ignore combat music if combat is not enabled
            if (!ServiceLocator.Instance.Get<BattleCoordinator>().EncountersEnabled)
            {
                if (MusicConstants.CombatMusicInfo.Any(musicInfo =>
                        command.MusicName.Equals(musicInfo.Value, StringComparison.OrdinalIgnoreCase)) ||
                    command.MusicName.Equals("PI25A", StringComparison.OrdinalIgnoreCase) ||
                    command.MusicName.Equals("PI25", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            _currentScriptMusic = command.MusicName;
            CancellationToken token = BeginMusicPlayback(command.MusicName, command.Loop == 0 ? -1 : command.Loop);
            string musicFileVirtualPath = FileConstants.GetMusicFileVirtualPath(command.MusicName);
            string musicFileCachePath = _resourceProvider.GetMusicFilePathInCacheFolder(musicFileVirtualPath);
            Pal3.Instance.StartCoroutine(PlayMusicAsync(musicFileVirtualPath,
                musicFileCachePath,
                command.Loop == 0 ? -1 : command.Loop,
                token, _musicPlaybackRevision));
        }

        public void Execute(StopScriptMusicCommand command) => StopScriptMusic(resumeSceneMusic: true);

        private void StopScriptMusic(bool resumeSceneMusic)
        {
            if (string.IsNullOrEmpty(_currentScriptMusic))
                return;

            if (_musicPlayer.isPlaying)
            {
                _musicPlayer.Stop();
            }

            _currentScriptMusic = string.Empty;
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
            _videoMusicRestore = null;
            DestroyAllSfxAudioSource();
            SetWorldSfxMuteReason(WorldSfxMuteReasons.BattleMusicSession, false);
            _sceneAudioCts.Cancel();
            _sceneAudioCts.Dispose();
            _sceneAudioCts = new CancellationTokenSource();
        }

        public void Execute(ScenePostLoadingNotification command)
        {
            if (string.IsNullOrEmpty(_currentScriptMusic))
            {
                Pal3.Instance.StartCoroutine(
                    PlaySceneMusicAsync(command.NewSceneInfo.CityName, command.NewSceneInfo.SceneName));
            }
        }

        public void Execute(ResetGameStateCommand command)
        {
            _videoMusicRestore = null;
            DestroyAllSfxAudioSource();
            SetWorldSfxMuteReason(WorldSfxMuteReasons.BattleMusicSession, false);
            _sceneAudioCts.Cancel();
            _sceneAudioCts.Dispose();
            _sceneAudioCts = new CancellationTokenSource();
            _currentScriptMusic = string.Empty;
            BeginMusicPlayback(string.Empty);
            _musicPlayer.Stop();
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
                if (_musicPlayer.isPlaying)
                {
                    _musicPlayer.Stop();
                }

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
