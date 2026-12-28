// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using System;
    using System.Collections.Generic;
    using Engine.Display;
    using Engine.Extensions;
    using Rendering;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using Camera = UnityEngine.Camera;

    // Unity enables depth along with motion vectors. Remember which flags this
    // request contributed, including on the enabled battle display camera.
    internal struct MotionVectorRequest
    {
        private DepthTextureMode _added;

        internal void Apply(Camera camera, bool temporal)
        {
            if (!temporal)
            {
                if (_added != DepthTextureMode.None)
                {
                    camera.depthTextureMode &= ~_added;
                    _added = DepthTextureMode.None;
                }
                return;
            }

            const DepthTextureMode required = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            var current = camera.depthTextureMode;
            var missing = required & ~current;
            if (missing != DepthTextureMode.None)
            {
                _added |= missing;
                camera.depthTextureMode = current | missing;
            }
        }
    }

    public sealed class UpscalingController : IDisposable
    {
        private readonly GameSettings _settings;
        private readonly bool _traditional;
        private readonly RuntimePlatform _platform = Application.platform;
        private readonly global::Pal3.Game.Scene.SceneManager _scenes;
        private readonly UniversalRenderPipelineAsset _asset;
        private readonly Dictionary<UpscalingMethod, string> _unavailable = new();
        private readonly List<UpscalingMethod> _available = new();
        private readonly Dictionary<Camera, CameraState> _cameras = new();
        private readonly HashSet<UpscalingMethod> _reactiveMasks = new();
        private UniversalRenderPipeline _pipeline;
        private UpscalingQuality _appliedQuality;
        private bool _dirty = true;
        private readonly AdaptiveResolution _adaptive = new();
        private bool _disposed;
        private string _lastStatus;
        private (UpscalingMethod Method, bool Fallback, int Width, int Height, int OutputWidth, int OutputHeight) _statusKey;
        private string _resolutionStatus;
        private int _inputWidth;
        private int _inputHeight;
        private int _outputWidth;
        private int _outputHeight;
        private Camera _reportedCamera;
        private IUpscalerContext _reportedContext;
        private bool _requiresPostProcessing;
        private Camera _battleCamera;
        private MetalFXContexts _worldMetalFX;
        private MetalFXContexts _battleMetalFX;
        private bool _postProcessingObserved;

        public event Action Changed;

        private Camera _main;
        private readonly Camera _gameCamera;
        private readonly Func<bool> _mainPostProcessingRequired;

        // Remember the last rendered pose. Update runs before the follow camera moves in LateUpdate.
        internal struct CameraHistory
        {
            private bool _hasPose;
            private int _lastFrame;
            private Vector3 _position;
            private Quaternion _rotation;
            private bool _pending;

            internal void Invalidate() => _pending = true;

            internal bool BeginRender(Vector3 position, Quaternion rotation, int frame)
            {
                // STP alternates history buffers by Unity frame, not by camera render.
                // After an idle frame neither buffer is a valid previous-frame sample.
                bool skipped = unchecked((uint)(frame - _lastFrame)) > 1;
                _lastFrame = frame;
                bool reset = _pending || !_hasPose || skipped || (position - _position).sqrMagnitude > 64f ||
                    Quaternion.Angle(_rotation, rotation) > 45f;
                _pending = false;
                _hasPose = true;
                _position = position;
                _rotation = rotation;
                return reset;
            }
        }

        private sealed class CameraState
        {
            internal UniversalAdditionalCameraData Data;
            internal bool Post;
            internal bool Dynamic;
            internal bool Msaa;
            internal AntialiasingMode Antialiasing;
            internal CameraHistory History;
            internal MotionVectorRequest MotionVectors;
        }

        public UpscalingMethod EffectiveMethod { get; private set; } = UpscalingMethod.Basic;

        public bool IsReady => _pipeline != null;

        public bool IsTemporal => UpscalingPolicy.IsTemporal(EffectiveMethod);

        public float RenderScale => _asset.renderScale;

        public UpscalingController(GameSettings settings, UniversalRenderPipelineAsset asset, Camera mainCamera = null,
            Func<bool> mainPostProcessingRequired = null)
        {
            _settings = settings;
            _traditional = settings.Language == Constants.Language.TraditionalChinese;
            _gameCamera = mainCamera;
            _mainPostProcessingRequired = mainPostProcessingRequired;
            _scenes = Engine.Services.ServiceLocator.GetExisting<global::Pal3.Game.Scene.SceneManager>();
            if (_scenes != null)
                _scenes.SceneLoadFinished += OnSceneReload;
            _asset = asset;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            UpscalingMetricsFeature.FrameObserved += ReportFrame;
        }

        public string UnavailableReason(UpscalingMethod method)
        {
            if (method is UpscalingMethod.Native or UpscalingMethod.Basic)
                return string.Empty;
            return !IsReady ? "等待图形初始化" : _unavailable.TryGetValue(method, out string reason) ? reason : string.Empty;
        }

        public void Invalidate()
        {
            _adaptive.Reset();
            _dirty = true;
        }

        internal void OnDisplayResized()
        {
            TrimMetalFXContexts();
            ClearReportedFrame();
            ResetHistory();
        }

        private void OnSceneReload(bool completed)
        {
            if (completed)
                ResetHistory();
        }

        public void ResetHistory()
        {
            _adaptive.ResetSamples();
            foreach (var state in _cameras.Values)
                state.History.Invalidate();
        }

        private Camera CurrentMainCamera => _gameCamera != null ? _gameCamera : Camera.main;

        internal void ResetMainHistory() => ResetCameraHistory(CurrentMainCamera);

        internal void ResetCameraHistory(Camera camera)
        {
            if (camera != null && _cameras.TryGetValue(camera, out var state))
                state.History.Invalidate();
        }

        // Only the frame loop samples load. Menu refreshes can call Update again in the same frame.
        internal void SampleFrame(IDisplaySettings display, float frameSeconds)
        {
            if (_settings.UpscalingQuality == UpscalingQuality.Adaptive &&
                display.Capabilities.Platform == DisplayPlatformKind.Android &&
                UpscalingPolicy.SupportsAdaptive(EffectiveMethod))
                _dirty |= _adaptive.Sample(frameSeconds, display);
        }

        public void Update()
        {
            if (_disposed)
                return;
            if (RenderPipelineManager.currentPipeline is not UniversalRenderPipeline current)
                return;
            bool pipelineChanged = !ReferenceEquals(current, _pipeline);
            if (pipelineChanged)
            {
                _pipeline = current;
                DetectCapabilities();
                _dirty = true;
            }
            if (_dirty)
            {
                UpscalingMethod method = SelectMethod(pipelineChanged);
                UpscalingQuality quality = _settings.UpscalingQuality;
                if (quality == UpscalingQuality.Adaptive)
                    quality = UpscalingPolicy.SupportsAdaptive(method) ? _adaptive.Quality : UpscalingQuality.Quality;
                float scale = UpscalingPolicy.Scale(method, quality, _settings.ResolutionScale);
                bool presetChanged = _appliedQuality != quality && UpscalingPolicy.HasNativePresets(method);
                if (pipelineChanged || method != EffectiveMethod || presetChanged || !Mathf.Approximately(scale, _asset.renderScale))
                {
                    ClearReportedFrame();
                    // Recreating either MetalFX scaler repeatedly on iOS leaves native
                    // allocations behind. Reuse only contexts that actually rendered.
                    // URP validates dimensions and options on the next acquire.
                    UpscalingMetricsFeature.ContextObserved -= ObserveContext;
                    if (pipelineChanged || _platform != RuntimePlatform.IPhonePlayer)
                        TrimMetalFXContexts();
                    EffectiveMethod = method;
                    _requiresPostProcessing = UpscalingPolicy.RequiresPostProcessing(method, scale);
                    if (_requiresPostProcessing && method != UpscalingMethod.FSR1)
                        UpscalingMetricsFeature.ContextObserved += ObserveContext;
                    _appliedQuality = quality;
                    string id = UpscalingPolicy.Id(method);
                    var options = _asset.upscalerOptions.Find(option => option != null && option.upscalerId == id);
                    UpscalingPresets.Apply(options, quality, scale);
                    _asset.renderScale = scale;
                    // Only a reactive mask that actually runs needs the pre-transparency color copy.
                    _asset.supportsCameraOpaqueTexture = _reactiveMasks.Contains(method) && options != null && options.enableReactiveMaskPass;
                    _asset.msaaSampleCount = 1;
                    ResetHistory();
                }

                _dirty = false;
            }
            Camera main = CurrentMainCamera;
            if (!ReferenceEquals(_main, main))
            {
                if (!ReferenceEquals(_main, null))
                    ReleaseRuntimeCamera(_main);
                _worldMetalFX = default;
                _main = main;
                if (main != null)
                    TrackCamera(main).History.Invalidate();
            }
            if (main != null)
                ApplyCamera(main, TrackCamera(main));
            // Keep inactive cameras warm across long encounters and exploration.
            if (_worldMetalFX.HasContexts || _battleMetalFX.HasContexts)
                KeepMetalFXContextsAlive(Time.frameCount);
            string status = Status();
            if (_lastStatus != status)
            {
                _lastStatus = status;
                Changed?.Invoke();
            }
        }

        private void KeepMetalFXContextsAlive(int frame)
        {
            if (_main == null)
                _worldMetalFX = default;
            else
                _worldMetalFX.KeepAlive(frame);
            if (_battleCamera == null)
            {
                _battleCamera = null;
                _battleMetalFX = default;
            }
            else
                _battleMetalFX.KeepAlive(frame);
        }

        // URP keys contexts by camera and scaler type. Keep one of each per
        // camera without creating either backend or bypassing the iOS gate.
        internal struct MetalFXContexts
        {
            private IUpscalerContext _temporal;

            internal IUpscalerContext Spatial
            {
                get; private set;
            }

            internal bool HasContexts => Spatial != null || _temporal != null;

            internal void Observe(UpscalingMethod method, IUpscalerContext context, RuntimePlatform platform)
            {
                if (method == UpscalingMethod.MetalFXSpatial)
                    Spatial = context;
                else if (method == UpscalingMethod.MetalFXTemporal && platform == RuntimePlatform.IPhonePlayer)
                    _temporal = context;
            }

            internal void KeepAlive(int frame)
            {
                if (Spatial != null)
                    Spatial.lastUsedFrame = frame;
                if (_temporal != null)
                    _temporal.lastUsedFrame = frame;
            }
        }

        private void ObserveContext(Camera camera, IUpscalerContext context)
        {
            if (camera != _reportedCamera)
                return;
            _reportedContext = context;
            if (EffectiveMethod is not (UpscalingMethod.MetalFXSpatial or UpscalingMethod.MetalFXTemporal))
                return;
            if (camera == _main)
                _worldMetalFX.Observe(EffectiveMethod, context, _platform);
            else if (camera == _battleCamera)
                _battleMetalFX.Observe(EffectiveMethod, context, _platform);
        }

        // Let URP expire idle contexts. Active cameras will be observed again on render.
        internal void TrimMetalFXContexts()
        {
            _worldMetalFX = default;
            _battleMetalFX = default;
        }

        private UpscalingMethod SelectMethod(bool pipelineChanged)
        {
            UpscalingMethod method = UpscalingPolicy.Resolve(_settings.Upscaling, _available);
            if (!pipelineChanged && method == EffectiveMethod)
                return method;

            if (_pipeline.SetUpscaler(UpscalingPolicy.Id(method)))
                return method;

            // A failed switch clears the active upscaler, even when Basic was already active.
            if (_available.Remove(method))
            {
                _unavailable[method] = "当前渲染管线无法启用此方案";
                // Consecutive failures can produce identical fallback status text.
                _lastStatus = null;
                _pipeline.SetUpscaler(UpscalingPolicy.Id(UpscalingMethod.Basic));
            }
            return UpscalingMethod.Basic;
        }

        private void DetectCapabilities()
        {
            _available.Clear();
            _reactiveMasks.Clear();
            _unavailable.Clear();
            foreach (UpscalingMethod method in UpscalingPolicy.Methods)
            {
                if (method is UpscalingMethod.Native or UpscalingMethod.Basic)
                    continue;
                if (!_settings.AllowsUpscalingMethod(method))
                {
                    _unavailable[method] = "当前平台暂不提供此方案";
                    continue;
                }
                string id = UpscalingPolicy.Id(method);
                if (!UpscalerRegistry.s_RegisteredUpscalers.TryGetValue(id, out var registration))
                {
                    _unavailable[method] = "当前平台未包含此方案";
                    continue;
                }
                try
                {
                    var upscaler = (IUpscaler)Activator.CreateInstance(registration.UpscalerType);
                    if (upscaler.isSupportedOnDevice)
                    {
                        if (upscaler.reactiveMaskSource != ReactiveMaskSource.None)
                            _reactiveMasks.Add(method);
                        _available.Add(method);
                    }
                    else
                        _unavailable[method] = "当前设备或图形接口不支持";
                }
                catch (Exception exception)
                {
                    _unavailable[method] = "初始化不可用";
                    Debug.LogWarning($"[Upscaling] {id}: {exception.GetBaseException().Message}");
                }
            }
        }

        private CameraState TrackCamera(Camera camera)
        {
            if (_cameras.TryGetValue(camera, out var state))
                return state;
            var data = camera.GetUniversalAdditionalCameraData();
            state = new CameraState
            {
                Data = data,
                Post = data.renderPostProcessing,
                Antialiasing = data.antialiasing,
                Dynamic = camera.allowDynamicResolution,
                Msaa = camera.allowMSAA,
            };
            _cameras.Add(camera, state);
            return state;
        }

        public void PrepareRuntimeCamera(Camera camera)
        {
            if (_disposed || camera == null)
                return;
            if (_battleCamera != camera)
            {
                _battleCamera = camera;
                _battleMetalFX = default;
            }
            // SingleCameraRequest invokes OnBeginCamera before URP reads the
            // camera settings. Register here and apply them once in that callback.
            TrackCamera(camera);
        }

        public void ReleaseRuntimeCamera(Camera camera)
        {
            if (ReferenceEquals(camera, null) || ReferenceEquals(camera, _gameCamera) || !_cameras.Remove(camera, out var state))
                return;
            if (camera != null)
                RestoreCamera(camera, state);
            if (ReferenceEquals(_reportedCamera, camera))
                ClearReportedFrame();
        }

        private UniversalAdditionalCameraData ApplyCamera(Camera camera, CameraState original)
        {
            if (original.Data == null)
                original.Data = camera.GetUniversalAdditionalCameraData();
            var data = original.Data;
            bool effectsRequired = camera == CurrentMainCamera && _mainPostProcessingRequired != null
                ? _mainPostProcessingRequired() : original.Post;
            data.renderPostProcessing = _requiresPostProcessing || effectsRequired;
            data.antialiasing = IsTemporal ? AntialiasingMode.TemporalAntiAliasing : original.Antialiasing;
            original.MotionVectors.Apply(camera, IsTemporal);
            camera.allowDynamicResolution = !IsTemporal && original.Dynamic;
            camera.allowMSAA = false;
            return data;
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (_disposed)
                return;
            if (!_cameras.TryGetValue(camera, out var state))
            {
                if (camera != CurrentMainCamera)
                    return;
                state = TrackCamera(camera);
            }

            var data = ApplyCamera(camera, state);
            // The world rotation callback can run later than this one. The
            // view matrix already describes the eye URP will actually render.
            Pose pose = camera.GetViewPose();
            // URP increments a counter for every true assignment, even before the next render.
            if (state.History.BeginRender(pose.position, pose.rotation, Time.frameCount) && !data.resetHistory)
                data.resetHistory = true;
        }

        private void ReportFrame(Camera camera, int width, int height, int outputWidth, int outputHeight, bool postProcessing)
        {
            if (camera == null || camera.cameraType != CameraType.Game || !_cameras.ContainsKey(camera))
                return;
            _reportedCamera = camera;
            _reportedContext = null;
            _inputWidth = width;
            _inputHeight = height;
            _outputWidth = outputWidth;
            _outputHeight = outputHeight;
            _postProcessingObserved = postProcessing;
        }

        private void ClearReportedFrame()
        {
            _reportedCamera = null;
            _reportedContext = null;
            _inputWidth = _inputHeight = _outputWidth = _outputHeight = 0;
            _postProcessingObserved = false;
        }

        // Plugin backends create the native context during graph execution, after
        // ObserveContext. Read it here when reporting the completed frame.
        private static bool HasContext(IUpscalerContext context) => context switch
        {
            null => false,
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
            DLSSUpscalerContext dlss => dlss.hasNativeContext,
#endif
#if ENABLE_AMD && ENABLE_AMD_MODULE
            FSR2UpscalerContext fsr2 => fsr2.hasNativeContext,
            FSR3UpscalerContext fsr3 => fsr3.hasNativeContext,
            FSR4UpscalerContext fsr4 => fsr4.hasNativeContext,
#endif
#if ENABLE_METALFX_MODULE && (UNITY_STANDALONE_OSX || UNITY_IOS || UNITY_TVOS || UNITY_VISIONOS)
            UnityEngine.Rendering.MetalFX.MetalFXTemporalContext temporal => temporal.hasNativeContext,
            UnityEngine.Rendering.MetalFX.MetalFXSpatialContext spatial => spatial.hasNativeContext,
#endif
            _ => true,
        };

        public string Status()
        {
            if (!IsReady)
                return _traditional ? "等待圖形初始化" : "等待图形初始化";
            if (_reportedCamera == null || _inputWidth <= 0)
                return _traditional ? "正在套用畫面設定" : "正在应用画面设置";
            if (_requiresPostProcessing)
            {
                string inactive = _traditional ? "目前相機未執行超解析度" : "当前相机未执行超分辨率";
                if (!_postProcessingObserved)
                    return inactive;
                // FSR 1 uses URP's built-in pass without a per-camera context.
                if (EffectiveMethod != UpscalingMethod.FSR1 && !HasContext(_reportedContext))
                    return !IsTemporal ? inactive : _traditional ? "目前相機未執行時域重建" : "当前相机未执行时域重建";
            }
            else if (EffectiveMethod == UpscalingMethod.MetalFXSpatial)
                return _traditional ? "原生解析度（無需空間放大）" : "原生分辨率（无需空间放大）";

            bool fallback = _settings.Upscaling != EffectiveMethod;
            var key = (EffectiveMethod, fallback, _inputWidth, _inputHeight, _outputWidth, _outputHeight);
            if (key != _statusKey)
            {
                _statusKey = key;
                string suffix = fallback ? "（已回退）" : string.Empty;
                _resolutionStatus = $"{UpscalingPolicy.Label(EffectiveMethod, _traditional)}{suffix} · {_inputWidth}×{_inputHeight} → {_outputWidth}×{_outputHeight}";
            }
            return _resolutionStatus;
        }

        public void Dispose()
        {
            _disposed = true;
            if (_scenes != null)
                _scenes.SceneLoadFinished -= OnSceneReload;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            UpscalingMetricsFeature.FrameObserved -= ReportFrame;
            UpscalingMetricsFeature.ContextObserved -= ObserveContext;
            ClearReportedFrame();
            TrimMetalFXContexts();
            foreach (var entry in _cameras)
                if (entry.Key != null)
                    RestoreCamera(entry.Key, entry.Value);
            _cameras.Clear();
            _battleCamera = null;
            _main = null;
        }

        private static void RestoreCamera(Camera camera, CameraState state)
        {
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = state.Post;
            data.antialiasing = state.Antialiasing;
            state.MotionVectors.Apply(camera, false);
            camera.allowDynamicResolution = state.Dynamic;
            camera.allowMSAA = state.Msaa;
            if (!data.resetHistory)
                data.resetHistory = true;
        }
    }
}
