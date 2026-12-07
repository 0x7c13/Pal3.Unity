// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Video
{
    using System;
    using System.IO;
    using Core.DataReader.Bink;
    using Engine.Logging;
    using UnityEngine;

    /// <summary>
    /// Runtime MonoBehaviour that streams Bink 1 (.bik) video and audio onto a target RenderTexture
    /// using the pure C# BinkMediaPlayer and the Pal3/BinkVideo URP shader.
    /// </summary>
    public sealed class BinkVideoPlayer : MonoBehaviour
    {
        private sealed class BinkAudioFilterOutput : MonoBehaviour
        {
            private readonly BinkAudioOutputBridge _bridge = new();

            public long RealFramesConsumed => _bridge.RealFramesConsumed;
            public long UnderrunFrames => _bridge.UnderrunFrames;

            public void Bind(BinkMediaPlayer player)
            {
                _bridge.Bind(player);
            }

            public void Unbind()
            {
                _bridge.Unbind();
            }

            private void OnAudioFilterRead(float[] data, int channels)
            {
                _bridge.FillAudioBuffer(data, channels);
            }
        }

        private static readonly int YTexId = Shader.PropertyToID("_YTex");
        private static readonly int UTexId = Shader.PropertyToID("_UTex");
        private static readonly int VTexId = Shader.PropertyToID("_VTex");
        private static readonly int UvScaleId = Shader.PropertyToID("_UvScale");
        private static readonly int UvClampId = Shader.PropertyToID("_UvClamp");
        private static readonly int ContentRectId = Shader.PropertyToID("_ContentRect");
        private static readonly int ColorRangeId = Shader.PropertyToID("_ColorRange");

        private BinkMediaPlayer _player;
        private RenderTexture _targetTexture;
        private Material _material;
        private Texture2D _yTex;
        private Texture2D _uTex;
        private Texture2D _vTex;

        private GameObject _audioHost;
        private AudioSource _audioSource;
        private AudioClip _silentClip;
        private BinkAudioFilterOutput _audioFilter;
        private BinkPlaybackClock _clock;
        private int _outputSampleRate;
        private float _volume = 1f;
        private volatile bool _audioConfigResetPending;
        private volatile bool _silentClipNeedsRebuild;

        private Action _onCompleted;
        private Action<Exception> _onError;
        private int _presentedFrameIndex = -1;
        private bool _isPlaying;

        public bool IsPlaying => _isPlaying;

        private void OnEnable()
        {
            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
        }

        private void OnDisable()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
        }

        private void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            _silentClipNeedsRebuild = true;
            _audioConfigResetPending = true;
        }

        public void Play(
            Stream binkStream,
            RenderTexture targetTexture,
            float volume,
            Action onCompleted,
            Action<Exception> onError)
        {
            if (binkStream == null)
                throw new ArgumentNullException(nameof(binkStream));
            if (targetTexture == null)
                throw new ArgumentNullException(nameof(targetTexture));

            Stop();

            _targetTexture = targetTexture;
            _onCompleted = onCompleted;
            _onError = onError;
            _volume = Mathf.Clamp01(volume);
            _audioConfigResetPending = false;

            try
            {
                _outputSampleRate = Math.Max(8000, AudioSettings.outputSampleRate);
                _player = new BinkMediaPlayer(binkStream, _outputSampleRate, leaveOpen: false);
                _clock = new BinkPlaybackClock(_player.HasAudio, _outputSampleRate);

                EnsureMaterial();
                AllocatePlaneTextures(_player.Video);
                SetupAudio(_player, _volume);

                // Decode frame 0 immediately so the first frame is ready on start
                if (_player.DecodeNextFrame())
                {
                    _presentedFrameIndex = 0;
                    UploadAndBlitCurrentFrame();
                }

                _isPlaying = true;
                if (_audioSource != null && _player.HasAudio)
                {
                    _audioSource.Play();
                }
            }
            catch (Exception ex)
            {
                Action<Exception> errorHandler = _onError;
                CleanupPlayback();
                errorHandler?.Invoke(ex);
            }
        }

        public void Stop()
        {
            CleanupPlayback();
        }

        private void Update()
        {
            if (!_isPlaying || _player == null || _clock == null)
            {
                return;
            }

            try
            {
                if (_audioConfigResetPending)
                {
                    _audioConfigResetPending = false;
                    RecoverAudioAfterConfigurationChange();
                }

                // Use the same counter snapshot for recovery detection and clock advancement.
                // A callback arriving later will be handled by the next Update.
                long realFramesConsumed = _audioFilter != null ? _audioFilter.RealFramesConsumed : 0;
                long underrunFrames = _audioFilter != null ? _audioFilter.UnderrunFrames : 0;
                if (_player.HasAudio && _audioFilter != null && _clock.IsWallClockFallbackActive)
                {
                    bool resynchronized = false;
                    if (realFramesConsumed > _clock.LastObservedRealFrames)
                    {
                        ResyncAudioBufferToClock(exitWallClockFallback: true);
                        resynchronized = true;
                    }
                    else if (_outputSampleRate > 0 && _player.BufferedAudioSamples > _outputSampleRate * 2 * 2)
                    {
                        // Keep ring buffer trimmed to current video time during extended audio outages
                        // so newly decoded audio is not tail-dropped before the audio device recovers.
                        ResyncAudioBufferToClock(exitWallClockFallback: false);
                        resynchronized = true;
                    }

                    if (resynchronized)
                    {
                        // Resynchronization rebinds the bridge and resets its counters.
                        realFramesConsumed = _audioFilter.RealFramesConsumed;
                        underrunFrames = _audioFilter.UnderrunFrames;
                    }
                }

                double elapsedSeconds = _clock.Advance(
                    Time.unscaledDeltaTime,
                    realFramesConsumed,
                    underrunFrames,
                    _player.DroppedAudioFrames,
                    _player.BufferedAudioSamples > 0,
                    _player.IsEndOfStream);

                double frameDuration = _player.FrameDurationSeconds;
                int targetFrame = Math.Min(_player.Info.FrameCount - 1, (int)Math.Floor(elapsedSeconds / frameDuration));

                bool decodedNewFrame = false;
                while (_presentedFrameIndex < targetFrame && !_player.IsEndOfStream)
                {
                    if (_player.DecodeNextFrame())
                    {
                        _presentedFrameIndex++;
                        decodedNewFrame = true;
                    }
                    else
                    {
                        break;
                    }
                }

                if (decodedNewFrame)
                {
                    UploadAndBlitCurrentFrame();
                }

                double totalDuration = _player.Info.FrameCount * frameDuration;
                if (elapsedSeconds >= totalDuration ||
                    (_player.IsEndOfStream && _presentedFrameIndex >= _player.Info.FrameCount - 1))
                {
                    Action completed = _onCompleted;
                    CleanupPlayback();
                    completed?.Invoke();
                }
            }
            catch (Exception ex)
            {
                EngineLogger.LogException(ex);
                Action<Exception> errorHandler = _onError;
                CleanupPlayback();
                errorHandler?.Invoke(ex);
            }
        }

        private void OnDestroy()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            CleanupPlayback();

            if (_material != null)
            {
                Destroy(_material);
                _material = null;
            }

            if (_silentClip != null)
            {
                Destroy(_silentClip);
                _silentClip = null;
            }

            if (_audioHost != null)
            {
                Destroy(_audioHost);
                _audioHost = null;
            }
        }

        private void EnsureMaterial()
        {
            if (_material != null)
            {
                return;
            }

            Shader shader = Resources.Load<Shader>("Shaders/Pal3BinkVideo");
            if (shader == null)
            {
                shader = Shader.Find("Pal3/BinkVideo");
            }

            if (shader == null)
            {
                throw new InvalidOperationException("Failed to load Pal3/BinkVideo shader.");
            }

            _material = new Material(shader) { hideFlags = HideFlags.DontSave };
        }

        private void AllocatePlaneTextures(BinkVideoDecoder video)
        {
            ReleasePlaneTextures();

            _yTex = new Texture2D(video.YStride, video.YPaddedHeight, TextureFormat.R8, mipChain: false, linear: true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };

            _uTex = new Texture2D(video.UvStride, video.UvPaddedHeight, TextureFormat.R8, mipChain: false, linear: true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };

            _vTex = new Texture2D(video.UvStride, video.UvPaddedHeight, TextureFormat.R8, mipChain: false, linear: true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
        }

        private void SetupAudio(BinkMediaPlayer player, float volume)
        {
            if (!player.HasAudio)
            {
                return;
            }

            if (_audioHost == null)
            {
                _audioHost = new GameObject("BinkAudioOutput");
                _audioHost.transform.SetParent(transform, false);
                _audioSource = _audioHost.AddComponent<AudioSource>();
                _audioSource.playOnAwake = false;
                _audioSource.loop = true;
                _audioSource.spatialBlend = 0f;
                _audioFilter = _audioHost.AddComponent<BinkAudioFilterOutput>();
            }

            if (_silentClip == null || _silentClip.frequency != _outputSampleRate || _silentClipNeedsRebuild)
            {
                RebuildSilentClip(_outputSampleRate);
            }

            _audioSource.clip = _silentClip;
            _audioSource.loop = true;
            _audioSource.volume = Mathf.Clamp01(volume);
            _audioFilter.Bind(player);
        }

        private void RebuildSilentClip(int sampleRate)
        {
            if (_silentClip != null)
            {
                Destroy(_silentClip);
                _silentClip = null;
            }

            int clipSamples = Math.Max(4096, sampleRate / 10);
            _silentClip = AudioClip.Create("BinkSilence", clipSamples, 2, sampleRate, stream: false);
            _silentClip.SetData(new float[clipSamples * 2], 0);
            _silentClipNeedsRebuild = false;
        }

        private void RecoverAudioAfterConfigurationChange()
        {
            if (_player == null || !_player.HasAudio || _audioSource == null || _audioFilter == null || _clock == null)
            {
                return;
            }

            int newSampleRate = Math.Max(8000, AudioSettings.outputSampleRate);
            if (newSampleRate != _outputSampleRate)
            {
                _audioFilter.Unbind();
                long realBefore = _audioFilter.RealFramesConsumed;
                long droppedBefore = _player.ConsumeDroppedAudioFrames();
                double discardedSeconds = _player.SetOutputSampleRate(newSampleRate);
                _clock.OnSampleRateChanged(newSampleRate, realBefore, droppedBefore, discardedSeconds);
                _outputSampleRate = newSampleRate;
                _audioFilter.Bind(_player);
            }
            else if (_clock.IsWallClockFallbackActive)
            {
                ResyncAudioBufferToClock(exitWallClockFallback: true);
            }

            RebuildSilentClip(_outputSampleRate);
            _audioSource.clip = _silentClip;
            _audioSource.loop = true;
            _audioSource.volume = _volume;
            _audioSource.Play();
        }

        private void ResyncAudioBufferToClock(bool exitWallClockFallback)
        {
            if (_player == null || !_player.HasAudio || _audioFilter == null || _clock == null)
            {
                return;
            }

            _audioFilter.Unbind();
            long realBefore = _audioFilter.RealFramesConsumed;
            long droppedBefore = _player.ConsumeDroppedAudioFrames();
            double audioClockBefore = _clock.GetAudioClockSeconds(realBefore, droppedBefore);
            double lagSeconds = _clock.ElapsedSeconds - audioClockBefore;
            double discardedSeconds = 0.0;
            if (lagSeconds > 0.0 && _outputSampleRate > 0)
            {
                long framesToDiscardLong = (long)Math.Round(lagSeconds * _outputSampleRate);
                int framesToDiscard = framesToDiscardLong >= int.MaxValue / 2
                    ? int.MaxValue / 2
                    : (int)framesToDiscardLong;
                discardedSeconds = _player.DiscardBufferedAudioFrames(framesToDiscard);
            }

            _clock.OnAudioResynchronized(realBefore, droppedBefore, discardedSeconds, exitWallClockFallback);
            _audioFilter.Bind(_player);
        }

        private void UploadAndBlitCurrentFrame()
        {
            BinkVideoDecoder video = _player.Video;

            _yTex.LoadRawTextureData(video.YPlane);
            _yTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

            _uTex.LoadRawTextureData(video.UPlane);
            _uTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

            _vTex.LoadRawTextureData(video.VPlane);
            _vTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

            int uvWidth = video.Width >> 1;
            int uvHeight = video.Height >> 1;

            _material.SetTexture(YTexId, _yTex);
            _material.SetTexture(UTexId, _uTex);
            _material.SetTexture(VTexId, _vTex);
            _material.SetVector(UvScaleId, new Vector4(
                (float)video.Width / video.YStride,
                (float)video.Height / video.YPaddedHeight,
                (float)uvWidth / video.UvStride,
                (float)uvHeight / video.UvPaddedHeight));
            _material.SetVector(UvClampId, new Vector4(
                Mathf.Max(0f, (video.Width - 0.5f) / video.YStride),
                Mathf.Max(0f, (video.Height - 0.5f) / video.YPaddedHeight),
                Mathf.Max(0f, (uvWidth - 0.5f) / video.UvStride),
                Mathf.Max(0f, (uvHeight - 0.5f) / video.UvPaddedHeight)));
            _material.SetVector(ContentRectId, ComputeFitInsideRect(
                video.Width, video.Height, _targetTexture.width, _targetTexture.height));
            _material.SetFloat(ColorRangeId, _player.Info.Version == 'k' ? 1f : 0f);

            Graphics.Blit(null, _targetTexture, _material);
        }

        private static Vector4 ComputeFitInsideRect(int srcWidth, int srcHeight, int dstWidth, int dstHeight)
        {
            if (srcWidth <= 0 || srcHeight <= 0 || dstWidth <= 0 || dstHeight <= 0)
            {
                return new Vector4(0f, 0f, 1f, 1f);
            }

            float srcAspect = (float)srcWidth / srcHeight;
            float dstAspect = (float)dstWidth / dstHeight;

            if (Mathf.Abs(srcAspect - dstAspect) < 0.001f)
            {
                return new Vector4(0f, 0f, 1f, 1f);
            }

            if (srcAspect < dstAspect)
            {
                float normWidth = srcAspect / dstAspect;
                float margin = 0.5f * (1f - normWidth);
                return new Vector4(margin, 0f, 1f - margin, 1f);
            }
            else
            {
                float normHeight = dstAspect / srcAspect;
                float margin = 0.5f * (1f - normHeight);
                return new Vector4(0f, margin, 1f, 1f - margin);
            }
        }

        private void CleanupPlayback()
        {
            _isPlaying = false;
            _presentedFrameIndex = -1;
            _onCompleted = null;
            _onError = null;
            _audioConfigResetPending = false;
            _clock = null;

            if (_audioFilter != null)
            {
                _audioFilter.Unbind();
            }

            if (_audioSource != null)
            {
                _audioSource.Stop();
            }

            if (_player != null)
            {
                _player.Dispose();
                _player = null;
            }

            ReleasePlaneTextures();
            _targetTexture = null;
        }

        private void ReleasePlaneTextures()
        {
            if (_yTex != null)
            {
                Destroy(_yTex);
                _yTex = null;
            }
            if (_uTex != null)
            {
                Destroy(_uTex);
                _uTex = null;
            }
            if (_vTex != null)
            {
                Destroy(_vTex);
                _vTex = null;
            }
        }
    }
}
