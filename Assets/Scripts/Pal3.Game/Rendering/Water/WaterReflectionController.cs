// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using System.Collections.Generic;
    using Engine.Services;
    using Scene;
    using ScreenEffects;
    using Settings;
    using UnityEngine;
    using UnityEngine.Rendering.Universal;
    using Camera = UnityEngine.Camera;

    /// <summary>
    /// Host runtime controller for built-in real-time planar water reflections.
    /// Coordinates candidate snapshots, primary plane selection, per-frame reflection
    /// rendering whenever a primary water plane is visible, camera depth/opaque
    /// requirements, and deterministic resource cleanup.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(25000)]
    internal sealed class WaterReflectionController : MonoBehaviour
    {
        internal static readonly int WaterTimeId = Shader.PropertyToID("_Pal3WaterTime");

        private readonly WaterPlaneSelector _selector = new();
        private readonly WaterReflectionRenderer _renderer = new();
        private readonly WaterMaterialStyle _style = new();
        private readonly List<WaterSurfaceCandidate> _sceneCandidates = new();
        private readonly List<WaterCandidateSnapshot> _snapshots = new();
        private readonly Plane[] _frustumPlanes = new Plane[6];

        private Camera _camera;
        private UniversalAdditionalCameraData _cameraData;
        private Pal3ScreenEffects _screenEffects;
        private GameSettings _settings;
        private SceneManager _sceneManager;
        private WaterSurfaceRegistry _registry;
        private WaterPreviewScene _preview;

        private bool _cameraOverridesApplied;
        private CameraOverrideOption _savedDepthOption;
        private CameraOverrideOption _savedColorOption;
        private int _observedRegisterVersion = -1;
        private bool _isActive;
        private float _lastRenderedPlaneY;
        private bool _hasRenderedReflection;

        internal WaterReflectionRenderer Renderer => _renderer;

        internal WaterPlaneSelection LastSelection
        {
            get; private set;
        }

        internal float LastRenderedPlaneY => _lastRenderedPlaneY;

        internal bool IsActive => _isActive;

        internal int ActiveCandidateCount => _sceneCandidates.Count;

        internal int RenderCount => _renderer.RenderCount;

        internal int SkippedRenderCount
        {
            get; private set;
        }

        private bool IsFeatureSettingEnabled =>
            _settings != null &&
            _settings.EnhancedGraphicsActive &&
            _settings.ToonWaterReflection;

        internal bool IsFeatureEnabled =>
            IsFeatureSettingEnabled &&
            _style.IsSupported;

        internal static WaterReflectionController Attach(Camera camera, GameSettings settings)
        {
            if (camera == null)
            {
                return null;
            }

            if (!camera.TryGetComponent(out WaterReflectionController controller))
            {
                controller = camera.gameObject.AddComponent<WaterReflectionController>();
            }

            controller.Bind(settings, WaterSurfaceRegistry.Shared);
            return controller;
        }

        internal void Detach()
        {
            UnsubscribeEvents();
            _settings = null;
            _sceneManager = null;
            DeactivateAndRelease(destroyReflectionMaterials: true);
            enabled = false;
        }

        internal void HandleLowMemory()
        {
            if (!_isActive || !LastSelection.HasActivePlane)
            {
                _renderer.ReleaseAllResources();
                _style.ClearPaletteCache();
            }
        }

        internal void ResetCounters()
        {
            _renderer.ResetCounters();
            SkippedRenderCount = 0;
        }

        internal void Bind(GameSettings settings, WaterSurfaceRegistry registry, WaterPreviewScene preview = null)
        {
            _preview = preview;
            UnsubscribeEvents();
            _camera = GetComponent<Camera>();
            _cameraData = GetComponent<UniversalAdditionalCameraData>();
            _screenEffects = GetComponent<Pal3ScreenEffects>();
            _settings = settings;
            _registry = registry ?? WaterSurfaceRegistry.Shared;
            _registry.FirstSurfaceRegistered += OnFirstSurfaceRegistered;
            _sceneManager = _preview == null ? ServiceLocator.GetExisting<SceneManager>() : null;

            if (_settings != null)
            {
                _settings.OnGameSettingsChanged += OnGameSettingsChanged;
            }

            if (_sceneManager != null)
            {
                _sceneManager.SceneLoadFinished += OnSceneLoadFinished;
                _sceneManager.OverworldBattleSuspensionChanged += OnBattleSuspensionChanged;
            }

            _observedRegisterVersion = -1;
            _selector.Reset();
            enabled = IsFeatureSettingEnabled && _registry.Count > 0;
            if (!enabled)
            {
                DeactivateAndRelease(destroyReflectionMaterials: true);
            }
        }

        internal void BindSceneManager(SceneManager sceneManager)
        {
            if (ReferenceEquals(_sceneManager, sceneManager))
            {
                return;
            }

            if (_sceneManager != null)
            {
                _sceneManager.SceneLoadFinished -= OnSceneLoadFinished;
                _sceneManager.OverworldBattleSuspensionChanged -= OnBattleSuspensionChanged;
            }

            _sceneManager = sceneManager;
            if (_sceneManager != null)
            {
                _sceneManager.SceneLoadFinished += OnSceneLoadFinished;
                _sceneManager.OverworldBattleSuspensionChanged += OnBattleSuspensionChanged;
            }

            NotifySceneChanged();
        }

        internal void NotifySceneChanged()
        {
            LastSelection = default;
            _hasRenderedReflection = false;
            _selector.Reset();
            _renderer.ReleaseProxyCache();
            _style.ClearPaletteCache();
        }

        internal void NotifySceneGeometryChanged()
        {
            _renderer.MarkProxySceneDirty();
        }

        private float WaterTime => _sceneManager != null ? (float)GameTimeProvider.Instance.UnscaledTimeSinceStartup : Time.unscaledTime;

        internal void RefreshNow(float? explicitTime = null, float? explicitDeltaTime = null, bool forceImmediateSelection = false)
        {
            UpdateWater(
                explicitTime ?? WaterTime,
                explicitDeltaTime ?? Time.unscaledDeltaTime,
                forceImmediateSelection);
        }

        private void OnFirstSurfaceRegistered()
        {
            enabled = IsFeatureSettingEnabled;
        }

        private void LateUpdate()
        {
            // Only a genuinely empty registry can sleep. Offscreen and temporarily hidden
            // surfaces can become visible again without registering a new POL renderer.
            if (_registry is { Count: 0 })
            {
                // OnDisable releases the mirror and restores camera texture requirements.
                enabled = false;
                return;
            }

            // Keep the last reflection for menu snapshots. Preview cameras have their own clock.
            if (_sceneManager?.IsCameraSuspendedByMenu == true)
                return;

            bool paused = _sceneManager != null && GameTimeProvider.Instance.IsPaused;
            if (paused && _hasRenderedReflection)
                return;

            UpdateWater(WaterTime, paused ? 0f : Time.unscaledDeltaTime, forceImmediateSelection: false);
        }

        private void UpdateWater(float now, float deltaTime, bool forceImmediateSelection)
        {
            if (_renderer.IsRendering)
            {
                return;
            }

            if (_preview == null && _sceneManager == null)
            {
                var manager = ServiceLocator.GetExisting<SceneManager>();
                if (manager != null)
                {
                    BindSceneManager(manager);
                }
            }

            if (!IsFeatureEnabled)
            {
                if (_isActive || _renderer.HasAllocatedGpuResources || _cameraOverridesApplied)
                {
                    DeactivateAndRelease(destroyReflectionMaterials: true);
                }

                if (!IsFeatureSettingEnabled && enabled)
                {
                    enabled = false;
                }

                return;
            }

            if (_camera == null || !_camera.isActiveAndEnabled ||
                (_sceneManager != null && (_sceneManager.IsOverworldSuspendedForBattle || _sceneManager.GetCurrentScene() == null)) ||
                (_screenEffects != null && _screenEffects.Distortion))
            {
                if (_isActive || _cameraOverridesApplied)
                {
                    DeactivateAndRelease(destroyReflectionMaterials: false);
                }

                return;
            }

            _registry ??= WaterSurfaceRegistry.Shared;
            _registry.PruneDestroyed();

            bool registerChanged = _observedRegisterVersion != _registry.RegisterVersion;
            if (registerChanged)
            {
                _observedRegisterVersion = _registry.RegisterVersion;
                _renderer.MarkProxySceneDirty();
            }

            Transform sceneRoot = ResolveSceneRoot(out GameScene currentScene);
            CollectSceneCandidates(sceneRoot, currentScene);

            if (_sceneCandidates.Count == 0)
            {
                if (_isActive || _renderer.HasAllocatedGpuResources || _cameraOverridesApplied)
                {
                    DeactivateAndRelease(destroyReflectionMaterials: true);
                }

                LastSelection = default;
                return;
            }

            _isActive = true;
            var cameraSnapshot = WaterCameraSnapshot.Capture(_camera, _frustumPlanes);

            WaterPlaneSelection selection = _selector.Select(_snapshots, cameraSnapshot, deltaTime, forceImmediateSelection);
            LastSelection = selection;

            if (selection.NeedsRefraction)
            {
                EnsureCameraTexturesEnabled();
            }
            else
            {
                RestoreCameraTextures();
            }

            bool prepareOnly = !_hasRenderedReflection && selection.ActiveWeight == 0f;
            _hasRenderedReflection = selection.HasActivePlane &&
                _renderer.Render(_camera, sceneRoot, currentScene, _style, selection.ActivePlaneY, _registry.Candidates,
                    prepareOnly: prepareOnly, preview: _preview);
            if (_hasRenderedReflection)
                _lastRenderedPlaneY = selection.ActivePlaneY;
            if (!selection.HasActivePlane)
                SkippedRenderCount++;

            if (_preview == null && _hasRenderedReflection)
            {
                _renderer.BindGlobals(now);
            }
            else
            {
                if (_preview == null)
                    _renderer.ResetBoundGlobals();
                Shader.SetGlobalFloat(WaterTimeId, now);
            }

            for (int i = 0; i < _sceneCandidates.Count; i++)
            {
                WaterSurfaceCandidate candidate = _sceneCandidates[i];
                WaterCandidateSnapshot snapshot = _snapshots[i];
                float weight = WaterPlaneSelector.GetCandidateWeight(
                    snapshot,
                    selection,
                    _lastRenderedPlaneY,
                    _hasRenderedReflection);
                if (candidate.ApplyReflectionMaterial(_style, weight, currentScene?.WaterWake, _preview?.Style) &&
                    weight > 0f && _hasRenderedReflection)
                {
                    _preview?.BindMirror(_renderer, candidate.Renderer);
                }
            }
        }

        private Transform ResolveSceneRoot(out GameScene currentScene)
        {
            currentScene = null;
            if (_preview != null)
                return _preview.Root;
            if (_sceneManager == null)
            {
                return null;
            }

            currentScene = _sceneManager.GetCurrentScene();
            if (currentScene != null)
            {
                return currentScene.transform;
            }

            return _sceneManager.GetSceneRootGameEntity()?.NativeObject is GameObject root ? root.transform : null;
        }

        private void CollectSceneCandidates(Transform sceneRoot, GameScene scene)
        {
            bool opaqueCourse = scene != null && scene.WaterStyle.IsSailingCourse;
            Transform hull = opaqueCourse ? scene.WaterWake?.Hull : null;
            Vector3? hullPosition = hull != null ? hull.position : null;
            _sceneCandidates.Clear();
            _snapshots.Clear();

            int mask = _camera.cullingMask;
            IReadOnlyList<WaterSurfaceCandidate> all = _registry.Candidates;
            for (int i = 0; i < all.Count; i++)
            {
                WaterSurfaceCandidate candidate = all[i];
                if (sceneRoot != null && (candidate.Transform == null || !candidate.Transform.IsChildOf(sceneRoot)))
                {
                    continue;
                }

                if (candidate.TryReadWorldState(opaqueCourse, hullPosition, out WaterCandidateSnapshot snapshot) &&
                    (mask & (1 << candidate.Renderer.gameObject.layer)) != 0)
                {
                    _sceneCandidates.Add(candidate);
                    _snapshots.Add(snapshot);
                }
                else if (candidate.IsUsingReflectionMaterial)
                {
                    candidate.RestoreOriginalMaterial(destroyReflectionMaterial: false);
                }
            }
        }

        private void EnsureCameraTexturesEnabled()
        {
            if (_cameraOverridesApplied)
            {
                return;
            }

            if (_cameraData == null)
            {
                _cameraData = _camera != null
                    ? _camera.GetUniversalAdditionalCameraData()
                    : GetComponent<UniversalAdditionalCameraData>();
            }

            if (_cameraData == null)
            {
                return;
            }

            _savedDepthOption = _cameraData.requiresDepthOption;
            _savedColorOption = _cameraData.requiresColorOption;
            _cameraData.requiresDepthOption = CameraOverrideOption.On;
            _cameraData.requiresColorOption = CameraOverrideOption.On;
            _cameraOverridesApplied = true;
        }

        private void RestoreCameraTextures()
        {
            if (!_cameraOverridesApplied)
            {
                return;
            }

            if (_cameraData != null)
            {
                _cameraData.requiresDepthOption = _savedDepthOption;
                _cameraData.requiresColorOption = _savedColorOption;
            }

            _cameraOverridesApplied = false;
        }

        private void DeactivateAndRelease(bool destroyReflectionMaterials, bool keepScene = false)
        {
            _isActive = false;
            _hasRenderedReflection = false;
            LastSelection = default;
            _sceneCandidates.Clear();
            _snapshots.Clear();
            _selector.Reset();
            _registry?.RestoreAll(destroyReflectionMaterials);
            RestoreCameraTextures();
            if (keepScene)
                _renderer.ReleaseCameraResources();
            else
                _renderer.ReleaseAllResources();
            if (destroyReflectionMaterials)
            {
                _style.ClearPaletteCache();
            }
        }

        private void OnGameSettingsChanged(string propertyName)
        {
            if (propertyName == nameof(GameSettings.ToonWaterReflection))
            {
                if (!IsFeatureEnabled)
                {
                    DeactivateAndRelease(destroyReflectionMaterials: true);
                    enabled = false;
                }
                else
                {
                    _selector.Reset();
                    enabled = _registry.Count > 0;
                }

                return;
            }

            if (propertyName == nameof(GameSettings.ToonSceneDetails))
            {
                _renderer.MarkProxySceneDirty();
            }
        }

        private void OnSceneLoadFinished(bool completed)
        {
            _registry?.PruneDestroyed();
            NotifySceneChanged();
            if (!completed)
            {
                DeactivateAndRelease(destroyReflectionMaterials: true);
                return;
            }

            if (!isActiveAndEnabled || _registry is not { Count: > 0 } || _camera == null || !IsFeatureEnabled ||
                _sceneManager == null || _sceneManager.IsOverworldSuspendedForBattle)
            {
                return;
            }

            GameScene scene = _sceneManager.GetCurrentScene();
            if (scene == null || scene.StaticSceneModelRoot == null)
            {
                return;
            }

            // The entry camera may face away from the river. Prepare the banks independently
            // of that view, without selecting a plane or changing the camera's render targets.
            try
            {
                CollectSceneCandidates(scene.transform, scene);
                _observedRegisterVersion = _registry.RegisterVersion;
                _renderer.PrepareBanks(scene, _style.ProxyShader, _registry.Candidates, _snapshots);
            }
            catch (System.Exception error)
            {
                _renderer.ReleaseProxyCache();
                Debug.LogWarning($"Water reflection preparation failed: {error.Message}");
            }
        }

        private void OnBattleSuspensionChanged(bool suspended)
        {
            if (suspended)
            {
                // The field is only hidden. Drop the camera targets, but keep the
                // bank meshes and materials owned by this scene until it changes.
                DeactivateAndRelease(destroyReflectionMaterials: false, keepScene: true);
                return;
            }

            GameScene scene = _sceneManager?.GetCurrentScene();
            if (scene != null && _registry != null && IsFeatureEnabled &&
                _observedRegisterVersion == _registry.RegisterVersion && _renderer.CanResume(scene.transform))
            {
                return;
            }

            // Low memory, changes to the water registry or a new detail layer
            // can invalidate the cache while the overworld camera is off.
            OnSceneLoadFinished(completed: true);
        }

        private void UnsubscribeEvents()
        {
            if (_registry != null)
            {
                _registry.FirstSurfaceRegistered -= OnFirstSurfaceRegistered;
            }

            if (_settings != null)
            {
                _settings.OnGameSettingsChanged -= OnGameSettingsChanged;
            }

            if (_sceneManager != null)
            {
                _sceneManager.SceneLoadFinished -= OnSceneLoadFinished;
                _sceneManager.OverworldBattleSuspensionChanged -= OnBattleSuspensionChanged;
            }
        }

        private void OnDisable()
        {
            DeactivateAndRelease(destroyReflectionMaterials: true);
        }

        private void OnDestroy()
        {
            UnsubscribeEvents();
            DeactivateAndRelease(destroyReflectionMaterials: true);
            _renderer.Dispose();
            _style.Dispose();
        }
    }
}
