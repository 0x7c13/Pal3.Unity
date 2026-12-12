// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using System;
    using System.Collections.Generic;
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
        private UniversalRenderPipeline _pipeline;
        private bool _dirty = true;
        private bool _disposed;
        private string _lastStatus;
        private int _inputWidth;
        private int _inputHeight;
        private int _outputWidth;
        private int _outputHeight;
        private Camera _reportedCamera;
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
            if (method is UpscalingMethod.Automatic or UpscalingMethod.Native or UpscalingMethod.Basic)
                return string.Empty;
            return !IsReady ? "等待图形初始化" : _unavailable.TryGetValue(method, out string reason) ? reason : string.Empty;
        }

        public void Invalidate() => _dirty = true;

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

        public void Update()
        {
            if (_disposed)
                return;
            if (RenderPipelineManager.currentPipeline is not UniversalRenderPipeline current)
                return;
            if (!ReferenceEquals(current, _pipeline))
            {
                _pipeline = current;
                DetectCapabilities();
                _dirty = true;
            }
            if (_dirty)
            {
                _inputWidth = _inputHeight = 0;
                EffectiveMethod = UpscalingPolicy.Resolve(_settings.Upscaling, _available,
                    Application.isMobilePlatform ? SystemInfo.graphicsDeviceType == GraphicsDeviceType.Metal
                        ? UpscalingPlatform.AppleMobile : UpscalingPlatform.OtherMobile : UpscalingPlatform.Desktop);
                if (!_pipeline.SetUpscaler(UpscalingPolicy.Id(EffectiveMethod)))
                {
                    EffectiveMethod = UpscalingMethod.Basic;
                    _pipeline.SetUpscaler(UpscalingPolicy.Id(EffectiveMethod));
                }
                _asset.renderScale = UpscalingPolicy.Scale(EffectiveMethod, _settings.UpscalingQuality, _settings.ResolutionScale);
                _asset.supportsCameraOpaqueTexture = IsTemporal;
                _asset.msaaSampleCount = 1;
                _dirty = false;
                foreach (var entry in _cameras)
                    if (entry.Key != null)
                        ApplyCamera(entry.Key, entry.Value, reset: true);
            }
            Camera main = _gameCamera != null ? _gameCamera : Camera.main;
            if (main != null)
            {
                TrackCamera(main);
                bool cut = main != _main || Vector3.Distance(_lastPosition, main.transform.position) > 8f ||
                    Quaternion.Angle(_lastRotation, main.transform.rotation) > 45f;
                ApplyCamera(main, _cameras[main], cut);
                _main = main;
                _lastPosition = main.transform.position;
                _lastRotation = main.transform.rotation;
            }
            string status = Status();
            if (_lastStatus != status)
            {
                _lastStatus = status;
                Changed?.Invoke();
            }
        }

        private void DetectCapabilities()
        {
            _available.Clear();
            _unavailable.Clear();
            foreach (UpscalingMethod method in UpscalingPolicy.Methods)
            {
                if (method is UpscalingMethod.Automatic or UpscalingMethod.Native or UpscalingMethod.Basic)
                    continue;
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
                        _available.Add(method);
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
            string fallback = _settings.Upscaling != UpscalingMethod.Automatic && _settings.Upscaling != EffectiveMethod ? "（已回退）" : string.Empty;
            return $"{UpscalingPolicy.Label(EffectiveMethod)}{fallback} · {_inputWidth}×{_inputHeight} → {_outputWidth}×{_outputHeight}";
        }

        public void Dispose()
        {
            _disposed = true;
            if (_scenes != null)
                _scenes.SceneLoadFinished -= OnSceneReload;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            UpscalingMetricsFeature.FrameObserved -= ReportFrame;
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
