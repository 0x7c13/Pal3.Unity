// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Audio
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.DataLoader;
    using Engine.Extensions;
    using UnityEngine;

    public sealed partial class AudioManager
    {
        private sealed class Native2DRequest
        {
            internal string Name;
            internal int Loops;
            internal object Generation;
            internal CancellationToken Cancellation;
            internal bool Ready;
            internal bool Canceled;
            internal AudioClip Clip;
            internal Native2DSoundPolicy.Playback Playback;
        }

        private sealed class Native2DLoad
        {
            internal string Name;
            internal object Generation;
            internal CancellationToken Cancellation;
            internal bool Ready;
            internal AudioClip Clip;
            internal readonly List<Native2DRequest> Requests = new();
        }

        private readonly Native2DSoundPolicy _native2DSoundPolicy = new();
        private readonly Queue<Native2DRequest> _native2DSoundRequests = new();
        private readonly Dictionary<string, Native2DLoad> _native2DSoundLoads = new(StringComparer.OrdinalIgnoreCase);
        private readonly IGameEntity[] _native2DSoundEntities = new IGameEntity[Native2DSoundPolicy.SlotCount];
        private readonly AudioSource[] _native2DSoundSources = new AudioSource[Native2DSoundPolicy.SlotCount];
        private readonly Native2DSoundPolicy.Playback[] _native2DSoundBindings = new Native2DSoundPolicy.Playback[Native2DSoundPolicy.SlotCount];
        private readonly bool[] _native2DSoundSilentTiming = new bool[Native2DSoundPolicy.SlotCount];
        private readonly double[] _native2DSoundEnds = new double[Native2DSoundPolicy.SlotCount];
        private readonly bool[] _native2DSoundPausedBySuspension = new bool[Native2DSoundPolicy.SlotCount];
        private readonly bool[] _native2DSoundPendingPlay = new bool[Native2DSoundPolicy.SlotCount];
        private object _native2DSoundGeneration = new();
        private bool _native2DSoundDraining;
        private bool _native2DSoundMuted;
        private bool _native2DSoundsSuspended;
        private bool _native2DSoundDisposed;

        private bool EffectiveNative2DSoundMute => _native2DSoundMuted || _worldSfx.IsEffectiveMuted;

        private static string NormalizeNative2DSoundName(string name)
        {
            name = name.ToLowerInvariant();
            return name switch
            {
                "we021" => "we021a",
                "we022" => "we022a",
                _ => name,
            };
        }

        private bool IsCurrentNative2DRequest(Native2DRequest request) =>
            !_native2DSoundDisposed && !request.Canceled && !request.Cancellation.IsCancellationRequested &&
            ReferenceEquals(request.Generation, _native2DSoundGeneration) && !_cameraEntity.IsNullOrDisposed();

        private bool IsCurrentNative2DLoad(Native2DLoad load) =>
            !_native2DSoundDisposed && !load.Cancellation.IsCancellationRequested &&
            ReferenceEquals(load.Generation, _native2DSoundGeneration) && !_cameraEntity.IsNullOrDisposed();

        private Native2DRequest RequestNative2DSound(string name, int loops)
        {
            var request = new Native2DRequest
            {
                Name = NormalizeNative2DSoundName(name),
                Loops = loops,
                Generation = _native2DSoundGeneration,
            };
            if (_native2DSoundDisposed || _cameraEntity.IsNullOrDisposed() || loops < -1)
            {
                request.Canceled = true;
                return request;
            }
            request.Cancellation = _sceneAudioCts.Token;

            // Reserve the CALL ORDER before starting any potentially cached
            // or asynchronous load. Failed loads never attach/steal a handle.
            _native2DSoundRequests.Enqueue(request);
            if (loops == -1)
            {
                request.Ready = true;
                DrainNative2DSoundRequests();
                return request;
            }

            // One decoded SoundData-equivalent can back many simultaneous
            // nodes. Do not decode five clips for five same-name requests.
            if (_native2DSoundLoads.TryGetValue(request.Name, out Native2DLoad shared) && IsCurrentNative2DLoad(shared))
            {
                if (!shared.Ready)
                {
                    shared.Requests.Add(request);
                    return request;
                }
                if (shared.Clip != null)
                {
                    request.Clip = shared.Clip;
                    request.Ready = true;
                    DrainNative2DSoundRequests();
                    return request;
                }
            }
            var load = new Native2DLoad
            {
                Name = request.Name,
                Generation = request.Generation,
                Cancellation = request.Cancellation,
            };
            load.Requests.Add(request);
            _native2DSoundLoads[request.Name] = load;
            IEnumerator loader = LoadNative2DSoundClip(load);
            try
            {
                Pal3.Instance.StartCoroutine(loader);
            }
            catch
            {
                load.Clip = null;
                (loader as IDisposable)?.Dispose();
                CompleteNative2DSoundLoad(load);
                throw;
            }
            return request;
        }

        private IEnumerator LoadNative2DSoundClip(Native2DLoad load)
        {
            var loaders = new Stack<IEnumerator>();
            Exception failure = null;
            try
            {
                if (!IsCurrentNative2DLoad(load))
                    yield break;
                // Flatten this loader only, so a nested provider exception
                // also retires its reservation instead of blocking the FIFO.
                loaders.Push(_resourceProvider.LoadAudioClipAsync(
                    _resourceProvider.GetSfxFilePath(load.Name), AudioType.WAV, true,
                    clip => { if (IsCurrentNative2DLoad(load)) load.Clip = clip; }));
                while (loaders.Count > 0 && IsCurrentNative2DLoad(load))
                {
                    IEnumerator loader = loaders.Peek();
                    bool advanced;
                    object yielded = null;
                    try
                    {
                        advanced = loader.MoveNext();
                        if (advanced)
                            yielded = loader.Current;
                    }
                    catch (Exception error)
                    {
                        failure = error;
                        break;
                    }
                    if (!advanced)
                    {
                        loaders.Pop();
                        (loader as IDisposable)?.Dispose();
                    }
                    else if (yielded is IEnumerator nested)
                        loaders.Push(nested);
                    else
                        yield return yielded;
                }
            }
            finally
            {
                while (loaders.Count > 0)
                {
                    try
                    {
                        (loaders.Pop() as IDisposable)?.Dispose();
                    }
                    catch (Exception error)
                    {
                        failure ??= error;
                    }
                }
                if (failure != null)
                {
                    load.Clip = null;
                    Debug.LogException(failure);
                }
                CompleteNative2DSoundLoad(load);
            }
        }

        private void CompleteNative2DSoundLoad(Native2DLoad load)
        {
            load.Ready = true;
            foreach (Native2DRequest request in load.Requests)
            {
                if (IsCurrentNative2DRequest(request))
                    request.Clip = load.Clip;
                request.Ready = true;
            }
            load.Requests.Clear();
            DrainNative2DSoundRequests();
        }

        private void DrainNative2DSoundRequests()
        {
            if (_native2DSoundDraining || _native2DSoundDisposed)
                return;
            _native2DSoundDraining = true;
            try
            {
                RefreshNative2DSoundCompletion();
                while (_native2DSoundRequests.Count > 0)
                {
                    Native2DRequest request = _native2DSoundRequests.Peek();
                    if (!request.Ready && IsCurrentNative2DRequest(request))
                        break;
                    _native2DSoundRequests.Dequeue();
                    if (!IsCurrentNative2DRequest(request))
                        continue;
                    RefreshNative2DSoundCompletion();
                    if (request.Loops == -1)
                        StopNative2DSoundPlayback(_native2DSoundPolicy.StopFirst(request.Name));
                    else if (request.Clip != null)
                        StartNative2DSoundPlayback(request);
                }
            }
            finally
            {
                _native2DSoundDraining = false;
            }
        }

        private void EnsureNative2DSoundSources()
        {
            for (int slot = 0; slot < Native2DSoundPolicy.SlotCount; slot++)
            {
                if (_native2DSoundSources[slot] != null)
                    continue;
                IGameEntity entity = _native2DSoundEntities[slot];
                if (entity.IsNullOrDisposed())
                    _native2DSoundEntities[slot] = entity = GameEntityFactory.Create("Native 2D sample " + slot, _cameraEntity);
                AudioSource source = entity.GetOrAddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0;
                source.pitch = 1;
                source.ignoreListenerPause = false;
                source.ignoreListenerVolume = false;
                source.mute = EffectiveNative2DSoundMute;
                _native2DSoundSources[slot] = source;
            }
        }

        private void StartNative2DSoundPlayback(Native2DRequest request)
        {
            AudioClip clip = request.Clip;
            double duration = WaveClipLoader.GetDurationSeconds(clip, out bool silent);
            if (duration <= 0)
                throw new InvalidOperationException("A native 2D sound requires decoded nonempty PCM timing.");
            EnsureNative2DSoundSources();
            Native2DSoundPolicy.Playback playback = _native2DSoundPolicy.Play(request.Name, request.Loops);
            request.Playback = playback;
            if (playback.DetachedSlot >= 0)
                ResetNative2DSoundSource(playback.DetachedSlot);
            ResetNative2DSoundSource(playback.Slot);

            AudioSource source = _native2DSoundSources[playback.Slot];
            try
            {
                source.clip = clip;
                source.volume = _sfxVolume;
                source.mute = EffectiveNative2DSoundMute;
                source.loop = request.Loops != 1;
                _native2DSoundBindings[playback.Slot] = playback;
                // The disabled mixer has no DSP clock. Live clips stay on DSP time even
                // when the listener is paused or muted.
                _native2DSoundSilentTiming[playback.Slot] = silent;
                double started = silent ? Time.realtimeSinceStartupAsDouble : AudioSettings.dspTime;
                _native2DSoundEnds[playback.Slot] = request.Loops == 0 ? double.PositiveInfinity :
                    started + duration * request.Loops;
                _native2DSoundPausedBySuspension[playback.Slot] = false;
                if (_worldSfx.IsSuspended)
                {
                    _native2DSoundPendingPlay[playback.Slot] = request.Loops == 0;
                }
                else
                {
                    _native2DSoundPendingPlay[playback.Slot] = false;
                    source.Play();
                    if (!silent && request.Loops > 0)
                    {
                        source.SetScheduledEndTime(_native2DSoundEnds[playback.Slot]);
                    }
                }
            }
            catch
            {
                _native2DSoundPolicy.Complete(playback);
                ResetNative2DSoundSource(playback.Slot);
                throw;
            }
        }

        private void RefreshNative2DSoundCompletion()
        {
            double dspTime = AudioSettings.dspTime;
            double realTime = Time.realtimeSinceStartupAsDouble;
            for (int slot = 0; slot < Native2DSoundPolicy.SlotCount; slot++)
            {
                Native2DSoundPolicy.Playback playback = _native2DSoundBindings[slot];
                double now = _native2DSoundSilentTiming[slot] ? realTime : dspTime;
                if (_native2DSoundPolicy.IsPlaying(playback) && now >= _native2DSoundEnds[slot])
                {
                    _native2DSoundPolicy.Complete(playback);
                    // Keep the policy handle/age attached, as SMP_DONE does.
                    // isPlaying alone is false while Listener/native audio is
                    // paused/disabled and must not collapse same-frame calls.
                    StopNative2DSoundPlayback(playback);
                }
            }
        }

        private void StopNative2DSoundPlayback(Native2DSoundPolicy.Playback playback)
        {
            if (!_native2DSoundPolicy.IsCurrent(playback) ||
                !ReferenceEquals(_native2DSoundBindings[playback.Slot], playback))
                return;
            _native2DSoundPolicy.Complete(playback);
            _native2DSoundPausedBySuspension[playback.Slot] = false;
            _native2DSoundPendingPlay[playback.Slot] = false;
            AudioSource source = _native2DSoundSources[playback.Slot];
            if (source != null)
            {
                source.Stop();
            }
        }

        private void CancelNative2DSoundRequest(Native2DRequest request)
        {
            request.Canceled = true;
            request.Ready = true;
            if (ReferenceEquals(request.Generation, _native2DSoundGeneration))
                StopNative2DSoundPlayback(request.Playback);
            DrainNative2DSoundRequests();
        }

        private void ResetNative2DSoundSource(int slot)
        {
            AudioSource source = _native2DSoundSources[slot];
            if (source != null)
            {
                source.Stop();
                source.clip = null;
                source.loop = false;
            }
            _native2DSoundPausedBySuspension[slot] = false;
            _native2DSoundPendingPlay[slot] = false;
            _native2DSoundBindings[slot] = null;
        }

        private void ChangeNative2DSoundMute(bool mute)
        {
            _native2DSoundMuted = mute;
            SyncNative2DSoundSuspension();
        }

        private void SyncNative2DSoundSuspension()
        {
            bool wasSuspended = _native2DSoundsSuspended;
            bool isSuspended = _worldSfx.IsSuspended;
            bool effectiveMute = EffectiveNative2DSoundMute;
            _native2DSoundsSuspended = isSuspended;

            for (int slot = 0; slot < Native2DSoundPolicy.SlotCount; slot++)
            {
                AudioSource source = _native2DSoundSources[slot];
                if (source == null)
                {
                    _native2DSoundPausedBySuspension[slot] = false;
                    _native2DSoundPendingPlay[slot] = false;
                    continue;
                }

                Native2DSoundPolicy.Playback playback = _native2DSoundBindings[slot];
                bool isActiveInfiniteLoop = playback != null && playback.LoopCount == 0 &&
                    _native2DSoundPolicy.IsPlaying(playback);

                if (!wasSuspended && isSuspended)
                {
                    source.mute = true;
                    if (isActiveInfiniteLoop && !_native2DSoundPendingPlay[slot] && !_native2DSoundPausedBySuspension[slot])
                    {
                        source.Pause();
                        _native2DSoundPausedBySuspension[slot] = true;
                    }
                }
                else if (wasSuspended && !isSuspended)
                {
                    source.mute = effectiveMute;
                    if (_native2DSoundPendingPlay[slot])
                    {
                        _native2DSoundPendingPlay[slot] = false;
                        if (isActiveInfiniteLoop && source.enabled && source.clip != null)
                        {
                            source.Play();
                        }
                    }
                    else if (_native2DSoundPausedBySuspension[slot])
                    {
                        _native2DSoundPausedBySuspension[slot] = false;
                        if (isActiveInfiniteLoop && source.enabled && source.clip != null)
                        {
                            source.UnPause();
                        }
                    }
                }
                else
                {
                    source.mute = effectiveMute;
                }
            }
        }

        private void ChangeNative2DSoundVolume()
        {
            foreach (AudioSource source in _native2DSoundSources)
                if (source != null)
                    source.volume = _sfxVolume;
        }

        private void ClearNative2DSounds()
        {
            _native2DSoundGeneration = new object();
            _native2DSoundRequests.Clear();
            _native2DSoundLoads.Clear();
            _native2DSoundPolicy.Clear();
            for (int slot = 0; slot < Native2DSoundPolicy.SlotCount; slot++)
                ResetNative2DSoundSource(slot);
        }

        private void DisposeNative2DSounds()
        {
            _native2DSoundDisposed = true;
            ClearNative2DSounds();
            for (int slot = 0; slot < Native2DSoundPolicy.SlotCount; slot++)
            {
                IGameEntity entity = _native2DSoundEntities[slot];
                if (!entity.IsNullOrDisposed())
                    entity.Destroy();
                _native2DSoundEntities[slot] = null;
                _native2DSoundSources[slot] = null;
            }
        }
    }
}
#endif
