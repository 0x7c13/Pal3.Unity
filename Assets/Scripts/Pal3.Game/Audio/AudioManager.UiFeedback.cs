// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Audio
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;
    using Core.Command.SceCommands;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.DataLoader;
    using Engine.Extensions;
    using UI;
    using UnityEngine;

    public sealed partial class AudioManager
    {
        internal sealed class UiFeedbackPlayback
        {
            internal string SfxName;
            internal IGameEntity Entity;
            internal AudioSource Source;
            internal AudioClip Clip;
            internal float Duration;
            internal double StartedAt;
            internal bool IsLoading;
            internal bool IsPlaying;
            internal bool IsCompleted;
        }

        private readonly AudioSource _buttonSource;
        private readonly AudioSource _effectSource;
        private readonly AudioClip[] _buttonClips = LoadButtonClips();
        private readonly AudioClip[] _effectClips = LoadClips(typeof(UiEffect));
        private int _buttonFrame = -1;

        private AudioSource CreateUiSource()
        {
            var source = _musicPlayer.gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.volume = _sfxVolume;
            return source;
        }

        internal static AudioClip[] LoadButtonClips() => LoadClips(typeof(UiCue));

        internal static AudioClip[] LoadClips(Type type)
        {
            string[] names = Enum.GetNames(type);
            var clips = new AudioClip[names.Length];
            for (int i = 0; i < names.Length; i++)
                clips[i] = Resources.Load<AudioClip>("UI/Bamboo/" + names[i]);
            return clips;
        }

        // Action handlers get first choice. The shared input fallback runs after them.
        internal void PlayButton(UiCue cue)
        {
            if (_uiFeedbackDisposed || _buttonFrame == Time.frameCount)
                return;
            _buttonFrame = Time.frameCount;
            PlayClip(_buttonSource, _buttonClips[(int)cue]);
        }

        // Animation cues can coincide with a button press, independently of its input fallback.
        internal void PlayEffect(UiEffect effect) => PlayClip(_effectSource, _effectClips[(int)effect]);

        internal void StopUiEffects()
        {
            if (!_uiFeedbackDisposed)
                _effectSource.Stop();
        }

        private void PlayClip(AudioSource source, AudioClip clip)
        {
            if (!_uiFeedbackDisposed && !IsUiFeedbackMuted && _sfxVolume > 0 && clip != null)
                source.PlayOneShot(clip);
        }

        private readonly CancellationTokenSource _uiFeedbackCts = new();
        private readonly List<UiFeedbackPlayback> _activeUiFeedbackPlaybacks = new();
        private int _uiFeedbackDispatchDepth;
        private int _uiFeedbackSequence;
        private bool _uiFeedbackDisposed;

        private bool IsUiFeedbackMuted => (_worldSfx.Reasons & WorldSfxMuteReasons.User) != 0;

        internal IReadOnlyList<UiFeedbackPlayback> ActiveUiFeedbackPlaybacks => _activeUiFeedbackPlaybacks;

        internal void RunWithUiFeedbackLifetime(Action action)
        {
            if (action == null)
            {
                return;
            }

            _uiFeedbackDispatchDepth++;
            try
            {
                action();
            }
            finally
            {
                _uiFeedbackDispatchDepth--;
            }
        }

        private static string NormalizeUiFeedbackSfxName(string sfxName)
        {
#if PAL3
            return sfxName.ToLowerInvariant();
#elif PAL3A
            return sfxName.ToUpperInvariant();
#endif
        }

        internal void PlayMiniGameSound(string name)
        {
            if (!TryPlayButton(name))
                Execute(new PlaySfxCommand(name, 1));
        }

        private bool TryPlayButton(string sfxName)
        {
            // Only translate button feedback. Story scripts can use the same WAV names.
            switch (sfxName)
            {
                case "wa001":
                    PlayButton(UiCue.Confirm);
                    return true;
                case "wa003":
                    PlayButton(UiCue.Open);
                    return true;
                case "wa004":
                    PlayButton(UiCue.Deny);
                    return true;
            }

            return false;
        }

        private void PlayUiFeedbackSfx(string sfxName)
        {
            if (_uiFeedbackDisposed || string.IsNullOrEmpty(sfxName) || _cameraEntity.IsNullOrDisposed())
            {
                return;
            }

            if (TryPlayButton(sfxName))
                return;

            _buttonFrame = Time.frameCount;
            string normalized = NormalizeUiFeedbackSfxName(sfxName);
            string sfxFilePath = _resourceProvider.GetSfxFilePath(normalized);
            UiFeedbackPlayback playback = CreateUiFeedbackPlayback(normalized);
            IEnumerator routine = RunUiFeedbackPlaybackAsync(
                playback,
                sfxFilePath,
                _uiFeedbackCts.Token,
                clipLoader: null,
                monotonicTimeProvider: null);
            try
            {
                Pal3.Instance.StartCoroutine(routine);
            }
            catch
            {
                CleanupUiFeedbackPlayback(playback);
                (routine as IDisposable)?.Dispose();
                throw;
            }
        }

        internal UiFeedbackPlayback BeginUiFeedbackPlayback(
            string sfxName,
            string sfxFilePath,
            Func<string, Action<AudioClip>, IEnumerator> clipLoader,
            Func<double> monotonicTimeProvider,
            out IEnumerator routine)
        {
            routine = null;
            if (_uiFeedbackDisposed || string.IsNullOrEmpty(sfxName) || _cameraEntity.IsNullOrDisposed())
            {
                return null;
            }

            string normalized = NormalizeUiFeedbackSfxName(sfxName);
            UiFeedbackPlayback playback = CreateUiFeedbackPlayback(normalized);
            routine = RunUiFeedbackPlaybackAsync(
                playback,
                sfxFilePath,
                _uiFeedbackCts.Token,
                clipLoader,
                monotonicTimeProvider);
            return playback;
        }

        private UiFeedbackPlayback CreateUiFeedbackPlayback(string normalizedName)
        {
            var playback = new UiFeedbackPlayback
            {
                SfxName = normalizedName,
                IsLoading = true,
            };
            _activeUiFeedbackPlaybacks.Add(playback);
            return playback;
        }

        private static double ReadMonotonicTimeSeconds(Func<double> monotonicTimeProvider)
        {
            return monotonicTimeProvider != null
                ? monotonicTimeProvider()
                : Time.realtimeSinceStartupAsDouble;
        }

        private IEnumerator RunUiFeedbackPlaybackAsync(
            UiFeedbackPlayback playback,
            string sfxFilePath,
            CancellationToken cancellationToken,
            Func<string, Action<AudioClip>, IEnumerator> clipLoader,
            Func<double> monotonicTimeProvider)
        {
            try
            {
                if (_uiFeedbackDisposed || cancellationToken.IsCancellationRequested || _cameraEntity.IsNullOrDisposed())
                {
                    yield break;
                }

                AudioClip loadedClip = null;
                IEnumerator loader = clipLoader != null
                    ? clipLoader(sfxFilePath, clip => { loadedClip = clip; })
                    : _resourceProvider.LoadAudioClipAsync(sfxFilePath, AudioType.WAV, streamAudio: true,
                        clip => { loadedClip = clip; });

                if (loader != null)
                {
                    var stack = new Stack<IEnumerator>();
                    stack.Push(loader);
                    try
                    {
                        while (stack.Count > 0 &&
                            !_uiFeedbackDisposed &&
                            !cancellationToken.IsCancellationRequested &&
                            !_cameraEntity.IsNullOrDisposed())
                        {
                            IEnumerator current = stack.Peek();
                            if (!current.MoveNext())
                            {
                                stack.Pop();
                                (current as IDisposable)?.Dispose();
                            }
                            else if (current.Current is IEnumerator nested)
                            {
                                stack.Push(nested);
                            }
                            else
                            {
                                yield return current.Current;
                            }
                        }
                    }
                    finally
                    {
                        while (stack.Count > 0)
                        {
                            (stack.Pop() as IDisposable)?.Dispose();
                        }
                    }
                }

                playback.IsLoading = false;
                if (_uiFeedbackDisposed ||
                    cancellationToken.IsCancellationRequested ||
                    _cameraEntity.IsNullOrDisposed() ||
                    loadedClip == null)
                {
                    yield break;
                }

                string entityName = $"UiFeedback_{playback.SfxName}_{++_uiFeedbackSequence}";
                IGameEntity entity = GameEntityFactory.Create(entityName, _cameraEntity);
                AudioSource source = entity.GetOrAddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.loop = false;
                source.ignoreListenerPause = false;
                source.ignoreListenerVolume = false;
                source.clip = loadedClip;
                source.volume = _sfxVolume;
                source.mute = IsUiFeedbackMuted;

                playback.Entity = entity;
                playback.Source = source;
                playback.Clip = loadedClip;

                double durationSeconds = WaveClipLoader.GetDurationSeconds(loadedClip);
                playback.Duration = (float)durationSeconds;
                playback.IsPlaying = true;
                source.Play();

                // Anchor lifetime to monotonic wall time at source.Play() so synchronous
                // pre-play work in the same frame (e.g. save I/O) is never charged to the clip.
                double startTime = ReadMonotonicTimeSeconds(monotonicTimeProvider);
                playback.StartedAt = startTime;

                if (durationSeconds > 0d)
                {
                    while (!_uiFeedbackDisposed &&
                        !cancellationToken.IsCancellationRequested &&
                        !entity.IsNullOrDisposed())
                    {
                        yield return null;
                        if (_uiFeedbackDisposed ||
                            cancellationToken.IsCancellationRequested ||
                            entity.IsNullOrDisposed() ||
                            // Wall time is a minimum lifetime, including silent/native-disabled QA.
                            // A live DSP voice can finish later; let it end instead of truncating it.
                            ReadMonotonicTimeSeconds(monotonicTimeProvider) - startTime >= durationSeconds && !source.isPlaying)
                        {
                            break;
                        }
                    }
                }
            }
            finally
            {
                CleanupUiFeedbackPlayback(playback);
            }
        }

        private void CleanupUiFeedbackPlayback(UiFeedbackPlayback playback)
        {
            if (playback == null)
            {
                return;
            }

            playback.IsLoading = false;
            playback.IsPlaying = false;
            playback.IsCompleted = true;
            _activeUiFeedbackPlaybacks.Remove(playback);

            if (playback.Source != null)
            {
                playback.Source.Stop();
                playback.Source.clip = null;
                playback.Source = null;
            }

            if (!playback.Entity.IsNullOrDisposed())
            {
                playback.Entity.Destroy();
            }

            playback.Entity = null;
        }

        private void ChangeUiFeedbackVolume()
        {
            _buttonSource.volume = _effectSource.volume = _sfxVolume;
            for (int i = 0; i < _activeUiFeedbackPlaybacks.Count; i++)
            {
                AudioSource source = _activeUiFeedbackPlaybacks[i].Source;
                if (source != null)
                {
                    source.volume = _sfxVolume;
                }
            }
        }

        private void ChangeUiFeedbackMute()
        {
            bool muted = IsUiFeedbackMuted;
            _buttonSource.mute = _effectSource.mute = muted;
            for (int i = 0; i < _activeUiFeedbackPlaybacks.Count; i++)
            {
                AudioSource source = _activeUiFeedbackPlaybacks[i].Source;
                if (source != null)
                {
                    source.mute = muted;
                }
            }
        }

        private void DisposeUiFeedbackSounds()
        {
            if (_uiFeedbackDisposed)
            {
                return;
            }

            _uiFeedbackDisposed = true;
            if (_buttonSource != null)
            {
                _buttonSource.Stop();
                _buttonSource.Destroy();
            }
            if (_effectSource != null)
            {
                _effectSource.Stop();
                _effectSource.Destroy();
            }
            _uiFeedbackCts.Cancel();
            _uiFeedbackCts.Dispose();
            UiFeedbackPlayback[] snapshot = _activeUiFeedbackPlaybacks.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                CleanupUiFeedbackPlayback(snapshot[i]);
            }
        }
    }
}
