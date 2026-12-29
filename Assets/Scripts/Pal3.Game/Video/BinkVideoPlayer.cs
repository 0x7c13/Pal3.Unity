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
    using UnityEngine.Rendering;

    /// <summary>
    /// Runtime MonoBehaviour that streams Bink 1 (.bik) video and audio onto a target RenderTexture
    /// using the pure C# BinkMediaPlayer and the Pal3/BinkVideo URP shader.
    /// </summary>
    public sealed class BinkVideoPlayer : MonoBehaviour
    {
        private sealed class BinkAudioFilterOutput : MonoBehaviour
        {
            private readonly BinkAudioOutputBridge _bridge = new();

            public void SetVolume(float volume) => _bridge.Volume = volume;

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

        private const string PackedKeyword = "BINK_PACKED";
        private const int PackedWidth = 1024;
        private static readonly int PackedLayoutId = Shader.PropertyToID("_PackedLayout");
        private static readonly int PackedOffsetsId = Shader.PropertyToID("_PackedOffsets");
        private static readonly int YTexId = Shader.PropertyToID("_YTex");
        private static readonly int UTexId = Shader.PropertyToID("_UTex");
        private static readonly int VTexId = Shader.PropertyToID("_VTex");
        private static readonly int UvScaleId = Shader.PropertyToID("_UvScale");
        private static readonly int UvClampId = Shader.PropertyToID("_UvClamp");
        private static readonly int ContentRectId = Shader.PropertyToID("_ContentRect");
        private static readonly int ColorRangeId = Shader.PropertyToID("_ColorRange");
        private static readonly int CropRectId = Shader.PropertyToID("_CropRect");

        private BinkMediaPlayer _player;
        private RenderTexture _targetTexture;
        private Material _material;
        private Texture2D _yTex;
        private Texture2D _uTex;
        private Texture2D _vTex;
        private Texture2D _packedFrame;
        private Texture2D _previousFrame;

        private GameObject _audioHost;
        private AudioSource _audioSource;
        private AudioClip _silentClip;
        private BinkAudioFilterOutput _audioFilter;
        private BinkPlaybackClock _clock;
        private int _outputSampleRate;
        private volatile bool _audioConfigResetPending;
        private volatile bool _silentClipNeedsRebuild;

        private Action _onCompleted;
        private Action<Exception> _onError;
        private int _presentedFrameIndex = -1;
        private bool _isPlaying;
        private bool _isPaused;
        private bool _audioOutputEnabled;
        private BinkContentBounds _contentBounds;
        private Action<int, int> _onVideoSize;

        internal BinkContentBounds ContentBounds => _contentBounds;

        public bool IsPlaying => _isPlaying;

        public bool IsPaused => _isPaused;

        public bool ManualUpdate
        {
            get; set;
        }

        public double TimeSeconds => _clock?.ElapsedSeconds ?? 0;

        public double DurationSeconds => _player == null ? 0 : _player.Info.FrameCount * _player.FrameDurationSeconds;

        public int VideoWidth => _player == null ? 0 : _contentBounds.Width;

        public int VideoHeight => _player == null ? 0 : _contentBounds.Height;

        internal bool UsePackedFrames
        {
            get; set;
        }

        private void Awake()
        {
            UsePackedFrames = Application.platform == RuntimePlatform.Android &&
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan;
        }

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
            Action<Exception> onError,
            bool playOnStart = true,
            Action<int, int> onVideoSize = null,
            bool audioEnabled = true,
            BinkContentBounds? contentBounds = null)
        {
            if (binkStream == null)
                throw new ArgumentNullException(nameof(binkStream));
            if (targetTexture == null)
                throw new ArgumentNullException(nameof(targetTexture));

            Stop();

            _targetTexture = targetTexture;
            _onCompleted = onCompleted;
            _onError = onError;
            _audioConfigResetPending = false;
            _audioOutputEnabled = audioEnabled;
            _onVideoSize = onVideoSize;

            try
            {
                _outputSampleRate = audioEnabled ? Math.Max(8000, AudioSettings.outputSampleRate) : 48000;
                _contentBounds = contentBounds ?? BinkVideoLayout.DetectContentBounds(binkStream);
                _player = new BinkMediaPlayer(binkStream, _outputSampleRate, leaveOpen: false);
                _clock = new BinkPlaybackClock(_player.HasAudio && audioEnabled, _outputSampleRate);
                _onVideoSize?.Invoke(_contentBounds.Width, _contentBounds.Height);

                EnsureMaterial();
                AllocatePlaneTextures(_player.Video);
                if (audioEnabled)
                    SetupAudio(_player, volume);

                // Decode frame 0 immediately so the first frame is ready on start
                if (_player.DecodeNextFrame())
                {
                    _presentedFrameIndex = 0;
                    UploadAndBlitCurrentFrame();
                }

                _isPlaying = true;
                _isPaused = !playOnStart;
                if (playOnStart && audioEnabled && _audioSource != null && _player.HasAudio)
                {
                    _audioSource.Play();
                }
            }
            catch (Exception ex)
            {
                Action<Exception> errorHandler = _onError;
                if (_player == null)
                    binkStream.Dispose();
                CleanupPlayback();
                errorHandler?.Invoke(ex);
            }
        }

        public void Stop()
        {
            CleanupPlayback();
        }

        public void SetPaused(bool paused)
        {
            if (!_isPlaying || _isPaused == paused)
                return;
            _isPaused = paused;
            if (_audioSource == null || !_audioOutputEnabled)
                return;
            if (paused)
                _audioSource.Pause();
            else if (_audioSource.timeSamples == 0 && !_audioSource.isPlaying)
                _audioSource.Play();
            else
                _audioSource.UnPause();
        }

        private void Update()
        {
            if (!ManualUpdate)
                Advance(Time.unscaledDeltaTime);
        }

        public void Advance(double deltaSeconds)
        {
            if (!_isPlaying || _isPaused || _player == null || _clock == null)
            {
                return;
            }

            try
            {
                if (_audioConfigResetPending)
                {
                    _audioConfigResetPending = false;
                    if (_audioOutputEnabled)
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
                    deltaSeconds,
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
                DestroyPlaybackObject(_material);
                _material = null;
            }

            if (_silentClip != null)
            {
                DestroyPlaybackObject(_silentClip);
                _silentClip = null;
            }

            if (_audioHost != null)
            {
                DestroyPlaybackObject(_audioHost);
                _audioHost = null;
            }
        }

        private static void DestroyPlaybackObject(UnityEngine.Object value)
        {
            if (Application.isPlaying)
                Destroy(value);
            else
                DestroyImmediate(value);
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

            if (UsePackedFrames)
            {
                // Keep all three planes in the same upload on Android Vulkan.
                // Each RGBA texel holds four consecutive bytes, including stride padding.
                int bytes = video.YPlane.Length + video.UPlane.Length + video.VPlane.Length;
                int rowBytes = PackedWidth * 4;
                int rows = (bytes + rowBytes - 1) / rowBytes;
                _packedFrame = CreateVideoTexture(PackedWidth, rows, TextureFormat.RGBA32, FilterMode.Point);
                _previousFrame = CreateVideoTexture(PackedWidth, rows, TextureFormat.RGBA32, FilterMode.Point);
                _material.EnableKeyword(PackedKeyword);
                _material.SetVector(PackedLayoutId, new Vector4(video.Width, video.Height, video.YStride, video.UvStride));
                return;
            }

            _material.DisableKeyword(PackedKeyword);
            _yTex = CreateVideoTexture(video.YStride, video.YPaddedHeight, TextureFormat.R8, FilterMode.Bilinear);
            _uTex = CreateVideoTexture(video.UvStride, video.UvPaddedHeight, TextureFormat.R8, FilterMode.Bilinear);
            _vTex = CreateVideoTexture(video.UvStride, video.UvPaddedHeight, TextureFormat.R8, FilterMode.Bilinear);
            _material.SetTexture(YTexId, _yTex);
            _material.SetTexture(UTexId, _uTex);
            _material.SetTexture(VTexId, _vTex);
            int uvWidth = video.Width >> 1;
            int uvHeight = video.Height >> 1;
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
        }

        private static Texture2D CreateVideoTexture(int width, int height, TextureFormat format, FilterMode filter)
        {
            return new Texture2D(width, height, format, mipChain: false, linear: true)
            {
                filterMode = filter,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
        }

        internal void SetVolume(float volume)
        {
            if (_audioFilter != null)
                _audioFilter.SetVolume(volume);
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
#if UNITY_EDITOR
                _audioFilter.runInEditMode = !Application.isPlaying;
#endif
            }

            if (_silentClip == null || _silentClip.frequency != _outputSampleRate || _silentClipNeedsRebuild)
            {
                RebuildSilentClip(_outputSampleRate);
            }

            _audioSource.clip = _silentClip;
            _audioSource.loop = true;
            // Keep the callback running at zero gain. Its PCM consumption
            // drives video timing, including when sound is turned off.
            _audioSource.volume = 1f;
            SetVolume(volume);
            _audioFilter.Bind(player);
        }

        private void RebuildSilentClip(int sampleRate)
        {
            if (_silentClip != null)
            {
                DestroyPlaybackObject(_silentClip);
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
            if (BinkVideoLayout.HasVisiblePixelsOutside(video, _contentBounds, _player.Info.Version == 'k'))
            {
                _contentBounds = new BinkContentBounds(0, 0, video.Width, video.Height);
                _onVideoSize?.Invoke(video.Width, video.Height);
            }

            if (_packedFrame != null)
            {
                // Leave the last frame untouched while the render thread consumes it.
                (_packedFrame, _previousFrame) = (_previousFrame, _packedFrame);
                var bytes = _packedFrame.GetPixelData<byte>(0).AsSpan();
                int uOffset = video.YPlane.Length;
                int vOffset = uOffset + video.UPlane.Length;
                video.YPlane.AsSpan().CopyTo(bytes);
                video.UPlane.AsSpan().CopyTo(bytes.Slice(uOffset));
                video.VPlane.AsSpan().CopyTo(bytes.Slice(vOffset));
                bool nativeSize = _targetTexture.width == _contentBounds.Width && _targetTexture.height == _contentBounds.Height;
                _material.SetVector(PackedOffsetsId, new Vector4(uOffset, vOffset, nativeSize ? 1f : 0f, 0f));
                _packedFrame.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            }
            else
            {
                _yTex.LoadRawTextureData(video.YPlane);
                _yTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                _uTex.LoadRawTextureData(video.UPlane);
                _uTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                _vTex.LoadRawTextureData(video.VPlane);
                _vTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            }

            _material.SetVector(ContentRectId, ComputeFitInsideRect(
                _contentBounds.Width, _contentBounds.Height, _targetTexture.width, _targetTexture.height));
            _material.SetVector(CropRectId, new Vector4(
                (float)_contentBounds.X / video.Width, (float)_contentBounds.Y / video.Height,
                (float)_contentBounds.Width / video.Width, (float)_contentBounds.Height / video.Height));
            _material.SetFloat(ColorRangeId, _player.Info.Version == 'k' ? 1f : 0f);

            RenderTexture previous = RenderTexture.active;
            try
            {
                Graphics.Blit(_packedFrame, _targetTexture, _material);
            }
            finally
            {
                RenderTexture.active = previous;
            }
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
            _isPaused = false;
            _presentedFrameIndex = -1;
            _onCompleted = null;
            _onError = null;
            _onVideoSize = null;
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
            Release(ref _yTex);
            Release(ref _uTex);
            Release(ref _vTex);
            Release(ref _packedFrame);
            Release(ref _previousFrame);

            static void Release(ref Texture2D texture)
            {
                if (texture != null)
                    DestroyPlaybackObject(texture);
                texture = null;
            }
        }
    }
}
