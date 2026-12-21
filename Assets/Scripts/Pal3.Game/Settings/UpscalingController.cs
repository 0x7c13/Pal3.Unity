// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using System;
    using System.Collections.Generic;
    using Engine.Display;
    using Rendering;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using Camera = UnityEngine.Camera;

    public sealed class UpscalingController : IDisposable
    {
        private readonly GameSettings _settings;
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
        private Camera _battleCamera;
        private IUpscalerContext _worldSpatial;
        private IUpscalerContext _battleSpatial;
        private bool _postProcessingObserved;

        public event Action Changed;

        private Camera _main;
        private readonly Camera _gameCamera;
        private readonly Func<bool> _mainPostProcessingRequired;
        private Vector3 _lastPosition;
        private Quaternion _lastRotation;

        private sealed class CameraState
        {
            internal bool Post;
            internal bool Dynamic;
            internal bool Msaa;
            internal AntialiasingMode Antialiasing;
            internal Vector3 Position;
            internal Quaternion Rotation;
        }

        public UpscalingMethod EffectiveMethod { get; private set; } = UpscalingMethod.Basic;

        public bool IsReady => _pipeline != null;

        public bool IsTemporal => UpscalingPolicy.IsTemporal(EffectiveMethod);

        public float RenderScale => _asset.renderScale;

        public UpscalingController(GameSettings settings, UniversalRenderPipelineAsset asset, Camera mainCamera = null,
            Func<bool> mainPostProcessingRequired = null)
        {
            _settings = settings;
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
            TrimSpatialContexts();
            _inputWidth = _inputHeight = 0;
            ResetHistory();
        }

        private void OnSceneReload(bool completed)
        {
            if (completed)
                ResetHistory();
        }

        public void ResetHistory()
        {
            foreach (var entry in _cameras)
                if (entry.Key != null)
                    entry.Key.GetUniversalAdditionalCameraData().resetHistory = true;
        }

        // Only the frame loop samples load. Menu refreshes can call Update again in the same frame.
        internal void SampleFrame(IDisplaySettings display)
        {
            if (_settings.UpscalingQuality == UpscalingQuality.Adaptive &&
                display.Capabilities.Platform == DisplayPlatformKind.Android &&
                UpscalingPolicy.SupportsAdaptive(EffectiveMethod))
                _dirty |= _adaptive.Sample(Time.unscaledDeltaTime, display);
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
                    _inputWidth = _inputHeight = 0;
                    // On iOS, expiring and recreating a spatial scaler repeatedly leaves
                    // native allocations behind. Reuse the two camera contexts while idle.
                    // URP validates dimensions and options on the next acquire.
                    UpscalingMetricsFeature.ContextObserved -= ObserveSpatialContext;
                    if (pipelineChanged || Application.platform != RuntimePlatform.IPhonePlayer)
                        TrimSpatialContexts();
                    if (method == UpscalingMethod.MetalFXSpatial)
                        UpscalingMetricsFeature.ContextObserved += ObserveSpatialContext;
                    EffectiveMethod = method;
                    _appliedQuality = quality;
                    string id = UpscalingPolicy.Id(method);
                    var options = _asset.upscalerOptions.Find(option => option != null && option.upscalerId == id);
                    UpscalingPresets.Apply(options, quality, scale);
                    _asset.renderScale = scale;
                    // Only a reactive mask that actually runs needs the pre-transparency color copy.
                    _asset.supportsCameraOpaqueTexture = _reactiveMasks.Contains(method) && options != null && options.enableReactiveMaskPass;
                    _asset.msaaSampleCount = 1;
                    foreach (var entry in _cameras)
                        if (entry.Key != null)
                            ApplyCamera(entry.Key, entry.Value, reset: true);
                }

                _dirty = false;
            }
            Camera main = _gameCamera != null ? _gameCamera : Camera.main;
            if (main != null)
            {
                TrackCamera(main);
                bool cut = main != _main || Vector3.Distance(_lastPosition, main.transform.position) > 8f ||
                    Quaternion.Angle(_lastRotation, main.transform.rotation) > 45f;
                ApplyCamera(main, _cameras[main], cut);
                if (_main != main)
                    _worldSpatial = null;
                _main = main;
                _lastPosition = main.transform.position;
                _lastRotation = main.transform.rotation;
            }
            // World and battle alternate on screen. Keep both MetalFX contexts in use
            // while their cameras live, including during long encounters and exploration.
            // URP still owns invalidation on resolution/options changes and pipeline disposal.
            if (_main == null)
                _worldSpatial = null;
            else if (_worldSpatial != null)
                _worldSpatial.lastUsedFrame = Time.frameCount;
            if (_battleCamera == null)
                _battleSpatial = null;
            else if (_battleSpatial != null)
                _battleSpatial.lastUsedFrame = Time.frameCount;
            string status = Status();
            if (_lastStatus != status)
            {
                _lastStatus = status;
                Changed?.Invoke();
            }
        }

        private void ObserveSpatialContext(Camera camera, IUpscalerContext context)
        {
            if (camera == _main)
                _worldSpatial = context;
            else if (camera == _battleCamera)
                _battleSpatial = context;
        }

        // Let URP expire idle contexts. Active cameras will be observed again on render.
        internal void TrimSpatialContexts()
        {
            _worldSpatial = null;
            _battleSpatial = null;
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

        private void TrackCamera(Camera camera)
        {
            if (_cameras.ContainsKey(camera))
                return;
            var data = camera.GetUniversalAdditionalCameraData();
            _cameras.Add(camera, new CameraState
            {
                Post = data.renderPostProcessing,
                Antialiasing = data.antialiasing,
                Dynamic = camera.allowDynamicResolution,
                Msaa = camera.allowMSAA,
                Position = camera.transform.position,
                Rotation = camera.transform.rotation,
            });
        }

        public void PrepareRuntimeCamera(Camera camera)
        {
            if (_disposed || camera == null)
                return;
            if (_battleCamera != camera)
            {
                _battleCamera = camera;
                _battleSpatial = null;
            }
            TrackCamera(camera);
            var state = _cameras[camera];
            bool cut = Vector3.Distance(state.Position, camera.transform.position) > 8f ||
                Quaternion.Angle(state.Rotation, camera.transform.rotation) > 45f;
            ApplyCamera(camera, state, cut);
            state.Position = camera.transform.position;
            state.Rotation = camera.transform.rotation;
        }

        public void ReleaseRuntimeCamera(Camera camera)
        {
            if (camera == null || camera == _gameCamera || !_cameras.TryGetValue(camera, out var state))
                return;
            RestoreCamera(camera, state);
            _cameras.Remove(camera);
            if (_reportedCamera == camera)
            {
                _reportedCamera = null;
                _inputWidth = _inputHeight = 0;
            }
        }

        private void ApplyCamera(Camera camera, CameraState original, bool reset)
        {
            var data = camera.GetUniversalAdditionalCameraData();
            bool effectsRequired = camera == (_gameCamera != null ? _gameCamera : Camera.main) && _mainPostProcessingRequired != null
                ? _mainPostProcessingRequired() : original.Post;
            data.renderPostProcessing = UpscalingPolicy.RequiresPostProcessing(EffectiveMethod) || effectsRequired;
            data.antialiasing = IsTemporal ? AntialiasingMode.TemporalAntiAliasing : original.Antialiasing;
            camera.allowDynamicResolution = IsTemporal ? false : original.Dynamic;
            camera.allowMSAA = false;
            if (reset)
                data.resetHistory = true;
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (_disposed || camera != (_gameCamera != null ? _gameCamera : Camera.main))
                return;
            TrackCamera(camera);
            ApplyCamera(camera, _cameras[camera], reset: false);
        }

        private void ReportFrame(Camera camera, int width, int height, int outputWidth, int outputHeight, bool postProcessing)
        {
            if (camera == null || camera.cameraType != CameraType.Game || !_cameras.ContainsKey(camera))
                return;
            _reportedCamera = camera;
            _inputWidth = width;
            _inputHeight = height;
            _outputWidth = outputWidth;
            _outputHeight = outputHeight;
            _postProcessingObserved = postProcessing;
        }

        public string Status()
        {
            if (!IsReady)
                return "等待图形初始化";
            if (_inputWidth <= 0)
                return "正在应用画面设置";
            Camera camera = _reportedCamera;
            UniversalAdditionalCameraData data = camera != null ? camera.GetUniversalAdditionalCameraData() : null;
            if (UpscalingPolicy.RequiresPostProcessing(EffectiveMethod) && (!_postProcessingObserved || data == null || !data.renderPostProcessing))
                return "当前相机未执行超分辨率";
            bool temporalRan = !IsTemporal || data != null && data.antialiasing == AntialiasingMode.TemporalAntiAliasing &&
                data.renderType == CameraRenderType.Base && data.cameraStack.Count == 0 && !camera.allowDynamicResolution;
            if (!temporalRan)
                return "当前相机未执行时域重建";
            bool fallback = _settings.Upscaling != EffectiveMethod;
            var key = (EffectiveMethod, fallback, _inputWidth, _inputHeight, _outputWidth, _outputHeight);
            if (key != _statusKey)
            {
                _statusKey = key;
                string suffix = fallback ? "（已回退）" : string.Empty;
                _resolutionStatus = $"{UpscalingPolicy.Label(EffectiveMethod)}{suffix} · {_inputWidth}×{_inputHeight} → {_outputWidth}×{_outputHeight}";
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
            UpscalingMetricsFeature.ContextObserved -= ObserveSpatialContext;
            TrimSpatialContexts();
            foreach (var entry in _cameras)
                if (entry.Key != null)
                    RestoreCamera(entry.Key, entry.Value);
            _cameras.Clear();
        }

        private static void RestoreCamera(Camera camera, CameraState state)
        {
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = state.Post;
            data.antialiasing = state.Antialiasing;
            camera.allowDynamicResolution = state.Dynamic;
            camera.allowMSAA = state.Msaa;
            data.resetHistory = true;
        }
    }
}
